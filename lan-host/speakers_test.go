package main

import (
	"context"
	"errors"
	"testing"
	"time"

	"remoteinput/lan-host/internal/audio"
	"remoteinput/lan-host/internal/speakermute"
)

type fakeSpeakerMute struct {
	state   speakermute.State
	changes chan speakermute.State
	closed  chan struct{}
	fail    bool
}

func (f *fakeSpeakerMute) SetMuted(on bool) error {
	if f.fail {
		return errors.New("fake device unavailable")
	}
	f.state = speakermute.State{Enabled: on, Muted: on}
	return nil
}
func (f *fakeSpeakerMute) State() speakermute.State          { return f.state }
func (f *fakeSpeakerMute) Changes() <-chan speakermute.State { return f.changes }
func (f *fakeSpeakerMute) Close() error                      { close(f.closed); return nil }

func TestSpeakerMuteSessionRestoresOnDisconnect(t *testing.T) {
	s := newControllerSession(&hostService{lifetime: context.Background()})
	fake := &fakeSpeakerMute{changes: make(chan speakermute.State, 1), closed: make(chan struct{})}
	reports := make(chan speakermute.State, 8)
	done := make(chan struct{})
	created := make(chan struct{}, 1)
	go func() {
		defer close(done)
		s.speakerMuteLoop(func() speakerMuteController { created <- struct{}{}; return fake }, func(state speakermute.State) { reports <- state })
	}()
	t.Cleanup(func() { s.cancel(nil); <-done })
	read := func() speakermute.State {
		t.Helper()
		select {
		case state := <-reports:
			return state
		case <-time.After(time.Second):
			t.Fatal("speaker status timed out")
			return speakermute.State{}
		}
	}
	// Merely connecting, and restoring before enabling, must not touch Windows.
	s.speakerRequests <- false
	if read().Muted || len(created) != 0 {
		t.Fatal("inactive session opened a speaker device")
	}
	s.speakerRequests <- true
	if state := read(); !state.Muted || state.Error != "" {
		t.Fatalf("mute not acknowledged: %+v", state)
	}
	<-created
	// Physical device changes can update the phone without a new request.
	fake.changes <- speakermute.State{Error: "device removed", Muted: true}
	if state := read(); state.Error == "" || !state.Muted {
		t.Fatal("device change lost the pending restore state")
	}
	s.speakerRequests <- false
	if read().Muted {
		t.Fatal("explicit restore was not acknowledged")
	}
	s.speakerRequests <- true
	read()
	s.cancel(errors.New("controller lost"))
	select {
	case <-fake.closed:
	case <-time.After(time.Second):
		t.Fatal("disconnect did not close speaker controller")
	}
}

func TestSpeakerMuteReportsFailureAndKeepsWorkerAlive(t *testing.T) {
	s := newControllerSession(&hostService{lifetime: context.Background()})
	fake := &fakeSpeakerMute{changes: make(chan speakermute.State), closed: make(chan struct{}), fail: true}
	reports := make(chan speakermute.State, 2)
	done := make(chan struct{})
	go func() {
		defer close(done)
		s.speakerMuteLoop(func() speakerMuteController { return fake }, func(state speakermute.State) { reports <- state })
	}()
	t.Cleanup(func() { s.cancel(nil); <-done })
	for range 2 {
		s.speakerRequests <- true
		select {
		case state := <-reports:
			if state.Error == "" || state.Muted {
				t.Fatalf("device failure reported as success: %+v", state)
			}
		case <-time.After(time.Second):
			t.Fatal("speaker worker stopped handling requests")
		}
	}
}

func TestSpeakerMuteRequiresLiveIndependentPhoneAudio(t *testing.T) {
	s := newControllerSession(&hostService{lifetime: context.Background(), cfg: config{
		speakerMute: true, audio: &audio.Config{},
	}})
	defer s.cancel(nil)
	s.created = time.Now().Add(-3 * time.Second)
	s.lastAudioSample.Store(int64(time.Since(s.created)))
	s.audioAllowed.Store(true)
	if s.speakerMuteAudioReady() {
		t.Fatal("endpoint capture was treated as independent")
	}
	s.host.cfg.audio.Independent = true
	if !s.speakerMuteAudioReady() {
		t.Fatal("fresh independent audio was rejected")
	}
	s.speakerMuted.Store(true)
	s.restoreSpeakersIfAudioStops()
	if len(s.speakerRequests) != 0 {
		t.Fatal("healthy independent audio restored the speakers unexpectedly")
	}
	s.audioAllowed.Store(false)
	s.restoreSpeakersIfAudioStops()
	if on := <-s.speakerRequests; on {
		t.Fatal("audio pause enabled mute instead of restoring it")
	}
	s.audioAllowed.Store(true)
	s.lastAudioSample.Store(1)
	if s.speakerMuteAudioReady() {
		t.Fatal("stalled independent audio was treated as live")
	}
	s.restoreSpeakersIfAudioStops()
	if on := <-s.speakerRequests; on {
		t.Fatal("stalled audio did not restore local output")
	}
}

func TestSpeakerMuteDoesNotTouchEndpointWhenIndependentAudioIsMissing(t *testing.T) {
	s := newControllerSession(&hostService{lifetime: context.Background(), cfg: config{audio: &audio.Config{}}})
	reports := make(chan speakermute.State, 1)
	done := make(chan struct{})
	go func() {
		defer close(done)
		s.speakerMuteLoop(func() speakerMuteController {
			panic("mute must not open an endpoint without independent audio")
		}, func(state speakermute.State) { reports <- state })
	}()
	t.Cleanup(func() { s.cancel(nil); <-done })
	s.speakerRequests <- true
	select {
	case state := <-reports:
		if state.Error != independentAudioNotReady || state.Muted {
			t.Fatalf("unsafe mute request was not rejected: %+v", state)
		}
	case <-time.After(time.Second):
		t.Fatal("unsafe mute request was not answered")
	}
}
