# Video encoding and negotiation

Capture still uses Windows GDI desktop capture so the existing privacy-screen
exclusion checks remain valid. This change accelerates encoding, not desktop
capture: no claim of zero-copy GPU capture is made.

`Config.Encoder` accepts `auto`, `software` and `vp8`. `Prepare` encodes two
synthetic frames at the configured size/rate with the actual FFmpeg executable.
It verifies the output rather than trusting FFmpeg's compiled encoder list.
Automatic mode prefers NVIDIA H.264 NVENC, then Windows Media Foundation
hardware H.264 (`h264_mf`, covering AMD/Intel/NVIDIA GPUs without GPL
dependencies), then software H.264 (`libx264` or Media Foundation software
`h264_mf`), then VP8/`libvpx`. Software mode skips hardware encoders. VP8
remains available for older receivers and the compatibility profile.

Call `SelectForOffer` before creating the host's PeerConnection/answer, register
the returned `CodecCapability` in its MediaEngine, then call `AddTrack`. H.264
requires packetization mode 1 and a constrained-baseline profile/level that
actually accommodates the requested macroblocks, frame rate and bitrate.
720p60 needs level 3.2 and 1080p60 level 4.2. A level-3.1-only offer falls back
to VP8 at those settings; level asymmetry alone does not grant a higher receive
level. A browser may advertise a higher level after verifying decode support.

NVENC uses p3/ultra-low-latency, no B frames, no rate-control lookahead and zero
reordering delay. Software x264 uses ultrafast/zerolatency. SPS/PPS are repeated
at keyframes, GOP is one second, and encoding remains 8-bit 4:2:0 constrained
baseline. Runtime NVENC failure may retry with already verified x264 on the same
H.264 track/profile. There is no codec change inside an active session.

The Annex-B parser bounds both NAL units and access units to 4 MiB and groups
AUD/SPS/PPS/SEI/slices into complete frames. Flushing at the following AUD adds
one frame-boundary lookahead, without a frame queue. Annex-B lacks source PTS,
so H.264's RTP clock follows real delivery elapsed time, including stalls and
restart gaps; burst frames do not advance a nominal frame clock into the future.
VP8 keeps its original IVF source timestamps. Both use stream ID `remote-input`,
separate from audio's `remote-audio`, preserving independent game-video playout.

With `REMOTE_TEST_FFMPEG` enabled, tests exercise real software/NVENC encoding,
SPS/PPS/IDR and level verification, sustained synthetic 60 FPS, packet framing,
receiver limit fallback and actual Pion H.264 pause/resume timing. Native GDI
clock-window tests remain opt-in and never capture the user's desktop.

Primary references:

- [NVIDIA FFmpeg encoding and low-latency guidance](https://docs.nvidia.com/video-technologies/video-codec-sdk/13.0/ffmpeg-with-nvidia-gpu/index.html)
- [FFmpeg NVENC options and encoder behavior](https://github.com/FFmpeg/FFmpeg/blob/n9.0.2/libavcodec/nvenc_h264.c)
- [FFmpeg x264 options](https://github.com/FFmpeg/FFmpeg/blob/n9.0.2/libavcodec/libx264.c)
- [RFC 6184 SDP profile, level and receiver capability rules](https://www.rfc-editor.org/rfc/rfc6184.html#section-8.2.2)
