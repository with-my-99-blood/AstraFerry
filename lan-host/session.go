package main

import (
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"log"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"github.com/pion/webrtc/v4"
)

const (
	controlLane byte = iota
	motionLane
)

const (
	maxPacket            = 18
	controllerSilence    = 7 * time.Second
	desktopProbeInterval = 150 * time.Millisecond
	maxDesktopRetryDelay = 450 * time.Millisecond
	maxDesktopDenials    = 6
)

type inputFrame struct {
	lane   byte
	size   byte
	packet [maxPacket]byte
	resume uint32
}

func (f inputFrame) resetEpoch() uint32 {
	if f.lane != controlLane || f.size != 6 || f.packet[0] != 1 || f.packet[1] != 1 {
		return 0
	}
	return binary.LittleEndian.Uint32(f.packet[2:6])
}

type desktopState string

const (
	desktopAvailable desktopState = "available"
	desktopProtected desktopState = "protected"
	desktopElevated  desktopState = "elevated"
	desktopBlocked   desktopState = "blocked"
)

type desktopSnapshot struct {
	state  desktopState
	window uintptr
}

// This gate belongs to the single input loop. A resume marker on the ordered
// control channel prevents controls queued before the pause from being replayed.
type desktopGate struct {
	state          desktopState
	waiting        bool
	resume         uint32
	resumeSeen     bool
	failedWindow   uintptr
	failures       int
	retryAfter     time.Time
	announcedState desktopState
	announcedToken uint32
}

func (g *desktopGate) observe(snapshot desktopSnapshot, now time.Time) {
	state := snapshot.state
	if state != desktopAvailable || snapshot.window != g.failedWindow {
		g.failures = 0
	}
	if state == desktopAvailable && g.failures > 0 &&
		(g.failures >= maxDesktopDenials || now.Before(g.retryAfter)) {
		state = desktopBlocked
	}
	if g.state == state {
		return
	}
	g.state = state
	g.resumeSeen = false
	if state == desktopAvailable {
		g.resume++
	} else {
		g.waiting = true
	}
}

func (g *desktopGate) reject(snapshot desktopSnapshot, now time.Time) {
	if snapshot.state == desktopAvailable {
		if snapshot.window != g.failedWindow {
			g.failures = 0
		}
		g.failedWindow = snapshot.window
		g.failures++
		// Retry a fresh Reset promptly when Windows has just changed focus.
		// Repeated denials still require a different foreground window.
		retryDelay := min(time.Duration(g.failures)*desktopProbeInterval, maxDesktopRetryDelay)
		g.retryAfter = now.Add(retryDelay)
	}
	g.observe(snapshot, now)
}

func (g *desktopGate) allow(frame inputFrame, epoch uint32) bool {
	if frame.resume != 0 {
		if g.state == desktopAvailable && g.waiting && frame.resume == g.resume {
			g.resumeSeen = true
		}
		return false
	}
	if g.state != desktopAvailable {
		return false
	}
	return !g.waiting || (g.resumeSeen && frame.resetEpoch() > epoch)
}

type controllerSession struct {
	host   *hostService
	ctx    context.Context
	cancel context.CancelCauseFunc
	done   chan struct{}
	peer   *webrtc.PeerConnection
	video  func(context.Context) error
	audio  func(context.Context) error

	channelsMu      sync.Mutex
	channels        [2]*webrtc.DataChannel
	ready           chan struct{}
	sendMu          sync.Mutex
	control         chan inputFrame
	motion          chan inputFrame
	created         time.Time
	lastContact     atomic.Int64
	inFlight        atomic.Int64
	live            atomic.Bool
	desktopWait     atomic.Bool
	lastVideoFrame  atomic.Int64
	lastAudioSample atomic.Int64
	audioAllowed    atomic.Bool
	speakerMuted    atomic.Bool
	privacyMu       sync.Mutex
	privacyLease    *privacyLease
	speakerRequests chan bool
}

