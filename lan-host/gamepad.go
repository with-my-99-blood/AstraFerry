package main

import (
	"encoding/binary"
	"time"
)

// An optional control-channel extension. The Rust keyboard/mouse bridge never
// receives these packets. All driver access belongs to the session input loop.
const (
	padSnapshot = 9
	padDetach   = 10
	padLease    = 450 * time.Millisecond
)

type padReport [12]byte

func (r padReport) atRest() bool {
	if r[2] >= 12 || r[3] >= 12 {
		return false
	}
	r[2], r[3] = 0, 0
	return r == padReport{}
}

type padDevice interface {
	write(padReport) error
	close()
}

func (cfg config) allowGamepad() bool {
	return cfg.gamepad && !cfg.dryRun && !cfg.systemDesktop && padSupported
}

func (f inputFrame) padCommand(epoch uint32) (r padReport, detach, valid bool) {
	if f.lane != controlLane || f.packet[0] != 1 || epoch == 0 || binary.LittleEndian.Uint32(f.packet[2:6]) != epoch {
		return
	}
	switch f.packet[1] {
	case padDetach:
		return r, true, f.size == 6
	case padSnapshot:
		if f.size == 18 && f.packet[7]&0x0c == 0 { // no Guide or reserved bit
			copy(r[:], f.packet[6:])
			valid = true
		}
	}
	return
}

type padSession struct {
	open                 func() (padDevice, error)
	device               padDevice
	last, started, retry time.Time
	ready, waiting       bool
}

func (p *padSession) release() {
	if p.device != nil {
		_ = p.device.write(padReport{})
		p.device.close()
		p.device = nil
	}
	p.ready, p.waiting = false, false
}

// Lost ready replies can trigger duplicate resets. Match the keyboard
// bridge's epoch rules so these retries do not unplug the virtual device.
func (p *padSession) reset(frame inputFrame, epoch uint32) {
	if frame.resetEpoch() > epoch {
		p.release()
	}
}

func (p *padSession) expire(now time.Time) {
	if p.device != nil && now.Sub(p.last) >= padLease {
		p.release()
	}
}

// Windows enumerates the USB target asynchronously. Retry neutral reports on
// the next heartbeat instead of blocking pointer input waiting for PnP.
func (p *padSession) submit(now time.Time, report padReport) string {
	p.expire(now)
	if p.device == nil {
		if now.Before(p.retry) {
			return ""
		}
		// An ordered data channel may deliver held inputs after a network
		// stall. Require a fresh neutral snapshot before reclaiming a slot.
		if !report.atRest() {
			if p.waiting {
				return ""
			}
			p.waiting = true
			return "center"
		}
		p.waiting = false
		device, err := p.open()
		if err != nil {
			p.retry = now.Add(2 * time.Second)
			return "unavailable"
		}
		p.device = device
		p.started = now
	}
	p.last = now
	if !p.ready {
		if err := p.device.write(padReport{}); err != nil {
			if now.Sub(p.started) < 3*time.Second {
				return ""
			}
			p.release()
			p.retry = now.Add(2 * time.Second)
			return "unavailable"
		}
	}
	if err := p.device.write(report); err != nil {
		p.release()
		p.retry = now.Add(2 * time.Second)
		return "unavailable"
	}
	if !p.ready {
		p.ready = true
		return "connected"
	}
	return ""
}
