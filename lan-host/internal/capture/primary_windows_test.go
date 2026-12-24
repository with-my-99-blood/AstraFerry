package capture

import (
	"strings"
	"testing"
)

func TestPrimaryCaptureTransition(t *testing.T) {
	args := Config{FPS: 60, Width: 1280, BitrateKbps: 5000}.args()
	for _, h := range []uint32{1600, 1440, 1600} {
		got, err := primaryCaptureArgs(args, func() (uint32, uint32) { return 2560, h })
		want := "2560x1600"
		if h == 1440 {
			want = "2560x1440"
		}
		if err != nil || !strings.Contains(strings.Join(got, " "), "-offset_x 0 -offset_y 0 -video_size "+want+" -i desktop") || strings.Contains(strings.Join(args, " "), "-video_size") {
			t.Fatalf("%v %v", got, err)
		}
	}
	if _, err := primaryCaptureArgs(args, func() (uint32, uint32) { return 0, 0 }); err == nil {
		t.Fatal("unbounded desktop capture")
	}
	for _, source := range []string{"hwnd=123", "testsrc2"} {
		_, err := primaryCaptureArgs([]string{"-i", source}, func() (uint32, uint32) { panic("unexpected display query") })
		if err != nil {
			t.Fatal(err)
		}
	}
}
