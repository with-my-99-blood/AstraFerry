package audio

import (
	"context"
	"net"
	"os"
	"testing"
	"time"

	"github.com/pion/webrtc/v4"
)

func TestMain(m *testing.M) {
	if RunLoopbackAnchor() {
		return
	}
	os.Exit(m.Run())
}

func TestIndependentCaptureSelection(t *testing.T) {
	cases := []struct {
		name                                   string
		test                                   bool
		device                                 string
		required, available, independent, fail bool
	}{
		{name: "supported-default", available: true, independent: true},
		{name: "supported-required", available: true, required: true, independent: true},
		{name: "unsupported-endpoint", available: false},
		{name: "unsupported-required", required: true, fail: true},
		{name: "explicit-endpoint", device: "endpoint", available: true},
		{name: "endpoint-cannot-guarantee-mute", device: "endpoint", available: true, required: true, fail: true},
		{name: "synthetic-only", test: true, available: true},
		{name: "synthetic-is-not-independent", test: true, available: true, required: true, fail: true},
	}
	for _, test := range cases {
		t.Run(test.name, func(t *testing.T) {
			independent, err := chooseIndependent(test.test, test.device, test.required, test.available)
			if (err != nil) != test.fail || independent != test.independent {
				t.Fatalf("got independent=%v, err=%v", independent, err)
			}
		})
	}
}

// Exercise FFmpeg, Opus packet framing, negotiation and RTP timestamps over
// loopback without opening the user's audio endpoint or playing the tone.
func TestSyntheticOpusTrack(t *testing.T) {
	ffmpeg := os.Getenv("REMOTE_TEST_FFMPEG")
	if ffmpeg == "" {
		t.Skip("set REMOTE_TEST_FFMPEG to exercise the audio encoder")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
	defer cancel()
	var engine webrtc.SettingEngine
	engine.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4})
	engine.SetIncludeLoopbackCandidate(true)
	engine.SetIPFilter(func(ip net.IP) bool { return ip.IsLoopback() })
	api := webrtc.NewAPI(webrtc.WithSettingEngine(engine))
	newPeer := func() *webrtc.PeerConnection {
		pc, err := api.NewPeerConnection(webrtc.Configuration{})
		if err != nil {
			t.Fatal(err)
		}
		t.Cleanup(func() { _ = pc.Close() })
		return pc
	}
	sender, receiver := newPeer(), newPeer()
	type stamp struct {
		id        string
		mime      string
		timestamp uint32
		payload   int
	}
	packets := make(chan stamp, 8)
	receiver.OnTrack(func(track *webrtc.TrackRemote, _ *webrtc.RTPReceiver) {
		for {
			packet, _, err := track.ReadRTP()
			if err != nil {
				return
			}
			select {
			case packets <- stamp{track.StreamID(), track.Codec().MimeType, packet.Timestamp, len(packet.Payload)}:
			case <-ctx.Done():
				return
			}
		}
	})
	connected := make(chan struct{}, 1)
	sender.OnConnectionStateChange(func(state webrtc.PeerConnectionState) {
		if state == webrtc.PeerConnectionStateConnected {
			select {
			case connected <- struct{}{}:
			default:
			}
		}
	})
	if _, err := receiver.AddTransceiverFromKind(webrtc.RTPCodecTypeAudio,
		webrtc.RTPTransceiverInit{Direction: webrtc.RTPTransceiverDirectionRecvonly}); err != nil {
		t.Fatal(err)
	}
	config, err := (Config{FFmpeg: ffmpeg, TestPattern: true}).Prepare()
	if err != nil {
		t.Fatal(err)
	}
	run, err := config.AddTrack(sender)
	if err != nil {
		t.Fatal(err)
	}
	setLocal := func(peer *webrtc.PeerConnection, sdp webrtc.SessionDescription, err error) webrtc.SessionDescription {
		if err != nil {
			t.Fatal(err)
		}
		gathered := webrtc.GatheringCompletePromise(peer)
		if err := peer.SetLocalDescription(sdp); err != nil {
			t.Fatal(err)
		}
		select {
		case <-gathered:
		case <-ctx.Done():
			t.Fatal("timed out gathering audio candidates")
		}
		return *peer.LocalDescription()
	}
	offer, err := receiver.CreateOffer(nil)
	if err := sender.SetRemoteDescription(setLocal(receiver, offer, err)); err != nil {
		t.Fatal(err)
	}
	answer, err := sender.CreateAnswer(nil)
	if err := receiver.SetRemoteDescription(setLocal(sender, answer, err)); err != nil {
		t.Fatal(err)
	}
	select {
	case <-connected:
	case <-ctx.Done():
		t.Fatal("timed out connecting audio peers")
	}

	encoderCtx, stop := context.WithCancel(ctx)
	defer stop()
	done := make(chan error, 1)
	go func() { done <- run(encoderCtx) }()
	nextPacket := func() stamp {
		select {
		case packet := <-packets:
			return packet
		case err := <-done:
			t.Fatalf("audio stopped before sending Opus: %v", err)
		case <-ctx.Done():
			t.Fatal("timed out waiting for Opus")
		}
		return stamp{}
	}
	first, second := nextPacket(), nextPacket()
	if first.id != "remote-audio" || first.mime != webrtc.MimeTypeOpus || first.payload == 0 {
		t.Fatalf("unexpected audio track: %+v", first)
	}
	if second.timestamp-first.timestamp != 960 {
		t.Fatalf("expected 20 ms of Opus at 48 kHz, got %d samples", second.timestamp-first.timestamp)
	}
	stop()
	select {
	case err := <-done:
		if err != nil {
			t.Fatal(err)
		}
	case <-ctx.Done():
		t.Fatal("timed out stopping the audio encoder")
	}
}

func TestStrictPathsRejectsRelativeFFmpeg(t *testing.T) {
	for _, ff := range []string{"", "ffmpeg", "ffmpeg.exe"} {
		if _, err := (Config{FFmpeg: ff, StrictPaths: true, TestPattern: true}).Prepare(); err == nil {
			t.Fatalf("StrictPaths accepted non-absolute audio FFmpeg %q", ff)
		}
	}
}
