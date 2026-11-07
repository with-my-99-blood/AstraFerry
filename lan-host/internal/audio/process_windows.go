//go:build windows

package audio

import (
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"os"
	"os/exec"
	"sync"
	"sync/atomic"
	"syscall"
	"time"
	"unsafe"

	"golang.org/x/sys/windows"
)

var (
	activateAudioAsync          = windows.NewLazySystemDLL("mmdevapi.dll").NewProc("ActivateAudioInterfaceAsync")
	allocateCOMMemory           = ole32.NewProc("CoTaskMemAlloc")
	moveNativeMemory            = windows.NewLazySystemDLL("ntdll.dll").NewProc("RtlMoveMemory")
	createFreeThreadedMarshaler = ole32.NewProc("CoCreateFreeThreadedMarshaler")
	iunknownIID                 = windows.GUID{Data1: 0, Data2: 0, Data3: 0, Data4: [8]byte{0xc0, 0, 0, 0, 0, 0, 0, 0x46}}
	completionHandlerIID        = windows.GUID{Data1: 0x41d949ab, Data2: 0x9862, Data3: 0x444a, Data4: [8]byte{0x80, 0xf6, 0xc2, 0x61, 0x33, 0x4d, 0xa5, 0xeb}}
	agileObjectIID              = windows.GUID{Data1: 0x94ea2b94, Data2: 0xe9cc, Data3: 0x49e0, Data4: [8]byte{0xc0, 0xff, 0xee, 0x64, 0xca, 0x8f, 0x5b, 0x90}}
	marshalIID                  = windows.GUID{Data1: 3, Data2: 0, Data3: 0, Data4: [8]byte{0xc0, 0, 0, 0, 0, 0, 0, 0x46}}
	activationCallbacks         sync.Map // native object address -> *activationCompletion
	completionVtable            = [4]uintptr{
		syscall.NewCallback(activationQueryInterface), syscall.NewCallback(activationAddRef),
		syscall.NewCallback(activationRelease), syscall.NewCallback(activationCompleted),
	}
)

const (
	hrNoInterface             = 0x80004002
	hrPointer                 = 0x80004003
	audioClientEventCallback  = 0x00040000
	audioClientAutoConvertPCM = 0x80000000
	audioClientSetEventHandle = 13
	activationGetResult       = 3
	processActivationType     = 1
	excludeProcessTree        = 1
	variantBlob               = 65
)

// These layouts match audioclientactivationparams.h and PROPVARIANT's VT_BLOB.
type processActivationParams struct {
	activationType uint32
	processID      uint32
	mode           uint32
}

type activationVariant struct {
	vt       uint16
	reserved [3]uint16
	blob     struct {
		size uint32
		data uintptr
	}
}

// The COM identity and parameter storage use native allocations. Windows never
// retains a Go heap pointer. The map keeps callback state alive through timeout,
// cancellation and late COM completion until the final native Release.
type activationCompletion struct {
	object    uintptr
	params    uintptr
	variant   uintptr
	marshaler *comObject
	refs      atomic.Int32
	done      chan struct{}
	once      sync.Once
}

func independentAvailable() bool {
	return windows.RtlGetVersion().BuildNumber >= 20348 && activateAudioAsync.Find() == nil
}

func newActivationCompletion(pid uint32) (*activationCompletion, error) {
	c := &activationCompletion{done: make(chan struct{})}
	c.object, _, _ = allocateCOMMemory.Call(unsafe.Sizeof(uintptr(0)))
	c.params, _, _ = allocateCOMMemory.Call(unsafe.Sizeof(processActivationParams{}))
	c.variant, _, _ = allocateCOMMemory.Call(unsafe.Sizeof(activationVariant{}))
	if c.object == 0 || c.params == 0 || c.variant == 0 {
		c.free()
		return nil, errors.New("allocate independent audio activation")
	}
	vtable := uintptr(unsafe.Pointer(&completionVtable[0]))
	copyToNative(c.object, unsafe.Pointer(&vtable), unsafe.Sizeof(vtable))
	activation := processActivationParams{
		activationType: processActivationType, processID: pid, mode: excludeProcessTree,
	}
	copyToNative(c.params, unsafe.Pointer(&activation), unsafe.Sizeof(activation))
	variant := activationVariant{vt: variantBlob}
	variant.blob.size = uint32(unsafe.Sizeof(processActivationParams{}))
	variant.blob.data = c.params
	copyToNative(c.variant, unsafe.Pointer(&variant), unsafe.Sizeof(variant))
	c.refs.Store(1)
	activationCallbacks.Store(c.object, c)
	status, _, _ := createFreeThreadedMarshaler.Call(c.object, uintptr(unsafe.Pointer(&c.marshaler)))
	if err := checkHRESULT("create agile audio activation callback", status); err != nil {
		activationRelease(c.object)
		return nil, err
	}
	return c, nil
}

