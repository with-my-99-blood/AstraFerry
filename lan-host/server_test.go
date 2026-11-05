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
