package main

import (
	"context"
	"errors"
	"fmt"
	"log"
	"net"
	"net/http"
	"net/netip"
	"time"

	"github.com/pion/webrtc/v4"
)

type peerRoute struct {
	localIP    netip.Addr
	lanIP      netip.Addr
	remote     bool
	localRelay bool
	iceServers []webrtc.ICEServer
}

type lanICEPolicy struct {
	localIP         netip.Addr
	remoteIP        netip.Addr
	networkTypes    []webrtc.NetworkType
	includeLoopback bool
	filterLocal     bool
	filterRemote    bool
}

func resolveLanICE(bindIP netip.Addr, route peerRoute) lanICEPolicy {
	localIP := route.localIP.Unmap()
	if !localIP.IsValid() || localIP.IsUnspecified() {
		localIP = bindIP.Unmap()
	}
	remoteIP := route.lanIP.Unmap()
	networkTypes := []webrtc.NetworkType{webrtc.NetworkTypeUDP4}
	if (!localIP.IsUnspecified() && localIP.Is6()) || remoteIP.Is6() {
		networkTypes = []webrtc.NetworkType{webrtc.NetworkTypeUDP6}
	} else if !localIP.IsValid() || localIP.IsUnspecified() {
		networkTypes = []webrtc.NetworkType{webrtc.NetworkTypeUDP4, webrtc.NetworkTypeUDP6}
	}
	return lanICEPolicy{
		localIP:         localIP,
		remoteIP:        remoteIP,
		networkTypes:    networkTypes,
		includeLoopback: localIP.IsLoopback() || remoteIP.IsLoopback(),
		filterLocal:     localIP.IsValid() && !localIP.IsUnspecified(),
		filterRemote:    !localIP.IsLoopback() && remoteIP.IsValid(),
	}
}

func (h *hostService) configurePeerICE(route peerRoute) webrtc.SettingEngine {
	engine := webrtc.SettingEngine{}
	engine.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4})
	if route.remote {
		engine.SetIncludeLoopbackCandidate(route.localRelay)
		engine.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4, webrtc.NetworkTypeUDP6})
		if !route.localRelay {
			engine.SetRemoteIPFilter(func(ip net.IP) bool {
				addr, ok := netip.AddrFromSlice(ip)
				addr = addr.Unmap()
				return ok && addr.IsGlobalUnicast() && !addr.IsPrivate() &&
					!cgnatPrefix.Contains(addr)
			})
		}
	} else {
		policy := resolveLanICE(h.bindIP, route)
		engine.SetNetworkTypes(policy.networkTypes)
		engine.SetIncludeLoopbackCandidate(policy.includeLoopback)
		if policy.filterLocal {
			localIP := policy.localIP
			engine.SetIPFilter(func(ip net.IP) bool {
				addr, ok := netip.AddrFromSlice(ip)
				return ok && addr.Unmap() == localIP
			})
		}
		if policy.filterRemote {
			remoteIP := policy.remoteIP
			engine.SetRemoteIPFilter(func(ip net.IP) bool {
				addr, ok := netip.AddrFromSlice(ip)
				return ok && addr.Unmap() == remoteIP
			})
		}
	}
	engine.SetSCTPMaxMessageSize(256)
	engine.SetSCTPMaxReceiveBufferSize(64 << 10)
	return engine
}

