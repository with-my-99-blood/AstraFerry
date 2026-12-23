package main

import (
	"fmt"
	"strings"
	"time"

	"github.com/pion/webrtc/v4"
)

const (
	desktopProbeInterval = 150 * time.Millisecond
	maxDesktopRetryDelay = 450 * time.Millisecond
	maxDesktopDenials    = 6
)

type desktopState string

const (
	desktopAvailable desktopState = "available"
	desktopProtected desktopState = "protected"
	desktopElevated  desktopState = "elevated"
	desktopBlocked   desktopState = "blocked"
)

type desktopSnapshot struct {
	locked  bool
	state   desktopState
	window  uintptr
	desktop string
}

func canonicalSystemDesktop(name string) (string, bool) {
	switch {
	case strings.EqualFold(name, "Default"):
		return `WinSta0\Default`, true
	case strings.EqualFold(name, "Winlogon"):
		return `WinSta0\Winlogon`, true
	default:
		return "", false
	}
}

func inputDesktopReady(systemDesktop bool) bool {
	if !systemDesktop {
		return ordinaryInputDesktop()
	}
	name, receivesInput := activeInputDesktop()
	if !receivesInput {
		return false
	}
	_, ok := canonicalSystemDesktop(name)
	return ok
}

func newSystemDesktopProbe(
	active func() (string, bool),
	lockStatus func() (bool, bool),
	nowFn func() time.Time,
) func() desktopSnapshot {
	var locked bool
	var nextCheck time.Time
	return func() desktopSnapshot {
		name, receivesInput := active()
		if receivesInput {
			if desktop, ok := canonicalSystemDesktop(name); ok {
				nextCheck = time.Time{}
				return desktopSnapshot{state: desktopAvailable, desktop: desktop}
			}
		}
		if now := nowFn(); !now.Before(nextCheck) {
			locked, _ = lockStatus()
			nextCheck = now.Add(time.Second)
		}
		return desktopSnapshot{state: desktopProtected, locked: locked}
	}
}

// This gate belongs to the single input loop. A resume marker on the ordered
// control channel prevents controls queued before the pause from being replayed.
type desktopGate struct {
	state           desktopState
	waiting         bool
	resume          uint32
	resumeSeen      bool
	failedWindow    uintptr
	failedDesktop   string
	failures        int
	retryAfter      time.Time
	locked          bool
	announcedLocked bool
	announcedState  desktopState
	announcedToken  uint32
}

func (g *desktopGate) observe(snapshot desktopSnapshot, now time.Time) {
	state := snapshot.state
	g.locked = state == desktopProtected && snapshot.locked
	if state != desktopAvailable || snapshot.window != g.failedWindow || snapshot.desktop != g.failedDesktop {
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
		if snapshot.window != g.failedWindow || snapshot.desktop != g.failedDesktop {
			g.failures = 0
		}
		g.failedWindow = snapshot.window
		g.failedDesktop = snapshot.desktop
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

func (s *controllerSession) reportDesktop(gate *desktopGate) {
	if gate.waiting && !s.desktopWait.Swap(true) {
		fmt.Println("控制已暂停")
		s.drainMotion()
		if s.lastContact.Load() == 0 {
			s.noteActivity()
		}
	}
	if gate.state == gate.announcedState && gate.resume == gate.announcedToken && gate.locked == gate.announcedLocked {
		return
	}
	channel := s.channels[controlLane]
	if channel.ReadyState() != webrtc.DataChannelStateOpen {
		return
	}
	gate.announcedState, gate.announcedToken = gate.state, gate.resume
	gate.announcedLocked = gate.locked
	if gate.state == desktopAvailable {
		s.sendText(channel, fmt.Sprintf(`{"type":"desktop","state":"available","resume":%d}`, gate.resume))
	} else {
		s.sendText(channel, fmt.Sprintf(`{"type":"desktop","state":"%s","locked":%t}`, gate.state, gate.locked))
	}
}
