package main

import (
	"errors"
	"testing"
	"time"
)

type testPad struct {
	reports []padReport
	fail    bool
	closed  bool
}

func (p *testPad) write(r padReport) error {
	if p.fail {
		return errors.New("device lost")
	}
	p.reports = append(p.reports, r)
	return nil
}
func (p *testPad) close() { p.closed = true }

func TestPadWire(t *testing.T) {
	f := inputFrame{size: 18, packet: [maxPacket]byte{1, 9, 77, 0, 0, 0, 0x11, 0x80, 99, 201, 0, 128, 255, 127, 1, 2, 3, 4}}
	want := padReport{0x11, 0x80, 99, 201, 0, 128, 255, 127, 1, 2, 3, 4}
	if r, d, ok := f.padCommand(77); !ok || d || r != want {
		t.Fatal(r, d, ok)
	}
	for _, change := range []func(*inputFrame){
		func(g *inputFrame) { g.lane = motionLane }, func(g *inputFrame) { g.size-- },
		func(g *inputFrame) { g.packet[0]++ }, func(g *inputFrame) { g.packet[1]++ },
		func(g *inputFrame) { g.packet[2]-- }, func(g *inputFrame) { g.packet[7] |= 4 },
		func(g *inputFrame) { g.packet[7] |= 8 },
	} {
		g := f
		change(&g)
		if _, _, ok := g.padCommand(77); ok {
			t.Fatal(g)
		}
	}
	f.packet[1] = 10
	f.size = 6
	if _, d, ok := f.padCommand(77); !ok || !d {
		t.Fatal("detach")
	}
	if _, _, ok := f.padCommand(0); ok {
		t.Fatal("before Ready")
	}
}

func TestPadReleaseAndRetry(t *testing.T) {
	now := time.Now()
	var sink *testPad
	p := padSession{open: func() (padDevice, error) { sink = &testPad{}; return sink, nil }}
	r := padReport{1, 0, 100, 200}
	if p.submit(now, padReport{}) != "connected" || p.submit(now, r) != "" || sink.reports[2] != r {
		t.Fatal("initial")
	}
	p.expire(now.Add(padLease - 1))
	if sink.closed {
		t.Fatal("early")
	}
	p.expire(now.Add(padLease))
	if !sink.closed || sink.reports[3] != (padReport{}) {
		t.Fatal("stuck")
	}
	now = now.Add(time.Second)
	if p.submit(now, r) != "center" || p.submit(now, r) != "" || p.device != nil {
		t.Fatal("held input reopened a stale slot")
	}
	if p.submit(now, padReport{}) != "connected" {
		t.Fatal("neutral did not rearm")
	}
	sink.fail = true
	if p.submit(now, r) != "unavailable" || !sink.closed || p.submit(now, r) != "" || p.device != nil {
		t.Fatal("failure")
	}
	if p.submit(now.Add(2*time.Second), padReport{}) != "connected" {
		t.Fatal("retry")
	}
	p.release()
	p.release()
	if !sink.closed || len(sink.reports) != 3 {
		t.Fatal("duplicate release")
	}
}

func TestPadResetRetries(t *testing.T) {
	sink := &testPad{}
	p := padSession{device: sink, ready: true}
	f := inputFrame{size: 6, packet: [maxPacket]byte{1, 1, 2}}
	p.reset(f, 2)
	p.reset(f, 3)
	if sink.closed || len(sink.reports) != 0 {
		t.Fatal("replayed reset unplugged the controller")
	}
	p.reset(f, 1)
	if !sink.closed || len(sink.reports) != 1 || sink.reports[0] != (padReport{}) {
		t.Fatal("new epoch left input active")
	}
}

func TestPadStartupAndMissingDriver(t *testing.T) {
	now := time.Now()
	attempts := 0
	sink := &testPad{fail: true}
	p := padSession{open: func() (padDevice, error) {
		attempts++
		if attempts == 1 {
			return nil, errors.New("missing bus")
		}
		return sink, nil
	}}
	if p.submit(now, padReport{}) != "unavailable" || p.submit(now.Add(time.Second), padReport{}) != "" || attempts != 1 {
		t.Fatal("driver failure loop")
	}
	now = now.Add(time.Second * 2)
	if p.submit(now, padReport{}) != "" || sink.closed {
		t.Fatal("enumeration failure")
	}
	sink.fail = false
	if p.submit(now.Add(100*time.Millisecond), padReport{}) != "connected" || attempts != 2 {
		t.Fatal("PnP retry")
	}
}

func TestPadPermissions(t *testing.T) {
	for _, cfg := range []config{{}, {gamepad: true, systemDesktop: true}, {gamepad: true, dryRun: true}} {
		if cfg.allowGamepad() {
			t.Fatal("gamepad enabled")
		}
	}
	if (config{gamepad: true}).allowGamepad() != padSupported {
		t.Fatal("opt-in")
	}
}
