//go:build windows

package audio

import (
	"context"
	"encoding/binary"
	"fmt"
	"io"
	"math"
	"os"
	"runtime"
	"syscall"
	"testing"
	"time"
	"unsafe"

	"golang.org/x/sys/windows"
	"remoteinput/lan-host/internal/speakermute"
)

// This is deliberately separate from the read-only native tests. It changes
// mute temporarily and is run only with explicit authorization and this opt-in.
// A quiet known tone is played only while muted, and stopped before restoration.
// No audio is saved: only the synthetic tone's frequency amplitude is reported.
func TestNativeIndependentCaptureWhileMuted(t *testing.T) {
	if os.Getenv("REMOTE_INPUT_MUTED_AUDIO_TEST") != "1" {
		t.Skip("requires authorized temporary speaker-mute test")
	}
	if !independentAvailable() {
		t.Skip("process loopback unavailable")
	}
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	status, _, _ := initializeCOM.Call(0, coinitMultithreaded)
	if err := checkHRESULT("initialize mute proof COM", status); err != nil {
		t.Fatal(err)
	}
	defer uninitializeCOM.Call()
	before, err := readDefaultMute()
	if err != nil {
		t.Fatal(err)
	}
	controller := speakermute.New()
	var stopTone func()
	defer func() {
		if stopTone != nil {
			stopTone()
		}
		if err := controller.Close(); err != nil {
			t.Errorf("restore original speaker mute: %v", err)
		}
		after, err := readDefaultMute()
		if err != nil || after != before {
			t.Errorf("speaker mute not restored to original setting: %v", err)
		}
	}()
	if err := controller.SetMuted(true); err != nil {
		t.Fatal(err)
	}
	if muted, err := readDefaultMute(); err != nil || !muted {
		t.Fatalf("endpoint was not muted before tone: %v", err)
	}
	const frequency = 1200.0
	stopTone, err = playQuietMutedTone(frequency)
	if err != nil {
		t.Fatal(err)
	}
	measure := func(independent bool) float64 {
		ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		format, input, err := openLoopback(ctx, "", independent)
		if err != nil {
			t.Fatal(err)
		}
		defer input.Close()
		// Both routes start fresh while the same tone loops, avoiding a
		// comparison contaminated by samples buffered before mute was applied.
		buffer := make([]byte, format.rate*format.align/4)
		if _, err := io.ReadFull(input, buffer); err != nil {
			t.Fatal(err)
		}
		return pcmToneAmplitude(buffer, format, frequency)
	}
	independentTone := measure(true)
	endpointTone := measure(false)
	t.Logf("1200 Hz normalized amplitude while endpoint muted: process=%.6f endpoint=%.6f", independentTone, endpointTone)
	if independentTone < 0.0001 {
		t.Fatal("independent capture lost the known synthetic tone when endpoint was muted")
	}
}

func readDefaultMute() (bool, error) {
	var enumerator, device, volume *comObject
	status, _, _ := createInstance.Call(uintptr(unsafe.Pointer(&deviceEnumeratorClass)), 0, clsctxInprocServer,
		uintptr(unsafe.Pointer(&deviceEnumeratorIID)), uintptr(unsafe.Pointer(&enumerator)))
	if err := checkHRESULT("enumerate speaker for proof", status); err != nil {
		return false, err
	}
	defer enumerator.release()
	status = enumerator.invoke(deviceEnumeratorGetDefault, audioFlowRender, audioRoleConsole, uintptr(unsafe.Pointer(&device)))
	if err := checkHRESULT("find speaker for proof", status); err != nil {
		return false, err
	}
	defer device.release()
	iid := windows.GUID{Data1: 0x5cdf2c82, Data2: 0x841e, Data3: 0x4546, Data4: [8]byte{0x97, 0x22, 0x0c, 0xf7, 0x40, 0x78, 0x22, 0x9a}}
	status = device.invoke(deviceActivate, uintptr(unsafe.Pointer(&iid)), clsctxInprocServer, 0, uintptr(unsafe.Pointer(&volume)))
	if err := checkHRESULT("read speaker volume for proof", status); err != nil {
		return false, err
	}
	defer volume.release()
	var muted int32
	// IAudioEndpointVolume::GetMute is slot 15, beyond audio's IAudioClient
	// vtable declaration. Call that native slot without changing production ABI.
	method := (*[16]uintptr)(unsafe.Pointer(volume.vtable))[15]
	status, _, _ = syscall.SyscallN(method, uintptr(unsafe.Pointer(volume)), uintptr(unsafe.Pointer(&muted)))
	return muted != 0, checkHRESULT("query speaker mute for proof", status)
}

