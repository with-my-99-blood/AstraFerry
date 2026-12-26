package capture

import (
	"bytes"
	"context"
	"encoding/hex"
	"errors"
	"fmt"
	"io"
	"log"
	"os/exec"
	"strconv"
	"strings"
	"time"

	"github.com/pion/webrtc/v4"
)

// EncoderName reports the prepared/selected FFmpeg encoder. OnEncoder reports
// the effective encoder again if an active H.264 session falls back to x264.
func (c Config) EncoderName() string {
	if c.actual == "" {
		return "libvpx"
	}
	return c.actual
}

func isNativeEncoder(name string) bool {
	return name == "native_mf_hw" || name == "native_mf_sw"
}

func isH264Encoder(name string) bool {
	return name == "native_mf_hw" || name == "native_mf_sw" ||
		name == "h264_nvenc" || name == "h264_mf_hw" || name == "libx264" || name == "h264_mf_sw"
}

func isHardwareEncoder(name string) bool {
	return name == "native_mf_hw" || name == "h264_nvenc" || name == "h264_mf_hw"
}

func (c Config) CodecName() string {
	if isH264Encoder(c.actual) {
		return "H264"
	}
	return "VP8"
}

func (c Config) codecCapability() webrtc.RTPCodecCapability { return c.CodecCapability() }

// CodecCapability is the exact selected SDP capability. Register this with the
// host MediaEngine before creating an answer (Pion defaults advertise level 3.1).
func (c Config) CodecCapability() webrtc.RTPCodecCapability {
	if c.CodecName() == "H264" {
		fmtp := c.fmtp
		if fmtp == "" {
			fmtp = fmt.Sprintf("level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=42e0%02x", c.level)
		}
		return webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeH264, ClockRate: 90000, SDPFmtpLine: fmtp}
	}
	return webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeVP8, ClockRate: 90000}
}

type h264Limits struct{ fs, mbps, kbps int }

// Annex A limits for the constrained-baseline levels used by this host.
var baselineLimits = map[byte]h264Limits{
	31: {3600, 108000, 14000},
	32: {5120, 216000, 20000},
	40: {8192, 245760, 20000},
	41: {8192, 245760, 50000},
	42: {8704, 522240, 50000},
	50: {22080, 589824, 135000},
	51: {36864, 983040, 240000},
	52: {36864, 2073600, 240000},
}

func (c Config) macroblocks() int {
	return c.StreamSpec().Macroblocks()
}

func (c Config) minimumLevel() byte {
	return c.StreamSpec().MinimumH264Level()
}

func (c Config) prepareEncoders() (Config, error) {
	policy := c.EncoderPolicy()
	if err := policy.Validate(); err != nil {
		return Config{}, err
	}
	c = c.WithEncoderPolicy(policy)
	spec := c.StreamSpec()
	c.level = spec.MinimumH264Level()
	probe := c
	probe.TestPattern = true
	if policy.Mode != EncoderVP8 {
		// Probe software H.264 fallback first: prefer native Media Foundation
		// software encoder (zero FFmpeg dependency), then FFmpeg libx264 / h264_mf_sw.
		var swCandidates []string
		if c.NativeCapture != "" {
			swCandidates = append(swCandidates, "native_mf_sw")
		}
		if c.FFmpeg != "" {
			swCandidates = append(swCandidates, "libx264", "h264_mf_sw")
		}
		for _, sw := range swCandidates {
			probe.actual = sw
			if probeEncoder(probe) == nil {
				c.softwareEncoder = sw
				break
			}
		}
		if policy.Mode == EncoderAuto {
			// Prefer native DXGI + D3D11 VideoProcessor + Media Foundation GPU
			// zero-copy H.264 first, then FFmpeg NVENC / MF hardware fallbacks.
			var hwCandidates []string
			if c.NativeCapture != "" {
				hwCandidates = append(hwCandidates, "native_mf_hw")
			}
			if c.FFmpeg != "" {
				hwCandidates = append(hwCandidates, "h264_nvenc", "h264_mf_hw")
			}
			for _, hw := range hwCandidates {
				probe.actual = hw
				if err := probeEncoder(probe); err == nil {
					c.actual = hw
					break
				} else {
					log.Printf("%s preflight unavailable; checking next fallback: %v", hw, err)
				}
			}
		}
		if c.actual == "" && c.softwareEncoder != "" {
			c.actual = c.softwareEncoder
		}
	}
	if c.FFmpeg != "" {
		probe.actual = "libvpx"
		c.vp8OK = probeEncoder(probe) == nil
		if c.actual == "" && c.vp8OK {
			c.actual = "libvpx"
		}
	}
	if c.actual == "" {
		return Config{}, errors.New("could not encode a synthetic video with any available native or FFmpeg encoder")
	}
	log.Printf("video encoder ready: %s, %dx%d at up to %d fps, %d kb/s", c.EncoderName(), spec.Width, spec.TargetHeight(), spec.FPS, spec.BitrateKbps)
	return c, nil
}

