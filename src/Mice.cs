// RevoScope - mouse settings: DPI, DPI stages and polling rate of the mice that were tested, and Windows' own pointer settings for every mouse. The page is in MousePage.cs.
// The messages were learned from OpenRazer, see THIRD-PARTY-NOTICES.txt. Only call this from a background thread: a sleeping mouse answers late.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

class MouseState { public int Dpi, Hz, Stage; public List<int> Stages = new List<int>(); public List<int> Numbers = new List<int>(); }   // Stage: position in Stages, -1 when the mouse didn't say. Numbers: what the mouse calls each stage

class Mouse2
{
    // USB product on the cable, on the dongle, transaction id, highest DPI, name. Only mice this was tried on: writing to an unknown one could upset it
    static readonly string[] Known = { "00AA 00AB 1F 30000 Basilisk V3 Pro" };
    public static readonly int[] Rates = { 1000, 500, 125 }; static readonly byte[] Codes = { 1, 2, 8 }; public const int Lowest = 100, MostStages = 5;
    static readonly object one = new object();   // one question at a time

    public string Name; public bool Wired; public int Highest; byte tid; string path;

    public static List<Mouse2> Find()
    {
        List<Mouse2> l = new List<Mouse2>();
        foreach (string p in Hid.Paths())
        {
            Match m = Regex.Match(p, @"vid_1532&pid_([0-9a-f]{4})&mi_00", RegexOptions.IgnoreCase); if (!m.Success) continue; string pid = m.Groups[1].Value.ToUpperInvariant();
            foreach (string k in Known) { string[] w = k.Split(new[] { ' ' }, 5); if (w[0] != pid && w[1] != pid) continue; using (SafeFileHandle h = Hid.Open(p, false)) if (h.IsInvalid || Hid.Caps(h)[4] != 91) continue; l.Add(new Mouse2 { Name = "Razer " + w[4], Wired = w[0] == pid, tid = Convert.ToByte(w[2], 16), Highest = int.Parse(w[3]), path = p }); }
        }
        return l.GroupBy(x => x.Name).Select(g => g.OrderByDescending(x => x.Wired).First()).ToList();   // on its cable it answers there, not through the dongle
    }

    // 90 bytes there and back as a feature report. The answer's arguments, or null
    byte[] Talk(byte size, byte cls, byte cmd, params byte[] args)
    {
        byte[] q = new byte[91]; q[2] = tid; q[6] = size; q[7] = cls; q[8] = cmd; args.CopyTo(q, 9); for (int i = 3; i < 89; i++) q[89] ^= q[i];
        lock (one) using (SafeFileHandle h = Hid.Open(path, false))
        {
            if (h.IsInvalid) return null;
            for (int n = 0; n < 4; n++)
            {
                if (!Hid.HidD_SetFeature(h, q, q.Length)) return null;
                for (int k = 0; k < 5; k++)
                {
                    Thread.Sleep(40); byte[] r = new byte[91]; if (!Hid.HidD_GetFeature(h, r, r.Length)) return null;
                    if (r[2] != tid || r[7] != cls || r[8] != cmd) break;   // the answer to someone else's question, such as Synapse's
                    if (r[1] == 2) return r.Skip(9).Take(80).ToArray(); if (r[1] == 5) return null; if (r[1] > 1) break;   // 0 and 1: not ready yet, 3 and 4: it failed or sleeps
                }
                Thread.Sleep(60);
            }
        }
        return null;
    }

    public MouseState Read()   // null when it doesn't answer: off, asleep or out of reach
    {
        byte[] d = Talk(7, 4, 0x85, 0); if (d == null) return null; MouseState s = new MouseState { Dpi = d[1] << 8 | d[2], Stage = -1 }; if (s.Dpi < Lowest || s.Dpi > Highest) return null;
        byte[] r = Talk(1, 0, 0x85); int at = r == null ? -1 : Array.IndexOf(Codes, r[0]); s.Hz = at < 0 ? 0 : Rates[at];
        byte[] g = Talk(0x26, 4, 0x86, 1);
        if (g != null && g[2] >= 1 && g[2] <= MostStages) for (int i = 0; i < g[2]; i++) { int o = 3 + 7 * i, v = g[o + 1] << 8 | g[o + 2]; if (v < Lowest || v > Highest) { s.Stages.Clear(); s.Numbers.Clear(); break; } s.Stages.Add(v); s.Numbers.Add(g[o]); if (g[o] == g[1]) s.Stage = i; }
        return s;
    }
    static bool Fits(int v, int most) { return v >= Lowest && v <= most; }
    public bool SetDpi(int v)   // checked by asking again. The 1 stores it in the mouse, with 0 it was gone after the mouse slept
    {
        if (!Fits(v, Highest)) return false; byte a = (byte)(v >> 8), b = (byte)v; if (Talk(7, 4, 5, 1, a, b, a, b, 0, 0) == null) return false; byte[] d = Talk(7, 4, 0x85, 0); return d != null && (d[1] << 8 | d[2]) == v;
    }
    public bool SetRate(int hz) { int at = Array.IndexOf(Rates, hz); if (at < 0 || Talk(1, 0, 5, Codes[at]) == null) return false; byte[] r = Talk(1, 0, 0x85); return r != null && r[0] == Codes[at]; }
    public bool SetStages(List<int> dpi, List<int> numbers, int active)   // kept in the mouse, for the DPI button. The numbers stay the ones the mouse uses
    {
        if (dpi.Count < 1 || dpi.Count > MostStages || active < 0 || active >= dpi.Count || numbers.Count != dpi.Count || dpi.Any(v => !Fits(v, Highest))) return false;
        byte[] a = new byte[0x26]; a[0] = 1; a[1] = (byte)numbers[active]; a[2] = (byte)dpi.Count; for (int i = 0; i < dpi.Count; i++) { int o = 3 + 7 * i; a[o] = (byte)numbers[i]; a[o + 1] = a[o + 3] = (byte)(dpi[i] >> 8); a[o + 2] = a[o + 4] = (byte)dpi[i]; }
        if (Talk(0x26, 4, 6, a) == null) return false; MouseState s = Read(); return s != null && s.Stages.SequenceEqual(dpi);
    }
}

// Windows' own pointer settings, the same for every mouse
static class Pointer2
{
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] static extern bool GetInt(int what, int n, out int v, int flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] static extern bool SetInt(int what, int n, IntPtr v, int flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] static extern bool Three(int what, int n, [In, Out] int[] v, int flags);
    public static int Speed { get { int v; return GetInt(0x70, 0, out v, 0) ? v : 10; } set { SetInt(0x71, 0, (IntPtr)Math.Max(1, Math.Min(20, value)), 3); } }   // 1 to 20, 10 is one to one
    public static bool Precision { get { int[] v = new int[3]; return Three(3, 0, v, 0) && v[2] != 0; } set { Three(4, 0, value ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 }, 3); } }
    public static int Lines { get { int v; return GetInt(0x68, 0, out v, 0) ? v : 3; } set { SetInt(0x69, value, IntPtr.Zero, 3); } }
}
