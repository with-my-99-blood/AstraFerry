//go:build !windows

package capture

import "os/exec"

func hideConsole(*exec.Cmd) {}
