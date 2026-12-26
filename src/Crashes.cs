// RevoScope - blue screens, hardware errors, graphics driver resets and app crashes from Windows' own logs,
// next to what the PC was doing. Windows keeps no temperatures, so RevoScope writes its own small log while it's open.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

class Crash { public DateTime At; public int Kind, N = 1; public string What, Name, Text, Key, Dump, Then = ""; public uint Code; }   // Kind: 1 blue screen or shutdown, 2 graphics, 3 hardware, 4 app

static class BlackBox   // one line every 15 seconds, written straight to the drive so the last one survives a crash
{
    static DateTime next; static string pruned = ""; static readonly CultureInfo C = CultureInfo.InvariantCulture;
    public static string Folder { get { return Path.Combine(Path.GetDirectoryName(Session.Folder), "Readings"); } }
    static string N(double? v) { return v.HasValue ? v.Value.ToString("0.#", C) : ""; }
    public static void Add(double? cpu, double? cpuW, double? gpu, double? hot, double? gpuW, double? vram, int idle, string game)
    {
        DateTime now = DateTime.Now; if (now < next) return; next = now.AddSeconds(15); string day = now.ToString("yyyy-MM-dd", C), f = Path.Combine(Folder, day + ".csv");
        try
        {
            Directory.CreateDirectory(Folder); string line = now.ToString("HH:mm:ss", C) + "," + string.Join(",", new[] { N(cpu), N(cpuW), N(gpu), N(hot), N(gpuW), N(vram), idle.ToString(C) }) + "," + (game ?? "").Replace(',', ' ') + "\r\n"; if (!File.Exists(f)) line = "Time,CPU C,CPU W,GPU C,GPU hot spot C,GPU W,VRAM MHz,Idle minutes,Game\r\n" + line; byte[] b = Encoding.UTF8.GetBytes(line);
            using (FileStream s = new FileStream(f, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 512, FileOptions.WriteThrough)) s.Write(b, 0, b.Length);
            if (pruned != day) { pruned = day; DateTime d; foreach (string o in Directory.GetFiles(Folder, "????-??-??.csv")) if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(o), "yyyy-MM-dd", C, DateTimeStyles.None, out d) && d < now.AddDays(-60)) File.Delete(o); }
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    // the last line before a moment, if it's no older than the given minutes
    public static string Before(DateTime at, double minutes)
    {
        foreach (DateTime d in new[] { at.Date, at.Date.AddDays(-1) })
            try
            {
                string f = Path.Combine(Folder, d.ToString("yyyy-MM-dd", C) + ".csv"), best = null; if (!File.Exists(f)) continue; TimeSpan t; DateTime when = DateTime.MinValue;
                using (StreamReader r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) { string l; while ((l = r.ReadLine()) != null) { int k = l.IndexOf(','); if (k > 0 && TimeSpan.TryParseExact(l.Substring(0, k), @"hh\:mm\:ss", C, out t) && d + t <= at) { best = l; when = d + t; } } }
                if (best != null) return (at - when).TotalMinutes <= minutes ? best : "";
            }
            catch (IOException) { }
        return "";
    }
    public static string Say(string line, bool full)
    {
        string[] p = line.Split(','); if (p.Length < 9) return ""; List<string> l = new List<string>(); if (p[1] != "") l.Add("CPU " + p[1] + "\u00B0" + (full && p[2] != "" ? " at " + p[2] + " W" : "")); if (p[3] != "") l.Add("GPU " + p[3] + "\u00B0" + (full && p[4] != "" ? ", hot spot " + p[4] + "\u00B0" : "") + (full && p[5] != "" ? " at " + p[5] + " W" : "")); if (full && p[6] != "") l.Add("video memory " + p[6] + " MHz");
        int idle; l.Add(p[8] != "" ? "playing " + p[8] : int.TryParse(p[7], out idle) && idle >= 3 ? "idle " + idle + " min" : "in use"); return string.Join(", ", l) + (full ? " (last reading at " + p[0] + ")" : "");
    }
}

