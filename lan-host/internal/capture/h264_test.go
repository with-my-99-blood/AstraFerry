package capture

import (
	"bytes"
	"context"
	"errors"
	"fmt"
	"io"
	"os"
	"testing"
	"time"

	"github.com/pion/webrtc/v4"
)

func annexB(nals ...[]byte) []byte {
	var data []byte
	for _, nal := range nals {
		data = append(data, 0, 0, 0, 1)
		data = append(data, nal...)
	}
	return data
}

func TestH264AccessUnitsAndWallClockGaps(t *testing.T) {
	data := annexB([]byte{9, 0xf0}, []byte{7, 0x42, 0xc0, 32}, []byte{8, 1}, []byte{5, 1},
		[]byte{9, 0xf0}, []byte{1, 2}, []byte{9, 0xf0}, []byte{1, 3})
	clock := time.Unix(100, 0)
	var presentations []time.Duration
	var frames [][]byte
	err := readH264Clock(context.Background(), bytes.NewReader(data), func() time.Time { return clock },
		func(frame []byte, presentation time.Duration) error {
			frames = append(frames, bytes.Clone(frame))
			presentations = append(presentations, presentation)
			if len(frames) == 1 {
				clock = clock.Add(500 * time.Millisecond)
			} else {
				clock = clock.Add(20 * time.Millisecond)
			}
			return nil
		})
	if !errors.Is(err, io.EOF) || len(frames) != 3 {
		t.Fatalf("access unit framing failed: frames=%d err=%v", len(frames), err)
	}
	if !validInitialH264(frames[0], 32) || validInitialH264(frames[0], 31) {
		t.Fatal("first access unit lost parameter sets or failed its level check")
	}
	if presentations[0] != 0 || presentations[1] != 500*time.Millisecond || presentations[2] != 520*time.Millisecond {
		t.Fatalf("H.264 capture gap compressed into fixed frame clock: %v", presentations)
	}
	if !bytes.Contains(frames[2], []byte{1, 3}) {
		t.Fatal("final access unit was not flushed on EOF")
	}
}

func TestH264RejectsMalformedAndUnboundedFrames(t *testing.T) {
	for name, data := range map[string][]byte{
		"bad-prefix":    []byte("not Annex B"),
		"missing-aud":   annexB([]byte{5, 1}),
		"no-picture":    annexB([]byte{9, 0xf0}, []byte{9, 0xf0}),
		"forbidden-bit": annexB([]byte{0x89, 0xf0}),
		"empty-nal":     annexB(nil, []byte{9, 0xf0}),
		"large-nal":     annexB([]byte{9, 0xf0}, append([]byte{5}, bytes.Repeat([]byte{1}, maxFrameBytes)...)),
		"large-au":      nil,
	} {
		if name == "large-au" {
			data = annexB([]byte{9, 0xf0})
			for range 5 {
				data = append(data, annexB(append([]byte{5}, bytes.Repeat([]byte{1}, maxFrameBytes/4)...))...)
			}
		}
		t.Run(name, func(t *testing.T) {
			frames := 0
			err := readH264(context.Background(), bytes.NewReader(data), func([]byte, time.Duration) error { frames++; return nil })
			if err == nil || errors.Is(err, io.EOF) || frames != 0 {
				t.Fatalf("malformed H.264 escaped bounds: frames=%d err=%v", frames, err)
			}
		})
	}
}

func TestH264BurstPicturesKeepDistinctRTPTimes(t *testing.T) {
	data := annexB([]byte{9, 0xf0}, []byte{5, 1}, []byte{9, 0xf0}, []byte{1, 2}, []byte{9, 0xf0}, []byte{1, 3})
	clock := time.Unix(100, 0)
	var previous time.Duration
	frames := 0
	err := readH264Clock(context.Background(), bytes.NewReader(data), func() time.Time { return clock }, func(_ []byte, stamp time.Duration) error {
		if frames != 0 && float64(stamp-previous)/float64(time.Second)*90000 < 1 {
			t.Error("burst pictures would share a zero-duration RTP timestamp")
		}
		if stamp > time.Millisecond {
			t.Error("microsecond RTP floor turned into nominal frame buffering")
		}
		previous = stamp
		frames++
		return nil
	})
	if !errors.Is(err, io.EOF) || frames != 3 {
		t.Fatal("burst timestamp test did not emit all access units")
	}
}

func videoOffer(fmtp string, vp8 bool) webrtc.SessionDescription {
	sdp := "v=0\r\no=- 1 1 IN IP4 127.0.0.1\r\ns=-\r\nt=0 0\r\nm=video 9 UDP/TLS/RTP/SAVPF 102"
	if vp8 {
		sdp += " 96"
	}
	sdp += "\r\na=recvonly\r\na=rtpmap:102 H264/90000\r\na=fmtp:102 " + fmtp + "\r\n"
	if vp8 {
		sdp += "a=rtpmap:96 VP8/90000\r\n"
	}
	return webrtc.SessionDescription{Type: webrtc.SDPTypeOffer, SDP: sdp}
}

