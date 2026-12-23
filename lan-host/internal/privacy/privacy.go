// Package privacy supervises the Windows privacy curtain process.
package privacy

import (
	"bufio"
	"context"
	"crypto/rand"
	"encoding/hex"
	"errors"
	"fmt"
	"io"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"time"
)

var installedPathFunc = installedHelperPath

// ResolveHelper returns the installed UIAccess privacy helper under
// %ProgramFiles%\RemoteInput\remote-input-privacy.exe when present,
// otherwise falling back to the portable helper path.
func ResolveHelper(fallback string) string {
	candidate := installedPathFunc()
	if candidate != "" && filepath.IsAbs(candidate) {
		if info, err := os.Stat(candidate); err == nil && !info.IsDir() {
			return candidate
		}
	}
	return fallback
}

// Session owns a curtain. Closing its input lease restores the physical display.
type Session struct {
	virtual bool
	process *os.Process
	handle  uintptr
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

	resolved := ResolveHelper(helper)
	if !samePath(resolved, helper) {
		session, err := startViaLease(ctx, resolved, shellExecuteHidden)
		if err == nil {
			return session, nil
		}
		if ctx.Err() != nil {
			return nil, ctx.Err()
		}
		// Fall back to the portable helper if the installed UIAccess binary
		// cannot start (e.g. certificate removed or signature invalid).
	}
	return startViaStdio(ctx, helper, false)
}

func samePath(a, b string) bool {
	ca, cb := filepath.Clean(a), filepath.Clean(b)
	if runtime.GOOS == "windows" {
		return strings.EqualFold(ca, cb)
	}
	return ca == cb
}

func StartVirtual(ctx context.Context, helper string) (*Session, error) {
	if runtime.GOOS != "windows" || !filepath.IsAbs(helper) {
		return nil, errors.New("invalid virtual screen helper")
	}
	return startViaStdio(ctx, helper, true)
}

func startViaStdio(ctx context.Context, helper string, virtual bool) (*Session, error) {
	arg := "--run"
	if virtual {
		arg = "--virtual"
	}
	cmd := exec.Command(helper, arg)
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

	session := &Session{virtual: virtual, process: cmd.Process, input: input, done: make(chan struct{})}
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

	return waitReady(ctx, session, ready)
}

func startViaLease(ctx context.Context, helper string, launch func(exePath, args string) (uintptr, error)) (*Session, error) {
	var raw [16]byte
	if _, err := rand.Read(raw[:]); err != nil {
		return nil, fmt.Errorf("generate privacy lease token: %w", err)
	}
	token := hex.EncodeToString(raw[:])

	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return nil, fmt.Errorf("listen for privacy helper: %w", err)
	}
	defer func() {
		if listener != nil {
			_ = listener.Close()
		}
	}()

	args := fmt.Sprintf("--run --lease %s %s", listener.Addr().String(), token)
	handle, err := launch(helper, args)
	if err != nil {
		return nil, err
	}

	conn, br, err := acceptLeaseConn(ctx, listener, token, 5*time.Second)
	if err != nil {
		closeProcessHandle(handle)
		return nil, err
	}
	_ = listener.Close()
	listener = nil

	session := &Session{handle: handle, input: conn, done: make(chan struct{})}
	ready := make(chan bool, 1)
	go func() {
		defer closeProcessHandle(session.handle)
		reader := bufio.NewScanner(br)
		ready <- reader.Scan() && reader.Text() == "ready"
		_, _ = io.Copy(io.Discard, br)
		close(session.done)
	}()
	if _, err := io.WriteString(conn, "P"); err != nil {
		session.Close()
		return nil, fmt.Errorf("signal privacy helper: %w", err)
	}
	go session.keepAlive(ctx)

	return waitReady(ctx, session, ready)
}

func acceptLeaseConn(ctx context.Context, listener net.Listener, token string, timeout time.Duration) (net.Conn, *bufio.Reader, error) {
	tcpListener, _ := listener.(*net.TCPListener)
	deadline := time.Now().Add(timeout)
	for {
		if err := ctx.Err(); err != nil {
			return nil, nil, err
		}
		if tcpListener != nil {
			_ = tcpListener.SetDeadline(deadline)
		}
		conn, err := listener.Accept()
		if err != nil {
			return nil, nil, fmt.Errorf("wait for privacy helper connection: %w", err)
		}
		_ = conn.SetReadDeadline(deadline)
		br := bufio.NewReader(conn)
		line, err := br.ReadString('\n')
		if err != nil || strings.TrimSpace(line) != token {
			_ = conn.Close()
			if time.Now().After(deadline) {
				return nil, nil, errors.New("privacy helper lease authentication timed out")
			}
			continue
		}
		_ = conn.SetReadDeadline(time.Time{})
		return conn, br, nil
	}
}

func waitReady(ctx context.Context, session *Session, ready <-chan bool) (*Session, error) {
	timeout := 5 * time.Second
	if session.virtual {
		timeout = 10 * time.Second
	}
	timer := time.NewTimer(timeout)
	defer timer.Stop()
	select {
	case success := <-ready:
		if success && ctx.Err() == nil {
			return session, nil
		}
		session.Close()
		if session.virtual {
			return nil, errors.New("unable to activate isolated virtual output")
		}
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
		if s.virtual {
			// A process that has changed display topology must finish restoring it.
			// Closing stdin also covers unexpected host termination.
			<-s.done
			return
		}
		timer := time.NewTimer(2 * time.Second)
		defer timer.Stop()
		select {
		case <-s.done:
			return
		case <-timer.C:
			// The process owns every cover. If its GUI thread stalls,
			// terminating it also removes the covers.
			if s.process != nil {
				_ = s.process.Kill()
			}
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
