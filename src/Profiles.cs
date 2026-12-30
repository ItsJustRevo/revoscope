// RevoScope - game profiles: settings that switch on when a game starts and go back when it closes.
// What was changed is written down before anything changes, and a second copy of RevoScope waits in the background, so everything goes back even if RevoScope crashes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class Profile
{
    public string Exe { get; set; } public string Name { get; set; } public string Plan { get; set; } public int Hdr { get; set; } public int Overlay { get; set; } public bool Quiet { get; set; } public List<string> Pause { get; set; } public int Dpi { get; set; } public int Rate { get; set; } public string Steps { get; set; } public string SoundId { get; set; } public string SoundName { get; set; } public int RefreshHz { get; set; }   // Dpi, Rate and Steps: the mouse, 0 or empty leaves it alone. Hdr and Overlay: 0 leave alone, 1 on, 2 off. Plan/SoundId: empty leaves it alone. RefreshHz: 0 leaves it alone.
    public Profile() { Exe = Name = Plan = Steps = SoundId = SoundName = ""; Pause = new List<string>(); }
    public Profile Copy() { return new Profile { Exe = Exe, Name = Name, Plan = Plan, Hdr = Hdr, Overlay = Overlay, Quiet = Quiet, Pause = Pause.ToList(), Dpi = Dpi, Rate = Rate, Steps = Steps, SoundId = SoundId, SoundName = SoundName, RefreshHz = RefreshHz }; }
    public bool Mouse { get { return Dpi > 0 || Rate > 0 || Steps != ""; } }
    public bool Empty { get { return Plan == "" && Hdr == 0 && Overlay == 0 && !Quiet && Pause.Count == 0 && !Mouse && SoundId == "" && RefreshHz == 0; } }
    public string Say(Func<string, string> plan)
    {
        List<string> l = new List<string>(); if (Plan != "") l.Add(plan(Plan) + " power plan"); if (Hdr != 0) l.Add("HDR " + (Hdr == 1 ? "on" : "off")); if (RefreshHz > 0) l.Add(RefreshHz + " Hz screen"); if (SoundId != "") l.Add((SoundName != "" ? SoundName : "custom") + " audio"); if (Overlay != 0) l.Add("overlay " + (Overlay == 1 ? "on" : "off")); if (Quiet) l.Add("Do Not Disturb"); if (Dpi > 0) l.Add(Dpi + " DPI"); if (Steps != "") l.Add("DPI button " + Steps.Replace(", ", "/")); if (Rate > 0) l.Add(Rate + " Hz mouse"); if (Pause.Count > 0) l.Add("pauses " + (Pause.Count == 1 ? Tasks.Plain(Pause[0]) : Pause.Count + " apps")); string s = string.Join(", ", l); return s == "" ? "Nothing yet" : char.ToUpper(s[0]) + s.Substring(1);
    }
}

// what a profile changed: the value before and the one it set. Something the person changes during the game isn't touched afterwards
class Applied
{
    public string Game { get; set; } public string PlanWas { get; set; } public string PlanSet { get; set; } public string QuietWas { get; set; } public string QuietSet { get; set; } public string HdrScreen { get; set; } public bool HdrWas { get; set; } public bool HdrSet { get; set; } public string SoundWas { get; set; } public string SoundSet { get; set; } public string HzScreen { get; set; } public int HzWas { get; set; } public int HzSet { get; set; } public List<Frozen> Paused { get; set; } public string MouseHome { get; set; }
    public Applied() { Paused = new List<Frozen>(); }
}
class Frozen { public int Pid { get; set; } public string Exe { get; set; } public long Start { get; set; } }

