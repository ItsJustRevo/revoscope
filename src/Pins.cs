// RevoScope - choosing which cores an app may use. Shared by the window and the service.
// Normal moves use Windows' CPU sets: Windows keeps the app on those cores, and the app can still choose for itself. "Lock" uses the affinity Task Manager sets.
// Windows' own processes and anti-cheats are never touched, and when a program refuses, that's final.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

class CoreRule { public string Exe; public ulong Mask; public bool Lock; }

// what was chosen under Core Rules. Kept where only administrators can write, because the service acts on it
class CorePlan
{
    const string Key = @"SOFTWARE\PCSensorHub", Item = "CoreRules"; public ulong Games, Apps; public int When; public List<CoreRule> Rules = new List<CoreRule>(); public List<string> Skip = new List<string>();   // When, for background apps: 0 never, 1 while a game runs, 2 always
    public bool Groups { get { return Games != 0 || Apps != 0 && When > 0; } }
    public bool Any { get { return Groups || Rules.Count > 0; } }
    public CoreRule For(string exe) { return Rules.FirstOrDefault(r => r.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)); }
    static ulong Hex(string s) { ulong m; return ulong.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out m) ? m & Pins.Full : 0; }
    public static CorePlan From(IEnumerable<string> lines)   // anything that doesn't make sense is dropped
    {
        CorePlan p = new CorePlan(); if (lines == null) return p;
        foreach (string line in lines)
        {
            int i = line.IndexOf('='); if (i < 0) continue; string k = line.Substring(0, i), v = line.Substring(i + 1).Trim(); if (v.Length == 0 || v.Length > 300) continue;
            if (k == "games") p.Games = Hex(v); else if (k == "apps") p.Apps = Hex(v); else if (k == "when") p.When = v == "2" ? 2 : v == "1" ? 1 : 0; else if (k == "skip") { if (v.Length > 1 && p.Skip.Count < 100) p.Skip.Add(v.ToLowerInvariant()); }
            else if (k == "rule") { string[] a = v.Split('|'); if (a.Length != 3 || a[0].Length == 0 || a[0].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Hex(a[1]) == 0 || Pins.Refuse(a[0]) != null || p.For(a[0]) != null || p.Rules.Count >= 500) continue; p.Rules.Add(new CoreRule { Exe = a[0], Mask = Hex(a[1]), Lock = a[2] == "1" && Hex(a[1]) != Pins.Full }); }
        }
        return p;
    }
    public string[] Lines() { List<string> l = new List<string> { "games=" + Games.ToString("X"), "apps=" + Apps.ToString("X"), "when=" + When }; l.AddRange(Skip.Select(s => "skip=" + s)); l.AddRange(Rules.Select(r => "rule=" + r.Exe + "|" + r.Mask.ToString("X") + "|" + (r.Lock ? "1" : "0"))); return l.ToArray(); }
    public CorePlan Copy() { return From(Lines()); }
    public static string[] Stored() { try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Key)) return k == null ? null : k.GetValue(Item) as string[]; } catch (Exception) { return null; } }
    public static CorePlan Read() { return From(Stored()); }
    public void Write() { using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Key)) k.SetValue(Item, Lines(), RegistryValueKind.MultiString); }

    // which rule a program falls under, or null to leave it alone. path: \Device\HarddiskVolume3\...
    public CoreRule Target(string exe, string path, bool playing)
    {
        if (Pins.IsVital(exe) || Pins.IsGuard(exe)) return null; string low = Pins.Tail(path ?? ""); if (Pins.IsGuard(low)) return null; CoreRule r = For(exe); if (r != null) return r; if (low.Length == 0 || Skip.Any(s => low.Contains(s))) return null;
        if (Pins.IsGame(low)) return Games == 0 ? null : new CoreRule { Mask = Games }; bool app = low.StartsWith(@"\users\") || low.StartsWith(@"\program files\") || low.StartsWith(@"\program files (x86)\"); return app && Apps != 0 && (When == 2 || When == 1 && playing) ? new CoreRule { Mask = Apps } : null;
    }
}

