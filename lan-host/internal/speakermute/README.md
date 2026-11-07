# Session speaker mute

`New()` is inactive and opens no audio endpoint. Enable with `SetMuted(true)`;
`SetMuted(false)` and `Close()` restore mute changes made by this controller.
`Close()` must run before the host finishes normal session cleanup.

The package controls the Windows default **console playback endpoint**. It does
not change the output route, volume level, other endpoints, or application
session volumes. An endpoint already muted before activation stays muted. A
failed initial mute does not schedule an unexpected later activation.

`State` and `Changes()` report `Enabled` (the session option), `Muted` (managed
mute active or restoration pending), and `Error`. An off request that cannot
restore the endpoint reports `Muted=true` with an error so the UI can offer a
retry. The controller checks for default endpoint changes every 500 ms, restoring
the previous endpoint before taking ownership of the next. Removed devices are
kept for restoration retries while the controller is alive. A local unmute
observed by polling disables this option; changes entirely between polls cannot
be detected. An unmute/mute race that returns COM `S_FALSE` is not owned.

All COM activation, reads, writes, and releases run on a dedicated locked MTA
thread. Normal close retries restoration three times. A forcibly terminated
process, unavailable device, or stalled audio service can prevent restoration;
this package does not provide a separate crash-recovery process or a hard COM
call deadline.

Endpoint loopback is not sufficient to preserve phone sound: on the development
machine it became silent when the endpoint was muted. The host now requires
live independent process-mix capture whenever audio and speaker mute are used
together; see [audio capture](../audio/README.md). Exclusive-mode output can
bypass a software endpoint mute on hardware without a hardware mute control.

References:

- [IAudioEndpointVolume::SetMute](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nf-endpointvolume-iaudioendpointvolume-setmute)
- [IAudioEndpointVolume and exclusive-mode limitations](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolume)
- [WASAPI loopback stream options and the default pre-volume tap](https://learn.microsoft.com/en-us/windows/win32/api/audioclient/ne-audioclient-audclnt_streamoptions)
- [Hardware loopback tap points](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/ksproperty-audioloopback)
- [COM initialization and background thread apartments](https://learn.microsoft.com/en-us/windows/win32/learnwin32/initializing-the-com-library)

Unit tests use fake audio devices and never change system mute. The native smoke
test is read-only and opt-in via `REMOTE_INPUT_READONLY_AUDIO_TEST=1`; it opens
the current endpoint and queries `GetMute` without calling `SetMute`.
