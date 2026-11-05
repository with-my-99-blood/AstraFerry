package capture

import (
	"bytes"
	"context"
	"encoding/binary"
	"os"
	"testing"
	"time"
)

func TestIVFRejectsOversizedFrame(t *testing.T) {
	stream := make([]byte, 44)
	copy(stream[:4], "DKIF")
	binary.LittleEndian.PutUint16(stream[6:8], 32)
	copy(stream[8:12], "VP80")
	binary.LittleEndian.PutUint32(stream[32:36], maxFrameBytes+1)
	err := readIVF(context.Background(), bytes.NewReader(stream), func([]byte) error {
		t.Fatal("oversized frame reached sender")
		return nil
	})
	if err == nil || err.Error() != "invalid IVF frame size 4194305" {
		t.Fatalf("expected size rejection before reading payload, got %v", err)
	}
}

// Set REMOTE_TEST_FFMPEG to a compatible executable to exercise the actual
// encoder and child process cleanup without capturing the user's desktop.
func TestFFmpegSyntheticFrames(t *testing.T) {
	path := os.Getenv("REMOTE_TEST_FFMPEG")
	if path == "" {
		t.Skip("set REMOTE_TEST_FFMPEG to test synthetic capture")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
	defer cancel()
	config := Config{FPS: 30, Width: 1280, BitrateKbps: 1800, TestPattern: true}
	frames := 0
	err := stream(ctx, path, config.args(), func(frame []byte) error {
		frames++
		if frames == 1 && (len(frame) < 6 || frame[0]&1 != 0 || !bytes.Equal(frame[3:6], []byte{0x9d, 1, 0x2a})) {
			t.Error("first frame is missing the VP8 keyframe signature")
			cancel()
		}
		if frames == 3 {
			cancel()
		}
		return nil
	})
	if err != nil || frames != 3 {
		t.Fatalf("synthetic capture sent %d of 3 expected frames: %v", frames, err)
	}
}