static class Pins
{
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetSystemCpuSetInformation(IntPtr b, int n, out int need, IntPtr p, int flags);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessDefaultCpuSets(IntPtr p, uint[] ids, int n);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessDefaultCpuSets(IntPtr p, uint[] ids, int n, out int need);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessAffinityMask(IntPtr p, UIntPtr m);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessAffinityMask(IntPtr p, out UIntPtr m, out UIntPtr all);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder s, ref int n);
    public const int Look = 0x1000, Prefer = 0x2000, Limit = 0x200; static readonly Dictionary<int, uint> ids = new Dictionary<int, uint>(); public static readonly ulong Full; public static readonly bool Able;
    // Intel chips with P-cores and E-cores: Windows chooses between the two kinds itself there and can ignore a normal move. Seen on a Core i7-14700K, where only the lock held.
    public static bool Mixed; public static ulong Quick;   // Quick: the threads of the P-cores
    public static bool OneKind(ulong mask) { mask &= Full; return mask != 0 && ((mask & Quick) == 0 || (mask & ~Quick) == 0); }

    // ending or moving one of these can crash or lock up Windows
    static readonly HashSet<string> Vital = new HashSet<string>(new[] { "system", "registry", "secure system", "memory compression", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost", "logonui", "sihost", "ntoskrnl", "idle" });
    static readonly string[] Guards = { "easyanticheat", "beservice", "battleye", "vgc", "vgtray", "faceit", "anticheat", "randgrid" }, GuardPlaces = { @"\riot vanguard\", @"\ea\ac\" };
    public static readonly string[] Homes = { @"\steamapps\common\", @"\xboxgames\", @"\epic games\", @"\riot games\", @"\ea games\", @"\gog galaxy\games\", @"\gog games\", @"\ubisoft game launcher\games\", @"\battle.net games\" };
    static readonly string[] Tools = { "launcher", "wallpaper", "anticheat", "steamvr", "webhelper", "redist", "setup", "bootstrap", "blender", "obs64", "lively", "vrserver", "vrmonitor", "aseprite", "updater" }, Minecraft = { @"\java-runtime-", @"\microsoft.minecraft" };

    static Pins()
    {
        try
        {
            Dictionary<int, int> kind = new Dictionary<int, int>(); int need; GetSystemCpuSetInformation(IntPtr.Zero, 0, out need, IntPtr.Zero, 0); if (need <= 0) return; IntPtr b = Marshal.AllocHGlobal(need);
            try { if (!GetSystemCpuSetInformation(b, need, out need, IntPtr.Zero, 0)) return; for (int at = 0; at < need; at += Math.Max(16, Marshal.ReadInt32(b, at))) { if (Marshal.ReadInt16(b, at + 12) != 0) return; int n = Marshal.ReadByte(b, at + 14); ids[n] = (uint)Marshal.ReadInt32(b, at + 8); kind[n] = Marshal.ReadByte(b, at + 18); Full |= 1UL << n; } } finally { Marshal.FreeHGlobal(b); }
            if ((Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "").Contains("GenuineIntel") && kind.Values.Distinct().Count() > 1) { Mixed = true; int top = kind.Values.Max(); foreach (KeyValuePair<int, int> k in kind) if (k.Value == top) Quick |= 1UL << k.Key; }
            Able = ids.Count > 1;   // more than 64 threads means several processor groups, which this doesn't handle
        }
        catch (EntryPointNotFoundException) { }
    }

    static string Plain(string n) { n = (n ?? "").ToLowerInvariant(); return n.EndsWith(".exe") ? n.Substring(0, n.Length - 4) : n; }
    public static bool IsVital(string exe) { return Vital.Contains(Plain(exe)); }
    public static bool IsGuard(string s) { s = (s ?? "").ToLowerInvariant(); string file = s.Substring(s.LastIndexOf('\\') + 1); return Guards.Any(g => g.Length < 5 ? Plain(file) == g : s.Contains(g)) || GuardPlaces.Any(g => s.Contains(g)); }
    public static string Refuse(string exe)
    {
        if (IsGuard(exe)) return "It looks like part of an anti-cheat, so RevoScope leaves it alone."; string n = Plain(exe); return n == "revoscope.service" ? "That's the service that reads your sensors and applies these rules." : Vital.Contains(n) ? "Windows manages it itself, so RevoScope leaves it alone." : null;
    }
    public static string Tail(string path)   // the path without its drive, in small letters
    {
        string p = path.ToLowerInvariant(); if (p.StartsWith(@"\device\")) { int i = p.IndexOf('\\', 8); return i < 0 ? p : p.Substring(i); } return p.Length > 2 && p[1] == ':' ? p.Substring(2) : p;
    }
    public static bool IsTool(string rest) { rest = rest.ToLowerInvariant(); return Tools.Any(x => rest.Contains(x)) || rest.Substring(rest.LastIndexOf('\\') + 1).Contains("crash"); }   // rest: what follows the games folder
    public static bool IsGame(string path) { string low = (path ?? "").ToLowerInvariant(); foreach (string h in Homes) { int i = low.IndexOf(h, StringComparison.Ordinal); if (i >= 0) return !IsTool(low.Substring(i + h.Length)); } return Minecraft.Any(m => low.Contains(m)); }

    // ---- one process
    public static bool Read(IntPtr h, out ulong sets, out ulong lim)
    {
        sets = 0; lim = Full; int n; GetProcessDefaultCpuSets(h, null, 0, out n); if (n > 0) { uint[] a = new uint[n]; if (GetProcessDefaultCpuSets(h, a, n, out n)) foreach (KeyValuePair<int, uint> k in ids) if (a.Contains(k.Value)) sets |= 1UL << k.Key; }
        UIntPtr m, all; if (!GetProcessAffinityMask(h, out m, out all)) return false; if (m != UIntPtr.Zero) lim = (ulong)m; return true;
    }
    public static bool Is(ulong sets, ulong lim, ulong mask, bool locked) { return locked ? lim == mask && sets == 0 : lim == Full && (mask == Full ? sets == 0 || sets == Full : sets == mask); }
    public static bool Get(int pid, out ulong mask, out bool locked)   // what it may use now
    {
        mask = Full; locked = false; IntPtr h = OpenProcess(Look, false, pid); if (h == IntPtr.Zero) return false; try { ulong s, l; if (!Read(h, out s, out l)) return false; locked = l != Full; mask = locked ? l : s != 0 ? s : Full; return true; } finally { CloseHandle(h); }
    }
    static bool Named(IntPtr h, string exe) { StringBuilder s = new StringBuilder(1024); int n = 1024; return QueryFullProcessImageName(h, 0, s, ref n) && Path.GetFileName(s.ToString()).Equals(exe, StringComparison.OrdinalIgnoreCase); }
    public static IntPtr Open(int pid, out bool limit, out int error) { limit = true; IntPtr h = OpenProcess(Look | Prefer | Limit, false, pid); error = Marshal.GetLastWin32Error(); if (h == IntPtr.Zero && error == 5) { limit = false; h = OpenProcess(Look | Prefer, false, pid); error = Marshal.GetLastWin32Error(); } return h; }
    public static int Put(IntPtr h, bool limit, ulong mask, bool locked)
    {
        ulong s, l; if (!Read(h, out s, out l)) return Marshal.GetLastWin32Error(); ulong want = locked ? mask : Full; if (l != want) { if (!limit) return 5; if (!SetProcessAffinityMask(h, (UIntPtr)want)) return Marshal.GetLastWin32Error(); }
        uint[] a = locked || mask == Full ? null : ids.Where(k => (mask >> k.Key & 1) != 0).Select(k => k.Value).ToArray(); return SetProcessDefaultCpuSets(h, a, a == null ? 0 : a.Length) ? 0 : Marshal.GetLastWin32Error();
    }
    public static int Set(int pid, string exe, ulong mask, bool locked)   // returns a Windows error number, 0 when it worked or the program has ended
    {
        mask &= Full; if (mask == 0 || !Able) return 87; bool limit; int e; IntPtr h = Open(pid, out limit, out e); if (h == IntPtr.Zero) return e == 87 ? 0 : e; try { return Named(h, exe) ? Put(h, limit, mask, locked) : 0; } finally { CloseHandle(h); }
    }

    // ---- the copy that runs with administrator rights
    public static int Elevated(string mask, string locked, string exe, string pids)
    {
        ulong m; if (Refuse(exe) != null || !ulong.TryParse(mask, System.Globalization.NumberStyles.HexNumber, null, out m)) return 87; int bad = 0; foreach (string p in pids.Split(',')) { int id; if (!int.TryParse(p, out id)) return 87; int rc = Set(id, exe, m, locked == "1"); if (rc != 0) bad = rc; } return bad;
    }
    public static string Pack(CorePlan p) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\n", p.Lines()))); }
    public static int Save(string packed) { try { CorePlan.From(Encoding.UTF8.GetString(Convert.FromBase64String(packed)).Split('\n')).Write(); return 0; } catch (FormatException) { return 87; } catch (UnauthorizedAccessException) { return 5; } catch (System.Security.SecurityException) { return 5; } }
}
