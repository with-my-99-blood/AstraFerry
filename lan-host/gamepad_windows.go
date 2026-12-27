package main

import (
	"encoding/binary"
	"errors"
	"unsafe"

	"golang.org/x/sys/windows"
)

const padSupported = true

// ViGEmBus public ABI: nefarius/ViGEmClient include/ViGEm/km/BusShared.h.
// CTL_CODE(FILE_DEVICE_BUS_EXTENDER, function, METHOD_BUFFERED, FILE_WRITE_DATA).
const (
	busWrite  = (0x2a << 16) | (2 << 14)
	plugPad   = busWrite | (0x801 << 2)
	unplugPad = busWrite | (0x802 << 2)
	checkBus  = busWrite | (0x803 << 2)
	submitPad = busWrite | (0xa02 << 2)
)

type busPad struct {
	handle windows.Handle
	slot   uint32
}

func (p *busPad) command(code uint32, value uint32, data []byte) error {
	var packet [20]byte
	size := uint32(8 + len(data))
	binary.LittleEndian.PutUint32(packet[:4], size)
	binary.LittleEndian.PutUint32(packet[4:8], value)
	copy(packet[8:], data)
	var n uint32
	return windows.DeviceIoControl(p.handle, code, &packet[0], size, nil, 0, &n, nil)
}

func (p *busPad) write(r padReport) error {
	return p.command(submitPad, p.slot, r[:])
}

func (p *busPad) close() {
	// Serial zero is a wildcard. Never issue an unplug for an unclaimed slot.
	if p.slot != 0 {
		_ = p.command(unplugPad, p.slot, nil)
		p.slot = 0
	}
	windows.CloseHandle(p.handle)
}

func openPad() (padDevice, error) {
	guid, err := windows.GUIDFromString("{96E42B22-F5E9-42F8-B043-ED0F932F014F}")
	if err != nil {
		return nil, err
	}
	// Pass NULL for DeviceID to enumerate present interfaces across all devices.
	cm := windows.NewLazySystemDLL("cfgmgr32.dll")
	var paths [4096]uint16
	status, _, _ := cm.NewProc("CM_Get_Device_Interface_ListW").Call(
		uintptr(unsafe.Pointer(&guid)), 0, uintptr(unsafe.Pointer(&paths[0])), uintptr(len(paths)), 0)
	if status != 0 || paths[0] == 0 {
		return nil, errors.New("ViGEmBus unavailable")
	}
	h, err := windows.CreateFile(&paths[0], windows.GENERIC_READ|windows.GENERIC_WRITE,
		windows.FILE_SHARE_READ|windows.FILE_SHARE_WRITE, nil, windows.OPEN_EXISTING, windows.FILE_ATTRIBUTE_NORMAL, 0)
	if err != nil {
		return nil, err
	}
	p := &busPad{handle: h}
	if err = p.command(checkBus, 1, nil); err != nil {
		p.close()
		return nil, err
	}
	// Xbox360Wired, standard VID/PID. Only try the four XInput slots.
	for slot := uint32(1); slot <= 4; slot++ {
		if err = p.command(plugPad, slot, []byte{0, 0, 0, 0, 0x5e, 0x04, 0x8e, 0x02}); err == nil {
			p.slot = slot
			return p, nil
		}
	}
	p.close()
	return nil, err
}
