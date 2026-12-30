// RevoScope - how each brand answers the battery question. Only battery and status questions are sent, never a setting.
// Logitech, SteelSeries, Corsair, HyperX and Rapoo are rewritten in C# from BatteryHub (GPL-3.0-or-later,
// https://github.com/krisgfx9/Wireless-Device-Battery-Monitor), which builds on Solaar, HeadsetControl, rivalcfg,
// HyperHeadset and others. See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

class Found { public string Name; public int? Level; public bool? Charging; }   // no level: it answered that it is off

// one collection of a USB device, with the sizes of its reports
class Coll
{
    public string Path, Vid, Pid, Group; public int Face, Usage, Page, In, Out, Feat;
    static readonly Dictionary<string, Coll> known = new Dictionary<string, Coll>();
    public static Coll Of(string path, Match m)
    {
        Coll c; if (known.TryGetValue(path, out c)) return c;
        ushort[] s; using (SafeFileHandle h = Hid.Open(path, false)) { if (h.IsInvalid) return null; s = Hid.Caps(h); }
        c = new Coll { Path = path, Vid = m.Groups[1].Value.ToUpperInvariant(), Pid = m.Groups[2].Value.ToUpperInvariant(), Face = m.Groups[3].Success ? Convert.ToInt32(m.Groups[3].Value, 16) : 0, Usage = s[0], Page = s[1], In = s[2], Out = s[3], Feat = s[4] };
        string[] p = path.ToLowerInvariant().Split('#'); c.Group = p.Length < 3 ? path : Regex.Replace(p[1], "&col[0-9a-f]{2}", "") + "#" + Regex.Replace(p[2], "&[^&]*$", "");   // the same for all collections of one interface
        if (known.Count > 400) known.Clear(); known[path] = c; return c;
    }
}

// an open device: writes a report, waits for one, and gives up in time
class Line : IDisposable
{
    readonly SafeFileHandle h; readonly FileStream s; readonly Coll c; IAsyncResult pending; byte[] buf; bool dead;
    public bool Dead { get { return dead; } }
    Line(SafeFileHandle handle, Coll coll, FileAccess access) { h = handle; c = coll; s = new FileStream(handle, access, 1, true); }
    Line(SafeFileHandle handle, Coll coll) { h = handle; c = coll; s = null; }
    public static Line Open(Coll c) { if (c == null) return null; SafeFileHandle h = Hid.OpenAsync(c.Path); if (h.IsInvalid) { h.Dispose(); return null; } try { return new Line(h, c, FileAccess.ReadWrite); } catch (Exception) { h.Dispose(); return null; } }
    public static Line OpenRead(Coll c) { if (c == null) return null; SafeFileHandle h = Hid.OpenReadAsync(c.Path); if (!h.IsInvalid) { try { return new Line(h, c, FileAccess.Read); } catch (Exception) { h.Dispose(); return null; } } h.Dispose(); return Open(c); }
    public static Line OpenFeature(Coll c) { if (c == null) return null; SafeFileHandle h = Hid.Open(c.Path, false); if (!h.IsInvalid) return new Line(h, c); h.Dispose(); return Open(c); }
    public void Dispose() { try { if (s != null) s.Dispose(); else if (h != null) h.Dispose(); } catch (Exception) { } }
    public bool Write(params byte[] d)
    {
        if (dead || s == null || c.Out == 0 || !s.CanWrite) return false; byte[] b = new byte[c.Out]; Array.Copy(d, b, Math.Min(d.Length, b.Length));
        try { IAsyncResult r = s.BeginWrite(b, 0, b.Length, null, null); if (!r.AsyncWaitHandle.WaitOne(1000)) { dead = true; return false; } s.EndWrite(r); return true; } catch (Exception) { return false; }
    }
    public byte[] Read(int ms)   // null when nothing came. A report without a number starts with its first byte
    {
        if (dead || s == null || c.In == 0) return null;
        try
        {
            if (pending == null) { buf = new byte[c.In]; pending = s.BeginRead(buf, 0, buf.Length, null, null); }
            if (!pending.AsyncWaitHandle.WaitOne(Math.Max(0, ms))) return null; IAsyncResult r = pending; pending = null; int n = s.EndRead(r); if (n <= 0) return null; int skip = buf[0] == 0 ? 1 : 0; return buf.Skip(skip).Take(n - skip).ToArray();
        }
        catch (Exception) { dead = true; return null; }
    }
    public void Flush() { Hid.HidD_FlushQueue(h); if (s != null && pending != null && pending.IsCompleted) Read(0); }
    public byte[] Wait(int ms, Func<byte[], bool> ok) { int end = Environment.TickCount + ms; for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !dead; ) { byte[] r = Read(left); if (r != null && ok(r)) return r; } return null; }
    public byte[] Ask(int ms, Func<byte[], bool> ok, params byte[] q) { Flush(); return Write(q) ? Wait(ms, ok) : null; }
    public bool SetFeature(byte[] d) { byte[] b = new byte[c.Feat]; Array.Copy(d, b, Math.Min(d.Length, b.Length)); return c.Feat > 0 && Hid.HidD_SetFeature(h, b, b.Length); }
    public byte[] GetFeature(byte id) { byte[] b = new byte[c.Feat]; if (b.Length == 0) return null; b[0] = id; return Hid.HidD_GetFeature(h, b, b.Length) ? b : null; }
    public byte[] GetInputReport(byte id) { byte[] b = new byte[c.In]; if (b.Length == 0) return null; b[0] = id; return Hid.HidD_GetInputReport(h, b, b.Length) ? b : null; }
    public void Prime(byte id) { byte[] b = new byte[c.In]; if (b.Length == 0) return; b[0] = id; Hid.HidD_GetInputReport(h, b, b.Length); }
}

static class Brands
{
    public static readonly string[] Vids = { "046D", "1038", "1B1C", "03F0", "0951", "0ECB", "24AE" };
    public static bool Knows(string vid) { return Vids.Contains(vid) || MouseBatteries.Vids.Contains(vid) || GearBatteries.Vids.Contains(vid); }

