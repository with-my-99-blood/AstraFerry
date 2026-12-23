//go:build !windows

package privacy

import (
	"errors"
	"os/exec"
)

func configureCommand(*exec.Cmd) {}

func installedHelperPath() string { return "" }

func shellExecuteHidden(string, string) (uintptr, error) {
	return 0, errors.New("ShellExecuteEx requires Windows")
}

func closeProcessHandle(uintptr) {}
