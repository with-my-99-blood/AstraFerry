package main

import (
	"context"
	"crypto/subtle"
	"encoding/json"
	"errors"
	"io"
	"io/fs"
	"log"
	"mime"
	"net"
	"net/http"
	"net/netip"
	"strings"
	"sync"

	"github.com/pion/webrtc/v4"
)

type hostService struct {
	cfg       config
	bindIP    netip.Addr
	authority string
	scheme    string
	token     string
	lifetime  context.Context

	mu       sync.Mutex
	active   *controllerSession
	stopping bool
}

func (h *hostService) handler(assets fs.FS) http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("POST /api/offer", h.offer)
	mux.HandleFunc("GET /api/info", func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		_ = json.NewEncoder(w).Encode(h.cfg.hostInfo())
	})
	mux.Handle("GET /", http.FileServerFS(assets))
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		header := w.Header()
		header.Set("Cache-Control", "no-store")
		header.Set("Referrer-Policy", "no-referrer")
		header.Set("X-Content-Type-Options", "nosniff")
		header.Set("Content-Security-Policy", "default-src 'self'; media-src 'self' blob:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'")
		// Prevent a different web origin from reaching this service through DNS rebinding.
		if !h.acceptsAuthority(r.Host) {
			http.Error(w, "open the address printed by the host", http.StatusMisdirectedRequest)
			return
		}
		if origin := r.Header.Get("Origin"); origin != "" && origin != h.scheme+"://"+r.Host {
			http.Error(w, "origin does not match the host address", http.StatusForbidden)
			return
		}
		mux.ServeHTTP(w, r)
	})
}

func (cfg config) hostInfo() map[string]any {
	return map[string]any{
		"adaptive": cfg.video, "video": cfg.video, "dryRun": cfg.dryRun, "testPattern": cfg.capture.TestPattern,
		"game": cfg.game != nil, "audio": cfg.audio != nil, "privacy": cfg.privacyHelper != "", "virtualScreen": cfg.virtualScreen,
		"systemDesktop": cfg.systemDesktop, "speakerMute": cfg.speakerMute,
		"version":      buildVersion,
		"videoProfile": cfg.videoProfile, "videoWidth": cfg.capture.Width,
		"videoFPS": cfg.capture.FPS, "videoBitrateKbps": cfg.capture.BitrateKbps,
	}
}

func (h *hostService) acceptsAuthority(host string) bool {
	if host == h.authority && !h.bindIP.IsUnspecified() {
		return true
	}
	name, port, err := net.SplitHostPort(host)
	boundName, boundPort, _ := net.SplitHostPort(h.authority)
	if err != nil && ((h.scheme == "http" && boundPort == "80") || (h.scheme == "https" && boundPort == "443")) {
		name, port = strings.Trim(host, "[]"), boundPort
	}
	if port != boundPort {
		return false
	}
	if h.bindIP.IsUnspecified() {
		if strings.EqualFold(name, "localhost") {
			return true
		}
		parsed, parseErr := netip.ParseAddr(name)
		if parseErr != nil {
			return false
		}
		parsed = parsed.Unmap()
		if h.bindIP.Is4() && !parsed.Is4() {
			return false
		}
		return isLocalInterfaceIP(parsed)
	}
	if name == boundName || (h.bindIP.IsLoopback() && strings.EqualFold(name, "localhost")) {
		return true
	}
	if parsed, parseErr := netip.ParseAddr(name); parseErr == nil {
		return parsed.Unmap() == h.bindIP.Unmap()
	}
	return false
}

func (h *hostService) acceptsLanClient(remoteIP, localIP netip.Addr) bool {
	remoteIP = remoteIP.Unmap()
	if !remoteIP.IsValid() || remoteIP.IsUnspecified() || remoteIP.IsMulticast() {
		return false
	}
	if remoteIP.Is4() {
		return localIPv4(remoteIP) || sameLocalSubnet(remoteIP, localIP)
	}
	if remoteIP.Is6() {
		return remoteIP.IsLoopback() || remoteIP.IsPrivate() || remoteIP.IsGlobalUnicast()
	}
	return false
}

func requestLocalIP(r *http.Request, fallback netip.Addr) netip.Addr {
	if addr, ok := r.Context().Value(http.LocalAddrContextKey).(net.Addr); ok {
		if tcp, ok := addr.(*net.TCPAddr); ok {
			if parsed, ok := netip.AddrFromSlice(tcp.IP); ok {
				return parsed.Unmap()
			}
		}
	}
	return fallback.Unmap()
}

