package main

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/sha256"
	"crypto/tls"
	"crypto/x509"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"math/big"
	"net"
	"net/http"
	"net/netip"
	"os"
	"path/filepath"
	"strings"
	"time"
)

// This listener accepts only the pinned native app. It never serves WebView
// scripts and does not accept the legacy browser token.
func mobileCertificate(dir string) (tls.Certificate, string, error) {
	var empty tls.Certificate
	if err := os.MkdirAll(dir, 0700); err != nil {
		return empty, "", err
	}
	path := filepath.Join(dir, "mobile.key")
	raw, err := os.ReadFile(path)
	if errors.Is(err, os.ErrNotExist) {
		key, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
		if e != nil {
			return empty, "", e
		}
		raw, e = x509.MarshalECPrivateKey(key)
		if e != nil {
			return empty, "", e
		}
		f, e := os.OpenFile(path, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
		if e != nil {
			return empty, "", e
		}
		_, err = f.Write(raw)
		if closeErr := f.Close(); err == nil {
			err = closeErr
		}
	}
	if err != nil {
		return empty, "", err
	}
	key, err := x509.ParseECPrivateKey(raw)
	if err != nil {
		return empty, "", err
	}
	now := time.Now()
	cert := &x509.Certificate{
		SerialNumber: big.NewInt(now.UnixNano()),
		NotBefore:    now.Add(-24 * time.Hour), NotAfter: now.AddDate(1, 0, 0),
		KeyUsage:    x509.KeyUsageDigitalSignature,
		ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth},
	}
	der, err := x509.CreateCertificate(rand.Reader, cert, cert, &key.PublicKey, key)
	if err != nil {
		return empty, "", err
	}
	pub, err := x509.MarshalPKIXPublicKey(&key.PublicKey)
	if err != nil {
		return empty, "", err
	}
	pin := sha256.Sum256(pub)
	return tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key}, base64.RawURLEncoding.EncodeToString(pin[:]), nil
}

func deviceHash(secret string) string {
	sum := sha256.Sum256([]byte(secret))
	return hex.EncodeToString(sum[:])
}

func deviceActive(path string) bool {
	info, err := os.Stat(path)
	return err == nil && info.Mode().IsRegular()
}

func meshPhone(ip netip.Addr) bool {
	ip = ip.Unmap()
	if !ip.Is4() {
		return false
	}
	b := ip.As4()
	return b[0] == 10 && b[1] == 126 && b[2] == 126 && b[3] >= 2 && b[3] <= 254
}

// A login handoff must be verified on the dedicated mesh address itself.
// A LAN connection or a different VPN is never enough to enable the shortcut.
func meshLoginReady(local netip.Addr) bool {
	if local.Unmap().String() != "10.126.126.1" {
		return false
	}
	folder := os.Getenv("ProgramFiles")
	if !filepath.IsAbs(folder) || !deviceActive(filepath.Join(folder, "RemoteInput", "MeshLogin", "configured")) {
		return false
	}
	iface, err := net.InterfaceByName("RemoteInput-EasyTier")
	if err != nil || iface.Flags&net.FlagUp == 0 {
		return false
	}
	addresses, err := iface.Addrs()
	if err != nil {
		return false
	}
	for _, a := range addresses {
		if a.String() == "10.126.126.1/24" {
			return true
		}
	}
	return false
}

func (h *hostService) mobileHandler(dir string) http.Handler {
	return h.mobileHandlerWithLoginCheck(dir, meshLoginReady)
}

func (h *hostService) mobileHandlerWithLoginCheck(dir string, ready func(netip.Addr) bool) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Cache-Control", "no-store")
		ip, err := netip.ParseAddrPort(r.RemoteAddr)
		if r.TLS == nil || r.Header.Get("Origin") != "" || err != nil || !h.acceptsLanClient(ip.Addr(), requestLocalIP(r, h.bindIP)) {
			w.WriteHeader(403)
			return
		}
		if r.Method == "GET" && r.URL.Path == "/api/info" {
			w.Header().Set("Content-Type", "application/json")
			_ = json.NewEncoder(w).Encode(h.cfg.hostInfo())
			return
		}
		token, ok := strings.CutPrefix(r.Header.Get("Authorization"), "Bearer ")
		if !ok || len(token) != 43 || r.Method != "POST" {
			w.WriteHeader(401)
			return
		}
		path := filepath.Join(dir, deviceHash(token))
		switch r.URL.Path {
		case "/api/windows-login":
			if !deviceActive(path + ".device") {
				w.WriteHeader(http.StatusUnauthorized)
				return
			}
			if !h.cfg.meshLogin || !meshPhone(ip.Addr()) || !ready(requestLocalIP(r, h.bindIP)) {
				w.WriteHeader(http.StatusForbidden)
				return
			}
			w.WriteHeader(http.StatusNoContent)
		case "/api/pair":
			// Only the launcher can create a two-minute invitation. Atomic rename
			// consumes it once, even if two phones scan the same code.
			next := r.Header.Get("X-Device-Key")
			if len(next) != 43 || token == next {
				w.WriteHeader(400)
				return
			}
			info, e := os.Stat(path + ".invite")
			if e != nil || time.Since(info.ModTime()) > 2*time.Minute || info.ModTime().After(time.Now().Add(time.Second)) {
				w.WriteHeader(401)
				return
			}
			if os.Rename(path+".invite", filepath.Join(dir, deviceHash(next)+".device")) != nil {
				w.WriteHeader(401)
				return
			}
			w.WriteHeader(204)
		case "/api/offer":
			if !deviceActive(path + ".device") {
				w.WriteHeader(401)
				return
			}
			h.acceptOffer(w, r, path+".device")
		default:
			w.WriteHeader(404)
		}
	})
}

func mobileDevicesDir(override string) string {
	if override != "" {
		return filepath.Clean(override)
	}
	return filepath.Join(os.Getenv("LOCALAPPDATA"), "RemoteInput", "devices")
}

func (h *hostService) startMobile(addr netip.AddrPort, devicesDir string) (*http.Server, error) {
	dir := mobileDevicesDir(devicesDir)
	if !filepath.IsAbs(dir) || addr.Port() == 65535 || addr.Port() == 0 {
		return nil, errors.New("invalid mobile directory or port")
	}
	cert, pin, err := mobileCertificate(dir)
	if err != nil {
		return nil, err
	}
	ln, _, err := openLocalListener(netip.AddrPortFrom(addr.Addr(), addr.Port()+1))
	if err != nil {
		return nil, err
	}
	srv := &http.Server{
		Handler:     h.mobileHandler(dir),
		TLSConfig:   &tls.Config{MinVersion: tls.VersionTLS12, Certificates: []tls.Certificate{cert}},
		ReadTimeout: 5 * time.Second, WriteTimeout: 15 * time.Second,
		IdleTimeout: 15 * time.Second, MaxHeaderBytes: 8192,
	}
	fmt.Println("手机指纹", pin)
	go func() {
		if e := srv.ServeTLS(ln, "", ""); e != nil && !errors.Is(e, http.ErrServerClosed) {
			fmt.Println("手机服务不可用")
		}
	}()
	return srv, nil
}