func newControllerSession(h *hostService) *controllerSession {
	ctx, cancel := context.WithCancelCause(h.lifetime)
	return &controllerSession{
		host: h, ctx: ctx, cancel: cancel, done: make(chan struct{}),
		ready: make(chan struct{}), control: make(chan inputFrame, 64),
		motion: make(chan inputFrame, 8), created: time.Now(),
		speakerRequests: make(chan bool, 1),
	}
}

func (s *controllerSession) stop(reason string) {
	s.cancel(errors.New(reason))
}

func (s *controllerSession) noteActivity() {
	now := int64(time.Since(s.created))
	for previous := s.lastContact.Load(); previous < now; previous = s.lastContact.Load() {
		if s.lastContact.CompareAndSwap(previous, now) {
			return
		}
	}
}

// Called exactly once, after the bridge has exited and released held input.
func (s *controllerSession) finish() {
	s.cancel(nil)
	if s.peer != nil {
		_ = s.peer.Close()
	}
	s.host.mu.Lock()
	s.host.active = nil
	close(s.done)
	s.host.mu.Unlock()
}

func (s *controllerSession) bindChannel(channel *webrtc.DataChannel) {
	lane, ok := identifyLane(channel)
	if !ok {
		s.stop("invalid input channel options")
		return
	}
	s.channelsMu.Lock()
	defer s.channelsMu.Unlock()
	if s.channels[lane] != nil {
		s.stop("duplicate input channel")
		return
	}
	s.channels[lane] = channel
	channel.OnClose(func() { s.stop("input channel closed: " + channel.Label()) })
	channel.OnError(func(err error) { s.stop(fmt.Sprintf("%s: %v", channel.Label(), err)) })
	limit := 480
	if lane == controlLane {
		limit = 192
	}
	start, count := time.Now(), 0
	// Pion invokes OnMessage serially for a single DataChannel.
	channel.OnMessage(func(message webrtc.DataChannelMessage) {
		if now := time.Now(); now.Sub(start) >= time.Second {
			start, count = now, 0
		}
		count++
		if count > limit {
			if lane == controlLane {
				s.stop("control input rate exceeded")
			}
			return
		}
		s.onMessage(lane, channel, message)
	})
	if s.channels[controlLane] != nil && s.channels[motionLane] != nil {
		close(s.ready)
	}
}

func identifyLane(channel *webrtc.DataChannel) (byte, bool) {
	if channel.Negotiated() || channel.Protocol() != "" || channel.MaxPacketLifeTime() != nil {
		return 0, false
	}
	retries := channel.MaxRetransmits()
	switch channel.Label() {
	case "input-control-v1":
		return controlLane, channel.Ordered() && retries == nil
	case "input-motion-v1":
		return motionLane, !channel.Ordered() && retries != nil && *retries == 0
	default:
		return 0, false
	}
}

func (s *controllerSession) onMessage(lane byte, channel *webrtc.DataChannel, message webrtc.DataChannelMessage) {
	if s.ctx.Err() != nil {
		return
	}
	if message.IsString {
		if lane != controlLane {
			return
		}
		switch string(message.Data) {
		case "ping":
			s.noteActivity()
			s.sendText(channel, "pong")
		case "bye":
			s.stop("controller disconnected")
		case "launch-game":
			if s.live.Load() && !s.desktopWait.Load() {
				go func() {
					state := s.host.cfg.game.launch(s.ctx)
					s.sendText(channel, fmt.Sprintf(`{"type":"game","state":"%s"}`, state))
				}()
			} else {
				s.sendText(channel, `{"type":"game","state":"unavailable"}`)
			}
		case "privacy-on":
			s.setPrivacy(true)
		case "privacy-off":
			s.setPrivacy(false)
		case "speaker-mute-on":
			s.requestSpeakerMute(true)
		case "speaker-mute-off":
			s.requestSpeakerMute(false)
		default:
			text, marker := strings.CutPrefix(string(message.Data), "desktop-ready:")
			value, err := strconv.ParseUint(text, 10, 32)
			if !marker || err != nil || value == 0 {
				s.stop("unexpected control message")
				return
			}
			if s.desktopWait.Load() {
				s.queueControl(inputFrame{resume: uint32(value)})
			}
		}
		return
	}
	if len(message.Data) < 2 || len(message.Data) > maxPacket {
		if lane == controlLane {
			s.stop("invalid control frame length")
		}
		return
	}
	frame := inputFrame{lane: lane, size: byte(len(message.Data))}
	copy(frame.packet[:], message.Data)
	if s.desktopWait.Load() && frame.resetEpoch() == 0 {
		return
	}
	if lane == controlLane {
		s.queueControl(frame)
		return
	}
	select {
	case s.motion <- frame:
	default:
		// Keep fresh deltas if the input injector briefly falls behind.
		select {
		case <-s.motion:
		default:
		}
		select {
		case s.motion <- frame:
		default:
		}
	}
}