    // every device these brands have here: a name for the source, and how to ask it
    public static void Look(List<Coll> all, Action<string, Func<Source, List<Found>>> add)
    {
        foreach (IGrouping<string, Coll> g in all.Where(c => c.Vid == "046D" && c.Path.IndexOf("{0000", StringComparison.Ordinal) < 0).GroupBy(c => c.Pid + c.Group))   // a Bluetooth one comes from Windows
        {
            Coll a = g.FirstOrDefault(c => c.Out == 7 && (c.Page == 0xFF00 && c.Usage == 1 || c.Page == 0xFF43 && c.Usage == 0x301)), b = g.FirstOrDefault(c => c.Out == 20 && (c.Page == 0xFF00 && c.Usage == 2 || c.Page == 0xFF43 && (c.Usage == 0x202 || c.Usage == 0x302 || c.Usage == 0x602)));
            if (a != null || b != null) add("logitech " + g.Key, s => new Logitech(a, b).Ask(s));
        }
        HashSet<string> rapooPresent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (IGrouping<string, Coll> g in all.Where(c => c.Vid != "046D").GroupBy(c => c.Vid + c.Pid))
        {
            List<Coll> l = g.ToList(); string pid = l[0].Pid;
            if (l[0].Vid == "1038") { Func<Line, Found> f; Coll c = Steel(pid, l, out f); if (c != null) add("steelseries " + pid, s => One(c, f)); }
            else if (l[0].Vid == "1B1C") CorsairLook(pid, l, add);
            else if (l[0].Vid == "0ECB") { Coll c = l.FirstOrDefault(x => x.Page == 0xFF13 && x.Usage == 1 && x.Feat >= 2); if (c != null) { string n = JblName(pid); add("jbl " + pid, s => JblAsk(c, n)); } }
            else if (l[0].Vid == "24AE") RapooLook(pid, l, rapooPresent, add);
            else if (MouseBatteries.Vids.Contains(l[0].Vid) || GearBatteries.Vids.Contains(l[0].Vid) || l[0].Vid == "1532") continue;
            else { Func<Line, Source, Found> f; List<Coll> c = HyperX(l[0].Vid, pid, l, out f); if (c != null && c.Count > 0) add("hyperx " + pid, s => c.Select(x => One(x, y => f(y, s))).FirstOrDefault(x => x != null)); }
        }
        foreach (string k in rapooLines.Keys.Where(k => !rapooPresent.Contains(k)).ToList())
        {
            try { rapooLines[k].Dispose(); } catch (Exception) { }
            rapooLines.Remove(k);
        }
        MouseBatteries.Look(all, add);
        GearBatteries.Look(all, add);
        foreach (string port in KrakenPorts()) add("kraken " + port, s => KrakenAsk(port));
    }

