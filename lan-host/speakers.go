package main

import (
	"encoding/json"
	"log"
	"time"

	"remoteinput/lan-host/internal/speakermute"
)

type speakerMuteController interface {
	SetMuted(bool) error
	State() speakermute.State
	Changes() <-chan speakermute.State
	Close() error
}

const independentAudioNotReady = "independent audio is not ready"

func (s *controllerSession) speakerMuteAudioReady() bool {
	if s.host.cfg.audio == nil {
		return true
	}
	last := s.lastAudioSample.Load()
	return s.host.cfg.audio.Independent && s.audioAllowed.Load() && last != 0 &&
		time.Since(s.created)-time.Duration(last) < 2*time.Second
}

func (s *controllerSession) restoreSpeakersIfAudioStops() {
	if s.speakerMuted.Load() && !s.speakerMuteAudioReady() {
		s.requestSpeakerMute(false)
	}
}

func (s *controllerSession) requestSpeakerMute(on bool) {
	if !s.host.cfg.speakerMute {
		s.sendText(s.channels[controlLane], `{"type":"speaker-mute","state":"unavailable","muted":false}`)
		return
	}
	// Device calls run independently of input, heartbeats and media. If a
	// request is still pending, the most recent requested setting wins.
	select {
	case s.speakerRequests <- on:
	default:
		select {
		case <-s.speakerRequests:
		default:
		}
		select {
		case s.speakerRequests <- on:
		default:
		}
	}
}

func (s *controllerSession) runSpeakerMute() {
	s.speakerMuteLoop(func() speakerMuteController { return speakermute.New() }, func(state speakermute.State) {
		s.speakerMuted.Store(state.Muted)
		status := "off"
		reason := ""
		if state.Muted {
			status = "on"
		}
		if state.Error != "" {
			status = "unavailable"
			if state.Error == independentAudioNotReady {
				reason = "audio-not-ready"
			}
			log.Printf("speaker mute: %s", state.Error)
		}
		message, _ := json.Marshal(struct {
			Type   string `json:"type"`
			State  string `json:"state"`
			Muted  bool   `json:"muted"`
			Reason string `json:"reason,omitempty"`
		}{"speaker-mute", status, state.Muted, reason})
		s.sendText(s.channels[controlLane], string(message))
	})
}

func (s *controllerSession) speakerMuteLoop(create func() speakerMuteController, report func(speakermute.State)) {
	var controller speakerMuteController
	var changes <-chan speakermute.State
	defer func() {
		if controller != nil {
			if err := controller.Close(); err != nil {
				log.Printf("restore speaker mute on disconnect: %v", err)
			}
		}
	}()
	for {
		select {
		case <-s.ctx.Done():
			return
		case on := <-s.speakerRequests:
			if s.ctx.Err() != nil {
				return
			}
			if on && !s.speakerMuteAudioReady() {
				state := speakermute.State{}
				if controller != nil {
					state = controller.State()
				}
				state.Error = independentAudioNotReady
				report(state)
				continue
			}
			if controller == nil {
				if !on {
					report(speakermute.State{})
					continue
				}
				controller = create()
				changes = controller.Changes()
			}
			err := controller.SetMuted(on)
			state := controller.State()
			if err != nil {
				state.Error = err.Error()
			}
			report(state)
		case state, ok := <-changes:
			if !ok {
				changes = nil
				continue
			}
			report(state)
		}
	}
}
