package capture

import (
	"bufio"
	"bytes"
	"context"
	"encoding/binary"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"sort"
	"strings"
	"testing"
	"time"
)

// This opt-in test displays its own synthetic clock window without activation,
// captures only that HWND, and immediately reduces decoded frames to forty gray
// pixels. It never captures or stores the user's desktop, images, or input.
// Run with REMOTE_TEST_GDI_CLOCK=1 and REMOTE_TEST_FFMPEG=<executable>.
func TestGDIContentAge(t *testing.T) {
	if os.Getenv("REMOTE_TEST_GDI_CLOCK") != "1" {
		t.Skip("synthetic GDI clock window is opt-in")
	}
	ffmpeg := os.Getenv("REMOTE_TEST_FFMPEG")
	if ffmpeg == "" {
		t.Fatal("set REMOTE_TEST_FFMPEG")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 15*time.Second)
	defer cancel()
	executable := filepath.Join(t.TempDir(), "clock.exe")
	csc := filepath.Join(os.Getenv("WINDIR"), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe")
	compile := exec.CommandContext(ctx, csc, "/nologo", "/target:exe", "/out:"+executable,
		"/r:System.Drawing.dll", "/r:System.Windows.Forms.dll", filepath.Join("testdata", "clock_window.cs"))
	hideConsole(compile)
	if output, err := compile.CombinedOutput(); err != nil {
		t.Fatalf("compile synthetic clock: %v: %s", err, output)
	}
	window := exec.CommandContext(ctx, executable)
	hideConsole(window)
	windowOut, err := window.StdoutPipe()
	if err != nil {
		t.Fatal(err)
	}
	if err := window.Start(); err != nil {
		t.Fatal(err)
	}
	defer func() { _ = window.Process.Kill(); _ = window.Wait() }()
	handle, err := bufio.NewReader(windowOut).ReadString('\n')
	if err != nil {
		t.Fatal(err)
	}
	handle = strings.TrimSpace(handle)
	if len(handle) == 0 || strings.Trim(handle, "0123456789") != "" {
		t.Fatal("synthetic clock returned an invalid handle")
	}

	decoder := exec.CommandContext(ctx, ffmpeg, "-hide_banner", "-loglevel", "warning", "-nostdin",
		"-probesize", "32", "-analyzeduration", "1", "-threads", "1", "-f", "ivf", "-i", "pipe:0",
		"-vf", "crop=1280:32:0:0,scale=40:1:flags=neighbor", "-pix_fmt", "rgb24", "-fps_mode", "passthrough",
		"-flush_packets", "1", "-f", "rawvideo", "pipe:1")
	hideConsole(decoder)
	input, err := decoder.StdinPipe()
	if err != nil {
		t.Fatal(err)
	}
	output, err := decoder.StdoutPipe()
	if err != nil {
		t.Fatal(err)
	}
	var decoderLog bytes.Buffer
	decoder.Stderr = &decoderLog
	if err := decoder.Start(); err != nil {
		t.Fatal(err)
	}
	defer func() { _ = input.Close(); _ = decoder.Process.Kill(); _ = decoder.Wait() }()
	header := make([]byte, 32)
	copy(header, "DKIF")
	binary.LittleEndian.PutUint16(header[6:], 32)
	copy(header[8:], "VP80")
	binary.LittleEndian.PutUint16(header[12:], 1280)
	binary.LittleEndian.PutUint16(header[14:], 720)
	binary.LittleEndian.PutUint32(header[16:], 30)
	binary.LittleEndian.PutUint32(header[20:], 1)
	if _, err := input.Write(header); err != nil {
		t.Fatal(err)
	}
	agesDone := make(chan []int64, 1)
	go func() {
		var ages []int64
		var pixels [120]byte
		for len(ages) < 100 {
			if _, err := io.ReadFull(output, pixels[:]); err != nil {
				break
			}
			var stamp uint32
			var bits [40]byte
			valid := true
			for index := range bits {
				level := (int(pixels[index*3]) + int(pixels[index*3+1]) + int(pixels[index*3+2])) / 3
				if level > 127 {
					bits[index] = 1
				}
				if index >= 4 && index < 36 {
					stamp |= uint32(bits[index]) << (index - 4)
				}
			}
			for index, want := range []byte{1, 0, 1, 0} {
				valid = valid && bits[index] == want
			}
			for group := 0; group < 4; group++ {
				var parity byte
				for index := 0; index < 8; index++ {
					parity ^= bits[4+group*8+index]
				}
				valid = valid && parity == bits[36+group]
			}
			if valid {
				age := int64(uint32(time.Now().UnixMilli()) - stamp)
				if age < 10_000 {
					ages = append(ages, age)
				}
			}
		}
		agesDone <- ages
		cancel()
	}()
	config := Config{FPS: 30, Width: 1280, BitrateKbps: 1800}
	args := config.args()
	for index := range args {
		if args[index] == "desktop" {
			args[index] = "hwnd=" + handle
		}
		if args[index] == "-draw_mouse" {
			args[index+1] = "0"
		}
	}
	var sequence uint64
	err = stream(ctx, ffmpeg, args, func(frame []byte, _ time.Duration) error {
		if sequence == 0 && len(frame) >= 10 {
			t.Logf("VP8 clock dimensions: %dx%d", binary.LittleEndian.Uint16(frame[6:8])&0x3fff, binary.LittleEndian.Uint16(frame[8:10])&0x3fff)
		}
		var record [12]byte
		binary.LittleEndian.PutUint32(record[:4], uint32(len(frame)))
		binary.LittleEndian.PutUint64(record[4:], sequence)
		sequence++
		if _, err := input.Write(record[:]); err != nil {
			return err
		}
		_, err := input.Write(frame)
		return err
	})
	_ = input.Close()
	_ = decoder.Wait()
	ages := <-agesDone
	if len(ages) < 90 {
		t.Fatalf("only %d clock frames decoded from %d captures: %v; decoder: %s", len(ages), sequence, err, decoderLog.String())
	}
	sort.Slice(ages, func(i, j int) bool { return ages[i] < ages[j] })
	t.Logf("GDI HWND -> VP8 -> one-thread decoded pixel-clock content age, %d frames: median=%dms p95=%dms max=%dms", len(ages), ages[len(ages)/2], ages[len(ages)*95/100], ages[len(ages)-1])
	if ages[len(ages)*95/100] > 250 {
		t.Fatalf("GDI encode/decode pipe buffers stale synthetic content (p95=%dms)", ages[len(ages)*95/100])
	}
}
