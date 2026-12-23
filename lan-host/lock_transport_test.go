package main

import (
	"context"
	"encoding/json"
	"fmt"
	"net"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/pion/webrtc/v4"
)

// Exercise the production control channel and watchdog over loopback.
// There is no video source, audio capture, input bridge or Windows login.
func TestLockPauseOnLoopback(t *testing.T) {
	if testing.Short() {
		t.Skip("requires a pause longer than controllerSilence")
	}
	ctx, cancel := context.WithTimeout(t.Context(), 30*time.Second)
	defer cancel()
	s := newControllerSession(&hostService{lifetime: ctx})
	check := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	var engine webrtc.SettingEngine
	engine.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4})
	engine.SetIncludeLoopbackCandidate(true)
	engine.SetIPFilter(net.IP.IsLoopback)
	engine.SetRemoteIPFilter(net.IP.IsLoopback)
	api := webrtc.NewAPI(webrtc.WithSettingEngine(engine))
	client, err := api.NewPeerConnection(webrtc.Configuration{})
	check(err)
	defer client.Close()
	server, err := api.NewPeerConnection(webrtc.Configuration{})
	check(err)
	defer server.Close()
	defer s.cancel(nil)
	server.OnDataChannel(s.bindChannel)
	control, err := client.CreateDataChannel("input-control-v1", nil)
	check(err)
	opened := make(chan struct{})
	control.OnOpen(func() { close(opened) })
	ordered, retries := false, uint16(0)
	_, err = client.CreateDataChannel("input-motion-v1", &webrtc.DataChannelInit{Ordered: &ordered, MaxRetransmits: &retries})
	check(err)

	messages := make(chan string, 16)
	control.OnMessage(func(m webrtc.DataChannelMessage) {
		select {
		case messages <- string(m.Data):
		case <-ctx.Done():
		}
	})
	await := func(ready <-chan struct{}) {
		t.Helper()
		select {
		case <-ready:
		case <-s.ctx.Done():
			t.Fatal(context.Cause(s.ctx))
		}
	}
	exchange := func(from, to *webrtc.PeerConnection, desc webrtc.SessionDescription) {
		t.Helper()
		gathering := webrtc.GatheringCompletePromise(from)
		check(from.SetLocalDescription(desc))
		await(gathering)
		check(to.SetRemoteDescription(*from.LocalDescription()))
	}
	offer, err := client.CreateOffer(nil)
	check(err)
	exchange(client, server, offer)
	answer, err := server.CreateAnswer(nil)
	check(err)
	exchange(server, client, answer)
	await(s.ready)
	await(opened)

	receive := func() string {
		t.Helper()
		select {
		case msg := <-messages:
			return msg
		case <-s.ctx.Done():
			t.Fatal(context.Cause(s.ctx))
		case <-time.After(3 * time.Second):
			t.Fatal("control channel did not respond")
		}
		return ""
	}
	ping := func() {
		t.Helper()
		check(control.SendText("ping"))
		if msg := receive(); msg != "pong" {
			t.Fatalf("expected heartbeat, got %q", msg)
		}
	}
	ping()
	s.live.Store(true)
	go s.watchHeartbeat()
	gate := desktopGate{state: desktopAvailable, announcedState: desktopAvailable}
	report := func(state desktopState, locked bool) {
		t.Helper()
		gate.observe(desktopSnapshot{state: state, locked: locked}, time.Now())
		s.reportDesktop(&gate)
		var reply struct {
			Type   string
			State  desktopState
			Locked bool
			Resume uint32
		}
		check(json.Unmarshal([]byte(receive()), &reply))
		if reply.Type != "desktop" || reply.State != state || reply.Locked != locked || reply.Resume != gate.resume {
			t.Fatalf("unexpected desktop event: %+v", reply)
		}
	}
	report(desktopProtected, false)
	report(desktopProtected, true)
	// A non-reset marker must be discarded and never replayed after unlock.
	check(control.Send([]byte{1, 0}))
	pause := time.Now()
	for time.Since(pause) < controllerSilence+3*time.Second {
		select {
		case <-s.ctx.Done():
			t.Fatal(context.Cause(s.ctx))
		case <-time.After(time.Second):
		}
		ping()
	}
	if len(s.control) != 0 || !s.desktopWait.Load() {
		t.Fatal("input not isolated during the pause")
	}
	report(desktopAvailable, false)
	if gate.resume == 0 || !gate.waiting {
		t.Fatal("desktop resumed without a handshake")
	}
	check(control.SendText(fmt.Sprintf("desktop-ready:%d", gate.resume)))
	check(control.Send([]byte{1, 1, 2, 0, 0, 0}))
	ping() // The ordered channel has processed both messages.
	if len(s.control) != 2 {
		t.Fatalf("expected two resume messages, got %d", len(s.control))
	}
	marker, reset := <-s.control, <-s.control
	if gate.allow(marker, 1) || reset.resetEpoch() != 2 || !gate.allow(reset, 1) {
		t.Fatal("failed to resynchronize the same connection")
	}
	t.Logf("same peer retained for %.1fs, fresh reset accepted after pause", time.Since(pause).Seconds())
}

// Waiting on Windows must not prolong a silent or revoked session.
func TestLockPauseStillEnforcesDisconnects(t *testing.T) {
	for _, tc := range []struct{ name, want string }{
		{"silent", "no heartbeat"},
		{"revoked", "device revoked"},
	} {
		t.Run(tc.name, func(t *testing.T) {
			s := newControllerSession(&hostService{lifetime: t.Context()})
			defer s.cancel(nil)
			s.desktopWait.Store(true)
			if tc.name == "revoked" {
				s.device = filepath.Join(t.TempDir(), "removed.device")
				s.noteActivity()
			} else {
				// Model a previous ping beyond the silence budget without sleeping.
				s.created = time.Now().Add(-controllerSilence - time.Second)
				s.lastContact.Store(1)
			}
			go s.watchHeartbeat()
			select {
			case <-s.ctx.Done():
				if err := context.Cause(s.ctx); !strings.Contains(err.Error(), tc.want) {
					t.Fatal(err)
				}
			case <-time.After(3 * time.Second):
				t.Fatal("paused connection was not released")
			}
		})
	}
}
