package main

import (
	"os"
	"testing"
	"time"
)

func TestSessionLockHintOnOrdinaryDesktop(t *testing.T) {
	if !ordinaryInputDesktop() {
		t.Skip("no interactive desktop")
	}
	locked, known := sessionLockStatus()
	if !known {
		t.Skip("session state unavailable")
	}
	if locked && ordinaryInputDesktop() {
		t.Fatal("ordinary desktop reported locked")
	}
}

// This test only observes the current Windows session. It does not call
// LockWorkStation, open a capture device, start a bridge, or send any input.
func TestObserveManualLockCycle(t *testing.T) {
	if os.Getenv("REMOTE_TEST_MANUAL_LOCK") != "1" {
		t.Skip("opt-in local Win+L observation")
	}
	locked, known := sessionLockStatus()
	if !known || locked || !ordinaryInputDesktop() {
		t.Fatal("start in the unlocked interactive Windows session with WTS status available")
	}
	gate := desktopGate{state: desktopAvailable}
	start := time.Now()
	observed := false
	previous := "ordinary"
	t.Log("READY: observing lock state for up to 180 seconds")
	for time.Since(start) < 180*time.Second {
		time.Sleep(desktopProbeInterval)
		now := time.Now()
		ordinary := ordinaryInputDesktop()
		locked, known = sessionLockStatus()
		status := "ordinary"
		snapshot := desktopSnapshot{state: desktopAvailable}
		if !ordinary {
			snapshot = desktopSnapshot{state: desktopProtected, locked: known && locked}
			status = "protected"
			if snapshot.locked {
				status = "locked"
			}
		} else if !known || locked {
			// The two read-only queries may straddle a desktop transition.
			continue
		}
		gate.observe(snapshot, now)
		if previous != status {
			t.Logf("elapsed=%s state=%s waiting=%t", now.Sub(start).Round(time.Millisecond), status, gate.waiting)
			previous = status
		}
		if !ordinary && !gate.waiting {
			t.Fatal("input should be paused")
		}
		if status == "locked" {
			observed = true
		}
		if observed && ordinary {
			if !gate.waiting || gate.resume == 0 {
				t.Fatal("missing fresh resume handshake")
			}
			t.Log("Observed local lock and local unlock. A controller must still resynchronize.")
			return
		}
	}
	t.Fatal("no complete lock and local unlock observed during the window")
}
