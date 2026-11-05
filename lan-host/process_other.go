//go:build !windows

package main

import "os/exec"

func configureBridge(_ *exec.Cmd) {}
