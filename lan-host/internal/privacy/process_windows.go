//go:build windows

package privacy

import (
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"sync"
	"syscall"
	"unsafe"

	"golang.org/x/sys/windows"
)

var (
	shell32                 = windows.NewLazySystemDLL("shell32.dll")
	procShellExecuteEx      = shell32.NewProc("ShellExecuteExW")
	magnification           = windows.NewLazySystemDLL("Magnification.dll")
	procMagInitialize       = magnification.NewProc("MagInitialize")
	procMagUninitialize     = magnification.NewProc("MagUninitialize")
	procMagShowSystemCursor = magnification.NewProc("MagShowSystemCursor")
	cursorRestoreMu         sync.Mutex
)

type shellExecuteInfo struct {
	cbSize         uint32
	fMask          uint32
	hwnd           uintptr
	lpVerb         *uint16
	lpFile         *uint16
	lpParameters   *uint16
	lpDirectory    *uint16
	nShow          int32
	hInstApp       uintptr
	lpIDList       uintptr
	lpClass        *uint16
	hkeyClass      uintptr
	dwHotKey       uint32
	hIconOrMonitor uintptr
	hProcess       windows.Handle
}

const (
	seeMaskNoCloseProcess = 0x00000040
	seeMaskNoAsync        = 0x00000100
	seeMaskFlagNoUI       = 0x00000400
	swHide                = 0
)

func configureCommand(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{
		HideWindow:    true,
		CreationFlags: windows.CREATE_NO_WINDOW,
	}
}

func installedHelperPath() string {
	programFiles := os.Getenv("ProgramFiles")
	if programFiles == "" {
		return ""
	}
	return filepath.Join(programFiles, "RemoteInput", "remote-input-privacy.exe")
}

func shellExecuteHidden(exePath, args string) (uintptr, error) {
	verbPtr, err := windows.UTF16PtrFromString("open")
	if err != nil {
		return 0, err
	}
	filePtr, err := windows.UTF16PtrFromString(exePath)
	if err != nil {
		return 0, err
	}
	argsPtr, err := windows.UTF16PtrFromString(args)
	if err != nil {
		return 0, err
	}
	dirPtr, err := windows.UTF16PtrFromString(filepath.Dir(exePath))
	if err != nil {
		return 0, err
	}

	sei := shellExecuteInfo{
		cbSize:       uint32(unsafe.Sizeof(shellExecuteInfo{})),
		fMask:        seeMaskNoCloseProcess | seeMaskNoAsync | seeMaskFlagNoUI,
		lpVerb:       verbPtr,
		lpFile:       filePtr,
		lpParameters: argsPtr,
		lpDirectory:  dirPtr,
		nShow:        swHide,
	}
	r1, _, callErr := procShellExecuteEx.Call(uintptr(unsafe.Pointer(&sei)))
	if r1 == 0 {
		if callErr != nil && callErr != windows.ERROR_SUCCESS {
			return 0, fmt.Errorf("ShellExecuteEx(%s): %w", exePath, callErr)
		}
		return 0, fmt.Errorf("ShellExecuteEx(%s) failed", exePath)
	}
	return uintptr(sei.hProcess), nil
}

func closeProcessHandle(h uintptr) {
	if h != 0 {
		_ = windows.CloseHandle(windows.Handle(h))
	}
}

// restoreSystemCursor acts as a failsafe in case the privacy helper exited
// abnormally while Magnification.dll had hidden the physical system cursor.
// Magnification runtime init/uninit is not thread-safe and requires OS-thread
// affinity, so calls are serialized on a locked OS thread.
func restoreSystemCursor() {
	cursorRestoreMu.Lock()
	defer cursorRestoreMu.Unlock()
	if err := magnification.Load(); err != nil {
		return
	}
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	r1, _, _ := procMagInitialize.Call()
	if r1 == 0 {
		return
	}
	_, _, _ = procMagShowSystemCursor.Call(1)
	_, _, _ = procMagUninitialize.Call()
}

