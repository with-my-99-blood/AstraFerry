package main

import (
	"testing"

	"remoteinput/lan-host/internal/capture"
)

func TestVideoProfilesAndExplicitOverrides(t *testing.T) {
	for name, want := range videoPresets {
		got, err := applyVideoProfile(capture.Config{Encoder: "auto"}, name, nil)
		if err != nil || got.StreamSpec() != want.stream {
			t.Fatalf("%s: %+v %v", name, got, err)
		}
		if name == "compatible" && got.Encoder != capture.EncoderVP8 {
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
		{"balanced", capture.Config{BitrateKbps: 40001}, map[string]bool{"bitrate": true}},
		{"balanced", capture.Config{Encoder: "invalid"}, map[string]bool{"encoder": true}},
		{"compatible", capture.Config{Encoder: "software"}, map[string]bool{"encoder": true}},
	} {
		if _, err := applyVideoProfile(tc.cfg, tc.profile, tc.explicit); err == nil {
			t.Fatalf("invalid options accepted: %+v", tc)
		}
	}
}

func TestDecoupledCustomVideoConfiguration(t *testing.T) {
	// Custom profile decouples resolution, FPS, bitrate, and encoder completely,
	// including 720p30/3000kbps with software H.264 or 1080p30/4000kbps with VP8.
	cases := []struct {
		name     string
		profile  string
		cfg      capture.Config
		explicit map[string]bool
		wantSpec capture.StreamSpec
		wantEnc  string
		wantLbl  string
	}{
		{
			name:     "custom 1080p30 vp8",
			profile:  "custom",
			cfg:      capture.Config{Width: 1920, FPS: 30, BitrateKbps: 4000, Encoder: "vp8"},
			explicit: map[string]bool{"profile": true, "width": true, "fps": true, "bitrate": true, "encoder": true},
			wantSpec: capture.StreamSpec{Width: 1920, FPS: 30, BitrateKbps: 4000},
			wantEnc:  capture.EncoderVP8,
			wantLbl:  "custom",
		},
		{
			name:     "custom 720p30 3000kbps software H264",
			profile:  "custom",
			cfg:      capture.Config{Width: 1280, FPS: 30, BitrateKbps: 3000, Encoder: "software"},
			explicit: map[string]bool{"profile": true, "width": true, "fps": true, "bitrate": true, "encoder": true},
			wantSpec: capture.StreamSpec{Width: 1280, FPS: 30, BitrateKbps: 3000},
			wantEnc:  capture.EncoderSoftware,
			wantLbl:  "custom",
		},
		{
			name:     "implicit custom width/bitrate keeps balanced fps",
			profile:  "balanced",
			cfg:      capture.Config{Width: 1600, BitrateKbps: 8000, Encoder: "auto"},
			explicit: map[string]bool{"width": true, "bitrate": true},
			wantSpec: capture.StreamSpec{Width: 1600, FPS: 60, BitrateKbps: 8000},
			wantEnc:  capture.EncoderAuto,
			wantLbl:  "custom",
		},
		{
			name:     "implicit parameters matching quality resolves label",
			profile:  "balanced",
			cfg:      capture.Config{Width: 1920, FPS: 60, BitrateKbps: 12000, Encoder: "auto"},
			explicit: map[string]bool{"width": true, "fps": true, "bitrate": true},
			wantSpec: capture.StreamSpec{Width: 1920, FPS: 60, BitrateKbps: 12000},
			wantEnc:  capture.EncoderAuto,
			wantLbl:  "quality",
		},
		{
			name:     "implicit parameters matching ultra 2K resolves label",
			profile:  "balanced",
			cfg:      capture.Config{Width: 2560, FPS: 60, BitrateKbps: 20000, Encoder: "auto"},
			explicit: map[string]bool{"width": true, "fps": true, "bitrate": true},
			wantSpec: capture.StreamSpec{Width: 2560, FPS: 60, BitrateKbps: 20000},
			wantEnc:  capture.EncoderAuto,
			wantLbl:  "ultra",
		},
		{
			name:     "custom 1440p120 30Mbps auto",
			profile:  "custom",
			cfg:      capture.Config{Width: 2560, FPS: 120, BitrateKbps: 30000, Encoder: "auto"},
			explicit: map[string]bool{"profile": true, "width": true, "fps": true, "bitrate": true, "encoder": true},
			wantSpec: capture.StreamSpec{Width: 2560, FPS: 120, BitrateKbps: 30000},
			wantEnc:  capture.EncoderAuto,
			wantLbl:  "custom",
		},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got, err := applyVideoProfile(tc.cfg, tc.profile, tc.explicit)
			if err != nil {
				t.Fatalf("unexpected error: %v", err)
			}
			if got.StreamSpec() != tc.wantSpec || got.Encoder != tc.wantEnc {
				t.Fatalf("got spec=%+v enc=%q, want spec=%+v enc=%q", got.StreamSpec(), got.Encoder, tc.wantSpec, tc.wantEnc)
			}
			if lbl := resolveVideoProfileLabel(tc.profile, got, tc.explicit); lbl != tc.wantLbl {
				t.Fatalf("label = %q, want %q", lbl, tc.wantLbl)
			}
		})
	}
}