static class Quiet   // Do Not Disturb, through the interface Windows' own Settings app uses. Windows has no public one
{
    [ComImport, Guid("6BFF4732-81EC-4FFB-AE67-B6C1BC29631F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IHours { [PreserveSig] int GetProfile([MarshalAs(UnmanagedType.LPWStr)] out string s); [PreserveSig] int SetProfile([MarshalAs(UnmanagedType.LPWStr)] string s); }
    public const string On = "Microsoft.QuietHoursProfile.PriorityOnly";
    static IHours Open() { Type t = Type.GetTypeFromCLSID(new Guid("F53321FA-34F8-4B7F-B9A3-361877CB94CF")); return (IHours)Activator.CreateInstance(t); }
    public static string Now() { try { string s; return Open().GetProfile(out s) == 0 && !string.IsNullOrEmpty(s) ? s : null; } catch (Exception) { return null; } }   // null: this Windows doesn't offer it
    public static bool Set(string s) { try { return Open().SetProfile(s) == 0 && Now() == s; } catch (Exception) { return false; } }

    // Windows plays every change back 40 to 50 seconds later, so an older one can undo a newer one. It is watched for a minute and a half and set again
    public static readonly bool Works = false;   // what this interface stores is not what the taskbar shows, so the switch is left out until there is a way that works
    static int turn; static volatile string settling;
    // how it was half a minute before the game: Windows can switch it on by itself when a game starts, and that must not count as the player's own choice
    static readonly List<KeyValuePair<DateTime, string>> seen = new List<KeyValuePair<DateTime, string>>(); public static string Before;
    public static void Look() { if (!Works) return; lock (seen) { if (seen.Count > 0 && (DateTime.UtcNow - seen[seen.Count - 1].Key).TotalSeconds < 10) return; string s = settling ?? Now(); if (s == null) return; seen.Add(new KeyValuePair<DateTime, string>(DateTime.UtcNow, s)); if (seen.Count > 12) seen.RemoveAt(0); } }
    public static void Mark() { lock (seen) { DateTime cut = DateTime.UtcNow.AddSeconds(-30); Before = seen.Where(x => x.Key < cut).Select(x => x.Value).LastOrDefault(); } }
    public static string Settling { get { return settling; } }   // what it is being held at right now, null when nothing is held
    public static void Keep(string want) { int mine = Interlocked.Increment(ref turn); settling = want; Thread t = new Thread(delegate() { Hold(want, mine, () => false); }); t.IsBackground = true; t.Start(); }
    public static void KeepHere(string want, Func<bool> stop) { int mine = Interlocked.Increment(ref turn); settling = want; Hold(want, mine, stop); }
    static void Hold(string want, int mine, Func<bool> stop)
    {
        int again = 0; for (int i = 0; i < 90; i++) { Thread.Sleep(1000); if (mine != turn || stop()) break; string now = Now(); if (now != null && now != want) { if (++again > 10) break; Set(want); } }
        if (mine == turn) settling = null;
    }
}

static class Hdr
{
    [StructLayout(LayoutKind.Sequential)] struct Luid { public uint L; public int H; } [StructLayout(LayoutKind.Sequential)] struct Head { public int Type, Size; public Luid Card; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] struct Color { public Head H; public uint Bits; public int Encoding, Depth, Mode; } [StructLayout(LayoutKind.Sequential)] struct Switch { public Head H; public uint On; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Source { public Head H; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint f, out int p, out int m); [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint f, ref int p, byte[] pa, ref int m, byte[] ma, IntPtr t);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref Color c); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int DisplayConfigGetDeviceInfo(ref Source c); [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref Switch s);
    static bool Find(string screen, out Head target)
    {
        target = new Head(); int p, m; if (GetDisplayConfigBufferSizes(2, out p, out m) != 0) return false; byte[] pa = new byte[p * 72], ma = new byte[m * 64]; if (QueryDisplayConfig(2, ref p, pa, ref m, ma, IntPtr.Zero) != 0) return false;
        for (int i = 0; i < p; i++) { int o = i * 72; Source s = new Source(); s.H.Type = 1; s.H.Size = Marshal.SizeOf(typeof(Source)); s.H.Card.L = BitConverter.ToUInt32(pa, o); s.H.Card.H = BitConverter.ToInt32(pa, o + 4); s.H.Id = BitConverter.ToUInt32(pa, o + 8); if (DisplayConfigGetDeviceInfo(ref s) != 0 || s.Name != screen) continue; target.Card.L = BitConverter.ToUInt32(pa, o + 20); target.Card.H = BitConverter.ToInt32(pa, o + 24); target.Id = BitConverter.ToUInt32(pa, o + 28); return true; } return false;
    }
    // null: the screen can't do it. Since Windows 11 24H2 there's a question of its own for HDR, because the older one also says yes to wide colors without HDR
    public static bool? Now(string screen)
    {
        Head t; if (!Find(screen, out t)) return null; Color c = new Color { H = t }; c.H.Type = 15; c.H.Size = Marshal.SizeOf(typeof(Color)); if (DisplayConfigGetDeviceInfo(ref c) == 0) return (c.Bits & 16) == 0 ? null : (bool?)((c.Bits & 32) != 0);
        c = new Color { H = t }; c.H.Type = 9; c.H.Size = Marshal.SizeOf(typeof(Color)) - 4; return DisplayConfigGetDeviceInfo(ref c) != 0 || (c.Bits & 1) == 0 ? null : (bool?)((c.Bits & 2) != 0);
    }
    public static bool Set(string screen, bool on) { Head t; if (!Find(screen, out t)) return false; foreach (int kind in new[] { 16, 10 }) { Switch s = new Switch { H = t, On = on ? 1u : 0u }; s.H.Type = kind; s.H.Size = Marshal.SizeOf(typeof(Switch)); if (DisplayConfigSetDeviceInfo(ref s) == 0) return true; } return false; }
}

static class Freezer   // pauses whole programs, like Suspend in Resource Monitor
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int a, bool i, int id); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h); [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h); [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long made, out long ended, out long k, out long u); [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);
    // programs that others wait for. Pausing something that listens to every mouse move makes the mouse itself stutter
    static readonly string[] Never = { "revoscope", "presentmon", "explorer", "rtss", "msiafterburner", "encoderserver", "steam", "gameoverlayui", "epicgames", "epicwebhelper", "battle.net", "eadesktop", "eabackground", "ealocal", "ubisoft", "upc", "galaxy", "riot", "rockstar", "launcher", "gamingservices", "xbox", "gamebar", "gameinput", "razer", "synapse", "lghub", "logi", "icue", "corsair", "steelseries", "ggengine", "signalrgb", "autohotkey", "wooting", "powertoys", "wemod", "nvcontainer", "nvidia", "nvsphelper", "radeonsoftware", "amdrs", "amddvr", "cncmd", "voicemeeter", "audiodg", "ctfmon", "textinputhost", "sihost", "taskhostw", "runtimebroker", "applicationframehost", "searchhost", "startmenu", "shellexperience", "shellhost", "taskmgr", "conhost", "securityhealth", "msmpeng", "obs64", "vrserver", "vrmonitor", "vrcompositor", "ovrserver" };
    public static bool Can(string exe) { string s = (exe ?? "").ToLowerInvariant(); return s != "" && !Pins.IsVital(exe) && !Pins.IsGuard(exe) && !Never.Any(n => s.StartsWith(n)) && !s.Contains("anticheat"); }
    static IntPtr Same(int pid, string exe, long start, out long made)   // the numbers of ended programs are used again, so name and start time are checked too
    {
        made = 0; IntPtr h = OpenProcess(0x800 | 0x1000, false, pid); if (h == IntPtr.Zero) return h; long a, b, c; StringBuilder s = new StringBuilder(1024); int n = 1024; if (GetProcessTimes(h, out made, out a, out b, out c) && a == 0 && QueryFullProcessImageName(h, 0, s, ref n) && Path.GetFileName(s.ToString()).Equals(exe, StringComparison.OrdinalIgnoreCase) && (start == 0 || made == start)) return h; CloseHandle(h); return IntPtr.Zero;
    }
    public static Frozen Pause(int pid, string exe, Action<Frozen> first) { if (!Can(exe)) return null; long made; IntPtr h = Same(pid, exe, 0, out made); if (h == IntPtr.Zero) return null; try { Frozen f = new Frozen { Pid = pid, Exe = exe, Start = made }; first(f); return NtSuspendProcess(h) == 0 ? f : null; } finally { CloseHandle(h); } }
    public static bool Resume(Frozen f) { long made; IntPtr h = Same(f.Pid, f.Exe, f.Start, out made); if (h == IntPtr.Zero) return true; try { return NtResumeProcess(h) == 0; } finally { CloseHandle(h); } }
}

