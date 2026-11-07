//go:build windows

package speakermute

import (
	"os"
	"runtime"
	"testing"
)

// Opt-in native smoke only queries the endpoint; it never calls setMute.
func TestWindowsEndpointReadOnly(t *testing.T) {
	if os.Getenv("REMOTE_INPUT_READONLY_AUDIO_TEST") != "1" {
		t.Skip("native read-only endpoint check is opt-in")
	}
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	b, err := newPlatformBackend()
	if err != nil {
		t.Fatal(err)
	}
	defer b.close()
	endpoint, err := b.defaultEndpoint()
	if err != nil {
		t.Fatal(err)
	}
	defer endpoint.close()
	if endpoint.id() == "" {
		t.Fatal("missing endpoint ID")
	}
	if _, err := endpoint.getMute(); err != nil {
		t.Fatal(err)
	}
}