func (s *controllerSession) queueControl(frame inputFrame) {
	select {
	case s.control <- frame:
	default:
		s.stop("control queue overflow")
	}
}

func (s *controllerSession) sendText(channel *webrtc.DataChannel, message string) {
	s.sendMu.Lock()
	defer s.sendMu.Unlock()
	if s.ctx.Err() != nil {
		return
	}
	if channel.BufferedAmount() > 4096 {
		s.stop("controller is not reading replies")
		return
	}
	if err := channel.SendText(message); err != nil {
		s.stop("could not send control reply")
	}
}

func (s *controllerSession) run() {
	defer s.finish()
	defer func() {
		log.Printf("controller disconnected: %v", context.Cause(s.ctx))
	}()
	go s.watchHeartbeat()
	select {
	case <-s.ready:
	case <-s.ctx.Done():
		return
	}
	if s.ctx.Err() != nil {
		return
	}
	speakersDone := make(chan struct{})
	go func() {
		defer close(speakersDone)
		s.runSpeakerMute()
	}()
	defer func() { s.cancel(nil); <-speakersDone }()
	bridge, err := startBridge(s.ctx, s.host.cfg.bridge, s.host.cfg.dryRun)
	if err != nil {
		log.Printf("start input bridge: %v", err)
		s.stop("input bridge could not start")
		return
	}
	var video, sound desktopMedia
	defer func() {
		s.cancel(nil)
		s.closePrivacy()
		_ = s.peer.Close()
		if err := bridge.close(); err != nil {
			s.host.quarantine(err)
		}
		video.close()
		sound.close()
	}()
	gate := desktopGate{state: desktopAvailable, announcedState: desktopAvailable}
	probe := func() desktopSnapshot { return desktopSnapshot{state: desktopAvailable} }
	if !s.host.cfg.dryRun {
		probe = newDesktopProbe()
	}
	tick := time.NewTicker(desktopProbeInterval)
	defer tick.Stop()
	gate.observe(probe(), time.Now())
	var activeEpoch uint32
	for s.ctx.Err() == nil {
		s.reportDesktop(&gate)
		if s.host.cfg.privacyHelper != "" && (gate.state == desktopProtected || !s.videoFresh()) {
			s.stopPrivacy()
		}
		mediaAllowed := gate.state != desktopProtected &&
			s.channels[controlLane].ReadyState() == webrtc.DataChannelStateOpen
		if s.video != nil {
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
		frame, ok := s.nextFrame(bridge.done, tick.C)
		if !ok || s.ctx.Err() != nil {
			return
		}
		if frame.size == 0 && frame.resume == 0 {
			gate.observe(probe(), time.Now())
			continue
		}
		if !gate.allow(frame, activeEpoch) {
			continue
		}
		// Do not inject into a protected desktop even if Windows switched
		// between monitor ticks.
		if !s.host.cfg.dryRun && !ordinaryInputDesktop() {
			gate.observe(desktopSnapshot{state: desktopProtected}, time.Now())
			continue
		}
		s.inFlight.Store(int64(time.Since(s.created)))
		status, err := bridge.exchange(frame)
		s.inFlight.Store(0)
		if err != nil {
			s.stop(fmt.Sprintf("input bridge connection failed: %v", err))
			return
		}
		resetEpoch := frame.resetEpoch()
		switch status {
		case 0: // Applied
			s.noteActivity()
			if resetEpoch == 0 {
				gate.failures = 0
			}
		case 1:
			// A retry of the last reset only needs another acknowledgment.
			// Stale motion and older resets do not extend the input lease.
			if resetEpoch == 0 || resetEpoch != activeEpoch {
				continue
			}
			s.noteActivity()
		case 2:
			if frame.lane == motionLane {
				continue
			}
			s.stop(fmt.Sprintf("invalid control packet (opcode %d, length %d)", frame.packet[1], frame.size))
			return
		case 4: // SendInput temporarily denied an operation.
			gate.reject(probe(), time.Now())
			continue
		default:
			s.stop("input bridge rejected the session")
			return
		}
		if resetEpoch == 0 {
			continue
		}
		activeEpoch = resetEpoch
		gate.waiting = false
		s.live.Store(true)
		s.desktopWait.Store(false)
		s.sendText(s.channels[controlLane], fmt.Sprintf(`{"type":"ready","epoch":%d}`, activeEpoch))
	}
}

func (s *controllerSession) reportDesktop(gate *desktopGate) {
	if gate.waiting && !s.desktopWait.Swap(true) && s.lastContact.Load() == 0 {
		s.noteActivity()
	}
	if gate.state == gate.announcedState && gate.resume == gate.announcedToken {
		return
	}
	channel := s.channels[controlLane]
	if channel.ReadyState() != webrtc.DataChannelStateOpen {
		return
	}
	gate.announcedState, gate.announcedToken = gate.state, gate.resume
	if gate.state == desktopAvailable {
		s.sendText(channel, fmt.Sprintf(`{"type":"desktop","state":"available","resume":%d}`, gate.resume))
	} else {
		s.sendText(channel, fmt.Sprintf(`{"type":"desktop","state":"%s"}`, gate.state))
	}
}

type desktopMedia struct {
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
				if kind == "video" {
					s.stopPrivacy()
				}
				s.sendText(s.channels[controlLane], fmt.Sprintf(`{"type":"%s","state":"unavailable"}`, kind))
			}
		default:
		}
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

