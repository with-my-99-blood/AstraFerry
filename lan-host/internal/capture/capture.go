// Package capture encodes a Windows desktop (or a synthetic test pattern)
// with FFmpeg and sends H.264 or VP8 over a negotiated WebRTC video track.
package capture

import (
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"log"
	"math"
	"os/exec"
	"path/filepath"
	"runtime"
	"strconv"
	"sync"
	"sync/atomic"
	"time"

	"github.com/pion/webrtc/v4"
	"github.com/pion/webrtc/v4/pkg/media"
)

type Config struct {
	FFmpeg        string
	NativeCapture string
	// StrictPaths disables PATH fallback so privileged LocalSystem runs only
	// execute verified sibling binaries inside the protected Runtime directory.
	StrictPaths bool
	FPS         int
	Width         int
	BitrateKbps   int
	// Encoder is auto (prefer native DXGI/D3D11/MF zero-copy H.264, then
	// FFmpeg NVENC/MF hardware, then software H.264), software, or vp8.
	// Prepared capabilities are immutable and shared by sessions.
	Encoder         string
	TestPattern     bool
	Desktop         func() string
	OnFrame         func()
	TargetKbps      func() int
	OnEncoder       func(string)
	actual          string
	softwareEncoder string
	vp8OK           bool
	level           byte
	fmtp            string
}

// Prepare validates video options and resolves native capture and/or FFmpeg at host startup.
func (config Config) Prepare() (Config, error) {
	spec := config.StreamSpec().WithDefaults()
	if err := spec.Validate(); err != nil {
		return Config{}, err
	}
	config = config.WithStreamSpec(spec)
	policy := config.EncoderPolicy()
	if err := policy.Validate(); err != nil {
		return Config{}, err
	}
	config = config.WithEncoderPolicy(policy)
	if !config.TestPattern && runtime.GOOS != "windows" {
		return Config{}, errors.New("desktop capture requires Windows")
	}
	if config.NativeCapture != "" {
		if config.StrictPaths && !filepath.IsAbs(config.NativeCapture) {
			return Config{}, errors.New("strict mode requires an absolute native capture path")
		}
		if path, err := exec.LookPath(config.NativeCapture); err == nil {
			config.NativeCapture = path
		} else {
			config.NativeCapture = ""
		}
	}
	ffmpegQuery := config.FFmpeg
	if ffmpegQuery == "" && !config.StrictPaths {
		ffmpegQuery = "ffmpeg"
	}
	if ffmpegQuery != "" {
		if config.StrictPaths && !filepath.IsAbs(ffmpegQuery) {
			return Config{}, errors.New("strict mode requires an absolute FFmpeg path")
		}
		if path, err := exec.LookPath(ffmpegQuery); err == nil {
			config.FFmpeg = path
		} else {
			config.FFmpeg = ""
		}
	}
	if config.FFmpeg == "" && (config.NativeCapture == "" || policy.Mode == EncoderVP8) {
		return Config{}, errors.New("find FFmpeg (supply --ffmpeg or use --no-video): executable not found")
	}
	return config.prepareEncoders()
}

// AddTrack attaches video to the peer for SDP negotiation using a prepared
// config. After the authorized peer connects, the returned function can be
// called sequentially with a new context to resume capture on the same track.
// Cancel its context and wait for it to return before starting another run.
func AddTrack(pc *webrtc.PeerConnection, config Config) (func(context.Context) error, error) {
	return addTrack(pc, config, nil)
}

