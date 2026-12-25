//go:build !windows

package privacy

import (
	"errors"
	"io"
	"os/exec"
)

func configureCommand(*exec.Cmd) {}

func installedHelperPath() string { return "" }

func shellExecuteHidden(string, string) (uintptr, error) {
	return 0, errors.New("ShellExecuteEx requires Windows")
}

func closeProcessHandle(uintptr) {}

func restoreSystemCursor() {}

func startHelperProcessOnDesktop(string, []string, string) (io.WriteCloser, io.ReadCloser, func() error, func(), error) {
	return nil, nil, nil, nil, errors.New("desktop privacy helper requires Windows")
}
