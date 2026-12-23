package main

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"net/netip"
	"testing"
	"testing/fstest"

	"github.com/pion/webrtc/v4"
)

func TestOfferAuthorizationAndExclusiveController(t *testing.T) {
	service := &hostService{
		bindIP: netip.MustParseAddr("127.0.0.1"), authority: "127.0.0.1:8765",
		scheme: "http", token: "test-token", lifetime: context.Background(),
	}
	handler := service.handler(fstest.MapFS{})
	controller, _ := service.reserve()
	if controller == nil {
		t.Fatal("could not reserve first controller")
	}
	t.Cleanup(controller.finish)

	peer, err := webrtc.NewPeerConnection(webrtc.Configuration{})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = peer.Close() })
	if _, err = peer.CreateDataChannel("input-control-v1", nil); err != nil {
		t.Fatal(err)
	}
	if _, err = peer.AddTransceiverFromKind(webrtc.RTPCodecTypeVideo, webrtc.RTPTransceiverInit{
		Direction: webrtc.RTPTransceiverDirectionRecvonly,
	}); err != nil {
		t.Fatal(err)
	}
	offer, err := peer.CreateOffer(nil)
	if err != nil {
		t.Fatal(err)
	}
	body, err := json.Marshal(offer)
	if err != nil {
		t.Fatal(err)
	}
	for _, tc := range []struct {
		name, authority, origin, token, address string
		body                                    []byte
		want                                    int
	}{
		{"invalid token", service.authority, "", "wrong", "127.0.0.1:5678", body, http.StatusUnauthorized},
		{"different origin", service.authority, "http://example.invalid", service.token, "127.0.0.1:5678", body, http.StatusForbidden},
		{"unrecognized authority", "example.invalid:8765", "", service.token, "127.0.0.1:5678", body, http.StatusMisdirectedRequest},
		{"nonlocal address", service.authority, "", service.token, "192.0.2.1:5678", body, http.StatusForbidden},
		{"extra JSON object", service.authority, "", service.token, "127.0.0.1:5678", append(bytes.Clone(body), []byte("{}")...), http.StatusBadRequest},
		{"too large", service.authority, "", service.token, "127.0.0.1:5678", make([]byte, 100<<10), http.StatusRequestEntityTooLarge},
		{"second controller", service.authority, "", service.token, "127.0.0.1:5678", body, http.StatusConflict},
	} {
		t.Run(tc.name, func(t *testing.T) {
			request := httptest.NewRequest(http.MethodPost, "http://"+tc.authority+"/api/offer", bytes.NewReader(tc.body))
			request.RemoteAddr = tc.address
			request.Header.Set("Content-Type", "application/json")
			request.Header.Set("Authorization", "Bearer "+tc.token)
			request.Header.Set("Origin", tc.origin)
			response := httptest.NewRecorder()
			handler.ServeHTTP(response, request)
			if response.Code != tc.want {
				t.Fatalf("status %d, want %d: %s", response.Code, tc.want, response.Body)
			}
		})
	}
	if service.active != controller {
		t.Fatal("an invalid or competing offer replaced the active controller")
	}
	service.quarantine(errors.New("bridge exit failure"))
	if next, status := service.reserve(); next != nil || status != http.StatusServiceUnavailable {
		t.Fatalf("quarantined host admitted an offer or returned status %d", status)
	}
}

func TestWildcardAuthorityAndLanClientAcceptance(t *testing.T) {
	dualStack := &hostService{
		bindIP: netip.IPv6Unspecified(), authority: "[::]:8766",
		scheme: "http", token: "test-token", lifetime: context.Background(),
	}
	v4Wildcard := &hostService{
		bindIP: netip.MustParseAddr("0.0.0.0"), authority: "0.0.0.0:8766",
		scheme: "http", token: "test-token", lifetime: context.Background(),
	}
	for _, tc := range []struct {
		name    string
		service *hostService
		host    string
		want    bool
	}{
		{"dual-stack ipv4 loopback", dualStack, "127.0.0.1:8766", true},
		{"dual-stack ipv6 loopback", dualStack, "[::1]:8766", true},
		{"dual-stack localhost", dualStack, "localhost:8766", true},
		{"dual-stack rejects external domain", dualStack, "example.invalid:8766", false},
		{"dual-stack rejects wrong port", dualStack, "127.0.0.1:9999", false},
		{"dual-stack rejects non-local ipv4", dualStack, "192.0.2.1:8766", false},
		{"v4 wildcard accepts ipv4 loopback", v4Wildcard, "127.0.0.1:8766", true},
		{"v4 wildcard rejects ipv6 loopback", v4Wildcard, "[::1]:8766", false},
	} {
		t.Run(tc.name, func(t *testing.T) {
			if got := tc.service.acceptsAuthority(tc.host); got != tc.want {
				t.Fatalf("acceptsAuthority(%q) = %v, want %v", tc.host, got, tc.want)
			}
		})
	}

	for _, tc := range []struct {
		name   string
		remote string
		want   bool
	}{
		{"rfc1918 10/8", "10.12.34.56", true},
		{"rfc1918 192.168/16", "192.168.137.10", true},
		{"cgnat 100.64/10", "100.64.10.20", true},
		{"ipv4-mapped private", "::ffff:10.12.34.56", true},
		{"ipv4-mapped cgnat", "::ffff:100.64.10.20", true},
		{"ipv6 loopback", "::1", true},
		{"ipv6 ula", "fd12:3456:789a::1", true},
		{"ipv6 campus global", "2001:da8:e000::1234", true},
		{"external ipv4", "192.0.2.1", false},
		{"ipv4-mapped external", "::ffff:192.0.2.1", false},
		{"unspecified ipv4", "0.0.0.0", false},
		{"multicast ipv6", "ff02::1", false},
	} {
		t.Run(tc.name, func(t *testing.T) {
			ip := netip.MustParseAddr(tc.remote)
			if got := dualStack.acceptsLanClient(ip, netip.IPv6Unspecified()); got != tc.want {
				t.Fatalf("acceptsLanClient(%q) = %v, want %v", tc.remote, got, tc.want)
			}
		})
	}

	for _, tc := range []struct {
		addr string
		want bool
	}{
		{"0.0.0.0", true},
		{"::", true},
		{"127.0.0.1", true},
		{"::1", true},
		{"192.168.1.5", true},
		{"100.64.0.1", true},
		{"192.0.2.1", false},
		{"198.18.0.1", false},
		{"169.254.1.1", false},
		{"fe80::1", false},
		{"224.0.0.1", false},
	} {
		t.Run("listen "+tc.addr, func(t *testing.T) {
			ip := netip.MustParseAddr(tc.addr)
			if got := allowedListenAddr(ip); got != tc.want {
				t.Fatalf("allowedListenAddr(%q) = %v, want %v", tc.addr, got, tc.want)
			}
		})
	}
}

