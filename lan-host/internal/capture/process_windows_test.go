//go:build windows

package capture

import (
	"context"
	"io"
	"os"
	"strings"
	"testing"
	"time"
)

func TestHelperDesktopCaptureChild(t *testing.T) {
	mode := os.Getenv("REMOTE_TEST_CAPTURE_CHILD")
	if mode == "" {
		return
	}
	switch mode {
	case "echo":
		_, _ = io.WriteString(os.Stdout, "desktop-capture-ok\n")
		os.Exit(0)
	case "exit7":
		_, _ = io.WriteString(os.Stdout, "before-exit\n")
		os.Exit(7)
	case "sleep":
		_, _ = io.WriteString(os.Stdout, "ready\n")
		time.Sleep(30 * time.Second)
		os.Exit(0)
	}
}

func TestStartDesktopCaptureProcessWindows(t *testing.T) {
	exe, err := os.Executable()
	if err != nil {
		t.Fatal(err)
	}

	t.Run("captures stdout and zero exit status", func(t *testing.T) {
		t.Setenv("REMOTE_TEST_CAPTURE_CHILD", "echo")
		ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		out, wait, err := startDesktopCaptureProcess(ctx, exe, []string{"-test.run=^TestHelperDesktopCaptureChild$"}, `WinSta0\Default`)
		if err != nil {
			t.Fatalf("startDesktopCaptureProcess failed: %v", err)
		}
		data, readErr := io.ReadAll(out)
		waitErr := wait()
		if readErr != nil {
			t.Fatalf("read stdout failed: %v", readErr)
		}
		if waitErr != nil {
			t.Fatalf("wait returned error: %v", waitErr)
		}
		if string(data) != "desktop-capture-ok\n" {
			t.Fatalf("stdout = %q, want %q", string(data), "desktop-capture-ok\n")
		}
	})

	t.Run("propagates non-zero exit code", func(t *testing.T) {
		t.Setenv("REMOTE_TEST_CAPTURE_CHILD", "exit7")
		ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		out, wait, err := startDesktopCaptureProcess(ctx, exe, []string{"-test.run=^TestHelperDesktopCaptureChild$"}, `WinSta0\Default`)
		if err != nil {
			t.Fatalf("startDesktopCaptureProcess failed: %v", err)
		}
		data, _ := io.ReadAll(out)
		waitErr := wait()
		if string(data) != "before-exit\n" {
			t.Fatalf("stdout = %q, want %q", string(data), "before-exit\n")
		}
		if waitErr == nil || !strings.Contains(waitErr.Error(), "exit status 7") {
			t.Fatalf("wait error = %v, want exit status 7", waitErr)
		}
	})

	t.Run("terminates process promptly on context cancel", func(t *testing.T) {
		t.Setenv("REMOTE_TEST_CAPTURE_CHILD", "sleep")
		ctx, cancel := context.WithCancel(context.Background())
		out, wait, err := startDesktopCaptureProcess(ctx, exe, []string{"-test.run=^TestHelperDesktopCaptureChild$"}, `WinSta0\Default`)
		if err != nil {
			cancel()
			t.Fatalf("startDesktopCaptureProcess failed: %v", err)
		}
		var buf [6]byte
		if _, err := io.ReadFull(out, buf[:]); err != nil {
			cancel()
			_ = wait()
			t.Fatalf("did not receive ready line from child: %v", err)
		}
		if string(buf[:]) != "ready\n" {
			cancel()
			_ = wait()
			t.Fatalf("unexpected child output %q", string(buf[:]))
		}
		start := time.Now()
		cancel()
		_, _ = io.ReadAll(out)
		_ = wait()
		if elapsed := time.Since(start); elapsed > 2*time.Second {
			t.Fatalf("cancelled desktop capture process took too long to exit: %s", elapsed)
		}
	})

	t.Run("returns error on missing executable without leaking", func(t *testing.T) {
		ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		_, _, err := startDesktopCaptureProcess(ctx, `C:\nonexistent\remote-input-missing-ffmpeg.exe`, nil, `WinSta0\Default`)
		if err == nil {
			t.Fatal("expected error for missing executable")
		}
	})

	t.Run("streams real FFmpeg frames via CreateProcess", func(t *testing.T) {
		ffmpeg := os.Getenv("REMOTE_TEST_FFMPEG")
		if ffmpeg == "" {
			t.Skip("set REMOTE_TEST_FFMPEG to test real FFmpeg over CreateProcess")
		}
		ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
		defer cancel()
		cfg := Config{FPS: 30, Width: 320, BitrateKbps: 300, TestPattern: true}
		out, wait, err := startDesktopCaptureProcess(ctx, ffmpeg, cfg.args(), `WinSta0\Default`)
		if err != nil {
			t.Fatalf("startDesktopCaptureProcess(ffmpeg) failed: %v", err)
		}
		frames := 0
		readErr := readIVF(ctx, out, func(frame []byte, _ time.Duration) error {
			frames++
			if frames == 3 {
				cancel()
			}
			return nil
		})
		_ = wait()
		if frames != 3 {
			t.Fatalf("expected 3 frames from FFmpeg via CreateProcess, got %d (readErr=%v)", frames, readErr)
		}
	})
}