static class Profiles
{
    static string Folder { get { return Path.GetDirectoryName(Session.Folder); } } static string FileName { get { return Path.Combine(Folder, "Profiles.json"); } } public static string Marker { get { return Path.Combine(Folder, "Profile in use.json"); } }
    static readonly object gate = new object(); public static List<Profile> All = new List<Profile>(); static bool loaded;
    public static void Load() { if (loaded) return; loaded = true; try { if (File.Exists(FileName)) All = new JavaScriptSerializer().Deserialize<List<Profile>>(File.ReadAllText(FileName)) ?? All; All.RemoveAll(p => p == null || string.IsNullOrEmpty(p.Exe)); foreach (Profile p in All) { p.Plan = p.Plan ?? ""; p.Name = p.Name ?? p.Exe; p.SoundId = p.SoundId ?? ""; p.SoundName = p.SoundName ?? ""; if (p.RefreshHz < 24 || p.RefreshHz > 1000) p.RefreshHz = 0; List<int> steps = MouseHold.List(p.Steps); p.Steps = steps == null || steps.Count > Mouse2.MostStages || steps.Any(v => v < Mouse2.Lowest || v > 60000) ? "" : string.Join(", ", steps); if (p.Dpi < Mouse2.Lowest || p.Dpi > 60000) p.Dpi = 0; if (!Mouse2.Rates.Contains(p.Rate)) p.Rate = 0; p.Quiet = false; p.Pause = (p.Pause ?? new List<string>()).Where(Freezer.Can).ToList(); } } catch (Exception) { try { File.Copy(FileName, FileName + ".damaged", true); } catch (Exception) { } } }
    public static void Save() { if (Form1.TestMode != 0) return; Directory.CreateDirectory(Folder); string t = FileName + ".new"; File.WriteAllText(t, new JavaScriptSerializer().Serialize(All), Encoding.UTF8); if (File.Exists(FileName)) File.Replace(t, FileName, null); else File.Move(t, FileName); }
    public static Profile For(string exe) { Load(); return All.FirstOrDefault(p => p.Exe.Equals(exe ?? "", StringComparison.OrdinalIgnoreCase)); }
    public static void Put(string exe, Profile p) { Load(); All.RemoveAll(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)); if (p != null) All.Add(p); Save(); }

    static void Note(Applied a) { Directory.CreateDirectory(Folder); File.WriteAllText(Marker, new JavaScriptSerializer().Serialize(a), Encoding.UTF8); }
    // runs on a thread of its own. Returns what didn't work
    public static List<string> Start(Profile p, string screen, List<Proc> running, int game)
    {
        lock (gate)
        {
            Back(); List<string> bad = new List<string>(); Applied a = new Applied { Game = p.Exe, MouseHome = p.Mouse ? Form1.MouseHomeText : null }; Note(a);   // the mouse itself is set a little later, see MouseGuard.cs
            if (p.Plan != "") { Guid want, was = Plans.Active(); if (Guid.TryParse(p.Plan, out want) && want != was) { a.PlanWas = was.ToString(); a.PlanSet = want.ToString(); Note(a); if (Plans.Use(want) != 0) { a.PlanSet = null; bad.Add("the power plan"); } } }
            if (p.Quiet) { string was = Quiet.Before ?? Quiet.Settling ?? Quiet.Now(); if (was == null) bad.Add("Do Not Disturb"); else if (was.EndsWith("Unrestricted")) { a.QuietWas = was; a.QuietSet = Quiet.On; Note(a); if (!Quiet.Set(Quiet.On)) { a.QuietSet = null; bad.Add("Do Not Disturb"); } else Quiet.Keep(Quiet.On); } }
            if (p.Hdr != 0) { bool? was = Hdr.Now(screen); bool want = p.Hdr == 1; if (was == null) bad.Add("HDR"); else if (was != want) { a.HdrScreen = screen; a.HdrWas = was.Value; a.HdrSet = want; Note(a); if (!Hdr.Set(screen, want)) { a.HdrScreen = null; bad.Add("HDR"); } } }
            if (p.RefreshHz > 0)
            {
                try
                {
                    Monitor2 mon = Monitors.List().FirstOrDefault(m => m.Gdi.Equals(screen, StringComparison.OrdinalIgnoreCase));
                    if (mon == null) bad.Add("refresh rate");
                    else if (mon.Hz != p.RefreshHz)
                    {
                        if (Monitors.Modes(mon).Any(m => m.W == mon.W && m.H == mon.H && m.Hz == p.RefreshHz))
                        {
                            a.HzScreen = mon.Gdi; a.HzWas = mon.Hz; a.HzSet = p.RefreshHz; Note(a);
                            Monitors.Try(mon, mon.W, mon.H, p.RefreshHz, mon.Turn);
                        }
                        else bad.Add(p.RefreshHz + " Hz refresh rate (not supported at " + mon.W + "x" + mon.H + ")");
                    }
                }
                catch (Exception) { a.HzScreen = null; bad.Add("refresh rate"); }
            }
            if (p.SoundId != "")
            {
                try
                {
                    string was = Sound.Default(false, false);
                    if (was != null && !was.Equals(p.SoundId, StringComparison.OrdinalIgnoreCase))
                    {
                        if (Sound.List(false).Any(d => d.Id.Equals(p.SoundId, StringComparison.OrdinalIgnoreCase)))
                        {
                            a.SoundWas = was; a.SoundSet = p.SoundId; Note(a);
                            Sound.SetDefault(p.SoundId, false);
                        }
                        else bad.Add("sound output (not connected)");
                    }
                }
                catch (Exception) { a.SoundSet = null; bad.Add("sound output"); }
            }
            foreach (string exe in p.Pause) { bool any = false, ok = false; foreach (Proc x in running.Where(r => r.Pid != game && r.Name.Equals(exe, StringComparison.OrdinalIgnoreCase))) { any = true; Frozen f = Freezer.Pause(x.Pid, x.Name, q => { a.Paused.Add(q); Note(a); }); if (f != null) ok = true; else a.Paused.RemoveAll(q => q.Pid == x.Pid); } if (any && !ok) bad.Add("pausing " + Tasks.Plain(exe) + " (it protects itself)"); }
            Note(a); return bad;
        }
    }
    public static void NoteMouse(string home) { if (Form1.TestMode != 0) return; lock (gate) try { if (!File.Exists(Marker)) return; Applied a = new JavaScriptSerializer().Deserialize<Applied>(File.ReadAllText(Marker)); a.MouseHome = home; Note(a); } catch (Exception) { } }
    public static bool Active { get { return File.Exists(Marker); } }
    public static void Back()   // puts back what is written down. Safe to call at any time and more than once
    {
        lock (gate)
        {
            if (!File.Exists(Marker)) return; Applied a = null; for (int i = 0; i < 5; i++) try { a = new JavaScriptSerializer().Deserialize<Applied>(File.ReadAllText(Marker)); break; } catch (IOException) { Thread.Sleep(100); } catch (Exception) { break; }
            if (a != null)
            {
                foreach (Frozen f in a.Paused ?? new List<Frozen>()) Freezer.Resume(f); if (a.MouseHome != null) MouseHold.PutBack(a.MouseHome); Guid g; if (a.PlanSet != null && Guid.TryParse(a.PlanWas, out g) && Plans.Active().ToString() == a.PlanSet) Plans.Use(g);
                if (a.QuietSet != null && (Quiet.Now() == a.QuietSet || Quiet.Settling == a.QuietSet)) { Quiet.Set(a.QuietWas); Quiet.Keep(a.QuietWas); } if (a.HdrScreen != null && Hdr.Now(a.HdrScreen) == a.HdrSet) Hdr.Set(a.HdrScreen, a.HdrWas);
                if (!string.IsNullOrEmpty(a.HzScreen) && a.HzWas > 0 && a.HzSet > 0)
                {
                    try
                    {
                        Monitor2 mon = Monitors.List().FirstOrDefault(m => m.Gdi.Equals(a.HzScreen, StringComparison.OrdinalIgnoreCase));
                        if (mon != null && mon.Hz == a.HzSet) Monitors.Try(mon, mon.W, mon.H, a.HzWas, mon.Turn);
                    }
                    catch (Exception) { }
                }
                if (!string.IsNullOrEmpty(a.SoundSet) && !string.IsNullOrEmpty(a.SoundWas))
                {
                    try
                    {
                        string now = Sound.Default(false, false);
                        if (now != null && now.Equals(a.SoundSet, StringComparison.OrdinalIgnoreCase)) Sound.SetDefault(a.SoundWas, false);
                    }
                    catch (Exception) { }
                }
            }
            try { File.Delete(Marker); } catch (IOException) { }
        }
    }
    public static int Guard(string pid)   // the copy that waits: when RevoScope is gone and something is still written down, it puts it back
    {
        int id; if (!int.TryParse(pid, out id)) return 87; string quiet = null; try { using (Process p = Process.GetProcessById(id)) while (true) { if (quiet == null) quiet = QuietWas(); if (p.WaitForExit(1000)) break; if (!Active) { After(quiet); return 0; } } } catch (ArgumentException) { } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        Thread.Sleep(500); if (Active) { quiet = quiet ?? QuietWas(); Back(); } After(quiet); return 0;
    }
    static string QuietWas() { try { Applied a = new JavaScriptSerializer().Deserialize<Applied>(File.ReadAllText(Marker)); return a == null || a.QuietSet == null ? null : a.QuietWas; } catch (Exception) { return null; } }
    static void After(string quiet) { if (quiet != null && !Active) Quiet.KeepHere(quiet, () => Active); }   // stops as soon as the next game starts
    public static void Post() { try { using (Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--after " + Process.GetCurrentProcess().Id) { UseShellExecute = false })) { } } catch (Exception) { } }
}

class ProfileDialog : Form
{
    readonly Pick plan = new Pick(), hdr = new Pick(), hz = new Pick(), snd = new Pick(), over = new Pick(), rate = new Pick(); readonly TextBox dpi = new TextBox(), steps = new TextBox(); readonly Label mouseNote = new Label(); int most = 30000; readonly CheckBox quiet = new CheckBox(); readonly CheckedListBox apps = new CheckedListBox(); readonly List<string> ids = new List<string> { "" }, sndIds = new List<string> { "" }, sndNames = new List<string> { "" }, exes = new List<string>(); readonly List<int> hzVals = new List<int> { 0 }; readonly Profile p; readonly Label fps = new Label(), cores = new Label(); Func<string> sayFps, sayCores;
    public Profile Made { get { Profile q = p.Copy(); q.Plan = ids[Math.Max(0, plan.SelectedIndex)]; q.Hdr = Math.Max(0, hdr.SelectedIndex); q.RefreshHz = hzVals[Math.Max(0, hz.SelectedIndex)]; int si = Math.Max(0, snd.SelectedIndex); q.SoundId = sndIds[si]; q.SoundName = sndNames[si]; q.Overlay = Math.Max(0, over.SelectedIndex); q.Quiet = quiet.Checked; int v; q.Dpi = int.TryParse(dpi.Text.Trim(), out v) ? v : 0; List<int> l = MouseHold.List(steps.Text); q.Steps = l == null ? "" : string.Join(", ", l); q.Rate = rate.SelectedIndex <= 0 ? 0 : Mouse2.Rates[rate.SelectedIndex - 1]; q.Pause = exes.Where((e, i) => apps.GetItemChecked(i)).ToList(); return q; } }
    public ProfileDialog(Profile from, List<KeyValuePair<Guid, string>> plans, bool canHdr, bool canQuiet, List<int> rates, List<SoundDevice> sounds, List<string> running, Func<string> f, Action setFps, Func<string> c, Action setCores)
    {
        p = from; sayFps = f; sayCores = c; Text = "Game Profile"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f); KeyPreview = true; int w = Skin.S(520), x = Skin.S(20), y = Skin.S(16), at = Skin.S(180), wide = w - at - x;
        Controls.Add(new Label { Text = p.Name, UseMnemonic = false, Font = new Font("Segoe UI Semibold", 13f), AutoSize = true, Location = new Point(x - Skin.S(2), y) }); y += Skin.S(34); Controls.Add(new Label { Text = "These switch on when the game starts and go back when it closes.", ForeColor = Skin.Muted, AutoSize = true, Location = new Point(x, y) }); y += Skin.S(34);
        Action<string, Control> row = (n, k) => { Controls.Add(new Label { Text = n, AutoSize = true, Location = new Point(x, y + Skin.S(5)) }); k.SetBounds(at, y, wide, Skin.S(30)); Controls.Add(k); y += Skin.S(38); };
        plan.AccessibleName = "Power plan"; plan.Fill(new[] { "Leave As Is" }.Concat(plans.Select(q => q.Value)).ToArray()); ids.AddRange(plans.Select(q => q.Key.ToString())); plan.SelectedIndex = Math.Max(0, ids.IndexOf(p.Plan)); row("Power Plan", plan);
        hdr.AccessibleName = "HDR"; hdr.Fill(new[] { "Leave As Is", "On", "Off" }); hdr.SelectedIndex = p.Hdr; if (canHdr || p.Hdr != 0) row("HDR", hdr);
        hz.AccessibleName = "Refresh rate"; List<string> hzLabels = new List<string> { "Leave As Is" };
        List<int> distinctRates = (rates ?? new List<int>()).Where(r => r >= 24 && r <= 1000).Distinct().OrderByDescending(r => r).ToList();
        if (p.RefreshHz > 0 && !distinctRates.Contains(p.RefreshHz)) distinctRates.Add(p.RefreshHz);
        foreach (int r in distinctRates.OrderByDescending(r => r)) { hzVals.Add(r); hzLabels.Add(r + " Hz"); }
        hz.Fill(hzLabels.ToArray()); hz.SelectedIndex = Math.Max(0, hzVals.IndexOf(p.RefreshHz)); if (hzVals.Count > 1) row("Refresh Rate", hz);
        snd.AccessibleName = "Sound output"; snd.UseMnemonic = false; List<string> sndLabels = new List<string> { "Leave As Is" };
        foreach (SoundDevice d in (sounds ?? new List<SoundDevice>())) { sndIds.Add(d.Id); sndNames.Add(d.Name); sndLabels.Add(d.Name); }
        if (p.SoundId != "" && !sndIds.Any(id => id.Equals(p.SoundId, StringComparison.OrdinalIgnoreCase))) { sndIds.Add(p.SoundId); sndNames.Add(p.SoundName); sndLabels.Add((p.SoundName != "" ? p.SoundName : "Saved device") + " (unplugged)"); }
        snd.Fill(sndLabels.ToArray()); int sAt = sndIds.FindIndex(id => id.Equals(p.SoundId, StringComparison.OrdinalIgnoreCase)); snd.SelectedIndex = Math.Max(0, sAt); if (sndIds.Count > 1) row("Sound Output", snd);
        over.AccessibleName = "Overlay"; over.Fill(new[] { "Leave As Is", "Show", "Hide" }); over.SelectedIndex = p.Overlay; row("Overlay", over);
        foreach (Pick q in new[] { plan, hdr, hz, snd, over }) { q.AutoSize = false; Dress(q); q.Repaint(); }
        bool mouse = p.Mouse; try { Mouse2 m = Mouse2.Find().FirstOrDefault(); if (m != null) { mouse = true; most = m.Highest; } } catch (Exception) { } dpi.AccessibleName = "Starting DPI"; steps.AccessibleName = "Steps of the DPI button"; rate.AccessibleName = "Polling rate"; dpi.Text = p.Dpi > 0 ? p.Dpi.ToString() : ""; steps.Text = p.Steps; rate.Fill(new[] { "Leave As Is" }.Concat(Mouse2.Rates.Select(r => r + " Hz")).ToArray()); rate.SelectedIndex = Array.IndexOf(Mouse2.Rates, p.Rate) + 1; rate.AutoSize = false; Dress(rate); rate.Repaint(); foreach (TextBox b in new[] { dpi, steps }) { b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; b.BorderStyle = BorderStyle.FixedSingle; b.MaxLength = 60; }
        if (mouse) { row("Starting DPI", dpi); row("DPI Button Steps", steps); row("Polling Rate", rate); dpi.HandleCreated += delegate { Example(dpi.Handle, 0x1501, (IntPtr)1, "One number, like 1600"); }; steps.HandleCreated += delegate { Example(steps.Handle, 0x1501, (IntPtr)1, "Up to 5, like 1600, 1200, 800"); }; dpi.Leave += delegate { MoveSteps(); }; mouseNote.Text = MouseHint; mouseNote.UseMnemonic = false; mouseNote.ForeColor = Skin.Muted; mouseNote.SetBounds(at, y - Skin.S(4), wide, Skin.S(36)); Controls.Add(mouseNote); y += Skin.S(38); } FormClosing += delegate(object o, FormClosingEventArgs e) { string wrong = DialogResult == DialogResult.OK ? MouseWrong() : null; if (wrong != null) { e.Cancel = true; mouseNote.ForeColor = Skin.Warm; mouseNote.Text = wrong; } };
        quiet.Text = "Turn on Do Not Disturb, so no notification pops up"; quiet.AutoSize = true; quiet.Checked = p.Quiet; quiet.Location = new Point(x, y + Skin.S(2)); if (canQuiet || p.Quiet) { Controls.Add(quiet); y += Skin.S(36); }
        Controls.Add(new Label { Text = "Pause These Apps", AutoSize = true, Location = new Point(x, y + Skin.S(2)) }); Controls.Add(new Label { Text = "They freeze while you play and use no processor time. Don't pick chat or music apps.", UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(x, y + Skin.S(26), at - x - Skin.S(10), Skin.S(90)) });
        exes.AddRange(p.Pause.Concat(running).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(e => p.Pause.Contains(e, StringComparer.OrdinalIgnoreCase) ? 0 : 1).ThenBy(e => Tasks.Plain(e), StringComparer.OrdinalIgnoreCase)); foreach (string e in exes) apps.Items.Add(Tasks.Plain(e), p.Pause.Contains(e, StringComparer.OrdinalIgnoreCase)); apps.AccessibleName = "Apps to pause"; apps.CheckOnClick = true; apps.BorderStyle = BorderStyle.FixedSingle; apps.BackColor = Skin.Panel; apps.ForeColor = Skin.Text; apps.IntegralHeight = false; apps.SetBounds(at, y, wide, Skin.S(116)); Controls.Add(apps); y += Skin.S(128);
        Controls.Add(new Panel { BackColor = Skin.Line, Bounds = new Rectangle(x, y, w - 2 * x, 1) }); y += Skin.S(10); Controls.Add(new Label { Text = "These two always belong to the game, so they're saved right away.", ForeColor = Skin.Muted, AutoSize = true, Location = new Point(x, y) }); y += Skin.S(28);
        Action<string, Label, Action> extra = (n, l, go) => { Controls.Add(new Label { Text = n, AutoSize = true, Location = new Point(x, y + Skin.S(6)) }); l.UseMnemonic = false; l.AutoEllipsis = true; l.ForeColor = Skin.Muted; l.SetBounds(at, y + Skin.S(6), wide - Skin.S(96), Skin.S(22)); Controls.Add(l); Button b = new Button { Text = "Change", AccessibleName = "Change " + n, Bounds = new Rectangle(w - x - Skin.S(88), y, Skin.S(88), Skin.S(30)) }; Dress(b); b.Click += delegate { go(); Say(); }; Controls.Add(b); y += Skin.S(38); }; extra("FPS Limit", fps, setFps); extra("Cores", cores, setCores);
        y += Skin.S(8); Button save = new Button { Text = "Save", DialogResult = DialogResult.OK, Bounds = new Rectangle(w - x - Skin.S(192), y, Skin.S(92), Skin.S(32)) }, no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(w - x - Skin.S(92), y, Skin.S(92), Skin.S(32)) }; Dress(save); Dress(no); save.FlatAppearance.BorderColor = Skin.Accent; Controls.Add(save); Controls.Add(no); AcceptButton = save; CancelButton = no; ClientSize = new Size(w, y + Skin.S(46)); Say(); System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 1000 }; t.Tick += delegate { Say(); }; t.Start(); FormClosed += delegate { t.Dispose(); };
    }
    const string MouseHint = "Leave a box empty to change nothing there. Set a few seconds after the game starts.";
    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)] static extern IntPtr Example(IntPtr h, int m, IntPtr w, string text);
    void MoveSteps() { List<int> l = MouseHold.List(dpi.Text); if (l == null || l.Count < 2 || steps.Text.Trim() != "") return; steps.Text = string.Join(", ", l); dpi.Text = l[0].ToString(); }   // a list in the first box belongs in the second one
    string MouseWrong() { MoveSteps(); int v; string t = dpi.Text.Trim(); if (t != "" && (!int.TryParse(t, out v) || v < Mouse2.Lowest || v > most)) return "The starting DPI is one number from " + Mouse2.Lowest + " to " + most + "."; List<int> l = MouseHold.List(steps.Text); return l == null || l.Count > Mouse2.MostStages || l.Any(s => s < Mouse2.Lowest || s > most) ? "The button takes up to " + Mouse2.MostStages + " steps from " + Mouse2.Lowest + " to " + most + ", with commas between them." : null; }
    public string TestMove(string t) { dpi.Text = t; string wrong = MouseWrong(); return "start " + dpi.Text + " | steps " + steps.Text + " | " + (wrong ?? "fine"); }
    void Say() { string a = sayFps(), b = sayCores(); if (fps.Text != a) fps.Text = a; if (cores.Text != b) cores.Text = b; }
    static void Dress(Button b) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n); [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string a, string b);
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4); } protected override void OnShown(EventArgs e) { base.OnShown(e); SetWindowTheme(apps.Handle, "DarkMode_Explorer", null); }
}