func TestH264OfferLimitsAndVP8Fallback(t *testing.T) {
	c := Config{Width: 1920, FPS: 60, BitrateKbps: 12000, actual: "h264_nvenc", vp8OK: true, level: 42}
	for _, test := range []struct{ name, fmtp, want string }{
		{"1080p60", "packetization-mode=1;profile-level-id=42e02a;level-asymmetry-allowed=1", "H264"},
		{"720p30-only", "packetization-mode=1;profile-level-id=42e01f;level-asymmetry-allowed=1", "VP8"},
		{"720p60-only", "packetization-mode=1;profile-level-id=42e020", "VP8"},
		{"mode-zero", "packetization-mode=0;profile-level-id=42e02a", "VP8"},
		{"high-profile", "packetization-mode=1;profile-level-id=640c2a", "VP8"},
		{"invalid-level", "packetization-mode=1;profile-level-id=42e0ff", "VP8"},
		{"invalid-limit", "packetization-mode=1;profile-level-id=42e02a;max-fs=-1", "VP8"},
		{"extended-limits-low-level", "packetization-mode=1;profile-level-id=42e01f;max-fs=8704;max-mbps=522240", "VP8"},
	} {
		t.Run(test.name, func(t *testing.T) {
			selected, err := c.SelectForOffer(videoOffer(test.fmtp, true))
			if err != nil || selected.CodecName() != test.want {
				t.Fatalf("unsupported H.264 level/profile selected: %s %v", selected.CodecName(), err)
			}
			if selected.CodecName() == "H264" && selected.CodecCapability().SDPFmtpLine != test.fmtp {
				t.Fatal("selected SDP capability lost receiver limits")
			}
		})
	}
	if _, err := c.SelectForOffer(videoOffer("packetization-mode=1;profile-level-id=42e01f", false)); err == nil {
		t.Fatal("no compatible codec was silently accepted")
	}
	c.FPS, c.Width, c.BitrateKbps = 30, 1280, 3000
	if selected, err := c.SelectForOffer(videoOffer("packetization-mode=1;profile-level-id=42e01f", false)); err != nil || selected.CodecName() != "H264" {
		t.Fatal("safe level-3.1 compatibility mode was rejected")
	}
}

func TestH264LevelMatchesRequestedProfile(t *testing.T) {
	for _, test := range []struct {
		width, fps, bitrate int
		level               byte
	}{
		{1280, 30, 3000, 31}, {1280, 60, 5000, 32}, {1920, 30, 8000, 40}, {1920, 60, 12000, 42},
		{1920, 120, 25000, 51}, {2560, 60, 20000, 51}, {2560, 120, 30000, 52},
	} {
		c := Config{Width: test.width, FPS: test.fps, BitrateKbps: test.bitrate}
		if c.minimumLevel() != test.level {
			t.Fatalf("profile %dx%d fps has unsafe level %d", test.width, test.fps, c.minimumLevel())
		}
	}
}

func TestNativeCaptureArgsAndWinlogonGdiPreference(t *testing.T) {
	c := Config{NativeCapture: "remote-input-capture.exe", Width: 1280, FPS: 60, BitrateKbps: 5000, actual: "native_mf_hw", level: 32}
	if c.CodecName() != "H264" || !isNativeEncoder(c.actual) || !isHardwareEncoder(c.actual) {
		t.Fatalf("native_mf_hw classification mismatch")
	}
	exe, defaultArgs := c.executableAndArgs(`WinSta0\Default`)
	if exe != "remote-input-capture.exe" {
		t.Fatalf("unexpected executable: %s", exe)
	}
	joinedDefault := fmt.Sprint(defaultArgs)
	for _, need := range []string{"--width 1280", "--height 720", "--fps 60", "--bitrate 5000", "--level 32", "--mode hardware"} {
		if !bytes.Contains([]byte(joinedDefault), []byte(need)) {
			t.Fatalf("missing %q in native default args: %v", need, defaultArgs)
		}
	}
	if bytes.Contains([]byte(joinedDefault), []byte("--prefer-gdi")) {
		t.Fatalf("Default desktop should use DXGI, not --prefer-gdi: %v", defaultArgs)
	}
	_, winlogonArgs := c.executableAndArgs(`WinSta0\Winlogon`)
	if !bytes.Contains([]byte(fmt.Sprint(winlogonArgs)), []byte("--prefer-gdi")) {
		t.Fatalf("Winlogon desktop must pass --prefer-gdi: %v", winlogonArgs)
	}
}

