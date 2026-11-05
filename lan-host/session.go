package main

import (
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"log"
	"sync"
	"sync/atomic"
	"time"

	"github.com/pion/webrtc/v4"
)

const (
	controlLane byte = iota
	motionLane
)

const maxPacket = 18

type inputFrame struct {
	lane   byte
	size   byte
	packet [maxPacket]byte
}

type controllerSession struct {
	host   *hostService
	ctx    context.Context
	cancel context.CancelCauseFunc
	done   chan struct{}
	peer   *webrtc.PeerConnection
	video  func(context.Context) error

	channelsMu sync.Mutex
	channels   [2]*webrtc.DataChannel
	ready      chan struct{}
	sendMu     sync.Mutex
	control    chan inputFrame
	motion     chan inputFrame
	created    time.Time
	lastPing   atomic.Int64
	inFlight   atomic.Int64
	live       atomic.Bool
}

func newControllerSession(h *hostService) *controllerSession {
	ctx, cancel := context.WithCancelCause(h.lifetime)
	return &controllerSession{
		host: h, ctx: ctx, cancel: cancel, done: make(chan struct{}),
		ready: make(chan struct{}), control: make(chan inputFrame, 64),
		motion: make(chan inputFrame, 8), created: time.Now(),
	}
}

func (s *controllerSession) stop(reason string) {
	s.cancel(errors.New(reason))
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
	channel.OnClose(func() { s.stop("input channel closed") })
	channel.OnError(func(_ error) { s.stop("input channel error") })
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
			s.lastPing.Store(int64(time.Since(s.created)))
			s.sendText(channel, "pong")
		case "bye":
			s.stop("controller disconnected")
		default:
			s.stop("unexpected control message")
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
	if lane == controlLane {
		select {
		case s.control <- frame:
		default:
			s.stop("control queue overflow")
		}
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
	go s.watchHeartbeat()
	select {
	case <-s.ready:
	case <-s.ctx.Done():
		return
	}
	if s.ctx.Err() != nil {
		return
	}
	bridge, err := startBridge(s.ctx, s.host.cfg.bridge, s.host.cfg.dryRun)
	if err != nil {
		log.Printf("start input bridge: %v", err)
		s.stop("input bridge could not start")
		return
	}
	var video sync.WaitGroup
	defer func() {
		s.cancel(nil)
		_ = s.peer.Close()
		if err := bridge.close(); err != nil {
			s.host.quarantine(err)
		}
		video.Wait()
		log.Printf("controller disconnected: %v", context.Cause(s.ctx))
	}()
	for s.ctx.Err() == nil {
		frame, ok := s.nextFrame(bridge.done)
		if !ok || s.ctx.Err() != nil {
			return
		}
		s.inFlight.Store(int64(time.Since(s.created)))
		status, err := bridge.exchange(frame)
		s.inFlight.Store(0)
		if err != nil {
			s.stop("input bridge connection failed")
			return
		}
		switch status {
		case 0: // Applied
		case 1: // Ignored duplicate or stale packet.
			continue
		case 2:
			if frame.lane == motionLane {
				continue
			}
			s.stop("invalid control packet")
			return
		default:
			s.stop("input bridge rejected the session")
			return
		}
		if frame.lane != controlLane || frame.size != 6 || frame.packet[1] != 1 {
			continue
		}
		epoch := binary.LittleEndian.Uint32(frame.packet[2:6])
		s.sendText(s.channels[controlLane], fmt.Sprintf(`{"type":"ready","epoch":%d}`, epoch))
		if !s.live.Load() {
			s.lastPing.CompareAndSwap(0, int64(time.Since(s.created)))
			s.live.Store(true)
			if s.video != nil && s.ctx.Err() == nil {
				video.Add(1)
				go func() {
					defer video.Done()
					if err := s.video(s.ctx); err != nil {
						log.Printf("capture stopped: %v", err)
						s.stop("desktop capture failed")
					}
				}()
			}
		}
	}
}

func (s *controllerSession) nextFrame(bridgeDone <-chan struct{}) (inputFrame, bool) {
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
	case frame := <-s.control:
		return frame, true
	case frame := <-s.motion:
		return frame, true
	}
}

func (s *controllerSession) watchHeartbeat() {
	tick := time.NewTicker(250 * time.Millisecond)
	defer tick.Stop()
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
			if !s.live.Load() {
				if elapsed > 15*time.Second {
					s.stop("controller did not initialize input")
					return
				}
				continue
			}
			if elapsed-time.Duration(s.lastPing.Load()) > 5*time.Second {
				s.stop("controller heartbeat timed out")
				return
			}
		}
	}
}
