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

func (c Config) CodecName() string {
	if c.actual == "h264_nvenc" || c.actual == "libx264" {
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
	height := c.Width * 9 / 16
	height -= height % 2
	return ((c.Width + 15) / 16) * ((height + 15) / 16)
}

func (c Config) minimumLevel() byte {
	blocks := c.macroblocks()
	for _, level := range []byte{31, 32, 40, 41, 42} {
		limit := baselineLimits[level]
		if blocks <= limit.fs && blocks*c.FPS <= limit.mbps && c.BitrateKbps <= limit.kbps {
			return level
		}
	}
	return 42 // Config validation bounds dimensions, framerate and bitrate.
}

func (c Config) prepareEncoders() (Config, error) {
	c.Encoder = strings.ToLower(strings.TrimSpace(c.Encoder))
	if c.Encoder == "" {
		c.Encoder = "auto"
	}
	if c.Encoder != "auto" && c.Encoder != "software" && c.Encoder != "vp8" {
		return Config{}, errors.New("--encoder must be auto, software or vp8")
	}
	c.level = c.minimumLevel()
	probe := c
	probe.TestPattern = true
	if c.Encoder != "vp8" {
		probe.actual = "libx264"
		c.softwareOK = probeEncoder(probe) == nil
		if c.Encoder == "auto" {
			probe.actual = "h264_nvenc"
			if err := probeEncoder(probe); err == nil {
				c.actual = "h264_nvenc"
			} else {
				log.Printf("NVENC preflight unavailable; using a verified fallback: %v", err)
			}
		}
		if c.actual == "" && c.softwareOK {
			c.actual = "libx264"
		}
	}
	probe.actual = "libvpx"
	c.vp8OK = probeEncoder(probe) == nil
	if c.actual == "" && c.vp8OK {
		c.actual = "libvpx"
	}
	if c.actual == "" {
		return Config{}, errors.New("FFmpeg could not encode a synthetic video with the requested encoder/profile")
	}
	log.Printf("video encoder ready: %s, %dx%d at up to %d fps, %d kb/s", c.EncoderName(), c.Width, c.Width*9/16, c.FPS, c.BitrateKbps)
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
	args = append(args, "-c:v", c.actual, "-profile:v", "baseline", "-level:v", fmt.Sprintf("%d.%d", level/10, level%10),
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

// Synthetic initialization verifies a usable encoder/driver, not only a name
// in FFmpeg's compiled-in list. No screen or user input is touched.
func probeEncoder(c Config) error {
	ctx, cancel := context.WithTimeout(context.Background(), 6*time.Second)
	defer cancel()
	args := c.args()
	args = append(args[:len(args)-1], "-frames:v", "2", args[len(args)-1])
	cmd := exec.CommandContext(ctx, c.FFmpeg, args...)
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