func (h *hostService) answerOffer(
	request context.Context, session *controllerSession, offer webrtc.SessionDescription, route peerRoute,
) (*webrtc.SessionDescription, int, error) {
	engine := h.configurePeerICE(route)
	videoConfig := h.cfg.capture
	var selected []webrtc.RTPCodecCapability
	if h.cfg.video {
		var err error
		videoConfig, err = videoConfig.SelectForOffer(offer)
		if err != nil {
			return nil, http.StatusBadRequest, err
		}
		offer, err = selectedVideoOffer(offer, videoConfig.CodecCapability())
		if err != nil {
			return nil, http.StatusBadRequest, err
		}
		selected = append(selected, videoConfig.CodecCapability())
	}
	api, err := lowLatencyAPI(engine, selected...)
	if err != nil {
		return nil, http.StatusInternalServerError, err
	}
	peer, err := api.NewPeerConnection(webrtc.Configuration{
		ICEServers: route.iceServers,
	})
	if err != nil {
		return nil, http.StatusInternalServerError, err
	}
	session.peer = peer
	peer.OnDataChannel(session.bindChannel)
	peer.OnConnectionStateChange(func(state webrtc.PeerConnectionState) {
		switch state {
		case webrtc.PeerConnectionStateDisconnected:
			// ICE may recover without renegotiation. The inactivity watchdog
			// still closes the bridge and releases inputs if traffic stops.
			log.Print("WebRTC interrupted; waiting briefly for the controller")
		case webrtc.PeerConnectionStateFailed, webrtc.PeerConnectionStateClosed:
			session.stop("WebRTC " + state.String())
		}
	})
	if err := peer.SetRemoteDescription(offer); err != nil {
		return nil, http.StatusBadRequest, err
	}
	if h.cfg.video {
		if status, err := session.attachVideoTrack(peer, videoConfig); err != nil {
			return nil, status, err
		}
	}
	if h.cfg.audio != nil {
		if status, err := session.attachAudioTrack(peer); err != nil {
			return nil, status, err
		}
	}
	answer, err := peer.CreateAnswer(nil)
	if err != nil {
		return nil, http.StatusBadRequest, err
	}
	gathered := webrtc.GatheringCompletePromise(peer)
	if err := peer.SetLocalDescription(answer); err != nil {
		return nil, http.StatusInternalServerError, err
	}
	wait := 8 * time.Second
	if route.remote {
		wait = 12 * time.Second
	}
	timer := time.NewTimer(wait)
	defer timer.Stop()
	select {
	case <-gathered:
		return peer.LocalDescription(), http.StatusOK, nil
	case <-timer.C:
		return nil, http.StatusGatewayTimeout, errors.New("ICE gathering timed out")
	case <-session.ctx.Done():
		return nil, http.StatusServiceUnavailable, session.ctx.Err()
	case <-request.Done():
		return nil, http.StatusRequestTimeout, request.Err()
	}
}

var (
	cgnatPrefix     = netip.MustParsePrefix("100.64.0.0/10")
	benchmarkPrefix = netip.MustParsePrefix("198.18.0.0/15")
)

func openLocalListener(addr netip.AddrPort) (net.Listener, netip.Addr, error) {
	bindIP := addr.Addr().Unmap()
	if bindIP.IsUnspecified() {
		if bindIP.Is6() {
			listener, err := net.Listen("tcp", fmt.Sprintf(":%d", addr.Port()))
			if err == nil {
				return listener, netip.IPv6Unspecified(), nil
			}
			// Fall back to IPv4 wildcard when IPv6 is disabled on the host.
			fallback, fallbackErr := net.Listen("tcp4", fmt.Sprintf("0.0.0.0:%d", addr.Port()))
			if fallbackErr == nil {
				return fallback, netip.MustParseAddr("0.0.0.0"), nil
			}
			return nil, netip.Addr{}, err
		}
		listener, err := net.Listen("tcp4", addr.String())
		return listener, bindIP, err
	}
	network := "tcp4"
	if bindIP.Is6() {
		network = "tcp6"
	}
	listener, err := net.Listen(network, addr.String())
	return listener, bindIP, err
}

func localIPv4(ip netip.Addr) bool {
	ip = ip.Unmap()
	return ip.Is4() && (ip.IsLoopback() || ip.IsPrivate() || cgnatPrefix.Contains(ip))
}

