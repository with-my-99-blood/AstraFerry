package main

import (
	"context"
	"encoding/binary"
	"slices"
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

func TestVirtualOutputSurvivesWindowsPauseButStillRestoresOnFailure(t *testing.T) {
	var w privacyWatch
	if !w.restore(desktopProtected, false, true, time.Second, 0) {
		t.Fatal("ordinary curtain must close")
	}
	if w.restore(desktopProtected, true, true, 2*time.Second, 0) ||
		w.restore(desktopProtected, true, false, 2*time.Minute, 0) {
		t.Fatal("lock released virtual output")
	}
	if w.restore(desktopAvailable, true, false, 121*time.Second, 0) ||
		w.restore(desktopAvailable, true, false, 128*time.Second, 0) {
		t.Fatal("no grace for capture restart")
	}
	if !w.restore(desktopAvailable, true, false, 130*time.Second, 0) {
		t.Fatal("failed capture kept physical output off")
	}
	w.restore(desktopProtected, true, false, 131*time.Second, 0)
	w.restore(desktopAvailable, true, false, 132*time.Second, 0)
	w.restore(desktopAvailable, true, true, 133*time.Second, 0)
	if !w.restore(desktopAvailable, true, false, 136*time.Second, 0) {
		t.Fatal("first good frame did not clear grace")
	}
	if w.restore(desktopAvailable, true, false, 137*time.Second, 140*time.Second) {
		t.Fatal("mode-switch grace ignored")
	}
}

func TestLockHintDoesNotGrantInput(t *testing.T) {
	gate := desktopGate{state: desktopAvailable}
	key := inputFrame{lane: controlLane, size: 4, packet: [maxPacket]byte{1, 2}}
	for _, locked := range []bool{false, true, false} {
		gate.observe(desktopSnapshot{state: desktopProtected, locked: locked}, time.Now())
		if gate.locked != locked || !gate.waiting || gate.allow(key, 1) {
			t.Fatal("lock status must not reopen input")
		}
	}
	gate.observe(desktopSnapshot{state: desktopAvailable}, time.Now())
	if gate.locked || gate.allow(key, 1) {
		t.Fatal("unlock still requires a fresh reset")
	}
}

func TestSystemDesktopProbeTransitionsAcrossDefaultAndWinlogon(t *testing.T) {
	now := time.Unix(1000, 0)
	var currentName string
	var receivesInput bool
	var sessionLocked bool
	lockChecks := 0

	probe := newSystemDesktopProbe(
		func() (string, bool) { return currentName, receivesInput },
		func() (bool, bool) {
			lockChecks++
			return sessionLocked, true
		},
		func() time.Time { return now },
	)

	gate := desktopGate{state: desktopAvailable, announcedState: desktopAvailable}
	key := inputFrame{lane: controlLane, size: 4, packet: [maxPacket]byte{1, 2}}

	// Default -> Winlogon -> Default stays continuously available and reports desktop name.
	for _, step := range []struct {
		raw  string
		want string
	}{
		{"Default", `WinSta0\Default`},
		{"Winlogon", `WinSta0\Winlogon`},
		{"winlogon", `WinSta0\Winlogon`},
		{"default", `WinSta0\Default`},
	} {
		currentName, receivesInput = step.raw, true
		snap := probe()
		if snap.state != desktopAvailable || snap.desktop != step.want {
			t.Fatalf("raw=%q: got %+v, want available %q", step.raw, snap, step.want)
		}
		gate.observe(snap, now)
		if gate.state != desktopAvailable || gate.waiting || !gate.allow(key, 1) {
			t.Fatalf("system desktop paused unexpectedly on %q: gate=%+v", step.raw, gate)
		}
	}

	// Momentary transition or disconnected session (!receivesInput) pauses with lock hint,
	// throttles WTS checks to 1s, and auto-recovers as soon as Winlogon becomes active.
	currentName, receivesInput, sessionLocked = "Winlogon", false, true
	snap := probe()
	if snap.state != desktopProtected || !snap.locked || snap.desktop != "" || lockChecks != 1 {
		t.Fatalf("expected protected+locked snapshot when !receivesInput, got %+v (checks=%d)", snap, lockChecks)
	}
	gate.observe(snap, now)
	if gate.state != desktopProtected || !gate.locked || !gate.waiting || gate.allow(key, 1) {
		t.Fatalf("gate did not pause on !receivesInput: %+v", gate)
	}

	// Within 1 second, lock status check is throttled.
	now = now.Add(500 * time.Millisecond)
	currentName, receivesInput = "Screen-saver", true
	snap = probe()
	if snap.state != desktopProtected || !snap.locked || lockChecks != 1 {
		t.Fatalf("unknown desktop should remain protected with cached lock status, got %+v (checks=%d)", snap, lockChecks)
	}

	// Recover straight onto Winlogon.
	now = now.Add(600 * time.Millisecond)
	currentName, receivesInput = "Winlogon", true
	snap = probe()
	if snap.state != desktopAvailable || snap.desktop != `WinSta0\Winlogon` {
		t.Fatalf("did not recover on Winlogon: %+v", snap)
	}
	gate.observe(snap, now)
	if gate.state != desktopAvailable || gate.locked || !gate.waiting || gate.resume == 0 {
		t.Fatalf("recovery from protected did not request ordered resume: %+v", gate)
	}
}

func TestSystemDesktopGateClearsDenialsOnDesktopSwitch(t *testing.T) {
	gate := desktopGate{state: desktopAvailable}
	now := time.Now()
	defaultSnap := desktopSnapshot{state: desktopAvailable, desktop: `WinSta0\Default`}
	for range maxDesktopDenials {
		gate.reject(defaultSnap, now)
	}
	now = now.Add(5 * time.Second)
	gate.observe(defaultSnap, now)
	if gate.state != desktopBlocked {
		t.Fatalf("expected blocked after repeated denials, got %s", gate.state)
	}

	winlogonSnap := desktopSnapshot{state: desktopAvailable, desktop: `WinSta0\Winlogon`}
	gate.observe(winlogonSnap, now)
	if gate.state != desktopAvailable || gate.failures != 0 || !gate.waiting || gate.resume == 0 {
		t.Fatalf("switching desktop did not clear repeated denial block: %+v", gate)
	}
}

func TestCanonicalSystemDesktopAndBridgeArgs(t *testing.T) {
	for _, tc := range []struct {
		in   string
		want string
		ok   bool
	}{
		{"Default", `WinSta0\Default`, true},
		{"default", `WinSta0\Default`, true},
		{"Winlogon", `WinSta0\Winlogon`, true},
		{"WINLOGON", `WinSta0\Winlogon`, true},
		{"Screen-saver", "", false},
		{"", "", false},
	} {
		got, ok := canonicalSystemDesktop(tc.in)
		if got != tc.want || ok != tc.ok {
			t.Fatalf("canonicalSystemDesktop(%q) = (%q, %v), want (%q, %v)", tc.in, got, ok, tc.want, tc.ok)
		}
	}

	for _, tc := range []struct {
		dryRun, follow bool
		want           []string
	}{
		{false, false, nil},
		{false, true, []string{"--follow-desktop"}},
		{true, false, []string{"--dry-run"}},
		{true, true, []string{"--dry-run"}},
	} {
		got := bridgeArgs(tc.dryRun, tc.follow)
		if !slices.Equal(got, tc.want) {
			t.Fatalf("bridgeArgs(%v, %v) = %v, want %v", tc.dryRun, tc.follow, got, tc.want)
		}
	}
}

func TestControllerSessionDesktopAndDisplayGrace(t *testing.T) {
	s := newControllerSession(&hostService{lifetime: context.Background()})
	if got := s.currentDesktop(); got != `WinSta0\Default` {
		t.Fatalf("initial desktop = %q, want WinSta0\\Default", got)
	}
	s.activeDesktop.Store(`WinSta0\Winlogon`)
	if got := s.currentDesktop(); got != `WinSta0\Winlogon` {
		t.Fatalf("updated desktop = %q, want WinSta0\\Winlogon", got)
	}
	s.extendDisplayGrace(8 * time.Second)
	longGrace := s.displayGrace.Load()
	s.extendDisplayGrace(3 * time.Second)
	if got := s.displayGrace.Load(); got != longGrace {
		t.Fatalf("extendDisplayGrace shortened grace from %d to %d", longGrace, got)
	}
	if s.persistentPrivacy() {
		t.Fatal("ordinary overlay session should not be persistentPrivacy")
	}
	s.host.cfg.systemDesktop = true
	if !s.persistentPrivacy() {
		t.Fatal("systemDesktop session should persist privacy curtain across desktop transitions")
	}
	s.host.cfg.systemDesktop = false
	s.host.cfg.virtualScreen = true
	if !s.persistentPrivacy() {
		t.Fatal("virtualScreen session should persist privacy across desktop transitions")
	}
}