    // ---- Rapoo VT wireless gaming mice (VID 24AE), passive listener + asked fallback (VT3SE family)
    static readonly Dictionary<string, Line> rapooLines = new Dictionary<string, Line>(StringComparer.OrdinalIgnoreCase);
    static readonly string[] RapooModels =
    {
        "4610 1410 Rapoo VT0", "4620 1420 Rapoo VT0 Max", "4615 1415 Rapoo VT1", "4644 1444 Rapoo VT1 Max",
        "4622 1422 Rapoo VT2", "4623 1423 Rapoo VT2 Max", "4612 1412 Rapoo VT3", "4617 1417 Rapoo VT3 Max (Gen 2)",
        "4B06 1B06 Rapoo VT3 Max V2", "4611 1411 Rapoo VT3S", "4621 1421 Rapoo VT3S Max",
        "4613 1413 Rapoo VT7", "4616 1416 Rapoo VT7 Max", "4614 1414 Rapoo VT9 (Gen 2)", "4618 1418 Rapoo VT9 Max",
        "4415 1215 Rapoo VT3 Pro", "4433 1233 Rapoo VT1 Pro Max", "- 1244 Rapoo VT3 Pro Max",
        "- 185A Rapoo VT9 PRO", "- 1200 Rapoo VT9 Air", "- 1205 Rapoo VT9 PRO", "- 1211 Rapoo VT9 PRO",
        "- 189F Rapoo VT3SE", "- 189E Rapoo VT9SE PLUS"
    };
    static string RapooName(string pid, ushort mousePid, string path)
    {
        string mp = mousePid != 0 ? mousePid.ToString("X4") : "";
        if (mp != "")
            foreach (string line in RapooModels) { string[] p = line.Split(new[] { ' ' }, 3); if (p[0] == mp || p[1] == mp) return p[2]; }
        foreach (string line in RapooModels) { string[] p = line.Split(new[] { ' ' }, 3); if (p[0] == pid || p[1] == pid) return p[2]; }
        string prod = path == null ? null : Hid.Product(path);
        return string.IsNullOrEmpty(prod) || string.Equals(prod, "Rapoo Gaming Device", StringComparison.OrdinalIgnoreCase) ? "Rapoo Wireless Mouse" : prod;
    }
    static bool IsRapooLegacy(string pid)
    {
        return In(pid, "1215 4415 1233 4433 1244 185A 1200 1205 1211 1214 1227 1230 1231 1235 1213 1845 184B 1861 1601 1844 1846 1847 1849 1851 1870 1871");
    }
    public static bool RapooDecode(byte[] r, bool legacy, out int level, out bool charging, out ushort mousePid)
    {
        level = -1; charging = false; mousePid = 0;
        if (r == null || r.Length == 0) return false;
        int state, percent;
        if (!legacy)
        {
            if (r[0] != 0x07 || r.Length < 9 || (r[1] & 0x0F) > 2) return false;
            state = r[7]; percent = r[8];
            if (r.Length >= 15) mousePid = (ushort)(r[13] | (r[14] << 8));
        }
        else
        {
            if (r[0] != 0xBB || r.Length < 7 || r[1] != 0xB0) return false;
            state = r[5]; percent = r[6];
        }
        if ((state != 1 && state != 2) || percent > 100) return false;
        charging = state == 2; level = percent; return true;
    }
    static void RapooLook(string pid, List<Coll> l, HashSet<string> present, Action<string, Func<Source, List<Found>>> add)
    {
        Coll c = l.FirstOrDefault(x => x.Page == 0xFF00 && x.Usage == 2 && (x.In == 16 || x.In == 19 || (x.In == 13 && In(pid, "1417 1214 1423 4616")) || (x.In == 7 && IsRapooLegacy(pid))));
        if (c != null) { present.Add(c.Path); add("rapoo " + pid, s => RapooAsk(c, pid)); return; }
        if (In(pid, "189F 189E 1856 1869"))
        {
            Coll rx = l.FirstOrDefault(x => x.Page == 0xFF01 && x.Usage == 1 && x.In >= 8);
            Coll tx = l.FirstOrDefault(x => x.Page == 0xFF02 && x.Usage == 1 && x.Feat == 9);
            if (rx != null && tx != null) add("rapoo " + pid, s => RapooAsked(rx, tx, pid));
        }
    }
    static List<Found> RapooAsk(Coll c, string pid)
    {
        bool legacy = c.In == 7;
        Line d; bool fresh = !rapooLines.TryGetValue(c.Path, out d) || d == null;
        if (fresh) { d = Line.OpenRead(c); if (d == null) return null; rapooLines[c.Path] = d; }
        int level = -1; bool charging = false, got = false; ushort mousePid = 0;
        if (!fresh)
        {
            for (int i = 0; i < 64; i++)
            {
                byte[] r = d.Read(30); if (r == null) break;
                int lv; bool ch; ushort mp;
                if (RapooDecode(r, legacy, out lv, out ch, out mp)) { level = lv; charging = ch; mousePid = mp; got = true; }
            }
        }
        if (!got)
        {
            int start = Environment.TickCount, end = unchecked(start + 5500);
            for (int attempt = 0; attempt < 2 && !got; attempt++)
            {
                for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !d.Dead; )
                {
                    byte[] r = d.Read(left); if (r == null) break;
                    int lv; bool ch; ushort mp;
                    if (RapooDecode(r, legacy, out lv, out ch, out mp)) { level = lv; charging = ch; mousePid = mp; got = true; break; }
                }
                if (!got && attempt == 0 && !fresh && d.Dead && unchecked(Environment.TickCount - start) < 50)
                {
                    d.Dispose(); rapooLines.Remove(c.Path);
                    d = Line.OpenRead(c); if (d == null) return null;
                    rapooLines[c.Path] = d;
                }
                else break;
            }
        }
        return got ? new List<Found> { On(RapooName(pid, mousePid, c.Path), level, charging) } : null;
    }
    static List<Found> RapooAsked(Coll rx, Coll tx, string pid)
    {
        using (Line d = Line.OpenRead(rx))
        {
            if (d == null) return null;
            using (SafeFileHandle h = Hid.Open(tx.Path, false))
            {
                SafeFileHandle use = h;
                SafeFileHandle fallback = null;
                try
                {
                    if (use.IsInvalid) { fallback = Hid.Open(tx.Path, true); if (fallback.IsInvalid) return null; use = fallback; }
                    d.Flush();
                    byte[] q = { 0x00, 0x80, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x7E };
                    if (!Hid.HidD_SetFeature(use, q, q.Length)) return null;
                    byte[] r = d.Wait(2000, x => x.Length >= 3 && x[0] == 0x06 && x[1] == 0x56 && x[2] <= 100);
                    return r == null ? null : new List<Found> { On(RapooName(pid, 0, rx.Path), r[2], null) };
                }
                finally { if (fallback != null) fallback.Dispose(); }
            }
        }
    }
    static List<string> KrakenPorts()
    {
        List<string> list = new List<string>();
        try
        {
            HashSet<string> active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (RegistryKey sc = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
                if (sc != null) foreach (string vn in sc.GetValueNames()) { string v = sc.GetValue(vn) as string; if (!string.IsNullOrEmpty(v)) active.Add(v); }
            if (active.Count == 0) return list;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (RegistryKey usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB"))
            {
                if (usb == null) return list;
                foreach (string sub in usb.GetSubKeyNames())
                {
                    if (!sub.StartsWith("VID_1532&PID_052C", StringComparison.OrdinalIgnoreCase)) continue;
                    using (RegistryKey k = usb.OpenSubKey(sub))
                    {
                        if (k == null) continue;
                        foreach (string inst in k.GetSubKeyNames())
                        {
                            using (RegistryKey dp = k.OpenSubKey(inst + @"\Device Parameters"))
                            {
                                string pn = dp == null ? null : dp.GetValue("PortName") as string;
                                if (!string.IsNullOrEmpty(pn) && active.Contains(pn) && seen.Add(pn)) list.Add(pn);
                            }
                        }
                    }
                }
            }
        }
        catch (Exception) { }
        return list;
    }
    static List<Found> KrakenAsk(string port)
    {
        const string Name = "Razer Kraken V3 Pro";
        try
        {
            using (SerialPort sp = new SerialPort(port, 9600, Parity.None, 8, StopBits.One))
            {
                sp.ReadTimeout = 500; sp.WriteTimeout = 500; sp.DtrEnable = true; sp.RtsEnable = true;
                sp.Open(); sp.DiscardInBuffer();
                byte[] q = new byte[28]; q[0] = 0x01; q[1] = 0xF3; q[2] = 0xFF; q[3] = 0x18; q[4] = 0x02; q[5] = 0x20; q[6] = 0x24;
                sp.Write(q, 0, q.Length);
                byte[] buf = new byte[64]; int total = 0, start = Environment.TickCount, last = start;
                while (total < 31 && unchecked(Environment.TickCount - start) < 500)
                {
                    int avail = sp.BytesToRead;
                    if (avail > 0) { int n = sp.Read(buf, total, Math.Min(avail, buf.Length - total)); if (n > 0) { total += n; last = Environment.TickCount; } }
                    else { if (total >= 14 && unchecked(Environment.TickCount - last) >= 80) break; Thread.Sleep(15); }
                }
                if (total < 14 || buf[0] != 0x04 || buf[1] != 0x0E || buf[4] != 0xF3 || buf[5] != 0xFF || buf[6] != 0x00 || buf[7] != 0x02 || buf[8] != 0x20 || buf[9] != 0x24) return null;
                if ((buf[10] & 0x01) == 0 || (buf[11] == 0 && buf[12] == 0 && buf[13] == 0)) return new List<Found> { Off(Name) };
                if (buf[13] > 100) return null;
                return new List<Found> { On(Name, buf[13], (buf[10] & 0x04) != 0) };
            }
        }
        catch (Exception) { return null; }
    }
    static string JblName(string pid)
    {
        switch (pid)
        {
            case "2069": return "JBL Quantum 810 Wireless";
            case "2088": return "JBL Quantum 910 Wireless";
            case "205C": return "JBL Quantum 610 Wireless";
            case "203C": return "JBL Quantum 600 Wireless";
            case "206B": return "JBL Quantum 350 Wireless";
            default: return "JBL Quantum Wireless";
        }
    }
    static List<Found> JblAsk(Coll c, string name)
    {
        using (SafeFileHandle h = Hid.Open(c.Path, false))
        {
            if (h.IsInvalid) return null;
            byte[] st = new byte[c.Feat]; st[0] = 0x68; if (!Hid.HidD_GetFeature(h, st, st.Length)) return null;
            if (st[1] == 0) return new List<Found> { Off(name) };
            byte[] lv = new byte[c.Feat]; lv[0] = 0x49; if (!Hid.HidD_GetFeature(h, lv, lv.Length) || lv[1] > 100) return null;
            return new List<Found> { On(name, lv[1], null) };
        }
    }
    internal static List<Found> One(Coll c, Func<Line, Found> f) { using (Line d = Line.Open(c)) { if (d == null) return null; Found r = f(d); return r == null ? null : new List<Found> { r }; } }
    internal static Found On(string name, int? level, bool? charging) { return level.HasValue && (level < 0 || level > 100) ? null : level.HasValue ? new Found { Name = name, Level = level, Charging = charging } : null; }
    internal static Found Off(string name) { return new Found { Name = name }; }
    static int Map(int v, int lo, int hi) { return Cap((v - lo) * 100 / (hi - lo)); }
    internal static int Cap(int v) { return Math.Max(0, Math.Min(100, v)); }
    internal static bool In(string pid, string list) { return list.IndexOf(pid, StringComparison.Ordinal) >= 0; }
    public static int Curve(int mv, int[] v, int[] p) { if (mv >= v[0]) return p[0]; for (int i = 1; i < v.Length; i++) if (mv >= v[i]) return p[i] + (p[i - 1] - p[i]) * (mv - v[i]) / (v[i - 1] - v[i]); return p[p.Length - 1]; }

    // ---- SteelSeries
    static readonly string[] Aerox =   // on the cable, on the receiver, 2 = the newer answer, name
    {
        "183A 1838 1 Aerox 3 Wireless", "187A 1878 1 Aerox 3 Wireless", "1892 1890 2 Aerox 3 Wireless Gen 2", "1854 1852 1 Aerox 5 Wireless", "185E 185C 1 Aerox 5 Wireless", "- 1860 1 Aerox 5 Wireless",
        "185A 1858 1 Aerox 9 Wireless", "- 1874 1 Aerox 9 Wireless", "1842 1840 1 Prime Wireless", "184A 1848 1 Prime Mini Wireless"
    };
    static Coll Steel(string pid, List<Coll> l, out Func<Line, Found> f)
    {
        const string S = "SteelSeries "; f = null; Coll old = l.FirstOrDefault(c => c.Page == 0xFF43 && c.Usage == 0x202); Func<int, Coll> face = n => l.FirstOrDefault(c => c.Face == n && c.Out > 0);
        if (In(pid, "12B3 12B6 12D7")) { f = d => { byte[] r = d.Ask(1000, x => x.Length > 3, 6, 0x12); return r == null ? null : r[2] == 1 ? Off(S + "Arctis 1 Wireless") : On(S + "Arctis 1 Wireless", Cap(r[3]), null); }; return old; }
        if (In(pid, "1260 12AD 1252")) { string n = S + (pid == "1252" ? "Arctis Pro" : "Arctis 7"); f = d => { byte[] r = d.Ask(1000, x => x.Length > 2, 6, 0x18); return r == null ? null : r[2] == 0 ? Off(n) : On(n, Cap(r[2]), null); }; return old; }
        if (pid == "12C2") { f = d => { byte[] r = d.Ask(1000, x => x.Length > 4, 0, 0x20); return r == null ? null : On(S + "Arctis 9", Map(r[3], 0x64, 0x9A), r[4] == 1); }; return face(0); }
        if (pid == "1290") { f = d => { byte[] r = d.Ask(1000, x => x.Length > 0, 0, 0x41, 0xAA); if (r == null) return null; if (r[0] == 2) return Off(S + "Arctis Pro Wireless"); r = d.Ask(1000, x => x.Length > 0, 0, 0x40, 0xAA); return r == null || r[0] > 4 ? null : On(S + "Arctis Pro Wireless", r[0] * 25, null); }; return face(0); }
        if (In(pid, "12E0 12E5 225D")) { string n = S + "Arctis Nova Pro Wireless"; f = d => { byte[] r = d.Ask(1000, x => x.Length > 15, 6, 0xB0); return r == null ? null : r[15] == 1 ? Off(n) : On(n, Map(r[6], 0, 8), r[15] == 2); }; return face(4); }
        if (In(pid, "220E 2212 2216 2236 2269 226D 2232 2253 230A 2317 2202 22A1 227E 2206 2258 229E 22AD 223A 22A9 227A 22A4 22A5 220A 22A7 2264 2255 22AB")) { f = d => Nova(d, pid); return l.FirstOrDefault(c => c.Page == 0xFFC0 && c.Usage == 1); }
        foreach (string line in Aerox)
        {
            string[] p = line.Split(new[] { ' ' }, 4); if (p[0] != pid && p[1] != pid) continue; bool wired = p[0] == pid, two = p[2] == "2"; string n = S + p[3]; byte cmd = wired ? (byte)0x92 : (byte)0xD2;
            f = d =>
            {
                byte[] r = null; d.Flush(); for (int i = 0; i < 10 && r == null; i++) { if (!d.Write(0, cmd)) return null; r = d.Wait(100, x => x.Length > (two ? 2 : 1) && x[0] == cmd || x.Length > 1 && x[0] == 0x40 && x[1] == 0xFF); }   // GG can take an answer away, so it asks again
                if (r == null || r[0] != cmd) return null; if (two) return r[1] > 2 || r[2] > 100 || !wired && r[1] == 0 && r[2] == 0 ? null : On(n, r[2], r[1] != 0);
                int step = r[1] & 0x7F; return step == 0 || step > 21 ? null : On(n, (step - 1) * 5, (r[1] & 0x80) != 0);
            };
            return face(3);
        }
        if (In(pid, "1830 1872 172B 1726")) { string n = S + (pid == "1872" ? "Rival 3 Wireless Gen 2" : pid == "1830" ? "Rival 3 Wireless" : "Rival 650 Wireless"); f = d => { byte[] r = d.Ask(300, x => x.Length > 2, 0, 0xAA, 1); return r == null || r[0] == 0 ? null : On(n, Cap(r[0]), r[2] != 0); }; return face(pid[1] == '8' ? 3 : 0); }
        if (pid == "1880") { f = d => { byte[] r = d.Ask(500, x => x.Length > 2 && x[0] == 0x92 && x[1] == 0, 0, 0x92); return r == null ? null : On(S + "Rival Pro", r[2], null); }; return face(2); }
        return null;
    }
    static Found Nova(Line d, string pid)
    {
        byte[] r = d.Ask(1000, x => x.Length > 6, 0, 0xB0); if (r == null) return null; string n;
        if (In(pid, "220E 2212 2216 2236")) { n = "SteelSeries Arctis 7+"; return r[1] == 1 ? Off(n) : On(n, Map(r[2], 0, 4), r[3] == 1); }
        if (In(pid, "2269 226D 2232 2253 2255 2264")) { n = "SteelSeries Arctis Nova " + (pid == "2232" ? "5" : pid[2] == '6' && pid != "2264" ? "3P Wireless" : "5X"); return r[1] == 2 ? Off(n) : On(n, Cap(r[3]), r[4] == 1); }
        if (In(pid, "230A 2317")) { n = "SteelSeries Arctis GameBuds" + (pid == "2317" ? " X" : ""); int low = 999; if (r[3] == 3) low = r[5]; if (r[4] == 3) low = Math.Min(low, r[6]); return low == 999 ? Off(n) : On(n, Cap(low), null); }   // the emptier one of the two
        n = "SteelSeries Arctis Nova 7"; return r[3] == 0 ? Off(n) : On(n, In(pid, "2202 2206 220A 223A 227A 22A4") ? Map(r[2], 0, 4) : Cap(r[2]), r[3] == 1 || r[3] == 2);
    }

    // ---- Corsair
    static void CorsairLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        Coll c;
        if (In(pid, "1B1C 1B27 0A14 0A16 0A17 0A1D 0A1A 1B2A 1B23 1B29 0A55 0A51 0A52 0A38 0A4F 0A2B 0A75 0A56"))
        {
            c = l.FirstOrDefault(x => (x.Page == 0xFFC5 || x.Page == 0xFF00) && x.Out > 0); if (c == null) return;
            add("corsair " + pid, s => One(c, d => { byte[] r = d.Ask(1000, x => x.Length > 4, 0xC9, 0x64); string n = Hid.Product(c.Path) ?? "Corsair Headset"; return r == null ? null : r[4] == 0 ? Off(n) : r[4] == 1 || r[4] == 2 || r[4] == 4 || r[4] == 5 ? On(n, Cap(r[2] & 0x7F), r[4] > 3) : null; }));
            return;
        }
        if (In(pid, "2B2A 2B34 2B35 2B28"))
        {
            c = l.FirstOrDefault(x => x.Page == 0xFF02 && x.Usage == 2 && x.Out >= 17 && x.In >= 17); if (c == null) return; string n = pid == "2B34" || pid == "2B35" ? "Corsair Sabre v2 Pro Wireless" : "Corsair Sabre v2 Pro Ultralight";
            add("corsair " + pid, s => One(c, d => { byte[] r = Compx(d, 3); if (r != null && r[6] == 0) return null; r = Compx(d, 4); return r == null ? null : On(n, r[6], r[7] != 0); }));
            return;
        }
        bool known = In(pid, "2A08 2A02 0A97 0A64 0A62 0A3E 0A3D 2B00 2B22 1BDC 1BA6"); List<Coll> b = l.Where(x => (x.Out == 64 || x.Out == 65) && (x.In == 64 || x.In == 65) && (x.Page == 0xFF42 || known && (x.Page >= 0xFF00 || x.Face == 4))).ToList(); if (b.Count == 0) return;
        add("corsair " + pid, s => { foreach (Coll x in b) using (Line d = Line.Open(x)) { List<Found> r = d == null ? null : Bragi(d, x); if (r != null && r.Count > 0) return r; } return null; });
    }
    internal static byte[] Compx(Line d, byte cmd) { byte[] q = new byte[17]; q[0] = 8; q[1] = cmd; q[16] = (byte)(0x55 - 8 - cmd); return d.Ask(500, x => x.Length >= 17 && x[0] == 8 && x[1] == cmd && (byte)(0x55 - x.Take(16).Sum(y => y)) == x[16], q); }
    static uint? BragiGet(Line d, bool plain, bool numbered, byte target, byte prop)   // a question only, the device stays in its own mode
    {
        byte[] q = plain ? new byte[] { 0, target, 2, prop } : numbered ? new byte[] { 2, target, 2, prop } : new byte[] { 0, 2, target, 2, prop }; int o = plain ? 0 : 1;
        byte[] r = d.Ask(300, x => x.Length >= o + 7 && x[o] == (target & 7) && x[o + 1] == 2, q); return r == null || r[o + 2] != 0 ? (uint?)null : BitConverter.ToUInt32(r, o + 3);
    }
    static List<Found> Bragi(Line d, Coll c)
    {
        bool num = c.Out == 64; string product = Hid.Product(c.Path) ?? ""; List<Found> l = new List<Found>();
        foreach (bool plain in new[] { false, true })
        {
            uint? bits = BragiGet(d, plain, num, 8, 0x36); List<byte> targets = Enumerable.Range(1, 7).Where(i => bits.HasValue && (bits.Value & 0xFE) != 0 ? (bits.Value >> i & 1) != 0 : i <= 3).Select(i => (byte)(8 | i)).ToList(); targets.Add(8);
            foreach (byte t in targets)
            {
                if (t == 8 && l.Count > 0) break; uint? v = BragiGet(d, plain, num, t, 0x0F); if (v == 0 || v > 1000) v = BragiGet(d, plain, num, t, 0x0F); if (!v.HasValue || v == 0 || v > 1000) continue;
                string n = product; if (t != 8 && (product == "" || product.IndexOf("Receiver", StringComparison.OrdinalIgnoreCase) >= 0)) { uint? id = BragiGet(d, plain, num, t, 0x12); n = id == 0x1B7E ? "Corsair Dark Core RGB Pro SE" : id.HasValue && (id >> 8 == 0x0A || id >> 8 == 0x2A) ? "Corsair Headset" : "Corsair Wireless Device" + (l.Count > 0 ? " " + (l.Count + 1) : ""); }
                uint? ch = BragiGet(d, plain, num, t, 0x10); l.Add(new Found { Name = n == "" ? "Corsair Wireless Device" : n, Level = Cap((int)(v.Value + 5) / 10), Charging = ch.HasValue ? (bool?)(ch == 1 || ch == 3) : null });
            }
            if (l.Count > 0) return l;
        }
        return l;
    }

    // ---- HyperX
    static List<Coll> HyperX(string vid, string pid, List<Coll> l, out Func<Line, Source, Found> f)
    {
        const string H = "HyperX "; f = null; Func<Func<Coll, bool>, List<Coll>> pick = x => l.Where(x).ToList();
        if (vid == "03F0")
        {
            bool core = In(pid, "069F 0995 0795");
            if (core || In(pid, "0FCC 05B7 0C9D 0AC1"))
            {
                string n = H + (core ? "Cloud II Core Wireless" : pid == "0AC1" ? "Cloud Flight 2 Wireless" : "Cloud III Wireless"); Func<Line, byte, byte[]> q = (d, c) => d.Ask(800, x => x.Length > 4 && x[0] == 0x66 && x[1] == c, 0x66, c);
                f = (d, s) => { byte[] r = q(d, 0x82); if (r == null) return null; if (r[2] == 0) return Off(n); byte[] c = q(d, 0x8A); r = q(d, 0x89); return r == null ? null : On(n, r[4], c == null ? (bool?)null : c[2] == 1); };
                return core ? pick(c => c.Page >= 0xFF00 && c.Out >= 62 && c.In >= 62) : pick(c => c.Out == 62 && c.In == 62);
            }
            if (In(pid, "06BE 02CC 03C6"))
            {
                string n = H + (pid == "03C6" ? "Cloud Stinger 3 Wireless" : "Cloud III S Wireless"); Func<Line, byte, byte[]> q = (d, c) => d.Ask(1000, x => x.Length > 6 && x[0] == 0x0C && x[5] == c && x[6] != 0xFF, 0x0C, 2, 3, 1, 0, c);
                f = (d, s) => { byte[] r = q(d, 2); if (r == null) return null; if (r[6] != 2) return Off(n); r = q(d, 6); byte[] c = q(d, 0x48); return r == null ? null : On(n, r[6], c == null ? (bool?)null : c[6] == 1 || c[6] == 2); }; return pick(c => c.Out == 64 && c.In == 64);
            }
            if (In(pid, "0696 018B 0C8C"))
            {
                Func<Line, byte, byte[]> q = (d, c) => d.Ask(1000, x => x.Length > 7 && x[0] == 6 && x[1] == 0xFF && x[2] == 0xBB && x[3] == c, 6, 0xFF, 0xBB, c);
                f = (d, s) => { byte[] r = q(d, 2); if (r == null || r[7] == 0) return null; byte[] c = q(d, 3); return On(H + (pid == "0C8C" ? "Cloud Flight" : "Cloud II Wireless"), r[7], c == null ? (bool?)null : c[4] == 1); }; return pick(c => c.Page == 0xFF90 && c.Usage == 0x303);
            }
            if (pid == "098D")
            {
                string n = H + "Cloud Alpha Wireless"; Func<Line, byte, byte[]> q = (d, c) => d.Ask(1000, x => x.Length > 3 && x[0] == 0x21 && x[2] == c, 0x21, 0xBB, c);
                f = (d, s) => { byte[] r = q(d, 3); if (r == null) return null; if (r[3] == 1) return Off(n); byte[] c = q(d, 0x0C); r = q(d, 0x0B); return r == null ? null : On(n, r[3], c == null ? (bool?)null : c[3] == 1); }; return pick(c => c.Page >= 0xFF00 && c.Out >= 3);
            }
            bool alpha = pid == "08BE";
            if (alpha || In(pid, "0AB5 0D97 0F98 0DA0 06BF 0CBD"))
            {
                string n = H + (alpha ? "Cloud Alpha 2 Wireless" : pid == "0AB5" ? "Pulsefire Haste 2 Core Wireless" : pid == "0DA0" ? "Pulsefire Haste 2 Mini" : pid == "06BF" ? "Pulsefire Saga Pro" : pid == "0CBD" ? "Pulsefire Haste 2 Pro" : "Pulsefire Haste 2 Wireless");
                f = (d, s) =>
                {
                    byte[] r = d.Ask(1000, x => x.Length > 7 && x[0] == 0x53 && x[1] == 1, 0x52, 1); if (alpha && r == null) return null; if (r != null && r[2] == 0 && pid != "0D97") { s.Away = true; return Off(n); }
                    if (s.Away && !alpha) { s.Away = false; return null; }   // just back: the mouse says 40 % for a few seconds, whatever its level is
                    for (int i = 0; i < 4; i++) { r = d.Ask(1000, x => x.Length > 0 && x[0] == 0xFF || x.Length > 7 && x[0] == 0x51 && x[1] == 2, 0x50, 2); if (r == null) return null; if (r[0] == 0x51) return On(n, r[2], r[3] == 1 || r[3] == 2 && !alpha); Thread.Sleep(30); } return null;
                };
                return alpha ? pick(c => c.Page == 0xFF13 && c.Usage == 0xFF00) : pid == "0CBD" ? pick(c => c.Page == 0xFF00 && c.Usage == 1 && c.In == 64 && c.Out == 64) : pick(c => c.Page >= 0xFF00 && c.Out >= 2 && c.In >= 8);
            }
            if (In(pid, "028E 048E")) { f = (d, s) => { byte[] r = d.Ask(800, x => x.Length > 5 && x[0] == 0x51, 0, 0x51); return r == null || r[4] == 0 ? null : On(H + "Pulsefire Haste Wireless", r[4], r[5] == 1 || r[5] == 2); }; return pick(c => c.Page == 0xFF00 && c.Usage == 1 && c.In >= 65 && c.Out >= 65); }
        }
        else
        {
            if (In(pid, "1718 16EA 16EB"))
            {
                bool two = pid == "1718"; Func<Line, byte, byte[]> q = (d, c) => { if (two) d.Prime(6); return d.Ask(1000, x => x.Length > 7 && x[0] == 0x0B && x[2] == 0xBB && x[3] == c, 6, 0, 2, 0, 0x9A, 0, 0, 0x68, 0x4A, 0x8E, 0x0A, 0, 0, 0, 0xBB, c, 0); };
                f = (d, s) => { byte[] r = q(d, 2); if (r == null || r[7] == 0) return null; byte[] c = two ? null : q(d, 3); return On(H + (two ? "Cloud II Wireless" : "Cloud Flight S"), r[7], c == null ? (bool?)null : c[4] == 1); }; return two ? pick(c => c.Out == 62) : pick(c => c.Page == 0xFF13 && c.Usage == 1 && c.In == 62 && c.Out == 62);
            }
            if (pid == "16E1") { f = (d, s) => { byte[] r = d.Ask(1000, x => x.Length > 5 && x[0] == 0x51, 0, 0x51); return r == null || r[1] != 0 || r[2] != 0 || r[3] != 3 ? null : On(H + "Pulsefire Dart", r[4], r[5] == 1); }; return pick(c => c.Page == 0xFF00 && c.Out >= 2 && c.In >= 6); }
        }
        if (vid == "0951" && In(pid, "16C4 1723 1749") || vid == "03F0" && pid == "0E90")
        {
            f = (d, s) =>
            {
                byte[] r = d.Ask(1000, x => x.Length > 4, 0x21, 0xFF, 5); if (r == null) return null; double v = r[3] << 8 | r[4]; if (v < 3000) return null; if (v > 0x100B) return null;   // charging: no level
                return On(H + "Cloud Flight", v <= 3648 ? 4 : v > 3975 ? 100 : Cap((int)Math.Round(0.00000002547505 * Math.Pow(v, 4) - 0.0003900299 * Math.Pow(v, 3) + 2.238321 * v * v - 5706.256 * v + 5452299.0)), false);
            };
            return pick(c => c.Page >= 0xFF00 && c.Out >= 3);
        }
        if (vid == "03F0" && In(pid, "0A93 0A8E 0B93") || vid == "0951" && In(pid, "170B 1713 173F")) { string n = H + (pid == "173F" ? "Cloud Core Wireless" : "Cloud Stinger Core Wireless"); f = (d, s) => Stinger(d, n); return pick(c => c.Page == 0xFF00 && c.Usage == 1 && c.Feat >= 32); }
        return null;
    }
    static Found Stinger(Line d, string n)
    {
        byte[] r = Feature(d, new byte[] { 0xFF, 7, 0, 0xFD, 4, 0, 0, 2, 0x82, 3, 5, 0x29, 0x0F, 0, 0, 3, 0x68, 0x10, 0, 0 }, x => !(x[1] == 1 && x[2] == 0) && !(x[1] == 0x12 && x[2] == 5)); if (r == null) return null; if (r[11] != 1) return Off(n);
        r = Feature(d, new byte[] { 0xFF, 7, 0, 0xFD, 4, 0x0C, 0xF1, 2, 1, 4, 0xF0, 0x0C }, x => x[1] == 0x12 && x[2] == 5); if (r == null || r[9] != 3 && r[9] != 5 && r[9] != 6) return null;
        int[] p = { 100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 0 }, on = { 4130, 4090, 4050, 4000, 3967, 3946, 3930, 3916, 3871, 3831, 3400 }, off = { 4121, 4042, 3954, 3905, 3838, 3785, 3763, 3738, 3700, 3651, 3517 };
        return On(n, r[9] == 6 ? 100 : Curve(r[11] | r[12] << 8, r[9] == 5 ? on : off, p), r[9] != 3);
    }
    static byte[] Feature(Line d, byte[] q, Func<byte[], bool> ok) { if (!d.SetFeature(q)) return null; for (int i = 0; i < 10; i++) { Thread.Sleep(20); byte[] r = d.GetFeature(0xFF); if (r == null || r.Length < 13) return null; if (ok(r)) return r; } return null; }
}

