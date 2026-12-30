# Code signing policy

**Current status** — SignPath Foundation did not approve AstraFerry’s application. The 1.6.0 Windows preview, public 1.5.2 Windows build and earlier releases are unsigned. No Foundation approval, sponsorship or certificate is claimed. Check the individual release notes before trusting a download.

星渡本次 SignPath Foundation 申请未获批准。1.6.0 本地预览、1.5.2 发行版及更早版本的自研 Windows 程序没有公信签名。第三方驱动的签名只证明该驱动的来源。Android 正式版 APK 使用独立的发布证书，预览版使用调试证书。

## People and review

| Responsibility | Maintainer |
| --- | --- |
| Author and committer | [@with-my-99-blood](https://github.com/with-my-99-blood) |
| Reviewer of outside contributions | [@with-my-99-blood](https://github.com/with-my-99-blood) |
| Release and signing approver | [@with-my-99-blood](https://github.com/with-my-99-blood) |

This is a single-maintainer project. All changes proposed by non-committers require review before merge, including build scripts, workflows and dependency updates. Project members must use MFA on GitHub and SignPath before signing. These are requirements, not a claim of completed enrollment. Do not sign until the project and signing roles are approved.

## Windows releases

1. Review the exact main commit, its CI results, changes since the preceding release and the origin and licenses of all bundled files. The [source repository](https://github.com/with-my-99-blood/AstraFerry) is the authoritative input.
2. The [manual workflow](https://github.com/with-my-99-blood/AstraFerry/blob/main/.github/workflows/windows-signing.yml) builds seven programs from source. Only those named programs and, separately, the setup executable may be submitted. Both requests require manual approval in SignPath for the same commit and version. Reject unexplained changes, missing review or an unverified build origin.
3. Verify the returned publisher, timestamp and product metadata. Generate the installer manifest from the final runtime files and pinned FFmpeg. Build and sign setup last. Check the embedded manifest again against the package. Publishing is separate from signing.
4. Do not sign upstream programs, drivers, libraries or scripts with the project's signing policy. See [Third-party notices](THIRD_PARTY_NOTICES.md). Neither the Android key nor the optional local UIAccess certificate is used for public Windows signing.

**Required credit for future Foundation-signed releases only** — “Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).” This text applies only after approval and successful signature verification.

## Verification and incident reports

Download from [GitHub Releases](https://github.com/with-my-99-blood/AstraFerry/releases). Compare the ZIP hash with the published checksum. A checksum alone does not authenticate the publisher. For a release marked signed, extract into a new directory and run this in PowerShell from that directory.

```powershell
Get-ChildItem -File remote-input*.exe | Get-AuthenticodeSignature |
    Select-Object Path,Status,@{Name='Publisher';Expression={$_.SignerCertificate.Subject}}
```

Expect eight valid signatures and the publisher announced for that release. Stop if files are missing or the results disagree. Report suspected misuse privately through [security reporting](https://github.com/with-my-99-blood/AstraFerry/security) and, for Foundation signatures, [SignPath Foundation](https://signpath.org/terms). The maintainer will suspend affected releases, investigate and cooperate with the Foundation on remediation.

## Privacy policy

See [Privacy policy and removal instructions / 隐私政策与卸载说明](PRIVACY.md) before enabling networking, remote input or system services.
