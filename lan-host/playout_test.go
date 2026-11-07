package main

import (
	"bytes"
	"context"
	"net"
	"strconv"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/pion/interceptor"
	"github.com/pion/rtp"
	"github.com/pion/webrtc/v4"
	"github.com/pion/webrtc/v4/pkg/media"
)

func TestSelectedH264LevelSurvivesAnswer(t *testing.T) {
	capability := webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeH264, ClockRate: 90000,
		SDPFmtpLine: "level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=42e02a"}
	api, err := lowLatencyAPI(webrtc.SettingEngine{}, capability)
	if err != nil {
		t.Fatal(err)
	}
	sender, err := api.NewPeerConnection(webrtc.Configuration{})
	if err != nil {
		t.Fatal(err)
	}
	defer sender.Close()
	receiver, err := webrtc.NewPeerConnection(webrtc.Configuration{})
	if err != nil {
		t.Fatal(err)
	}
	defer receiver.Close()
	if _, err := receiver.AddTransceiverFromKind(webrtc.RTPCodecTypeVideo,
		webrtc.RTPTransceiverInit{Direction: webrtc.RTPTransceiverDirectionRecvonly}); err != nil {
		t.Fatal(err)
	}
	offer, err := receiver.CreateOffer(nil)
	if err != nil {
		t.Fatal(err)
	}
	offer.SDP = strings.ReplaceAll(offer.SDP, "profile-level-id=42e01f", "profile-level-id=42e02a")
	if err := sender.SetRemoteDescription(offer); err != nil {
		t.Fatal(err)
	}
	track, err := webrtc.NewTrackLocalStaticSample(capability, "desktop", "remote-input")
	if err != nil {
		t.Fatal(err)
	}
	if _, err := sender.AddTrack(track); err != nil {
		t.Fatal(err)
	}
	answer, err := sender.CreateAnswer(nil)
	if err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(answer.SDP, "profile-level-id=42e02a") || strings.Contains(answer.SDP, "profile-level-id=42e01f") {
		t.Fatalf("H264 level changed during negotiation: %s", answer.SDP)
	}
}

func TestPlayoutExtensionUsesNegotiatedVideoID(t *testing.T) {
	for _, test := range []struct {
		name, mime string
		id         int
		want       bool
	}{
		{"one byte ID", webrtc.MimeTypeVP8, 7, true},
		{"two byte ID", webrtc.MimeTypeVP8, 23, true},
		{"audio unchanged", webrtc.MimeTypeOpus, 7, false},
		{"zero ID", webrtc.MimeTypeVP8, 0, false},
		{"oversized ID", webrtc.MimeTypeVP8, 256, false},
		{"unnegotiated", webrtc.MimeTypeVP8, -1, false},
	} {
		t.Run(test.name, func(t *testing.T) {
			info := &interceptor.StreamInfo{MimeType: test.mime}
			if test.id >= 0 {
				info.RTPHeaderExtensions = []interceptor.RTPHeaderExtension{{URI: playoutDelayURI, ID: test.id}}
			}
			header := &rtp.Header{Version: 2, Timestamp: 90_000, SequenceNumber: 5}
			if err := header.SetExtension(3, []byte{0xAB}); err != nil {
				t.Fatal(err)
			}
			writer := (&playoutDelayInterceptor{}).BindLocalStream(info,
				interceptor.RTPWriterFunc(func(header *rtp.Header, payload []byte, _ interceptor.Attributes) (int, error) {
					wire, err := (&rtp.Packet{Header: *header, Payload: payload}).Marshal()
					if err != nil {
						t.Fatal(err)
					}
					var decoded rtp.Packet
					if err := decoded.Unmarshal(wire); err != nil {
						t.Fatal(err)
					}
					if !bytes.Equal(decoded.GetExtension(3), []byte{0xAB}) || !bytes.Equal(decoded.Payload, []byte{1, 2, 3}) {
						t.Fatal("playout extension damaged existing extension or RTP payload")
					}
					if test.want {
						raw := decoded.GetExtension(uint8(test.id))
						var delay rtp.PlayoutDelayExtension
						if err := delay.Unmarshal(raw); err != nil || delay.MinDelay != 0 || delay.MaxDelay != 0 {
							t.Fatalf("wrong negotiated playout hint: %v, %v", raw, err)
						}
					} else if len(decoded.GetExtensionIDs()) != 1 {
						t.Fatal("unnegotiated or non-video stream received a playout hint")
					}
					return len(payload), nil
				}))
			if _, err := writer.Write(header, []byte{1, 2, 3}, nil); err != nil {
				t.Fatal(err)
			}
		})
	}
}