func startHelperProcessOnDesktop(helper string, args []string, desktop string) (io.WriteCloser, io.ReadCloser, func() error, func(), error) {
	stdinR, stdinW, err := os.Pipe()
	if err != nil {
		return nil, nil, nil, nil, fmt.Errorf("open privacy stdin pipe: %w", err)
	}
	stdoutR, stdoutW, err := os.Pipe()
	if err != nil {
		_ = stdinR.Close()
		_ = stdinW.Close()
		return nil, nil, nil, nil, fmt.Errorf("open privacy stdout pipe: %w", err)
	}
	closePipes := func() {
		_ = stdinR.Close()
		_ = stdinW.Close()
		_ = stdoutR.Close()
		_ = stdoutW.Close()
	}

	stdinRH := windows.Handle(stdinR.Fd())
	stdoutWH := windows.Handle(stdoutW.Fd())
	if err := windows.SetHandleInformation(stdinRH, windows.HANDLE_FLAG_INHERIT, windows.HANDLE_FLAG_INHERIT); err != nil {
		closePipes()
		return nil, nil, nil, nil, fmt.Errorf("configure privacy stdin: %w", err)
	}
	if err := windows.SetHandleInformation(stdoutWH, windows.HANDLE_FLAG_INHERIT, windows.HANDLE_FLAG_INHERIT); err != nil {
		closePipes()
		return nil, nil, nil, nil, fmt.Errorf("configure privacy stdout: %w", err)
	}

	var stderrH windows.Handle
	curProc := windows.CurrentProcess()
	rawStderr := windows.Handle(os.Stderr.Fd())
	if rawStderr != 0 && rawStderr != windows.InvalidHandle {
		if dupErr := windows.DuplicateHandle(curProc, rawStderr, curProc, &stderrH, 0, true, windows.DUPLICATE_SAME_ACCESS); dupErr != nil {
			stderrH = 0
		}
	}
	if stderrH == 0 {
		saInherit := windows.SecurityAttributes{
			Length:        uint32(unsafe.Sizeof(windows.SecurityAttributes{})),
			InheritHandle: 1,
		}
		if nulPath, nulErr := windows.UTF16PtrFromString("NUL"); nulErr == nil {
			if h, openErr := windows.CreateFile(
				nulPath,
				windows.GENERIC_WRITE,
				windows.FILE_SHARE_READ|windows.FILE_SHARE_WRITE,
				&saInherit,
				windows.OPEN_EXISTING,
				windows.FILE_ATTRIBUTE_NORMAL,
				0,
			); openErr == nil {
				stderrH = h
			}
		}
	}
	if stderrH != 0 {
		defer windows.CloseHandle(stderrH)
	}

	desktopUTF16, err := windows.UTF16FromString(desktop)
	if err != nil {
		closePipes()
		return nil, nil, nil, nil, fmt.Errorf("encode desktop name: %w", err)
	}
	appName, err := windows.UTF16PtrFromString(helper)
	if err != nil {
		closePipes()
		return nil, nil, nil, nil, fmt.Errorf("encode helper path: %w", err)
	}
	cmdLineStr := windows.ComposeCommandLine(append([]string{helper}, args...))
	cmdLine, err := windows.UTF16PtrFromString(cmdLineStr)
	if err != nil {
		closePipes()
		return nil, nil, nil, nil, fmt.Errorf("encode helper command line: %w", err)
	}

	handles := []windows.Handle{stdinRH, stdoutWH}
	if stderrH != 0 {
		handles = append(handles, stderrH)
	}
	attrList, err := windows.NewProcThreadAttributeList(1)
	if err != nil {
		closePipes()
		return nil, nil, nil, nil, fmt.Errorf("create process attributes: %w", err)
	}
	defer attrList.Delete()
	if err := attrList.Update(
		windows.PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
		unsafe.Pointer(&handles[0]),
		uintptr(len(handles))*unsafe.Sizeof(handles[0]),
	); err != nil {
		closePipes()
		return nil, nil, nil, nil, fmt.Errorf("configure process handles: %w", err)
	}

	var siEx windows.StartupInfoEx
	siEx.StartupInfo.Cb = uint32(unsafe.Sizeof(siEx))
	siEx.StartupInfo.Desktop = &desktopUTF16[0]
	siEx.StartupInfo.Flags = windows.STARTF_USESTDHANDLES | windows.STARTF_USESHOWWINDOW
	siEx.StartupInfo.ShowWindow = windows.SW_HIDE
	siEx.StartupInfo.StdInput = stdinRH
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
	runtime.KeepAlive(stdinR)
	runtime.KeepAlive(stdoutW)

	_ = stdinR.Close()
	_ = stdoutW.Close()
	if createErr != nil {
		_ = stdinW.Close()
		_ = stdoutR.Close()
		return nil, nil, nil, nil, fmt.Errorf("start privacy helper on %s: %w", desktop, createErr)
	}
	_ = windows.CloseHandle(pi.Thread)

	var procMu sync.Mutex
	procClosed := false
	kill := func() {
		procMu.Lock()
		if !procClosed {
			_ = windows.TerminateProcess(pi.Process, 1)
		}
		procMu.Unlock()
	}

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
			procMu.Lock()
			procClosed = true
			_ = windows.CloseHandle(pi.Process)
			procMu.Unlock()
			if err != nil {
				waitErr = fmt.Errorf("wait privacy helper on %s: %w", desktop, err)
			} else if event != windows.WAIT_OBJECT_0 {
				waitErr = fmt.Errorf("wait privacy helper on %s: unexpected result %d", desktop, event)
			} else if codeErr != nil {
				waitErr = fmt.Errorf("privacy helper exit code on %s: %w", desktop, codeErr)
			} else if exitCode != 0 {
				waitErr = fmt.Errorf("privacy helper on %s exited with status %d", desktop, exitCode)
			}
		})
		return waitErr
	}

	return stdinW, stdoutR, wait, kill, nil
}
