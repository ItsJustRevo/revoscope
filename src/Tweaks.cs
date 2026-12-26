// RevoScope - Windows' own gaming, graphics and power settings in one place.
// Only settings Windows itself offers, written the way Windows writes them, so everything here can be undone here or in Settings.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class Tweak { public string Id, Name, About, When; public bool Admin; public bool? On; }   // On: null = never set, Windows decides

static class Tweaks
{
    const string Dx = @"Software\Microsoft\DirectX\UserGpuPreferences", DxName = "DirectXUserGlobalSettings", Bar = @"Software\Microsoft\GameBar", Dvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR", Store = @"System\GameConfigStore", Gpu = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfoW(int what, int n, int[] v, int save);
    static int? Num(RegistryKey root, string path, string name) { using (RegistryKey k = root.OpenSubKey(path)) { object o = k == null ? null : k.GetValue(name); return o is int ? (int?)(int)o : null; } }
    static void Put(string path, string name, int v) { using (RegistryKey k = Registry.CurrentUser.CreateSubKey(path)) k.SetValue(name, v, RegistryValueKind.DWord); }
    static bool? Yes(int? v) { return v == null ? null : (bool?)(v != 0); }

    // "VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;" - one text value holds several settings, the others are kept
    public static bool? Read(string all, string name) { foreach (string s in (all ?? "").Split(';')) { int e = s.IndexOf('='); if (e > 0 && s.Substring(0, e).Trim() == name) return s.Substring(e + 1).Trim() == "1"; } return null; }
    public static string Write(string all, string name, bool on) { List<string> l = (all ?? "").Split(';').Where(s => s.Trim() != "" && s.Split('=')[0].Trim() != name).ToList(); l.Add(name + "=" + (on ? "1" : "0")); return string.Join(";", l) + ";"; }
    static string DxText() { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Dx)) return k == null ? null : k.GetValue(DxName) as string; }

    public static List<Tweak> Sample()
    {
        string dx = DxText(); int? hags = Num(Registry.LocalMachine, Gpu, "HwSchMode"); int[] m = new int[3]; bool got = SystemParametersInfoW(3, 0, m, 0);
        return new List<Tweak> {
            new Tweak { Id = "gamemode", Name = "Game Mode", About = "Windows holds back updates and background work while you play", When = "Next game", On = Yes(Num(Registry.CurrentUser, Bar, "AutoGameModeEnabled")) ?? true },
            new Tweak { Id = "capture", Name = "Game Bar Recording", About = "Lets Xbox Game Bar record clips. Off can save a little performance if you record another way", When = "Next game", On = Yes(Num(Registry.CurrentUser, Dvr, "AppCaptureEnabled")) },
            new Tweak { Id = "hags", Name = "Hardware GPU Scheduling", About = "The graphics card manages its own memory and work. Needed for DLSS frame generation", When = "After a restart", Admin = true, On = hags == null ? null : (bool?)(hags == 2) },
            new Tweak { Id = "windowed", Name = "Optimizations for Windowed Games", About = "Lower delay for older games (DirectX 10 and 11) in windowed and borderless mode", When = "Next game", On = Read(dx, "SwapEffectUpgradeEnable") },
            new Tweak { Id = "vrr", Name = "Variable Refresh Rate", About = "FreeSync or G-Sync for games that don't support it themselves. Needs a monitor that has it", When = "Next game", On = Read(dx, "VRROptimizeEnable") },
            new Tweak { Id = "autohdr", Name = "Auto HDR", About = "Adds HDR to older games. Only works while HDR is on for your monitor", When = "Next game", On = Read(dx, "AutoHDREnable") },
            new Tweak { Id = "mouse", Name = "Enhance Pointer Precision", About = "Mouse acceleration. Most shooter players turn it off for steadier aim", When = "Right away", On = got ? (bool?)(m[2] != 0) : null } };
    }
    // the exact stored values, so undo can also bring back "never set"
    static string S(int? v) { return v.HasValue ? v.Value.ToString() : "-"; }
    static string DxKey(string id) { return id == "windowed" ? "SwapEffectUpgradeEnable" : id == "vrr" ? "VRROptimizeEnable" : "AutoHDREnable"; }
    public static string Raw(string id)
    {
        RegistryKey me = Registry.CurrentUser; int[] m = new int[3];
        switch (id) { case "gamemode": return S(Num(me, Bar, "AutoGameModeEnabled")) + "," + S(Num(me, Bar, "AllowAutoGameMode")); case "capture": return S(Num(me, Dvr, "AppCaptureEnabled")) + "," + S(Num(me, Store, "GameDVR_Enabled")); case "hags": return S(Num(Registry.LocalMachine, Gpu, "HwSchMode")); case "mouse": return SystemParametersInfoW(3, 0, m, 0) ? string.Join(",", m) : null; default: bool? v = Read(DxText(), DxKey(id)); return v == null ? "-" : v.Value ? "1" : "0"; }
    }
    static void Back(string path, string name, string raw) { int v; if (int.TryParse(raw, out v)) Put(path, name, v); else using (RegistryKey k = Registry.CurrentUser.OpenSubKey(path, true)) if (k != null) k.DeleteValue(name, false); }
    public static int Restore(string id, string raw)
    {
        try
        {
            string[] p = raw.Split(','); switch (id)
            {
                case "gamemode": Back(Bar, "AutoGameModeEnabled", p[0]); Back(Bar, "AllowAutoGameMode", p[1]); return 0; case "capture": Back(Dvr, "AppCaptureEnabled", p[0]); Back(Store, "GameDVR_Enabled", p[1]); return 0;
                case "hags": using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Gpu, true)) { if (k == null) return 2; k.DeleteValue("HwSchMode", false); } return 0; case "mouse": return SystemParametersInfoW(4, 0, p.Select(int.Parse).ToArray(), 3) ? 0 : Marshal.GetLastWin32Error();
                case "windowed": case "vrr": case "autohdr": using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Dx)) { string t = Write(k.GetValue(DxName) as string, DxKey(id), raw == "1"); if (raw == "-") t = t.Replace(DxKey(id) + "=0;", ""); if (t == "") k.DeleteValue(DxName, false); else k.SetValue(DxName, t, RegistryValueKind.String); } return 0; default: return 87;
            }
        }
        catch (UnauthorizedAccessException) { return 5; } catch (System.Security.SecurityException) { return 5; }
    }
    public static int Set(string id, bool on)
    {
        try
        {
            switch (id)
            {
                case "gamemode": Put(Bar, "AutoGameModeEnabled", on ? 1 : 0); Put(Bar, "AllowAutoGameMode", on ? 1 : 0); return 0;
                case "capture": Put(Dvr, "AppCaptureEnabled", on ? 1 : 0); Put(Store, "GameDVR_Enabled", on ? 1 : 0); return 0;
                case "hags": using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Gpu, true)) { if (k == null) return 2; k.SetValue("HwSchMode", on ? 2 : 1, RegistryValueKind.DWord); } return 0;
                case "windowed": case "vrr": case "autohdr": using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Dx)) k.SetValue(DxName, Write(k.GetValue(DxName) as string, id == "windowed" ? "SwapEffectUpgradeEnable" : id == "vrr" ? "VRROptimizeEnable" : "AutoHDREnable", on), RegistryValueKind.String); return 0;
                case "mouse": return SystemParametersInfoW(4, 0, on ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 }, 3) ? 0 : Marshal.GetLastWin32Error();
                default: return 87;
            }
        }
        catch (UnauthorizedAccessException) { return 5; } catch (System.Security.SecurityException) { return 5; }
    }
}

