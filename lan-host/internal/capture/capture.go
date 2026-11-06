// Package capture encodes a Windows desktop (or a synthetic test pattern)
// with FFmpeg and sends its VP8 frames over a negotiated WebRTC video track.
package capture

import (
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"os"
	"os/exec"
	"runtime"
	"strconv"
	"sync"
	"sync/atomic"
	"time"

	"github.com/pion/webrtc/v4"
	"github.com/pion/webrtc/v4/pkg/media"
)

type Config struct {
	FFmpeg      string
	FPS         int
	Width       int
	BitrateKbps int
	TestPattern bool
	OnFrame     func()
}

// Prepare validates video options and resolves FFmpeg at host startup.
func (config Config) Prepare() (Config, error) {
	if config.FFmpeg == "" {
		config.FFmpeg = "ffmpeg"
	}
	if config.FPS == 0 {
		config.FPS = 30
	}
	if config.Width == 0 {
		config.Width = 1280
	}
	if config.BitrateKbps == 0 {
		config.BitrateKbps = 1800
	}
	if config.FPS < 1 || config.FPS > 60 ||
		config.Width < 320 || config.Width > 1920 || config.Width%2 != 0 ||
		config.BitrateKbps < 100 || config.BitrateKbps > 20_000 {
		return Config{}, errors.New("video requires 1–60 fps, an even width between 320 and 1920, and 100–20000 kb/s")
	}
	if !config.TestPattern && runtime.GOOS != "windows" {
		return Config{}, errors.New("desktop capture requires Windows")
	}
	path, err := exec.LookPath(config.FFmpeg)
	if err != nil {
		return Config{}, fmt.Errorf("find FFmpeg (supply --ffmpeg or use --no-video): %w", err)
	}
	config.FFmpeg = path
	return config, nil
}

// AddTrack attaches video to the peer for SDP negotiation using a prepared
// config. After the authorized peer connects, the returned function can be
// called sequentially with a new context to resume capture on the same track.
// Cancel its context and wait for it to return before starting another run.
func AddTrack(pc *webrtc.PeerConnection, config Config) (func(context.Context) error, error) {
	track, err := webrtc.NewTrackLocalStaticSample(
		webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeVP8, ClockRate: 90_000},
		"desktop", "remote-input",
	)
	if err != nil {
		return nil, fmt.Errorf("create VP8 track: %w", err)
	}
	sender, err := pc.AddTrack(track)
	if err != nil {
		return nil, fmt.Errorf("add video track: %w", err)
	}

	var feedback sync.Once
	var lastFrame time.Time
	args := config.args()
	fps := time.Duration(config.FPS)
	duration := (time.Second + fps - 1) / fps
	return func(ctx context.Context) error {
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
			firstFrame := true
			return stream(ctx, config.FFmpeg, args, func(frame []byte) error {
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
				lastFrame = now
				err := track.WriteSample(media.Sample{Data: frame, Duration: duration})
				if err == nil && config.OnFrame != nil {
					config.OnFrame()
				}
				return err
			})
		})
	}, nil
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
	fps := strconv.Itoa(c.FPS)
	height := c.Width * 9 / 16
	height -= height % 2
	args := []string{"-hide_banner", "-loglevel", "warning", "-nostdin"}
	if c.TestPattern {
		pattern := fmt.Sprintf("testsrc2=size=%dx%d:rate=%s", c.Width, height, fps)
		args = append(args, "-re", "-f", "lavfi", "-i", pattern)
	} else {
		args = append(args, "-f", "gdigrab", "-framerate", fps, "-draw_mouse", "1", "-i", "desktop")
	}
	scale := fmt.Sprintf(
		"scale=w='min(iw,%d)':h='min(ih,%d)':force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1",
		c.Width, height,
	)
	bitrate := fmt.Sprintf("%dk", c.BitrateKbps)
	return append(args,
		"-an", "-vf", scale, "-pix_fmt", "yuv420p",
		"-c:v", "libvpx", "-deadline", "realtime", "-cpu-used", "8",
		"-lag-in-frames", "0", "-auto-alt-ref", "0", "-error-resilient", "1",
		"-threads", "4", "-g", fps,
		"-b:v", bitrate, "-maxrate", bitrate, "-bufsize", fmt.Sprintf("%dk", c.BitrateKbps/2),
		"-flush_packets", "1", "-f", "ivf", "pipe:1",
	)
}

func stream(ctx context.Context, path string, args []string, send func([]byte) error) error {
	if ctx.Err() != nil {
		return nil
	}
	captureCtx, cancel := context.WithCancel(ctx)
	defer cancel()
	cmd := exec.CommandContext(captureCtx, path, args...)
	hideConsole(cmd)
	cmd.Stderr = os.Stderr
	out, err := cmd.StdoutPipe()
	if err != nil {
		return fmt.Errorf("open FFmpeg output: %w", err)
	}
	if err := cmd.Start(); err != nil {
		_ = out.Close()
		if ctx.Err() != nil {
			return nil
		}
		return fmt.Errorf("start FFmpeg: %w", err)
	}

	const frameTimeout = 5 * time.Second
	var stalled atomic.Bool
	watchdog := time.AfterFunc(frameTimeout, func() {
		stalled.Store(true)
		cancel()
	})
	defer watchdog.Stop()
	readErr := readIVF(captureCtx, out, func(frame []byte) error {
		watchdog.Reset(frameTimeout)
		return send(frame)
	})
	if !errors.Is(readErr, io.EOF) {
		// A malformed frame or track error may leave FFmpeg trying to write.
		cancel()
	}
	waitErr := cmd.Wait()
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

func readIVF(ctx context.Context, reader io.Reader, send func([]byte) error) error {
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

	var record [12]byte
	var frame []byte
	for ctx.Err() == nil {
		if _, err := io.ReadFull(reader, record[:]); err != nil {
			return err
		}
		length := binary.LittleEndian.Uint32(record[:4])
		if length == 0 || length > maxFrameBytes {
			return fmt.Errorf("invalid IVF frame size %d", length)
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
		if err := send(frame); err != nil {
			return fmt.Errorf("send VP8 frame: %w", err)
		}
	}
	return ctx.Err()
}