// Logitech speaks one language (HID++) on almost everything, so there is no list of models. The device says itself what it is and how it reports its battery
class Logitech
{
    const byte Me = 0x0D;   // marks our questions, so the answers to G HUB or Options+ aren't mistaken for ours
    readonly Coll a, b; Line s, l; bool lost; byte error;
    public Logitech(Coll shorts, Coll longs) { a = shorts; b = longs; }

    public List<Found> Ask(Source src)
    {
        s = Line.Open(a); l = Line.Open(b); if (s == null && l == null) return null;
        try
        {
            string pid = (b ?? a).Pid, product = Hid.Product((b ?? a).Path) ?? ""; List<Found> found = new List<Found>(); byte[] p; bool direct = false;
            if (pid != "C54F" && product.IndexOf("Receiver", StringComparison.OrdinalIgnoreCase) < 0) { p = Send(0xFF, 0, 0x10 | Me, 400, false, 0, 0, 0x5A); direct = p != null && p.Length > 2 && p[0] >= 2; }
            foreach (byte n in direct ? new byte[] { 0xFF } : pid == "C54F" ? new byte[] { 1 } : new byte[] { 1, 2, 3, 4, 5, 6 })
            {
                error = 0; lost = false; p = Send(n, 0, 0x10 | Me, direct ? 400 : 1000, false, 0, 0, 0x5A); if (p == null && error == 0 && pid == "C534") p = Send(n, 0, 0x10 | Me, 1000, false, 0, 0, 0x5A);
                Found f = null; if (p != null && p.Length > 2 && p[0] >= 2) { f = New(n, pid); if (f == null && direct && !lost) src.Done = true; if (f != null) f.Name = Name(n) ?? (direct && product != "" ? product : "Logitech Device"); } else if (error == 1) { f = Old(n); if (f != null) f.Name = "Logitech Device"; }
                if (f == null) continue; if (!f.Name.StartsWith("Logitech")) f.Name = "Logitech " + f.Name; if (found.Any(x => x.Name == f.Name)) f.Name += " " + (found.Count + 1); found.Add(f);
            }
            return found.Count == 0 ? null : found;
        }
        finally { if (s != null) s.Dispose(); if (l != null) l.Dispose(); }
    }

