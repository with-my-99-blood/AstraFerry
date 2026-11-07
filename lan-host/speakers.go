package main

import (
	"encoding/json"
	"log"

	"remoteinput/lan-host/internal/speakermute"
)

type speakerMuteController interface {
	SetMuted(bool) error
	State() speakermute.State
	Changes() <-chan speakermute.State
	Close() error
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
		status := "off"
		if state.Muted {
			status = "on"
		}
		if state.Error != "" {
			status = "unavailable"
			log.Printf("speaker mute: %s", state.Error)
		}
		message, _ := json.Marshal(struct {
			Type  string `json:"type"`
			State string `json:"state"`
			Muted bool   `json:"muted"`
		}{"speaker-mute", status, state.Muted})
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