// Exercise real SDP negotiation and encrypted loopback RTP with synthetic
// payloads. No screen capture, audio playback or Windows input is involved.
func TestPlayoutExtensionPeerNegotiation(t *testing.T) {
	for _, offered := range []bool{true, false} {
		t.Run(map[bool]string{true: "supported", false: "legacy-peer"}[offered], func(t *testing.T) {
			ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
			defer cancel()
			var settings webrtc.SettingEngine
			settings.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4})
			settings.SetIncludeLoopbackCandidate(true)
			settings.SetIPFilter(func(ip net.IP) bool { return ip.IsLoopback() })
			senderAPI, err := lowLatencyAPI(settings)
			if err != nil {
				t.Fatal(err)
			}
			sender, err := senderAPI.NewPeerConnection(webrtc.Configuration{})
			if err != nil {
				t.Fatal(err)
			}
			t.Cleanup(func() { _ = sender.Close() })
			receivingMedia := &webrtc.MediaEngine{}
			if err := receivingMedia.RegisterDefaultCodecs(); err != nil {
				t.Fatal(err)
			}
			if offered {
				if err := receivingMedia.RegisterHeaderExtension(webrtc.RTPHeaderExtensionCapability{URI: playoutDelayURI},
					webrtc.RTPCodecTypeVideo, webrtc.RTPTransceiverDirectionRecvonly); err != nil {
					t.Fatal(err)
				}
			}
			receiver, err := webrtc.NewAPI(webrtc.WithMediaEngine(receivingMedia),
				webrtc.WithSettingEngine(settings)).NewPeerConnection(webrtc.Configuration{})
			if err != nil {
				t.Fatal(err)
			}
			t.Cleanup(func() { _ = receiver.Close() })
			type received struct {
				kind   webrtc.RTPCodecType
				packet *rtp.Packet
			}
			packets := make(chan received, 4)
			receiver.OnTrack(func(track *webrtc.TrackRemote, _ *webrtc.RTPReceiver) {
				packet, _, err := track.ReadRTP()
				if err == nil {
					select {
					case packets <- received{track.Kind(), packet}:
					case <-ctx.Done():
					}
				}
			})
			var tracks []*webrtc.TrackLocalStaticSample
			for _, codec := range []webrtc.RTPCodecCapability{
				{MimeType: webrtc.MimeTypeVP8, ClockRate: 90_000},
				{MimeType: webrtc.MimeTypeOpus, ClockRate: 48_000, Channels: 2},
			} {
				track, err := webrtc.NewTrackLocalStaticSample(codec, codec.MimeType, "remote-input")
				if err != nil {
					t.Fatal(err)
				}
				rtpSender, err := sender.AddTrack(track)
				if err != nil {
					t.Fatal(err)
				}
				go func() {
					var buffer [1500]byte
					for {
						if _, _, err := rtpSender.Read(buffer[:]); err != nil {
							return
						}
					}
				}()
				tracks = append(tracks, track)
				if _, err := receiver.AddTransceiverFromKind(track.Kind(), webrtc.RTPTransceiverInit{
					Direction: webrtc.RTPTransceiverDirectionRecvonly,
				}); err != nil {
					t.Fatal(err)
				}
			}
			connected := make(chan struct{})
			var once sync.Once
			sender.OnConnectionStateChange(func(state webrtc.PeerConnectionState) {
				if state == webrtc.PeerConnectionStateConnected {
					once.Do(func() { close(connected) })
				}
			})
			setLocal := func(peer *webrtc.PeerConnection, description webrtc.SessionDescription, err error) webrtc.SessionDescription {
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
					t.Fatal("loopback candidate gathering timed out")
				}
				return *peer.LocalDescription()
			}
			offer, err := receiver.CreateOffer(nil)
			offer = setLocal(receiver, offer, err)
			if err := sender.SetRemoteDescription(offer); err != nil {
				t.Fatal(err)
			}
			answer, err := sender.CreateAnswer(nil)
			answer = setLocal(sender, answer, err)
			extensionID := playoutTestExtensionID(offer.SDP)
			if offered != (extensionID > 0) || playoutTestExtensionID(answer.SDP) != extensionID {
				t.Fatal("answer did not preserve the offered extension ID or added an unoffered extension")
			}
			if !strings.Contains(answer.SDP, "VP8/90000") || !strings.Contains(answer.SDP, "opus/48000/2") ||
				!strings.Contains(answer.SDP, "nack pli") {
				t.Fatal("default video/audio codecs or feedback were lost")
			}
			if err := receiver.SetRemoteDescription(answer); err != nil {
				t.Fatal(err)
			}
			select {
			case <-connected:
			case <-ctx.Done():
				t.Fatal("loopback connection timed out")
			}
			for _, track := range tracks {
				if err := track.WriteSample(media.Sample{Data: []byte{0xF8, 0xFF, 0xFE}, Duration: 20 * time.Millisecond}); err != nil {
					t.Fatal(err)
				}
			}
			seen := make(map[webrtc.RTPCodecType]bool)
			for len(seen) < 2 {
				select {
				case got := <-packets:
					seen[got.kind] = true
					if got.kind == webrtc.RTPCodecTypeVideo && offered {
						var delay rtp.PlayoutDelayExtension
						if err := delay.Unmarshal(got.packet.GetExtension(uint8(extensionID))); err != nil ||
							delay.MinDelay != 0 || delay.MaxDelay != 0 {
							t.Fatalf("negotiated video packet lacks immediate playout: %v", err)
						}
					} else if offered && got.packet.GetExtension(uint8(extensionID)) != nil {
						t.Fatal("video-only playout extension leaked into audio")
					}
				case <-ctx.Done():
					t.Fatal("did not receive both synthetic audio and video RTP packets")
				}
			}
		})
	}
}

func playoutTestExtensionID(sdp string) int {
	for _, line := range strings.Split(sdp, "\n") {
		fields := strings.Fields(line)
		if len(fields) == 2 && fields[1] == playoutDelayURI && strings.HasPrefix(fields[0], "a=extmap:") {
			id, _ := strconv.Atoi(strings.Split(strings.TrimPrefix(fields[0], "a=extmap:"), "/")[0])
			return id
		}
	}
	return 0
}