func (s *controllerSession) nextFrame(bridgeDone <-chan struct{}, tick <-chan time.Time) (inputFrame, bool) {
	select {
	case <-tick:
		return inputFrame{}, true
	default:
	}
	select {
	case frame := <-s.control:
		return frame, true
	default:
	}
	select {
	case <-s.ctx.Done():
		return inputFrame{}, false
	case <-bridgeDone:
		s.stop("input bridge exited")
		return inputFrame{}, false
	case <-tick:
		return inputFrame{}, true
	case frame := <-s.control:
		return frame, true
	case frame := <-s.motion:
		return frame, true
	}
}

func (s *controllerSession) watchHeartbeat() {
	tick := time.NewTicker(250 * time.Millisecond)
	defer tick.Stop()
	waitingSince := time.Now()
	for {
		select {
		case <-s.ctx.Done():
			return
		case now := <-tick.C:
			elapsed := now.Sub(s.created)
			if started := s.inFlight.Load(); started != 0 && elapsed-time.Duration(started) > 2*time.Second {
				s.stop("input bridge response timed out")
				return
			}
			if !s.desktopWait.Load() && !s.live.Load() {
				if now.Sub(waitingSince) > 15*time.Second {
					s.stop("controller did not initialize input")
					return
				}
				continue
			}
			if elapsed-time.Duration(s.lastContact.Load()) > controllerSilence {
				s.stop("controller timed out: no heartbeat or accepted input")
				return
			}
		}
	}
}
