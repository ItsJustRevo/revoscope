REVOSCOPE 1.48.7
Shows temperatures, fans, power, clocks and voltages. It never changes fan speeds,
voltages or clocks. Windows settings, services and files change only when you click something that says so.

REQUIREMENTS
  64-bit Windows 10 or 11. Nothing else to install.

INSTALL
  Run RevoScope-Setup-1.48.7.exe. The setup file is code-signed. Windows
  SmartScreen may still warn you: choose More info, then Run anyway, only if you got the
  file from the RevoScope website or its GitHub releases.

UPDATES
  The app looks for a newer version on GitHub shortly after it starts and every 6 hours, and shows an Update button when
  there is one. Nothing is installed until you click it. Your settings, sessions and driver choice stay as they are.
  Turn the check off under Settings. The version you have is shown in the bottom right corner.

PHONE APP (Android 10 or newer, optional)
  Shows your PC on your phone while you're at home. On the PC, open Phone Access and click Get the App for the download. On the
  PC, open Phone Access, click Turn On, then Pair a Phone, and scan the code with the app. It works on your home network
  only. Windows has to treat that network as private. Phones can't change anything on the PC until you click Allow Changes. From 1.35.1 on, the phone app looks for updates on GitHub and tells you when there is one.

UNLOCK PC (optional, off until you set it up)
  Unlocks the PC from its lock screen with your fingerprint or PIN on the paired phone. On the PC, open Phone Access, click your phone,
  Allow Changes, then Set Up Unlock PC. You type your Windows password there once. It stays on the PC, encrypted, and only your
  fingerprint, or the PIN of that phone if you allow it, can open it. Your PIN and password keep working. Know your PIN or password, in case the phone is gone.
  After changing your Windows password, set it up again. Change it with Ctrl + Alt + Del. A reset signs you out of your apps.
  Turn it off on the same page. If the lock screen ever makes trouble: start Windows in Safe Mode and run this as administrator:
  "C:\Program Files\RevoScope\RevoScope.exe" --unlock off

ANTI-CHEAT
  CPU temps and motherboard fans need the PawnIO driver, which setup offers to install.
  FACEIT blocks PawnIO. Untick the driver if you play on FACEIT.
  Other anti-cheats have not published a position on it, so use it at your own risk.
  Without the driver you still get GPU, CPU load, memory use and network readings.

GAMES
  Keep the app open or in the tray while you play. It recognizes games installed through Steam, Xbox,
  Epic, Riot, EA, GOG and Ubisoft. Quit the game and about 25 seconds later a report appears under Gaming.
  Captures: press Ctrl+Shift+F9 when a match starts and again when it ends, so menus and loading don't count. Change the
  key, or stop by itself after a set time, under Hotkeys. Every capture gets a report and a .csv with every frame for Excel.
  Forgot the key? Drag across the graph of the whole session and save that part as a capture.
  Ctrl-click two or more reports to compare them. Delete moves reports to the Recycle Bin.
  Overlay: pick a corner, or your other screen, under Gaming. Ctrl+Shift+F10 hides or shows it.
  "Choose Data" picks what it shows, including a graph of the last 10 seconds of frame times (red marks a stutter).
  To move it, click "Preview and Move" and drag it. On a second screen you can drag it at any time.
   Pull an edge or corner to resize it. Double-click it for the normal size.
  It works in borderless or windowed mode, not in exclusive fullscreen. An overlay on the game screen can add
  a little response time on some PCs. "Other Screen" avoids that. The report shows which display path was used.
  FPS and response time come from Intel PresentMon, which reads Windows' own event log. Nothing is injected
  into the game. No anti-cheat has approved or reviewed this app.
  Sound: your output and microphone, volume, quality, the volume of each program, and a hotkey that switches outputs.
  Display: resolution, refresh rate, HDR, brightness, color profiles and the driver of each monitor.
  Mouse: DPI, button steps and polling rate (Razer Basilisk V3 Pro so far), and Windows' pointer settings.
  Alerts: a notification when something overheats, a wireless mouse, headset or keyboard runs low (Razer, Logitech, SteelSeries, Corsair, HyperX, Audeze and Bluetooth), a fan or pump stops, or a program is stuck while you are away.

