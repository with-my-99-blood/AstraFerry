package capture

import (
	"bytes"
	"context"
	"encoding/binary"
	"errors"
	"io"
	"net"
	"os"
	"runtime"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"github.com/pion/webrtc/v4"
)

func TestIVFRejectsOversizedFrame(t *testing.T) {
	stream := make([]byte, 44)
	copy(stream[:4], "DKIF")
	binary.LittleEndian.PutUint16(stream[6:8], 32)
	copy(stream[8:12], "VP80")
	binary.LittleEndian.PutUint32(stream[16:20], 30)
	binary.LittleEndian.PutUint32(stream[20:24], 1)
	binary.LittleEndian.PutUint32(stream[32:36], maxFrameBytes+1)
	err := readIVF(context.Background(), bytes.NewReader(stream), func([]byte, time.Duration) error {
		t.Fatal("oversized frame reached sender")
		return nil
	})
	if err == nil || err.Error() != "invalid IVF frame size 4194305" {
		t.Fatalf("expected size rejection before reading payload, got %v", err)
	}
}

func TestIVFPreservesSourceTiming(t *testing.T) {
	var encoded bytes.Buffer
	header := make([]byte, 32)
	copy(header, "DKIF")
	binary.LittleEndian.PutUint16(header[6:8], 32)
	copy(header[8:12], "VP80")
	binary.LittleEndian.PutUint32(header[16:20], 30)
	binary.LittleEndian.PutUint32(header[20:24], 1)
	encoded.Write(header)
	// An absolute source clock with fifteen missing frames in the middle.
	const origin uint64 = 1 << 45
	for _, stamp := range []uint64{origin, origin + 1, origin + 17, origin + 18} {
		var record [12]byte
		binary.LittleEndian.PutUint32(record[:4], 1)
		binary.LittleEndian.PutUint64(record[4:], stamp)
		encoded.Write(record[:])
		encoded.WriteByte(0)
	}
	var timeline frameTimeline
	var sent time.Duration
	var presentations []time.Duration
	const duration = (time.Second + 29) / 30
	err := readIVF(context.Background(), &encoded, func(_ []byte, presentation time.Duration) error {
		sent += timeline.advance(presentation, duration)
		presentations = append(presentations, sent)
		sent += duration
		return nil
	})
	if !errors.Is(err, io.EOF) {
		t.Fatal(err)
	}
	if len(presentations) != 4 || presentations[2]-presentations[1] < 533*time.Millisecond ||
		presentations[3] < 600*time.Millisecond || presentations[3] > 601*time.Millisecond {
		t.Fatalf("source timing was compressed after skipped frames: %v", presentations)
	}
}

