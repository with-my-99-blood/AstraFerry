//go:build !windows

package privacy

import "os/exec"

func configureCommand(*exec.Cmd) {}