func playQuietMutedTone(frequency float64) (func(), error) {
	const frames = 48000 / 4
	wave := make([]byte, 44+frames*4)
	copy(wave, "RIFF")
	binary.LittleEndian.PutUint32(wave[4:8], uint32(len(wave)-8))
	copy(wave[8:], "WAVEfmt ")
	binary.LittleEndian.PutUint32(wave[16:20], 16)
	binary.LittleEndian.PutUint16(wave[20:22], 1)
	binary.LittleEndian.PutUint16(wave[22:24], 2)
	binary.LittleEndian.PutUint32(wave[24:28], 48000)
	binary.LittleEndian.PutUint32(wave[28:32], 48000*4)
	binary.LittleEndian.PutUint16(wave[32:34], 4)
	binary.LittleEndian.PutUint16(wave[34:36], 16)
	copy(wave[36:], "data")
	binary.LittleEndian.PutUint32(wave[40:44], frames*4)
	for frame := 0; frame < frames; frame++ {
		value := int16(0.02 * 32767 * math.Sin(2*math.Pi*frequency*float64(frame)/48000))
		binary.LittleEndian.PutUint16(wave[44+frame*4:], uint16(value))
		binary.LittleEndian.PutUint16(wave[46+frame*4:], uint16(value))
	}
	memory, _, _ := allocateCOMMemory.Call(uintptr(len(wave)))
	if memory == 0 {
		return nil, fmt.Errorf("allocate muted test tone")
	}
	copyToNative(memory, unsafe.Pointer(&wave[0]), uintptr(len(wave)))
	playSound := windows.NewLazySystemDLL("winmm.dll").NewProc("PlaySoundW")
	// SND_ASYNC | SND_NODEFAULT | SND_MEMORY | SND_LOOP.
	ok, _, _ := playSound.Call(memory, 0, 0xF)
	if ok == 0 {
		freeCOMMemory.Call(memory)
		return nil, fmt.Errorf("start quiet muted test tone")
	}
	return func() { playSound.Call(0, 0, 0); freeCOMMemory.Call(memory) }, nil
}

func pcmToneAmplitude(data []byte, format pcmFormat, frequency float64) float64 {
	frames := len(data) / format.align
	var sine, cosine float64
	for frame := 0; frame < frames; frame++ {
		var sample float64
		for channel := 0; channel < format.channels; channel++ {
			offset := frame*format.align + channel*format.align/format.channels
			switch format.raw {
			case "s16le":
				sample += float64(int16(binary.LittleEndian.Uint16(data[offset:]))) / 32768
			case "f32le":
				sample += float64(math.Float32frombits(binary.LittleEndian.Uint32(data[offset:])))
			case "s32le":
				sample += float64(int32(binary.LittleEndian.Uint32(data[offset:]))) / 2147483648
			}
		}
		sample /= float64(format.channels)
		angle := 2 * math.Pi * frequency * float64(frame) / float64(format.rate)
		sine += sample * math.Sin(angle)
		cosine += sample * math.Cos(angle)
	}
	return 2 * math.Hypot(sine, cosine) / float64(frames)
}
