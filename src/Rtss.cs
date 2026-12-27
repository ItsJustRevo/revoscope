// RevoScope - FPS limits per game, applied by RivaTuner Statistics Server (RTSS) if the user has it installed.
// RevoScope only changes RTSS's own settings, through the calls RTSS offers other apps. It ships no part of RTSS and never goes inside a game itself.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

class FpsLimit { public string Exe; public double Fps; public int Mode, Level; public bool Inside { get { return Level > 0; } } }   // Mode: 0 async, 1 front edge sync, 2 back edge sync. Level: how hard RTSS looks for this game, 0 stays out of it, 1 low, 2 medium, 3 high

static class Rtss
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string file, IntPtr zero, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr lib, string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] delegate void ByName(string profile);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] delegate int Prop(string name, ref int value, int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Plain();
    public static readonly string[] Modes = { "Async", "Front Edge Sync", "Back Edge Sync" }; public const string Site = "https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download/";

    public static string Pretend;   // only set by the test mode that takes pictures: "none", "outside" or "stopped"
    static string Listed { get { try { using (RegistryKey h = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)) using (RegistryKey k = h.OpenSubKey(@"SOFTWARE\Unwinder\RTSS")) return k == null ? null : k.GetValue("InstallDir") as string; } catch (Exception) { return null; } } }
    public static int Judge(string d)   // 0: not there, 1: there, but in a folder other programs may be able to change, 2: fine to use
    {
        try { if (string.IsNullOrEmpty(d)) return 0; d = Path.GetFullPath(d).TrimEnd('\\'); if (!File.Exists(Path.Combine(d, "RTSSHooks64.dll")) || !File.Exists(Path.Combine(d, "RTSS.exe"))) return 0; return new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Any(f => d.StartsWith(Environment.GetFolderPath(f) + "\\", StringComparison.OrdinalIgnoreCase)) ? 2 : 1; } catch (Exception) { return 0; }
    }
    public static string Found { get { if (Pretend == "none") return null; string d = Listed; return Judge(d) == 0 ? null : Path.GetFullPath(d).TrimEnd('\\'); } }   // good enough to read limits from
    public static string Dir { get { return Pretend == "none" || Pretend == "outside" || Judge(Listed) != 2 ? null : Found; } }   // only a copy under Program Files is ever loaded or started, because administrators alone can write there
    public static bool Running { get { if (Pretend == "stopped") return false; Process[] p = Process.GetProcessesByName("RTSS"); foreach (Process x in p) x.Dispose(); return p.Length > 0; } }
    public static string Version { get { string d = Dir; return d == null ? "" : FileVersionInfo.GetVersionInfo(Path.Combine(d, "RTSS.exe")).ProductVersion; } }

    static FpsLimit Read(string file)
    {
        Dictionary<string, string> v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); string part = ""; foreach (string l in File.ReadAllLines(file)) { if (l.StartsWith("[")) { part = l.Trim('[', ']', ' '); continue; } int i = l.IndexOf('='); if (i > 0) v[part + "." + l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); }
        Func<string, int> n = k => { string s; int x; return v.TryGetValue(k, out s) && int.TryParse(s, out x) ? x : 0; }; string name = Path.GetFileName(file); if (name.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4); return new FpsLimit { Exe = name, Fps = n("Framerate.Limit") / (double)Math.Max(1, n("Framerate.LimitDenominator")), Mode = n("Framerate.SyncLimiter"), Level = n("Hooking.EnableHooking") != 1 ? 0 : n("Hooking.HookLoadLibrary") == 1 ? 3 : n("Hooking.HookDirectDraw") == 1 ? 2 : 1 };
    }
    public static List<FpsLimit> All()
    {
        List<FpsLimit> l = new List<FpsLimit>(); string d = Found; if (d == null) return l; try { foreach (string f in Directory.GetFiles(Path.Combine(d, "Profiles"), "*.exe.cfg")) try { l.Add(Read(f)); } catch (IOException) { } } catch (Exception) { } return l;
    }
    public static FpsLimit For(string exe) { return string.IsNullOrEmpty(exe) ? null : All().FirstOrDefault(p => p.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)); }
    public static string Say(FpsLimit p) { return p == null || p.Fps <= 0 ? "No limit" : p.Fps.ToString("0.##") + " FPS, " + (p.Mode >= 0 && p.Mode < Modes.Length ? Modes[p.Mode].ToLowerInvariant() : "another mode"); }
    public static string Hold(FpsLimit p) { return p == null ? "-" : p.Fps.ToString("0", CultureInfo.InvariantCulture) + "|" + p.Mode + "|" + p.Level; }

    public const string Mark = "RTSS was limiting this game";
    // RTSS pauses a game inside the call that PresentMon times, so the delay readings aren't right while it holds the FPS
    public static string Note(string exe, double? fps)
    {
        if (!fps.HasValue || !Running) return null; FpsLimit p = For(exe); return p == null || !p.Inside || p.Fps <= 0 || fps.Value < p.Fps * 0.95 ? null : Mark + " to " + p.Fps.ToString("0.##") + " FPS (" + (p.Mode >= 0 && p.Mode < Modes.Length ? Modes[p.Mode].ToLowerInvariant() : "another mode") + "). Response time can't be measured correctly then, so it's left out.";
    }

    static DateTime looked; static string lookedFor; static bool holds; static double cap;
    public static bool Holds(string exe, double? fps)   // asked with every reading, so the profile is read again only every few seconds
    {
        if (string.IsNullOrEmpty(exe) || !fps.HasValue) return false; if (lookedFor != exe || (DateTime.Now - looked).TotalSeconds > 3) { looked = DateTime.Now; lookedFor = exe; FpsLimit p = Running ? For(exe) : null; holds = p != null && p.Inside && p.Fps > 0; cap = holds ? p.Fps : 0; } return holds && fps.Value >= cap * 0.97;   // while RTSS holds the FPS, it sits right at the limit
    }

    public static string Refuse(string exe)
    {
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows); if (string.IsNullOrEmpty(exe) || exe.Length > 100 || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || exe.Any(c => c > 126)) return "Pick the game's .exe file."; return exe.StartsWith("RevoScope", StringComparison.OrdinalIgnoreCase) ? "That's this app." : File.Exists(Path.Combine(win, exe)) || File.Exists(Path.Combine(win, "System32", exe)) ? "That's a part of Windows, not a game." : Pins.Refuse(exe);
    }
    static T Call<T>(IntPtr lib, string name) where T : class { IntPtr p = GetProcAddress(lib, name); if (p == IntPtr.Zero) throw new EntryPointNotFoundException(name); return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T; }
    public static int Elevated(string exe, string fps, string mode, string level)   // the copy with administrator rights, because RTSS keeps its settings under Program Files. fps "-" removes the profile
    {
        int n = 0, m = 0, l = 0; string d = Dir; if (d == null) return 2; if (Refuse(exe) != null || fps != "-" && (!int.TryParse(fps, out n) || n < 0 || n > 1000 || !int.TryParse(mode, out m) || m < 0 || m > 2 || !int.TryParse(level, out l) || l < 0 || l > 3)) return 87;
        try
        {
            IntPtr lib = LoadLibraryEx(Path.Combine(d, "RTSSHooks64.dll"), IntPtr.Zero, 8); if (lib == IntPtr.Zero) return Marshal.GetLastWin32Error(); Plain update = Call<Plain>(lib, "UpdateProfiles"); if (fps == "-") { Call<ByName>(lib, "DeleteProfile")(exe); update(); return For(exe) == null ? 0 : 5; }
            Prop set = Call<Prop>(lib, "SetProfileProperty"); Call<ByName>(lib, "LoadProfile")(exe); int one = 1; if (set("FramerateLimit", ref n, 4) == 0 || set("SyncLimiter", ref m, 4) == 0 || set("AppDetectionLevel", ref l, 4) == 0) return 50; set("FramerateLimitDenominator", ref one, 4);
            Call<ByName>(lib, "SaveProfile")(exe); update(); FpsLimit now = For(exe); return now != null && (int)now.Fps == n && now.Mode == m && now.Level == l ? 0 : 5;
        }
        catch (EntryPointNotFoundException) { return 50; }
    }
    public static string Line(string exe, string held) { string[] p = held.Split('|'); return p.Length != 3 ? "--rtss \"" + exe + "\" - 0 0" : "--rtss \"" + exe + "\" " + p[0] + " " + p[1] + " " + p[2]; }
}

