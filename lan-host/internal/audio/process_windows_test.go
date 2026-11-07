//go:build windows

package audio

import (
	"context"
	"errors"
	"golang.org/x/sys/windows"
	"io"
	"os"
	"runtime"
	"syscall"
	"testing"
	"time"
	"unsafe"
)

func TestProcessActivationNativeLayouts(t *testing.T) {
	if unsafe.Sizeof(processActivationParams{}) != 12 {
		t.Fatal("unexpected AUDIOCLIENT_ACTIVATION_PARAMS size")
	}
	if unsafe.Offsetof(activationVariant{}.blob) != 8 {
		t.Fatal("unexpected PROPVARIANT union offset")
	}
	expected := uintptr(24)
	if unsafe.Sizeof(uintptr(0)) == 4 {
		expected = 16
	}
	if unsafe.Sizeof(activationVariant{}) != expected {
		t.Fatal("unexpected VT_BLOB PROPVARIANT size")
	}
}

func TestNativeIndependentOpusPacing(t *testing.T) {
	if os.Getenv("REMOTE_INPUT_READONLY_AUDIO_TEST") != "1" {
		t.Skip("native independent loopback is opt-in")
	}
	ffmpeg := os.Getenv("REMOTE_TEST_FFMPEG")
	if ffmpeg == "" {
		t.Skip("set REMOTE_TEST_FFMPEG to check native PCM to Opus")
	}
	if !independentAvailable() {
		t.Skip("process loopback unavailable")
	}
	config, err := (Config{FFmpeg: ffmpeg, RequireIndependent: true}).Prepare()
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	started := time.Now()
	var first, last time.Time
	packets := 0
	err = config.stream(ctx, func(packet []byte) error {
		packets++
		if first.IsZero() {
			first = time.Now()
		}
		last = time.Now()
		if packets == 20 {
			cancel()
		}
		return nil
	})
	if !errors.Is(err, context.Canceled) {
		t.Fatalf("native Opus stream failed: %v", err)
	}
	if packets < 20 {
		t.Fatal("native capture did not reach 20 Opus packets")
	}
	span := last.Sub(first)
	t.Logf("native capture first Opus=%s; first20 packet span=%s", first.Sub(started), span)
	// 20 packets represent 400ms. A half-second initial buffer would flush
	// these almost instantly instead of keeping up with live sample pacing.
	if span < 200*time.Millisecond {
		t.Fatal("native audio arrived in a buffered initial burst")
	}
}

// Opt-in native capture test does not play a tone or change any audio setting.
// Captured bytes are discarded and no audio data is persisted or logged.
func TestNativeIndependentCapture(t *testing.T) {
	if os.Getenv("REMOTE_INPUT_READONLY_AUDIO_TEST") != "1" {
		t.Skip("native independent loopback is opt-in")
	}
	if !independentAvailable() {
		t.Skip("process audio loopback requires Windows build 20348+")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 3*time.Second)
	defer cancel()
	format, input, err := openLoopback(ctx, "", true)
	if err != nil {
		t.Fatal(err)
	}
	defer input.Close()
	if format.raw != "s16le" || format.rate != 48000 || format.channels != 2 || format.align != 4 {
		t.Fatalf("wrong process capture format: %+v", format)
	}
	// At least 100ms of samples also verifies that the virtual capture starts
	// with the explicit format, not only that asynchronous activation succeeds.
	if _, err := io.CopyN(io.Discard, input, 48000*4/10); err != nil {
		t.Fatal(err)
	}
}

func TestAgileActivationCallbackLifetime(t *testing.T) {
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	status, _, _ := initializeCOM.Call(0, coinitMultithreaded)
	if err := checkHRESULT("initialize callback test COM", status); err != nil {
		t.Fatal(err)
	}
	defer uninitializeCOM.Call()
	c, err := newActivationCompletion(uint32(os.Getpid()))
	if err != nil {
		t.Fatal(err)
	}
	object := c.object
	defer func() {
		activationRelease(object)
		if lookupActivation(object) != nil {
			t.Error("callback retained after final Release")
		}
	}()
	for _, iid := range []*windows.GUID{
		&iunknownIID, &completionHandlerIID, &agileObjectIID,
	} {
		var result uintptr
		if status := activationQueryInterface(object, iid, &result); status != 0 || result != object {
			t.Fatal("callback interface identity mismatch")
		}
		activationRelease(result)
	}
	var marshalerPtr uintptr
	status = activationQueryInterface(object, &marshalIID, &marshalerPtr)
	if err := checkHRESULT("query actual free-threaded marshaler", status); err != nil || marshalerPtr == 0 {
		t.Fatalf("callback is not agile: %v", err)
	}
	// Read a native interface pointer via a synchronous memory read, avoiding
	// a uintptr-to-Go-pointer conversion in this lifetime test.
	var vtable *[3]uintptr
	if err := windows.ReadProcessMemory(windows.CurrentProcess(), marshalerPtr, (*byte)(unsafe.Pointer(&vtable)), unsafe.Sizeof(vtable), nil); err != nil {
		t.Fatal(err)
	}
	syscall.SyscallN(vtable[2], marshalerPtr)
	activationCompleted(object, 0)
	activationCompleted(object, 0)
	select {
	case <-c.done:
	default:
		t.Fatal("callback did not signal completion")
	}
}

func TestCancelledActivationKeepsCallbackForLateCompletion(t *testing.T) {
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	status, _, _ := initializeCOM.Call(0, coinitMultithreaded)
	if err := checkHRESULT("initialize cancelled activation test COM", status); err != nil {
		t.Fatal(err)
	}
	defer uninitializeCOM.Call()
	c, err := newActivationCompletion(uint32(os.Getpid()))
	if err != nil {
		t.Fatal(err)
	}
	object := c.object
	activationAddRef(object)  // Windows retains the asynchronous operation.
	activationRelease(object) // Our caller times out/cancels and drops ownership.
	runtime.GC()
	if lookupActivation(object) == nil {
		t.Fatal("cancel freed a callback still held by Windows")
	}
	activationCompleted(object, 0)
	select {
	case <-c.done:
	default:
		t.Fatal("late callback failed")
	}
	activationRelease(object)
	if lookupActivation(object) != nil {
		t.Fatal("late completion leaked callback storage")
	}
}
