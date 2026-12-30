package main

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log"
	"net/http"
	"net/netip"
	"net/url"
	"os"
	"time"

	"remoteinput/lan-host/internal/rendezvous"

	"github.com/pion/webrtc/v4"
)

type brokerClient struct {
	base   *url.URL
	local  bool
	client *http.Client
}

type invitation struct {
	Invite    string `json:"invite"`
	HostToken string `json:"hostToken"`
	ExpiresAt int64  `json:"expiresAt"`
}

type pendingOffer struct {
	Offer      webrtc.SessionDescription `json:"offer"`
	ICEServers []webrtc.ICEServer        `json:"iceServers"`
}

func openBroker(rawURL string) (brokerClient, error) {
	base, err := url.Parse(rawURL)
	if err != nil || base.Host == "" || base.Hostname() == "" || base.User != nil ||
		(base.Path != "" && base.Path != "/") || base.RawQuery != "" || base.Fragment != "" {
		return brokerClient{}, errors.New("--relay must be a rendezvous service origin, for example https://pair.example.com")
	}
	ip, _ := netip.ParseAddr(base.Hostname())
	loopback := ip.IsLoopback() || base.Hostname() == "localhost"
	if base.Scheme != "https" && !(base.Scheme == "http" && loopback) {
		return brokerClient{}, errors.New("rendezvous requires HTTPS except on loopback for local testing")
	}
	base.Path = ""
	return brokerClient{
		base: base, local: loopback,
		client: &http.Client{Timeout: 23 * time.Second, CheckRedirect: func(*http.Request, []*http.Request) error {
			return http.ErrUseLastResponse
		}},
	}, nil
}

func (b brokerClient) post(ctx context.Context, operation, credential string, body, result any) (int, error) {
	var data []byte
	if body != nil {
		var err error
		data, err = json.Marshal(body)
		if err != nil {
			return 0, err
		}
	}
	endpoint := b.base.JoinPath("api", "relay", operation)
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, endpoint.String(), bytes.NewReader(data))
	if err != nil {
		return 0, err
	}
	req.Header.Set("Authorization", "Bearer "+credential)
	if body != nil {
		req.Header.Set("Content-Type", "application/json")
	}
	res, err := b.client.Do(req)
	if err != nil {
		return 0, fmt.Errorf("rendezvous %s: %w", operation, err)
	}
	defer res.Body.Close()
	if res.StatusCode == http.StatusOK && result != nil {
		decoder := json.NewDecoder(io.LimitReader(res.Body, 128<<10))
		if err := decoder.Decode(result); err != nil {
			return res.StatusCode, fmt.Errorf("decode rendezvous %s: %w", operation, err)
		}
	}
	return res.StatusCode, nil
}

// Registration is a separate, strict wire format. Local discovery may add
// fields without changing what we disclose to a rendezvous service.
func (b brokerClient) register(ctx context.Context, enrollment string, cfg config, result *invitation) (int, error) {
	info := rendezvous.HostInfo{
		Video: cfg.video, DryRun: cfg.dryRun, TestPattern: cfg.capture.TestPattern,
		Audio: cfg.audio != nil, Privacy: cfg.privacyHelper != "", SpeakerMute: cfg.speakerMute,
		VideoProfile: cfg.videoProfile, VideoWidth: cfg.capture.Width,
		VideoFPS: cfg.capture.FPS, VideoBitrateKbps: cfg.capture.BitrateKbps,
	}
	return b.post(ctx, "register", enrollment, info, result)
}