    byte[] Send(byte n, byte x, byte y, int ms, bool small, params byte[] rest)
    {
        bool big = l != null && !small; if (!big && s == null) return null; byte[] q = new byte[big ? 20 : 7]; q[0] = (byte)(big ? 0x11 : 0x10); q[1] = n; q[2] = x; q[3] = y; Array.Copy(rest, 0, q, 4, rest.Length);
        if (l != null) l.Flush(); if (s != null) s.Flush(); if (!(big ? l : s).Write(q)) { lost = true; return null; } int end = Environment.TickCount + ms;
        while (unchecked(end - Environment.TickCount) > 0) foreach (Line d in new[] { l, s })
        {
            if (d == null) continue; byte[] r;
            while ((r = d.Read(12)) != null)
            {
                if (r.Length < 7 || r[0] != 0x10 && r[0] != 0x11 || r[1] != n) continue; if (r[2] == x && r[3] == y) return r.Skip(4).ToArray();
                if ((r[2] == 0xFF || r[2] == 0x8F) && r[3] == x && r[4] == y) { error = r[5]; return null; }
            }
        }
        lost = true; return null;
    }
    byte[] Call(byte n, byte feature, int fn, params byte[] rest) { return Send(n, feature, (byte)(fn << 4 | Me), 500, false, rest); }
    byte Feature(byte n, int id) { byte[] p = Call(n, 0, 0, (byte)(id >> 8), (byte)id); return p == null ? (byte)0 : p[0]; }