// SelectForOffer chooses only codecs and H.264 limits the receiver advertised.
// Pion's H.264 matcher intentionally ignores level; check it here so a level
// 3.1 receiver is never sent an unadvertised 1080p60 level-4.2 bitstream.
func (c Config) SelectForOffer(offer webrtc.SessionDescription) (Config, error) {
	parsed, err := offer.Unmarshal()
	if err != nil {
		return Config{}, fmt.Errorf("parse video capabilities: %w", err)
	}
	var vp8 bool
	for _, section := range parsed.MediaDescriptions {
		if section.MediaName.Media != "video" || section.MediaName.Port.Value == 0 {
			continue
		}
		formats := make(map[string]string)
		codecs := make(map[string]string)
		for _, attribute := range section.Attributes {
			payload, value, found := strings.Cut(attribute.Value, " ")
			if !found {
				continue
			}
			if attribute.Key == "fmtp" {
				formats[payload] = value
			} else if attribute.Key == "rtpmap" {
				codecs[payload] = strings.ToLower(value)
			}
		}
		for _, payload := range section.MediaName.Formats {
			if codecs[payload] == "vp8/90000" {
				vp8 = true
			}
			if c.CodecName() == "H264" && codecs[payload] == "h264/90000" && c.acceptsH264(formats[payload]) {
				// Echo the receiver's constrained-baseline profile/level. Our
				// encoder uses the minimum required level within these limits.
				c.fmtp = formats[payload]
				return c, nil
			}
		}
	}
	if vp8 && (c.vp8OK || c.actual == "" || c.actual == "libvpx") {
		c.actual = "libvpx"
		c.fmtp = ""
		return c, nil
	}
	return Config{}, errors.New("receiver has no compatible video codec at the requested resolution/frame rate; try the compatible profile")
}

func (c Config) acceptsH264(line string) bool {
	parameters := make(map[string]string)
	for _, part := range strings.Split(line, ";") {
		key, value, found := strings.Cut(strings.TrimSpace(part), "=")
		if found {
			parameters[strings.ToLower(key)] = value
		}
	}
	if parameters["packetization-mode"] != "1" {
		return false
	}
	profile, err := hex.DecodeString(parameters["profile-level-id"])
	if err != nil || len(profile) != 3 || profile[0] != 0x42 || profile[1]&0x40 == 0 {
		return false
	}
	limit, exists := baselineLimits[profile[2]]
	if !exists {
		return false
	}
	// Be conservative even when a peer advertises decoder extensions above
	// its base level: the SPS itself must not require a higher level than the
	// offered profile-level-id. The browser can advertise a verified higher
	// level instead; do not infer it from hardware or level-asymmetry alone.
	if profile[2] < c.minimumLevel() {
		return false
	}
	for key, target := range map[string]*int{"max-fs": &limit.fs, "max-mbps": &limit.mbps, "max-br": &limit.kbps} {
		if raw, found := parameters[key]; found {
			value, err := strconv.Atoi(raw)
			if err != nil || value <= 0 || value > 10_000_000 {
				return false
			}
			if value > *target {
				*target = value
			}
		}
	}
	blocks := c.macroblocks()
	return blocks <= limit.fs && blocks*c.FPS <= limit.mbps && c.BitrateKbps <= limit.kbps
}

