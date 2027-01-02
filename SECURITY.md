# Security Policy

## Supported versions

Only the latest public release of RevoScope™ (PC app and Android app) receives security fixes. Older versions aren't patched.

## Reporting a vulnerability

Please don't report security issues in public GitHub issues or public Discord channels.

- **Preferred:** submit a private report through [GitHub Security Advisories](https://github.com/ItsJustRevo/revoscope/security/advisories/new).
- **Alternative:** contact **ItsJustRevo** directly on [Discord](https://discord.gg/P2dc452cVe) and ask where to send details privately.

Include the RevoScope version, what component is affected (PC app, service, phone link, Unlock PC, Android app, or setup), and clear steps to reproduce.

## Verifying releases and antivirus warnings

- **GitHub build attestation:** every Windows release after 1.32.0 is built by [GitHub Actions](https://github.com/ItsJustRevo/revoscope/blob/main/.github/workflows/build.yml) directly from this repository. You can verify a downloaded setup file against its published SHA-256 on the [Releases](https://github.com/ItsJustRevo/revoscope/releases) page or check its signed build record with [GitHub CLI](https://cli.github.com):

  ```powershell
  gh attestation verify RevoScope-Setup-<version>.exe --repo ItsJustRevo/revoscope
  ```

- **Android APK signing:** official phone releases are signed with RevoScope's release key (certificate SHA-256: `8fbdab96760660147a7865d84d498ae1e11a7f5fe2a9e45d8ba8a558ab84c9e7`). Android refuses updates signed with any other key.
- **Signed Windows installer:** from 1.48.7 on, the Windows setup file and RevoScope's programs are code-signed with Microsoft Artifact Signing. Windows SmartScreen or antivirus heuristics may still warn on a new file. You can verify the attestation above or build the setup file yourself from source with `Get-Dependencies.ps1` and `Build.ps1`.
- **Third-party binaries:** `PawnIO_setup.exe`, `PresentMon.exe`, and `LibreHardwareMonitorLib` are downloaded unmodified from their official upstream releases, verified by SHA-256 in `Get-Dependencies.ps1`, and Authenticode-checked for `PawnIO_setup.exe` and `PresentMon.exe` in `Build.ps1`.

## Security design and privacy

Full details live in [README.md](https://github.com/ItsJustRevo/revoscope/blob/main/README.md):

- **Privilege separation ([How it works](https://github.com/ItsJustRevo/revoscope/blob/main/README.md#how-it-works)):** the main window runs without administrator rights. Sensor polling runs in a read-only local service (no network access, no fan/voltage/clock control). Admin actions spawn a short-lived elevated helper with a UAC prompt for a fixed list of jobs.
- **Local-only phone access ([Phone app](https://github.com/ItsJustRevo/revoscope/blob/main/README.md#phone-app)):** off by default, restricted to private/local-subnet networks, encrypted over TLS pinned to the QR code's certificate fingerprint, with hardware-backed per-use biometric/PIN signatures required for system changes.
- **Unlock PC ([Unlock PC](https://github.com/ItsJustRevo/revoscope/blob/main/README.md#unlock-pc)):** opt-in only. The Windows password stays on the PC encrypted for the phone's KeyStore key, is re-encrypted with a fresh random key after each unlock, and never leaves the PC. The lock-screen credential provider refuses UAC elevation prompts and verifies the named-pipe server PID belongs to the `RevoScopeLink` service.
- **Zero telemetry ([Privacy](https://github.com/ItsJustRevo/revoscope/blob/main/README.md#privacy)):** no accounts, ads, analytics, or crash uploads. The only automatic internet request is checking GitHub Releases for updates, which can be turned off.
- **Code signing ([Code signing policy](https://github.com/ItsJustRevo/revoscope/blob/main/README.md#code-signing-policy)):** roadmap and release approval process.