func runRemote(ctx context.Context, cfg config, address string) error {
	broker, err := openBroker(address)
	if err != nil {
		return err
	}
	enrollment := os.Getenv("REMOTE_INPUT_ENROLLMENT_KEY")
	if enrollment == "" {
		return errors.New("set REMOTE_INPUT_ENROLLMENT_KEY to the rendezvous host key")
	}
	// Keep the enrollment key out of the FFmpeg and input bridge environments.
	if err := os.Unsetenv("REMOTE_INPUT_ENROLLMENT_KEY"); err != nil {
		return err
	}
	host := &hostService{cfg: cfg, lifetime: ctx}
	fmt.Printf("控制页面  %s/\n", broker.base)
	fmt.Println("跨网模式。只把一次性配对码交给你允许控制电脑的人。")
	if cfg.dryRun {
		fmt.Println("演练模式。不会向 Windows 发送输入。")
	}
	if cfg.systemDesktop {
		fmt.Println("安全桌面模式已就绪")
	}
	for ctx.Err() == nil {
		host.mu.Lock()
		stopping := host.stopping
		host.mu.Unlock()
		if stopping {
			return errors.New("input release uncertain; restart host before pairing again")
		}
		var invite invitation
		status, err := broker.register(ctx, enrollment, cfg, &invite)
		if err == nil && status == http.StatusUnauthorized {
			return errors.New("rendezvous rejected the host key")
		}
		if err == nil && status == http.StatusOK && invite.HostToken != "" && invite.Invite != "" {
			fmt.Printf("跨网配对码  %s\n", invite.Invite)
			if err := host.serveInvitation(ctx, broker, invite); err != nil && ctx.Err() == nil {
				log.Print(err)
			}
		} else if ctx.Err() == nil {
			if err == nil {
				err = fmt.Errorf("rendezvous register returned HTTP %d", status)
			}
			log.Print(err)
		}
		if !pauseRemote(ctx, 2*time.Second) {
			break
		}
	}
	return nil
}

func (h *hostService) serveInvitation(ctx context.Context, broker brokerClient, invite invitation) error {
	defer func() {
		revoke, cancel := context.WithTimeout(context.Background(), 2*time.Second)
		defer cancel()
		_, _ = broker.post(revoke, "revoke", invite.HostToken, nil, nil)
	}()
	var pending pendingOffer
	for {
		status, err := broker.post(ctx, "poll", invite.HostToken, nil, &pending)
		if err != nil {
			return err
		}
		switch status {
		case http.StatusNoContent:
			continue
		case http.StatusGone, http.StatusNotFound, http.StatusUnauthorized:
			return nil
		case http.StatusOK:
			fmt.Println("配对码已使用")
			return h.serveRemoteOffer(ctx, broker, invite.HostToken, pending)
		default:
			return fmt.Errorf("rendezvous poll returned HTTP %d", status)
		}
	}
}

func (h *hostService) serveRemoteOffer(ctx context.Context, broker brokerClient, hostToken string, pending pendingOffer) error {
	reject := func() {
		_, _ = broker.post(ctx, "answer", hostToken, map[string]string{"error": "failed"}, nil)
	}
	if !validOffer(&pending.Offer, h.cfg.video, h.cfg.audio != nil) {
		reject()
		return errors.New("rendezvous provided an invalid offer")
	}
	session, _ := h.reserve()
	if session == nil {
		reject()
		return errors.New("host cannot accept a controller")
	}
	answer, _, err := h.answerOffer(ctx, session, pending.Offer, peerRoute{
		remote: true, localRelay: broker.local, iceServers: pending.ICEServers,
	})
	if err != nil {
		session.finish()
		reject()
		return fmt.Errorf("prepare cross-network WebRTC: %w", err)
	}
	go session.run()
	status, err := broker.post(ctx, "answer", hostToken, answer, nil)
	if err != nil || status != http.StatusNoContent {
		session.stop("rendezvous did not deliver the answer")
	}
	select {
	case <-session.done:
	case <-ctx.Done():
		shutdown := time.NewTimer(7 * time.Second)
		defer shutdown.Stop()
		select {
		case <-session.done:
		case <-shutdown.C:
			return errors.New("timed out waiting for input release")
		}
	}
	if err != nil {
		return err
	}
	if status != http.StatusNoContent {
		return fmt.Errorf("rendezvous answer returned HTTP %d", status)
	}
	return nil
}

func pauseRemote(ctx context.Context, duration time.Duration) bool {
	timer := time.NewTimer(duration)
	defer timer.Stop()
	select {
	case <-ctx.Done():
		return false
	case <-timer.C:
		return true
	}
}