static class Plans
{
    [DllImport("powrprof.dll")] static extern int PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, int what, int index, ref Guid g, ref int size);
    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] static extern int PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr set, StringBuilder b, ref int size);
    [DllImport("powrprof.dll")] static extern int PowerGetActiveScheme(IntPtr root, out IntPtr g);
    [DllImport("powrprof.dll")] static extern int PowerSetActiveScheme(IntPtr root, ref Guid g);
    [DllImport("powrprof.dll")] static extern int PowerDuplicateScheme(IntPtr root, ref Guid from, ref IntPtr to);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    static readonly Guid Ultimate = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");
    public static Guid Active() { IntPtr p; if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return Guid.Empty; Guid g = (Guid)Marshal.PtrToStructure(p, typeof(Guid)); LocalFree(p); return g; }
    public static List<KeyValuePair<Guid, string>> All()
    {
        List<KeyValuePair<Guid, string>> l = new List<KeyValuePair<Guid, string>>(); for (int i = 0; i < 50; i++) { Guid g = Guid.Empty; int n = 16; if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, ref g, ref n) != 0) break; StringBuilder b = new StringBuilder(512); n = 1024; l.Add(new KeyValuePair<Guid, string>(g, PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, b, ref n) == 0 ? b.ToString() : g.ToString())); } return l;
    }
    public static int Use(Guid g) { return PowerSetActiveScheme(IntPtr.Zero, ref g); }
    public static int AddUltimate(out Guid made) { Guid from = Ultimate; IntPtr p = IntPtr.Zero; int rc = PowerDuplicateScheme(IntPtr.Zero, ref from, ref p); made = Guid.Empty; if (rc == 0 && p != IntPtr.Zero) { made = (Guid)Marshal.PtrToStructure(p, typeof(Guid)); LocalFree(p); } return rc; }
}

partial class Form1
{
    readonly Grid tweakGrid = new Grid(); readonly Pick planBox = new Pick(); readonly Button tweakSwitch = new Button(), tweakGpu = new Button(), tweakPower = new Button(); readonly ContextMenuStrip tweakMenu = new ContextMenuStrip(); List<Tweak> tweaks = new List<Tweak>(); List<KeyValuePair<Guid, string>> plans = new List<KeyValuePair<Guid, string>>(); string tweakPicked; bool planFill; Guid planShown;
    const string MorePlan = "Add Ultimate Performance";

