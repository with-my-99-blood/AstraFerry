package main

import (
	"context"
	"net"
	"reflect"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/pion/webrtc/v4"
	"github.com/pion/webrtc/v4/pkg/media"
)

func TestSelectedVideoPayloadSurvivesMixedH264Levels(t *testing.T) {
	for _, h264 := range []bool{true, false} {
		name := "VP8"
		if h264 {
			name = "mixed-H264-levels"
		}
		t.Run(name, func(t *testing.T) {
			ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
			defer cancel()
			var settings webrtc.SettingEngine
			settings.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4})
			settings.SetIncludeLoopbackCandidate(true)
			settings.SetIPFilter(func(ip net.IP) bool { return ip.IsLoopback() })
			capability := webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeVP8, ClockRate: 90000}
			want := webrtc.PayloadType(96)
			formats := []webrtc.RTPCodecParameters{{RTPCodecCapability: capability, PayloadType: want}}
			if h264 {
				capability = webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeH264, ClockRate: 90000,
					SDPFmtpLine: "level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=42e02a"}
				lower := capability
				lower.SDPFmtpLine = strings.ReplaceAll(lower.SDPFmtpLine, "42e02a", "42e01f")
				want = 108
				formats = []webrtc.RTPCodecParameters{
					{RTPCodecCapability: lower, PayloadType: 102},
					{RTPCodecCapability: webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeRTX, ClockRate: 90000, SDPFmtpLine: "apt=102"}, PayloadType: 103},
					{RTPCodecCapability: capability, PayloadType: want},
					{RTPCodecCapability: webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeRTX, ClockRate: 90000, SDPFmtpLine: "apt=108"}, PayloadType: 109},
				}
			}
			receiving := &webrtc.MediaEngine{}
			for _, format := range formats {
				format.RTCPFeedback = []webrtc.RTCPFeedback{{Type: "nack"}, {Type: "nack", Parameter: "pli"}}
				if err := receiving.RegisterCodec(format, webrtc.RTPCodecTypeVideo); err != nil {
					t.Fatal(err)
				}
			}
			receiver, err := webrtc.NewAPI(webrtc.WithMediaEngine(receiving), webrtc.WithSettingEngine(settings)).NewPeerConnection(webrtc.Configuration{})
			if err != nil {
				t.Fatal(err)
			}
			defer receiver.Close()
			api, err := lowLatencyAPI(settings, capability)
			if err != nil {
				t.Fatal(err)
			}
			sender, err := api.NewPeerConnection(webrtc.Configuration{})
			if err != nil {
				t.Fatal(err)
			}
			defer sender.Close()
			transceiver, err := receiver.AddTransceiverFromKind(webrtc.RTPCodecTypeVideo,
				webrtc.RTPTransceiverInit{Direction: webrtc.RTPTransceiverDirectionRecvonly})
			if err != nil {
				t.Fatal(err)
			}
			if err := transceiver.SetCodecPreferences(formats); err != nil {
				t.Fatal(err)
			}
			payload := make(chan uint8, 1)
			receiver.OnTrack(func(track *webrtc.TrackRemote, _ *webrtc.RTPReceiver) {
				if packet, _, err := track.ReadRTP(); err == nil {
					payload <- packet.PayloadType
				}
			})
			connected := make(chan struct{})
			var once sync.Once
			sender.OnConnectionStateChange(func(state webrtc.PeerConnectionState) {
				if state == webrtc.PeerConnectionStateConnected {
					once.Do(func() { close(connected) })
				}
			})
			local := func(peer *webrtc.PeerConnection, description webrtc.SessionDescription, err error) webrtc.SessionDescription {
				t.Helper()
				if err != nil {
					t.Fatal(err)
				}
				gathered := webrtc.GatheringCompletePromise(peer)
				if err := peer.SetLocalDescription(description); err != nil {
					t.Fatal(err)
				}
				select {
				case <-gathered:
				case <-ctx.Done():
					t.Fatal("video payload test candidate gathering timed out")
				}
				return *peer.LocalDescription()
			}
			offer, err := receiver.CreateOffer(nil)
			offer = local(receiver, offer, err)
			offer, err = selectedVideoOffer(offer, capability)
			if err != nil {
				t.Fatal(err)
			}
			if err := sender.SetRemoteDescription(offer); err != nil {
				t.Fatal(err)
			}
			if err := preferSelectedVideoCodec(sender, capability); err != nil {
				t.Fatal(err)
			}
			track, err := webrtc.NewTrackLocalStaticSample(capability, "desktop", "remote-input")
			if err != nil {
				t.Fatal(err)
			}
			rtpSender, err := sender.AddTrack(track)
			if err != nil {
				t.Fatal(err)
			}
			codecs := rtpSender.GetParameters().Codecs
			if len(codecs) == 0 || codecs[0].PayloadType != want {
				t.Fatalf("selected payload identity was lost: %+v", codecs)
			}
			if h264 && (len(codecs) != 2 || codecs[1].SDPFmtpLine != "apt=108") {
				t.Fatalf("retransmission associated with the wrong format: %+v", codecs)
			}
			answer, err := sender.CreateAnswer(nil)
			answer = local(sender, answer, err)
			if h264 && (strings.Contains(answer.SDP, "profile-level-id=42e01f") || !strings.Contains(answer.SDP, "profile-level-id=42e02a")) {
				t.Fatal("answer restored an unsafe lower-level format")
			}
			if err := receiver.SetRemoteDescription(answer); err != nil {
				t.Fatal(err)
			}
			select {
			case <-connected:
			case <-ctx.Done():
				t.Fatal("video payload test did not connect")
			}
			ticker := time.NewTicker(20 * time.Millisecond)
			defer ticker.Stop()
			for {
				select {
				case <-ticker.C:
					if err := track.WriteSample(media.Sample{Data: []byte{0, 0, 0, 1, 0x65, 0x88, 0x84}, Duration: time.Second / 60}); err != nil {
						t.Fatal(err)
					}
				case got := <-payload:
					if got != uint8(want) {
						t.Fatalf("actual encrypted RTP used payload %d instead of %d", got, want)
					}
					return
				case <-ctx.Done():
					t.Fatal("selected RTP payload did not arrive")
				}
			}
		})
	}
}

