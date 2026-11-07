//go:build !windows

package audio

import (
	"context"
	"errors"
	"io"
	"os/exec"
)

func hideConsole(*exec.Cmd) {}

func independentAvailable() bool { return false }

func openLoopback(context.Context, string, bool) (pcmFormat, io.ReadCloser, error) {
	return pcmFormat{}, nil, errors.New("system audio loopback requires Windows")
}
