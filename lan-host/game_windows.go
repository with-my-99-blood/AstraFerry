//go:build windows

package main

import "golang.org/x/sys/windows"

func hostIsElevated() bool { return windows.GetCurrentProcessToken().IsElevated() }