func TestVideoFormatParametersAreOrderIndependentAndRejectConflicts(t *testing.T) {
	first, ok := videoFormatParameters("profile-level-id=42E02A; packetization-mode=1")
	if !ok || first["profile-level-id"] != "42e02a" {
		t.Fatal("format parameters were not normalized")
	}
	if _, ok := videoFormatParameters("profile-level-id=42e01f;profile-level-id=42e02a"); ok {
		t.Fatal("ambiguous profile level was accepted")
	}
	if err := preferSelectedVideoCodec(nil, webrtc.RTPCodecCapability{}); err == nil {
		t.Fatal("missing peer was accepted")
	}
}

func TestSelectedVideoOfferPreservesAudioAndTransport(t *testing.T) {
	capability := webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeH264, ClockRate: 90000,
		SDPFmtpLine: "packetization-mode=1;profile-level-id=42e02a"}
	text := "v=0\r\no=- 1 1 IN IP4 127.0.0.1\r\ns=-\r\nt=0 0\r\na=group:BUNDLE audio video data\r\n" +
		"m=audio 9 UDP/TLS/RTP/SAVPF 111\r\na=mid:audio\r\na=recvonly\r\na=rtpmap:111 opus/48000/2\r\na=fmtp:111 minptime=10;useinbandfec=1\r\n" +
		"m=video 9 UDP/TLS/RTP/SAVPF 102 108 109\r\na=mid:video\r\na=recvonly\r\na=ice-ufrag:synthetic\r\na=ice-pwd:synthetic-only-password\r\na=fingerprint:sha-256 AA:BB\r\na=rtcp-mux\r\na=extmap:7 " + playoutDelayURI + "\r\n" +
		"a=rtpmap:102 H264/90000\r\na=fmtp:102 packetization-mode=1;profile-level-id=42e01f\r\na=rtcp-fb:102 nack\r\n" +
		"a=rtpmap:108 H264/90000\r\na=fmtp:108 profile-level-id=42E02A;packetization-mode=1\r\na=rtcp-fb:108 nack pli\r\na=rtpmap:109 rtx/90000\r\na=fmtp:109 apt=108\r\n" +
		"m=application 9 UDP/DTLS/SCTP webrtc-datachannel\r\na=mid:data\r\na=sctp-port:5000\r\n"
	offer := webrtc.SessionDescription{Type: webrtc.SDPTypeOffer, SDP: text}
	original, err := offer.Unmarshal()
	if err != nil {
		t.Fatal(err)
	}
	selected, err := selectedVideoOffer(offer, capability)
	if err != nil {
		t.Fatal(err)
	}
	parsed, err := selected.Unmarshal()
	if err != nil {
		t.Fatal(err)
	}
	if !reflect.DeepEqual(original.Attributes, parsed.Attributes) ||
		!reflect.DeepEqual(original.MediaDescriptions[0], parsed.MediaDescriptions[0]) ||
		!reflect.DeepEqual(original.MediaDescriptions[2], parsed.MediaDescriptions[2]) {
		t.Fatal("video selection changed session, audio or data channel attributes")
	}
	if len(original.MediaDescriptions[1].MediaName.Formats) != 3 ||
		strings.Contains(selected.SDP, "profile-level-id=42e01f") ||
		!strings.Contains(selected.SDP, "a=ice-pwd:synthetic-only-password") ||
		!strings.Contains(selected.SDP, "a=fingerprint:sha-256 AA:BB") ||
		!strings.Contains(selected.SDP, "a=extmap:7 "+playoutDelayURI) {
		t.Fatal("video selection mutated original offer or damaged transport/playout configuration")
	}
}