func (h *hostService) reserve() (*controllerSession, int) {
	h.mu.Lock()
	defer h.mu.Unlock()
	if h.stopping || h.lifetime.Err() != nil {
		return nil, http.StatusServiceUnavailable
	}
	if h.active != nil {
		return nil, http.StatusConflict
	}
	h.active = newControllerSession(h)
	return h.active, http.StatusOK
}

func (h *hostService) beginShutdown() *controllerSession {
	h.mu.Lock()
	defer h.mu.Unlock()
	h.stopping = true
	return h.active
}

func (h *hostService) quarantine(err error) {
	h.beginShutdown()
	log.Printf("input bridge exited abnormally: %v. Input release is uncertain; restart the host before connecting again.", err)
}

func (h *hostService) offer(w http.ResponseWriter, r *http.Request) {
	authorization := r.Header.Get("Authorization")
	if subtle.ConstantTimeCompare([]byte(authorization), []byte("Bearer "+h.token)) != 1 {
		http.Error(w, "invalid pairing token", http.StatusUnauthorized)
		return
	}
	h.acceptOffer(w, r, "")
}

func (h *hostService) acceptOffer(w http.ResponseWriter, r *http.Request, device string) {
	remoteHost, _, err := net.SplitHostPort(r.RemoteAddr)
	remoteIP, parseErr := netip.ParseAddr(remoteHost)
	localIP := requestLocalIP(r, h.bindIP)
	if err != nil || parseErr != nil || !h.acceptsLanClient(remoteIP, localIP) {
		http.Error(w, "signaling is restricted to local network clients", http.StatusForbidden)
		return
	}
	remoteIP = remoteIP.Unmap()
	contentType, _, _ := mime.ParseMediaType(r.Header.Get("Content-Type"))
	if contentType != "application/json" {
		http.Error(w, "expected an application/json offer", http.StatusUnsupportedMediaType)
		return
	}
	const maxOffer = 96 << 10
	if r.ContentLength > maxOffer {
		http.Error(w, "offer too large", http.StatusRequestEntityTooLarge)
		return
	}
	r.Body = http.MaxBytesReader(w, r.Body, maxOffer)
	var offer webrtc.SessionDescription
	decoder := json.NewDecoder(r.Body)
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(&offer); err != nil {
		var oversized *http.MaxBytesError
		if errors.As(err, &oversized) {
			http.Error(w, "offer too large", http.StatusRequestEntityTooLarge)
		} else {
			http.Error(w, "malformed offer", http.StatusBadRequest)
		}
		return
	}
	if err := decoder.Decode(new(any)); err != io.EOF || !validOffer(&offer, h.cfg.video, h.cfg.audio != nil) {
		http.Error(w, "invalid WebRTC offer", http.StatusBadRequest)
		return
	}
	session, status := h.reserve()
	if session == nil {
		message := "the host already has a controller"
		if status == http.StatusServiceUnavailable {
			message = "the host is unavailable; check the Windows host window"
		}
		http.Error(w, message, status)
		return
	}
	handedOff := false
	defer func() {
		if !handedOff {
			session.finish()
		}
	}()
	answer, status, err := h.answerOffer(r.Context(), session, offer, peerRoute{localIP: localIP, lanIP: remoteIP})
	if err != nil {
		log.Printf("cannot create WebRTC answer: %v", err)
		http.Error(w, "could not establish session", status)
		return
	}
	session.device = device
	handedOff = true
	go session.run()
	w.Header().Set("Content-Type", "application/json")
	if err := json.NewEncoder(w).Encode(answer); err != nil {
		session.stop("answer delivery failed")
	}
}

func validOffer(offer *webrtc.SessionDescription, videoRequired, audioRequired bool) bool {
	if offer.Type != webrtc.SDPTypeOffer || len(offer.SDP) == 0 || len(offer.SDP) > 80<<10 {
		return false
	}
	parsed, err := offer.Unmarshal()
	if err != nil {
		return false
	}
	var applications, videos, audios int
	for _, media := range parsed.MediaDescriptions {
		switch media.MediaName.Media {
		case "application":
			applications++
			if media.MediaName.Port.Value == 0 {
				return false
			}
		case "video", "audio":
			if media.MediaName.Media == "video" {
				videos++
			} else {
				audios++
			}
			if _, receiveOnly := media.Attribute("recvonly"); !receiveOnly || media.MediaName.Port.Value == 0 {
				return false
			}
		default:
			return false
		}
	}
	return applications == 1 && videos <= 1 && audios <= 1 &&
		(!videoRequired || videos == 1) && (!audioRequired || audios == 1)
}
