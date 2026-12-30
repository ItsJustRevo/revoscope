// RevoScope - Windows' own gaming, graphics and power settings in one place.
// Only settings Windows itself offers, written the way Windows writes them, so everything here can be undone here or in Settings.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

class Tweak { public string Id, Name, About, When, Status; public bool Admin, ReadOnly; public bool? On; }   // On: null = never set, Windows decides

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
        string dx = DxText(); int? hags = Num(Registry.LocalMachine, Gpu, "HwSchMode"); int[] m = new int[3]; bool got = SystemParametersInfoW(3, 0, m, 0); bool? rebarOn; string rebarStatus = Checkup.RebarState(out rebarOn);
        List<Tweak> list = new List<Tweak> {
            new Tweak { Id = "gamemode", Name = "Game Mode", About = "Windows holds back updates and background work while you play", When = "Next game", On = Yes(Num(Registry.CurrentUser, Bar, "AutoGameModeEnabled")) ?? true },
            new Tweak { Id = "capture", Name = "Game Bar Recording", About = "Lets Xbox Game Bar record clips. Off can save a little performance if you record another way", When = "Next game", On = Yes(Num(Registry.CurrentUser, Dvr, "AppCaptureEnabled")) },
            new Tweak { Id = "hags", Name = "Hardware GPU Scheduling", About = "The graphics card manages its own memory and work. Needed for DLSS frame generation", When = "After a restart", Admin = true, On = hags == null ? null : (bool?)(hags == 2) },
            new Tweak { Id = "windowed", Name = "Optimizations for Windowed Games", About = "Lower delay for older games (DirectX 10 and 11) in windowed and borderless mode", When = "Next game", On = Read(dx, "SwapEffectUpgradeEnable") },
            new Tweak { Id = "vrr", Name = "Variable Refresh Rate", About = "FreeSync or G-Sync for games that don't support it themselves. Needs a monitor that has it", When = "Next game", On = Read(dx, "VRROptimizeEnable") },
            new Tweak { Id = "autohdr", Name = "Auto HDR", About = "Adds HDR to older games. Only works while HDR is on for your monitor", When = "Next game", On = Read(dx, "AutoHDREnable") },
            new Tweak { Id = "mouse", Name = "Enhance Pointer Precision", About = "Mouse acceleration. Most shooter players turn it off for steadier aim", When = "Right away", On = got ? (bool?)(m[2] != 0) : null },
            new Tweak { Id = "rebar", Name = "Resizable BAR (SAM)", About = "Lets the CPU access all GPU VRAM at once (AMD SAM / NVIDIA ReBAR). Set in BIOS", When = "BIOS setting", ReadOnly = true, On = rebarOn, Status = rebarStatus } };
        string igpu, dgpu;
        if (Checkup.DualGpu(out igpu, out dgpu))
        {
            bool onIgpu = AppGpu.SelfOnIgpu();
            list.Add(new Tweak
            {
                Id = "igpu",
                Name = "Render RevoScope on iGPU",
                About = (onIgpu ? "Runs" : "Recommended: run") + " RevoScope on integrated graphics (" + igpu + ") instead of " + dgpu + " to keep your discrete GPU free for games",
                When = "Next launch",
                On = onIgpu,
                Status = onIgpu ? "On" : "Recommended"
            });
        }
        return list;
    }
    // the exact stored values, so undo can also bring back "never set"
    static string S(int? v) { return v.HasValue ? v.Value.ToString() : "-"; }
    static string DxKey(string id) { return id == "windowed" ? "SwapEffectUpgradeEnable" : id == "vrr" ? "VRROptimizeEnable" : "AutoHDREnable"; }
    public static string Raw(string id)
    {
        RegistryKey me = Registry.CurrentUser; int[] m = new int[3];
        switch (id) { case "gamemode": return S(Num(me, Bar, "AutoGameModeEnabled")) + "," + S(Num(me, Bar, "AllowAutoGameMode")); case "capture": return S(Num(me, Dvr, "AppCaptureEnabled")) + "," + S(Num(me, Store, "GameDVR_Enabled")); case "hags": return S(Num(Registry.LocalMachine, Gpu, "HwSchMode")); case "mouse": return SystemParametersInfoW(3, 0, m, 0) ? string.Join(",", m) : null; case "igpu": return AppGpu.Raw(AppGpu.SelfPath()) ?? "-"; default: bool? v = Read(DxText(), DxKey(id)); return v == null ? "-" : v.Value ? "1" : "0"; }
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
                case "windowed": case "vrr": case "autohdr": using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Dx)) { string t = Write(k.GetValue(DxName) as string, DxKey(id), raw == "1"); if (raw == "-") t = t.Replace(DxKey(id) + "=0;", ""); if (t == "") k.DeleteValue(DxName, false); else k.SetValue(DxName, t, RegistryValueKind.String); } return 0; case "igpu": return AppGpu.Restore(AppGpu.SelfPath(), raw); default: return 87;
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
                case "igpu": string unused; return AppGpu.SetSelfIgpu(on, out unused);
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

class GpuInfo { public string Name, SpecId; }

class AppGpuEntry
{
    public string Key, Raw, Name, SpecId;
    public bool IsExe, Missing;
    public int? GpuPref;
    public bool? Windowed, AutoHdr;
}

