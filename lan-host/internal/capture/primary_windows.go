package capture

import (
	"encoding/binary"
	"fmt"
	"golang.org/x/sys/windows"
	"unsafe"
)

var readPrimaryMode = windows.NewLazySystemDLL("user32.dll").NewProc("EnumDisplaySettingsW")

// NULL selects the primary display. DEVMODEW reports physical pixels even
// when the launcher or the interactive desktop uses scaled coordinates.
func primaryPixels() (uint32, uint32) {
	var mode [220]byte
	binary.LittleEndian.PutUint16(mode[68:], uint16(len(mode)))
	ok, _, _ := readPrimaryMode.Call(0, 0xffffffff, uintptr(unsafe.Pointer(&mode[0])))
	if ok == 0 {
		return 0, 0
	}
	return binary.LittleEndian.Uint32(mode[172:]), binary.LittleEndian.Uint32(mode[176:])
}

func primaryCaptureArgs(args []string, pixels func() (uint32, uint32)) ([]string, error) {
	for i := 0; i+1 < len(args); i++ {
		if args[i] != "-i" || args[i+1] != "desktop" {
			continue
		}
		w, h := pixels()
		if w == 0 || h == 0 {
			return nil, fmt.Errorf("cannot determine primary monitor dimensions")
		}
		// GDI's primary origin stays at (0,0) even with a screen on the left.
		out := make([]string, 0, len(args)+6)
		out = append(out, args[:i]...)
		out = append(out, "-offset_x", "0", "-offset_y", "0", "-video_size", fmt.Sprintf("%dx%d", w, h))
		return append(out, args[i:]...), nil
	}
	return args, nil
}
