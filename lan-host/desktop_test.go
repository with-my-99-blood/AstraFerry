package main

import (
	"encoding/binary"
	"testing"
	"time"
)

func TestDesktopResumeNeedsCurrentOrderedMarkerAndFreshReset(t *testing.T) {
	gate := desktopGate{state: desktopAvailable}
	now := time.Now()
	reset := func(epoch uint32) inputFrame {
		frame := inputFrame{lane: controlLane, size: 6, packet: [maxPacket]byte{1, 1}}
		binary.LittleEndian.PutUint32(frame.packet[2:6], epoch)
		return frame
	}
	key := inputFrame{lane: controlLane, size: 4, packet: [maxPacket]byte{1, 2}}
	gate.observe(desktopSnapshot{state: desktopProtected}, now)
	if gate.allow(reset(2), 1) || gate.allow(key, 1) {
		t.Fatal("protected desktop accepted input")
	}
	gate.observe(desktopSnapshot{state: desktopElevated, window: 1}, now)
	if gate.allow(reset(2), 1) || !gate.waiting {
		t.Fatal("elevated foreground opened input")
	}
	gate.observe(desktopSnapshot{state: desktopAvailable, window: 2}, now)
	firstResume := gate.resume
	gate.observe(desktopSnapshot{state: desktopProtected}, now)
	gate.observe(desktopSnapshot{state: desktopAvailable, window: 2}, now)
	if gate.allow(inputFrame{resume: firstResume}, 1) || gate.allow(reset(2), 1) {
		t.Fatal("stale resume marker opened input")
	}
	if gate.allow(inputFrame{resume: gate.resume}, 1) || gate.allow(reset(1), 1) || gate.allow(key, 1) {
		t.Fatal("resume marker allowed a stale Reset or ordinary input")
	}
	if !gate.allow(reset(2), 1) {
		t.Fatal("fresh Reset was rejected after the current resume marker")
	}
}

func TestRepeatedInputDenialWaitsForForegroundChange(t *testing.T) {
	gate := desktopGate{state: desktopAvailable}
	now := time.Now()
	app := desktopSnapshot{state: desktopAvailable, window: 1}
	retryDelays := []int{150, 300, 450, 450, 450}
	for _, delayMillis := range retryDelays {
		retry := time.Duration(delayMillis) * time.Millisecond
		gate.reject(app, now)
		gate.observe(app, now.Add(retry-time.Millisecond))
		if gate.state != desktopBlocked || !gate.waiting {
			t.Fatal("SendInput denial did not pause control before retry")
		}
		now = now.Add(retry)
		gate.observe(app, now)
		if gate.state != desktopAvailable || !gate.waiting || gate.resumeSeen {
			t.Fatal("transient SendInput denial did not promptly request an ordered resume")
		}
	}
	gate.reject(app, now)
	now = now.Add(5 * time.Second)
	gate.observe(app, now)
	if gate.state != desktopBlocked {
		t.Fatal("host kept retrying input into a repeatedly denied foreground")
	}
	gate.observe(desktopSnapshot{state: desktopAvailable, window: 2}, now)
	if gate.state != desktopAvailable || !gate.waiting || gate.resume == 0 {
		t.Fatal("a new foreground did not request an ordered resume")
	}
}