func (c Config) h264Args(args []string) []string {
	fps, bitrate := strconv.Itoa(c.FPS), fmt.Sprintf("%dk", c.BitrateKbps)
	level := c.level
	if level == 0 {
		level = c.minimumLevel()
	}
	if c.actual == "h264_mf_hw" || c.actual == "h264_mf_sw" {
		hwFlag := "false"
		if c.actual == "h264_mf_hw" {
			hwFlag = "true"
		}
		// Media Foundation takes numeric profile (66 = Baseline, emitted as
		// Constrained Baseline 0x42/0xc0 with -bf 0) and integer level (32 = 3.2).
		// Strip/re-insert AUD via h264_metadata so every access unit has exactly
		// one AUD regardless of GPU vendor MFT quirks.
		args = append(args, "-pix_fmt", "nv12", "-c:v", "h264_mf",
			"-profile:v", "66", "-level:v", strconv.Itoa(int(level)),
			"-bf", "0", "-g", fps, "-b:v", bitrate, "-maxrate", bitrate,
			"-rate_control", "cbr", "-scenario", "display_remoting",
			"-hw_encoding", hwFlag,
			"-bsf:v", "h264_metadata=aud=remove,h264_metadata=aud=insert")
		return append(args, "-fps_mode", "vfr", "-thread_queue_size", "1", "-flush_packets", "1", "-f", "h264", "pipe:1")
	}
	args = append(args, "-pix_fmt", "yuv420p", "-c:v", c.actual, "-profile:v", "baseline", "-level:v", fmt.Sprintf("%d.%d", level/10, level%10),
		"-bf", "0", "-g", fps, "-b:v", bitrate, "-maxrate", bitrate, "-bufsize", fmt.Sprintf("%dk", max(32, c.BitrateKbps/10)))
	if c.actual == "h264_nvenc" {
		args = append(args, "-preset", "p3", "-tune", "ull", "-rc", "cbr", "-rc-lookahead", "0",
			"-zerolatency", "1", "-delay", "0", "-aud", "1", "-forced-idr", "1", "-spatial-aq", "1")
	} else {
		args = append(args, "-preset", "ultrafast", "-tune", "zerolatency", "-threads", "4",
			"-x264-params", "repeat-headers=1:aud=1:scenecut=0:rc-lookahead=0:sync-lookahead=0")
	}
	return append(args, "-fps_mode", "vfr", "-thread_queue_size", "1", "-flush_packets", "1", "-f", "h264", "pipe:1")
}

func (c Config) nativeArgs(desktop string) []string {
	spec := c.StreamSpec()
	level := c.level
	if level == 0 {
		level = c.minimumLevel()
	}
	mode := "software"
	if c.actual == "native_mf_hw" {
		mode = "hardware"
	}
	args := []string{
		"--width", strconv.Itoa(spec.Width),
		"--height", strconv.Itoa(spec.TargetHeight()),
		"--fps", strconv.Itoa(spec.FPS),
		"--bitrate", strconv.Itoa(spec.BitrateKbps),
		"--level", strconv.Itoa(int(level)),
		"--mode", mode,
	}
	if c.TestPattern {
		args = append(args, "--test-pattern")
	} else if desktop != "" && !strings.EqualFold(desktop, `WinSta0\Default`) {
		// DXGI DuplicateOutput is unavailable on Winlogon secure desktop;
		// start directly with GDI->D3D11 + GPU scaling + GPU MF encode.
		args = append(args, "--prefer-gdi")
	}
	return args
}

func (c Config) executableAndArgs(desktop string) (string, []string) {
	if isNativeEncoder(c.actual) {
		return c.NativeCapture, c.nativeArgs(desktop)
	}
	return c.FFmpeg, c.args()
}

// Synthetic initialization verifies a usable encoder/driver, not only a name
// in FFmpeg's compiled-in list. No screen or user input is touched.
func probeEncoder(c Config) error {
	ctx, cancel := context.WithTimeout(context.Background(), 6*time.Second)
	defer cancel()
	exe, args := c.executableAndArgs("")
	if isNativeEncoder(c.actual) {
		args = append(args, "--frames", "2")
	} else {
		args = append(args[:len(args)-1], "-frames:v", "2", args[len(args)-1])
	}
	cmd := exec.CommandContext(ctx, exe, args...)
	hideConsole(cmd)
	var output, diagnostics cappedOutput
	cmd.Stdout, cmd.Stderr = &output, &diagnostics
	if err := cmd.Run(); err != nil {
		return fmt.Errorf("%s: %w: %.1000s", c.EncoderName(), err, diagnostics.String())
	}
	if output.truncated {
		return errors.New("synthetic encoder output exceeded limit")
	}
	frames := 0
	read := readIVF
	if c.CodecName() == "H264" {
		read = readH264
	}
	err := read(ctx, bytes.NewReader(output.Bytes()), func(frame []byte, _ time.Duration) error {
		frames++
		if c.CodecName() == "H264" && frames == 1 && !validInitialH264(frame, c.level) {
			return errors.New("synthetic H.264 is missing compatible SPS/PPS/IDR")
		}
		return nil
	})
	if !errors.Is(err, io.EOF) || frames != 2 {
		return fmt.Errorf("%s synthetic output invalid (%d frames): %v", c.EncoderName(), frames, err)
	}
	return nil
}

type cappedOutput struct {
	bytes.Buffer
	truncated bool
}

func (b *cappedOutput) Write(data []byte) (int, error) {
	const limit = 2 * maxFrameBytes
	n := len(data)
	if n > limit-b.Len() {
		b.truncated = true
		data = data[:limit-b.Len()]
	}
	_, _ = b.Buffer.Write(data)
	return n, nil
}
