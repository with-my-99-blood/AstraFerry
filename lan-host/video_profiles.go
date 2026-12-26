package main

import (
	"fmt"

	"remoteinput/lan-host/internal/capture"
)

type videoPreset struct {
	stream         capture.StreamSpec
	defaultEncoder string
}

var videoPresets = map[string]videoPreset{
	"balanced":   {stream: capture.StreamSpec{Width: 1280, FPS: 60, BitrateKbps: 5000}},
	"quality":    {stream: capture.StreamSpec{Width: 1920, FPS: 60, BitrateKbps: 12000}},
	"ultra":      {stream: capture.StreamSpec{Width: 2560, FPS: 60, BitrateKbps: 20000}},
	"data-saver": {stream: capture.StreamSpec{Width: 1280, FPS: 30, BitrateKbps: 2500}},
	"compatible": {stream: capture.StreamSpec{Width: 1280, FPS: 30, BitrateKbps: 3000}, defaultEncoder: capture.EncoderVP8},
}

func applyVideoProfile(cfg capture.Config, name string, explicit map[string]bool) (capture.Config, error) {
	var preset videoPreset
	if name == "" || name == "custom" {
		preset = videoPresets["balanced"]
	} else {
		var ok bool
		preset, ok = videoPresets[name]
		if !ok {
			return cfg, fmt.Errorf("unknown --profile %q; choose balanced, quality, ultra, data-saver, compatible or custom", name)
		}
	}

	spec := cfg.StreamSpec()
	if !explicit["width"] {
		spec.Width = preset.stream.Width
	}
	if !explicit["fps"] {
		spec.FPS = preset.stream.FPS
	}
	if !explicit["bitrate"] {
		spec.BitrateKbps = preset.stream.BitrateKbps
	}
	if err := spec.Validate(); err != nil {
		return cfg, err
	}

	policy := cfg.EncoderPolicy()
	if err := policy.Validate(); err != nil {
		return cfg, err
	}
	if preset.defaultEncoder != "" {
		if explicit["encoder"] && policy.Mode != capture.EncoderAuto && policy.Mode != preset.defaultEncoder {
			return cfg, fmt.Errorf("%s profile uses %s; choose --encoder %s or a different profile", name, preset.defaultEncoder, preset.defaultEncoder)
		}
		policy = capture.NormalizeEncoderPolicy(preset.defaultEncoder)
	}

	return cfg.WithStreamSpec(spec).WithEncoderPolicy(policy), nil
}

func resolveVideoProfileLabel(requested string, cfg capture.Config, explicit map[string]bool) string {
	if requested == "" || requested == "custom" ||
		(!explicit["profile"] && (explicit["width"] || explicit["fps"] || explicit["bitrate"])) {
		spec := cfg.StreamSpec()
		enc := cfg.EncoderPolicy().Mode
		for _, id := range []string{"balanced", "quality", "ultra", "data-saver", "compatible"} {
			preset := videoPresets[id]
			if preset.stream != spec {
				continue
			}
			if preset.defaultEncoder == "" || preset.defaultEncoder == enc {
				return id
			}
		}
		return "custom"
	}
	return requested
}