static class AppGpu
{
    const string Dx = @"Software\Microsoft\DirectX\UserGpuPreferences", GlobalName = "DirectXUserGlobalSettings";
    const string GpuClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static List<GpuInfo> Adapters()
    {
        List<GpuInfo> list = new List<GpuInfo>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(GpuClass))
            {
                if (cls == null) return list;
                foreach (string sub in cls.GetSubKeyNames())
                {
                    if (!Regex.IsMatch(sub, @"^\d{4}$")) continue;
                    using (RegistryKey k = cls.OpenSubKey(sub))
                    {
                        if (k == null) continue;
                        string desc = k.GetValue("DriverDesc") as string;
                        string match = k.GetValue("MatchingDeviceId") as string;
                        if (string.IsNullOrEmpty(desc) || string.IsNullOrEmpty(match)) continue;
                        Match m = Regex.Match(match, @"PCI\\VEN_([0-9A-Fa-f]{4})&DEV_([0-9A-Fa-f]{4})&SUBSYS_([0-9A-Fa-f]{8})", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        string spec = (m.Groups[1].Value + "&" + m.Groups[2].Value + "&" + m.Groups[3].Value).ToUpperInvariant();
                        if (seen.Add(spec)) list.Add(new GpuInfo { Name = desc.Trim(), SpecId = spec });
                    }
                }
            }
        }
        catch (Exception) { }
        return list;
    }

    static List<KeyValuePair<string, string>> Tokens(string raw)
    {
        List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrEmpty(raw)) return list;
        foreach (string part in raw.Split(';'))
        {
            string s = part.Trim();
            int eq = s.IndexOf('=');
            if (eq <= 0) continue;
            list.Add(new KeyValuePair<string, string>(s.Substring(0, eq).Trim(), s.Substring(eq + 1).Trim()));
        }
        return list;
    }

    static string GetTok(List<KeyValuePair<string, string>> t, string name)
    {
        for (int i = 0; i < t.Count; i++) if (string.Equals(t[i].Key, name, StringComparison.OrdinalIgnoreCase)) return t[i].Value;
        return null;
    }

    static void SetTok(List<KeyValuePair<string, string>> t, string name, string val)
    {
        for (int i = t.Count - 1; i >= 0; i--) if (string.Equals(t[i].Key, name, StringComparison.OrdinalIgnoreCase)) t.RemoveAt(i);
        if (val != null) t.Add(new KeyValuePair<string, string>(name, val));
    }

    public static string Build(string existingRaw, int? gpuPref, string specId, bool? windowed, bool? autoHdr)
    {
        List<KeyValuePair<string, string>> t = Tokens(existingRaw);
        string oldHdr = GetTok(t, "AutoHDREnable");
        if (gpuPref == null) { SetTok(t, "GpuPreference", null); SetTok(t, "SpecificAdapter", null); }
        else if (gpuPref.Value == 1073741824 && !string.IsNullOrEmpty(specId)) { SetTok(t, "SpecificAdapter", specId); SetTok(t, "GpuPreference", "1073741824"); }
        else { SetTok(t, "SpecificAdapter", null); SetTok(t, "GpuPreference", gpuPref.Value.ToString()); }
        SetTok(t, "SwapEffectUpgradeEnable", windowed == null ? null : windowed.Value ? "1" : "0");
        if (autoHdr == null) SetTok(t, "AutoHDREnable", null);
        else if (!autoHdr.Value) SetTok(t, "AutoHDREnable", "0");
        else
        {
            int cur;
            string keep = int.TryParse(oldHdr, out cur) && cur > 0 ? cur.ToString() : "2097";
            SetTok(t, "AutoHDREnable", keep);
        }
        if (t.Count == 0) return "";
        return string.Join(";", t.Select(x => x.Key + "=" + x.Value).ToArray()) + ";";
    }

    public static List<AppGpuEntry> List()
    {
        List<AppGpuEntry> list = new List<AppGpuEntry>();
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Dx))
            {
                if (k == null) return list;
                foreach (string name in k.GetValueNames())
                {
                    if (string.IsNullOrEmpty(name) || string.Equals(name, GlobalName, StringComparison.OrdinalIgnoreCase)) continue;
                    string raw = k.GetValue(name) as string ?? "";
                    List<KeyValuePair<string, string>> tok = Tokens(raw);
                    int gp; int? gpuPref = null;
                    string gpStr = GetTok(tok, "GpuPreference");
                    if (gpStr != null && int.TryParse(gpStr, out gp)) gpuPref = gp;
                    string spec = GetTok(tok, "SpecificAdapter");
                    string winStr = GetTok(tok, "SwapEffectUpgradeEnable");
                    bool? windowed = winStr == null ? null : (bool?)(winStr == "1");
                    string hdrStr = GetTok(tok, "AutoHDREnable");
                    int hdrNum; bool? autoHdr = hdrStr == null ? null : (int.TryParse(hdrStr, out hdrNum) ? (bool?)(hdrNum > 0) : null);
                    bool isExe = name.IndexOf('\\') >= 0 && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                    bool missing = isExe && !File.Exists(name);
                    string appName = isExe ? Path.GetFileNameWithoutExtension(name) : (name.IndexOf('!') >= 0 ? name.Substring(name.IndexOf('!') + 1) : name);
                    list.Add(new AppGpuEntry { Key = name, Raw = raw, Name = appName, SpecId = spec, IsExe = isExe, Missing = missing, GpuPref = gpuPref, Windowed = windowed, AutoHdr = autoHdr });
                }
            }
        }
        catch (Exception) { }
        return list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string Raw(string key)
    {
        try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Dx)) return k == null ? null : k.GetValue(key) as string; }
        catch (Exception) { return null; }
    }

    public static int Save(string key, string raw)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Dx))
            {
                if (string.IsNullOrEmpty(raw)) k.DeleteValue(key, false);
                else k.SetValue(key, raw, RegistryValueKind.String);
            }
            return 0;
        }
        catch (UnauthorizedAccessException) { return 5; }
        catch (System.Security.SecurityException) { return 5; }
    }

    public static int Delete(string key)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Dx, true)) if (k != null) k.DeleteValue(key, false);
            return 0;
        }
        catch (UnauthorizedAccessException) { return 5; }
        catch (System.Security.SecurityException) { return 5; }
    }

    public static int Restore(string key, string oldRaw)
    {
        return oldRaw == "-" ? Delete(key) : Save(key, oldRaw);
    }

    public static string SelfPath() { return Application.ExecutablePath; }

    static void ParseFlags(string raw, out bool? windowed, out bool? autoHdr)
    {
        List<KeyValuePair<string, string>> tok = Tokens(raw);
        string winStr = GetTok(tok, "SwapEffectUpgradeEnable");
        windowed = winStr == null ? null : (bool?)(winStr == "1");
        string hdrStr = GetTok(tok, "AutoHDREnable");
        int hdrNum;
        autoHdr = hdrStr == null ? null : (int.TryParse(hdrStr, out hdrNum) ? (bool?)(hdrNum > 0) : null);
    }

    public static bool SelfOnIgpu(List<GpuInfo> adapters = null)
    {
        string raw = Raw(SelfPath());
        if (string.IsNullOrEmpty(raw)) return false;
        List<KeyValuePair<string, string>> tok = Tokens(raw);
        string gpStr = GetTok(tok, "GpuPreference");
        int gp;
        if (gpStr == null || !int.TryParse(gpStr, out gp)) return false;
        if (gp == 1) return true;
        if (gp == 1073741824)
        {
            string spec = GetTok(tok, "SpecificAdapter");
            if (string.IsNullOrEmpty(spec)) return false;
            List<GpuInfo> list = adapters ?? Adapters();
            GpuInfo g = list.FirstOrDefault(x => string.Equals(x.SpecId, spec, StringComparison.OrdinalIgnoreCase));
            return g != null && Checkup.Built(g.Name);
        }
        return false;
    }

    public static int SetSelfIgpu(bool on, out string oldRaw)
    {
        string exe = SelfPath();
        oldRaw = Raw(exe);
        bool? windowed, autoHdr;
        ParseFlags(oldRaw, out windowed, out autoHdr);
        string nextRaw = Build(oldRaw, on ? (int?)1 : null, null, windowed, autoHdr);
        return Save(exe, nextRaw);
    }

    public static string GpuLabel(AppGpuEntry e, List<GpuInfo> gpus)
    {
        if (e.GpuPref == null || e.GpuPref.Value == 0) return "Let Windows decide";
        if (e.GpuPref.Value == 1) return "Power saving";
        if (e.GpuPref.Value == 2) return "High performance";
        if (e.GpuPref.Value == 1073741824)
        {
            GpuInfo g = gpus.FirstOrDefault(x => string.Equals(x.SpecId, e.SpecId, StringComparison.OrdinalIgnoreCase));
            return g != null ? "Specific: " + g.Name : "Specific GPU (" + (e.SpecId ?? "?") + ")";
        }
        return "Custom (" + e.GpuPref.Value + ")";
    }

    public static List<string> RunningExes()
    {
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<string> list = new List<string>();
        try
        {
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string f = p.MainModule.FileName;
                    if (!string.IsNullOrEmpty(f) && f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !f.StartsWith(winDir, StringComparison.OrdinalIgnoreCase) && seen.Add(f)) list.Add(f);
                }
                catch (Exception) { }
                finally { try { p.Dispose(); } catch (Exception) { } }
            }
        }
        catch (Exception) { }
        return list.OrderBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase).ToList();
    }
}

