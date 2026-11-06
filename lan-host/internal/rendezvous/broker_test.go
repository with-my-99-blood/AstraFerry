package rendezvous

import (
	"bytes"
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"
)

func TestInvitationExchangesExactlyOneOfferAndAnswer(t *testing.T) {
	const origin = "https://pair.example.test"
	const key = "host-test-enrollment-key-not-for-deployment"
	const windowsIP, mobileIP = "192.0.2.11", "198.51.100.22"
	handler, err := New(Config{
		Origin: origin + ":443", EnrollmentKey: key,
		STUNURLs: []string{"stun:stun.example.test:3478"},
		TURNURLs: []string{"turn:turn.example.test:3478?transport=udp"}, TURNSecret: "turn-test-secret-not-for-deployment",
	}, nil)
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()
	request := func(path, from, bearerToken string, payload any) *httptest.ResponseRecorder {
		var body []byte
		if payload != nil {
			body, _ = json.Marshal(payload)
		}
		req := httptest.NewRequestWithContext(ctx, http.MethodPost, origin+"/api/relay/"+path, bytes.NewReader(body))
		req.RemoteAddr = from + ":50000"
		if payload != nil {
			req.Header.Set("Content-Type", "application/json")
		}
		if from == mobileIP {
			req.Header.Set("Origin", origin)
		}
		if bearerToken != "" {
			req.Header.Set("Authorization", "Bearer "+bearerToken)
		}
		response := httptest.NewRecorder()
		handler.ServeHTTP(response, req)
		return response
	}
	assertCode := func(response *httptest.ResponseRecorder, status int) {
		t.Helper()
		if response.Code != status {
			t.Fatalf("got %d, want %d: %s", response.Code, status, response.Body.String())
		}
	}
	assertCode(request("register", windowsIP, "", HostInfo{Video: true}), http.StatusUnauthorized)
	registered := request("register", windowsIP, key, HostInfo{Video: true})
	assertCode(registered, http.StatusOK)
	var registration Registration
	if err := json.Unmarshal(registered.Body.Bytes(), &registration); err != nil || len(registration.Invite) != 14 {
		t.Fatalf("invalid registration: %v", err)
	}
	claimBody := map[string]string{"invite": strings.ReplaceAll(strings.ToLower(registration.Invite), "-", "")}
	claimed := request("claim", mobileIP, "", claimBody)
	assertCode(claimed, http.StatusOK)
	var claim Claim
	if err := json.Unmarshal(claimed.Body.Bytes(), &claim); err != nil || len(claim.ICEServers) != 2 || !claim.Video {
		t.Fatalf("invalid claim response: %v", err)
	}
	assertCode(request("claim", mobileIP, "", claimBody), http.StatusGone)
	offer := Description{Type: "offer", SDP: "example mobile offer"}
	assertCode(request("offer", windowsIP, claim.Ticket, offer), http.StatusGone)
	assertCode(request("poll", windowsIP, claim.Ticket, nil), http.StatusGone)
	delivered := make(chan *httptest.ResponseRecorder, 1)
	go func() { delivered <- request("offer", mobileIP, claim.Ticket, offer) }()
	polled := request("poll", windowsIP, registration.HostToken, nil)
	assertCode(polled, http.StatusOK)
	var pending PendingOffer
	if err := json.Unmarshal(polled.Body.Bytes(), &pending); err != nil || pending.Offer != offer || len(pending.ICEServers) != 2 {
		t.Fatalf("invalid host offer response: %v", err)
	}
	if pending.ICEServers[1].Username == claim.ICEServers[1].Username || pending.ICEServers[1].Credential == claim.ICEServers[1].Credential {
		t.Fatal("host and controller received the same TURN credentials")
	}
	answer := Description{Type: "answer", SDP: "example host answer"}
	assertCode(request("answer", windowsIP, registration.HostToken, answer), http.StatusNoContent)
	select {
	case response := <-delivered:
		assertCode(response, http.StatusOK)
		var got Description
		if err := json.Unmarshal(response.Body.Bytes(), &got); err != nil || got != answer {
			t.Fatalf("invalid forwarded answer: %v", err)
		}
	case <-ctx.Done():
		t.Fatal("browser never received answer")
	}
	assertCode(request("offer", mobileIP, claim.Ticket, offer), http.StatusGone)
	assertCode(request("poll", windowsIP, registration.HostToken, nil), http.StatusGone)
}
