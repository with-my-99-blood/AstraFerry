//go:build !windows

package capture

import (
	"context"
	"fmt"
	"io"
	"os"
	"os/exec"
)

func hideConsole(*exec.Cmd) {}

func startCaptureProcess(ctx context.Context, path string, args []string, _ string) (io.ReadCloser, func() error, error) {
	cmd := exec.CommandContext(ctx, path, args...)
	hideConsole(cmd)
	cmd.Stderr = os.Stderr
	out, err := cmd.StdoutPipe()
	if err != nil {
		return nil, nil, fmt.Errorf("open FFmpeg output: %w", err)
	}
	if err := cmd.Start(); err != nil {
		_ = out.Close()
		return nil, nil, fmt.Errorf("start FFmpeg: %w", err)
	}
	return out, cmd.Wait, nil
}
