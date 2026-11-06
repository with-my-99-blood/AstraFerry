// Package privacy supervises the Windows privacy curtain process.
package privacy

import (
	"bufio"
	"context"
	"errors"
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"sync"
	"time"
)

// Session owns a curtain. Closing its input pipe restores the physical display.
type Session struct {
	process *os.Process
	input   io.WriteCloser
	done    chan struct{}
	stop    sync.Once
	err     error
}

// Start verifies the capture path on the active desktop before the helper
// covers the physical displays. The context must end with the controller
// session. A cancelled or abandoned start never leaves a curtain running.
func Start(ctx context.Context, helper string) (*Session, error) {
	if runtime.GOOS != "windows" {
		return nil, errors.New("the privacy curtain requires Windows")
	}
	if !filepath.IsAbs(helper) {
		return nil, errors.New("the privacy helper path must be absolute")
	}
	if err := ctx.Err(); err != nil {
		return nil, err
	}

	cmd := exec.Command(helper, "--run")
	configureCommand(cmd)
	cmd.Stderr = os.Stderr
	input, err := cmd.StdinPipe()
	if err != nil {
		return nil, fmt.Errorf("open privacy helper input: %w", err)
	}
	output, err := cmd.StdoutPipe()
	if err != nil {
		_ = input.Close()
		return nil, fmt.Errorf("open privacy helper output: %w", err)
	}
	if err := cmd.Start(); err != nil {
		_ = input.Close()
		_ = output.Close()
		return nil, fmt.Errorf("start privacy helper: %w", err)
	}

	session := &Session{process: cmd.Process, input: input, done: make(chan struct{})}
	ready := make(chan bool, 1)
	go func() {
		reader := bufio.NewScanner(output)
		ready <- reader.Scan() && reader.Text() == "ready"
		_, _ = io.Copy(io.Discard, output)
		session.err = cmd.Wait()
		close(session.done)
	}()
	if _, err := io.WriteString(input, "P"); err != nil {
		session.Close()
		return nil, fmt.Errorf("signal privacy helper: %w", err)
	}
	go session.keepAlive(ctx)

	timer := time.NewTimer(5 * time.Second)
	defer timer.Stop()
	select {
	case success := <-ready:
		if success && ctx.Err() == nil {
			return session, nil
		}
		session.Close()
		return nil, errors.New("privacy curtain could not verify capture exclusion")
	case <-ctx.Done():
		session.Close()
		return nil, ctx.Err()
	case <-timer.C:
		session.Close()
		return nil, errors.New("privacy curtain startup timed out")
	}
}

// Done closes when the helper exits, including when local Esc is pressed.
func (s *Session) Done() <-chan struct{} { return s.done }

// Err returns the helper's exit error after Done closes.
func (s *Session) Err() error {
	select {
	case <-s.done:
		return s.err
	default:
		return nil
	}
}

// Close stops the curtain and waits for it to restore the display.
func (s *Session) Close() {
	s.stop.Do(func() {
		_ = s.input.Close()
		timer := time.NewTimer(2 * time.Second)
		defer timer.Stop()
		select {
		case <-s.done:
			return
		case <-timer.C:
			// The process owns every cover. If its GUI thread stalls,
			// terminating it also removes the covers.
			_ = s.process.Kill()
		}
		timer.Reset(time.Second)
		select {
		case <-s.done:
		case <-timer.C:
		}
	})
}

func (s *Session) keepAlive(ctx context.Context) {
	ticker := time.NewTicker(2 * time.Second)
	defer ticker.Stop()
	for {
		select {
		case <-ctx.Done():
			s.Close()
			return
		case <-s.done:
			return
		case <-ticker.C:
			if _, err := io.WriteString(s.input, "P"); err != nil {
				s.Close()
				return
			}
		}
	}
}
