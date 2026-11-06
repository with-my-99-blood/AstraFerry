//go:build windows

package audio

import (
	"encoding/binary"
	"testing"
)

func TestParseExtensibleFloatMix(t *testing.T) {
	data := make([]byte, 40)
	binary.LittleEndian.PutUint16(data[:2], 0xfffe)
	binary.LittleEndian.PutUint16(data[2:4], 2)
	binary.LittleEndian.PutUint32(data[4:8], 48000)
	binary.LittleEndian.PutUint16(data[12:14], 8)
	binary.LittleEndian.PutUint16(data[14:16], 32)
	binary.LittleEndian.PutUint16(data[16:18], 22)
	copy(data[24:], "\x03\x00\x00\x00\x00\x00\x10\x00\x80\x00\x00\xaa\x00\x38\x9b\x71")
	want := pcmFormat{raw: "f32le", channels: 2, rate: 48000, align: 8}
	got, err := parseWaveFormat(data)
	if got != want || err != nil {
		t.Fatalf("parse extensible stereo float: got %+v, %v; want %+v", got, err, want)
	}
	data[39] ^= 0xff
	if _, err := parseWaveFormat(data); err == nil {
		t.Fatal("accepted a non-PCM subformat")
	}
}
