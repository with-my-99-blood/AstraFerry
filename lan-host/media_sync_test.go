package main

import (
	"strings"
	"testing"

	"github.com/pion/webrtc/v4"
	"remoteinput/lan-host/internal/audio"
	"remoteinput/lan-host/internal/capture"
)

func TestInteractiveVideoDoesNotShareAudioSyncGroup(t *testing.T) {
	api, err := lowLatencyAPI(webrtc.SettingEngine{})
	if err != nil {
		t.Fatal(err)
	}
	peer, err := api.NewPeerConnection(webrtc.Configuration{})
	if err != nil {
		t.Fatal(err)
	}
	defer peer.Close()
	// Add the production tracks without starting capture or any device.
	if _, err := capture.AddTrack(peer, capture.Config{FPS: 30, Width: 1280, BitrateKbps: 1800, TestPattern: true}); err != nil {
		t.Fatal(err)
	}
	if _, err := (audio.Config{TestPattern: true}).AddTrack(peer); err != nil {
		t.Fatal(err)
	}
	offer, err := peer.CreateOffer(nil)
	if err != nil {
		t.Fatal(err)
	}
	parsed, err := offer.Unmarshal()
	if err != nil {
		t.Fatal(err)
	}
	groups := make(map[string]string)
	for _, section := range parsed.MediaDescriptions {
		kind := section.MediaName.Media
		if kind != "audio" && kind != "video" {
			continue
		}
		for _, attribute := range section.Attributes {
			if attribute.Key == "ssrc" {
				if _, cname, found := strings.Cut(attribute.Value, " cname:"); found {
					groups[kind] = cname
				}
			}
		}
		stream, found := section.Attribute("msid")
		if !found || !strings.HasPrefix(stream, groups[kind]+" ") {
			t.Fatalf("%s has mismatched stream identity and CNAME", kind)
		}
	}
	if groups["audio"] == "" || groups["video"] == "" || groups["audio"] == groups["video"] {
		t.Fatalf("audio can force video synchronization again: %+v", groups)
	}
}
