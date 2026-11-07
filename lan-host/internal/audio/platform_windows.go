//go:build windows

package audio

import (
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"os/exec"
	"runtime"
	"strings"
	"syscall"
	"time"
	"unsafe"

	"golang.org/x/sys/windows"
)

var (
	ole32           = windows.NewLazySystemDLL("ole32.dll")
	initializeCOM   = ole32.NewProc("CoInitializeEx")
	uninitializeCOM = ole32.NewProc("CoUninitialize")
	createInstance  = ole32.NewProc("CoCreateInstance")
	freeCOMMemory   = ole32.NewProc("CoTaskMemFree")

	// MMDevice API and WASAPI COM IDs from mmdeviceapi.h/audioclient.h.
	deviceEnumeratorClass = windows.GUID{Data1: 0xbcde0395, Data2: 0xe52f, Data3: 0x467c, Data4: [8]byte{0x8e, 0x3d, 0xc4, 0x57, 0x92, 0x91, 0x69, 0x2e}}
	deviceEnumeratorIID   = windows.GUID{Data1: 0xa95664d2, Data2: 0x9614, Data3: 0x4f35, Data4: [8]byte{0xa7, 0x46, 0xde, 0x8d, 0xb6, 0x36, 0x17, 0xe6}}
	audioClientIID        = windows.GUID{Data1: 0x1cb9ad4c, Data2: 0xdbfa, Data3: 0x4c32, Data4: [8]byte{0xb1, 0x78, 0xc2, 0xf5, 0x68, 0xa7, 0x03, 0xb2}}
	captureClientIID      = windows.GUID{Data1: 0xc8adbd64, Data2: 0xe71e, Data3: 0x48a0, Data4: [8]byte{0xa4, 0xde, 0x18, 0x5c, 0x39, 0x5c, 0xd3, 0x17}}
)

const (
	coinitApartmentThreaded = 2
	coinitMultithreaded     = 0
	clsctxInprocServer      = 1
	audioClientLoopback     = 0x0002_0000
	audioBufferSilent       = 0x0000_0002
	audioClientShared       = 0
	audioFlowRender         = 0
	audioRoleConsole        = 0

	iunknownRelease            = 2
	deviceEnumeratorGetDefault = 4
	deviceEnumeratorGetDevice  = 5
	deviceActivate             = 3
	audioClientInitialize      = 3
	audioClientGetMixFormat    = 8
	audioClientStart           = 10
	audioClientStop            = 11
	audioClientGetService      = 14
	captureClientGetBuffer     = 3
	captureClientReleaseBuffer = 4
	captureClientGetPacketSize = 5
)

type comObject struct {
	vtable *[15]uintptr
}

//go:uintptrescapes
func (object *comObject) invoke(method int, params ...uintptr) uintptr {
	args := append([]uintptr{uintptr(unsafe.Pointer(object))}, params...)
	result, _, _ := syscall.SyscallN(object.vtable[method], args...)
	return result
}

func (object *comObject) release() {
	object.invoke(iunknownRelease)
}

func checkHRESULT(operation string, status uintptr) error {
	if int32(status) < 0 {
		return fmt.Errorf("%s: HRESULT 0x%08X", operation, uint32(status))
	}
	return nil
}

func hideConsole(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{CreationFlags: windows.CREATE_NO_WINDOW}
}

type loopback struct {
	client  *comObject
	capture *comObject
	format  pcmFormat
	event   windows.Handle
}

func openLoopback(ctx context.Context, id string, independent bool) (pcmFormat, io.ReadCloser, error) {
	reader, writer := io.Pipe()
	type result struct {
		format pcmFormat
		err    error
	}
	opened := make(chan result, 1)
	go func() {
		// COM init, activation, reads and releases all use the same Windows thread.
		runtime.LockOSThread()
		defer runtime.UnlockOSThread()
		model := uintptr(coinitApartmentThreaded)
		if independent {
			model = coinitMultithreaded
		}
		status, _, _ := initializeCOM.Call(0, model)
		if err := checkHRESULT("initialize WASAPI COM", status); err != nil {
			opened <- result{err: err}
			_ = writer.CloseWithError(err)
			return
		}
		defer uninitializeCOM.Call()
		var device loopback
		var err error
		if independent {
			var stop func()
			var pid uint32
			pid, stop, err = startLoopbackAnchor(ctx)
			if err == nil {
				defer stop()
				device, err = newProcessLoopback(ctx, pid)
			}
		} else {
			device, err = newLoopback(id)
		}
		if err != nil {
			opened <- result{err: err}
			_ = writer.CloseWithError(err)
			return
		}
		defer device.close()
		opened <- result{format: device.format}
		_ = writer.CloseWithError(device.read(ctx, writer))
	}()
	select {
	case got := <-opened:
		if got.err != nil {
			_ = reader.Close()
			return pcmFormat{}, nil, got.err
		}
		return got.format, reader, nil
	case <-ctx.Done():
		_ = reader.Close()
		return pcmFormat{}, nil, ctx.Err()
	}
}