partial class Form1
{
    readonly Button profButton = new Button(); Form profForm; Grid profGrid; Label profNote; string profPicked, profState = ""; int overWas = -1; bool offWas;
    void ProfileButton() { profButton.Text = "Game Profiles"; profButton.AutoSize = true; Flat(profButton); profButton.Visible = false; profButton.Click += delegate { OpenProfiles(); }; }
    string PlanSay(string id) { Guid g; string n = Guid.TryParse(id, out g) ? Plans.All().Where(p => p.Key == g).Select(p => p.Value).FirstOrDefault() : null; return n ?? "Missing"; }
    static string CoreSay(CpuModel m, string exe) { CorePlan p = CorePlan.Read(); CoreRule r = p.For(exe); return m == null ? "" : r != null ? CoreNames.Describe(m, r.Mask) : p.Games != 0 && !p.Skip.Any(s => exe.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) ? "Same as every game" : "Windows decides"; }

    // ---- starting and stopping
    void StartProfile(Game g)
    {
        if (TestMode != 0 || g == null) return; Profile p = Profiles.For(g.Exe); if (p == null || p.Empty) return; List<Proc> now = procs.ToList(); string screen = (g.Window == IntPtr.Zero ? Screen.PrimaryScreen : Screen.FromHandle(g.Window)).DeviceName; int pid = g.Pid;
        if (p.Overlay != 0) { overWas = overlayPos; offWas = overlayOff; overlayOff = p.Overlay == 2; if (p.Overlay == 1 && overlayPos == 0) overlayPos = Screen.AllScreens.Length > 1 ? 5 : 1; OverlayTick(); }
        Thread t = new Thread(delegate() { List<string> bad; try { bad = Profiles.Start(p, screen, now, pid); Profiles.Post(); } catch (Exception e) { bad = new List<string> { e.Message }; } try { BeginInvoke((Action)delegate { if (game == null || game.Pid != pid) { StopProfile(); return; } if (p.Mouse) GuardOn(p); else GuardOff(); profState = p.Name + "'s profile is on" + (bad.Count > 0 ? ", but this didn't work: " + string.Join(", ", bad) : "") + "."; ShowProfiles(); if (bad.Count > 0) try { tray.ShowBalloonTip(8000, p.Name + "'s profile isn't fully on", "This didn't work: " + string.Join(", ", bad) + ".", ToolTipIcon.Warning); } catch (Exception) { } }); } catch (InvalidOperationException) { Profiles.Back(); } }) { IsBackground = true, Name = "profile" }; t.SetApartmentState(ApartmentState.STA); t.Start();
    }
    // a profile changed while its game runs: put the old one back and switch the new one on
    void AgainProfile(string exe)
    {
        if (TestMode != 0 || game == null || !game.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)) return; Profile p = Profiles.For(exe); if (p == null || p.Empty) { StopProfile(); OverlayTick(); return; }
        OverlayBack(); StartProfile(game); OverlayTick();   // Start puts back what is written down before it does anything else
    }
    void OverlayBack() { if (overWas < 0) return; if (overlayPos == overWas || overWas == 0) overlayPos = overWas; overlayOff = offWas; overWas = -1; }
    void StopProfile()
    {
        if (TestMode != 0) return; GuardOff(); OverlayBack(); profState = ""; ShowProfiles(); if (!Profiles.Active) return; Thread t = new Thread(delegate() { Profiles.Back(); }) { Name = "profile back" }; t.SetApartmentState(ApartmentState.STA); t.Start(); if (closing) t.Join(5000);
    }
    void MendProfile() { if (TestMode == 0 && Profiles.Active) { Thread t = new Thread(delegate() { Profiles.Back(); }) { Name = "profile back" }; t.SetApartmentState(ApartmentState.STA); t.Start(); } }   // left over from a crash

    // ---- the window
    public void OpenProfiles()
    {
        if (profForm != null) { profForm.Activate(); return; } Profiles.Load(); int w = Skin.S(720), y = Skin.S(14); Form d = new Form { Text = "Game Profiles", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Skin.Back, ForeColor = Skin.Text, Font = new Font("Segoe UI", 9.5f), KeyPreview = true };
        d.Controls.Add(new Label { Text = "Pick settings once per game. They switch on when it starts and go back when it closes. RevoScope has to be open or in the tray.", UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), Skin.S(42)) }); y += Skin.S(48); ContextMenuStrip m = new ContextMenuStrip(), pick = new ContextMenuStrip(); Grid g = new Grid();
        Sheet(g, "Game profiles", new[] { "Game", "While It Runs", "FPS Limit", "Cores" }, new[] { 20, 42, 18, 20 }, delegate(int i) { }, delegate(string k) { profPicked = k; }, m); m.Items.Add("Change", null, delegate { EditProfile(profPicked, null); }); m.Items.Add("Remove", null, delegate { DropProfile(); }); Dress(m); Dress(pick); g.Dock = DockStyle.None; g.Visible = true; g.Bounds = new Rectangle(Skin.S(10), y, w - Skin.S(20), Skin.S(220)); d.Controls.Add(g); y += Skin.S(228);
        Label n = new Label { UseMnemonic = false, ForeColor = Skin.Muted, AutoEllipsis = true, Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), Skin.S(24)) }; d.Controls.Add(n); y += Skin.S(32); Button add = new Button { Text = "Add Game  \u25BE", Bounds = new Rectangle(Skin.S(18), y, Skin.S(116), Skin.S(32)) }, change = new Button { Text = "Change" }, drop = new Button { Text = "Remove" }, close = new Button { Text = "Close" }; Flat(add); d.Controls.Add(add); int bx = w - Skin.S(12); foreach (Button b in new[] { close, drop, change }) { bx -= Skin.S(98); b.SetBounds(bx, y, Skin.S(92), Skin.S(32)); Flat(b); d.Controls.Add(b); }
        add.Click += delegate
        {
            pick.Items.Clear(); HashSet<string> had = new HashSet<string>(Profiles.All.Select(p => p.Exe), StringComparer.OrdinalIgnoreCase); foreach (Proc x in procs.Where(p => Pins.IsGame(Procs.PathOf(p.Pid)) && !had.Contains(p.Name)).GroupBy(p => p.Name.ToLowerInvariant()).Select(q => q.First()).ToList()) { string e = x.Name, t = game != null && game.Pid == x.Pid ? game.Name : Tasks.Plain(e); pick.Items.Add(t + "  (Running)", null, delegate { EditProfile(e, t); }); } foreach (FpsLimit l in Rtss.All().Where(q => q.Inside && !had.Contains(q.Exe) && !procs.Any(p => p.Name.Equals(q.Exe, StringComparison.OrdinalIgnoreCase)))) { string e = l.Exe; pick.Items.Add(Tasks.Plain(e), null, delegate { EditProfile(e, null); }); } if (pick.Items.Count > 0) pick.Items.Add(new ToolStripSeparator());
            pick.Items.Add("Another Game...", null, delegate { using (System.Windows.Forms.OpenFileDialog f = new System.Windows.Forms.OpenFileDialog { Filter = "Games|*.exe", Title = "Game for a profile" }) if (f.ShowDialog(this) == DialogResult.OK) EditProfile(Path.GetFileName(f.FileName), null); }); pick.Show(add, 0, add.Height);
        };
        change.Click += delegate { EditProfile(profPicked, null); }; drop.Click += delegate { DropProfile(); }; close.Click += delegate { d.Close(); }; d.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) d.Close(); }; d.FormClosed += delegate { profForm = null; profGrid = null; m.Dispose(); pick.Dispose(); d.Dispose(); }; d.ClientSize = new Size(w, y + Skin.S(44)); d.StartPosition = FormStartPosition.Manual; d.Location = new Point(Left + (Width - d.Width) / 2, Math.Max(0, Top + (Height - d.Height) / 2)); profForm = d; profGrid = g; profNote = n; profPicked = null; ShowProfiles(); d.Show(this);
    }
    void ShowProfiles()
    {
        if (profGrid == null) return; List<Profile> l = Profiles.All.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList(); if (!l.Any(p => p.Exe == profPicked)) profPicked = null; Fill(profGrid, l.Select(p => p.Exe).ToList(), l.Select(p => new[] { p.Name, p.Say(PlanSay), Rtss.Say(Rtss.For(p.Exe)), CoreSay(Chip, p.Exe) }).ToList(), l.Select(p => p.Empty).ToList(), l.Select(p => p.Exe + "\n" + Wrap(p.Say(PlanSay)) + (p.Pause.Count > 1 ? "\nPauses: " + Wrap(string.Join(", ", p.Pause.Select(Tasks.Plain))) : "")).ToArray(), -1, profPicked);
        profNote.Text = profState != "" ? profState : l.Count == 0 ? "No profiles yet. Add a game to start." : "";
    }
    List<string> Pausable() { int me = Process.GetCurrentProcess().SessionId; string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).Substring(2).ToLowerInvariant() + "\\"; return procs.Where(p => Freezer.Can(p.Name)).GroupBy(p => p.Name.ToLowerInvariant()).Select(g => g.First()).Where(p => { string t = Pins.Tail(Procs.PathOf(p.Pid) ?? ""); if (t == "" || t.StartsWith(win) || t.StartsWith(win.TrimStart('\\')) || Pins.IsGame(t)) return false; try { using (Process q = Process.GetProcessById(p.Pid)) return q.SessionId == me; } catch (Exception) { return false; } }).Select(p => p.Name).ToList(); }
    static List<int> PrimaryRates()
    {
        try { Monitor2 mon = Monitors.List().FirstOrDefault(m => m.Main) ?? Monitors.List().FirstOrDefault(); if (mon == null) return new List<int>(); return Monitors.Modes(mon).Where(m => m.W == mon.W && m.H == mon.H).Select(m => m.Hz).Distinct().OrderByDescending(r => r).ToList(); }
        catch (Exception) { return new List<int>(); }
    }
    static List<SoundDevice> OutputDevices()
    {
        try { return Sound.List(false); } catch (Exception) { return new List<SoundDevice>(); }
    }
    void EditProfile(string exe, string name)
    {
        if (exe == null) { Message("Game Profiles", "Pick a game first", "Click one in the list, then Change. Or add a new one."); return; } if (Pins.IsGuard(exe) || Pins.IsVital(exe)) { Message("Game Profiles", Tasks.Plain(exe) + " isn't a game", "Pick the game's own program."); return; } Profile p = Profiles.For(exe), old = p; if (p == null) p = new Profile { Exe = exe, Name = name ?? (game != null && game.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase) ? game.Name : Tasks.Plain(exe)) };
        using (ProfileDialog d = new ProfileDialog(p, Plans.All(), Hdr.Now(Screen.PrimaryScreen.DeviceName) != null, false, PrimaryRates(), OutputDevices(), Pausable(), () => Rtss.Say(Rtss.For(exe)), delegate { ChangeLimit(exe); }, () => CoreSay(Chip, exe), delegate { MovePicked(exe); }))
        {
            if (d.ShowDialog(profForm ?? (IWin32Window)this) != DialogResult.OK) return; Profile q = d.Made; try { Profiles.Put(exe, q); } catch (Exception e) { Message("Game Profiles", "The profile wasn't saved", e.Message); return; } if (q.Mouse && mouseHome == null && game == null) ThreadPool.QueueUserWorkItem(delegate { lock (mouseOwn) try { Mouse2 m = Mouse2.Find().FirstOrDefault(); if (m != null) GuardMine(m); } catch (Exception) { } });   /* how the mouse is now is what comes back after the game */ profPicked = exe; AgainProfile(exe); ShowProfiles();
        }
    }
    void DropProfile() { if (profPicked == null) { Message("Game Profiles", "Pick a game first", "Click one in the list, then Remove."); return; } Profile p = Profiles.For(profPicked); if (p == null) return; using (AskDialog d = new AskDialog("Game Profiles", "Remove the profile for " + p.Name + "?", "Its FPS limit and cores stay as they are.", "Remove")) if (d.ShowDialog(this) != DialogResult.Yes) return; try { Profiles.Put(p.Exe, null); } catch (Exception e) { Message("Game Profiles", "The profile wasn't removed", e.Message); } AgainProfile(p.Exe); profPicked = null; ShowProfiles(); }
    public void TestProfiles(string file)   // pictures of both windows, nothing is saved
    {
        Action<Form, string> shot = (f, n) => { Application.DoEvents(); using (Bitmap b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + n); } }; Profiles.Load(); List<int> rates = PrimaryRates(); List<SoundDevice> sounds = OutputDevices(); Profile p = new Profile { Exe = "HuntGame.exe", Name = "Hunt Showdown 1896", Quiet = true, Overlay = 1, RefreshHz = rates.FirstOrDefault(), SoundId = sounds.Count > 0 ? sounds[0].Id : "", SoundName = sounds.Count > 0 ? sounds[0].Name : "", Dpi = 900, Steps = "800, 900, 1600", Rate = 1000, Plan = Plans.Active().ToString(), Pause = new List<string> { "SignalRgb.exe" } }; Profiles.All = new List<Profile> { p, new Profile { Exe = "cod.exe", Name = "Call of Duty HQ" } }; OpenProfiles(); shot(profForm, ".prof.png");
        using (ProfileDialog d = new ProfileDialog(p, Plans.All(), true, true, rates, sounds, Pausable(), () => Rtss.Say(Rtss.For(p.Exe)), delegate { }, () => CoreSay(Chip, p.Exe), delegate { })) { d.Show(profForm); shot(d, ".edit.png"); d.Close(); } using (ProfileDialog d = new ProfileDialog(new Profile { Exe = "cod.exe", Name = "Call of Duty HQ" }, Plans.All(), true, false, rates, sounds, Pausable(), () => "", delegate { }, () => "", delegate { })) { d.Show(profForm); shot(d, ".empty.png"); File.WriteAllText(file + ".move.txt", d.TestMove("1600, 1400, 1200")); d.Close(); } profForm.Close();
    }
}
