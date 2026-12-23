//go:build !windows

package main

func canAccessSecureDesktop() bool { return false }

func activeInputDesktop() (string, bool) { return "Default", true }

func ordinaryInputDesktop() bool { return true }

func newDesktopProbe() func() desktopSnapshot {
	return newDesktopProbeWithOptions(false)
}

func newDesktopProbeWithOptions(systemDesktop bool) func() desktopSnapshot {
	if systemDesktop {
		return func() desktopSnapshot {
			return desktopSnapshot{state: desktopAvailable, desktop: `WinSta0\Default`}
		}
	}
	return func() desktopSnapshot { return desktopSnapshot{state: desktopAvailable} }
}