static class CrashLog
{
    const string Mem = "A driver or Windows touched memory in a way it shouldn't. Once is often a driver. Several with changing codes usually means unstable memory, undervolt or overclock.";
    static readonly Dictionary<uint, string[]> Codes = new Dictionary<uint, string[]> {
        { 0x124, new[] { "WHEA_UNCORRECTABLE_ERROR", "The hardware itself reported an error it couldn't recover from. Most often the processor or its voltage, sometimes memory or the graphics card. Look at undervolts and overclocks first." } },
        { 0x9C, new[] { "MACHINE_CHECK_EXCEPTION", "The processor reported a hardware error. Look at undervolts, overclocks and cooling first." } }, { 0x101, new[] { "CLOCK_WATCHDOG_TIMEOUT", "A processor core stopped answering. Usually too little voltage for the processor, so check Curve Optimizer or undervolts." } },
        { 0x3B, new[] { "SYSTEM_SERVICE_EXCEPTION", Mem } }, { 0x7E, new[] { "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", Mem } }, { 0x1E, new[] { "KMODE_EXCEPTION_NOT_HANDLED", Mem } }, { 0xA, new[] { "IRQL_NOT_LESS_OR_EQUAL", Mem } }, { 0xD1, new[] { "DRIVER_IRQL_NOT_LESS_OR_EQUAL", Mem } }, { 0x50, new[] { "PAGE_FAULT_IN_NONPAGED_AREA", Mem } }, { 0x139, new[] { "KERNEL_SECURITY_CHECK_FAILURE", Mem } }, { 0xBE, new[] { "ATTEMPTED_WRITE_TO_READONLY_MEMORY", Mem } }, { 0x19, new[] { "BAD_POOL_HEADER", Mem } }, { 0xC2, new[] { "BAD_POOL_CALLER", Mem } }, { 0x13A, new[] { "KERNEL_MODE_HEAP_CORRUPTION", Mem } }, { 0x1A, new[] { "MEMORY_MANAGEMENT", "Windows' memory records were damaged. Test the RAM, with EXPO or XMP off first." } }, { 0x109, new[] { "CRITICAL_STRUCTURE_CORRUPTION", "Windows' own code or data changed in memory. Unstable RAM, an undervolt or a bad driver." } },
        { 0x7A, new[] { "KERNEL_DATA_INPAGE_ERROR", "Windows couldn't read its own data back from the drive. Check the drive and its cable, and the RAM." } }, { 0xEF, new[] { "CRITICAL_PROCESS_DIED", "A program Windows can't run without stopped. Run Full Windows Repair, then check the drive." } }, { 0x133, new[] { "DPC_WATCHDOG_VIOLATION", "A driver took far too long. Often storage or network drivers or firmware." } }, { 0x9F, new[] { "DRIVER_POWER_STATE_FAILURE", "A driver got stuck while the PC or a device was going to sleep or waking up." } },
        { 0x116, new[] { "VIDEO_TDR_FAILURE", "The graphics driver stopped answering and couldn't be restarted. Check GPU overclocks and undervolts, then the driver." } }, { 0x117, new[] { "VIDEO_TDR_TIMEOUT_DETECTED", "The graphics driver stopped answering for a moment." } }, { 0x119, new[] { "VIDEO_SCHEDULER_INTERNAL_ERROR", "The graphics driver or card failed. Check GPU overclocks and undervolts, then the driver." } }, { 0x141, new[] { "VIDEO_ENGINE_TIMEOUT_DETECTED", "Part of the graphics card stopped answering. Check GPU overclocks and undervolts." } }, { 0x154, new[] { "UNEXPECTED_STORE_EXCEPTION", "Often a drive problem. Check the drive's health." } }, { 0xEA, new[] { "THREAD_STUCK_IN_DEVICE_DRIVER", "The graphics driver was stuck. Check GPU overclocks and the driver." } } };
    static bool Memory(uint c) { return Codes.ContainsKey(c) && Codes[c][1] == Mem || c == 0x1A || c == 0x109; }
    static string Hex(uint c) { return "0x" + c.ToString("X2"); }

    static IEnumerable<EventRecord> Read(string log, string where, int days)
    {
        EventLogReader r; try { r = new EventLogReader(new EventLogQuery(log, PathType.LogName, "*[System[(" + where + ") and TimeCreated[timediff(@SystemTime) <= " + days * 86400000L + "]]]") { ReverseDirection = true }); } catch (Exception) { yield break; }
        using (r) for (int i = 0; i < 3000; i++) { EventRecord e; try { e = r.ReadEvent(); } catch (Exception) { yield break; } if (e == null) yield break; using (e) yield return e; }
    }
    static string P(EventRecord e, int i) { return i < e.Properties.Count && e.Properties[i].Value != null ? e.Properties[i].Value.ToString() : ""; }
    static string From(string provider, string ids) { return "Provider[@Name='" + provider + "']" + (ids == "" ? "" : " and (" + string.Join(" or ", ids.Split(' ').Select(x => "EventID=" + x)) + ")"); }

