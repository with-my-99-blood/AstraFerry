// Package audio streams a Windows render endpoint over a negotiated Opus track.
package audio

import (
	"context"
	"errors"
	"fmt"
	"io"
	"os"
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
	FFmpeg      string
	StrictPaths bool
	DeviceID    string
	TestPattern bool
	// RequireIndependent prevents using endpoint loopback, which some drivers
	// silence together with the local playback device.
	RequireIndependent bool
	// Independent is populated by Prepare. Independent capture mixes process
	// audio before any physical playback endpoint's volume/mute controls.
	Independent bool
	OnSample    func()
}

func (config Config) Prepare() (Config, error) {
	if !config.TestPattern && runtime.GOOS != "windows" {
		return Config{}, errors.New("system audio loopback requires Windows")
	}
	var err error
	config.Independent, err = chooseIndependent(config.TestPattern, config.DeviceID, config.RequireIndependent, independentAvailable())
	if err != nil {
		return Config{}, err
	}
	if config.StrictPaths {
		if !filepath.IsAbs(config.FFmpeg) {
			return Config{}, errors.New("find FFmpeg for Opus audio: strict mode requires an absolute path")
		}
	} else if config.FFmpeg == "" {
		config.FFmpeg = "ffmpeg"
	}
	path, err := exec.LookPath(config.FFmpeg)
	if err != nil {
		return Config{}, fmt.Errorf("find FFmpeg for Opus audio: %w", err)
	}
	config.FFmpeg = path
	return config, nil
}

const sampleDuration = 20 * time.Millisecond

// AddTrack negotiates a stereo Opus track. Run the returned function only
// after the controller connects. Cancel its context and wait for it to return
// before starting it again, for example after returning to the ordinary desktop.
func (config Config) AddTrack(pc *webrtc.PeerConnection) (func(context.Context) error, error) {
	track, err := webrtc.NewTrackLocalStaticSample(webrtc.RTPCodecCapability{
		MimeType: webrtc.MimeTypeOpus, ClockRate: 48_000, Channels: 2,
		SDPFmtpLine: "minptime=10;useinbandfec=1;stereo=1;sprop-stereo=1",
		// Separate stream ID also gives this track a separate SDP CNAME and
		// browser synchronization group. Game video must never wait for audio.
	}, "system-audio", "remote-audio")
	if err != nil {
		return nil, fmt.Errorf("create Opus track: %w", err)
	}
	sender, err := pc.AddTrack(track)
	if err != nil {
		return nil, fmt.Errorf("add Opus track: %w", err)
	}
	var feedback sync.Once
	var lastSample time.Time
	return func(ctx context.Context) error {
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
		const attempts = 3
		for attempt := 1; ; attempt++ {
			firstSample := true
			err := config.stream(ctx, func(packet []byte) error {
				now := time.Now()
				if firstSample && !lastSample.IsZero() {
					// Account for a restart gap without emitting empty RTP packets.
					const rtpWrap = (1 << 32) * time.Second / 48_000
					if gap := now.Sub(lastSample) - sampleDuration; gap > 0 {
						if err := track.WriteSample(media.Sample{Duration: gap % rtpWrap}); err != nil {
							return err
						}
					}
				}
				firstSample = false
				lastSample = now
				if err := track.WriteSample(media.Sample{Data: packet, Duration: sampleDuration}); err != nil {
					return err
				}
				if config.OnSample != nil {
					config.OnSample()
				}
				return nil
			})
			if ctx.Err() != nil {
				return nil
			}
			if attempt == attempts {
				return fmt.Errorf("audio unavailable after %d attempts: %w", attempts, err)
			}
			timer := time.NewTimer(400 * time.Millisecond)
			select {
			case <-ctx.Done():
				timer.Stop()
				return nil
			case <-timer.C:
			}
		}
	}, nil
}

type pcmFormat struct {
	raw      string
	channels int
	rate     int
	align    int
}

