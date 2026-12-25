package main

import (
	"context"
	"log"
	"time"

	"remoteinput/lan-host/internal/privacy"
)

// Only the established display lease survives the intentional pause in
// capture. Input and media remain governed independently by desktopGate.
// Cancellation, lost heartbeats and explicit off always release the lease.
type privacyWatch struct {
	paused      bool
	resumeUntil time.Duration
}

func (w *privacyWatch) restore(state desktopState, virtual, fresh bool, elapsed, grace time.Duration) bool {
	if state == desktopProtected {
		w.paused = virtual
		return !virtual
	}
	if w.paused {
		w.paused = false
		w.resumeUntil = elapsed + 8*time.Second
	}
	if fresh {
		w.resumeUntil = 0
	}
	return !fresh && elapsed > max(grace, w.resumeUntil)
}

type privacyLease struct {
	cancel context.CancelFunc
	done   chan struct{}
}

func (s *controllerSession) videoFresh() bool {
	last := s.lastVideoFrame.Load()
	return last != 0 && time.Since(s.created)-time.Duration(last) < 2*time.Second
}

func (s *controllerSession) persistentPrivacy() bool {
	return s.host.cfg.virtualScreen || s.host.cfg.systemDesktop
}

func (s *controllerSession) setPrivacy(on bool) {
	s.privacyMu.Lock()
	defer s.privacyMu.Unlock()
	channel := s.channels[controlLane]
	if !on {
		if s.privacyLease != nil {
			s.privacyLease.cancel()
		} else {
			s.sendText(channel, `{"type":"privacy","state":"off"}`)
		}
		return
	}
	if s.privacyLease != nil {
		return
	}
	if s.host.cfg.privacyHelper == "" || !s.live.Load() ||
		s.desktopWait.Load() || !s.videoFresh() || !inputDesktopReady(s.host.cfg.systemDesktop) {
		s.sendText(channel, `{"type":"privacy","state":"unavailable"}`)
		return
	}
	ctx, cancel := context.WithCancel(s.ctx)
	lease := &privacyLease{cancel: cancel, done: make(chan struct{})}
	s.privacyLease = lease
	go s.runPrivacy(ctx, lease)
}

func (s *controllerSession) runPrivacy(ctx context.Context, lease *privacyLease) {
	defer close(lease.done)
	defer lease.cancel()
	channel := s.channels[controlLane]
	start := privacy.Start
	if s.host.cfg.virtualScreen {
		start = privacy.StartVirtual
		s.displayGrace.Store(int64(time.Since(s.created) + 8*time.Second))
	} else if s.host.cfg.systemDesktop {
		start = privacy.StartSystemDesktop
		s.extendDisplayGrace(5 * time.Second)
	}
	mode, err := start(ctx, s.host.cfg.privacyHelper)
	if s.host.cfg.virtualScreen {
		s.displayChanged.Store(true)
	}
	if err == nil {
		if ctx.Err() == nil {
			s.sendText(channel, `{"type":"privacy","state":"on"}`)
		}
		select {
		case <-ctx.Done():
			mode.Close()
		case <-mode.Done():
		}
		err = mode.Err()
		mode.Close()
	}
	s.privacyMu.Lock()
	if s.host.cfg.virtualScreen {
		s.displayChanged.Store(true)
		s.displayGrace.Store(0)
	}
	s.privacyLease = nil
	if err != nil && (ctx.Err() == nil || s.host.cfg.virtualScreen) {
		log.Printf("privacy screen: %v", err)
		s.sendText(channel, `{"type":"privacy","state":"unavailable"}`)
	} else {
		s.sendText(channel, `{"type":"privacy","state":"off"}`)
	}
	s.privacyMu.Unlock()
}

func (s *controllerSession) stopPrivacy() {
	s.privacyMu.Lock()
	defer s.privacyMu.Unlock()
	if s.privacyLease != nil {
		s.privacyLease.cancel()
	}
}

func (s *controllerSession) closePrivacy() {
	s.privacyMu.Lock()
	lease := s.privacyLease
	if lease != nil {
		lease.cancel()
	}
	s.privacyMu.Unlock()
	if lease != nil {
		<-lease.done
	}
}

func (s *controllerSession) hasPrivacy() bool {
	s.privacyMu.Lock()
	defer s.privacyMu.Unlock()
	return s.privacyLease != nil
}
