//go:build windows

package privacy

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"syscall"
	"unsafe"

	"golang.org/x/sys/windows"
)

var (
	shell32            = windows.NewLazySystemDLL("shell32.dll")
	procShellExecuteEx = shell32.NewProc("ShellExecuteExW")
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
