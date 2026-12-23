package main

import (
	"context"
	"crypto/sha256"
	"crypto/tls"
	"crypto/x509"
	"encoding/base64"
	"net"
	"net/http"
	"net/http/httptest"
	"net/netip"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestMobileCertificatePinSurvivesRestart(t *testing.T) {
	dir := t.TempDir()
	first, pin, err := mobileCertificate(dir)
	if err != nil {
		t.Fatal(err)
	}
	_, again, err := mobileCertificate(dir)
	if err != nil || pin != again {
		t.Fatal("mobile identity changed", err)
	}
	leaf, err := x509.ParseCertificate(first.Certificate[0])
	if err != nil {
		t.Fatal(err)
	}
	hash := sha256.Sum256(leaf.RawSubjectPublicKeyInfo)
	if len(pin) != 43 || base64.RawURLEncoding.EncodeToString(hash[:]) != pin {
		t.Fatal("pin mismatch")
	}
	_, other, err := mobileCertificate(t.TempDir())
	if err != nil || other == pin {
		t.Fatal("unexpected shared key", err)
	}
}

func TestMobileSingleUseAndRevocation(t *testing.T) {
	dir := t.TempDir()
	h := &hostService{lifetime: context.Background(), bindIP: netip.MustParseAddr("127.0.0.1")}
	handler := h.mobileHandler(dir)
	invite := strings.Repeat("A", 43)
	device := strings.Repeat("B", 43)
	pending := filepath.Join(dir, deviceHash(invite)+".invite")
	saved := filepath.Join(dir, deviceHash(device)+".device")
	post := func(path, token string, secure bool, want int) {
		t.Helper()
		r := httptest.NewRequest("POST", "http://localhost:8767/api/"+path, strings.NewReader("{}"))
		if secure {
			r.TLS = &tls.ConnectionState{}
		}
		r.RemoteAddr = "127.0.0.1:4567"
		r.Header.Set("Content-Type", "application/json")
		r.Header.Set("Authorization", "Bearer "+token)
		r.Header.Set("X-Device-Key", device)
		w := httptest.NewRecorder()
		handler.ServeHTTP(w, r)
		if w.Code != want {
			t.Fatalf("%s: got %d want %d", path, w.Code, want)
		}
	}
	post("offer", device, true, http.StatusUnauthorized)
	if err := os.WriteFile(pending, []byte("phone"), 0600); err != nil {
		t.Fatal(err)
	}
	past := time.Now().Add(-3 * time.Minute)
	if err := os.Chtimes(pending, past, past); err != nil {
		t.Fatal(err)
	}
	post("pair", invite, true, 401)
	if err := os.Chtimes(pending, time.Now(), time.Now()); err != nil {
		t.Fatal(err)
	}
	post("pair", invite, false, 403)
	post("pair", invite, true, 204)
	post("pair", invite, true, 401)
	post("offer", invite, true, 401)
	post("windows-login", invite, true, 401)
	post("windows-login", device, true, 403)
	post("offer", device, true, 400) // authenticated; invalid SDP
	s := newControllerSession(h)
	s.device = saved
	go s.watchHeartbeat()
	if err := os.Remove(saved); err != nil {
		t.Fatal(err)
	}
	select {
	case <-s.ctx.Done():
	case <-time.After(2 * time.Second):
		t.Fatal("revocation didn't close active peer")
	}
	post("offer", device, true, 401)
}

func TestAdaptiveRateBounds(t *testing.T) {
	for _, limit := range []int{100, 600, 2500, 5000, 12000, 20000} {
		current := limit
		for i := 0; i < 25; i++ {
			current = adjustRate(current, limit, -1)
		}
		if current != min(700, limit) {
			t.Fatal(current)
		}
		for i := 0; i < 30; i++ {
			current = adjustRate(current, limit, 1)
		}
		if current != limit {
			t.Fatal(current)
		}
	}
}

func TestLoginIsNeverAdvertisedOnOtherNetworks(t *testing.T) {
	for _, addr := range []string{"127.0.0.1", "10.126.126.2", "10.0.0.1", "192.168.1.1", "::1", "100.64.0.2"} {
		if meshLoginReady(netip.MustParseAddr(addr)) {
			t.Fatal(addr)
		}
	}
}

func TestMeshLoginRangeMatchesFirewall(t *testing.T) {
	for i := 0; i < 256; i++ {
		ip := netip.AddrFrom4([4]byte{10, 126, 126, byte(i)})
		if meshPhone(ip) != (i >= 2 && i <= 254) {
			t.Fatal(ip)
		}
	}
	for _, address := range []string{"10.126.125.2", "192.168.0.2", "fd00::2", "::1"} {
		if meshPhone(netip.MustParseAddr(address)) {
			t.Fatal(address)
		}
	}
}

func TestWindowsLoginHandoffRequiresVerifiedServiceAndMesh(t *testing.T) {
	dir := t.TempDir()
	token := strings.Repeat("C", 43)
	file := filepath.Join(dir, deviceHash(token)+".device")
	if err := os.WriteFile(file, []byte("phone"), 0600); err != nil {
		t.Fatal(err)
	}
	h := &hostService{bindIP: netip.MustParseAddr("10.126.126.1")}
	adapterUp := true
	handler := h.mobileHandlerWithLoginCheck(dir, func(local netip.Addr) bool {
		return adapterUp && local == h.bindIP
	})
	post := func(client, destination string, expected int) {
		t.Helper()
		r := httptest.NewRequest("POST", "https://example.test/api/windows-login", nil)
		r.RemoteAddr = client + ":4567"
		r.Header.Set("Authorization", "Bearer "+token)
		addr := &net.TCPAddr{IP: net.ParseIP(destination), Port: 8767}
		r = r.WithContext(context.WithValue(r.Context(), http.LocalAddrContextKey, addr))
		w := httptest.NewRecorder()
		handler.ServeHTTP(w, r)
		if w.Code != expected {
			t.Fatalf("login %s to %s got %d, want %d", client, destination, w.Code, expected)
		}
	}
	post("10.126.126.2", "10.126.126.1", 403)
	h.cfg.meshLogin = true
	post("10.126.126.2", "10.126.126.1", 204)
	post("10.126.126.2", "192.168.1.10", 403)
	post("192.168.1.2", "10.126.126.1", 403)
	adapterUp = false
	post("10.126.126.2", "10.126.126.1", 403)
	adapterUp = true
	if err := os.Remove(file); err != nil {
		t.Fatal(err)
	}
	post("10.126.126.2", "10.126.126.1", 401)
}

func TestMobileDevicesDirOverrideAndStartMobile(t *testing.T) {
	customDir := filepath.Join(t.TempDir(), "custom-devices")
	if got := mobileDevicesDir(customDir); got != customDir {
		t.Fatalf("mobileDevicesDir(custom) = %q, want %q", got, customDir)
	}
	wantDefault := filepath.Join(os.Getenv("LOCALAPPDATA"), "RemoteInput", "devices")
	if got := mobileDevicesDir(""); got != wantDefault {
		t.Fatalf("mobileDevicesDir(\"\") = %q, want %q", got, wantDefault)
	}

	h := &hostService{lifetime: context.Background(), bindIP: netip.MustParseAddr("127.0.0.1")}
	if _, err := h.startMobile(netip.MustParseAddrPort("127.0.0.1:18765"), "relative/devices"); err == nil {
		t.Fatal("startMobile accepted relative devices directory")
	}

	// Pick a free ephemeral port where port+1 can bind on loopback.
	var srv *http.Server
	var mobilePort uint16
	var startErr error
	for range 10 {
		probe, err := net.Listen("tcp4", "127.0.0.1:0")
		if err != nil {
			t.Fatal(err)
		}
		port := probe.Addr().(*net.TCPAddr).Port
		_ = probe.Close()
		if port <= 1 || port >= 65535 {
			continue
		}
		baseAddr := netip.AddrPortFrom(netip.MustParseAddr("127.0.0.1"), uint16(port-1))
		srv, startErr = h.startMobile(baseAddr, customDir)
		if startErr == nil {
			mobilePort = uint16(port)
			break
		}
	}
	if startErr != nil || srv == nil {
		t.Fatalf("startMobile with custom --devices-dir failed: %v", startErr)
	}
	t.Cleanup(func() { _ = srv.Close() })

	keyPath := filepath.Join(customDir, "mobile.key")
	if _, err := os.Stat(keyPath); err != nil {
		t.Fatalf("expected mobile.key in custom devices dir %q: %v", customDir, err)
	}

	_, expectedPin, err := mobileCertificate(customDir)
	if err != nil {
		t.Fatal(err)
	}
	var gotPin string
	client := &http.Client{
		Timeout: 3 * time.Second,
		Transport: &http.Transport{
			TLSClientConfig: &tls.Config{
				InsecureSkipVerify: true,
				VerifyPeerCertificate: func(rawCerts [][]byte, _ [][]*x509.Certificate) error {
					leaf, err := x509.ParseCertificate(rawCerts[0])
					if err != nil {
						return err
					}
					sum := sha256.Sum256(leaf.RawSubjectPublicKeyInfo)
					gotPin = base64.RawURLEncoding.EncodeToString(sum[:])
					return nil
				},
			},
		},
	}
	url := "https://" + netip.AddrPortFrom(netip.MustParseAddr("127.0.0.1"), mobilePort).String() + "/api/info"
	resp, err := client.Get(url)
	if err != nil {
		t.Fatalf("GET %s failed: %v", url, err)
	}
	_ = resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("GET %s status = %d, want 200", url, resp.StatusCode)
	}
	if gotPin != expectedPin {
		t.Fatalf("TLS certificate pin = %q, want %q from custom devices dir", gotPin, expectedPin)
	}
}
