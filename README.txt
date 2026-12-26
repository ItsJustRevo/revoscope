PC SENSOR HUB 1.7.0
Shows temperatures, fans, power, clocks and voltages. Read-only: it never changes settings.

REQUIREMENTS
  64-bit Windows 10 or 11. Nothing else to install.

INSTALL
  Run PCSensorHub-Setup-1.7.0.exe. The setup file is not code-signed, so Windows
  SmartScreen may warn you: choose More info, then Run anyway, only if you got the
  file from someone you trust.

ANTI-CHEAT
  CPU temps and motherboard fans need the PawnIO driver, which setup offers to install.
  FACEIT blocks PawnIO. Untick the driver if you play on FACEIT.
  Other anti-cheats have not published a position on it, so use it at your own risk.
  Without the driver you still get GPU, CPU load, memory use and network readings.

GAMES
  Keep the app open or in the tray while you play. It recognizes games installed through Steam, Xbox,
  Epic, Riot, EA, GOG and Ubisoft. Quit the game and about 25 seconds later a session report appears under Games.
  Overlay: pick a corner, or your other screen, under Games. Ctrl+Shift+F10 hides or shows it.
  To move it, click "Preview and move" and drag it. On a second screen you can drag it at any time.
  It works in borderless or windowed mode, not in exclusive fullscreen. An overlay on the game screen can add
  a little response time on some PCs. "Other screen" avoids that. The report shows which display path was used.
  FPS and response time come from Intel PresentMon, which reads Windows' own event log. Nothing is injected
  into the game. No anti-cheat has approved or reviewed this app.
  Alerts: a notification when something overheats, a fan or pump stops, or a program is stuck while you are away.

USING IT
  Live is the overview page. Style picks one of three looks: Inside the chip, Instrument cluster or
  Event horizon. The rest of the app takes on the same colors.
  Click a hardware name to fold it. Click a reading to graph it: GPU readings use
  the right graph, everything else the left one.
  Update every... sets how fast readings refresh, from 0.25 to 5 seconds. The fast rate only runs
  while the window is open. RAM stick temps refresh every 5 seconds and drives every 30.
  Running another monitor such as HWiNFO at the same time can slow the readings down.
  CPU shows live usage as one graph, per core or per thread, split by CCD or by P-cores and E-cores.
  A core's usage is the average of its threads, so one fully busy thread shows as 50% on a 2-thread core.
  Specs shows your hardware spec sheet, which you can copy or save. It leaves out serial numbers,
  MAC and IP addresses and the PC name.
  Minimizing sends the window to the tray. Right-click the tray icon for "Open at sign-in".
  Amber means warm and red means hot. These are general limits, not your part's exact limits.

NOT INCLUDED
  C-states, WHEA errors. Some boards don't expose every sensor.

UNINSTALL
  Settings > Apps > PC Sensor Hub. Restart afterwards if you also remove the driver.

SILENT USE (admins)
  Install:    PCSensorHub-Setup-1.7.0.exe /quiet [/nodriver] [/noshortcut]
  Uninstall:  "C:\Program Files\PCSensorHub\Setup.exe" /uninstall /quiet [/removedriver]
  Exit codes: 0 done, 3010 done but restart needed, 1602 cancelled, 1603 failed
  Detection:  HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PCSensorHub, DisplayVersion

CLAUDE CONNECTOR (optional)
  pc-sensors.mcpb in C:\Program Files\PCSensorHub lets the Claude desktop app read your sensors.
