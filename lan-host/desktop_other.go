//go:build !windows

package main

func ordinaryInputDesktop() bool { return true }

func newDesktopProbe() func() desktopSnapshot {
	return func() desktopSnapshot { return desktopSnapshot{state: desktopAvailable} }
}
