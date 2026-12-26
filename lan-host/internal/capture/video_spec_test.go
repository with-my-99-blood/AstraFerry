package capture

import "testing"

func TestStreamSpecDefaultsValidationAndGeometry(t *testing.T) {
	spec := (StreamSpec{}).WithDefaults()
	if spec != DefaultStreamSpec() {
		t.Fatalf("WithDefaults() = %+v, want %+v", spec, DefaultStreamSpec())
	}
	if err := spec.Validate(); err != nil {
		t.Fatalf("default spec rejected: %v", err)
	}
	if got := (StreamSpec{Width: 1280, FPS: 60, BitrateKbps: 5000}).TargetHeight(); got != 720 {
		t.Fatalf("1280 TargetHeight = %d, want 720", got)
	}
	if got := (StreamSpec{Width: 1600, FPS: 60, BitrateKbps: 8000}).TargetHeight(); got != 900 {
		t.Fatalf("1600 TargetHeight = %d, want 900", got)
	}
	if got := (StreamSpec{Width: 1920, FPS: 60, BitrateKbps: 12000}).TargetHeight(); got != 1080 {
		t.Fatalf("1920 TargetHeight = %d, want 1080", got)
	}
	if got := (StreamSpec{Width: 2560, FPS: 60, BitrateKbps: 20000}).TargetHeight(); got != 1440 {
		t.Fatalf("2560 TargetHeight = %d, want 1440", got)
	}

	for _, tc := range []struct {
		name string
		spec StreamSpec
		want byte
	}{
		{"720p30", StreamSpec{Width: 1280, FPS: 30, BitrateKbps: 2500}, 31},
		{"720p60", StreamSpec{Width: 1280, FPS: 60, BitrateKbps: 5000}, 32},
		{"720p120", StreamSpec{Width: 1280, FPS: 120, BitrateKbps: 10000}, 42},
		{"900p60", StreamSpec{Width: 1600, FPS: 60, BitrateKbps: 8000}, 42},
		{"900p120", StreamSpec{Width: 1600, FPS: 120, BitrateKbps: 16000}, 51},
		{"1080p30", StreamSpec{Width: 1920, FPS: 30, BitrateKbps: 6000}, 40},
		{"1080p60", StreamSpec{Width: 1920, FPS: 60, BitrateKbps: 12000}, 42},
		{"1080p90", StreamSpec{Width: 1920, FPS: 90, BitrateKbps: 20000}, 51},
		{"1080p120", StreamSpec{Width: 1920, FPS: 120, BitrateKbps: 25000}, 51},
		{"1440p30", StreamSpec{Width: 2560, FPS: 30, BitrateKbps: 14000}, 50},
		{"1440p60", StreamSpec{Width: 2560, FPS: 60, BitrateKbps: 20000}, 51},
		{"1440p90", StreamSpec{Width: 2560, FPS: 90, BitrateKbps: 25000}, 52},
		{"1440p120", StreamSpec{Width: 2560, FPS: 120, BitrateKbps: 30000}, 52},
	} {
		t.Run(tc.name, func(t *testing.T) {
			if err := tc.spec.Validate(); err != nil {
				t.Fatalf("valid spec rejected: %v", err)
			}
			if got := tc.spec.MinimumH264Level(); got != tc.want {
				t.Fatalf("MinimumH264Level(%+v) = %d, want %d", tc.spec, got, tc.want)
			}
		})
	}

	for _, invalid := range []StreamSpec{
		{Width: 318, FPS: 30, BitrateKbps: 2000},
		{Width: 1281, FPS: 30, BitrateKbps: 2000},
		{Width: 2562, FPS: 30, BitrateKbps: 2000},
		{Width: 1280, FPS: 0, BitrateKbps: 2000},
		{Width: 1280, FPS: 121, BitrateKbps: 2000},
		{Width: 1280, FPS: 30, BitrateKbps: 99},
		{Width: 1280, FPS: 30, BitrateKbps: 40001},
	} {
		if err := invalid.Validate(); err == nil {
			t.Fatalf("invalid spec accepted: %+v", invalid)
		}
	}
}

func TestEncoderPolicyNormalizationAndValidation(t *testing.T) {
	if got := NormalizeEncoderPolicy(""); got.Mode != EncoderAuto {
		t.Fatalf("empty mode normalized to %q, want %q", got.Mode, EncoderAuto)
	}
	if got := NormalizeEncoderPolicy("  VP8 "); got.Mode != EncoderVP8 {
		t.Fatalf("trimmed mode normalized to %q, want %q", got.Mode, EncoderVP8)
	}
	for _, valid := range []string{EncoderAuto, EncoderSoftware, EncoderVP8} {
		if err := NormalizeEncoderPolicy(valid).Validate(); err != nil {
			t.Fatalf("valid encoder %q rejected: %v", valid, err)
		}
	}
	if err := NormalizeEncoderPolicy("h265").Validate(); err == nil {
		t.Fatal("unsupported encoder mode accepted")
	}

	cfg := (Config{}).WithStreamSpec(StreamSpec{Width: 1600, FPS: 45, BitrateKbps: 7000}).
		WithEncoderPolicy(NormalizeEncoderPolicy("SOFTWARE"))
	if cfg.StreamSpec() != (StreamSpec{Width: 1600, FPS: 45, BitrateKbps: 7000}) || cfg.EncoderPolicy().Mode != EncoderSoftware {
		t.Fatalf("config accessors round-trip mismatch: %+v", cfg)
	}
}