class LimitDialog : Form
{
    readonly NumericUpDown fps = new NumericUpDown(); readonly Pick how = new Pick(); static readonly int[] Order = { 0, 2, 1 };
    static readonly string[] About = { "Least delay. Best for shooters.", "Little delay. Frames start at an even pace.", "Smoothest, but adds the most delay. Good for slower games." };
    public int Fps { get { return (int)fps.Value; } }
    public int Mode { get { return Order[Math.Max(0, how.SelectedIndex)]; } }
    public LimitDialog(string name, FpsLimit now, int hz)
    {
        int w = Skin.S(470), x0 = Skin.S(20), y = Skin.S(16); Text = "FPS Limit"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f);
        Controls.Add(new Label { Text = "FPS Limit for " + name, UseMnemonic = false, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 13f), Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), Skin.S(28)) }); y += Skin.S(42);
        Controls.Add(new Label { Text = "Highest FPS", AutoSize = true, Location = new Point(x0, y + Skin.S(4)) }); fps.Minimum = 0; fps.Maximum = 1000; fps.Value = (decimal)Math.Max(0, Math.Min(1000, now != null ? now.Fps : Math.Max(30, hz - 3))); fps.BackColor = Skin.Panel; fps.ForeColor = Skin.Text; fps.BorderStyle = BorderStyle.FixedSingle; fps.AccessibleName = "Highest FPS, 0 for no limit"; fps.SetBounds(Skin.S(130), y, Skin.S(80), Skin.S(28)); Controls.Add(fps); if (hz > 40) { Button b = new Button { Text = (hz - 3) + " for a " + hz + " Hz Screen", AutoSize = true }; Dress(b); b.Location = new Point(Skin.S(222), y - Skin.S(3)); b.Click += delegate { fps.Value = hz - 3; }; Controls.Add(b); } y += Skin.S(34);
        Controls.Add(new Label { Text = "0 means no limit. A few FPS below your screen's refresh rate suits FreeSync and G-Sync.", UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(x0, y, w - Skin.S(40), Skin.S(38)) }); y += Skin.S(46);
        Label say = new Label { UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(x0, y + Skin.S(36), w - Skin.S(40), Skin.S(22)) }; Controls.Add(new Label { Text = "How It Limits", AutoSize = true, Location = new Point(x0, y + Skin.S(5)) }); how.Fill(Order.Select(i => Rtss.Modes[i]).ToArray()); Dress(how); how.TextAlign = ContentAlignment.MiddleLeft; how.AccessibleName = "How it limits"; how.SetBounds(Skin.S(130), y, Skin.S(200), Skin.S(30)); how.SelectedIndexChanged += delegate { say.Text = About[Math.Max(0, how.SelectedIndex)]; }; how.SelectedIndex = now == null ? 0 : Math.Max(0, Array.IndexOf(Order, now.Mode)); say.Text = About[how.SelectedIndex]; Controls.Add(how); Controls.Add(say); y += Skin.S(68);
        Controls.Add(new Label { Text = "RTSS does this from inside the game, and some anti-cheats restrict that. Try the game's own FPS limit first, since it usually adds the least delay.", UseMnemonic = false, ForeColor = Skin.Warm, Bounds = new Rectangle(x0, y, w - Skin.S(40), Skin.S(42)) }); y += Skin.S(52);
        Button go = new Button { Text = "Save", DialogResult = DialogResult.Yes }, no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel }; Dress(go); Dress(no); no.SetBounds(w - Skin.S(116), y, Skin.S(98), Skin.S(32)); go.SetBounds(w - Skin.S(222), y, Skin.S(98), Skin.S(32)); go.FlatAppearance.BorderColor = Skin.Accent; Controls.Add(go); Controls.Add(no); AcceptButton = go; CancelButton = no; ClientSize = new Size(w, y + Skin.S(48));
    }
    static void Dress(Button b) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; }
}

