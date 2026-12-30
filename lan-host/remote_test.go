package main

import (
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"remoteinput/lan-host/internal/rendezvous"
)

func TestRemoteHostRegistersAndControllerClaimsOnce(t *testing.T) {
	const key = "for-local-rendezvous-registration-test-only"
	server := httptest.NewUnstartedServer(nil)
	defer server.Close()
	origin := "http://" + server.Listener.Addr().String()
	handler, err := rendezvous.New(rendezvous.Config{Origin: origin, EnrollmentKey: key}, nil)
	if err != nil {
		t.Fatal(err)
	}
	server.Config.Handler = handler
	server.Start()
	broker, err := openBroker(origin)
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	cfg := config{video: true, speakerMute: true, virtualScreen: true, systemDesktop: true}
	cfg.capture.Width = 1600
	var invite invitation
	if code, err := broker.register(ctx, "wrong", cfg, &invite); err != nil || code != http.StatusUnauthorized {
		t.Fatalf("invalid key: %d %v", code, err)
	}
	if code, err := broker.post(ctx, "register", key, map[string]bool{"unexpected": true}, nil); err != nil || code != http.StatusBadRequest {
		t.Fatalf("unknown field: %d %v", code, err)
	}
	if code, err := broker.register(ctx, key, cfg, &invite); err != nil || code != 200 || invite.Invite == "" || invite.HostToken == "" {
		t.Fatalf("registration: %d %v", code, err)
	}
	for _, want := range []int{http.StatusOK, http.StatusGone} {
		data, _ := json.Marshal(map[string]string{"invite": invite.Invite})
		r := httptest.NewRequest(http.MethodPost, origin+"/api/relay/claim", strings.NewReader(string(data)))
		r.Header.Set("Origin", origin)
		r.Header.Set("Content-Type", "application/json")
		rec := httptest.NewRecorder()
		handler.ServeHTTP(rec, r)
		if rec.Code != want {
			t.Fatalf("claim: %d want %d", rec.Code, want)
		}
		if want == 200 {
			var claim rendezvous.Claim
			if json.Unmarshal(rec.Body.Bytes(), &claim) != nil || !claim.Video || !claim.SpeakerMute || claim.VideoWidth != 1600 || claim.Ticket == "" {
				t.Fatal("missing advertised features or ticket")
			}
		}
	}
}
