package main

import (
	"context"
	"io"
	"log"
	"os"
	"os/exec"
	"time"
)

type bridgeProcess struct {
	input  *os.File
	output *os.File
	done   chan struct{}
	err    error // Written before done is closed.
}

func bridgeArgs(dryRun, followDesktop bool) []string {
	var args []string
	if dryRun {
		args = append(args, "--dry-run")
	}
	if followDesktop && !dryRun {
		args = append(args, "--follow-desktop")
	}
	return args
}

func startBridge(ctx context.Context, path string, dryRun, followDesktop bool) (*bridgeProcess, error) {
	childInput, input, err := os.Pipe()
	if err != nil {
		return nil, err
	}
	defer childInput.Close()
	output, childOutput, err := os.Pipe()
	if err != nil {
		input.Close()
		return nil, err
	}
	defer childOutput.Close()
	args := bridgeArgs(dryRun, followDesktop)
	command := exec.Command(path, args...)
	configureBridge(command)
	command.Stdin, command.Stdout, command.Stderr = childInput, childOutput, os.Stderr
	if err := command.Start(); err != nil {
		input.Close()
		output.Close()
		return nil, err
	}
	process := &bridgeProcess{input: input, output: output, done: make(chan struct{})}
	go func() {
		process.err = command.Wait()
		close(process.done)
	}()
	go func() {
		select {
		case <-process.done:
			return
		case <-ctx.Done():
		}
		// EOF asks the Rust bridge to release inputs before it exits. A separate
		// process group keeps the host's Ctrl+C from interrupting this cleanup.
		_ = input.Close()
		timer := time.NewTimer(5 * time.Second)
		defer timer.Stop()
		select {
		case <-process.done:
		case <-timer.C:
			log.Print("input bridge did not shut down; terminating it")
			_ = command.Process.Kill()
		}
	}()
	return process, nil
}

func (b *bridgeProcess) exchange(frame inputFrame) (byte, error) {
	var buffer [2 + maxPacket]byte
	buffer[0], buffer[1] = frame.lane, frame.size
	copy(buffer[2:], frame.packet[:frame.size])
	if _, err := b.input.Write(buffer[:2+frame.size]); err != nil {
		return 0, err
	}
	if _, err := io.ReadFull(b.output, buffer[:1]); err != nil {
		return 0, err
	}
	return buffer[0], nil
}

func (b *bridgeProcess) close() error {
	_ = b.input.Close()
	<-b.done
	_ = b.output.Close()
	return b.err
}
