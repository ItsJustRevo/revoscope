// RevoScope - keyboard hardware settings (Logitech HID++ 2.0 & Razer) and Windows' keyboard repeat settings.
// Rewritten in C# from Solaar (GPL-2.0-or-later, https://github.com/pwr-Solaar/Solaar)
// and OpenRazer (GPL-2.0-or-later, https://github.com/openrazer/openrazer). See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

class KeyboardState { public int Hz; public bool? FnLock; public int Brightness = -1; }

class Keyboard2
{
    static readonly object one = new object();
    const byte LogiMe = 0x0C;   // distinct from BatteryBrands (0x0D) and Mice (0x0E)

    // USB product on cable, on dongle (- is none), wired tid, wireless tid, name (OpenRazer razerkbd_driver.c)
    static readonly string[] RazerKnown =
    {
        "025A 025C 3F 9F BlackWidow V3 Pro",
        "0258 0271 1F 9F BlackWidow V3 Mini HyperSpeed",
        "024E - 1F 9F BlackWidow V3",
        "0A24 - 1F 9F BlackWidow V3 Tenkeyless",
        "0287 - 1F 9F BlackWidow V4",
        "028D - 1F 9F BlackWidow V4 Pro",
        "0293 - 1F 9F BlackWidow V4 X",
        "02A5 - 1F 9F BlackWidow V4 75%",
        "02B9 02BA 1F 9F BlackWidow V4 Mini HyperSpeed",
        "- 02C9 1F 9F BlackWidow V4 Low-Profile HyperSpeed",
        "02D4 02D2 1F 9F BlackWidow V4 Low-Profile TKL HyperSpeed",
        "02D7 02D5 1F 9F BlackWidow V4 TKL HyperSpeed",
        "0292 0290 1F 9F DeathStalker V2 Pro",
        "0298 0296 1F 9F DeathStalker V2 Pro TKL",
        "0295 - 1F 9F DeathStalker V2",
        "0257 - 1F 9F Huntsman Mini",
        "0282 - 1F 9F Huntsman Mini Analog",
        "02A6 - 1F 9F Huntsman V3 Pro",
        "02A7 - 1F 9F Huntsman V3 Pro TKL",
        "02B0 - 1F 9F Huntsman V3 Pro Mini",
        "02CF - 1F 9F Huntsman V3 Pro 8KHz",
        "02CD - 1F 9F Joro",
        "022C - 1F 9F Cynosa Chroma Pro"
    };

    public string Name, Brand;
    public bool Wired;
    public int[] SupportedRates = new int[0];
    public bool CanFnLock, CanBrightness, BrightnessToggleOnly;

    // Razer
    byte tid; string razerPath;

    // Logitech HID++ 2.0
    bool isLogi;
    string logiShortPath, logiLongPath;
    byte logiIdx, featRate, featFn, featBacklight, featLed;
    int fnFeatId;
    static readonly Dictionary<string, int> ledStateCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    // ---- Pure static helpers (unit-tested)
    public static bool? ParseLogiFn(int featId, byte[] r)
    {
        if (r == null || r.Length == 0) return null;
        if (featId == 0x40A3) return r.Length >= 2 ? (bool?)((r[1] & 1) != 0) : null;
        return (r[0] & 1) != 0;
    }

    public static byte[] BuildLogiFnSet(int featId, bool on)
    {
        byte v = on ? (byte)1 : (byte)0;
        if (featId == 0x40A3) return new byte[] { 0xFF, v };
        return new byte[] { v };
    }

    public static byte[] BuildRazerKbdBrightness(byte tid, int pct, bool set)
    {
        byte[] q = new byte[91];
        q[2] = tid;
        q[6] = 0x03;
        q[7] = 0x0F;
        q[8] = set ? (byte)0x04 : (byte)0x84;
        q[9] = 0x01;
        q[10] = 0x05;
        q[11] = set ? (byte)Math.Round(Math.Max(0, Math.Min(100, pct)) * 255.0 / 100.0) : (byte)0x00;
        for (int i = 3; i < 89; i++) q[89] ^= q[i];
        return q;
    }