class AppGpuDialog : Form
{
    public string AppKey { get; private set; }
    public int? GpuPref { get; private set; }
    public string SpecId { get; private set; }
    public bool? Windowed { get; private set; }
    public bool? AutoHdr { get; private set; }

    readonly TextBox pathBox = new TextBox();
    readonly Pick runPick = new Pick(), gpuPick = new Pick(), winPick = new Pick(), hdrPick = new Pick();
    readonly List<int?> gpuVals = new List<int?>();
    readonly List<string> gpuSpecs = new List<string>();
    readonly List<string> runPaths;
    readonly AppGpuEntry existing;

    static void StyleBtn(Button b, bool accent)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = accent ? Skin.Accent : Skin.Line;
        b.BackColor = Skin.Panel;
        b.ForeColor = Skin.Text;
    }

    public AppGpuDialog(AppGpuEntry entry, List<GpuInfo> gpus, List<string> running)
    {
        existing = entry;
        runPaths = running ?? new List<string>();
        Text = entry == null ? "Add Application Graphics Settings" : "Edit " + entry.Name;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Skin.Back;
        ForeColor = Skin.Text;
        Font = new Font("Segoe UI", 9.5f);

        int y = Skin.S(16), w = Skin.S(500), pad = Skin.S(18), inner = w - 2 * pad, labelW = Skin.S(180), ctrlX = pad + labelW, ctrlW = inner - labelW;
        Label head = new Label { Text = entry == null ? "Add an app" : entry.Name, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Skin.Text, Bounds = new Rectangle(pad, y, inner, Skin.S(28)), UseMnemonic = false, AutoEllipsis = true };
        Controls.Add(head); y += Skin.S(34);

        if (entry == null)
        {
            Label l1 = new Label { Text = "Program (.exe path)", ForeColor = Skin.Muted, Bounds = new Rectangle(pad, y + Skin.S(4), labelW, Skin.S(24)) };
            int bw = Skin.S(86);
            pathBox.BackColor = Skin.Panel; pathBox.ForeColor = Skin.Text; pathBox.BorderStyle = BorderStyle.FixedSingle; pathBox.Bounds = new Rectangle(ctrlX, y, ctrlW - bw - Skin.S(6), Skin.S(26));
            Button browse = new Button { Text = "Browse...", Bounds = new Rectangle(ctrlX + ctrlW - bw, y - 1, bw, Skin.S(28)) }; StyleBtn(browse, false);
            browse.Click += delegate { using (System.Windows.Forms.OpenFileDialog d = new System.Windows.Forms.OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Pick an application" }) if (d.ShowDialog(this) == DialogResult.OK) pathBox.Text = d.FileName; };
            Controls.Add(l1); Controls.Add(pathBox); Controls.Add(browse); y += Skin.S(36);

            Label l2 = new Label { Text = "Or pick running app", ForeColor = Skin.Muted, Bounds = new Rectangle(pad, y + Skin.S(4), labelW, Skin.S(24)) };
            List<string> rNames = new List<string> { "Pick a running app..." };
            foreach (string f in runPaths) rNames.Add(Path.GetFileNameWithoutExtension(f) + " (" + Path.GetFileName(f) + ")");
            runPick.Fill(rNames.ToArray()); StyleBtn(runPick, false); runPick.AutoSize = false; runPick.TextAlign = ContentAlignment.MiddleLeft; runPick.Bounds = new Rectangle(ctrlX, y, ctrlW, Skin.S(28)); runPick.SelectedIndex = 0;
            runPick.SelectedIndexChanged += delegate { int i = runPick.SelectedIndex - 1; if (i >= 0 && i < runPaths.Count) pathBox.Text = runPaths[i]; };
            Controls.Add(l2); Controls.Add(runPick); y += Skin.S(40);
        }
        else
        {
            Label p = new Label { Text = entry.Key + (entry.Missing ? "  (file not found)" : ""), ForeColor = entry.Missing ? Skin.Warm : Skin.Muted, Bounds = new Rectangle(pad, y, inner, Skin.S(36)), UseMnemonic = false, AutoEllipsis = true };
            Controls.Add(p); y += Skin.S(40);
        }

        List<string> gpuNames = new List<string> { "Let Windows decide", "Power saving (iGPU)", "High performance (dGPU)" };
        gpuVals.Add(0); gpuSpecs.Add(null);
        gpuVals.Add(1); gpuSpecs.Add(null);
        gpuVals.Add(2); gpuSpecs.Add(null);
        foreach (GpuInfo g in gpus) { gpuNames.Add("Specific: " + g.Name); gpuVals.Add(1073741824); gpuSpecs.Add(g.SpecId); }
        if (entry != null && entry.GpuPref == 1073741824 && !string.IsNullOrEmpty(entry.SpecId) && !gpuSpecs.Any(s => string.Equals(s, entry.SpecId, StringComparison.OrdinalIgnoreCase)))
        {
            gpuNames.Add("Specific GPU (" + entry.SpecId + ")"); gpuVals.Add(1073741824); gpuSpecs.Add(entry.SpecId);
        }

        Label lg = new Label { Text = "GPU preference", ForeColor = Skin.Muted, Bounds = new Rectangle(pad, y + Skin.S(4), labelW, Skin.S(24)) };
        gpuPick.Fill(gpuNames.ToArray()); StyleBtn(gpuPick, false); gpuPick.AutoSize = false; gpuPick.TextAlign = ContentAlignment.MiddleLeft; gpuPick.Bounds = new Rectangle(ctrlX, y, ctrlW, Skin.S(28));
        int gi = 0;
        if (entry != null && entry.GpuPref.HasValue)
        {
            if (entry.GpuPref.Value == 1) gi = 1;
            else if (entry.GpuPref.Value == 2) gi = 2;
            else if (entry.GpuPref.Value == 1073741824 && !string.IsNullOrEmpty(entry.SpecId))
            {
                int found = gpuSpecs.FindIndex(s => string.Equals(s, entry.SpecId, StringComparison.OrdinalIgnoreCase));
                if (found >= 0) gi = found;
            }
        }
        gpuPick.SelectedIndex = gi;
        Controls.Add(lg); Controls.Add(gpuPick); y += Skin.S(38);

        Label lw = new Label { Text = "Windowed games opt.", ForeColor = Skin.Muted, Bounds = new Rectangle(pad, y + Skin.S(4), labelW, Skin.S(24)) };
        winPick.Fill(new[] { "Use global setting", "On", "Off" }); StyleBtn(winPick, false); winPick.AutoSize = false; winPick.TextAlign = ContentAlignment.MiddleLeft; winPick.Bounds = new Rectangle(ctrlX, y, ctrlW, Skin.S(28));
        winPick.SelectedIndex = entry == null || entry.Windowed == null ? 0 : entry.Windowed.Value ? 1 : 2;
        Controls.Add(lw); Controls.Add(winPick); y += Skin.S(38);

        Label lh = new Label { Text = "Auto HDR", ForeColor = Skin.Muted, Bounds = new Rectangle(pad, y + Skin.S(4), labelW, Skin.S(24)) };
        hdrPick.Fill(new[] { "Use global setting", "On", "Off" }); StyleBtn(hdrPick, false); hdrPick.AutoSize = false; hdrPick.TextAlign = ContentAlignment.MiddleLeft; hdrPick.Bounds = new Rectangle(ctrlX, y, ctrlW, Skin.S(28));
        hdrPick.SelectedIndex = entry == null || entry.AutoHdr == null ? 0 : entry.AutoHdr.Value ? 1 : 2;
        Controls.Add(lh); Controls.Add(hdrPick); y += Skin.S(48);

        Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(w - pad - Skin.S(92), y, Skin.S(92), Skin.S(32)) }; StyleBtn(cancel, false);
        Button save = new Button { Text = "Save", Bounds = new Rectangle(w - pad - Skin.S(92) - Skin.S(8) - Skin.S(100), y, Skin.S(100), Skin.S(32)) }; StyleBtn(save, true);
        save.Click += delegate
        {
            string k = existing != null ? existing.Key : pathBox.Text.Trim();
            if (existing == null && (string.IsNullOrEmpty(k) || !k.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "Pick or enter the path to an .exe program.", "Graphics & Power", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            AppKey = k;
            int idx = Math.Max(0, gpuPick.SelectedIndex);
            GpuPref = gpuVals[idx];
            SpecId = gpuSpecs[idx];
            Windowed = winPick.SelectedIndex == 0 ? null : (bool?)(winPick.SelectedIndex == 1);
            AutoHdr = hdrPick.SelectedIndex == 0 ? null : (bool?)(hdrPick.SelectedIndex == 1);
            DialogResult = DialogResult.OK;
        };
        Controls.Add(save); Controls.Add(cancel);
        AcceptButton = save; CancelButton = cancel;
        ClientSize = new Size(w, y + Skin.S(48));
    }
}

class IgpuPromptDialog : Form
{
    public IgpuPromptDialog(string igpu, string dgpu)
    {
        Text = "RevoScope";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Skin.Back;
        ForeColor = Skin.Text;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(Skin.S(486), Skin.S(212));

        Label head = new Label
        {
            Text = "Run RevoScope on your integrated GPU?",
            UseMnemonic = false,
            AutoEllipsis = true,
            Font = new Font("Segoe UI Semibold", 13f),
            ForeColor = Skin.Text,
            Bounds = new Rectangle(Skin.S(20), Skin.S(18), Skin.S(446), Skin.S(30))
        };
        Label body = new Label
        {
            Text = "Integrated graphics detected (" + igpu + "). Setting RevoScope to Power saving (iGPU) keeps its window off your " + dgpu + " so your discrete GPU stays free for games.\n\nYou can change or undo this anytime under Graphics & Power.",
            UseMnemonic = false,
            ForeColor = Skin.Muted,
            Bounds = new Rectangle(Skin.S(20), Skin.S(56), Skin.S(446), Skin.S(92))
        };
        Button go = new Button { Text = "Use iGPU & Restart", UseMnemonic = false, DialogResult = DialogResult.Yes };
        Button no = new Button { Text = "Keep Default", UseMnemonic = false, DialogResult = DialogResult.Cancel };
        no.SetBounds(Skin.S(348), Skin.S(160), Skin.S(118), Skin.S(34));
        go.SetBounds(Skin.S(186), Skin.S(160), Skin.S(152), Skin.S(34));
        foreach (Button b in new[] { go, no })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Skin.Panel;
            b.ForeColor = Skin.Text;
        }
        go.FlatAppearance.BorderColor = Skin.Accent;
        no.FlatAppearance.BorderColor = Skin.Line;
        Controls.AddRange(new Control[] { head, body, no, go });
        AcceptButton = go;
        CancelButton = no;
    }
}

partial class Form1
{
    internal static bool RestartAfterExit;
    bool igpuChecked;
    readonly Panel tweakPanel = new Panel(), tweakTop = new Panel(), igpuBar = new Panel(), appGpuBar = new Panel();
    readonly Grid tweakGrid = new Grid(), appGpuGrid = new Grid();
    readonly Label igpuLabel = new Label(), appGpuTitle = new Label();
    readonly Pick planBox = new Pick();
    readonly Button tweakSwitch = new Button(), tweakPower = new Button(), igpuUse = new Button(), appGpuAdd = new Button(), appGpuEdit = new Button(), appGpuRemove = new Button();
    readonly ContextMenuStrip tweakMenu = new ContextMenuStrip(), appGpuMenu = new ContextMenuStrip();
    List<Tweak> tweaks = new List<Tweak>();
    List<AppGpuEntry> appGpus = new List<AppGpuEntry>();
    List<GpuInfo> gpuAdapters = new List<GpuInfo>();
    List<KeyValuePair<Guid, string>> plans = new List<KeyValuePair<Guid, string>>();
    string tweakPicked, appGpuPicked; bool planFill; Guid planShown;
    const string MorePlan = "Add Ultimate Performance";

    void BuildTweaks()
    {
        Sheet(tweakGrid, "Graphics and power settings", new[] { "Setting", "What It Does", "Now", "Takes Effect" }, new[] { 25, 53, 11, 11 }, delegate(int i) { }, delegate(string k) { tweakPicked = k; ShowTweaks(); }, tweakMenu); tweakMenu.Items.Add("Turn On or Off", null, delegate { SwitchTweak(); }); Dress(tweakMenu); tweakMenu.Opening += delegate { tweakMenu.Items[0].Text = tweakSwitch.Text; };
        tweakSwitch.Text = "Turn Off"; tweakPower.Text = "Power Settings"; foreach (Button b in new[] { tweakSwitch, tweakPower }) { b.AutoSize = true; Flat(b); b.Visible = false; }
        Drop(planBox, "Power plan", new[] { "Power Plan" }, Skin.S(250)); planBox.Visible = false; planBox.SelectedIndexChanged += delegate { if (!planFill) BeginInvoke((Action)PickPlan); }; tweakSwitch.Click += delegate { SwitchTweak(); }; tweakPower.Click += delegate { Settings("ms-settings:powersleep"); };

        Sheet(appGpuGrid, "Custom settings for applications", new[] { "Application", "GPU Preference", "Windowed Games", "Auto HDR", "Path" }, new[] { 19, 25, 13, 10, 33 }, delegate(int i) { }, delegate(string k) { appGpuPicked = k; ShowAppGpus(); }, appGpuMenu);
        appGpuGrid.CellDoubleClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) EditAppGpu(); };
        appGpuMenu.Items.Add("Edit...", null, delegate { EditAppGpu(); });
        appGpuMenu.Items.Add("Remove", null, delegate { RemoveAppGpu(); });
        appGpuMenu.Items.Add("Open File Location", null, delegate { AppGpuEntry e = appGpus.FirstOrDefault(x => x.Key == appGpuPicked); if (e != null && e.IsExe && !e.Missing) Reveal(e.Key); });
        Dress(appGpuMenu);
        appGpuMenu.Opening += delegate { AppGpuEntry e = appGpus.FirstOrDefault(x => x.Key == appGpuPicked); appGpuMenu.Items[0].Enabled = appGpuMenu.Items[1].Enabled = e != null; appGpuMenu.Items[2].Enabled = e != null && e.IsExe && !e.Missing; };

        appGpuTitle.Text = "Custom settings for applications"; appGpuTitle.Font = new Font("Segoe UI Semibold", 10f); appGpuTitle.ForeColor = Skin.Text; appGpuTitle.BackColor = Skin.Back; appGpuTitle.AutoSize = true;
        appGpuAdd.Text = "Add App..."; appGpuEdit.Text = "Edit..."; appGpuRemove.Text = "Remove";
        foreach (Button b in new[] { appGpuAdd, appGpuEdit, appGpuRemove }) { b.AutoSize = true; Flat(b); }
        appGpuAdd.Click += delegate { AddAppGpu(); }; appGpuEdit.Click += delegate { EditAppGpu(); }; appGpuRemove.Click += delegate { RemoveAppGpu(); };

        appGpuBar.Dock = DockStyle.Top; appGpuBar.Height = Skin.S(42); appGpuBar.BackColor = Skin.Back;
        appGpuBar.Controls.AddRange(new Control[] { appGpuTitle, appGpuAdd, appGpuEdit, appGpuRemove });
        appGpuBar.Resize += delegate { LayoutAppGpuBar(); };

        igpuLabel.ForeColor = Skin.Text; igpuLabel.BackColor = Skin.Panel; igpuLabel.AutoEllipsis = true; igpuLabel.UseMnemonic = false; igpuLabel.TextAlign = ContentAlignment.MiddleLeft;
        igpuUse.Text = "Use iGPU"; igpuUse.AutoSize = true; Flat(igpuUse); igpuUse.FlatAppearance.BorderColor = Skin.Accent;
        igpuUse.Click += delegate { UseRevoScopeIgpu(); };
        igpuBar.Dock = DockStyle.Top; igpuBar.Height = Skin.S(42); igpuBar.BackColor = Skin.Panel; igpuBar.Visible = false;
        igpuBar.Controls.AddRange(new Control[] { igpuLabel, igpuUse });
        igpuBar.Resize += delegate { LayoutIgpuBar(); };
        igpuBar.Paint += delegate(object o, PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Skin.Accent)) e.Graphics.FillRectangle(b, 0, 0, Skin.S(3), igpuBar.Height);
            using (Pen p = new Pen(Skin.Line)) { e.Graphics.DrawLine(p, 0, 0, igpuBar.Width, 0); e.Graphics.DrawLine(p, 0, igpuBar.Height - 1, igpuBar.Width, igpuBar.Height - 1); }
        };

        tweakTop.Dock = DockStyle.Top; tweakTop.Height = Skin.S(238); tweakTop.BackColor = Skin.Back;
        tweakGrid.Dock = DockStyle.Fill; tweakGrid.Visible = true; tweakTop.Controls.Add(tweakGrid);
        appGpuGrid.Dock = DockStyle.Fill; appGpuGrid.Visible = true;

        tweakPanel.Dock = DockStyle.Fill; tweakPanel.Visible = false; tweakPanel.BackColor = Skin.Back;
        tweakPanel.Controls.Add(appGpuGrid); tweakPanel.Controls.Add(appGpuBar); tweakPanel.Controls.Add(igpuBar); tweakPanel.Controls.Add(tweakTop);
        Inset(tweakGrid); Inset(appGpuGrid); LayoutIgpuBar(); LayoutAppGpuBar();
    }
    void LayoutIgpuBar()
    {
        int h = igpuBar.Height, mid = (h - igpuUse.Height) / 2;
        igpuUse.Location = new Point(igpuBar.Width - Skin.S(12) - igpuUse.Width, Math.Max(Skin.S(4), mid));
        int lx = Skin.S(12), lw = Math.Max(Skin.S(40), igpuUse.Left - Skin.S(12) - lx);
        igpuLabel.Bounds = new Rectangle(lx, Skin.S(4), lw, h - Skin.S(8));
    }
    void LayoutAppGpuBar()
    {
        int h = appGpuBar.Height, mid = (h - appGpuAdd.Height) / 2;
        appGpuTitle.Location = new Point(Skin.S(8), (h - appGpuTitle.Height) / 2 + Skin.S(1));
        int x = appGpuBar.Width - Skin.S(12);
        foreach (Button b in new[] { appGpuRemove, appGpuEdit, appGpuAdd }) { x -= b.Width; b.Location = new Point(x, Math.Max(Skin.S(4), mid)); x -= Skin.S(6); }
    }
    static void Settings(string page) { try { Process.Start(page); } catch (Exception) { } }
    void TweakView(int v) { tweakPanel.Visible = tweakSwitch.Visible = planBox.Visible = tweakPower.Visible = v == 16; if (v == 16) { LayoutIgpuBar(); LayoutAppGpuBar(); LoadTweaks(); } }
    void LoadTweaks()
    {
        tweaks = Tweaks.Sample(); gpuAdapters = AppGpu.Adapters(); appGpus = AppGpu.List();
        tweakTop.Height = tweaks.Count > 8 ? Skin.S(266) : Skin.S(238);
        Tweak ig = tweaks.FirstOrDefault(t => t.Id == "igpu");
        igpuBar.Visible = ig != null && ig.On != true;
        if (igpuBar.Visible) { igpuLabel.Text = ig.About + " (takes effect next launch)."; LayoutIgpuBar(); }
        ShowTweaks(); ShowAppGpus(); planFill = true;
        try { plans = Plans.All(); Guid now = Plans.Active(); List<string> n = plans.Select(p => "Power Plan - " + p.Value).ToList(); if (!plans.Any(p => p.Value.IndexOf("Ultimate", StringComparison.OrdinalIgnoreCase) >= 0)) n.Add(MorePlan); int at = plans.FindIndex(p => p.Key == now); planShown = now; planBox.Fill(n.ToArray()); planBox.SelectedIndex = Math.Max(0, at); } finally { planFill = false; }
    }
    void MaybePromptIgpu()
    {
        if (igpuChecked || TestMode != 0 || closing || IsDisposed || !Visible || WindowState == FormWindowState.Minimized || game != null) return;
        igpuChecked = true;
        if (Setting("IgpuAsked", 0) != 0) return;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            string igpu, dgpu;
            if (!Checkup.DualGpu(out igpu, out dgpu)) return;
            bool hasRule = !string.IsNullOrEmpty(AppGpu.Raw(AppGpu.SelfPath())) || AppGpu.SelfOnIgpu();
            if (hasRule)
            {
                try { BeginInvoke((Action)delegate { Remember("IgpuAsked", 1); }); } catch (InvalidOperationException) { }
                return;
            }
            System.Threading.Thread.Sleep(1200);
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (closing || IsDisposed || !Visible || WindowState == FormWindowState.Minimized || game != null || Setting("IgpuAsked", 0) != 0) return;
                    Remember("IgpuAsked", 1);
                    using (IgpuPromptDialog d = new IgpuPromptDialog(igpu, dgpu))
                    {
                        if (d.ShowDialog(this) != DialogResult.Yes) return;
                        string oldRaw;
                        int rc = AppGpu.SetSelfIgpu(true, out oldRaw);
                        if (rc == 0)
                        {
                            Note("Tweak", "igpu", "Render RevoScope on iGPU", "Off to On", oldRaw ?? "-");
                            RestartAfterExit = true;
                            Quit();
                        }
                        else
                        {
                            Message("Graphics & Power", "Render RevoScope on iGPU wasn't changed", new Win32Exception(rc).Message);
                        }
                    }
                });
            }
            catch (InvalidOperationException) { }
        });
    }
    void UseRevoScopeIgpu()
    {
        if (changing) return;
        string oldRaw;
        int rc = AppGpu.SetSelfIgpu(true, out oldRaw);
        if (rc == 0) { Note("Tweak", "igpu", "Render RevoScope on iGPU", "Off to On", oldRaw ?? "-"); appGpuPicked = AppGpu.SelfPath(); }
        LoadTweaks();
        if (rc != 0) Message("Graphics & Power", "Render RevoScope on iGPU wasn't changed", new Win32Exception(rc).Message);
    }
    void WatchPlan() { if (Plans.Active() != planShown) LoadTweaks(); }   // tools like Process Lasso change the plan on their own
    void ShowTweaks()
    {
        Fill(tweakGrid, tweaks.Select(t => t.Id).ToList(), tweaks.Select(t => new[] { t.Name, t.About, t.Status ?? (t.On == null ? "Default" : t.On.Value ? "On" : "Off"), t.When }).ToList(), tweaks.Select(t => t.On == false).ToList(), tweaks.Select(t => Wrap(t.About) + (t.ReadOnly ? "\n\nChange this setting in your motherboard BIOS." : t.On == null ? "\n\nNever changed on this PC, so Windows decides." : "")).ToArray(), -1, tweakPicked);
        Tweak p = tweaks.FirstOrDefault(t => t.Id == tweakPicked); tweakSwitch.Text = p != null && p.ReadOnly ? "BIOS Setting" : p != null && p.On != true ? "Turn On" : "Turn Off"; tweakSwitch.ForeColor = p == null || p.ReadOnly || changing ? Skin.Muted : Skin.Text;
    }
    void ShowAppGpus()
    {
        Fill(appGpuGrid,
            appGpus.Select(e => e.Key).ToList(),
            appGpus.Select(e => new[] { e.Name, AppGpu.GpuLabel(e, gpuAdapters), e.Windowed == null ? "Global" : e.Windowed.Value ? "On" : "Off", e.AutoHdr == null ? "Global" : e.AutoHdr.Value ? "On" : "Off", e.Key + (e.Missing ? " (missing)" : "") }).ToList(),
            appGpus.Select(e => e.Missing).ToList(),
            appGpus.Select(e => e.Key + (e.Missing ? "\n\nThis program wasn't found at that path." : "")).ToArray(),
            -1, appGpuPicked);
        AppGpuEntry p = appGpus.FirstOrDefault(e => e.Key == appGpuPicked);
        appGpuEdit.ForeColor = appGpuRemove.ForeColor = p == null || changing ? Skin.Muted : Skin.Text;
    }
    void AddAppGpu()
    {
        if (changing) return;
        using (AppGpuDialog d = new AppGpuDialog(null, gpuAdapters, AppGpu.RunningExes()))
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string oldRaw = AppGpu.Raw(d.AppKey);
            string nextRaw = AppGpu.Build(oldRaw, d.GpuPref, d.SpecId, d.Windowed, d.AutoHdr);
            int rc = AppGpu.Save(d.AppKey, nextRaw);
            if (rc == 0)
            {
                string name = Path.GetFileNameWithoutExtension(d.AppKey);
                Note("App Graphics", d.AppKey, name, oldRaw == null ? "Added graphics rule" : "Updated graphics rule", oldRaw ?? "-");
                appGpuPicked = d.AppKey;
            }
            LoadTweaks();
            if (rc != 0) Message("Graphics & Power", "The app wasn't saved", new Win32Exception(rc).Message);
        }
    }
    void EditAppGpu()
    {
        if (changing) return;
        AppGpuEntry e = appGpus.FirstOrDefault(x => x.Key == appGpuPicked);
        if (e == null) { Message("Graphics & Power", "Pick an app first", "Click an application in the list, then Edit."); return; }
        using (AppGpuDialog d = new AppGpuDialog(e, gpuAdapters, null))
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string oldRaw = AppGpu.Raw(e.Key);
            string nextRaw = AppGpu.Build(oldRaw, d.GpuPref, d.SpecId, d.Windowed, d.AutoHdr);
            int rc = AppGpu.Save(e.Key, nextRaw);
            if (rc == 0) Note("App Graphics", e.Key, e.Name, "Updated graphics rule", oldRaw ?? "-");
            LoadTweaks();
            if (rc != 0) Message("Graphics & Power", e.Name + " wasn't changed", new Win32Exception(rc).Message);
        }
    }
    void RemoveAppGpu()
    {
        if (changing) return;
        AppGpuEntry e = appGpus.FirstOrDefault(x => x.Key == appGpuPicked);
        if (e == null) { Message("Graphics & Power", "Pick an app first", "Click an application in the list, then Remove."); return; }
        using (AskDialog d = new AskDialog("Graphics & Power", "Remove " + e.Name + "?", "Deletes its custom Windows graphics settings so Windows decides again.", "Remove"))
            if (d.ShowDialog(this) != DialogResult.Yes) return;
        string oldRaw = AppGpu.Raw(e.Key);
        int rc = AppGpu.Delete(e.Key);
        if (rc == 0) { Note("App Graphics", e.Key, e.Name, "Removed graphics rule", oldRaw ?? "-"); appGpuPicked = null; }
        LoadTweaks();
        if (rc != 0) Message("Graphics & Power", e.Name + " wasn't removed", new Win32Exception(rc).Message);
    }
    void SwitchTweak()
    {
        if (changing) return; Tweak t = tweaks.FirstOrDefault(x => x.Id == tweakPicked); if (t == null) { Message("Graphics & Power", "Pick a setting first", "Click a setting in the list, then turn it on or off."); return; } if (t.ReadOnly) { Message("Graphics & Power", t.Name + " is a BIOS setting", "Windows cannot toggle Resizable BAR / AMD Smart Access Memory directly. Restart into BIOS, enable Above 4G Decoding and Resizable BAR (or Smart Access Memory), and turn CSM off."); return; } bool on = t.On != true;
        string raw = Tweaks.Raw(t.Id); Action note = delegate { Note("Tweak", t.Id, t.Name, (t.On == null ? "Default" : t.On.Value ? "On" : "Off") + " to " + (on ? "On" : "Off"), raw); };
        if (t.Admin) { Admin("Graphics & Power", "--tweak " + t.Id + " " + (on ? "on" : "off"), t.Name + " wasn't changed", note); return; } int rc = Tweaks.Set(t.Id, on); if (rc == 0) note(); LoadTweaks(); if (rc != 0) Message("Graphics & Power", t.Name + " wasn't changed", new Win32Exception(rc).Message);
    }
    string PlanName(Guid g) { return plans.Where(p => p.Key == g).Select(p => p.Value).FirstOrDefault() ?? "Another plan"; }
    void PickPlan()
    {
        if (planFill || planBox.SelectedIndex < 0) return; int i = planBox.SelectedIndex, rc; Guid g, was = Plans.Active();
        if (i >= plans.Count) { using (AskDialog d = new AskDialog("Graphics & Power", "Add Ultimate Performance?", "Keeps the processor at high speed all the time, so it uses more power and runs warmer. Most PCs game just as fast on Balanced, and Ryzen X3D chips are made for it.", "Add")) if (d.ShowDialog(this) != DialogResult.Yes) { LoadTweaks(); return; } rc = Plans.AddUltimate(out g); if (rc == 0) rc = Plans.Use(g); }
        else rc = Plans.Use(plans[i].Key); LoadTweaks(); if (rc == 0 && was != Guid.Empty && was != planShown) Note("Power Plan", "plan", "Power Plan", PlanName(was) + " to " + PlanName(planShown), was.ToString()); if (rc != 0) Message("Graphics & Power", "The power plan wasn't changed", new Win32Exception(rc).Message);
    }
}
