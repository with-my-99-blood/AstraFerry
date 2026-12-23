package capture

import (
	"bufio"
	"bytes"
	"context"
	"errors"
	"fmt"
	"io"
	"time"
)

func streamH264(ctx context.Context, path string, args []string, send func([]byte, time.Duration) error) error {
	return streamEncoded(ctx, path, args, "", readH264, send)
}

func readH264(ctx context.Context, reader io.Reader, send func([]byte, time.Duration) error) error {
	return readH264Clock(ctx, reader, time.Now, send)
}

// Annex-B has no source PTS. With B frames/lookahead disabled and an output
// queue of one, delivery time preserves capture/encoding stalls instead of
// compressing them into a fixed-fps RTP clock. Access units leave at the next
// AUD boundary (one frame of bounded boundary lookahead), with no frame queue.
func readH264Clock(ctx context.Context, reader io.Reader, now func() time.Time, send func([]byte, time.Duration) error) error {
	scanner := bufio.NewScanner(reader)
	scanner.Buffer(make([]byte, 32*1024), maxFrameBytes+8)
	scanner.Split(splitAnnexB)
	var frame []byte
	var origin time.Time
	var previous time.Duration
	var sent bool
	var begun, picture bool
	flush := func() error {
		if !picture {
			return nil
		}
		if err := ctx.Err(); err != nil {
			return err
		}
		stamp := now()
		if origin.IsZero() {
			origin = stamp
		}
		presentation := stamp.Sub(origin)
		// A tiny/static picture can drain from a pipe in less than one RTP
		// clock tick. Distinct pictures still need distinct timestamps; this
		// microsecond floor does not reintroduce a nominal-frame-rate clock.
		const rtpTick = (time.Second + 90000 - 1) / 90000
		if sent && presentation < previous+rtpTick {
			presentation = previous + rtpTick
		}
		if err := send(frame, presentation); err != nil {
			return fmt.Errorf("send H.264 access unit: %w", err)
		}
		previous, sent = presentation, true
		frame = frame[:0]
		picture = false
		return nil
	}
	for scanner.Scan() {
		if err := ctx.Err(); err != nil {
			return err
		}
		nal := scanner.Bytes()
		if len(nal) == 0 || nal[0]&0x80 != 0 {
			return errors.New("invalid H.264 NAL header")
		}
		kind := nal[0] & 31
		if kind == 9 {
			if begun && !picture {
				return errors.New("H.264 access unit has no picture")
			}
			if err := flush(); err != nil {
				return err
			}
			begun = true
		} else if !begun {
			return errors.New("H.264 stream is missing an access unit delimiter")
		}
		switch kind {
		case 1, 5:
			picture = true
		case 6, 7, 8, 9, 10, 11, 12:
		default:
			return fmt.Errorf("unsupported H.264 NAL type %d", kind)
		}
		if len(nal)+4 > maxFrameBytes-len(frame) {
			return errors.New("H.264 access unit exceeds size limit")
		}
		frame = append(frame, 0, 0, 0, 1)
		frame = append(frame, nal...)
	}
	if err := scanner.Err(); err != nil {
		return fmt.Errorf("read bounded H.264 NAL: %w", err)
	}
	if err := flush(); err != nil {
		return err
	}
	return io.EOF
}

// Split by 3/4-byte Annex-B start codes. Scanner bounds each NAL; the access
// unit assembler separately bounds frames containing many individually small
// NALs. emulation-prevention bytes keep this delimiter out of NAL payloads.
func splitAnnexB(data []byte, eof bool) (int, []byte, error) {
	if len(data) == 0 && eof {
		return 0, nil, nil
	}
	prefix := 0
	if len(data) >= 3 && bytes.Equal(data[:3], []byte{0, 0, 1}) {
		prefix = 3
	} else if len(data) >= 4 && bytes.Equal(data[:4], []byte{0, 0, 0, 1}) {
		prefix = 4
	} else if len(data) >= 4 || eof {
		return 0, nil, errors.New("invalid H.264 Annex-B start code")
	} else {
		return 0, nil, nil
	}
	if next := bytes.Index(data[prefix:], []byte{0, 0, 1}); next >= 0 {
		end := prefix + next
		token := bytes.TrimRight(data[prefix:end], "\x00")
		if len(token) == 0 {
			return 0, nil, errors.New("empty H.264 NAL")
		}
		return end, token, nil
	}
	if eof {
		token := bytes.TrimRight(data[prefix:], "\x00")
		if len(token) == 0 {
			return 0, nil, errors.New("empty final H.264 NAL")
		}
		return len(data), token, nil
	}
	return 0, nil, nil
}

func validInitialH264(frame []byte, maximumLevel byte) bool {
	var sps, pps, idr bool
	scanner := bufio.NewScanner(bytes.NewReader(frame))
	scanner.Buffer(make([]byte, 4096), maxFrameBytes+8)
	scanner.Split(splitAnnexB)
	for scanner.Scan() {
		nal := scanner.Bytes()
		if len(nal) == 0 {
			return false
		}
		switch nal[0] & 31 {
		case 7:
			// Constrained baseline profile; actual bitstream level must not
			// exceed the configured receiver-safe level.
			sps = len(nal) >= 4 && nal[1] == 0x42 && nal[2]&0x40 != 0 && nal[3] <= maximumLevel
		case 8:
			pps = true
		case 5:
			idr = true
		}
	}
	return scanner.Err() == nil && sps && pps && idr
}
