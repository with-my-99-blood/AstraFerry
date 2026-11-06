package main

import (
	"context"
	"log"
	"time"

	"remoteinput/lan-host/internal/privacy"
)

type privacyLease struct {
	cancel context.CancelFunc
	done   chan struct{}
}

func (s *controllerSession) videoFresh() bool {
	last := s.lastVideoFrame.Load()
	return last != 0 && time.Since(s.created)-time.Duration(last) < 2*time.Second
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
		s.desktopWait.Load() || !s.videoFresh() || !ordinaryInputDesktop() {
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
	mode, err := privacy.Start(ctx, s.host.cfg.privacyHelper)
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
	s.privacyLease = nil
	if err != nil && ctx.Err() == nil {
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