    string Name(byte n)
    {
        byte f = Feature(n, 5); byte[] p = f == 0 ? null : Call(n, f, 0); if (p == null) return null; int len = Math.Min((int)p[0], 60); StringBuilder t = new StringBuilder();
        while (t.Length < len) { p = Call(n, f, 1, (byte)t.Length); if (p == null || p[0] == 0) break; foreach (byte c in p) { if (t.Length >= len || c == 0) break; t.Append((char)c); } }
        return t.Length < 2 ? null : t.ToString();
    }

    Found New(byte n, string pid)
    {
        byte[] p; byte f = Feature(n, 0x1004);
        if (f != 0 && (p = Call(n, f, 1)) != null) { int v = p[0] > 0 && p[0] <= 100 ? p[0] : (p[1] & 8) != 0 ? 100 : (p[1] & 4) != 0 ? 60 : (p[1] & 2) != 0 ? 20 : (p[1] & 1) != 0 ? 5 : -1; return v < 0 ? null : new Found { Level = v, Charging = p[2] >= 1 && p[2] <= 3 }; }
        f = Feature(n, 0x1000);
        if (f != 0 && (p = Call(n, f, 0)) != null) { bool on = p[2] >= 1 && p[2] <= 4; int v = p[0] == 0 && p[2] == 3 ? 100 : p[0]; if (v == 0 || v > 100) { lost = true; return null; } return new Found { Level = v, Charging = on }; }   // some don't know their level while they charge
        f = Feature(n, 0x1001);
        if (f != 0 && (p = Call(n, f, 0)) != null) { int mv = p[0] << 8 | p[1]; if (mv < 2000) { lost = true; return null; } return new Found { Level = Brands.Curve(mv, Cell, CellP), Charging = (p[2] & 0x80) != 0 }; }
        f = Feature(n, 0x1F20);
        if (f != 0) { p = Call(n, f, 0); int mv = p == null ? 0 : p[0] << 8 | p[1]; if (mv < 2000) { lost = true; return null; } return new Found { Level = Headset(pid, mv), Charging = p[2] == 3 }; }
        return null;
    }
    Found Old(byte n)   // older ones: two registers instead of features
    {
        byte[] p = Send(n, 0x81, 0x0D, 500, true); if (p != null && p[0] > 0 && p[0] <= 100) return new Found { Level = p[0], Charging = p[2] >= 0x21 && p[2] <= 0x26 };
        p = Send(n, 0x81, 7, 500, true); return p == null || p[0] == 0 ? null : new Found { Level = new[] { 0, 5, 10, 20, 35, 50, 75, 100 }[Math.Min((int)p[0], 7)], Charging = p[1] >= 0x21 && p[1] <= 0x26 };
    }

