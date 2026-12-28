# RevoScope for Android

Shows and controls [RevoScope](../README.md) from a phone on the same home network. What it does and how it's protected is described there, under **Phone app**.

Kotlin, no Compose, one dependency: Google's code scanner, which reads the QR code. To build it, open this folder in Android Studio, or run `gradle assembleRelease` with Gradle 9.9 or newer, JDK 17 and the Android SDK (platform 36).

| File | What's in it |
|---|---|
| `Pc.kt` | Pairing, the encrypted connection, finding the PC again |
| `Changes.kt` | Changes to the PC, signed after a fingerprint check |
| `Unlock.kt` | Unlock PC: the key behind the fingerprint, and its page |
| `Updates.kt` | Looks for a newer version of this app |
| `AlertService.kt` | Alerts while the app is closed |
| `Snap.kt` | Sensor readings and which ones the Live page shows |
| `MainActivity.kt`, `TestsPage.kt`, `Pages.kt`, `Actions.kt` | The screens |

The other end is `RevoScope.Link.exe`. The protocol is described at the top of [`src/Link.cs`](../src/Link.cs).
