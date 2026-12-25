package main

import (
	"context"
	"encoding/json"
	"fmt"
	"log"
	"net/http"
	"time"

	"github.com/pion/webrtc/v4"
	"remoteinput/lan-host/internal/capture"
)

func adjustRate(old, ceiling int, change int32) int {
	if change < 0 {
		return min(ceiling, max(700, old*2/3))
	}
	return min(ceiling, old+max(250, old/4))
}

type desktopMedia struct {
	retryAt time.Time
	cancel  context.CancelFunc
	done    <-chan error
	stopped bool
	failed  bool
	resume  bool
}

func (v *desktopMedia) update(s *controllerSession, wanted bool, kind string, run func(context.Context) error) {
	if !wanted {
		if v.cancel != nil && !v.stopped {
			v.stopped, v.resume = true, true
			v.cancel()
		}
		v.failed = false
	}
	if v.done != nil {
		select {
		case err := <-v.done:
			v.cancel()
			v.cancel, v.done = nil, nil
			if !v.stopped && s.ctx.Err() == nil {
				log.Printf("%s capture stopped: %v", kind, err)
				v.failed, v.resume = true, true
				v.retryAt = time.Now().Add(4 * time.Second)
				// GDI can stop just before the next lock notification. For virtual
				// output or dual-desktop system curtains, the freshness watchdog
				// distinguishes a desktop transition pause from failure.
				if kind == "video" && !s.persistentPrivacy() {
					s.stopPrivacy()
				}
				s.sendText(s.channels[controlLane], fmt.Sprintf(`{"type":"%s","state":"unavailable"}`, kind))
			}
		default:
		}
	}
	if kind == "video" && v.failed && time.Now().After(v.retryAt) {
		v.failed = false
	}
	if wanted && !v.failed && v.done == nil && s.ctx.Err() == nil {
		ctx, cancel := context.WithCancel(s.ctx)
		done := make(chan error, 1)
		v.cancel, v.done, v.stopped = cancel, done, false
		go func() { done <- run(ctx) }()
		if v.resume {
			v.resume = false
			s.sendText(s.channels[controlLane], fmt.Sprintf(`{"type":"%s","state":"available"}`, kind))
		}
	}
}

func (v *desktopMedia) close() {
	if v.cancel != nil {
		v.cancel()
		<-v.done
	}
}

func (s *controllerSession) attachVideoTrack(peer *webrtc.PeerConnection, videoConfig capture.Config) (int, error) {
	if err := preferSelectedVideoCodec(peer, videoConfig.CodecCapability()); err != nil {
		return http.StatusBadRequest, err
	}
	cfg := videoConfig
	s.targetKbps.Store(int32(cfg.BitrateKbps))
	cfg.TargetKbps = func() int { return int(s.targetKbps.Load()) }
	if s.host.cfg.systemDesktop {
		cfg.Desktop = s.currentDesktop
	}
	cfg.OnFrame = func() { s.lastVideoFrame.Store(int64(time.Since(s.created))) }
	cfg.OnEncoder = func(encoder string) {
		log.Printf("video encoder: %s (%s), target %dpx/%dfps/%dkbps", encoder, cfg.CodecName(), cfg.Width, cfg.FPS, cfg.TargetKbps())
		message, _ := json.Marshal(struct {
			Type    string `json:"type"`
			Encoder string `json:"encoder"`
			Codec   string `json:"codec"`
			Kbps    int    `json:"kbps"`
		}{"video-config", encoder, cfg.CodecName(), cfg.TargetKbps()})
		s.sendText(s.channels[controlLane], string(message))
	}
	var err error
	s.video, err = capture.AddTrack(peer, cfg)
	if err != nil {
		return http.StatusInternalServerError, err
	}
	return http.StatusOK, nil
}

func (s *controllerSession) attachAudioTrack(peer *webrtc.PeerConnection) (int, error) {
	cfg := *s.host.cfg.audio
	cfg.OnSample = func() { s.lastAudioSample.Store(int64(time.Since(s.created))) }
	var err error
	s.audio, err = cfg.AddTrack(peer)
	if err != nil {
		return http.StatusInternalServerError, err
	}
	return http.StatusOK, nil
}

func (s *controllerSession) syncMedia(video, sound *desktopMedia, gate *desktopGate, nextChange *time.Time) {
	mediaAllowed := gate.state != desktopProtected &&
		s.channels[controlLane].ReadyState() == webrtc.DataChannelStateOpen
	if s.video != nil {
		if s.displayChanged.Swap(false) {
			video.update(s, false, "video", s.video)
		}
		if change := s.quality.Swap(0); change != 0 && mediaAllowed && gate.state == desktopAvailable &&
			time.Now().After(*nextChange) && s.videoFresh() && int64(time.Since(s.created)) > s.displayGrace.Load() {
			old := int(s.targetKbps.Load())
			if target := adjustRate(old, s.host.cfg.capture.BitrateKbps, change); old != target {
				s.targetKbps.Store(int32(target))
				if s.hasPrivacy() {
					s.displayGrace.Store(int64(time.Since(s.created) + 3*time.Second))
				}
				// Restart just the encoder. Keep the same RTP track, peer and input epoch.
				video.update(s, false, "video", s.video)
				*nextChange = time.Now().Add(12 * time.Second)
			}
		}
		// An elevated window can still be viewed. The protected desktop
		// itself must stay out of the stream.
		video.update(s, mediaAllowed && (s.live.Load() || gate.state != desktopAvailable), "video", s.video)
	}
	if s.audio != nil {
		wanted := mediaAllowed && s.live.Load()
		sound.update(s, wanted, "audio", s.audio)
		s.audioAllowed.Store(wanted && !sound.failed)
	}
	// Restore local output if independent phone capture fails or pauses.
	s.restoreSpeakersIfAudioStops()
}

func (s *controllerSession) handleDesktopSwitch(snap desktopSnapshot, currentDesktop *string, video *desktopMedia) {
	if !s.host.cfg.systemDesktop || snap.desktop == "" || snap.desktop == *currentDesktop {
		return
	}
	*currentDesktop = snap.desktop
	s.activeDesktop.Store(snap.desktop)
	s.drainMotion()
	if s.hasPrivacy() {
		s.extendDisplayGrace(5 * time.Second)
	}
	if s.video != nil {
		video.update(s, false, "video", s.video)
	}
}