    public static List<Crash> Sample(int days)
    {
        List<Crash> all = new List<Crash>();
        foreach (EventRecord e in Read("System", From("Microsoft-Windows-WER-SystemErrorReporting", "1001"), days))
        {
            string raw = P(e, 0), hex = raw.Split(' ')[0].Replace("0x", ""); uint c; if (!uint.TryParse(hex, NumberStyles.HexNumber, null, out c)) continue; all.Add(Blue(e.TimeCreated.Value, c, raw, P(e, 1)));
        }
        foreach (EventRecord e in Read("System", From("Microsoft-Windows-Kernel-Power", "41"), days))
        {
            DateTime at = e.TimeCreated.Value; if (all.Any(x => x.Kind == 1 && Math.Abs((x.At - at).TotalMinutes) < 5)) continue; uint c; uint.TryParse(P(e, 0), out c); if (c != 0) { all.Add(Blue(at, c, Hex(c & 0xFFFFFFF), "")); continue; }
            bool held = P(e, 6) != "" && P(e, 6) != "0"; all.Add(new Crash { At = at, Kind = 1, What = "Unexpected Shutdown", Name = held ? "Power button held" : "No code", Text = held ? "The PC was switched off by holding the power button, usually because it was frozen." : "The PC stopped without shutting down and without a blue screen: a freeze and reset, a power cut, or the power supply shutting off." });
        }
        foreach (EventRecord e in Read("System", From("Microsoft-Windows-WHEA-Logger", ""), days)) { bool bad = e.Level == 1 || e.Level == 2; if (e.Level > 3 || e.Level == 0) continue; string t = ""; try { t = e.FormatDescription() ?? ""; } catch (Exception) { } all.Add(new Crash { At = e.TimeCreated.Value, Kind = 3, What = bad ? "Hardware Error" : "Hardware Error, Corrected", Name = "WHEA " + e.Id, Text = (bad ? "The hardware reported a serious error. " : "The hardware made a mistake and fixed it itself. A few are harmless, many mean an undervolt, overclock or the RAM isn't stable. ") + t.Trim() }); }
        foreach (EventRecord e in Read("System", From("Display", "4101"), days)) all.Add(new Crash { At = e.TimeCreated.Value, Kind = 2, What = "Graphics Driver Reset", Name = P(e, 0), Text = "The graphics driver stopped answering and Windows restarted it. Check GPU overclocks and undervolts, then the driver." });
        foreach (EventRecord e in Read("Application", From("Windows Error Reporting", "1001"), days)) if (P(e, 2) == "LiveKernelEvent") { uint c; uint.TryParse(P(e, 5), NumberStyles.HexNumber, null, out c); string[] m; bool known = Codes.TryGetValue(c, out m); all.Add(new Crash { At = e.TimeCreated.Value, Kind = known && m[0].StartsWith("VIDEO") ? 2 : 3, What = known && m[0].StartsWith("VIDEO") ? "Graphics Driver Reset" : "Hardware Event", Name = "Code " + P(e, 5), Text = known ? m[1] : "Windows noticed a hardware or driver problem and recovered from it." }); }
        foreach (EventRecord e in Read("Application", From("Application Error", "1000"), days)) { string mod = P(e, 3); all.Add(new Crash { At = e.TimeCreated.Value, Kind = 4, What = "App Crashed", Name = Tasks.Plain(P(e, 0)), Text = P(e, 0) + " " + P(e, 1) + " crashed" + (mod == "" || mod == "unknown" ? "." : " in " + mod + " " + P(e, 4) + ".") + " Code 0x" + P(e, 6) + "." + (P(e, 6).Equals("c0000005", StringComparison.OrdinalIgnoreCase) ? " It touched memory it shouldn't have." : "") }); }
        foreach (EventRecord e in Read("Application", From("Application Hang", "1002"), days)) all.Add(new Crash { At = e.TimeCreated.Value, Kind = 4, What = "App Stopped Responding", Name = Tasks.Plain(P(e, 0)), Text = P(e, 0) + " " + P(e, 1) + " froze and was closed." });
        List<Crash> l = all.GroupBy(x => x.Kind == 1 ? x.At.Ticks.ToString() : x.At.Date.Ticks + "|" + x.What + "|" + x.Name + "|" + (x.Kind == 4 ? "" : x.Text)).Select(g => { Crash x = g.OrderByDescending(y => y.At).First(); x.N = g.Count(); return x; }).OrderByDescending(x => x.At).ToList();
        foreach (Crash x in l) { x.Key = x.At.Ticks + x.What + x.Name; x.Then = BlackBox.Before(x.At, x.Kind == 1 ? 20 : 1); } return l;
    }
    static Crash Blue(DateTime at, uint c, string raw, string dump) { if ((c & 0x10000000) != 0) c &= 0xFFFFFFF; string[] m; bool known = Codes.TryGetValue(c, out m); return new Crash { At = at, Kind = 1, Code = c, What = "Blue Screen", Name = known ? m[0] : Hex(c), Text = (known ? m[1] : "Search for this code to find its meaning.") + "\r\nCode: " + raw, Dump = dump }; }