    public static List<Keyboard2> Find()
    {
        List<string> paths = Hid.Paths();
        List<Keyboard2> l = new List<Keyboard2>();
        l.AddRange(FindLogitech(paths));
        l.AddRange(FindRazer(paths));
        return l.GroupBy(x => x.Name).Select(g => g.OrderByDescending(x => x.Wired).First()).ToList();
    }

    static List<Keyboard2> FindRazer(List<string> paths)
    {
        List<Keyboard2> l = new List<Keyboard2>();
        foreach (string p in paths)
        {
            Match m = Regex.Match(p, @"vid_1532&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            string pid = m.Groups[1].Value.ToUpperInvariant();
            foreach (string k in RazerKnown)
            {
                string[] w = k.Split(new[] { ' ' }, 5);
                if (w[0] != pid && w[1] != pid) continue;
                using (SafeFileHandle h = Hid.Open(p, false))
                    if (h.IsInvalid || Hid.Caps(h)[4] != 91) continue;
                bool wired = w[0] == pid;
                l.Add(new Keyboard2
                {
                    Name = "Razer " + w[4], Brand = "Razer", Wired = wired,
                    tid = Convert.ToByte(wired ? w[2] : w[3], 16), razerPath = p,
                    CanBrightness = true, BrightnessToggleOnly = false
                });
                break;
            }
        }
        return l;
    }

    class LogiCol { public string Path, Pid, Group; public int Page, Usage, Out, In; }
    class LogiPipe : IDisposable
    {
        readonly SafeFileHandle h; readonly FileStream s; readonly int inLen, outLen;
        IAsyncResult pending; byte[] buf; bool dead;
        LogiPipe(SafeFileHandle handle, int il, int ol) { h = handle; inLen = il; outLen = ol; s = new FileStream(handle, FileAccess.ReadWrite, 1, true); }
        public static LogiPipe Open(string p, int il, int ol)
        {
            if (string.IsNullOrEmpty(p)) return null;
            SafeFileHandle h = Hid.OpenAsync(p);
            if (h.IsInvalid) { h.Dispose(); return null; }
            try { return new LogiPipe(h, il, ol); } catch (Exception) { h.Dispose(); return null; }
        }
        public void Dispose() { try { s.Dispose(); } catch (Exception) { } }
        public void Flush() { Hid.HidD_FlushQueue(h); if (pending != null && pending.IsCompleted) Read(0); }
        public bool Write(byte[] d)
        {
            if (dead || outLen == 0) return false;
            byte[] b = new byte[outLen]; Array.Copy(d, b, Math.Min(d.Length, b.Length));
            try { IAsyncResult r = s.BeginWrite(b, 0, b.Length, null, null); if (!r.AsyncWaitHandle.WaitOne(500)) { dead = true; return false; } s.EndWrite(r); return true; }
            catch (Exception) { dead = true; return false; }
        }
        public byte[] Read(int ms)
        {
            if (dead || inLen == 0) return null;
            try
            {
                if (pending == null) { buf = new byte[inLen]; pending = s.BeginRead(buf, 0, buf.Length, null, null); }
                if (!pending.AsyncWaitHandle.WaitOne(Math.Max(0, ms))) return null;
                IAsyncResult r = pending; pending = null; int n = s.EndRead(r); if (n <= 0) return null;
                int skip = buf[0] == 0 ? 1 : 0;
                byte[] res = new byte[n - skip]; Array.Copy(buf, skip, res, 0, res.Length);
                return res;
            }
            catch (Exception) { dead = true; return null; }
        }
    }

    static List<Keyboard2> FindLogitech(List<string> paths)
    {
        List<Keyboard2> found = new List<Keyboard2>();
        List<LogiCol> cols = new List<LogiCol>();
        foreach (string p in paths)
        {
            if (p.IndexOf("{0000", StringComparison.Ordinal) >= 0) continue;
            Match m = Regex.Match(p, @"vid_046d&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            ushort[] cap;
            using (SafeFileHandle h = Hid.Open(p, false)) { if (h.IsInvalid) continue; cap = Hid.Caps(h); }
            int usage = cap[0], page = cap[1], inLen = cap[2], outLen = cap[3];
            bool isShort = outLen == 7 && (page == 0xFF00 && usage == 1 || page == 0xFF43 && usage == 0x301);
            bool isLong = outLen == 20 && (page == 0xFF00 && usage == 2 || page == 0xFF43 && (usage == 0x202 || usage == 0x302 || usage == 0x602));
            if (!isShort && !isLong) continue;
            string[] parts = p.ToLowerInvariant().Split('#');
            string grp = parts.Length < 3 ? p : Regex.Replace(parts[1], "&col[0-9a-f]{2}", "") + "#" + Regex.Replace(parts[2], "&[^&]*$", "");
            cols.Add(new LogiCol { Path = p, Pid = m.Groups[1].Value.ToUpperInvariant(), Group = grp, Page = page, Usage = usage, Out = outLen, In = inLen });
        }

        foreach (IGrouping<string, LogiCol> g in cols.GroupBy(c => c.Pid + c.Group))
        {
            LogiCol sc = g.FirstOrDefault(c => c.Out == 7);
            LogiCol lc = g.FirstOrDefault(c => c.Out == 20);
            if (sc == null && lc == null) continue;
            string prod = Hid.Product((lc ?? sc).Path) ?? "";
            bool isReceiver = prod.IndexOf("Receiver", StringComparison.OrdinalIgnoreCase) >= 0 || (lc ?? sc).Pid == "C54F";
            byte[] slots = isReceiver ? new byte[] { 1, 2, 3, 4, 5, 6 } : new byte[] { 0xFF };

            using (LogiPipe sp = sc == null ? null : LogiPipe.Open(sc.Path, sc.In, sc.Out))
            using (LogiPipe lp = lc == null ? null : LogiPipe.Open(lc.Path, lc.In, lc.Out))
            {
                if (sp == null && lp == null) continue;
                foreach (byte idx in slots)
                {
                    byte[] ping = LogiSend(sp, lp, idx, 0, (byte)(0x10 | LogiMe), idx == 0xFF ? 300 : 450, 0, 0, 0x5A);
                    if (ping == null || ping.Length < 2 || ping[0] < 2) continue;
                    // Skip mice (Adjustable DPI 0x2201)
                    if (LogiFeature(sp, lp, idx, 0x2201) != 0) continue;
                    bool hasKbd = LogiFeature(sp, lp, idx, 0x4520) != 0 || LogiFeature(sp, lp, idx, 0x4521) != 0 || LogiFeature(sp, lp, idx, 0x4522) != 0;
                    byte fRate = LogiFeature(sp, lp, idx, 0x8060);
                    int fnId = 0x40A2; byte fFn = LogiFeature(sp, lp, idx, 0x40A2);
                    if (fFn == 0) { fnId = 0x40A0; fFn = LogiFeature(sp, lp, idx, 0x40A0); }
                    if (fFn == 0) { fnId = 0x40A3; fFn = LogiFeature(sp, lp, idx, 0x40A3); }
                    byte fBl = LogiFeature(sp, lp, idx, 0x1982);
                    byte fLed = fBl == 0 ? LogiFeature(sp, lp, idx, 0x8070) : (byte)0;
                    if (fFn == 0 && fBl == 0 && fLed == 0 && !(fRate != 0 && hasKbd)) continue;

                    int[] rates = new int[0];
                    if (fRate != 0)
                    {
                        byte[] rl = LogiSend(sp, lp, idx, fRate, (byte)((0 << 4) | LogiMe), 400);
                        if (rl != null && rl.Length >= 1) rates = Mouse2.ParseLogiRates(rl[0]);
                    }
                    string name = LogiName(sp, lp, idx);
                    if (string.IsNullOrEmpty(name)) name = !isReceiver && prod != "" ? prod : "Logitech Keyboard";
                    if (!name.StartsWith("Logitech", StringComparison.OrdinalIgnoreCase)) name = "Logitech " + name;
                    found.Add(new Keyboard2
                    {
                        Name = name, Brand = "Logitech", Wired = !isReceiver && idx == 0xFF,
                        SupportedRates = rates, CanFnLock = fFn != 0,
                        CanBrightness = fBl != 0 || fLed != 0, BrightnessToggleOnly = true,
                        isLogi = true, logiShortPath = sc == null ? null : sc.Path, logiLongPath = lc == null ? null : lc.Path,
                        logiIdx = idx, featRate = fRate, featFn = fFn, fnFeatId = fnId, featBacklight = fBl, featLed = fLed
                    });
                }
            }
        }
        return found;
    }

    static byte[] LogiSend(LogiPipe sp, LogiPipe lp, byte idx, byte feat, byte fn, int ms, params byte[] rest)
    {
        bool big = lp != null;
        if (!big && sp == null) return null;
        byte[] q = new byte[big ? 20 : 7];
        q[0] = (byte)(big ? 0x11 : 0x10); q[1] = idx; q[2] = feat; q[3] = fn;
        if (rest != null && rest.Length > 0) Array.Copy(rest, 0, q, 4, Math.Min(rest.Length, q.Length - 4));
        if (lp != null) lp.Flush();
        if (sp != null) sp.Flush();
        if (!(big ? lp : sp).Write(q)) return null;
        int end = Environment.TickCount + ms;
        while (unchecked(end - Environment.TickCount) > 0)
        {
            foreach (LogiPipe d in new[] { lp, sp })
            {
                if (d == null) continue;
                byte[] r;
                while ((r = d.Read(15)) != null)
                {
                    if (r.Length < 7 || (r[0] != 0x10 && r[0] != 0x11) || r[1] != idx) continue;
                    if (r[2] == feat && r[3] == fn) return r.Skip(4).ToArray();
                    if ((r[2] == 0xFF || r[2] == 0x8F) && r[3] == feat && r[4] == fn) return null;
                }
            }
        }
        return null;
    }

    static byte LogiFeature(LogiPipe sp, LogiPipe lp, byte idx, int id)
    {
        byte[] p = LogiSend(sp, lp, idx, 0, (byte)((0 << 4) | LogiMe), 400, (byte)(id >> 8), (byte)id);
        return p == null || p.Length < 1 ? (byte)0 : p[0];
    }

    static string LogiName(LogiPipe sp, LogiPipe lp, byte idx)
    {
        byte f = LogiFeature(sp, lp, idx, 0x0005);
        byte[] p = f == 0 ? null : LogiSend(sp, lp, idx, f, (byte)((0 << 4) | LogiMe), 400);
        if (p == null || p.Length < 1) return null;
        int len = Math.Min((int)p[0], 60);
        StringBuilder t = new StringBuilder();
        while (t.Length < len)
        {
            p = LogiSend(sp, lp, idx, f, (byte)((1 << 4) | LogiMe), 400, (byte)t.Length);
            if (p == null || p.Length < 1 || p[0] == 0) break;
            foreach (byte c in p) { if (t.Length >= len || c == 0) break; t.Append((char)c); }
        }
        return t.Length < 2 ? null : t.ToString();
    }

    byte[] LogiCall(byte feat, int fn, int ms, params byte[] rest)
    {
        lock (one)
        using (LogiPipe sp = LogiPipe.Open(logiShortPath, 7, 7))
        using (LogiPipe lp = LogiPipe.Open(logiLongPath, 20, 20))
        {
            if (sp == null && lp == null) return null;
            return LogiSend(sp, lp, logiIdx, feat, (byte)((fn << 4) | LogiMe), ms, rest);
        }
    }

    byte[] RazerTalk(byte[] q)
    {
        lock (one) using (SafeFileHandle h = Hid.Open(razerPath, false))
        {
            if (h.IsInvalid) return null;
            for (int n = 0; n < 3; n++)
            {
                if (!Hid.HidD_SetFeature(h, q, q.Length)) return null;
                for (int k = 0; k < 4; k++)
                {
                    Thread.Sleep(30);
                    byte[] r = new byte[91];
                    if (!Hid.HidD_GetFeature(h, r, r.Length)) return null;
                    if (r[2] != q[2] || r[7] != q[7] || r[8] != q[8]) break;
                    if (r[1] == 2) return r;
                    if (r[1] == 5) return null;
                    if (r[1] > 1) break;
                }
            }
        }
        return null;
    }

    public KeyboardState Read()
    {
        KeyboardState s = new KeyboardState();
        if (isLogi)
        {
            if (featRate != 0)
            {
                byte[] r = LogiCall(featRate, 1, 400, 0);
                if (r != null && r.Length >= 1 && r[0] > 0 && 1000 % r[0] == 0) s.Hz = 1000 / r[0];
            }
            if (featFn != 0)
            {
                byte[] r = LogiCall(featFn, 0, 400);
                s.FnLock = ParseLogiFn(fnFeatId, r);
            }
            if (featBacklight != 0)
            {
                byte[] r = LogiCall(featBacklight, 0, 400);
                if (r != null && r.Length >= 1) s.Brightness = (r[0] & 1) != 0 ? 100 : 0;
            }
            else if (featLed != 0)
            {
                int v;
                s.Brightness = ledStateCache.TryGetValue(Name, out v) ? v : 100;
            }
            return s;
        }
        byte[] rr = RazerTalk(BuildRazerKbdBrightness(tid, 0, false));
        if (rr == null) return null;
        s.Brightness = (int)Math.Round(rr[11] * 100.0 / 255.0);
        return s;
    }

    public bool SetRate(int hz)
    {
        if (!isLogi || featRate == 0 || !SupportedRates.Contains(hz) || 1000 % hz != 0) return false;
        byte ms = (byte)(1000 / hz);
        if (LogiCall(featRate, 2, 500, ms) == null) return false;
        byte[] r = LogiCall(featRate, 1, 400, 0);
        return r != null && r.Length >= 1 && r[0] == ms;
    }

    public bool SetFnLock(bool on)
    {
        if (!isLogi || featFn == 0) return false;
        if (LogiCall(featFn, 1, 500, BuildLogiFnSet(fnFeatId, on)) == null) return false;
        byte[] r = LogiCall(featFn, 0, 400);
        return ParseLogiFn(fnFeatId, r) == on;
    }

    public bool SetBrightness(int pct)
    {
        pct = Math.Max(0, Math.Min(100, pct));
        if (isLogi)
        {
            if (featBacklight != 0)
            {
                return LogiCall(featBacklight, 1, 500, (byte)(pct > 0 ? 1 : 0), 0x00) != null;
            }
            if (featLed != 0)
            {
                byte[] cmd = pct > 0 ? new byte[] { 0x00, 0x01, 0xFF, 0xFF, 0xFF } : new byte[] { 0x00, 0x00, 0x00 };
                bool ok = LogiCall(featLed, 3, 500, cmd) != null;
                if (ok) ledStateCache[Name] = pct > 0 ? 100 : 0;
                return ok;
            }
            return false;
        }
        return RazerTalk(BuildRazerKbdBrightness(tid, pct, true)) != null;
    }
}

// Windows' own keyboard repeat settings (works for every keyboard)
static class KeyboardWin
{
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] static extern bool GetInt(int what, int n, out int v, int flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] static extern bool SetInt(int what, int n, IntPtr v, int flags);
    public static int Delay { get { int v; return GetInt(0x0016, 0, out v, 0) ? Math.Max(0, Math.Min(3, v)) : 1; } set { SetInt(0x0017, Math.Max(0, Math.Min(3, value)), IntPtr.Zero, 3); } }   // 0=250ms..3=1000ms
    public static int Speed { get { int v; return GetInt(0x000A, 0, out v, 0) ? Math.Max(0, Math.Min(31, v)) : 31; } set { SetInt(0x000B, Math.Max(0, Math.Min(31, value)), IntPtr.Zero, 3); } }   // 0=slow..31=fast
}