func addTrack(pc *webrtc.PeerConnection, config Config, customArgs []string) (func(context.Context) error, error) {
	track, err := webrtc.NewTrackLocalStaticSample(
		config.codecCapability(),
		"desktop", "remote-input",
	)
	if err != nil {
		return nil, fmt.Errorf("create video track: %w", err)
	}
	sender, err := pc.AddTrack(track)
	if err != nil {
		return nil, fmt.Errorf("add video track: %w", err)
	}

	var feedback sync.Once
	var lastFrame time.Time
	fps := time.Duration(config.FPS)
	duration := (time.Second + fps - 1) / fps
	if config.CodecName() == "H264" {
		// Annex-B has no declared sample durations. Advance to each AU's
		// actual delivery time before writing it, rather than advancing a
		// nominal frame afterwards (which can put burst frames in the future).
		duration = 0
	}
	return func(ctx context.Context) error {
		if config.TargetKbps != nil {
			config.BitrateKbps = config.TargetKbps()
		}
		// Read feedback so Pion's interceptors can handle RTCP (e.g. NACK).
		// The peer owner closes the PeerConnection when the session ends.
		feedback.Do(func() {
			go func() {
				var buffer [1500]byte
				for {
					if _, _, err := sender.Read(buffer[:]); err != nil {
						return
					}
				}
			}()
		})
		return retryCapture(ctx, func() error {
			if config.OnEncoder != nil {
				config.OnEncoder(config.EncoderName())
			}
			desktop := ""
			if config.Desktop != nil {
				desktop = config.Desktop()
			}
			exe, runArgs := config.executableAndArgs(desktop)
			if customArgs != nil && !isNativeEncoder(config.actual) {
				runArgs = customArgs
			}
			firstFrame := true
			var timeline frameTimeline
			read := readIVF
			if config.CodecName() == "H264" {
				read = readH264
			}
			err := streamEncoded(ctx, exe, runArgs, desktop, read, func(frame []byte, presentation time.Duration) error {
				now := time.Now()
				if firstFrame && !lastFrame.IsZero() {
					gap := now.Sub(lastFrame) - duration
					if gap > 0 {
						// Pion advances the clock for a sample with no payload
						// without consuming RTP sequence numbers. Preserve
						// the wall-clock gap and the negotiated track identity.
						const rtpWrap = (1 << 32) * time.Second / 90_000
						if err := track.WriteSample(media.Sample{Duration: gap % rtpWrap}); err != nil {
							return err
						}
					}
				}
				firstFrame = false
				// A busy capture/encoder may skip frames. Keep their elapsed
				// source time instead of slowing the RTP clock relative to audio.
				if gap := timeline.advance(presentation, duration); gap > 0 {
					if err := track.WriteSample(media.Sample{Duration: gap}); err != nil {
						return err
					}
				}
				err := track.WriteSample(media.Sample{Data: frame, Duration: duration})
				if err == nil {
					lastFrame = now
					if config.OnFrame != nil {
						config.OnFrame()
					}
				}
				return err
			})
			if err != nil && ctx.Err() == nil && isHardwareEncoder(config.actual) && config.softwareEncoder != "" {
				// Keep the negotiated H.264 profile/track on a driver failure.
				// Switching codecs inside an active session is not supported.
				log.Printf("%s capture failed, retrying H.264 with %s: %v", config.actual, config.softwareEncoder, err)
				config.actual = config.softwareEncoder
				customArgs = nil
			}
			return err
		})
	}, nil
}

// frameTimeline tracks the end of samples already handed to Pion. Advancing
// an empty sample at a source timestamp gap sends no old/duplicate picture and
// consumes no RTP sequence numbers. Normal frames still leave immediately;
// there is no next-frame lookahead or application frame queue.
type frameTimeline struct{ next time.Duration }

func (t *frameTimeline) advance(presentation, duration time.Duration) time.Duration {
	gap := presentation - t.next
	if gap < 0 {
		gap = 0
	}
	t.next += gap + duration
	return gap
}

func retryCapture(ctx context.Context, run func() error) error {
	const maxAttempts = 3
	for attempt := 1; ; attempt++ {
		if ctx.Err() != nil {
			return nil
		}
		err := run()
		if err == nil || ctx.Err() != nil {
			return nil
		}
		if attempt == maxAttempts {
			return fmt.Errorf("video failed after %d attempts: %w", maxAttempts, err)
		}
		timer := time.NewTimer(400 * time.Millisecond)
		select {
		case <-ctx.Done():
			timer.Stop()
			return nil
		case <-timer.C:
		}
	}
}

func (c Config) args() []string {
	spec := c.StreamSpec()
	fps := strconv.Itoa(spec.FPS)
	height := spec.TargetHeight()
	args := []string{"-hide_banner", "-loglevel", "warning", "-nostdin"}
	if c.TestPattern {
		pattern := fmt.Sprintf("testsrc2=size=%dx%d:rate=%s", spec.Width, height, fps)
		// FFmpeg's readrate defaults allow a 0.5s initial burst. Pace test
		// sources from the beginning so pacing measurements are meaningful.
		args = append(args, "-re", "-readrate_initial_burst", "0.001", "-f", "lavfi", "-i", pattern)
	} else {
		// GDI supplies dimensions and framerate; avoid probing/buffering an
		// initial batch of screenshots to rediscover those known parameters.
		args = append(args, "-probesize", "32", "-analyzeduration", "1", "-fpsprobesize", "0", "-fflags", "nobuffer",
			"-f", "gdigrab", "-framerate", fps, "-draw_mouse", "1", "-i", "desktop")
	}
	scale := fmt.Sprintf(
		"scale=w='min(iw,%d)':h='min(ih,%d)':force_original_aspect_ratio=decrease:force_divisible_by=2:flags=fast_bilinear,setsar=1",
		spec.Width, height,
	)
	bitrate := fmt.Sprintf("%dk", spec.BitrateKbps)
	args = append(args, "-an", "-vf", scale)
	if c.CodecName() == "H264" {
		return c.h264Args(args)
	}
	return append(args,
		"-pix_fmt", "yuv420p",
		"-c:v", "libvpx", "-deadline", "realtime", "-cpu-used", "8",
		"-lag-in-frames", "0", "-auto-alt-ref", "0", "-error-resilient", "1",
		"-threads", "4", "-g", fps,
		"-b:v", bitrate, "-maxrate", bitrate, "-bufsize", fmt.Sprintf("%dk", spec.BitrateKbps/2),
		// VFR retains capture gaps rather than encoding duplicate catch-up
		// frames. The output queue is one packet (FFmpeg 9 defaults to eight).
		"-fps_mode", "vfr", "-thread_queue_size", "1",
		"-flush_packets", "1", "-f", "ivf", "pipe:1",
	)
}

