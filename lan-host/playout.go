package main

import (
	"errors"
	"fmt"
	"strings"

	"github.com/pion/interceptor"
	"github.com/pion/rtp"
	"github.com/pion/webrtc/v4"
)

const playoutDelayURI = "http://www.webrtc.org/experiments/rtp-hdrext/playout-delay"

// lowLatencyAPI keeps Pion's default codecs and interceptors while negotiating
// the video sender's request to render immediately. A zero receiver-side jitter
// buffer target alone does not set the maximum playout delay: Chromium uses
// that maximum to select its low-latency rendering path. The RTP extension is
// a best-effort request, not a guarantee of zero network/decode/display delay.
func lowLatencyAPI(settings webrtc.SettingEngine, selected ...webrtc.RTPCodecCapability) (*webrtc.API, error) {
	media := &webrtc.MediaEngine{}
	if err := media.RegisterDefaultCodecs(); err != nil {
		return nil, fmt.Errorf("register default WebRTC codecs: %w", err)
	}
	if len(selected) != 0 && strings.EqualFold(selected[0].MimeType, webrtc.MimeTypeH264) {
		codec := selected[0]
		codec.RTCPFeedback = []webrtc.RTCPFeedback{{Type: "goog-remb"}, {Type: "ccm", Parameter: "fir"},
			{Type: "nack"}, {Type: "nack", Parameter: "pli"}}
		// Preserve the selected receive level in the answer. Default H.264
		// codecs advertise level 3.1, which is insufficient for 1080p60.
		if err := media.RegisterCodec(webrtc.RTPCodecParameters{RTPCodecCapability: codec, PayloadType: 122}, webrtc.RTPCodecTypeVideo); err != nil {
			return nil, fmt.Errorf("register selected H.264 receive format: %w", err)
		}
		if err := media.RegisterCodec(webrtc.RTPCodecParameters{RTPCodecCapability: webrtc.RTPCodecCapability{
			MimeType: webrtc.MimeTypeRTX, ClockRate: 90000, SDPFmtpLine: "apt=122",
		}, PayloadType: 123}, webrtc.RTPCodecTypeVideo); err != nil {
			return nil, fmt.Errorf("register selected H.264 retransmission format: %w", err)
		}
	}
	if err := media.RegisterHeaderExtension(webrtc.RTPHeaderExtensionCapability{URI: playoutDelayURI},
		webrtc.RTPCodecTypeVideo, webrtc.RTPTransceiverDirectionSendonly); err != nil {
		return nil, fmt.Errorf("register video playout extension: %w", err)
	}
	registry := &interceptor.Registry{}
	var options []webrtc.InterceptorOption
	if settings.LoggerFactory != nil {
		options = append(options, webrtc.WithInterceptorLoggerFactory(settings.LoggerFactory))
	}
	if err := webrtc.RegisterDefaultInterceptorsWithOptions(media, registry, options...); err != nil {
		return nil, fmt.Errorf("register default WebRTC interceptors: %w", err)
	}
	registry.Add(playoutDelayFactory{})
	return webrtc.NewAPI(webrtc.WithSettingEngine(settings), webrtc.WithMediaEngine(media),
		webrtc.WithInterceptorRegistry(registry)), nil
}

type playoutDelayFactory struct{}

func (playoutDelayFactory) NewInterceptor(string) (interceptor.Interceptor, error) {
	return &playoutDelayInterceptor{}, nil
}

type playoutDelayInterceptor struct{ interceptor.NoOp }

func (*playoutDelayInterceptor) BindLocalStream(info *interceptor.StreamInfo,
	writer interceptor.RTPWriter,
) interceptor.RTPWriter {
	if info == nil || !strings.HasPrefix(strings.ToLower(info.MimeType), "video/") {
		return writer
	}
	var id uint8
	for _, extension := range info.RTPHeaderExtensions {
		if extension.URI == playoutDelayURI && extension.ID > 0 && extension.ID <= 255 {
			id = uint8(extension.ID)
			break
		}
	}
	if id == 0 {
		// Older receivers that do not offer this extension keep their normal
		// rendering behavior. Never guess an ID or modify their SDP.
		return writer
	}
	// Both 12-bit values are zero (each unit is 10ms). Sending the immutable
	// value on every video packet also covers late joins, keyframes and resume.
	var immediate [3]byte
	return interceptor.RTPWriterFunc(func(header *rtp.Header, payload []byte, attributes interceptor.Attributes) (int, error) {
		if header == nil {
			return 0, errors.New("missing RTP header for video playout extension")
		}
		var err error
		if id > 14 {
			// An RFC8285 two-byte ID must not be truncated into a one-byte
			// header. Preserve any already negotiated extensions when upgrading.
			if !header.Extension {
				header.Extension = true
				header.ExtensionProfile = rtp.ExtensionProfileTwoByte
			}
			err = header.SetExtensionWithProfile(id, immediate[:], rtp.ExtensionProfileTwoByte)
		} else {
			err = header.SetExtension(id, immediate[:])
		}
		if err != nil {
			return 0, fmt.Errorf("attach video playout extension: %w", err)
		}
		return writer.Write(header, payload, attributes)
	})
}
