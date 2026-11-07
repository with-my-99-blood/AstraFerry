//go:build windows

package speakermute

import (
	"errors"
	"fmt"
	"syscall"
	"unsafe"

	"golang.org/x/sys/windows"
)

var (
	ole32           = windows.NewLazySystemDLL("ole32.dll")
	initializeCOM   = ole32.NewProc("CoInitializeEx")
	uninitializeCOM = ole32.NewProc("CoUninitialize")
	createInstance  = ole32.NewProc("CoCreateInstance")
	freeCOMMemory   = ole32.NewProc("CoTaskMemFree")
	// IDs and vtable slots from mmdeviceapi.h and endpointvolume.h.
	deviceEnumeratorClass = windows.GUID{Data1: 0xbcde0395, Data2: 0xe52f, Data3: 0x467c, Data4: [8]byte{0x8e, 0x3d, 0xc4, 0x57, 0x92, 0x91, 0x69, 0x2e}}
	deviceEnumeratorIID   = windows.GUID{Data1: 0xa95664d2, Data2: 0x9614, Data3: 0x4f35, Data4: [8]byte{0xa7, 0x46, 0xde, 0x8d, 0xb6, 0x36, 0x17, 0xe6}}
	endpointVolumeIID     = windows.GUID{Data1: 0x5cdf2c82, Data2: 0x841e, Data3: 0x4546, Data4: [8]byte{0x97, 0x22, 0x0c, 0xf7, 0x40, 0x78, 0x22, 0x9a}}
	// A distinct context lets other endpoint-volume clients identify our change.
	muteEventContext = windows.GUID{Data1: 0x80b451fc, Data2: 0xc356, Data3: 0x4b54, Data4: [8]byte{0x9b, 0x7b, 0x46, 0x01, 0xcb, 0x72, 0xfa, 0x2d}}
)

const (
	coinitMultithreaded        = 0
	clsctxInprocServer         = 1
	iunknownRelease            = 2
	deviceEnumeratorGetDefault = 4
	deviceEnumeratorGetDevice  = 5
	deviceActivate             = 3
	deviceGetID                = 5
	endpointSetMute            = 14
	endpointGetMute            = 15
)

type comObject struct{ vtable *[16]uintptr }

//go:uintptrescapes
func (object *comObject) invoke(method int, params ...uintptr) uintptr {
	args := append([]uintptr{uintptr(unsafe.Pointer(object))}, params...)
	status, _, _ := syscall.SyscallN(object.vtable[method], args...)
	return status
}

func (object *comObject) release() { object.invoke(iunknownRelease) }

func checkHRESULT(operation string, status uintptr) error {
	if int32(status) < 0 {
		return fmt.Errorf("%s: HRESULT 0x%08X", operation, uint32(status))
	}
	return nil
}

type windowsBackend struct{ enumerator *comObject }
type windowsEndpoint struct {
	volume   *comObject
	deviceID string
}

func newPlatformBackend() (backend, error) {
	// This background thread has no window/message pump. MMDeviceEnumerator
	// supports both apartment models; use MTA and keep all calls on our thread.
	status, _, _ := initializeCOM.Call(0, coinitMultithreaded)
	if err := checkHRESULT("initialize speaker mute COM", status); err != nil {
		return nil, err
	}
	var enumerator *comObject
	status, _, _ = createInstance.Call(
		uintptr(unsafe.Pointer(&deviceEnumeratorClass)), 0, clsctxInprocServer,
		uintptr(unsafe.Pointer(&deviceEnumeratorIID)), uintptr(unsafe.Pointer(&enumerator)),
	)
	if err := checkHRESULT("create speaker device enumerator", status); err != nil {
		uninitializeCOM.Call()
		return nil, err
	}
	if enumerator == nil {
		uninitializeCOM.Call()
		return nil, errors.New("missing speaker device enumerator")
	}
	return &windowsBackend{enumerator: enumerator}, nil
}

func (b *windowsBackend) close() {
	b.enumerator.release()
	uninitializeCOM.Call()
}

func (b *windowsBackend) defaultEndpoint() (endpoint, error) {
	var device *comObject
	// eRender/eConsole matches the default endpoint used by audio loopback.
	status := b.enumerator.invoke(deviceEnumeratorGetDefault, 0, 0, uintptr(unsafe.Pointer(&device)))
	if err := checkHRESULT("find default speaker endpoint", status); err != nil {
		return nil, err
	}
	return activateEndpoint(device)
}

func (b *windowsBackend) endpointByID(id string) (endpoint, error) {
	name, err := windows.UTF16PtrFromString(id)
	if err != nil {
		return nil, errors.New("invalid speaker endpoint ID")
	}
	var device *comObject
	status := b.enumerator.invoke(deviceEnumeratorGetDevice, uintptr(unsafe.Pointer(name)), uintptr(unsafe.Pointer(&device)))
	if err := checkHRESULT("reopen speaker endpoint", status); err != nil {
		return nil, err
	}
	return activateEndpoint(device)
}

func activateEndpoint(device *comObject) (endpoint, error) {
	if device == nil {
		return nil, errors.New("missing speaker endpoint")
	}
	defer device.release()
	var id *uint16
	if err := checkHRESULT("read speaker endpoint ID", device.invoke(deviceGetID, uintptr(unsafe.Pointer(&id)))); err != nil {
		return nil, err
	}
	if id == nil {
		return nil, errors.New("missing speaker endpoint ID")
	}
	deviceID := windows.UTF16PtrToString(id)
	freeCOMMemory.Call(uintptr(unsafe.Pointer(id)))
	if deviceID == "" {
		return nil, errors.New("empty speaker endpoint ID")
	}
	var volume *comObject
	status := device.invoke(deviceActivate, uintptr(unsafe.Pointer(&endpointVolumeIID)), clsctxInprocServer, 0, uintptr(unsafe.Pointer(&volume)))
	if err := checkHRESULT("activate speaker endpoint volume", status); err != nil {
		return nil, err
	}
	if volume == nil {
		return nil, errors.New("missing speaker endpoint volume")
	}
	return &windowsEndpoint{volume: volume, deviceID: deviceID}, nil
}

func (e *windowsEndpoint) id() string { return e.deviceID }
func (e *windowsEndpoint) close()     { e.volume.release() }

func (e *windowsEndpoint) getMute() (bool, error) {
	var muted int32
	err := checkHRESULT("read speaker mute", e.volume.invoke(endpointGetMute, uintptr(unsafe.Pointer(&muted))))
	return muted != 0, err
}

func (e *windowsEndpoint) setMute(muted bool) (bool, error) {
	var value uintptr
	if muted {
		value = 1
	}
	status := e.volume.invoke(endpointSetMute, value, uintptr(unsafe.Pointer(&muteEventContext)))
	return status == 0, checkHRESULT("set speaker mute", status)
}
