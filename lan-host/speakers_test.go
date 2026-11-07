package main

import (
	"context"
	"errors"
	"testing"
	"time"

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
