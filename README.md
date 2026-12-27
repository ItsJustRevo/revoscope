# RevoScope

<img src="docs/icon.png" width="96" align="right" alt="RevoScope icon">

A free hardware monitor and toolbox for Windows gamers: temperatures, fans, power, clocks and in-game frame times, plus Windows' gaming settings, cleanup and repair tools. It never changes fan speeds, voltages or clocks, and it changes Windows only when you click something.

Formerly called PC Sensor Hub. The setup file updates an older version and moves your settings and saved sessions over.

**Beta.** Tested so far on a Ryzen 9 9950X3D with a Radeon RX 7900 XTX, a Ryzen 7 9800X3D with a Radeon RX 9070 XT, and a Core i7-14700K with a GeForce RTX 4070 Ti. Intel graphics cards haven't been tried. Reports are welcome in Issues.

![Dashboard, Inside the Chip style](docs/live-inside-the-chip.png)

## What it does

- **Dashboard** in six styles: Inside the Chip, Event Horizon, Instrument Cluster, Night City, Reactor and Retro Terminal, each with six color schemes
- **Sensors** with current, lowest, highest and average values, plus graphs that scroll smoothly
- **CPU usage** overall, per core and per thread, all on one page or one at a time, with the apps and services that use each core, grouped by CCD (AMD) or by P-cores and E-cores (Intel)
- **GPU page** with usage, power, temperatures, clocks, fan, voltage and video memory
- **Processes** using your CPU, GPU and memory, with End Task and New Task
- **Test a Change**: capture a few runs before and after, and see whether a tweak really helped or the difference is just noise
- **App updates** through winget, one at a time or all at once, only when you ask
- **Tweaks**: Game Mode, power plans, GPU scheduling and Windows' other gaming settings in one place
- **Services**, **Startup Apps** and **Installed Apps**, so you rarely need Task Manager
- **Leftover finder** after you uninstall an app. It looks only for that app, moves folders to the Recycle Bin and saves registry keys first
- **Crash History**: blue screens, driver resets and app crashes in plain language, next to the temperatures just before
- **Drivers**: which drivers and BIOS you have, how old they are and what isn't working, with a check through Windows Update and links to the makers. It installs nothing
- **Stale Entries**: startup entries, tasks, shortcuts and app entries that point to something that's gone, old drivers nothing uses, and devices that are no longer connected (the hidden ones in Device Manager). Everything but the devices can be undone. Bluetooth devices and printers are left alone
- **Move to Cores**: choose which cores an app may use (a CCD, P-cores or E-cores, one thread per core, or your own pick) and have it remembered
- **Core Rules**: give every game the V-Cache cores or P-cores and keep background apps on the others, always or only while you play. The service does it, so the window doesn't have to be open. Windows' own programs and anti-cheats are never touched, and you can list games to leave alone. Placing games is at your own risk
- **Core Walls**: open an app, like Steam, so that it and everything it opens stay on the cores you pick. Games started from it stay inside without RevoScope touching them. Opens from a desktop shortcut or when Windows starts, if you want. At your own risk
- **FPS Limit** (Gaming page): sets FPS limits per game in RivaTuner Statistics Server (RTSS), so you don't have to open it. RTSS is a separate free app that you install yourself (keep it in Program Files), and RevoScope includes no part of it. RTSS works inside the game, which some anti-cheats restrict. With a Radeon card, Cool and Quiet limits every game in AMD's driver instead, which saves heat but adds more delay
- **Undo Changes**: a list of everything you changed with RevoScope, and the way back
- **Disk Cleanup** and **Repair**: SFC, DISM, Windows Update reset and network fixes
- **Connections**: which programs are connected, and to where
- **In-game overlay** you can move and resize, showing only what you pick: FPS, 1% low, frame time graph, response time, temperatures, power, clocks and more
- **Session reports** saved after each game, with a graph of every frame and which cores the game ran on
- **Captures** of a single match with a hotkey of your choice, exported as CSV, and side-by-side comparison
- **Alerts** when something overheats, a fan or pump stops, or a program is stuck while you are away
- **Network Speed** with live traffic and a speed test that also shows how your ping holds up under load
- **Network Health** check of the router, internet, DNS, cable or Wi-Fi, in plain language
- **Benchmark** for the processor, memory, drive and graphics card
- **Updates** from GitHub with one click, checked against the published SHA-256. Nothing installs by itself
- **System** page you can copy, without serial numbers or network addresses