func allowedListenAddr(ip netip.Addr) bool {
	ip = ip.Unmap()
	if !ip.IsValid() || ip.IsMulticast() || ip.IsLinkLocalUnicast() || benchmarkPrefix.Contains(ip) {
		return false
	}
	if ip.IsUnspecified() || ip.IsLoopback() || localIPv4(ip) {
		return true
	}
	if ip.Is6() && (ip.IsPrivate() || ip.IsGlobalUnicast()) {
		return isLocalInterfaceIP(ip)
	}
	if ip.Is4() && ip.IsGlobalUnicast() {
		return isLocalInterfaceIP(ip)
	}
	return false
}

func allowedAdvertiseAddr(ip netip.Addr) bool {
	ip = ip.Unmap()
	return ip.IsValid() && !ip.IsUnspecified() && allowedListenAddr(ip)
}

func isLocalInterfaceIP(target netip.Addr) bool {
	target = target.Unmap()
	if !target.IsValid() {
		return false
	}
	if target.IsLoopback() {
		return true
	}
	addrs, err := net.InterfaceAddrs()
	if err != nil {
		return false
	}
	for _, a := range addrs {
		var raw net.IP
		switch v := a.(type) {
		case *net.IPNet:
			raw = v.IP
		case *net.IPAddr:
			raw = v.IP
		default:
			continue
		}
		if parsed, ok := netip.AddrFromSlice(raw); ok && parsed.Unmap() == target {
			return true
		}
	}
	return false
}

func sameLocalSubnet(remoteIP, localIP netip.Addr) bool {
	remoteIP = remoteIP.Unmap()
	localIP = localIP.Unmap()
	if !remoteIP.IsValid() {
		return false
	}
	addrs, err := net.InterfaceAddrs()
	if err != nil {
		return false
	}
	for _, a := range addrs {
		ipNet, ok := a.(*net.IPNet)
		if !ok {
			continue
		}
		ifaceIP, ok := netip.AddrFromSlice(ipNet.IP)
		if !ok {
			continue
		}
		ifaceIP = ifaceIP.Unmap()
		if ifaceIP.Is4() != remoteIP.Is4() {
			continue
		}
		if localIP.IsValid() && !localIP.IsUnspecified() && ifaceIP != localIP {
			continue
		}
		ones, bits := ipNet.Mask.Size()
		if ones <= 0 || bits == 0 {
			continue
		}
		prefix := netip.PrefixFrom(ifaceIP, ones)
		if prefix.Contains(remoteIP) {
			return true
		}
	}
	return false
}

func localCandidateIPs(includeIPv6 bool) []netip.Addr {
	addrs, err := net.InterfaceAddrs()
	if err != nil {
		return nil
	}
	seen := make(map[netip.Addr]bool)
	var ipv4s, ipv6s []netip.Addr
	for _, a := range addrs {
		var raw net.IP
		switch v := a.(type) {
		case *net.IPNet:
			raw = v.IP
		case *net.IPAddr:
			raw = v.IP
		default:
			continue
		}
		ip, ok := netip.AddrFromSlice(raw)
		if !ok {
			continue
		}
		ip = ip.Unmap()
		if !ip.IsValid() || ip.IsLoopback() || ip.IsLinkLocalUnicast() || ip.IsMulticast() || ip.IsUnspecified() || benchmarkPrefix.Contains(ip) {
			continue
		}
		if seen[ip] {
			continue
		}
		if ip.Is4() {
			seen[ip] = true
			ipv4s = append(ipv4s, ip)
		} else if includeIPv6 && ip.Is6() && (ip.IsPrivate() || ip.IsGlobalUnicast()) {
			seen[ip] = true
			ipv6s = append(ipv6s, ip)
		}
	}
	return append(ipv4s, ipv6s...)
}

func firstLocalCandidate(includeIPv6 bool) (netip.Addr, bool) {
	candidates := localCandidateIPs(includeIPv6)
	if len(candidates) == 0 {
		return netip.Addr{}, false
	}
	return candidates[0], true
}
