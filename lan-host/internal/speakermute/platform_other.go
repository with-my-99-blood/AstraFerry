//go:build !windows

package speakermute

import "errors"

func newPlatformBackend() (backend, error) {
	return nil, errors.New("computer speaker mute requires Windows")
}
