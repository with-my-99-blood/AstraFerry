//go:build !windows

package main

func hostIsElevated() bool { return false }
