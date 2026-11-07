package audio

import (
	"errors"
	"io"
	"os"
	"strings"
)

const anchorArgument = "--audio-loopback-anchor"

// RunLoopbackAnchor handles the host's private silent-helper mode. Call this at
// the beginning of main, before parsing ordinary host options. This child never
// starts a game, encodes audio, or opens any device; closing its stdin ends it.
// Excluding this child rather than the host preserves audio from games that the
// host launches, because those games are siblings of this process.
func RunLoopbackAnchor() bool {
	if len(os.Args) != 2 || os.Args[1] != anchorArgument {
		return false
	}
	_, _ = os.Stdout.Write([]byte{1}) // Parent verifies the private mode is ready.
	_, _ = io.Copy(io.Discard, os.Stdin)
	return true
}

func chooseIndependent(test bool, device string, required, available bool) (bool, error) {
	if test {
		if required {
			return false, errors.New("generated audio cannot guarantee independent system audio capture")
		}
		return false, nil
	}
	if strings.TrimSpace(device) != "" {
		if required {
			return false, errors.New("speaker mute with phone audio requires independent system capture; remove --audio-device")
		}
		return false, nil
	}
	if available {
		return true, nil
	}
	if required {
		return false, errors.New("speaker mute with phone audio requires Windows build 20348 or later with process audio loopback support")
	}
	return false, nil
}