    public static string Summary(List<Crash> l, int days)
    {
        List<Crash> b = l.Where(x => x.Code != 0).ToList(); int off = l.Count(x => x.Kind == 1 && x.Code == 0), codes = b.Select(x => x.Code).Distinct().Count(); StringBuilder s = new StringBuilder();
        if (b.Count + off == 0) return "No blue screens or unexpected shutdowns in the last " + days + " days.\r\n\r\nClick a line above to see what it means."; s.Append("In the last " + days + " days: " + b.Count + (b.Count == 1 ? " blue screen" : " blue screens") + " and " + off + " other unexpected " + (off == 1 ? "shutdown" : "shutdowns") + ". ");
        if (b.Count > 0) s.Append("The latest blue screen was on " + b[0].At.ToString("g") + "."); int hw = b.Count(x => x.Code == 0x124 || x.Code == 0x9C || x.Code == 0x101);
        if (codes >= 3 && b.Count(x => Memory(x.Code)) >= 2) s.Append("\r\n\r\nThe blue screens have " + codes + " different codes. One bad driver usually gives the same code again and again. Changing codes more often mean something isn't stable: memory settings, an undervolt or an overclock."); if (hw > 0) s.Append("\r\n\r\n" + hw + (hw == 1 ? " of them came" : " of them came") + " from the hardware itself, which points further away from a driver.");
        List<string> t = l.Where(x => x.Kind == 1 && x.Then != "").Select(x => x.Then.Split(',')).Where(x => x.Length > 8).Select(x => x[8] != "" ? "game" : Idle(x[7]) >= 3 ? "idle" : "use").ToList(); if (t.Count >= 2) s.Append("\r\n\r\nOf the " + t.Count + " with readings, " + t.Count(x => x == "idle") + " happened while the PC was idle and " + t.Count(x => x == "game") + " in a game."); else s.Append("\r\n\r\nReadings from just before a crash are kept from this version on, as long as RevoScope is open or in the tray."); return s + "\r\n\r\nThese are hints from the codes, not proof. Change one setting at a time.";
    }
    static int Idle(string s) { int n; return int.TryParse(s, out n) ? n : 0; }
}

partial class Form1
{
    readonly Panel crashPanel = new Panel(); readonly Grid crashGrid = new Grid(); readonly TextBox crashText = new TextBox(); readonly Pick crashBox = new Pick(); readonly Button crashCopy = new Button(), crashDumps = new Button(), crashLogs = new Button(); readonly Label crashNote = new Label(); readonly ContextMenuStrip crashMenu = new ContextMenuStrip(); List<Crash> crashes; string crashPicked; bool crashBusy; const int CrashDays = 90;