func TestMeshVPNClientAcceptanceAndICEPolicy(t *testing.T) {
	dualStack := &hostService{
		bindIP: netip.IPv6Unspecified(), authority: "[::]:8766",
		scheme: "http", token: "test-token", lifetime: context.Background(),
	}
	for _, tc := range []struct {
		name     string
		local    string
		remote   string
		wantOK   bool
		wantType webrtc.NetworkType
	}{
		{"tailscale cross-subnet cgnat", "100.80.1.2", "100.112.5.9", true, webrtc.NetworkTypeUDP4},
		{"tailscale ipv4-mapped cgnat", "::ffff:100.80.1.2", "::ffff:100.112.5.9", true, webrtc.NetworkTypeUDP4},
		{"tailscale ipv6 ula", "fd7a:115c:a1e0::1", "fd7a:115c:a1e0::2", true, webrtc.NetworkTypeUDP6},
		{"easytier rfc1918", "10.126.126.1", "10.126.126.2", true, webrtc.NetworkTypeUDP4},
		{"zerotier rfc1918", "10.147.20.1", "10.147.20.2", true, webrtc.NetworkTypeUDP4},
		{"wireguard wintun 172", "172.30.246.104", "172.30.246.105", true, webrtc.NetworkTypeUDP4},
	} {
		t.Run(tc.name, func(t *testing.T) {
			localIP := netip.MustParseAddr(tc.local)
			remoteIP := netip.MustParseAddr(tc.remote)
			if got := dualStack.acceptsLanClient(remoteIP, localIP); got != tc.wantOK {
				t.Fatalf("acceptsLanClient(%q, %q) = %v, want %v", tc.remote, tc.local, got, tc.wantOK)
			}
			policy := resolveLanICE(dualStack.bindIP, peerRoute{localIP: localIP, lanIP: remoteIP})
			if len(policy.networkTypes) != 1 || policy.networkTypes[0] != tc.wantType {
				t.Fatalf("networkTypes = %v, want [%v]", policy.networkTypes, tc.wantType)
			}
			if !policy.filterLocal || policy.localIP != localIP.Unmap() {
				t.Fatalf("local filter = (%v, %v), want (true, %v)", policy.filterLocal, policy.localIP, localIP.Unmap())
			}
			if !policy.filterRemote || policy.remoteIP != remoteIP.Unmap() {
				t.Fatalf("remote filter = (%v, %v), want (true, %v)", policy.filterRemote, policy.remoteIP, remoteIP.Unmap())
			}
			if policy.includeLoopback {
				t.Fatalf("includeLoopback = true for non-loopback Mesh VPN route")
			}
		})
	}

	t.Run("dual-stack unspecified local falls back to udp4+udp6 for ipv4 client", func(t *testing.T) {
		policy := resolveLanICE(netip.IPv6Unspecified(), peerRoute{
			localIP: netip.Addr{},
			lanIP:   netip.MustParseAddr("100.112.5.9"),
		})
		if len(policy.networkTypes) != 2 ||
			policy.networkTypes[0] != webrtc.NetworkTypeUDP4 ||
			policy.networkTypes[1] != webrtc.NetworkTypeUDP6 {
			t.Fatalf("networkTypes = %v, want [udp4 udp6]", policy.networkTypes)
		}
		if policy.filterLocal {
			t.Fatalf("filterLocal = true when localIP is unspecified")
		}
		if !policy.filterRemote || policy.remoteIP != netip.MustParseAddr("100.112.5.9") {
			t.Fatalf("remote filter = (%v, %v), want (true, 100.112.5.9)", policy.filterRemote, policy.remoteIP)
		}
	})
}