USING IT
  Pages are in the sidebar on the left. Ctrl+Tab steps through them and Ctrl+1 to Ctrl+0 jump to one.
  Dashboard is the overview page. Style picks one of six looks: Inside the chip, Instrument cluster,
  Night city, Reactor, Retro terminal or
  Event horizon. The rest of the app takes on the same colors.
  Colors gives that style another color scheme: Amber CRT, Cyber cyan and magenta, Nord frost, Submarine sonar or
  Blood moon. They stay when you pick another style. Background puts the background of another style behind it.
  CPU: every core with its threads and the app that uses it most. Click a core to see everything on it. Turn it off under
  Settings, Show Which Apps Use Each Core. Game reports show which cores the game ran on.
  Processes: click a program and choose End Task, or right-click it. New Task opens a program, folder or website.
  Services: start, stop or restart a Windows service, or change how it starts. Windows asks for permission.
  Tweaks: Game Mode, power plan, GPU scheduling, windowed game optimizations, Auto HDR and mouse acceleration.
  Startup Apps: choose what starts when you sign in.
  Crash History: blue screens, driver resets and app crashes from Windows' logs, and what they mean. While RevoScope is
  open it saves temperatures, power and idle time every 15 seconds in Documents\RevoScope\Readings, for 60 days.
  Test a Change (on the Gaming page): capture a few runs before and after a change. It tells you whether the difference is
  real or within how much your runs differ anyway.
  App updates: on Installed Apps, Check for Updates asks winget. Nothing is updated until you choose it.
  Drivers: your drivers and BIOS with their age and any problems. It can ask Windows Update for newer ones. It installs nothing.
  Stale Entries: startup entries, tasks, shortcuts and app entries that point to something that's gone, unused old
   drivers, and devices that are no longer connected. Bluetooth devices and printers are left alone.
  Move to Cores (Processes): choose which cores an app may use (a CCD, P-cores or
   E-cores, one thread per core, or your own pick) and have it remembered.
  Core Rules (Processes): give every game the V-Cache cores or P-cores and keep background
   apps on the others, always or only while you play. The service does it, so the window can
   stay closed. Windows' own programs and anti-cheats are never touched, and you can list
   games to leave alone. Placing games is at your own risk.
  Core Walls (Processes): open an app, like Steam, so that it and everything it opens stay on
   the cores you pick, from a desktop shortcut or when Windows starts. At your own risk.
  FPS Limit (Gaming): sets FPS limits per game in RivaTuner Statistics Server (RTSS), a separate
   free app you install yourself. RTSS works inside the game, which some anti-cheats restrict.
   With a Radeon card, Cool and Quiet limits every game in AMD's driver instead: less heat, more delay.
  Undo Changes: everything you changed with RevoScope, and a button to put it back.
  Installed Apps: uninstall apps, then choose which leftovers to remove. Folders go to the Recycle Bin. Right-click to copy a silent uninstall command or product code.
  Disk Cleanup: click what to clean, then Clean Selected. Documents, downloads and saves are never touched.
  Repair: SFC, DISM, a drive check, Windows Update reset and network fixes. Windows asks for permission.
  Connections: which programs are connected and to where. Site names are looked up through your DNS while
  the page is open. Windows doesn't record where UDP traffic goes, so most game servers won't be listed.
  Sensors: click a hardware name to fold it. Click a reading to graph it: GPU readings use
  the right graph, everything else the left one.
  The Update menu sets how fast readings refresh, from 0.25 to 5 seconds. The fast rate only runs
  while the window is open. RAM stick temps refresh every 5 seconds and drives every 30.
  Running another monitor such as HWiNFO at the same time can slow the readings down.
  CPU shows live usage as one graph, per core or per thread, split by CCD or by P-cores and E-cores.
  A core's usage is the average of its threads, so one fully busy thread shows as 50% on a 2-thread core.
  Network Speed shows live traffic and has a speed test. The test only runs when you press the button. Pick the site next
  to the button: Cloudflare, LibreSpeed (nearest public server), or speedtest.net and fast.com in your browser. Cloudflare,
  or whoever hosts the LibreSpeed server, sees your IP address. A test uses up to about 2 GB of data per 1 Gbps of speed (Cloudflare: 2 GB at most). Results are saved in Documents\RevoScope.
  Cloudflare allows a few gigabytes of testing an hour. On a very fast line that is only two or three tests.
  Network Health checks your router, internet, DNS, cable or Wi-Fi. While that page is open it sends a small ping to your
  router and to 1.1.1.1 every second. It sends nothing when the page is closed.
  Benchmark tests the processor, memory, Windows drive and graphics card in about 30 seconds. 1,000 is this app's own
  yardstick, so compare only with other PCs running this app. It writes a temporary 1 GB file twice and removes it.
  System shows your hardware spec sheet, which you can copy or save. It leaves out serial numbers,
  MAC and IP addresses and the PC name.
  Minimizing or closing the window sends it to the tray. To exit, right-click the tray icon or use Settings.
  Settings also holds alerts, Always on top, Close button hides to the tray, Start with Windows and Start hidden in the tray.
  Amber means warm and red means hot. These are general limits, not your part's exact limits.

NOT INCLUDED
  C-states, WHEA errors. Some boards don't expose every sensor.

UNINSTALL
  Settings > Apps > RevoScope. Restart afterwards if you also remove the driver.

SILENT USE (admins)
  Install:    RevoScope-Setup-1.34.1.exe /quiet [/nodriver] [/noshortcut]
  Uninstall:  "C:\Program Files\RevoScope\Setup.exe" /uninstall /quiet [/removedriver] [/removesettings]
  Exit codes: 0 done, 3010 done but restart needed, 1602 cancelled, 1603 failed
  Detection:  HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PCSensorHub, DisplayVersion

CLAUDE CONNECTOR (optional)
  pc-sensors.mcpb in C:\Program Files\RevoScope lets the Claude desktop app read your sensors.