func TestNativeCaptureVerifiedSyntheticEncoders(t *testing.T) {
	path := os.Getenv("REMOTE_TEST_NATIVE_CAPTURE")
	if path == "" {
		t.Skip("set REMOTE_TEST_NATIVE_CAPTURE to exercise native Rust Media Foundation capture")
	}
	for _, encoder := range []string{"native_mf_hw", "native_mf_sw"} {
		t.Run(encoder, func(t *testing.T) {
			c := Config{NativeCapture: path, TestPattern: true, Width: 1280, FPS: 60, BitrateKbps: 5000, actual: encoder}
			c.level = c.minimumLevel()
			if err := probeEncoder(c); err != nil {
				if encoder == "native_mf_hw" {
					t.Skipf("native hardware MFT unavailable: %v", err)
				}
				t.Fatal(err)
			}
			ctx, cancel := context.WithTimeout(context.Background(), 6*time.Second)
			defer cancel()
			exe, runArgs := c.executableAndArgs("")
			var first, last time.Time
			frames := 0
			err := streamH264(ctx, exe, runArgs, func(frame []byte, _ time.Duration) error {
				frames++
				if frames == 31 {
					first = time.Now()
				}
				if frames == 1 && !validInitialH264(frame, c.level) {
					t.Error("native capture keyframe is missing safe Constrained Baseline SPS/PPS/IDR")
				}
				last = time.Now()
				if frames == 121 {
					cancel()
				}
				return nil
			})
			elapsed := last.Sub(first)
			t.Logf("%s 1280x720/60: %d frames, %.1f fps over %s", encoder, frames, 90/elapsed.Seconds(), elapsed)
			if err != nil || frames != 121 || elapsed < 1200*time.Millisecond || elapsed > 2400*time.Millisecond {
				t.Fatalf("native H.264 pacing failed: frames=%d elapsed=%s err=%v", frames, elapsed, err)
			}
		})
	}
}

func TestH264MediaFoundationArgs(t *testing.T) {
	for _, tc := range []struct {
		encoder string
		wantHW  string
	}{
		{"h264_mf_hw", "true"},
		{"h264_mf_sw", "false"},
	} {
		t.Run(tc.encoder, func(t *testing.T) {
			c := Config{Width: 1280, FPS: 60, BitrateKbps: 5000, actual: tc.encoder, level: 32}
			if c.CodecName() != "H264" {
				t.Fatalf("expected H264 codec for %s, got %s", tc.encoder, c.CodecName())
			}
			args := c.args()
			joined := fmt.Sprint(args)
			for _, need := range []string{"-pix_fmt nv12", "-c:v h264_mf", "-profile:v 66", "-level:v 32", "-rate_control cbr", "-scenario display_remoting", "-hw_encoding " + tc.wantHW, "-bsf:v h264_metadata=aud=remove,h264_metadata=aud=insert"} {
				if !bytes.Contains([]byte(joined), []byte(need)) {
					t.Fatalf("missing %q in args: %v", need, args)
				}
			}
		})
	}
}

func TestH264VerifiedSyntheticEncoders(t *testing.T) {
	path := os.Getenv("REMOTE_TEST_FFMPEG")
	if path == "" {
		t.Skip("set REMOTE_TEST_FFMPEG to exercise real encoders")
	}
	for _, test := range []struct {
		encoder             string
		width, fps, bitrate int
	}{
		{"libx264", 1280, 60, 5000},
		{"h264_mf_sw", 1280, 60, 5000},
		{"h264_mf_hw", 1280, 60, 5000},
		{"h264_nvenc", 1280, 60, 5000},
		{"h264_nvenc", 1920, 60, 12000},
	} {
		t.Run(fmt.Sprintf("%s-%d-%d", test.encoder, test.width, test.fps), func(t *testing.T) {
			c := Config{FFmpeg: path, TestPattern: true, Width: test.width, FPS: test.fps, BitrateKbps: test.bitrate, actual: test.encoder}
			c.level = c.minimumLevel()
			if err := probeEncoder(c); err != nil {
				if isHardwareEncoder(test.encoder) || test.encoder == "h264_mf_sw" {
					t.Skipf("actual %s initialization unavailable: %v", test.encoder, err)
				}
				t.Fatal(err)
			}
			ctx, cancel := context.WithTimeout(context.Background(), 6*time.Second)
			defer cancel()
			var first, last time.Time
			frames := 0
			err := streamH264(ctx, path, c.args(), func(frame []byte, _ time.Duration) error {
				frames++
				if frames == 31 {
					first = time.Now()
				}
				if frames == 1 {
					if !validInitialH264(frame, c.level) {
						t.Error("stream keyframe is missing safe parameter sets")
					}
				}
				last = time.Now()
				if frames == 121 {
					cancel()
				}
				return nil
			})
			elapsed := last.Sub(first)
			t.Logf("%s %dx%d/%d: %d frames, %.1f fps over %s", c.actual, c.Width, c.Width*9/16, c.FPS, frames, 90/elapsed.Seconds(), elapsed)
			if err != nil || frames != 121 || elapsed < 1300*time.Millisecond || elapsed > 2200*time.Millisecond {
				t.Fatalf("real H.264 encoding did not sustain requested pacing: frames=%d elapsed=%s err=%v", frames, elapsed, err)
			}
		})
	}
}
