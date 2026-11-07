package main

import (
	"errors"
	"fmt"
	"maps"
	"strconv"
	"strings"

	"github.com/pion/webrtc/v4"
)

// selectedVideoOffer narrows only the offered video formats before Pion stores
// its negotiated MediaEngine codecs. RTPSender.Send builds its Bind context
// from that engine, not the transceiver preferences. Filtering the answer alone
// therefore cannot prevent an earlier equivalent H.264 profile at a lower level
// from becoming the actual on-wire payload type.
func selectedVideoOffer(offer webrtc.SessionDescription, capability webrtc.RTPCodecCapability) (webrtc.SessionDescription, error) {
	wanted, valid := videoFormatParameters(capability.SDPFmtpLine)
	if !valid {
		return webrtc.SessionDescription{}, errors.New("invalid selected video parameters")
	}
	// Parse a fresh value: Unmarshal caches its result inside the description.
	fresh := webrtc.SessionDescription{Type: offer.Type, SDP: offer.SDP}
	parsed, err := fresh.Unmarshal()
	if err != nil {
		return webrtc.SessionDescription{}, fmt.Errorf("parse selected video offer: %w", err)
	}
	foundVideo := false
	for _, section := range parsed.MediaDescriptions {
		if section.MediaName.Media != "video" || section.MediaName.Port.Value == 0 {
			continue
		}
		foundVideo = true
		formats, codecs := make(map[string]string), make(map[string]string)
		for _, attribute := range section.Attributes {
			payload, value, found := strings.Cut(attribute.Value, " ")
			if !found {
				continue
			}
			if attribute.Key == "fmtp" {
				formats[payload] = value
			} else if attribute.Key == "rtpmap" {
				codecs[payload] = strings.ToLower(strings.TrimSpace(value))
			}
		}
		identity := strings.TrimPrefix(strings.ToLower(capability.MimeType), "video/") + "/" + strconv.Itoa(int(capability.ClockRate))
		selected := ""
		for _, payload := range section.MediaName.Formats {
			parameters, valid := videoFormatParameters(formats[payload])
			if payload != "0" && codecs[payload] == identity && valid && (len(wanted) == 0 || maps.Equal(wanted, parameters)) {
				selected = payload
				break
			}
		}
		if selected == "" {
			return webrtc.SessionDescription{}, errors.New("selected video codec is not present in the offer")
		}
		keep := map[string]bool{selected: true}
		ordered := []string{selected}
		for _, payload := range section.MediaName.Formats {
			parameters, valid := videoFormatParameters(formats[payload])
			if codecs[payload] == "rtx/"+strconv.Itoa(int(capability.ClockRate)) && valid && parameters["apt"] == selected {
				keep[payload] = true
				ordered = append(ordered, payload)
			}
		}
		section.MediaName.Formats = ordered
		attributes := section.Attributes[:0]
		for _, attribute := range section.Attributes {
			switch attribute.Key {
			case "rtpmap", "fmtp", "rtcp-fb", "imageattr", "framesize":
				payload, _, _ := strings.Cut(attribute.Value, " ")
				if payload != "*" && !keep[payload] {
					continue
				}
			}
			attributes = append(attributes, attribute)
		}
		section.Attributes = attributes
	}
	if !foundVideo {
		return webrtc.SessionDescription{}, errors.New("selected video offer has no active video section")
	}
	encoded, err := parsed.Marshal()
	if err != nil {
		return webrtc.SessionDescription{}, fmt.Errorf("encode selected video offer: %w", err)
	}
	return webrtc.SessionDescription{Type: offer.Type, SDP: string(encoded)}, nil
}

// Call after SetRemoteDescription and before AddTrack. Pion intentionally
// ignores H.264 level when matching profiles. Restrict the video transceiver to
// the exact selected format and payload identity, so a lower level appearing
// earlier in an offer cannot become the actual RTP payload binding.
func preferSelectedVideoCodec(peer *webrtc.PeerConnection, capability webrtc.RTPCodecCapability) error {
	if peer == nil {
		return errors.New("missing peer for video codec selection")
	}
	wanted, valid := videoFormatParameters(capability.SDPFmtpLine)
	if !valid || (strings.EqualFold(capability.MimeType, webrtc.MimeTypeH264) && wanted["profile-level-id"] == "") {
		return errors.New("invalid selected video format")
	}
	for _, transceiver := range peer.GetTransceivers() {
		if transceiver.Kind() != webrtc.RTPCodecTypeVideo {
			continue
		}
		var codecs []webrtc.RTPCodecParameters
		if receiver := transceiver.Receiver(); receiver != nil {
			codecs = receiver.GetParameters().Codecs
		} else if sender := transceiver.Sender(); sender != nil {
			codecs = sender.GetParameters().Codecs
		}
		var selected *webrtc.RTPCodecParameters
		for _, codec := range codecs {
			if !strings.EqualFold(codec.MimeType, capability.MimeType) || codec.ClockRate != capability.ClockRate ||
				codec.Channels != capability.Channels || codec.PayloadType == 0 {
				continue
			}
			parameters, valid := videoFormatParameters(codec.SDPFmtpLine)
			if !valid || (len(wanted) != 0 && !maps.Equal(wanted, parameters)) {
				continue
			}
			value := codec
			selected = &value
			break
		}
		if selected == nil {
			return errors.New("selected video format has no exact negotiated RTP payload")
		}
		preferences := []webrtc.RTPCodecParameters{*selected}
		payload := strconv.Itoa(int(selected.PayloadType))
		for _, codec := range codecs {
			if strings.EqualFold(codec.MimeType, webrtc.MimeTypeRTX) {
				parameters, valid := videoFormatParameters(codec.SDPFmtpLine)
				if valid && parameters["apt"] == payload {
					preferences = append(preferences, codec)
				}
			}
		}
		if err := transceiver.SetCodecPreferences(preferences); err != nil {
			return fmt.Errorf("preserve selected video payload: %w", err)
		}
		return nil // The host accepts at most one offered video section.
	}
	return errors.New("video codec selection requires a negotiated video transceiver")
}

func videoFormatParameters(line string) (map[string]string, bool) {
	parameters := make(map[string]string)
	for _, raw := range strings.Split(line, ";") {
		part := strings.TrimSpace(raw)
		if part == "" {
			continue
		}
		key, value, found := strings.Cut(part, "=")
		key, value = strings.ToLower(strings.TrimSpace(key)), strings.TrimSpace(value)
		if !found || key == "" || value == "" {
			return nil, false
		}
		if key == "profile-level-id" {
			value = strings.ToLower(value)
		}
		if previous, duplicate := parameters[key]; duplicate && previous != value {
			return nil, false
		}
		parameters[key] = value
	}
	return parameters, true
}
