package main

import (
	"fmt"

	"remoteinput/lan-host/internal/capture"
)

type videoPreset struct {
	width, fps, bitrate int
}

var videoPresets = map[string]videoPreset{
	"balanced":   {1280, 60, 5000},
	"quality":    {1920, 60, 12000},
	"data-saver": {1280, 30, 2500},
	"compatible": {1280, 30, 3000},
}

func applyVideoProfile(cfg capture.Config, name string, explicit map[string]bool) (capture.Config, error) {
	preset, ok := videoPresets[name]
	if !ok {
		return cfg, fmt.Errorf("unknown --profile %q; choose balanced, quality, data-saver or compatible", name)
	}
	if !explicit["width"] {
		cfg.Width = preset.width
	}
	if !explicit["fps"] {
		cfg.FPS = preset.fps
	}
	if !explicit["bitrate"] {
		cfg.BitrateKbps = preset.bitrate
	}
	if name == "compatible" {
		if explicit["encoder"] && cfg.Encoder != "auto" && cfg.Encoder != "vp8" {
			return cfg, fmt.Errorf("compatible profile uses VP8; choose --encoder vp8 or a different profile")
		}
		cfg.Encoder = "vp8"
	}
	if cfg.FPS < 1 || cfg.FPS > 60 || cfg.Width < 320 || cfg.Width > 1920 || cfg.Width%2 != 0 ||
		cfg.BitrateKbps < 100 || cfg.BitrateKbps > 20000 {
		return cfg, fmt.Errorf("video requires 1–60 fps, an even width between 320 and 1920, and 100–20000 kb/s")
	}
	return cfg, nil
}
