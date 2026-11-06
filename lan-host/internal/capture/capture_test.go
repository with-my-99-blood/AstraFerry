package capture

import (
	"bytes"
	"context"
	"encoding/binary"
	"net"
	"os"
	"testing"
	"time"

	"github.com/pion/webrtc/v4"
)

func TestIVFRejectsOversizedFrame(t *testing.T) {
	stream := make([]byte, 44)
	copy(stream[:4], "DKIF")
	binary.LittleEndian.PutUint16(stream[6:8], 32)
	copy(stream[8:12], "VP80")
	binary.LittleEndian.PutUint32(stream[32:36], maxFrameBytes+1)
	err := readIVF(context.Background(), bytes.NewReader(stream), func([]byte) error {
		t.Fatal("oversized frame reached sender")
		return nil
	})
	if err == nil || err.Error() != "invalid IVF frame size 4194305" {
		t.Fatalf("expected size rejection before reading payload, got %v", err)
	}
}

// Set REMOTE_TEST_FFMPEG to a compatible executable to exercise the actual
// encoder and child process cleanup without capturing the user's desktop.
func TestFFmpegSyntheticFrames(t *testing.T) {
	path := os.Getenv("REMOTE_TEST_FFMPEG")
	if path == "" {
		t.Skip("set REMOTE_TEST_FFMPEG to test synthetic capture")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
	defer cancel()
	config := Config{FPS: 30, Width: 1280, BitrateKbps: 1800, TestPattern: true}
	frames := 0
	err := stream(ctx, path, config.args(), func(frame []byte) error {
		frames++
		if frames == 1 && (len(frame) < 6 || frame[0]&1 != 0 || !bytes.Equal(frame[3:6], []byte{0x9d, 1, 0x2a})) {
			t.Error("first frame is missing the VP8 keyframe signature")
			cancel()
		}
		if frames == 3 {
			cancel()
		}
		return nil
	})
	if err != nil || frames != 3 {
		t.Fatalf("synthetic capture sent %d of 3 expected frames: %v", frames, err)
	}
}

func TestFFmpegResumesNegotiatedTrack(t *testing.T) {
	path := os.Getenv("REMOTE_TEST_FFMPEG")
	if path == "" {
		t.Skip("set REMOTE_TEST_FFMPEG to test synthetic capture")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 12*time.Second)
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
	receiver, sender := newPeer(), newPeer()
	type frameStamp struct{ ssrc, timestamp uint32 }
	frames := make(chan frameStamp, 32)
	receiver.OnTrack(func(track *webrtc.TrackRemote, _ *webrtc.RTPReceiver) {
		for {
			packet, _, err := track.ReadRTP()
			if err != nil {
				return
			}
			if packet.Marker {
				select {
				case frames <- frameStamp{packet.SSRC, packet.Timestamp}:
				case <-ctx.Done():
					return
				}
			}
		}
	})
	_, err := receiver.AddTransceiverFromKind(webrtc.RTPCodecTypeVideo,
		webrtc.RTPTransceiverInit{Direction: webrtc.RTPTransceiverDirectionRecvonly})
	if err != nil {
		t.Fatal(err)
	}
	run, err := AddTrack(sender, Config{
		FFmpeg: path, FPS: 30, Width: 320, BitrateKbps: 300, TestPattern: true,
	})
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
			t.Fatal("timed out gathering loopback candidates")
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

	readFrameAndStop := func() frameStamp {
		runCtx, stop := context.WithCancel(ctx)
		defer stop()
		done := make(chan error, 1)
		go func() { done <- run(runCtx) }()
		var stamp frameStamp
		select {
		case stamp = <-frames:
		case err := <-done:
			t.Fatalf("capture ended before the first frame: %v", err)
		case <-ctx.Done():
			t.Fatal("timed out waiting for video")
		}
		stop()
		select {
		case err := <-done:
			if err != nil {
				t.Fatal(err)
			}
		case <-ctx.Done():
			t.Fatal("timed out waiting for FFmpeg cancellation")
		}
		return stamp
	}
	before := readFrameAndStop()
	time.Sleep(200 * time.Millisecond)
	for len(frames) > 0 {
		before = <-frames
	}
	after := readFrameAndStop()
	if before.ssrc != after.ssrc || after.timestamp-before.timestamp < 90_000/6 {
		t.Fatalf("resume changed the track or lost the pause in its timeline: %v -> %v", before, after)
	}
}