func (c *activationCompletion) free() {
	if c.marshaler != nil {
		c.marshaler.release()
	}
	for _, pointer := range []uintptr{c.object, c.params, c.variant} {
		if pointer != 0 {
			freeCOMMemory.Call(pointer)
		}
	}
}

func lookupActivation(object uintptr) *activationCompletion {
	value, ok := activationCallbacks.Load(object)
	if !ok {
		return nil
	}
	return value.(*activationCompletion)
}

func activationQueryInterface(object uintptr, iid *windows.GUID, output *uintptr) uintptr {
	if iid == nil || output == nil {
		return hrPointer
	}
	*output = 0
	c := lookupActivation(object)
	if c == nil {
		return hrNoInterface
	}
	requested := *iid
	switch requested {
	case iunknownIID, completionHandlerIID, agileObjectIID:
		activationAddRef(object)
		*output = object
		return 0
	case marshalIID:
		if c.marshaler != nil {
			return c.marshaler.invoke(0, uintptr(unsafe.Pointer(iid)), uintptr(unsafe.Pointer(output)))
		}
	}
	return hrNoInterface
}

func copyToNative(destination uintptr, source unsafe.Pointer, size uintptr) {
	// A native memcpy avoids interpreting an arbitrary integer address as a Go
	// pointer. Source contains plain bytes/native addresses and is used only for
	// the duration of this synchronous call.
	moveNativeMemory.Call(destination, uintptr(source), size)
}

func activationAddRef(object uintptr) uintptr {
	if c := lookupActivation(object); c != nil {
		return uintptr(c.refs.Add(1))
	}
	return 0
}

func activationRelease(object uintptr) uintptr {
	if c := lookupActivation(object); c != nil {
		refs := c.refs.Add(-1)
		if refs == 0 {
			activationCallbacks.Delete(object)
			c.free()
		}
		return uintptr(refs)
	}
	return 0
}

func activationCompleted(object, _ uintptr) uintptr {
	if c := lookupActivation(object); c != nil {
		c.once.Do(func() { close(c.done) })
	}
	return 0
}

func activateProcessAudio(ctx context.Context, pid uint32) (*comObject, error) {
	if !independentAvailable() {
		return nil, errors.New("independent audio capture requires Windows build 20348 or later")
	}
	c, err := newActivationCompletion(pid)
	if err != nil {
		return nil, err
	}
	defer activationRelease(c.object)
	device, _ := windows.UTF16PtrFromString(`VAD\Process_Loopback`)
	var operation *comObject
	status, _, _ := activateAudioAsync.Call(uintptr(unsafe.Pointer(device)),
		uintptr(unsafe.Pointer(&audioClientIID)), c.variant, c.object, uintptr(unsafe.Pointer(&operation)))
	if operation != nil {
		defer operation.release()
	}
	if err := checkHRESULT("activate independent system audio", status); err != nil {
		return nil, err
	}
	if operation == nil {
		return nil, errors.New("missing independent audio activation operation")
	}
	timer := time.NewTimer(5 * time.Second)
	defer timer.Stop()
	select {
	case <-c.done:
	case <-ctx.Done():
		return nil, ctx.Err()
	case <-timer.C:
		return nil, errors.New("independent audio activation timed out")
	}
	var result int32
	var unknown *comObject
	status = operation.invoke(activationGetResult, uintptr(unsafe.Pointer(&result)), uintptr(unsafe.Pointer(&unknown)))
	if unknown != nil {
		defer unknown.release()
	}
	if err := checkHRESULT("get independent audio activation result", status); err != nil {
		return nil, err
	}
	if err := checkHRESULT("independent system audio activation", uintptr(uint32(result))); err != nil {
		return nil, err
	}
	if unknown == nil {
		return nil, errors.New("missing independent system audio interface")
	}
	var client *comObject
	status = unknown.invoke(0, uintptr(unsafe.Pointer(&audioClientIID)), uintptr(unsafe.Pointer(&client)))
	if err := checkHRESULT("get independent audio client", status); err != nil {
		return nil, err
	}
	if client == nil {
		return nil, errors.New("missing independent audio client")
	}
	return client, nil
}

