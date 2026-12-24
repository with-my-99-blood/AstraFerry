//go:build windows

package capture

import (
	"context"
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"syscall"
	"unsafe"

	"golang.org/x/sys/windows"
)

func hideConsole(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true}
}

func startCaptureProcess(ctx context.Context, path string, args []string, desktop string) (io.ReadCloser, func() error, error) {
	// Re-read after each privacy transition and encoder restart, before either launch path.
	args, err := primaryCaptureArgs(args, primaryPixels)
	if err != nil {
		return nil, nil, err
	}
	if desktop == "" || strings.EqualFold(desktop, `WinSta0\Default`) {
		return startDefaultCaptureProcess(ctx, path, args)
	}
	return startDesktopCaptureProcess(ctx, path, args, desktop)
}

func startDefaultCaptureProcess(ctx context.Context, path string, args []string) (io.ReadCloser, func() error, error) {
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

func startDesktopCaptureProcess(ctx context.Context, path string, args []string, desktop string) (io.ReadCloser, func() error, error) {
	if err := ctx.Err(); err != nil {
		return nil, nil, err
	}
	resolvedPath := path
	if !filepath.IsAbs(resolvedPath) {
		if lookedUp, err := exec.LookPath(resolvedPath); err == nil {
			resolvedPath = lookedUp
		}
	}

	stdoutR, stdoutW, err := os.Pipe()
	if err != nil {
		return nil, nil, fmt.Errorf("open FFmpeg output: %w", err)
	}
	stdoutWH := windows.Handle(stdoutW.Fd())
	if err := windows.SetHandleInformation(stdoutWH, windows.HANDLE_FLAG_INHERIT, windows.HANDLE_FLAG_INHERIT); err != nil {
		_ = stdoutR.Close()
		_ = stdoutW.Close()
		return nil, nil, fmt.Errorf("configure FFmpeg output: %w", err)
	}

	saInherit := windows.SecurityAttributes{
		Length:        uint32(unsafe.Sizeof(windows.SecurityAttributes{})),
		InheritHandle: 1,
	}
	nulPath, err := windows.UTF16PtrFromString("NUL")
	if err != nil {
		_ = stdoutR.Close()
		_ = stdoutW.Close()
		return nil, nil, fmt.Errorf("encode NUL path: %w", err)
	}
	stdinH, err := windows.CreateFile(
		nulPath,
		windows.GENERIC_READ,
		windows.FILE_SHARE_READ|windows.FILE_SHARE_WRITE,
		&saInherit,
		windows.OPEN_EXISTING,
		windows.FILE_ATTRIBUTE_NORMAL,
		0,
	)
	if err != nil {
		_ = stdoutR.Close()
		_ = stdoutW.Close()
		return nil, nil, fmt.Errorf("open NUL for FFmpeg stdin: %w", err)
	}
	defer windows.CloseHandle(stdinH)

	var stderrH windows.Handle
	curProc := windows.CurrentProcess()
	rawStderr := windows.Handle(os.Stderr.Fd())
	if rawStderr != 0 && rawStderr != windows.InvalidHandle {
		if dupErr := windows.DuplicateHandle(curProc, rawStderr, curProc, &stderrH, 0, true, windows.DUPLICATE_SAME_ACCESS); dupErr != nil {
			stderrH = 0
		}
	}
	if stderrH == 0 {
		if h, nulErr := windows.CreateFile(
			nulPath,
			windows.GENERIC_WRITE,
			windows.FILE_SHARE_READ|windows.FILE_SHARE_WRITE,
			&saInherit,
			windows.OPEN_EXISTING,
			windows.FILE_ATTRIBUTE_NORMAL,
			0,
		); nulErr == nil {
			stderrH = h
		}
	}
	if stderrH != 0 {
		defer windows.CloseHandle(stderrH)
	}

	desktopUTF16, err := windows.UTF16FromString(desktop)
	if err != nil {
		_ = stdoutR.Close()
		_ = stdoutW.Close()
		return nil, nil, fmt.Errorf("encode desktop name: %w", err)
	}
	appName, err := windows.UTF16PtrFromString(resolvedPath)
	if err != nil {
		_ = stdoutR.Close()
		_ = stdoutW.Close()
		return nil, nil, fmt.Errorf("encode FFmpeg path: %w", err)
	}
	cmdLineStr := windows.ComposeCommandLine(append([]string{resolvedPath}, args...))
	cmdLine, err := windows.UTF16PtrFromString(cmdLineStr)
	if err != nil {
		_ = stdoutR.Close()
		_ = stdoutW.Close()
		return nil, nil, fmt.Errorf("encode FFmpeg command line: %w", err)
	}

	handles := []windows.Handle{stdinH, stdoutWH}
	if stderrH != 0 {
		handles = append(handles, stderrH)
	}
	attrList, err := windows.NewProcThreadAttributeList(1)
	if err != nil {
		_ = stdoutR.Close()
		_ = stdoutW.Close()
		return nil, nil, fmt.Errorf("create process attributes: %w", err)
	}
	defer attrList.Delete()
	if err := attrList.Update(
		windows.PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
		unsafe.Pointer(&handles[0]),
		uintptr(len(handles))*unsafe.Sizeof(handles[0]),
	); err != nil {
		_ = stdoutR.Close()
		_ = stdoutW.Close()
		return nil, nil, fmt.Errorf("configure process handles: %w", err)
	}

	var siEx windows.StartupInfoEx
	siEx.StartupInfo.Cb = uint32(unsafe.Sizeof(siEx))
	siEx.StartupInfo.Desktop = &desktopUTF16[0]
	siEx.StartupInfo.Flags = windows.STARTF_USESTDHANDLES | windows.STARTF_USESHOWWINDOW
	siEx.StartupInfo.ShowWindow = windows.SW_HIDE
	siEx.StartupInfo.StdInput = stdinH
	siEx.StartupInfo.StdOutput = stdoutWH
	siEx.StartupInfo.StdErr = stderrH
	siEx.ProcThreadAttributeList = attrList.List()

	var pi windows.ProcessInformation
	creationFlags := uint32(windows.CREATE_NO_WINDOW | windows.EXTENDED_STARTUPINFO_PRESENT)

	syscall.ForkLock.Lock()
	createErr := windows.CreateProcess(
		appName,
		cmdLine,
		nil,
		nil,
		true,
		creationFlags,
		nil,
		nil,
		&siEx.StartupInfo,
		&pi,
	)
	syscall.ForkLock.Unlock()
	runtime.KeepAlive(desktopUTF16)
	runtime.KeepAlive(handles)
	runtime.KeepAlive(attrList)
	runtime.KeepAlive(&siEx)
	runtime.KeepAlive(stdoutW)

	// Parent never writes to child stdout; close immediately so EOF propagates
	// as soon as the child exits or is terminated.
	_ = stdoutW.Close()
	if createErr != nil {
		_ = stdoutR.Close()
		return nil, nil, fmt.Errorf("start FFmpeg on %s: %w", desktop, createErr)
	}
	_ = windows.CloseHandle(pi.Thread)

	done := make(chan struct{})
	var procMu sync.Mutex
	procClosed := false
	go func() {
		select {
		case <-done:
			return
		case <-ctx.Done():
			procMu.Lock()
			if !procClosed {
				_ = windows.TerminateProcess(pi.Process, 1)
			}
			procMu.Unlock()
		}
	}()

	var waitOnce sync.Once
	var waitErr error
	wait := func() error {
		waitOnce.Do(func() {
			event, err := windows.WaitForSingleObject(pi.Process, windows.INFINITE)
			var exitCode uint32
			var codeErr error
			if err == nil && event == windows.WAIT_OBJECT_0 {
				codeErr = windows.GetExitCodeProcess(pi.Process, &exitCode)
			}
			close(done)
			procMu.Lock()
			procClosed = true
			_ = windows.CloseHandle(pi.Process)
			procMu.Unlock()
			_ = stdoutR.Close()

			if err != nil {
				waitErr = fmt.Errorf("wait FFmpeg: %w", err)
			} else if event != windows.WAIT_OBJECT_0 {
				waitErr = fmt.Errorf("wait FFmpeg: unexpected wait result %d", event)
			} else if codeErr != nil {
				waitErr = fmt.Errorf("get FFmpeg exit code: %w", codeErr)
			} else if exitCode != 0 {
				waitErr = fmt.Errorf("exit status %d", exitCode)
			}
		})
		return waitErr
	}
	return stdoutR, wait, nil
}
