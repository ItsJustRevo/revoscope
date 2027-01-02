# RevoScope™

<img src="docs/icon.png" width="96" align="right" alt="RevoScope icon">

**A free PC monitor and toolbox for Windows gamers, with an Android app.** See your temperatures, fans, power, clocks and FPS, find out why a game stuttered, and fix the Windows settings that slow you down.

It never changes fan speeds, voltages or clocks. It changes Windows only when you click something, or through a rule you set up yourself. No ads, no account, no tracking.

**[Website](https://itsjustrevo.github.io/revoscope/)** | **[Download](../../releases)** | **[Watch the complete walkthrough](https://youtu.be/4kvnKW7lPNA)** | **[Discord](https://discord.gg/P2dc452cVe)** | **[Support it on Ko-fi](https://ko-fi.com/itsjustrevo)**

![RevoScope dashboard, Inside the Chip style](docs/live-inside-the-chip.jpg)

**Beta.** Tested so far on a Ryzen 9 9950X3D with a Radeon RX 7900 XTX, a Ryzen 7 9800X3D with a Radeon RX 9070 XT, and a Core i7-14700K with a GeForce RTX 4070 Ti. Intel graphics cards haven't been tried. Tell us how it runs on yours, on [Discord](https://discord.gg/P2dc452cVe) or in [Issues](../../issues).

## See it in action

[![RevoScope video on YouTube](docs/video.jpg)](https://youtu.be/WLxjtYlJ5to)

**[Watch the complete v1.46.0 walkthrough](https://youtu.be/4kvnKW7lPNA)** (9:15) | [96-second overview](https://youtu.be/3lrdanKzeDk)

**New:** [control your monitors and mouse in one app](https://youtu.be/ClHYrcNh_QA) (47 seconds) | [control your PC's sound from your phone](https://youtu.be/RSr8rl-IEAk) (35 seconds)

## What it does

### Watch your PC

- **Dashboard** in six styles, each with six color schemes. You can mix the picture, the colors and the background
- **Sensors** with current, lowest, highest and average values, and smooth graphs
- **CPU** overall, per core and per thread, with the apps that use each core, grouped by CCD (AMD) or by P-cores and E-cores (Intel)
- **GPU** usage, power, temperatures, clocks, fan, voltage and video memory — discrete and integrated GPUs side by side (also on the phone app)
- **Storage:** physical drive health, SMART wear/life, temperatures, power-on time, data written, proportional partition map and mounted volumes (also on the phone app)
- **Wireless batteries:** how full your mouse, headset or keyboard is, without the maker's app. For Razer, Logitech, SteelSeries, Corsair, HyperX, Audeze, JBL Quantum, Rapoo, LAMZU, WLmouse, Glorious, Pulsar, ASUS ROG, ZOWIE, VAXEE, Finalmouse, Endgame Gear, Hitscan, G-Wolves, ATK/VXE/Kysona/Attack Shark/Redragon, and Bluetooth. Not every model is tested yet, so [tell us](https://discord.gg/P2dc452cVe) if yours is missing. Your phone's battery shows up there too while the phone app is connected
- **Sound:** pick your output and microphone, their volume and quality, and the volume of each program. A hotkey can switch between two outputs
- **Display:** drag-to-rearrange layout, resolution, refresh rate, HDR, scale, brightness, color profiles and the driver of each monitor. A picture that doesn't work goes back after 15 seconds
- **Mouse:** DPI, DPI button steps and polling rate without the maker's app, for ~35 Razer mice and Logitech G (HID++ 2.0) mice. Windows' pointer settings for every mouse
- **Alerts** when something overheats, a wireless battery runs low, a fan or pump stops, or a program is stuck while you are away
- **[Phone app](#phone-app)** for Android, on your home network only

| Event Horizon | Night City |
|---|---|
| ![Event Horizon](docs/live-event-horizon.jpg) | ![Night City](docs/live-night-city.jpg) |
| **Reactor** | **Retro Terminal** |
| ![Reactor](docs/live-reactor.jpg) | ![Retro Terminal](docs/live-retro-terminal.jpg) |
| **Instrument Cluster** | **CPU page** |
| ![Instrument Cluster](docs/live-instrument-cluster.jpg) | ![CPU page with every core and thread](docs/cpu.png) |

![Sensors page](docs/sensors.png)

| Display | Mouse |
|---|---|
| ![Display page with a map of the monitors](docs/display.png) | ![Mouse page with DPI, button steps and polling rate](docs/mouse.png) |

### Play

<img src="docs/overlay.png" align="right" alt="In-game overlay with FPS, temperatures and a frame time graph">

- **In-game overlay** you can move and resize, showing only what you pick: FPS, 1% low, frame times, response time, temperatures, power, clocks and more
- **Session reports** after each game, with a graph of every frame and the cores the game ran on
- **Why Did It Stutter?** The report says what held up the worst frames: another program, a slow driver, the drive, the graphics card or the game itself. If nothing explains it, it says so
- **Captures** of a single match with a hotkey, exported as CSV, and side-by-side comparison
- **Test a Change**: capture a few runs before and after, and see whether a tweak really helped or the difference is just noise
- **Game Profiles**: power plan, HDR, overlay, mouse DPI and paused background apps per game. They switch on when it starts and go back when it closes. RevoScope tells you when another app, such as Razer Synapse, changes your mouse settings
- **FPS Limit** per game through RivaTuner Statistics Server (RTSS), a separate free app that you install yourself in Program Files. RTSS works inside the game, which some anti-cheats restrict. With a Radeon card, Cool and Quiet limits every game in AMD's driver instead, which saves heat but adds more delay
- **Finds out why the FPS is missing**: when Radeon Software's own recording is full, no program can count frames. RevoScope tells you, and **Fix FPS Blocked by Radeon** stops that recording when you click it

<br clear="right">

![Session report that explains the stutters](docs/stutter-report.png)

### Tune

- **PC Checkup** finds speed your PC is losing, such as slow memory settings, Resizable BAR off or a screen below its fastest refresh rate. It only looks and changes nothing
- **Graphics & Power:** Game Mode, power plans, GPU scheduling, per-app GPU preferences, Resizable BAR (SAM) status and Windows' other gaming settings in one place
- **Stability Test** works one core at a time at its highest clock, to find an unstable Curve Optimizer value, undervolt or overclock
- **Benchmark** for the processor, memory, drive and graphics card
- **Move to Cores**: choose which cores an app may use, and have it remembered
- **Core Rules**: give every game the V-Cache cores or P-cores and keep background apps on the others, always or only while you play. Windows' own programs and anti-cheats are never touched, and you can list games to leave alone. Placing games is at your own risk
- **Core Walls**: open an app, like Steam, so that it and everything it opens stay on the cores you pick, without RevoScope touching the games. At your own risk
- **[Revo's Way](docs/revos-way.md)**: a step-by-step guide to setting up your cores for games, for Ryzen chips with two CCDs and Intel chips with P-cores and E-cores

![PC Checkup](docs/pc-checkup.png)

### Look after Windows

- **Processes, Services, Startup Apps and Installed Apps**, so you rarely need Task Manager
- **App updates** through winget, one at a time or all at once, only when you ask
- **Drivers**: what you have, how old it is and what isn't working, with links to the makers. It installs nothing
- **Crash History**: blue screens, driver resets and app crashes in plain language, next to the temperatures just before
- **Leftover finder** after you uninstall an app. It moves folders to the Recycle Bin and saves registry keys first
- **Stale Entries**: startup entries, tasks, shortcuts and app entries that point to something that's gone, old drivers and devices that are no longer connected. Everything but the devices can be undone
- **Disk Cleanup** and **Repair**: SFC, DISM, Windows Update reset and network fixes
- **Undo Changes**: a list of everything you changed with RevoScope, and the way back

### Check your network

- **Network Speed** with live traffic and a speed test that also shows how your ping holds up under load
- **Network Health** check of the router, internet, DNS, cable or Wi-Fi, in plain language
- **Connections**: which programs are connected, and to where

### Keep it current

- **Updates** from GitHub with one click, checked against the published SHA-256. Nothing installs by itself
- **System** page you can copy, without serial numbers or network addresses

## Install

Download the setup file from [Releases](../../releases). You need 64-bit Windows 10 or 11 and nothing else.

The setup file is code-signed from 1.48.7 on. Windows SmartScreen may still warn while a new file builds up reputation. Compare the file's SHA-256 with the one on the release page, or build it yourself. See the [code signing policy](#code-signing-policy).

## Read this first if you play online games

CPU temperatures and motherboard fans can't be read without a kernel driver. Setup offers to install [PawnIO](https://pawnio.eu/) for that.

- **FACEIT blocks PawnIO.** Untick the driver during setup if you play there.
- No other anti-cheat has published a position on PawnIO or reviewed this app. Use it at your own risk.
- The app doesn't inject into games, hook them, or open a handle to them, unless you end one yourself on the Processes page. Frame data comes from Intel PresentMon, which reads Windows' own event tracing, and so does the list of which app uses which core. The overlay is an ordinary click-through window.
- Without the driver you still get GPU readings, CPU usage, memory, network and frame times.

An overlay on the same screen as the game can add a few milliseconds of response time, because Windows then has to blend it with every frame. RevoScope warns you when the overlay is there, and session and capture reports show the display path that was used. Putting the overlay on a second screen avoids it, and so does hiding it with its hotkey.

## Phone app

An Android app (Android 10 or newer) that shows your PC while you're at home. It's optional, and phone access is off until you turn it on.

![The phone app: Dashboard, Live, Reports and More](docs/phone.png)

- **Dashboard** in six themes, each with a live picture of your PC, plus your wireless devices and FPS. Pick one under **Theme** in the `⋮` menu, and turn the phone sideways for a wide view. Swipe left or right to move between tabs
- **Live page** with your wireless devices, temperature dials, a tile for each reading, and big FPS while you play. The screen stays on while you look at it
- **See** live readings with history graphs, processes, CPU cores, drivers, services, installed apps, crash history, network health, connections and game reports
- **Start** PC Checkup, Stability Test, the benchmarks, a speed test or a capture
- **Control the sound:** volume, mute, headset or speakers, microphone and each program, so you don't have to leave your game. Works once you click **Allow Changes** for your phone on the PC, without a fingerprint each time
- **Change the display and mouse:** brightness, HDR, refresh rate, DPI and polling rate. DPI and brightness also work during a game. Works like the sound, with **Allow Changes** and without a fingerprint
- **Get alerts** when the CPU or GPU runs too hot, a wireless battery runs low or a test ends
- **Clean Exit:** tap **Exit** in the `⋮` menu or **Exit RevoScope** at the bottom of **More** (with confirmation) to close the app, clear the ongoing alert notification, and pause background alerts until you open it again. Leaving with Home or Back keeps alerts running
- **Change things**, only if you allow it for that phone on the PC: end a program, switch startup apps, tweaks and power plans, free up space, undo changes, or lock, sleep, restart and shut down the PC. Each of these needs your fingerprint, or your phone's PIN if you allow it
- **Unlock the PC** from its lock screen with your fingerprint or your phone's PIN, also after a restart. Off until you [set it up](#unlock-pc)

**Set it up**

1. On the PC, open **Phone Access**, click **Get the App** and scan the code with your phone's camera. Or open [Releases](../../releases) on your phone. Download `RevoScope-Phone-<version>.apk` and open it. Android asks whether your browser may install apps. You can turn that off again afterwards.
2. On the same page, click **Turn On**, then **Pair a Phone**.
3. In the phone app, tap **Scan code** and point the camera at the PC.

**Updates:** the app looks for a newer version once a day and tells you when there is one. Your browser downloads it, and Android asks you to confirm. Your phone stays paired. You can turn the daily check off under **App updates** in the app's menu.

If the phone can't reach the PC, check that Windows treats your home network as a **Private network** (Settings > Network & internet). The firewall rule doesn't cover public networks on purpose.

**How it's protected**

- The app talks straight to your PC. There's no server in between, and it doesn't work from outside your network. It contacts GitHub only for its own updates.
- The app can't install anything itself. Your browser downloads updates, and Android refuses one that isn't signed with RevoScope's key.
- The connection is encrypted, and the phone accepts only the PC whose code it scanned. A code works once and for three minutes.
- Changes are off for every phone until you allow them. After that, sound, display and mouse changes work without a fingerprint. For every other change, the phone signs it with a key that its security chip only unlocks with your fingerprint, or with the phone's PIN, pattern or password if you allow that, and the PC checks that signature. The phone asks which one you want at the first change. To choose again, turn changes off and on for that phone on the PC. The PIN needs Android 11 or newer. Windows' own programs can't be ended.
- Anything that needs administrator rights still makes Windows ask on the PC, or can only be done there.
- You can remove a phone at any time. It's cut off at once.

### Unlock PC

Your PC is on its lock screen, you open the app, touch the fingerprint reader or enter your phone's PIN, and you're in. It's optional and new, so treat it as a beta. It has been used on two PCs and tested in virtual machines. It works with local Windows accounts and Microsoft accounts. **If Windows refuses your Microsoft password even though it's right,** reset it on Microsoft's website, sign in to Windows once with the new one, then set Unlock PC up again. A reset changes it everywhere you use that account. Work accounts haven't been tried.

**Set it up:** on the PC, open **Phone Access**, click your phone and **Allow Changes**, then **Set Up Unlock PC**. Type your Windows password (not the PIN), then tap **Set Up** in the phone app.

- **Windows needs the password to sign you in**, so RevoScope has to keep it. It's stored only on the PC, encrypted, and the key for it is locked to your phone's security chip. Only your fingerprint opens it, or your phone's PIN if you chose that. Neither the PC nor the phone can read the password alone, and it's never sent to the phone.
- For the moment of unlocking, the PC opens the password in memory, hands it to Windows and locks it again with a new key.
- It adds a sign-in option to Windows' lock screen (`RevoScope.Unlock.dll`, a [credential provider](https://learn.microsoft.com/windows/win32/secauthn/credential-providers-in-windows)). It stays invisible until your phone sends something, and it never answers permission prompts.
- **Anyone whose fingerprint is saved on your phone can unlock your PC.** If you chose fingerprint only, adding a new fingerprint to the phone turns Unlock PC off until you set it up again. If you also allowed the PIN, anyone who has your phone and knows its PIN can unlock your PC too, and a new fingerprint doesn't turn it off.
- Your PIN and password keep working. Know one of them, in case your phone is lost or empty.
- To change your Windows password, use Ctrl + Alt + Del, then set Unlock PC up again. Don't reset the password: Windows then can't open the logins your apps have saved, and you have to sign in to them again.
- **Turn it off** on the same page. That deletes the stored password. If the lock screen ever makes trouble, start Windows in Safe Mode, where the part isn't loaded, and run as administrator: `"C:\Program Files\RevoScope\RevoScope.exe" --unlock off`

## How it works

| Part | Runs as | Job |
|---|---|---|
| `RevoScope.Service.exe` | Windows service (SYSTEM) | Reads sensors with LibreHardwareMonitorLib, asks wireless devices for their battery level, and shares both over a local named pipe |
| `RevoScope.exe` | You, no admin rights | The window, overlay, alerts and session reports |
| `RevoScope.exe`, second copy | Administrator, after Windows asks you | One change you clicked, such as a repair or a service restart. It accepts only a fixed list of jobs, then closes |
| `RevoScope.Link.exe` | Windows service with few rights (its own account) | Lets paired phones in, on port 48612. It opens the port only while Phone Access is on |
| `RevoScope.Unlock.dll` | Part of Windows' lock screen, only after you set up Unlock PC | Signs you in when your phone unlocks the PC |
| `PresentMon.exe` | Started by the service during games | Frame times |

The pipes refuse network connections, so the SYSTEM service never faces the network. What goes online, and when, is under [Privacy](#privacy).

## Build it

You don't need Visual Studio. The C# compiler that ships with Windows is enough. Only Unlock PC needs Microsoft's C++ build tools: add `-Unlock` to the second line to include it. Without it, you get everything else.

```powershell
powershell -ExecutionPolicy Bypass -File .\Get-Dependencies.ps1   # downloads three official releases and checks their SHA-256
powershell -ExecutionPolicy Bypass -File .\Build.ps1              # writes dist\RevoScope-Setup-<version>.exe
```

The code sticks to C# 5 for that reason, so please keep newer syntax out of pull requests.

## Silent install

```
RevoScope-Setup-<version>.exe /quiet [/nodriver] [/noshortcut]
"C:\Program Files\RevoScope\Setup.exe" /uninstall /quiet [/removedriver] [/removesettings]
```

Exit codes: 0 done, 3010 restart needed, 1602 cancelled, 1603 failed.

## Not included

C-states and WHEA errors. VRM and chipset temperatures only show on boards that LibreHardwareMonitor supports.

## Claude connector (optional)

`connector` holds a small read-only MCP server, so the Claude desktop app can answer questions about your temperatures. It is installed as `pc-sensors.mcpb` next to the app and does nothing unless you add it to Claude yourself.

## Privacy

RevoScope has no accounts, ads or usage tracking, and its developer receives nothing from it. Your sensor readings, reports and settings stay on your PC, unless you pair a phone or add the optional Claude connector (last two rows). If you set up Unlock PC, your Windows password is stored encrypted on your PC and never leaves it.

It goes online only in these cases:

| When | What it contacts |
|---|---|
| Shortly after it starts, then every 6 hours. You can turn this off in Settings | GitHub, to look for a new version. It sends the RevoScope version you have |
| You click Update | GitHub, to download the new version |
| You click the Discord or Ko-fi link | Your browser or the Discord app opens that site |
| You use the phone app: when you open it or in the background, about once a day. You can turn this off in the app. Also when you tap Check for Updates or Download there | GitHub, to look for a new version of the phone app, or to download it in your browser. It sends the version of the app you have, and nothing about your PC |
| You start a speed test | Cloudflare or public LibreSpeed servers, with test data only |
| The Network Health page is open | Small pings to your router and 1.1.1.1 (Cloudflare), and a lookup through your DNS server |
| The Connections page is open | Your DNS server, to look up the names of the addresses your programs are connected to |
| You check for or install app updates | winget contacts Microsoft and the makers of the apps you update |
| You check drivers or run some repairs | Windows contacts Windows Update |
| You click Find the Maker's Driver on the Display page | Google, in your browser. It searches for your monitor's model |
| You turn on Phone Access and use the phone app | Your PC contacts only your own phone, on your home network. The phone also tells your PC its battery level, which RevoScope shows but doesn't save. The phone's QR scanner is part of Google Play services. It reads the code on the phone, and Google may collect usage data about the scanner |
| You add the Claude connector and ask Claude about your PC | The readings Claude looks up go to Anthropic as part of your chat |

Each service sees your IP address, like any website you visit, and has its own privacy policy: [GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement), [Cloudflare](https://www.cloudflare.com/privacypolicy/), [LibreSpeed](https://librespeed.org), [Microsoft](https://www.microsoft.com/privacy/privacystatement), [Anthropic](https://www.anthropic.com/legal/privacy).

Session reports are kept in `Documents\RevoScope\Sessions`. A log of temperatures, power, idle time and the game you play, used by Crash History, is kept in `Documents\RevoScope\Readings` for 60 days. They are ordinary files that you can delete at any time.

## Code signing policy

**The Windows app is code-signed** from release 1.48.7 on, with [Microsoft Artifact Signing](https://azure.microsoft.com/products/artifact-signing), under the developer's own name. The setup file and RevoScope's own programs are signed during the GitHub build. Releases 1.47.2 and older are not signed.

- **Where releases come from:** every release after 1.32.0 is built by [GitHub Actions](.github/workflows/build.yml) from the source in this repository, not on a developer's PC. 1.32.0 and older were built on the developer's PC.
- **Check it yourself:** GitHub keeps a signed record of the commit each of those files was built from. With [GitHub CLI](https://cli.github.com): `gh attestation verify RevoScope-Setup-<version>.exe --repo ItsJustRevo/revoscope`
- **Author, reviewer and approver:** [ItsJustRevo](https://github.com/ItsJustRevo). Every release is approved by hand, and changes from anyone else are reviewed before they go in.
- **The phone app** is built on the developer's PC from the source in [`android`](android) and signed with RevoScope's own key. Its certificate's SHA-256 is `8fbdab96760660147a7865d84d498ae1e11a7f5fe2a9e45d8ba8a558ab84c9e7`. Android only installs updates signed with the same key.
- **Bundled projects** come unmodified from their official releases and are checked against a known SHA-256. They keep their own signature, if they have one.
- **Changes to your PC:** setup installs two Windows services, a firewall rule for the phone app (private networks and local devices only) and, only if you leave it ticked, the PawnIO driver. Setting up Unlock PC adds a sign-in option to the lock screen. RevoScope changes Windows settings only when you click something. You can uninstall it from Windows Settings.
- **Privacy:** see [Privacy](#privacy).

## License

Copyright (C) 2026 ItsJustRevo. RevoScope is free software under the [GNU General Public License, version 3](LICENSE): you can use it, read it, change it and share it. If you share a changed version, you have to share its source under the same license.

RevoScope™ and its icon are trademarks of ItsJustRevo and aren't part of that. A changed version needs a name and an icon of its own. [COPYRIGHT.txt](COPYRIGHT.txt) has the details, and an extra permission for Google's code scanner in the phone app. Versions up to 1.39.0 were released under the MIT License and keep it.

RevoScope bundles other open source projects under their own licenses, listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). This project isn't affiliated with any of them.