    void BuildTweaks()
    {
        Sheet(tweakGrid, "Gaming settings", new[] { "Setting", "What It Does", "Now", "Takes Effect" }, new[] { 25, 53, 11, 11 }, delegate(int i) { }, delegate(string k) { tweakPicked = k; ShowTweaks(); }, tweakMenu); tweakMenu.Items.Add("Turn On or Off", null, delegate { SwitchTweak(); }); Dress(tweakMenu); tweakMenu.Opening += delegate { tweakMenu.Items[0].Text = tweakSwitch.Text; };
        tweakSwitch.Text = "Turn Off"; tweakGpu.Text = "Graphics per Game"; tweakPower.Text = "Power Settings"; foreach (Button b in new[] { tweakSwitch, tweakGpu, tweakPower }) { b.AutoSize = true; Flat(b); b.Visible = false; }
        Drop(planBox, "Power plan", new[] { "Power Plan" }, Skin.S(250)); planBox.Visible = false; planBox.SelectedIndexChanged += delegate { if (!planFill) BeginInvoke((Action)PickPlan); }; tweakSwitch.Click += delegate { SwitchTweak(); }; tweakGpu.Click += delegate { Settings("ms-settings:display-advancedgraphics"); }; tweakPower.Click += delegate { Settings("ms-settings:powersleep"); };
    }
    static void Settings(string page) { try { Process.Start(page); } catch (Exception) { } }
    void TweakView(int v) { tweakGrid.Visible = tweakSwitch.Visible = planBox.Visible = tweakGpu.Visible = tweakPower.Visible = v == 16; if (v == 16) LoadTweaks(); }
    void LoadTweaks()
    {
        tweaks = Tweaks.Sample(); ShowTweaks(); planFill = true;
        try { plans = Plans.All(); Guid now = Plans.Active(); List<string> n = plans.Select(p => "Power Plan - " + p.Value).ToList(); if (!plans.Any(p => p.Value.IndexOf("Ultimate", StringComparison.OrdinalIgnoreCase) >= 0)) n.Add(MorePlan); int at = plans.FindIndex(p => p.Key == now); planShown = now; planBox.Fill(n.ToArray()); planBox.SelectedIndex = Math.Max(0, at); } finally { planFill = false; }
    }
    void WatchPlan() { if (Plans.Active() != planShown) LoadTweaks(); }   // tools like Process Lasso change the plan on their own
    void ShowTweaks()
    {
        Fill(tweakGrid, tweaks.Select(t => t.Id).ToList(), tweaks.Select(t => new[] { t.Name, t.About, t.On == null ? "Default" : t.On.Value ? "On" : "Off", t.When }).ToList(), tweaks.Select(t => t.On == false).ToList(), tweaks.Select(t => Wrap(t.About) + (t.On == null ? "\n\nNever changed on this PC, so Windows decides." : "")).ToArray(), -1, tweakPicked);
        Tweak p = tweaks.FirstOrDefault(t => t.Id == tweakPicked); tweakSwitch.Text = p != null && p.On != true ? "Turn On" : "Turn Off"; tweakSwitch.ForeColor = p == null || changing ? Skin.Muted : Skin.Text;
    }
    void SwitchTweak()
    {
        if (changing) return; Tweak t = tweaks.FirstOrDefault(x => x.Id == tweakPicked); if (t == null) { Message("Tweaks", "Pick a setting first", "Click a setting in the list, then turn it on or off."); return; } bool on = t.On != true;
        string raw = Tweaks.Raw(t.Id); Action note = delegate { Note("Tweak", t.Id, t.Name, (t.On == null ? "Default" : t.On.Value ? "On" : "Off") + " to " + (on ? "On" : "Off"), raw); };
        if (t.Admin) { Admin("Tweaks", "--tweak " + t.Id + " " + (on ? "on" : "off"), t.Name + " wasn't changed", note); return; } int rc = Tweaks.Set(t.Id, on); if (rc == 0) note(); LoadTweaks(); if (rc != 0) Message("Tweaks", t.Name + " wasn't changed", new Win32Exception(rc).Message);
    }
    string PlanName(Guid g) { return plans.Where(p => p.Key == g).Select(p => p.Value).FirstOrDefault() ?? "Another plan"; }
    void PickPlan()
    {
        if (planFill || planBox.SelectedIndex < 0) return; int i = planBox.SelectedIndex, rc; Guid g, was = Plans.Active();
        if (i >= plans.Count) { using (AskDialog d = new AskDialog("Tweaks", "Add Ultimate Performance?", "Keeps the processor at high speed all the time, so it uses more power and runs warmer. Most PCs game just as fast on Balanced, and Ryzen X3D chips are made for it.", "Add")) if (d.ShowDialog(this) != DialogResult.Yes) { LoadTweaks(); return; } rc = Plans.AddUltimate(out g); if (rc == 0) rc = Plans.Use(g); }
        else rc = Plans.Use(plans[i].Key); LoadTweaks(); if (rc == 0 && was != Guid.Empty && was != planShown) Note("Power Plan", "plan", "Power Plan", PlanName(was) + " to " + PlanName(planShown), was.ToString()); if (rc != 0) Message("Tweaks", "The power plan wasn't changed", new Win32Exception(rc).Message);
    }
}
