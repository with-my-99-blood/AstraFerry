package capture

import (
	"errors"
	"strings"
)

const (
	MinWidth       = 320
	MaxWidth       = 2560
	MinFPS         = 1
	MaxFPS         = 120
	MinBitrateKbps = 100
	MaxBitrateKbps = 40_000
)

const (
	EncoderAuto     = "auto"
	EncoderSoftware = "software"
	EncoderVP8      = "vp8"
)

// StreamSpec captures the resolution, frame rate, and target bitrate
// independently from the chosen video encoder or capture source.
type StreamSpec struct {
	Width       int
	FPS         int
	BitrateKbps int
}

// DefaultStreamSpec returns the fallback stream geometry and rate used when
// individual fields are omitted.
func DefaultStreamSpec() StreamSpec {
	return StreamSpec{
		Width:       1280,
		FPS:         30,
		BitrateKbps: 1800,
	}
}

// WithDefaults fills any zero fields with DefaultStreamSpec values without
// altering explicitly configured fields.
func (s StreamSpec) WithDefaults() StreamSpec {
	defaults := DefaultStreamSpec()
	if s.Width == 0 {
		s.Width = defaults.Width
	}
	if s.FPS == 0 {
		s.FPS = defaults.FPS
	}
	if s.BitrateKbps == 0 {
		s.BitrateKbps = defaults.BitrateKbps
	}
	return s
}

// Validate checks that resolution, frame rate, and target bitrate are within
// supported streaming bounds.
func (s StreamSpec) Validate() error {
	if s.FPS < MinFPS || s.FPS > MaxFPS ||
		s.Width < MinWidth || s.Width > MaxWidth || s.Width%2 != 0 ||
		s.BitrateKbps < MinBitrateKbps || s.BitrateKbps > MaxBitrateKbps {
		return errors.New("video requires 1–120 fps, an even width between 320 and 2560, and 100–40000 kb/s")
	}
	return nil
}

// TargetHeight derives the 16:9 maximum bounding height, rounded down to an
// even pixel count for YUV 4:2:0 encoding.
func (s StreamSpec) TargetHeight() int {
	height := s.Width * 9 / 16
	height -= height % 2
	return height
}

// Macroblocks returns the 16x16 macroblock count for the target bounding box.
func (s StreamSpec) Macroblocks() int {
	height := s.TargetHeight()
	return ((s.Width + 15) / 16) * ((height + 15) / 16)
}

// MinimumH264Level returns the smallest Constrained Baseline H.264 level that
// satisfies the spec's resolution, frame rate, and bitrate.
func (s StreamSpec) MinimumH264Level() byte {
	blocks := s.Macroblocks()
	for _, level := range []byte{31, 32, 40, 41, 42, 50, 51, 52} {
		limit := baselineLimits[level]
		if blocks <= limit.fs && blocks*s.FPS <= limit.mbps && s.BitrateKbps <= limit.kbps {
			return level
		}
	}
	return 52
}

// WithBitrate returns a copy of the spec with an updated target bitrate while
// keeping resolution and frame rate unchanged.
func (s StreamSpec) WithBitrate(kbps int) StreamSpec {
	s.BitrateKbps = kbps
	return s
}

// EncoderPolicy defines how the capture pipeline selects an encoder
// independently of stream resolution, frame rate, and bitrate.
type EncoderPolicy struct {
	Mode string
}

// NormalizeEncoderPolicy trims and lowercases the encoder mode, defaulting
// empty input to EncoderAuto.
func NormalizeEncoderPolicy(mode string) EncoderPolicy {
	normalized := strings.ToLower(strings.TrimSpace(mode))
	if normalized == "" {
		normalized = EncoderAuto
	}
	return EncoderPolicy{Mode: normalized}
}

// Validate checks that the encoder mode is one of auto, software, or vp8.
func (p EncoderPolicy) Validate() error {
	switch p.Mode {
	case EncoderAuto, EncoderSoftware, EncoderVP8:
		return nil
	default:
		return errors.New("--encoder must be auto, software or vp8")
	}
}

// StreamSpec extracts the independent resolution, frame rate, and bitrate
// settings from Config.
func (c Config) StreamSpec() StreamSpec {
	return StreamSpec{
		Width:       c.Width,
		FPS:         c.FPS,
		BitrateKbps: c.BitrateKbps,
	}
}

// WithStreamSpec returns a copy of Config with the supplied StreamSpec applied.
func (c Config) WithStreamSpec(spec StreamSpec) Config {
	c.Width = spec.Width
	c.FPS = spec.FPS
	c.BitrateKbps = spec.BitrateKbps
	return c
}

// EncoderPolicy extracts and normalizes the encoder selection policy from Config.
func (c Config) EncoderPolicy() EncoderPolicy {
	return NormalizeEncoderPolicy(c.Encoder)
}

// WithEncoderPolicy returns a copy of Config with the supplied EncoderPolicy applied.
func (c Config) WithEncoderPolicy(policy EncoderPolicy) Config {
	c.Encoder = policy.Mode
	return c
}