partial class Form1
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct DevMode { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; public short Spec, Driver, Size, Extra; public int Fields, X, Y, Turn, Fixed; public short Color, Duplex, YRes, TT, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName; public short LogPixels; public int Bits, W, H, Flags, Hz, A, B, C, D, E, F, G, I; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DevMode d);
    static int TopHz() { int best = 0; foreach (Screen s in Screen.AllScreens) { DevMode d = new DevMode(); d.Size = (short)Marshal.SizeOf(typeof(DevMode)); if (EnumDisplaySettings(s.DeviceName, -1, ref d)) best = Math.Max(best, d.Hz); } return best; }

    readonly Button limitButton = new Button(); Form limitForm; Grid limitGrid; Label limitNote; Button limitStart; string limitPicked;
    void LimitButton() { limitButton.Text = "FPS Limit"; limitButton.AutoSize = true; Flat(limitButton); limitButton.Visible = false; limitButton.Click += delegate { OpenLimits(); }; }
    void OpenLimits()
    {
        if (limitForm != null) { limitForm.Activate(); return; } Radeon card = Radeon.Card; if (card == null && !RtssThere()) return;
        int w = Skin.S(600), y = Skin.S(14); Form d = new Form { Text = "FPS Limit", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Skin.Back, ForeColor = Skin.Text, Font = new Font("Segoe UI", 9.5f), KeyPreview = true };
        d.Controls.Add(new Label { Text = "RevoScope sets these limits in RTSS, so you don't have to open it. Changes reach a running game right away.", UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), Skin.S(42)) }); y += Skin.S(48);
        Grid g = new Grid(); ContextMenuStrip m = new ContextMenuStrip(); Sheet(g, "FPS limits", new[] { "Game", "Highest FPS", "How It Limits" }, new[] { 46, 22, 32 }, delegate(int i) { }, delegate(string k) { limitPicked = k; }, m); m.Items.Add("Change", null, delegate { ChangeLimit(limitPicked); }); m.Items.Add("Remove", null, delegate { DropLimit(); }); Dress(m); g.Dock = DockStyle.None; g.Visible = true; g.Bounds = new Rectangle(Skin.S(10), y, w - Skin.S(20), Skin.S(200)); d.Controls.Add(g); y += Skin.S(208);
        Label n = new Label { UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(18), y + Skin.S(6), w - Skin.S(160), Skin.S(24)) }; Button start = new Button { Text = "Start RTSS", Bounds = new Rectangle(w - Skin.S(124), y, Skin.S(106), Skin.S(32)) }; Flat(start); d.Controls.Add(n); d.Controls.Add(start); y += Skin.S(42);
        Button add = new Button { Text = "Add Game  \u25BE", Bounds = new Rectangle(Skin.S(18), y, Skin.S(116), Skin.S(32)) }, change = new Button { Text = "Change" }, drop = new Button { Text = "Remove" }, close = new Button { Text = "Close" }; Flat(add); d.Controls.Add(add); int bx = w - Skin.S(12); foreach (Button b in new[] { close, drop, change }) { bx -= Skin.S(98); b.SetBounds(bx, y, Skin.S(92), Skin.S(32)); Flat(b); d.Controls.Add(b); }
        y += Skin.S(46); if (card != null) try
        {
            d.Controls.Add(new Panel { BackColor = Skin.Line, Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), 1) }); y += Skin.S(12);
            CheckBox box = new CheckBox { Text = "Cool and Quiet: limit every game in the AMD driver to", AutoSize = true, Checked = card.On, Location = new Point(Skin.S(18), y + Skin.S(2)) }; NumericUpDown num = new NumericUpDown { Minimum = card.Min, Maximum = card.Max, Value = Math.Max(card.Min, Math.Min(card.Max, card.Fps)), BackColor = Skin.Panel, ForeColor = Skin.Text, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "FPS for Cool and Quiet" }; d.Controls.Add(box); num.SetBounds(box.Left + box.PreferredSize.Width + Skin.S(8), y, Skin.S(70), Skin.S(28)); d.Controls.Add(num); d.Controls.Add(new Label { Text = "FPS", AutoSize = true, Location = new Point(num.Right + Skin.S(6), y + Skin.S(4)) }); y += Skin.S(34);
            d.Controls.Add(new Label { Text = "Saves heat and power without going inside the game, but adds a lot more delay than RTSS. Best for single-player games.", UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), Skin.S(40)) }); y += Skin.S(44);
            box.CheckedChanged += delegate { SetCool(box, num); }; System.Windows.Forms.Timer wait = new System.Windows.Forms.Timer { Interval = 700 }; wait.Tick += delegate { wait.Stop(); if (box.Checked) SetCool(box, num); }; num.ValueChanged += delegate { wait.Stop(); wait.Start(); }; d.FormClosing += delegate { if (wait.Enabled) { wait.Stop(); if (box.Checked) SetCool(box, num); } wait.Dispose(); };
        }
        catch (Exception) { }
        ContextMenuStrip pick = new ContextMenuStrip(); add.Click += delegate
        {
            pick.Items.Clear(); foreach (string x in procs.Where(p => Pins.IsGame(Procs.PathOf(p.Pid)) && Rtss.Refuse(p.Name) == null).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p)) { string e = x; pick.Items.Add(Tasks.Plain(e) + "  (Running)", null, delegate { ChangeLimit(e); }); } if (pick.Items.Count > 0) pick.Items.Add(new ToolStripSeparator());
            pick.Items.Add("Another Game...", null, delegate { using (System.Windows.Forms.OpenFileDialog f = new System.Windows.Forms.OpenFileDialog { Filter = "Games|*.exe", Title = "Game to limit" }) if (f.ShowDialog(this) == DialogResult.OK) ChangeLimit(Path.GetFileName(f.FileName)); }); pick.Show(add, 0, add.Height);
        }; Dress(pick);
        start.Click += delegate { if (!RtssThere()) return; try { using (Process.Start(new ProcessStartInfo(Path.Combine(Rtss.Dir, "RTSS.exe"), "/s") { UseShellExecute = true })) { } } catch (Exception e) { Message("FPS Limit", "RTSS didn't start", e.Message); } }; change.Click += delegate { if (limitPicked == null) Message("FPS Limit", "Pick a game first", "Click one in the list, then Change."); else ChangeLimit(limitPicked); }; drop.Click += delegate { DropLimit(); }; close.Click += delegate { d.Close(); }; d.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) d.Close(); };
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 2000 }; t.Tick += delegate { ShowLimits(); }; t.Start(); d.FormClosed += delegate { t.Dispose(); limitForm = null; limitGrid = null; m.Dispose(); pick.Dispose(); d.Dispose(); }; d.ClientSize = new Size(w, y + Skin.S(6)); d.StartPosition = FormStartPosition.Manual; d.Location = new Point(Left + (Width - d.Width) / 2, Math.Max(0, Top + (Height - d.Height) / 2)); limitForm = d; limitGrid = g; limitNote = n; limitStart = start; limitPicked = null; ShowLimits(); d.Show(this);
    }
    void ShowLimits()
    {
        if (limitGrid == null) return; List<FpsLimit> l = Rtss.All().Where(p => p.Inside).OrderBy(p => p.Exe, StringComparer.OrdinalIgnoreCase).ToList(); if (!l.Any(p => p.Exe == limitPicked)) limitPicked = null;
        Fill(limitGrid, l.Select(p => p.Exe).ToList(), l.Select(p => new[] { Tasks.Plain(p.Exe), p.Fps <= 0 ? "No limit" : p.Fps.ToString("0.##"), p.Fps <= 0 ? "" : p.Mode >= 0 && p.Mode < Rtss.Modes.Length ? Rtss.Modes[p.Mode] : "Set in RTSS" }).ToList(), l.Select(p => p.Fps <= 0).ToList(), l.Select(p => p.Exe).ToArray(), -1, limitPicked); bool there = Rtss.Dir != null, outside = !there && Rtss.Found != null, on = there && Rtss.Running; limitStart.Text = there ? "Start RTSS" : outside ? "Why?" : "Get RTSS"; limitStart.Visible = !on; limitNote.ForeColor = on ? Skin.Muted : Skin.Warm; limitNote.Text = on ? "RTSS " + Rtss.Version + " is running." : outside ? "RTSS is outside Program Files, so it can't be changed here." : !there ? "RTSS isn't installed. Limits per game need it." : "RTSS isn't running, so no limit is active.";
    }
    void SetLimit(string exe, FpsLimit want, string failed, string what)
    {
        string old = Rtss.Hold(Rtss.For(exe)); Admin("FPS Limit", Rtss.Line(exe, Rtss.Hold(want)), failed, delegate { Note("FPS Limit", exe, Tasks.Plain(exe), what, old); limitPicked = exe; ShowLimits(); });
    }
    void ChangeLimit(string exe)
    {
        if (changing || exe == null || !RtssThere()) return; string shown = Tasks.Plain(exe), no = Rtss.Refuse(exe); if (no != null) { Message("FPS Limit", shown + " can't get a limit", no); return; } FpsLimit now = Rtss.For(exe), want;
        using (LimitDialog d = new LimitDialog(shown, now != null && now.Inside ? now : null, TopHz())) { if (d.ShowDialog(this) != DialogResult.Yes) return; want = new FpsLimit { Exe = exe, Fps = d.Fps, Mode = d.Mode, Level = now == null ? 1 : Math.Max(1, now.Level) }; }
        SetLimit(exe, want, "The limit wasn't changed", Rtss.Say(now != null && now.Inside ? now : null) + " to " + Rtss.Say(want).ToLowerInvariant().Replace(" fps", " FPS"));
    }
    void Unlag(Recording r, Cut c)   // a capture made while RTSS held the FPS has no usable response times
    {
        const string Mark = Rtss.Mark; Recording.Figures f = r.Work(0, r.Length); if (c.Exe != null) r.Held = f == null ? null : Rtss.Note(c.Exe, f.Fps);
        else try { string p = Path.Combine(Session.Folder, c.Base + ".txt"); string l = File.Exists(p) ? File.ReadAllLines(p).FirstOrDefault(x => x.Contains(Mark)) : null; if (l != null) r.Held = l.Substring(l.IndexOf(Mark)); } catch (IOException) { }
        if (r.Held != null) for (int i = 0; i < r.Input.Count; i++) r.Input[i] = r.Lag[i] = float.NaN;
    }
    bool RtssThere()
    {
        if (Rtss.Dir != null) return true; string at = Rtss.Found; if (at != null) { Message("FPS Limit", "RTSS is in a folder RevoScope can't use", "It's in " + (at.Length > 45 ? at.Substring(0, 42) + "..." : at) + ". For safety, RevoScope only uses it from Program Files, where other apps can't swap its files. Reinstall it there."); return false; } using (AskDialog a = new AskDialog("FPS Limit", "This needs RivaTuner Statistics Server", "RTSS is a free app that limits FPS with very little delay. RevoScope can run it for you, but can't include it. Try the game's own FPS limit first.", "Get RTSS")) if (a.ShowDialog(this) == DialogResult.Yes) try { Process.Start(Rtss.Site); } catch (Exception) { } return false;
    }
    void SetCool(CheckBox box, NumericUpDown n)
    {
        Radeon r = Radeon.Card; if (r == null) return; try { string old = r.Hold; r.Set(box.Checked, (int)n.Value); if (r.Hold != old) Note("Cool and Quiet", "radeon", "AMD driver limit", CoolSay(old) + " to " + CoolSay(r.Hold).ToLowerInvariant().Replace(" fps", " FPS"), old); } catch (Exception e) { Message("FPS Limit", "The AMD limit wasn't changed", e.Message); }
    }
    static string CoolSay(string held) { string[] p = held.Split('|'); return p[0] == "1" ? p[1] + " FPS" : "Off"; }
    void DropLimit()
    {
        if (changing) return; if (limitPicked == null) { Message("FPS Limit", "Pick a game first", "Click one in the list, then Remove."); return; } string exe = limitPicked, shown = Tasks.Plain(exe); FpsLimit now = Rtss.For(exe); if (now == null || !RtssThere()) return;
        using (AskDialog d = new AskDialog("FPS Limit", "Remove " + shown + "?", "RTSS stops limiting it and stays out of the game from the next start. Its other RTSS settings are kept.", "Remove")) if (d.ShowDialog(this) != DialogResult.Yes) return; SetLimit(exe, new FpsLimit { Exe = exe, Fps = 0, Mode = Math.Max(0, Math.Min(2, now.Mode)), Level = 0 }, "The limit wasn't removed", Rtss.Say(now) + " to no limit");
    }
    public void TestRtss(string file, string how)   // pictures of what someone without a usable RTSS sees
    {
        Rtss.Pretend = how; int n = 0; System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 400 }; t.Tick += delegate { AskDialog a = Application.OpenForms.OfType<AskDialog>().FirstOrDefault(); if (a == null) return; using (Bitmap b = new Bitmap(a.Width, a.Height)) { a.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".ask" + ++n + ".png"); } a.Close(); }; t.Start();
        RtssThere(); OpenLimits(); if (limitForm != null) { Application.DoEvents(); using (Bitmap b = new Bitmap(limitForm.Width, limitForm.Height)) { limitForm.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".window.png"); } if (how != "stopped") { ChangeLimit("HuntGame.exe"); limitPicked = "HuntGame.exe"; DropLimit(); } limitForm.Close(); } t.Dispose(); File.WriteAllText(file + ".done.txt", how + ": " + n + " messages, usable " + (Rtss.Dir != null) + ", readable " + (Rtss.Found != null) + ", limits read " + Rtss.All().Count);
    }
    public void TestLimits(string file) { Action<Form, string> shot = (f, n) => { Application.DoEvents(); using (Bitmap b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + n); } }; using (LimitDialog d = new LimitDialog("HuntGame", null, 240)) { d.Show(this); shot(d, ".limit.png"); } OpenLimits(); if (limitForm != null) { shot(limitForm, ".limits.png"); limitForm.Close(); } }
}
