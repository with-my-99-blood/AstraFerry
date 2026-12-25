package privacy

import (
	"bufio"
	"context"
	"io"
	"net"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestResolveHelperPrefersInstalledWhenPresent(t *testing.T) {
	dir := t.TempDir()
	installed := filepath.Join(dir, "remote-input-privacy.exe")
	fallback := filepath.Join(dir, "portable", "remote-input-privacy.exe")

	orig := installedPathFunc
	t.Cleanup(func() { installedPathFunc = orig })
	installedPathFunc = func() string { return installed }

	if got := ResolveHelper(fallback); got != fallback {
		t.Fatalf("expected fallback %q when installed binary missing, got %q", fallback, got)
	}

	if err := os.WriteFile(installed, []byte("stub"), 0o600); err != nil {
		t.Fatalf("write stub: %v", err)
	}
	if got := ResolveHelper(fallback); got != installed {
		t.Fatalf("expected installed %q when present, got %q", installed, got)
	}
}

func TestStartRejectsRelativePathAndCancelledContext(t *testing.T) {
	if _, err := Start(context.Background(), "remote-input-privacy.exe"); err == nil {
		t.Fatal("expected error for relative helper path")
	}
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	if _, err := Start(ctx, filepath.Join(t.TempDir(), "remote-input-privacy.exe")); err == nil {
		t.Fatal("expected error for cancelled context")
	}
}

func TestStartViaLeaseHandshakeAndShutdown(t *testing.T) {
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()

	clientDone := make(chan error, 1)
	launch := func(_ string, args string) (uintptr, error) {
		fields := strings.Fields(args)
		if len(fields) != 4 || fields[0] != "--run" || fields[1] != "--lease" {
			t.Errorf("unexpected lease args: %q", args)
		}
		addr, token := fields[2], fields[3]
		go func() {
			conn, err := net.DialTimeout("tcp", addr, 2*time.Second)
			if err != nil {
				clientDone <- err
				return
			}
			defer conn.Close()
			if _, err := io.WriteString(conn, token+"\n"); err != nil {
				clientDone <- err
				return
			}
			var ping [1]byte
			if _, err := io.ReadFull(conn, ping[:]); err != nil || ping[0] != 'P' {
				clientDone <- err
				return
			}
			if _, err := io.WriteString(conn, "ready\n"); err != nil {
				clientDone <- err
				return
			}
			_, _ = io.Copy(io.Discard, bufio.NewReader(conn))
			clientDone <- nil
		}()
		return 0, nil
	}

	session, err := startViaLease(ctx, "fake-helper.exe", launch)
	if err != nil {
		t.Fatalf("startViaLease failed: %v", err)
	}
	session.Close()
	select {
	case <-session.Done():
	case <-time.After(2 * time.Second):
		t.Fatal("session.Done() did not close after Close()")
	}
	select {
	case err := <-clientDone:
		if err != nil {
			t.Fatalf("mock client error: %v", err)
		}
	case <-time.After(2 * time.Second):
		t.Fatal("mock client did not exit on EOF")
	}
}

func newStubSession() (*Session, func()) {
	done := make(chan struct{})
	s := &Session{
		done: done,
		closeFn: func() {
			select {
			case <-done:
			default:
				close(done)
			}
		},
	}
	return s, s.closeFn
}

func TestComposeSessionsLinksBothDesktopsAndContextCancel(t *testing.T) {
	t.Run("explicit close stops both children", func(t *testing.T) {
		p, _ := newStubSession()
		s, _ := newStubSession()
		combined := composeSessions(context.Background(), p, s)
		combined.Close()
		for name, ch := range map[string]<-chan struct{}{"primary": p.Done(), "secondary": s.Done(), "combined": combined.Done()} {
			select {
			case <-ch:
			case <-time.After(time.Second):
				t.Fatalf("%s did not close", name)
			}
		}
	})

	t.Run("winlogon Esc closes default curtain", func(t *testing.T) {
		p, _ := newStubSession()
		s, finishSecondary := newStubSession()
		combined := composeSessions(context.Background(), p, s)
		finishSecondary()
		for name, ch := range map[string]<-chan struct{}{"primary": p.Done(), "combined": combined.Done()} {
			select {
			case <-ch:
			case <-time.After(time.Second):
				t.Fatalf("%s did not close after secondary exited", name)
			}
		}
	})

	t.Run("default Esc closes winlogon curtain", func(t *testing.T) {
		p, finishPrimary := newStubSession()
		s, _ := newStubSession()
		combined := composeSessions(context.Background(), p, s)
		finishPrimary()
		for name, ch := range map[string]<-chan struct{}{"secondary": s.Done(), "combined": combined.Done()} {
			select {
			case <-ch:
			case <-time.After(time.Second):
				t.Fatalf("%s did not close after primary exited", name)
			}
		}
	})

	t.Run("context cancel stops both without deadlock", func(t *testing.T) {
		ctx, cancel := context.WithCancel(context.Background())
		p, _ := newStubSession()
		s, _ := newStubSession()
		combined := composeSessions(ctx, p, s)
		cancel()
		for name, ch := range map[string]<-chan struct{}{"primary": p.Done(), "secondary": s.Done(), "combined": combined.Done()} {
			select {
			case <-ch:
			case <-time.After(time.Second):
				t.Fatalf("%s did not close on context cancel", name)
			}
		}
	})
}