func TestIVFRejectsInvalidTiming(t *testing.T) {
	for _, test := range []struct {
		name string
		rate uint32
		last uint64
	}{
		{"zero time base", 0, 11},
		{"backwards", 30, 9},
		{"overflow", 1, ^uint64(0)},
	} {
		t.Run(test.name, func(t *testing.T) {
			encoded := make([]byte, 32+13*2)
			copy(encoded, "DKIF")
			binary.LittleEndian.PutUint16(encoded[6:8], 32)
			copy(encoded[8:12], "VP80")
			binary.LittleEndian.PutUint32(encoded[16:20], test.rate)
			binary.LittleEndian.PutUint32(encoded[20:24], 1)
			for index, stamp := range []uint64{10, test.last} {
				record := encoded[32+index*13:]
				binary.LittleEndian.PutUint32(record[:4], 1)
				binary.LittleEndian.PutUint64(record[4:12], stamp)
			}
			frames := 0
			err := readIVF(context.Background(), bytes.NewReader(encoded), func([]byte, time.Duration) error {
				frames++
				return nil
			})
			if err == nil || errors.Is(err, io.EOF) || frames > 1 {
				t.Fatalf("invalid timing reached sender: frames=%d err=%v", frames, err)
			}
		})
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
	err := stream(ctx, path, config.args(), func(frame []byte, _ time.Duration) error {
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

// This measures only synthetic-source -> FFmpeg -> Go pipe delivery. It does
// not claim screen-to-phone latency or include network/browser playout.
func TestFFmpegSyntheticPacing(t *testing.T) {
	path := os.Getenv("REMOTE_TEST_FFMPEG")
	if path == "" {
		t.Skip("set REMOTE_TEST_FFMPEG to measure synthetic capture pacing")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
	defer cancel()
	config := Config{FPS: 30, Width: 1280, BitrateKbps: 1800, TestPattern: true}
	start := time.Now()
	var first, last time.Time
	var firstPTS time.Duration
	var maxLag time.Duration
	frames := 0
	err := stream(ctx, path, config.args(), func(_ []byte, presentation time.Duration) error {
		now := time.Now()
		frames++
		if first.IsZero() {
			first, firstPTS = now, presentation
		}
		if lag := now.Sub(first) - (presentation - firstPTS); lag > maxLag {
			maxLag = lag
		}
		last = now
		if frames == 61 {
			cancel()
		}
		return nil
	})
	t.Logf("synthetic 1280x720/30: first frame %s, 60 frame intervals %s, maximum excess delivery lag %s", first.Sub(start), last.Sub(first), maxLag)
	if err != nil || frames != 61 {
		t.Fatalf("synthetic pacing sent %d frames: %v", frames, err)
	}
	if last.Sub(first) < 1800*time.Millisecond || maxLag > 300*time.Millisecond {
		t.Fatalf("synthetic output burst or accumulated buffering: elapsed=%s max excess lag=%s", last.Sub(first), maxLag)
	}
}

func TestFFmpegResumesNegotiatedTrack(t *testing.T) {
	testFFmpegResumesNegotiatedTrack(t, "")
}

func TestH264ResumesNegotiatedTrack(t *testing.T) {
	testFFmpegResumesNegotiatedTrack(t, "libx264")
}

func testFFmpegResumesNegotiatedTrack(t *testing.T, encoder string) {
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
	config := Config{
		FFmpeg: path, FPS: 30, Width: 320, BitrateKbps: 300, TestPattern: true,
		actual: encoder, level: 31,
	}
	args := config.args()
	for i := range args {
		if args[i] == "-vf" {
			// Drop fifteen source frames. The next packet must retain the
			// half-second gap rather than pushing the RTP clock behind audio.
			args[i+1] = "select='not(between(n,3,17))'," + args[i+1]
			break
		}
	}
	run, err := addTrack(sender, config, args)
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

	readFrameAndStop := func(checkGap bool) frameStamp {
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
		if checkGap {
			var previous = stamp
			foundGap := false
			for count := 1; count < 5; count++ {
				select {
				case stamp = <-frames:
					minimumGap := uint32(16*90_000/30 - 1)
					if encoder != "" {
						// Annex-B retains real delivery elapsed time rather
						// than the exact source PTS; tolerate scheduler jitter.
						minimumGap = 90_000 * 450 / 1000
					}
					if stamp.timestamp-previous.timestamp >= minimumGap {
						foundGap = true
					}
					previous = stamp
				case err := <-done:
					t.Fatalf("capture ended before timestamp-gap check: %v", err)
				case <-ctx.Done():
					t.Fatal("timed out checking source timestamp gap")
				}
			}
			if !foundGap {
				t.Fatal("RTP timeline compressed fifteen skipped source frames")
			}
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
	before := readFrameAndStop(true)
	time.Sleep(200 * time.Millisecond)
	for len(frames) > 0 {
		before = <-frames
	}
	after := readFrameAndStop(false)
	if before.ssrc != after.ssrc || after.timestamp-before.timestamp < 90_000/6 {
		t.Fatalf("resume changed the track or lost the pause in its timeline: %v -> %v", before, after)
	}
}

func TestAddTrackQueriesDesktopOnEveryAttempt(t *testing.T) {
	pc, err := webrtc.NewPeerConnection(webrtc.Configuration{})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = pc.Close() })

	desktops := []string{`WinSta0\Default`, `WinSta0\Winlogon`, `WinSta0\Winlogon`}
	var calls atomic.Int32
	cfg := Config{
		FFmpeg:      `C:\nonexistent\remote-input-missing-ffmpeg.exe`,
		FPS:         30,
		Width:       320,
		BitrateKbps: 300,
		Desktop: func() string {
			idx := int(calls.Add(1)) - 1
			if idx < len(desktops) {
				return desktops[idx]
			}
			return `WinSta0\Default`
		},
	}
	run, err := addTrack(pc, cfg, nil)
	if err != nil {
		t.Fatal(err)
	}
	err = run(context.Background())
	if err == nil {
		t.Fatal("expected capture failure for nonexistent FFmpeg")
	}
	if got := calls.Load(); got != 3 {
		t.Fatalf("Desktop() invoked %d times across retries, want 3", got)
	}
	if runtime.GOOS == "windows" && !strings.Contains(err.Error(), `WinSta0\Winlogon`) {
		t.Fatalf("expected final Winlogon attempt error to mention WinSta0\\Winlogon, got: %v", err)
	}
}

func TestStrictPathsRejectsRelativeAndBareLookups(t *testing.T) {
	for _, tc := range []struct {
		name string
		cfg  Config
	}{
		{"empty-both", Config{StrictPaths: true, TestPattern: true}},
		{"relative-ffmpeg", Config{StrictPaths: true, TestPattern: true, FFmpeg: "ffmpeg.exe"}},
		{"relative-native", Config{StrictPaths: true, TestPattern: true, NativeCapture: "remote-input-capture.exe"}},
	} {
		t.Run(tc.name, func(t *testing.T) {
			if _, err := tc.cfg.Prepare(); err == nil {
				t.Fatalf("StrictPaths accepted unsafe lookup: %+v", tc.cfg)
			}
		})
	}
}
