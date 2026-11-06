package main

import (
	"context"
	"errors"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync"
)

// Only the executable selected on the Windows host can be launched.
// The controller supplies neither a path nor arguments.
type localGame struct {
	path string
	mu   sync.Mutex
	cmd  *exec.Cmd
}

func prepareGame(path string) (*localGame, error) {
	if path == "" {
		return nil, nil
	}
	if !hostIsElevated() {
		return nil, errors.New("start the host as administrator on the PC before authorizing a game")
	}
	path, err := filepath.Abs(path)
	if err != nil {
		return nil, err
	}
	info, err := os.Stat(path)
	if err != nil || !info.Mode().IsRegular() || !strings.EqualFold(filepath.Ext(path), ".exe") {
		return nil, errors.New("the authorized game must be an existing .exe file")
	}
	return &localGame{path: path}, nil
}

func (g *localGame) launch(ctx context.Context) string {
	if g == nil {
		return "unavailable"
	}
	g.mu.Lock()
	defer g.mu.Unlock()
	if ctx.Err() != nil || !ordinaryInputDesktop() {
		return "unavailable"
	}
	if g.cmd != nil {
		return "running"
	}
	cmd := exec.Command(g.path)
	cmd.Dir = filepath.Dir(g.path)
	if err := cmd.Start(); err != nil {
		return "failed"
	}
	g.cmd = cmd
	go func() {
		_ = cmd.Wait()
		g.mu.Lock()
		g.cmd = nil
		g.mu.Unlock()
	}()
	return "started"
}
