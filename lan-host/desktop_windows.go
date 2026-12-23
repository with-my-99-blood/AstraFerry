//go:build windows

package main

import (
	"errors"
	"runtime"
	"strings"
	"time"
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
	openDesktop           = user32.NewProc("OpenDesktopW")
	openInputDesktop      = user32.NewProc("OpenInputDesktop")
	closeDesktop          = user32.NewProc("CloseDesktop")
	userObjectInformation = user32.NewProc("GetUserObjectInformationW")
	getForegroundWindow   = user32.NewProc("GetForegroundWindow")
	getWindowProcessID    = user32.NewProc("GetWindowThreadProcessId")
)

func canAccessSecureDesktop() bool {
	name, err := windows.UTF16PtrFromString("Winlogon")
	if err != nil {
		return false
	}
	desktop, _, _ := openDesktop.Call(
		uintptr(unsafe.Pointer(name)),
		0,
		0,
		desktopReadObjects,
	)
	if desktop == 0 {
		return false
	}
	closeDesktop.Call(desktop)
	return true
}

// Inspect the active desktop with read-only access. The host and its children
// remain attached to their own desktop throughout.
func activeInputDesktop() (string, bool) {
	desktop, _, _ := openInputDesktop.Call(0, 0, desktopReadObjects)
	if desktop == 0 {
		return "", false
	}
	defer closeDesktop.Call(desktop)

	var name [64]uint16
	ok, _, _ := userObjectInformation.Call(desktop, userObjectName,
		uintptr(unsafe.Pointer(&name[0])), unsafe.Sizeof(name), 0)
	if ok == 0 {
		return "", false
	}
	// A disconnected session can report the desktop that will become active
	// on reconnect. Confirm that it actually receives input now.
	var receivesInput int32
	ok, _, _ = userObjectInformation.Call(desktop, userObjectInput,
		uintptr(unsafe.Pointer(&receivesInput)), unsafe.Sizeof(receivesInput), 0)
	return windows.UTF16ToString(name[:]), ok != 0 && receivesInput != 0
}

func ordinaryInputDesktop() bool {
	name, receivesInput := activeInputDesktop()
	return receivesInput && strings.EqualFold(name, "Default")
}

// Read the lock flag of our own session only. This is a status hint for
// the phone. A missing or stale hint must never grant input or capture.
var querySession = windows.NewLazySystemDLL("wtsapi32.dll").NewProc("WTSQuerySessionInformationW")

func sessionLockStatus() (bool, bool) {
	const currentSession = 0xffffffff
	const infoEx = 25 // WTSSessionInfoEx
	// WTSINFOEXW includes an 8-byte aligned union. Read only its level-1 prefix.
	var info *struct {
		level, padding, sessionID, state, flags uint32
	}
	var size uint32
	ok, _, _ := querySession.Call(0, currentSession, infoEx,
		uintptr(unsafe.Pointer(&info)), uintptr(unsafe.Pointer(&size)))
	if ok == 0 || info == nil {
		return false, false
	}
	defer windows.WTSFreeMemory(uintptr(unsafe.Pointer(info)))
	if uintptr(size) < unsafe.Sizeof(*info) || info.level != 1 || info.flags > 1 ||
		windows.RtlGetVersion().MajorVersion < 10 {
		return false, false
	}
	return info.flags == 0, true
}

func newDesktopProbe() func() desktopSnapshot {
	return newDesktopProbeWithOptions(false)
}

func newDesktopProbeWithOptions(systemDesktop bool) func() desktopSnapshot {
	if systemDesktop {
		return newSystemDesktopProbe(activeInputDesktop, sessionLockStatus, time.Now)
	}
	ownLevel, ownKnown := tokenIntegrity(windows.GetCurrentProcessToken())
	var locked bool
	var nextCheck time.Time
	return func() desktopSnapshot {
		if !ordinaryInputDesktop() {
			if now := time.Now(); !now.Before(nextCheck) {
				locked, _ = sessionLockStatus()
				nextCheck = now.Add(time.Second)
			}
			return desktopSnapshot{state: desktopProtected, locked: locked}
		}
		nextCheck = time.Time{}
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
