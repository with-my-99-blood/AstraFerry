package main

import (
	"testing"

	"remoteinput/lan-host/internal/capture"
)

func TestVideoProfilesAndExplicitOverrides(t *testing.T) {
	for name, want := range videoPresets {
		got, err := applyVideoProfile(capture.Config{Encoder: "auto"}, name, nil)
		if err != nil || got.Width != want.width || got.FPS != want.fps || got.BitrateKbps != want.bitrate {
			t.Fatalf("%s: %+v %v", name, got, err)
		}
		if name == "compatible" && got.Encoder != "vp8" {
			t.Fatal("compatibility profile did not select VP8")
		}
	}
	got, err := applyVideoProfile(capture.Config{Encoder: "software", Width: 1600, FPS: 45, BitrateKbps: 8000},
		"quality", map[string]bool{"width": true, "fps": true, "bitrate": true})
	if err != nil || got.Width != 1600 || got.FPS != 45 || got.BitrateKbps != 8000 || got.Encoder != "software" {
		t.Fatalf("explicit options were lost: %+v %v", got, err)
	}
	for _, tc := range []struct {
		profile  string
		cfg      capture.Config
		explicit map[string]bool
	}{
		{"unknown", capture.Config{}, nil},
		{"quality", capture.Config{FPS: 0}, map[string]bool{"fps": true}},
		{"quality", capture.Config{Width: 1281}, map[string]bool{"width": true}},
		{"balanced", capture.Config{BitrateKbps: 20001}, map[string]bool{"bitrate": true}},
		{"compatible", capture.Config{Encoder: "software"}, map[string]bool{"encoder": true}},
	} {
		if _, err := applyVideoProfile(tc.cfg, tc.profile, tc.explicit); err == nil {
			t.Fatalf("invalid options accepted: %+v", tc)
		}
	}
}