    static readonly int[] Cell = { 4186, 4067, 3989, 3922, 3859, 3811, 3778, 3751, 3717, 3671, 3646, 3579, 3500 }, CellP = { 100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 5, 2, 0 }, Six = { 100, 50, 30, 20, 5, 0 }, Fives = Enumerable.Range(0, 21).Select(i => 100 - 5 * i).ToArray();
    static int Headset(string pid, int mv)   // volts to percent, measured for each model
    {
        switch (pid)
        {
            case "0A66": return Brands.Curve(mv, new[] { 4200, 3850, 3790, 3750, 3680, 3330 }, Six);
            case "0AC4": return Brands.Curve(mv, new[] { 4175, 3817, 3766, 3730, 3664, 3310 }, Six);
            case "0A5C": case "0A89": case "0A5B": case "0A87": case "0AFE": return Brands.Curve(mv, new[] { 4100, 3950, 3850, 3750, 3650, 3500, 3300, 3150 }, new[] { 100, 80, 60, 40, 20, 10, 5, 0 });
            case "0AB5": return Brands.Curve(mv, new[] { 4175, 4127, 4086, 4054, 4001, 3968, 3944, 3914, 3875, 3840, 3818, 3800, 3783, 3771, 3759, 3744, 3725, 3695, 3675, 3630, 3341 }, Fives);
            case "0AAA": case "0ABA": return Brands.Curve(mv, new[] { 4102, 4046, 3993, 3950, 3915, 3877, 3838, 3809, 3789, 3772, 3758, 3747, 3736, 3722, 3707, 3687, 3661, 3644, 3548, 3426, 3293 }, Fives);
            case "0AA7": case "0AFB": return Brands.Curve(mv, new[] { 4150, 3830, 3780, 3740, 3670, 3320 }, Six);
            default: return Brands.Curve(mv, new[] { 4100, 3850, 3780, 3730, 3650, 3300 }, Six);
        }
    }
}

