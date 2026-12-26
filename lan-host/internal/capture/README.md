# Video encoding and negotiation

When `remote-input-capture.exe` is present alongside `remote-input-host.exe`,
AstraFerry uses a native Windows zero-copy GPU capture and encoding pipeline on
`WinSta0\Default`: DXGI Desktop Duplication → `ID3D11VideoProcessor` GPU
aspect-preserving BGRA-to-NV12 scaling → Windows Media Foundation H.264 MFT
bound to `IMFDXGIDeviceManager` (automatically supporting NVIDIA, AMD, and
Intel hardware encoders with software MFT fallback, and drawing the cursor via
`GetCursorInfo` + `IDXGISurface1::GetDC` so remote cursors remain visible even
when the privacy screen hides the physical cursor with `MagShowSystemCursor`).
On `WinSta0\Winlogon` secure desktop (`--prefer-gdi`), the native capturer uses
GDI-to-D3D11 capture into the same GPU scaling/encoding path.

`Config.Encoder` accepts `auto`, `software` and `vp8`. `Prepare` encodes two
synthetic frames at the configured size/rate with the actual native binary or
FFmpeg executable. Automatic mode prefers `native_mf_hw` (DXGI + D3D11 + MF
GPU zero-copy), then FFmpeg `h264_nvenc` / `h264_mf_hw`, then software H.264
(`native_mf_sw`, `libx264`, or FFmpeg `h264_mf_sw`), then VP8/`libvpx`. Video
H.264 streaming works even without `ffmpeg.exe` when `remote-input-capture.exe`
is present; FFmpeg remains available for VP8 compatibility and Opus audio.

Call `SelectForOffer` before creating the host's PeerConnection/answer, register
the returned `CodecCapability` in its MediaEngine, then call `AddTrack`. H.264
requires packetization mode 1 and a constrained-baseline profile/level that
actually accommodates the requested macroblocks, frame rate and bitrate.
720p60 needs level 3.2, 1080p60 level 4.2, 1440p60 / 1080p120 level 5.1, and
1440p120 level 5.2. A lower-level-only offer falls back to VP8 at those settings;
level asymmetry alone does not grant a higher receive level. A browser or Android
WebView advertises a higher level only after verifying smooth decode support via
`decodingInfo()`.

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