    void BuildCrashes()
    {
        Sheet(crashGrid, "Crashes", new[] { "When", "What Happened", "Name", "Just Before" }, new[] { 17, 20, 34, 29 }, delegate(int i) { }, delegate(string k) { crashPicked = k; ShowCrashes(); }, crashMenu); crashMenu.Items.Add("Copy Details", null, delegate { CopyCrash(); }); Dress(crashMenu); crashGrid.Visible = true;
        crashText.Multiline = true; crashText.ReadOnly = true; crashText.ScrollBars = ScrollBars.Vertical; crashText.BorderStyle = BorderStyle.None; crashText.BackColor = Skin.Panel; crashText.ForeColor = Skin.Text; crashText.Dock = DockStyle.Fill; crashText.AccessibleName = "What the crash means"; crashText.HandleCreated += delegate { SetWindowTheme(crashText.Handle, "DarkMode_Explorer", null); };
        Panel edge = new Panel { Dock = DockStyle.Bottom, Height = Skin.S(190), BackColor = Skin.Panel, Padding = new Padding(Skin.S(12), Skin.S(10), Skin.S(4), Skin.S(8)) }; edge.Controls.Add(crashText); crashPanel.Dock = DockStyle.Fill; crashPanel.Visible = false; crashPanel.BackColor = Skin.Back; crashPanel.Controls.Add(crashGrid); crashPanel.Controls.Add(edge);
        crashCopy.Text = "Copy Details"; crashDumps.Text = "Open Dump Folder"; crashLogs.Text = "Open Readings"; foreach (Button b in new[] { crashCopy, crashDumps, crashLogs }) { b.AutoSize = true; Flat(b); b.Visible = false; } crashNote.AutoSize = true; crashNote.Visible = false; crashNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0);
        Drop(crashBox, "Which crashes to show", new[] { "Show - Everything", "Show - Blue Screens", "Show - Graphics", "Show - Hardware", "Show - Apps" }, Skin.S(180)); crashBox.Visible = false; crashBox.SelectedIndex = 0; crashBox.SelectedIndexChanged += delegate { crashPicked = null; ShowCrashes(); };
        crashCopy.Click += delegate { CopyCrash(); }; crashDumps.Click += delegate { OpenDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump"), "Windows hasn't saved any crash dumps."); }; crashLogs.Click += delegate { OpenDir(BlackBox.Folder, "No readings are saved yet. The first ones appear within a minute."); };
    }
    void OpenDir(string d, string none) { if (!Directory.Exists(d)) { Message("Crash History", "Nothing to show", none); return; } try { Process.Start("explorer.exe", "\"" + d + "\""); } catch (Exception) { } }
    void CopyCrash() { CopyText(crashText.Text); }
    void CrashView(int v) { crashPanel.Visible = crashBox.Visible = crashCopy.Visible = crashDumps.Visible = crashLogs.Visible = crashNote.Visible = v == 17; if (v != 17) return; ShowCrashes(); if (crashBusy) return; crashBusy = true; new Thread(delegate() { List<Crash> l = null; try { l = CrashLog.Sample(CrashDays); } catch (Exception) { } try { BeginInvoke((Action)delegate { crashBusy = false; crashes = l ?? new List<Crash>(); if (view == 17) ShowCrashes(); }); } catch { } }) { IsBackground = true }.Start(); }
    void ShowCrashes()
    {
        List<Crash> all = crashes ?? new List<Crash>(); int m = crashBox.SelectedIndex; string want = view == 17 ? find.Text.Trim() : ""; List<Crash> l = all.Where(c => (m == 0 || c.Kind == m) && (want == "" || (c.What + "\n" + c.Name + "\n" + c.Text).IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        Fill(crashGrid, l.Select(c => c.Key).ToList(), l.Select(c => new[] { c.At.ToString("g"), c.What + (c.N > 1 ? " (" + c.N + ")" : ""), c.Name, c.Then == "" ? "Not recorded" : BlackBox.Say(c.Then, false) }).ToList(), l.Select(c => c.Kind == 4).ToList(), l.Select(c => Wrap(c.Text.Replace("\r\n", " "))).ToArray(), -1, crashPicked);
        Crash p = l.FirstOrDefault(c => c.Key == crashPicked); string t = crashes == null ? "Reading Windows' logs..." : p == null ? CrashLog.Summary(all, CrashDays) : p.What + ", " + p.At.ToString("f") + (p.N > 1 ? ", the latest of " + p.N + " that day" : "") + "\r\n" + p.Name + "\r\n\r\n" + p.Text + (string.IsNullOrEmpty(p.Dump) ? "" : "\r\nDump file: " + p.Dump) + (p.Then == "" ? "" : "\r\nJust before: " + BlackBox.Say(p.Then, true)); if (crashText.Text != t) crashText.Text = t;
        crashNote.ForeColor = Skin.Muted; crashNote.Text = crashes == null ? "Reading..." : "Last " + CrashDays + " days";
    }
}