func (config Config) stream(ctx context.Context, send func([]byte) error) error {
	if err := ctx.Err(); err != nil {
		return err
	}
	encoderCtx, cancel := context.WithCancel(ctx)
	defer cancel()
	args := []string{"-hide_banner", "-loglevel", "warning", "-nostdin"}
	var input io.ReadCloser
	if config.TestPattern {
		args = append(args, "-re", "-readrate_initial_burst", "0.001", "-f", "lavfi", "-i", "sine=frequency=660:sample_rate=48000")
	} else {
		var format pcmFormat
		var err error
		format, input, err = openLoopback(encoderCtx, config.DeviceID, config.Independent)
		if err != nil {
			return err
		}
		defer input.Close()
		// PCM format/rate/channels are already known. Avoid AVIO read-ahead
		// and lengthy stream analysis buffering before low-delay Opus starts.
		args = append(args, "-probesize", "32", "-analyzeduration", "1", "-fflags", "nobuffer", "-avioflags", "direct", "-f", format.raw,
			"-ch_layout", strconv.Itoa(format.channels)+"c", "-ar", strconv.Itoa(format.rate), "-i", "pipe:0")
	}
	args = append(args, "-vn", "-ac", "2", "-ar", "48000",
		"-c:a", "libopus", "-application", "lowdelay", "-frame_duration", "20", "-b:a", "80k",
		"-page_duration", "20000", "-flush_packets", "1", "-f", "opus", "pipe:1")
	cmd := exec.CommandContext(encoderCtx, config.FFmpeg, args...)
	hideConsole(cmd)
	cmd.Stdin, cmd.Stderr = input, os.Stderr
	output, err := cmd.StdoutPipe()
	if err != nil {
		return fmt.Errorf("open Opus output: %w", err)
	}
	if err := cmd.Start(); err != nil {
		_ = output.Close()
		return fmt.Errorf("start FFmpeg audio: %w", err)
	}
	const packetTimeout = 5 * time.Second
	var stalled atomic.Bool
	watchdog := time.AfterFunc(packetTimeout, func() {
		stalled.Store(true)
		cancel()
	})
	defer watchdog.Stop()
	readErr := readOpus(output, func(packet []byte) error {
		watchdog.Reset(packetTimeout)
		if err := encoderCtx.Err(); err != nil {
			return err
		}
		return send(packet)
	})
	// Unblock the stdin copy goroutine before Wait, even when the PCM source
	// was idle when FFmpeg exited.
	if input != nil {
		_ = input.Close()
	}
	if !errors.Is(readErr, io.EOF) {
		cancel()
	}
	waitErr := cmd.Wait()
	if ctx.Err() != nil {
		return ctx.Err()
	}
	if stalled.Load() {
		return errors.New("FFmpeg stopped producing audio")
	}
	if !errors.Is(readErr, io.EOF) {
		return fmt.Errorf("read Opus audio: %w", readErr)
	}
	if waitErr != nil {
		return fmt.Errorf("FFmpeg audio exited: %w", waitErr)
	}
	return errors.New("FFmpeg ended audio capture")
}

// readOpus reassembles Ogg lacing because a page may contain more than one
// Opus packet. OpusHead and OpusTags describe the file and are never sent in RTP.
func readOpus(reader io.Reader, send func([]byte) error) error {
	var header [27]byte
	var lacing [255]byte
	var packet []byte
	var packets int
	for {
		if _, err := io.ReadFull(reader, header[:]); err != nil {
			return err
		}
		if string(header[:4]) != "OggS" || header[4] != 0 ||
			(header[5]&1 != 0) != (len(packet) != 0) {
			return errors.New("invalid Ogg page")
		}
		segments := lacing[:header[26]]
		if _, err := io.ReadFull(reader, segments); err != nil {
			return err
		}
		for _, segment := range segments {
			end := len(packet) + int(segment)
			if end > 64*1024 {
				return errors.New("oversized Ogg audio packet")
			}
			start := len(packet)
			packet = append(packet, make([]byte, segment)...)
			if _, err := io.ReadFull(reader, packet[start:]); err != nil {
				return err
			}
			if segment == 255 {
				continue
			}
			switch packets {
			case 0:
				if len(packet) < 19 || string(packet[:8]) != "OpusHead" || packet[9] != 2 {
					return errors.New("invalid stereo Opus header")
				}
			case 1:
				if len(packet) < 8 || string(packet[:8]) != "OpusTags" {
					return errors.New("missing Opus tags")
				}
			default:
				if len(packet) == 0 || len(packet) > 8192 {
					return errors.New("invalid Opus packet size")
				}
				if err := send(packet); err != nil {
					return err
				}
			}
			packets++
			packet = packet[:0]
		}
	}
}