| Event Horizon | Night City |
|---|---|
| ![Event Horizon](docs/live-event-horizon.png) | ![Night City, Cyber colors](docs/live-night-city.png) |

| Reactor | Retro Terminal |
|---|---|
| ![Reactor](docs/live-reactor.png) | ![Retro Terminal, Amber CRT colors](docs/live-retro-terminal.png) |

![Sensors page](docs/sensors.png)

![Tweaks page](docs/tweaks.png)

## Install

Download the setup file from [Releases](../../releases). You need 64-bit Windows 10 or 11 and nothing else.

The setup file isn't code-signed yet, so Windows SmartScreen will probably warn you. Compare the file's SHA-256 with the one on the release page, or build it yourself.

### Read this first if you play online games

CPU temperatures and motherboard fans can't be read without a kernel driver. Setup offers to install [PawnIO](https://pawnio.eu/) for that.

- **FACEIT blocks PawnIO.** Untick the driver during setup if you play there.
- No other anti-cheat has published a position on PawnIO or reviewed this app. Use it at your own risk.
- The app doesn't inject into games, hook them, or open a handle to them, unless you end one yourself on the Processes page. Frame data comes from Intel PresentMon, which reads Windows' own event tracing, and so does the list of which app uses which core. The overlay is an ordinary click-through window.
- Without the driver you still get GPU readings, CPU usage, memory, network and frame times.

An overlay on the same screen as the game can add a few milliseconds of response time, because Windows then has to blend it with every frame. RevoScope warns you when the overlay is there, and session and capture reports show the display path that was used. Putting the overlay on a second screen avoids it, and so does hiding it with its hotkey.

## How it works

| Part | Runs as | Job |
|---|---|---|
| `RevoScope.Service.exe` | Windows service (SYSTEM) | Reads sensors with LibreHardwareMonitorLib and shares them over a local named pipe |
| `RevoScope.exe` | You, no admin rights | The window, overlay, alerts and session reports |
| `RevoScope.exe`, second copy | Administrator, after Windows asks you | One change you clicked, such as a repair or a service restart. It accepts only a fixed list of jobs, then closes |
| `PresentMon.exe` | Started by the service during games | Frame times |

The pipe refuses network connections, and sensor readings never leave your PC. The app contacts the internet in these cases only: a check for new versions on GitHub shortly after it starts and every 6 hours (you can turn it off under Settings), a speed test you start yourself (through Cloudflare or a public LibreSpeed server), and small pings to 1.1.1.1 plus a DNS lookup while the Network Health page is open, and DNS lookups for the names of connected addresses while the Connections page is open. Some repairs, and the driver check when you click it, make Windows itself contact Windows Update, and checking for app updates makes winget contact Microsoft and the makers of the apps you update. Each of these services sees your IP address, like any website you visit. Session reports stay in `Documents\RevoScope\Sessions`, and a log of temperatures, power, idle time and the game you play, used by Crash History, stays in `Documents\RevoScope\Readings` for 60 days.

## Build it

You don't need Visual Studio. The C# compiler that ships with Windows is enough.

```powershell
powershell -ExecutionPolicy Bypass -File .\Get-Dependencies.ps1   # downloads three official releases and checks their SHA-256
powershell -ExecutionPolicy Bypass -File .\Build.ps1              # writes dist\RevoScope-Setup-<version>.exe
```

The code sticks to C# 5 for that reason, so please keep newer syntax out of pull requests.

## Silent install

```
RevoScope-Setup-<version>.exe /quiet [/nodriver] [/noshortcut]
"C:\Program Files\RevoScope\Setup.exe" /uninstall /quiet [/removedriver]
```

Exit codes: 0 done, 3010 restart needed, 1602 cancelled, 1603 failed.

## Not included

C-states and WHEA errors. VRM and chipset temperatures only show on boards that LibreHardwareMonitor supports.

## Claude connector (optional)

`connector` holds a small read-only MCP server, so the Claude desktop app can answer questions about your temperatures. It is installed as `pc-sensors.mcpb` next to the app and does nothing unless you add it to Claude yourself.

## License

MIT, see [LICENSE](LICENSE). It bundles other open source projects under their own licenses, listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). This project isn't affiliated with any of them.
