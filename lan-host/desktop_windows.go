//go:build windows

package main

import (
	"errors"
	"runtime"
	"strings"
	"unsafe"

	"golang.org/x/sys/windows"
)

const (
	desktopReadObjects = 0x0001
	userObjectName     = 2
	userObjectInput    = 6
)

var (
	user32                = windows.NewLazySystemDLL("user32.dll")
	openInputDesktop      = user32.NewProc("OpenInputDesktop")
	closeDesktop          = user32.NewProc("CloseDesktop")
	userObjectInformation = user32.NewProc("GetUserObjectInformationW")
	getForegroundWindow   = user32.NewProc("GetForegroundWindow")
	getWindowProcessID    = user32.NewProc("GetWindowThreadProcessId")
)

// Inspect the active desktop with read-only access. The host and its children
// remain attached to their own desktop throughout.
func ordinaryInputDesktop() bool {
	desktop, _, _ := openInputDesktop.Call(0, 0, desktopReadObjects)
	if desktop == 0 {
		return false
	}
	defer closeDesktop.Call(desktop)

	var name [64]uint16
	ok, _, _ := userObjectInformation.Call(desktop, userObjectName,
		uintptr(unsafe.Pointer(&name[0])), unsafe.Sizeof(name), 0)
	if ok == 0 || !strings.EqualFold(windows.UTF16ToString(name[:]), "Default") {
		return false
	}
	// A disconnected session can report the desktop that will become active
	// on reconnect. Confirm that it actually receives input now.
	var receivesInput int32
	ok, _, _ = userObjectInformation.Call(desktop, userObjectInput,
		uintptr(unsafe.Pointer(&receivesInput)), unsafe.Sizeof(receivesInput), 0)
	return ok != 0 && receivesInput != 0
}

func newDesktopProbe() func() desktopSnapshot {
	ownLevel, ownKnown := tokenIntegrity(windows.GetCurrentProcessToken())
	return func() desktopSnapshot {
		if !ordinaryInputDesktop() {
			return desktopSnapshot{state: desktopProtected}
		}
		window, _, _ := getForegroundWindow.Call()
		state := desktopAvailable
		if ownKnown && window != 0 {
			if level, ok := foregroundIntegrity(window); ok && level > ownLevel {
				state = desktopElevated
			}
		}
		return desktopSnapshot{state: state, window: window}
	}
}

func foregroundIntegrity(window uintptr) (uint32, bool) {
	var pid uint32
	thread, _, _ := getWindowProcessID.Call(window, uintptr(unsafe.Pointer(&pid)))
	if thread == 0 || pid == 0 {
		return 0, false
	}
	process, err := windows.OpenProcess(windows.PROCESS_QUERY_LIMITED_INFORMATION, false, pid)
	if err != nil {
		return 0, false
	}
	defer windows.CloseHandle(process)
	var token windows.Token
	if err := windows.OpenProcessToken(process, windows.TOKEN_QUERY, &token); err != nil {
		return 0, false
	}
	defer token.Close()
	return tokenIntegrity(token)
}

func tokenIntegrity(token windows.Token) (uint32, bool) {
	// The buffer contains the label structure and its mandatory integrity SID.
	var needed uint32
	err := windows.GetTokenInformation(token, windows.TokenIntegrityLevel, nil, 0, &needed)
	if !errors.Is(err, windows.ERROR_INSUFFICIENT_BUFFER) ||
		needed < uint32(unsafe.Sizeof(windows.Tokenmandatorylabel{})) || needed > 4096 {
		return 0, false
	}
	buffer := make([]byte, needed)
	if err := windows.GetTokenInformation(token, windows.TokenIntegrityLevel, &buffer[0], uint32(len(buffer)), &needed); err != nil {
		return 0, false
	}
	sid := (*windows.Tokenmandatorylabel)(unsafe.Pointer(&buffer[0])).Label.Sid
	if sid == nil {
		return 0, false
	}
	count := sid.SubAuthorityCount()
	if count == 0 {
		return 0, false
	}
	level := sid.SubAuthority(uint32(count) - 1)
	runtime.KeepAlive(buffer)
	return level, true
}