func newProcessLoopback(ctx context.Context, excludedPID uint32) (loopback, error) {
	client, err := activateProcessAudio(ctx, excludedPID)
	if err != nil {
		return loopback{}, err
	}
	opened := false
	defer func() {
		if !opened {
			client.release()
		}
	}()
	// The process-loopback virtual client does not require a physical endpoint
	// mix format. Match the official ApplicationLoopback sample with explicit
	// stereo PCM and AUTOCONVERTPCM, at Opus' native 48 kHz rate.
	var wave [18]byte
	binary.LittleEndian.PutUint16(wave[0:2], 1)
	binary.LittleEndian.PutUint16(wave[2:4], 2)
	binary.LittleEndian.PutUint32(wave[4:8], 48000)
	binary.LittleEndian.PutUint32(wave[8:12], 48000*4)
	binary.LittleEndian.PutUint16(wave[12:14], 4)
	binary.LittleEndian.PutUint16(wave[14:16], 16)
	flags := uintptr(audioClientLoopback | audioClientEventCallback | audioClientAutoConvertPCM)
	var status uintptr
	if unsafe.Sizeof(uintptr(0)) == 4 {
		status = client.invoke(audioClientInitialize, audioClientShared, flags, 0, 0, 0, 0, uintptr(unsafe.Pointer(&wave[0])), 0)
	} else {
		status = client.invoke(audioClientInitialize, audioClientShared, flags, 0, 0, uintptr(unsafe.Pointer(&wave[0])), 0)
	}
	if err := checkHRESULT("initialize independent system loopback", status); err != nil {
		return loopback{}, err
	}
	event, err := windows.CreateEvent(nil, 0, 0, nil)
	if err != nil {
		return loopback{}, fmt.Errorf("create independent audio event: %w", err)
	}
	defer func() {
		if !opened {
			windows.CloseHandle(event)
		}
	}()
	status = client.invoke(audioClientSetEventHandle, uintptr(event))
	if err := checkHRESULT("set independent audio event", status); err != nil {
		return loopback{}, err
	}
	var capture *comObject
	status = client.invoke(audioClientGetService, uintptr(unsafe.Pointer(&captureClientIID)), uintptr(unsafe.Pointer(&capture)))
	if err := checkHRESULT("get independent audio capture service", status); err != nil {
		return loopback{}, err
	}
	if capture == nil {
		return loopback{}, errors.New("missing independent audio capture service")
	}
	if err := checkHRESULT("start independent audio capture", client.invoke(audioClientStart)); err != nil {
		capture.release()
		return loopback{}, err
	}
	opened = true
	return loopback{client: client, capture: capture, event: event,
		format: pcmFormat{raw: "s16le", channels: 2, rate: 48000, align: 4}}, nil
}

func startLoopbackAnchor(ctx context.Context) (uint32, func(), error) {
	path, err := os.Executable()
	if err != nil {
		return 0, nil, fmt.Errorf("find audio helper executable: %w", err)
	}
	cmd := exec.CommandContext(ctx, path, anchorArgument)
	hideConsole(cmd)
	input, err := cmd.StdinPipe()
	if err != nil {
		return 0, nil, err
	}
	output, err := cmd.StdoutPipe()
	if err != nil {
		input.Close()
		return 0, nil, err
	}
	if err := cmd.Start(); err != nil {
		input.Close()
		output.Close()
		return 0, nil, fmt.Errorf("start silent audio helper: %w", err)
	}
	done := make(chan struct{})
	go func() { _ = cmd.Wait(); close(done) }()
	var once sync.Once
	stop := func() {
		once.Do(func() {
			_ = input.Close()
			select {
			case <-done:
			case <-time.After(400 * time.Millisecond):
				_ = cmd.Process.Kill()
				<-done
			}
		})
	}
	ready := make(chan error, 1)
	go func() {
		var marker [1]byte
		_, err := io.ReadFull(output, marker[:])
		if err == nil && marker[0] != 1 {
			err = errors.New("unexpected audio helper response")
		}
		ready <- err
	}()
	timer := time.NewTimer(2 * time.Second)
	defer timer.Stop()
	select {
	case err := <-ready:
		if err != nil {
			stop()
			return 0, nil, fmt.Errorf("silent audio helper did not initialize: %w", err)
		}
		return uint32(cmd.Process.Pid), stop, nil
	case <-ctx.Done():
		stop()
		return 0, nil, ctx.Err()
	case <-timer.C:
		stop()
		return 0, nil, errors.New("silent audio helper timed out")
	}
}