func stream(ctx context.Context, path string, args []string, send func([]byte, time.Duration) error) error {
	return streamEncoded(ctx, path, args, "", readIVF, send)
}

type frameReader func(context.Context, io.Reader, func([]byte, time.Duration) error) error

func streamEncoded(ctx context.Context, path string, args []string, desktop string, read frameReader, send func([]byte, time.Duration) error) error {
	if ctx.Err() != nil {
		return nil
	}
	captureCtx, cancel := context.WithCancel(ctx)
	defer cancel()
	out, wait, err := startCaptureProcess(captureCtx, path, args, desktop)
	if err != nil {
		if ctx.Err() != nil {
			return nil
		}
		return err
	}

	const frameTimeout = 5 * time.Second
	var stalled atomic.Bool
	watchdog := time.AfterFunc(frameTimeout, func() {
		stalled.Store(true)
		cancel()
	})
	defer watchdog.Stop()
	readErr := read(captureCtx, out, func(frame []byte, presentation time.Duration) error {
		watchdog.Reset(frameTimeout)
		return send(frame, presentation)
	})
	if !errors.Is(readErr, io.EOF) {
		// A malformed frame or track error may leave FFmpeg trying to write.
		cancel()
	}
	waitErr := wait()
	if ctx.Err() != nil {
		return nil
	}
	if stalled.Load() {
		return errors.New("FFmpeg stopped producing video")
	}
	if errors.Is(readErr, io.EOF) {
		if waitErr != nil {
			return fmt.Errorf("FFmpeg exited: %w (see host terminal)", waitErr)
		}
		return errors.New("FFmpeg ended video capture")
	}
	return fmt.Errorf("FFmpeg video stream: %w", readErr)
}

const maxFrameBytes = 4 * 1024 * 1024

func readIVF(ctx context.Context, reader io.Reader, send func([]byte, time.Duration) error) error {
	var header [32]byte
	if _, err := io.ReadFull(reader, header[:]); err != nil {
		return err
	}
	// IVF uses a fixed little-endian stream header and one length-prefixed
	// frame per record. The producer is pinned to VP8.
	if string(header[:4]) != "DKIF" || binary.LittleEndian.Uint16(header[4:6]) != 0 ||
		binary.LittleEndian.Uint16(header[6:8]) != 32 || string(header[8:12]) != "VP80" {
		return errors.New("invalid VP8 IVF header")
	}
	rate := binary.LittleEndian.Uint32(header[16:20])
	scale := binary.LittleEndian.Uint32(header[20:24])
	if rate == 0 || scale == 0 {
		return errors.New("invalid IVF time base")
	}

	var record [12]byte
	var frame []byte
	var origin, previous uint64
	first := true
	for ctx.Err() == nil {
		if _, err := io.ReadFull(reader, record[:]); err != nil {
			return err
		}
		length := binary.LittleEndian.Uint32(record[:4])
		if length == 0 || length > maxFrameBytes {
			return fmt.Errorf("invalid IVF frame size %d", length)
		}
		stamp := binary.LittleEndian.Uint64(record[4:12])
		if first {
			origin = stamp
			first = false
		} else if stamp < previous {
			return errors.New("IVF timestamp moved backwards")
		}
		previous = stamp
		// Normalize before conversion, since device timestamps can be absolute.
		// Float conversion avoids overflowing integer timestamp*scale products;
		// precision is well below one 90kHz RTP tick for any practical session.
		nanoseconds := float64(stamp-origin) * float64(scale) * float64(time.Second) / float64(rate)
		// Leave room for the longest supported (1fps) sample duration.
		if nanoseconds >= float64(math.MaxInt64-int64(time.Second)) {
			return errors.New("IVF timestamp exceeds supported duration")
		}
		if int(length) > cap(frame) {
			frame = make([]byte, length)
		}
		frame = frame[:length]
		if _, err := io.ReadFull(reader, frame); err != nil {
			return fmt.Errorf("read IVF frame payload: %w", err)
		}
		if ctx.Err() != nil {
			return ctx.Err()
		}
		if err := send(frame, time.Duration(nanoseconds)); err != nil {
			return fmt.Errorf("send VP8 frame: %w", err)
		}
	}
	return ctx.Err()
}