// Bluetooth devices that are connected and tell Windows their level
static class Blue
{
    [StructLayout(LayoutKind.Sequential)] struct Info { public int Size; public Guid Class; public int Inst; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct Key { public Guid G; public int N; public Key(string g, int n) { G = new Guid(g); N = n; } }
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevsW(IntPtr g, string e, IntPtr w, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInfo(IntPtr s, int n, ref Info d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstanceIdW(IntPtr s, ref Info d, StringBuilder b, int size, out int need);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDevicePropertyW(IntPtr s, ref Info d, ref Key k, out int type, byte[] b, int size, out int need, int flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    static Key battery = new Key("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2), connected = new Key("83DA6326-97A6-4088-9453-A1923F573B29", 15), name = new Key("B725F130-47EF-101A-A5F1-02608C9EEBAC", 10);
    static byte[] Get(IntPtr s, ref Info d, Key k) { int t, n; byte[] b = new byte[512]; return SetupDiGetDevicePropertyW(s, ref d, ref k, out t, b, b.Length, out n, 0) && n > 0 ? b.Take(n).ToArray() : null; }

    public static List<Found> Ask()
    {
        HashSet<string> here = new HashSet<string>(); List<KeyValuePair<string, Found>> l = new List<KeyValuePair<string, Found>>(); Dictionary<string, string> names = new Dictionary<string, string>();
        foreach (string bus in new[] { "BTHLE", "BTHENUM" })
        {
            IntPtr s = SetupDiGetClassDevsW(IntPtr.Zero, bus, IntPtr.Zero, 6); if (s == new IntPtr(-1)) continue;
            try
            {
                Info d = new Info(); d.Size = Marshal.SizeOf(typeof(Info));
                for (int n = 0; SetupDiEnumDeviceInfo(s, n, ref d); n++)
                {
                    int need; StringBuilder id = new StringBuilder(400); if (!SetupDiGetDeviceInstanceIdW(s, ref d, id, id.Capacity, out need)) continue; Match m = Regex.Match(id.ToString(), @"DEV_([0-9A-F]{12})|&([0-9A-F]{12})_", RegexOptions.IgnoreCase); if (!m.Success) continue;
                    string at = (m.Groups[1].Value + m.Groups[2].Value).ToUpperInvariant(); byte[] x = Get(s, ref d, name); string t = x == null ? "" : Encoding.Unicode.GetString(x).TrimEnd('\0'); if (m.Groups[1].Success) { names[at] = t; x = Get(s, ref d, connected); if (x != null && x[0] != 0) here.Add(at); }
                    x = Get(s, ref d, battery); if (x != null && x[0] <= 100) l.Add(new KeyValuePair<string, Found>(at, new Found { Name = t, Level = x[0] }));
                }
            }
            finally { SetupDiDestroyDeviceInfoList(s); }
        }
        List<Found> r = new List<Found>(); foreach (IGrouping<string, KeyValuePair<string, Found>> g in l.Where(x => here.Contains(x.Key)).GroupBy(x => x.Key)) { Found f = g.First().Value; string t; if (names.TryGetValue(g.Key, out t) && t != "") f.Name = t; if (f.Name != "") r.Add(f); } return r;
    }
}