func newLoopback(id string) (loopback, error) {
	var enumerator, device, client, capture *comObject
	status, _, _ := createInstance.Call(
		uintptr(unsafe.Pointer(&deviceEnumeratorClass)), 0, clsctxInprocServer,
		uintptr(unsafe.Pointer(&deviceEnumeratorIID)), uintptr(unsafe.Pointer(&enumerator)),
	)
	if err := checkHRESULT("create render device enumerator", status); err != nil {
		return loopback{}, err
	}
	defer enumerator.release()
	id = strings.TrimSpace(id)
	if id == "" {
		status = enumerator.invoke(deviceEnumeratorGetDefault, audioFlowRender, audioRoleConsole,
			uintptr(unsafe.Pointer(&device)))
	} else {
		// Accept either the MMDevice endpoint ID or the Windows PnP instance ID.
		const prefix = `SWD\MMDEVAPI\`
		if len(id) > len(prefix) && strings.EqualFold(id[:len(prefix)], prefix) {
			id = id[len(prefix):]
		}
		name, err := windows.UTF16PtrFromString(id)
		if err != nil {
			return loopback{}, errors.New("invalid audio render endpoint ID")
		}
		status = enumerator.invoke(deviceEnumeratorGetDevice,
			uintptr(unsafe.Pointer(name)), uintptr(unsafe.Pointer(&device)))
	}
	if err := checkHRESULT("find audio render endpoint", status); err != nil {
		return loopback{}, err
	}
	defer device.release()
	status = device.invoke(deviceActivate, uintptr(unsafe.Pointer(&audioClientIID)),
		clsctxInprocServer, 0, uintptr(unsafe.Pointer(&client)))
	if err := checkHRESULT("activate render endpoint", status); err != nil {
		return loopback{}, err
	}
	opened := false
	defer func() {
		if !opened {
			client.release()
		}
	}()
	var mix *byte
	status = client.invoke(audioClientGetMixFormat, uintptr(unsafe.Pointer(&mix)))
	if err := checkHRESULT("read endpoint mix format", status); err != nil {
		return loopback{}, err
	}
	defer freeCOMMemory.Call(uintptr(unsafe.Pointer(mix)))
	if mix == nil {
		return loopback{}, errors.New("missing endpoint mix format")
	}
	data := unsafe.Slice(mix, 18) // WAVEFORMATEX is packed, unlike a Go struct.
	if binary.LittleEndian.Uint16(data[:2]) == 0xFFFE &&
		binary.LittleEndian.Uint16(data[16:18]) >= 22 {
		data = unsafe.Slice(mix, 40) // WAVEFORMATEXTENSIBLE
	}
	format, err := parseWaveFormat(data)
	if err != nil {
		return loopback{}, err
	}
	if unsafe.Sizeof(uintptr(0)) == 4 {
		// The two REFERENCE_TIME arguments each occupy two slots on x86.
		status = client.invoke(audioClientInitialize, audioClientShared, audioClientLoopback,
			0, 0, 0, 0, uintptr(unsafe.Pointer(mix)), 0)
	} else {
		status = client.invoke(audioClientInitialize, audioClientShared, audioClientLoopback,
			0, 0, uintptr(unsafe.Pointer(mix)), 0)
	}
	if err := checkHRESULT("initialize render endpoint loopback", status); err != nil {
		return loopback{}, err
	}
	status = client.invoke(audioClientGetService, uintptr(unsafe.Pointer(&captureClientIID)),
		uintptr(unsafe.Pointer(&capture)))
	if err := checkHRESULT("get loopback capture service", status); err != nil {
		return loopback{}, err
	}
	if err := checkHRESULT("start loopback capture", client.invoke(audioClientStart)); err != nil {
		capture.release()
		return loopback{}, err
	}
	opened = true
	return loopback{client: client, capture: capture, format: format}, nil
}

func parseWaveFormat(data []byte) (pcmFormat, error) {
	if len(data) < 18 {
		return pcmFormat{}, errors.New("truncated endpoint mix format")
	}
	tag := binary.LittleEndian.Uint16(data[:2])
	if tag == 0xFFFE {
		// KSDATAFORMAT_SUBTYPE_PCM and KSDATAFORMAT_SUBTYPE_IEEE_FLOAT share
		// this GUID suffix. The first two bytes distinguish the two subtypes.
		const subformatSuffix = "\x00\x00\x00\x00\x10\x00\x80\x00\x00\xaa\x00\x38\x9b\x71"
		if len(data) < 40 || binary.LittleEndian.Uint16(data[16:18]) < 22 ||
			string(data[26:40]) != subformatSuffix {
			return pcmFormat{}, errors.New("unsupported endpoint mix subtype")
		}
		tag = binary.LittleEndian.Uint16(data[24:26])
	}
	format := pcmFormat{
		channels: int(binary.LittleEndian.Uint16(data[2:4])),
		rate:     int(binary.LittleEndian.Uint32(data[4:8])),
		align:    int(binary.LittleEndian.Uint16(data[12:14])),
	}
	bits := int(binary.LittleEndian.Uint16(data[14:16]))
	switch tag {
	case 1: // PCM
		format.raw = map[int]string{8: "u8", 16: "s16le", 24: "s24le", 32: "s32le"}[bits]
	case 3: // IEEE float
		format.raw = map[int]string{32: "f32le", 64: "f64le"}[bits]
	}
	if format.raw == "" || format.channels < 1 || format.channels > 8 ||
		format.rate < 8000 || format.rate > 384000 || format.align != format.channels*(bits/8) {
		return pcmFormat{}, errors.New("unsupported endpoint PCM format")
	}
	return format, nil
}

func (device loopback) close() {
	device.client.invoke(audioClientStop)
	device.capture.release()
	device.client.release()
	if device.event != 0 {
		windows.CloseHandle(device.event)
	}
}

func (device loopback) read(ctx context.Context, out io.Writer) error {
	ticker := time.NewTicker(8 * time.Millisecond)
	defer ticker.Stop()
	var buffer []byte
	last := time.Now()
	for {
		select {
		case <-ctx.Done():
			return ctx.Err()
		case now := <-ticker.C:
			count, err := device.drain(out, &buffer)
			if err != nil {
				return err
			}
			if count != 0 {
				last = now
			} else if now.Sub(last) >= 30*time.Millisecond {
				// Idle endpoints can stop delivering packets altogether.
				// Provide a short interval of silence to keep the encoder's
				// clock moving without playing any sound on Windows.
				gap := min(now.Sub(last), 60*time.Millisecond)
				frames := int(gap.Nanoseconds() * int64(device.format.rate) / int64(time.Second))
				buffer = silence(buffer, frames*device.format.align, device.format.raw == "u8")
				if _, err := out.Write(buffer); err != nil {
					return err
				}
				last = now
			}
		}
	}
}

func (device loopback) drain(out io.Writer, buffer *[]byte) (int, error) {
	const maxPacketBytes = 16 << 20
	total := 0
	for {
		var next uint32
		status := device.capture.invoke(captureClientGetPacketSize, uintptr(unsafe.Pointer(&next)))
		if err := checkHRESULT("query loopback packet", status); err != nil {
			return total, err
		}
		if next == 0 {
			return total, nil
		}
		var data *byte
		var frames, flags uint32
		status = device.capture.invoke(captureClientGetBuffer,
			uintptr(unsafe.Pointer(&data)), uintptr(unsafe.Pointer(&frames)),
			uintptr(unsafe.Pointer(&flags)), 0, 0)
		if err := checkHRESULT("read loopback packet", status); err != nil {
			return total, err
		}
		if frames == 0 {
			return total, nil
		}
		size := uint64(frames) * uint64(device.format.align)
		if size > maxPacketBytes || (data == nil && flags&audioBufferSilent == 0) {
			device.capture.invoke(captureClientReleaseBuffer, uintptr(frames))
			return total, errors.New("invalid loopback PCM packet")
		}
		if flags&audioBufferSilent != 0 {
			*buffer = silence(*buffer, int(size), device.format.raw == "u8")
		} else {
			*buffer = append((*buffer)[:0], unsafe.Slice(data, int(size))...)
		}
		// Free the engine packet before the pipe can block.
		status = device.capture.invoke(captureClientReleaseBuffer, uintptr(frames))
		if err := checkHRESULT("release loopback packet", status); err != nil {
			return total, err
		}
		if _, err := out.Write(*buffer); err != nil {
			return total, err
		}
		total += int(frames)
	}
}

func silence(buffer []byte, size int, unsigned8 bool) []byte {
	if cap(buffer) < size {
		buffer = make([]byte, size)
	} else {
		buffer = buffer[:size]
		clear(buffer)
	}
	if unsigned8 {
		for index := range buffer {
			buffer[index] = 128
		}
	}
	return buffer
}
