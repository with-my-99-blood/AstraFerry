# Windows system audio capture

On Windows build 20348 or later, the default source is the virtual process
loopback device (`VAD\Process_Loopback`). It captures the system process mix
independently of playback endpoint mute, rather than capturing an endpoint whose
driver may return silence when the speakers are muted.

The API excludes one silent helper process and its tree. It does **not** exclude
the host process, because that would also exclude games launched by the host.
The helper has no descendants and ends when its parent closes stdin. The host
must dispatch `RunLoopbackAnchor()` before its normal argument parser.

`Config.Prepare` sets `Independent`. `RequireIndependent` rejects older Windows,
an explicit `DeviceID`, and synthetic test audio rather than accepting a source
that might lose the phone audio when the speakers are muted. When independent
activation fails at runtime there is no silent endpoint fallback. An explicit
device or an older Windows without this requirement can still use the original
endpoint loopback path.

The COM activation callback aggregates a free-threaded marshaler and exposes
`IAgileObject`. Native object/parameter memory remains alive through cancellation
and late completion until Windows releases its final reference. Capture runs on
a locked MTA thread; raw stereo PCM is encoded into 20 ms Opus packets.

The Opus track uses stream ID/CNAME `remote-audio`, while video uses
`remote-input`. Together with separate browser audio/video playback elements,
this prevents audio jitter buffering or playback devices from adding delay to
the interactive game picture. It intentionally prioritizes video response over
strict lip synchronization.

Tests normally use synthetic or fake data. `REMOTE_INPUT_READONLY_AUDIO_TEST=1`
enables native capture tests that discard all audio. With
`REMOTE_TEST_FFMPEG=<path>`, the native test also checks live PCM-to-Opus pacing.

`REMOTE_INPUT_MUTED_AUDIO_TEST=1` is a separate, explicitly authorized proof test:
it saves mute state, mutes the speakers, plays a quiet known 1200 Hz tone while
muted, compares capture routes, stops the tone, and restores the saved mute
setting. It stores no recordings and logs only tone amplitude. On the development
machine the old endpoint source returned zero tone amplitude while the process
source retained approximately 0.0196, reproducing the reported bug and verifying
the independent source.

Official references:

- [Application loopback sample](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)
- [Process inclusion/exclusion modes](https://learn.microsoft.com/en-us/windows/win32/api/audioclientactivationparams/ne-audioclientactivationparams-process_loopback_mode)
- [ActivateAudioInterfaceAsync lifetime and apartment rules](https://learn.microsoft.com/en-us/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-activateaudiointerfaceasync)
- [Completion handler agility requirement](https://learn.microsoft.com/en-us/windows/win32/api/mmdeviceapi/nn-mmdeviceapi-iactivateaudiointerfacecompletionhandler)
