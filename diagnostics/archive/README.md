# Archived R&D Diagnostic Probes

This directory holds historical, one-off Windows capability probes retained for reference.
Active regression and service-protection tests remain directly in `diagnostics/`:

- `Test-ServiceProtection.ps1` (+ `VerifyServicePayload.cs`) — CI service payload & ACL rollback verification
- `Test-LauncherCompatibility.ps1` — launcher vs. installed service runtime compatibility check
- `Test-ServiceRuntimeLive.ps1` — live `RemoteInputHostService` runtime and JobObject crash-cleanup verification

Archived probes:
- `Test-WindowsSignIn.ps1` / `LocalVerification.cs` — early Windows Hello / WinRT companion capability check (see `docs/archive/native-sign-in.md`)
- `Test-WinlogonSystem.ps1` / `WinlogonProbe.cs` — initial `WinSta0\Winlogon` `LocalSystem` capture & input feasibility probe
- `Test-CurtainWinlogon.ps1` / `CurtainWinlogonProbe.cs` — `ZBID_UIACCESS` + `WDA_EXCLUDEFROMCAPTURE` + `MagShowSystemCursor` dual-desktop curtain validation probe
