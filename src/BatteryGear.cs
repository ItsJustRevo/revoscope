// RevoScope - read-only wireless battery protocols for headsets, keyboards and game controllers.
// Covers Logitech Centurion (PRO X 2, G522, G325, ASTRO A20 X), Logitech G735, ASTRO A50 X / Gen 5 / Gen 4 / Gen 3 / A20,
// Razer wireless headsets (Avnera, BlackShark V2 Pro 2023, Barracuda Pro, BlackShark V2 HyperSpeed, BlackShark V3/V3 Pro),
// Sony (INZONE H9 II, H5, Buds, PULSE 3D, Gold/Platinum), Turtle Beach Stealth 700/600 Gen 3, ROCCAT Syn Max Air,
// wireless keyboards (Keychron Link, NuPhy WH80/Kick75, Akko 2.4 GHz), and controllers (DualSense, DS4, Switch Pro, Xbox XInput).
// Rewritten in C# from BatteryHub (GPL-3.0-or-later), HeadsetControl (GPL-3.0), OpenRazer (GPL-2.0-or-later),
// Solaar (GPL-2.0-or-later) and DS4Windows (GPL-3.0). See THIRD-PARTY-NOTICES.txt.
// Only read-only battery/status queries are sent; never writes configuration or switches Bluetooth report modes.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static class GearBatteries
{
    // Note: "1532" (Razer) is routed selectively from Batteries.cs so Razer mice/keyboards stay there.
    // "046D" (Logitech) is already in Brands.Vids.
    public static readonly string[] Vids = { "9886", "054C", "12BA", "10F5", "1E7D", "057E", "3434", "19F5", "25A7" };

    static readonly string[] RazerAvnera3 = { "0528", "0536" };
    static readonly string[] RazerAvnera5 = { "051C", "051A", "051E" };
    static readonly string[] RazerPa2023 = { "0555", "0A49" };
    static readonly string[] RazerV3 = { "0576", "0577", "0579", "057A", "0A4E", "0A55", "0A51", "0A58", "101B", "101C", "101E" };
    static readonly string[] RazerV3Cable = { "0576", "0579", "0A4E", "0A51", "101C" };

    // Barracuda X 2022 YS-Tech (0550/054E) is intentionally skipped due to firmware mute risk.
    public static bool IsRazerHeadset(string pid)
    {
        return RazerAvnera3.Contains(pid) || RazerAvnera5.Contains(pid) || RazerPa2023.Contains(pid)
            || pid == "053A" || pid == "0565" || RazerV3.Contains(pid);
    }

    static readonly int[] LiIonMv = { 4186, 4067, 3989, 3922, 3859, 3811, 3778, 3751, 3717, 3671, 3646, 3579, 3500 };
    static readonly int[] LiIonPct = { 100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 5, 2, 0 };
    static readonly int[] SynMv = { 4080, 4040, 4000, 3960, 3920, 3900, 3880, 3840, 3820, 3800, 3780, 3760, 3740, 3720, 3700, 3680, 3660, 3640, 3600, 3500 };
    static readonly int[] SynPct = { 100, 97, 92, 86, 78, 74, 70, 66, 63, 60, 53, 45, 34, 26, 20, 15, 11, 7, 3, 0 };

    static readonly Dictionary<string, CachedV3> v3Cache = new Dictionary<string, CachedV3>(StringComparer.OrdinalIgnoreCase);
    class CachedV3 { public int At; public Found Result; }
    const int V3CacheMs = 300000;   // 5 minutes: BlackShark V3 drops its 2.4 GHz link if polled frequently

    static readonly Dictionary<string, int> pulseLast = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, byte[]> centurionIdx = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

    static int hsSeq;
    static int sonyTid;

    public static void Look(List<Coll> all, Action<string, Func<Source, List<Found>>> add)
    {
        foreach (IGrouping<string, Coll> g in all.GroupBy(c => c.Vid + c.Pid))
        {
            List<Coll> l = g.ToList();
            string vid = l[0].Vid, pid = l[0].Pid;
            if (vid == "046D") LogiGearLook(pid, l, add);
            else if (vid == "9886") AstroLegacyLook(pid, l, add);
            else if (vid == "1532") RazerHeadsetLook(pid, l, add);
            else if (vid == "054C") SonyLook(pid, l, add);
            else if (vid == "12BA") PulseLook(vid, pid, l, add);
            else if (vid == "10F5") TurtleBeachLook(pid, l, add);
            else if (vid == "1E7D") RoccatLook(pid, l, add);
            else if (vid == "057E") SwitchProLook(pid, l, add);
            else if (vid == "3434") KeychronLook(pid, l, add);
            else if (vid == "19F5") NuphyLook(pid, l, add);
            else if (vid == "25A7") AkkoLook(pid, l, add);
        }
    }

    static List<Found> One(Found f) { return f == null ? null : new List<Found> { f }; }

    // ---- A. Logitech Centurion headsets (046D: 0AF7, 0B18, 0B21, 0B35), G735 (0AD8), ASTRO A50 X / Gen 5 (0B0B, 0B1C)
    static void LogiGearLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (Brands.In(pid, "0AF7 0B18 0B21 0B35"))
        {
            Coll c = l.FirstOrDefault(x => x.Page == 0xFFA0 && x.Usage == 0x0001 && x.In >= 64 && x.Out >= 64);
            if (c == null) return;
            byte[] pre = pid == "0AF7" ? new byte[] { 0x51 } : new byte[] { 0x50, 0x23 };
            string name = pid == "0AF7" ? "Logitech G PRO X 2 LIGHTSPEED"
                        : pid == "0B18" ? "Logitech G522 LIGHTSPEED"
                        : pid == "0B21" ? "Logitech G325 LIGHTSPEED"
                        : "Logitech ASTRO A20 X";
            bool legacy = pid == "0AF7";
            bool readMv = pid == "0B21";
            add("logi-centurion " + pid, s => One(CenturionAsk(c, pre, name, legacy, readMv)));
        }
        else if (pid == "0AD8")
        {
            Coll c = l.FirstOrDefault(x => x.Page == 0xFF03 && x.Usage == 0x0001 && x.In == 271 && x.Out == 271);
            if (c != null) add("logi-g735 " + pid, s => One(G735Ask(c)));
        }
        else if (pid == "0B0B" || pid == "0B1C")
        {
            Coll c = l.FirstOrDefault(x => x.Page == 0xFF32 && x.Usage == 0x0074 && x.In >= 64 && x.Out >= 64);
            if (c != null)
            {
                string name = pid == "0B0B" ? "ASTRO A50 X" : "ASTRO A50 Gen 5";
                add("astro-x " + pid, s => One(AstroXAsk(c, name)));
            }
        }
    }

    static byte[] CenturionFrame(byte[] pre, byte[] payload)
    {
        byte[] f = new byte[64];
        int h = pre.Length;
        Array.Copy(pre, 0, f, 0, h);
        f[h] = (byte)(payload.Length + 1);
        int n = Math.Min(payload.Length, 62 - h);
        Array.Copy(payload, 0, f, h + 2, n);
        return f;
    }

    static byte[] CenturionPayload(byte[] pre, byte[] r)
    {
        int h = pre.Length;
        if (r == null || r.Length < h + 3) return null;
        for (int i = 0; i < h; i++) if (r[i] != pre[i]) return null;
        int len = r[h];
        if (len <= 1 || len + h >= r.Length) return null;
        byte[] p = new byte[len - 1];
        Array.Copy(r, h + 2, p, 0, p.Length);
        return p;
    }

    static byte[] CenturionDirect(Line d, byte[] pre, byte index, byte[] prms)
    {
        byte[] p = new byte[2 + prms.Length];
        p[0] = index; p[1] = 0x01;
        Array.Copy(prms, 0, p, 2, prms.Length);
        d.Flush();
        if (!d.Write(CenturionFrame(pre, p))) return null;
        int end = Environment.TickCount + 1500;
        for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !d.Dead; )
        {
            byte[] r = d.Read(left);
            if (r == null) break;
            byte[] pl = CenturionPayload(pre, r);
            if (pl != null && pl.Length >= 2 && pl[0] == index)
            {
                byte[] data = new byte[pl.Length - 2];
                Array.Copy(pl, 2, data, 0, data.Length);
                return data;
            }
        }
        return null;
    }

    // status: 0 = ok, 1 = offline, 2 = not supported / failed
    static byte[] CenturionBridged(Line d, byte[] pre, byte bridge, byte index, byte fn, byte[] prms, out int status)
    {
        status = 2;
        int size = 3 + prms.Length;
        byte[] p = new byte[7 + prms.Length];
        p[0] = bridge; p[1] = 0x11; p[2] = (byte)((size >> 8) & 0x0F); p[3] = (byte)size; p[4] = 0x00; p[5] = index; p[6] = (byte)((fn << 4) | 0x01);
        Array.Copy(prms, 0, p, 7, prms.Length);
        d.Flush();
        if (!d.Write(CenturionFrame(pre, p))) return null;
        bool acked = false;
        int end = Environment.TickCount + 1500;
        for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !d.Dead; )
        {
            byte[] r = d.Read(left);
            if (r == null) break;
            byte[] pl = CenturionPayload(pre, r);
            if (pl == null) continue;
            if (pl.Length >= 4 && pl[0] == 0xFF && pl[1] == bridge && pl[2] == 0x11) { status = 1; return null; }
            if (pl.Length < 2 || pl[0] != bridge) continue;
            if (pl[1] == 0x00) { if (pl.Length >= 4 && pl[3] == 0x00) { status = 1; return null; } continue; }
            if ((pl[1] >> 4) != 0x1) continue;
            if ((pl[1] & 0x0F) == 0x01) { acked = true; continue; }
            if ((pl[1] & 0x0F) != 0x00 || pl.Length < 7 || pl[4] != 0x00) continue;
            if (pl[5] == index)
            {
                byte[] data = new byte[pl.Length - 7];
                Array.Copy(pl, 7, data, 0, data.Length);
                status = 0;
                return data;
            }
            if (pl[5] == 0xFF && pl[6] == index) { status = 1; return null; }
        }
        if (acked) status = 1;
        return null;
    }

    static Found CenturionLegacy(Line d, string name)
    {
        byte[] q = { 0x51, 0x08, 0x00, 0x03, 0x1A, 0x00, 0x03, 0x00, 0x04, 0x0A };
        d.Flush();
        if (!d.Write(q)) return null;
        int skips = 0;
        int end = Environment.TickCount + 1500;
        for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !d.Dead; )
        {
            byte[] r = d.Read(left);
            if (r == null) break;
            if (r.Length < 2 || r[0] != 0x51) continue;
            if (r[1] == 0x05 && r.Length >= 7 && r[6] == 0x00) return Brands.Off(name);
            if (r[1] == 0x03 || r[1] == 0x05) { if (++skips >= 4) return null; continue; }
            if (r[1] == 0x0B && r.Length >= 13 && r[8] == 0x04 && r[10] <= 100)
                return Brands.On(name, r[10], r[12] == 0x02);
        }
        return null;
    }

    static Found CenturionAsk(Coll c, byte[] pre, string name, bool legacy, bool readMv)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            byte[] idx;
            if (!centurionIdx.TryGetValue(c.Path, out idx)) centurionIdx[c.Path] = idx = new byte[2];
            if (idx[0] == 0)
            {
                byte[] b = CenturionDirect(d, pre, 0x00, new byte[] { 0x00, 0x03 });
                if (b == null || b.Length == 0 || b[0] == 0) return null;
                idx[0] = b[0];
            }
            int st;
            if (idx[1] == 0)
            {
                byte[] f = CenturionBridged(d, pre, idx[0], 0x00, 0, new byte[] { 0x01, 0x04 }, out st);
                if (st == 1) return Brands.Off(name);
                if (st != 0 || f == null || f.Length == 0 || f[0] == 0)
                    return legacy ? CenturionLegacy(d, name) : null;
                idx[1] = f[0];
            }
            byte[] data = CenturionBridged(d, pre, idx[0], idx[1], 0, new byte[0], out st);
            if (st != 0)
            {
                idx[1] = 0;
                return st == 1 ? Brands.Off(name) : null;
            }
            if (data == null || data.Length == 0 || data[0] > 100) return null;
            int pct = data[0];
            int state = data.Length > 2 ? data[2] : 0;
            bool charging = state == 1 || state == 2;
            bool full = state == 3;
            if (readMv && !charging && !full)
            {
                int vst;
                byte[] vdata = CenturionBridged(d, pre, idx[0], idx[1], 1, new byte[0], out vst);
                if (vst == 0 && vdata != null && vdata.Length >= 2)
                {
                    int mv = (vdata[0] << 8) | vdata[1];
                    if (mv >= 2500 && mv <= 4500) pct = Brands.Curve(mv, LiIonMv, LiIonPct);
                }
            }
            return Brands.On(name, full ? 100 : pct, charging);
        }
    }

    // ---- B. Logitech G735 (046D:0AD8)
    static readonly byte[] G735Header = { 0xF2, 0x01, 0x05, 0x1E, 0xFA, 0x82, 0x40, 0xCE, 0x00, 0x00, 0x00, 0x20, 0x00, 0x00, 0x00, 0x00 };

    static int G735Call(Line d, int end, byte idx, byte fn, byte[] prms, out byte[] data)
    {
        data = null;
        byte fnsw = (byte)((fn << 4) | 0x0B);
        byte[] req = new byte[18 + prms.Length];
        Array.Copy(G735Header, 0, req, 0, 16);
        req[16] = idx; req[17] = fnsw;
        Array.Copy(prms, 0, req, 18, prms.Length);
        d.Flush();
        if (!d.Write(req)) return -1;
        for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !d.Dead; )
        {
            byte[] r = d.Read(left);
            if (r == null) return -1;
            if (r.Length < 20 || r[0] != 0xF2 || r[1] != 0x00) continue;
            if (r[16] == idx && r[17] == fnsw)
            {
                data = new byte[r.Length - 18];
                Array.Copy(r, 18, data, 0, data.Length);
                return 1;
            }
            if (r[16] == 0xFF && r[17] == idx && r[18] == fnsw) return 0;
        }
        return -1;
    }

    static Found G735Ask(Coll c)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            int end = Environment.TickCount + 1000;
            byte[] p;
            if (G735Call(d, end, 0x00, 0, new byte[] { 0x01, 0x04 }, out p) != 1 || p == null || p.Length == 0 || p[0] == 0)
                return null;
            if (G735Call(d, end, p[0], 0, new byte[0], out p) != 1 || p == null || p.Length == 0 || p[0] > 100)
                return null;
            bool? charging = p.Length > 2 ? (bool?)(p[2] == 1 || p[2] == 2) : null;
            return Brands.On("Logitech G735", p[0], charging);
        }
    }

    // ---- C. ASTRO A50 X / Gen 5 (046D:0B0B/0B1C) and Legacy A50 Gen 4 / Gen 3 / A20 (9886)
    public static Found ParseAstroX(string name, byte[] r)
    {
        if (r == null || r.Length < 9 || r[0] != 0x02 || r[1] != 0x0C || r[2] < 6 || r[3] != 0 || r[4] != 0x06) return null;
        if ((r[5] != 0 && r[5] != 0x0C) || r[6] > 100) return null;
        return Brands.On(name, r[6], r[8] != 0);
    }

    static Found AstroXAsk(Coll c, string name)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            byte[] r = d.Ask(800, x => ParseAstroX(name, x) != null, 0x02, 0x0C, 0x03, 0x00, 0x06, 0x0C);
            return r == null ? null : ParseAstroX(name, r);
        }
    }

    static void AstroLegacyLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        string name = null;
        if (Brands.In(pid, "002C 002D 002A")) name = "ASTRO A50 Gen 4";
        else if (Brands.In(pid, "0015 0014 0018 001D 0026")) name = "ASTRO A50 Gen 3";
        else if (Brands.In(pid, "0037 0038 0039 0043 0044 0045")) name = "ASTRO A20 Wireless";
        if (name == null) return;
        Coll c = l.FirstOrDefault(x => (x.Page == 0xFF32 || x.Page == 0xFF31) && x.Usage == 0x0074 && x.In >= 64 && x.Out >= 64);
        if (c != null) add("astro " + pid, s => One(AstroLegacyAsk(c, name)));
    }

    static byte[] AstroLegacyQuery(Line d, bool unnumbered, byte cmd, byte[] extra, out int status)
    {
        status = -1;
        List<byte> frame = new List<byte>();
        if (unnumbered) frame.Add(0x00);
        frame.Add(0x02); frame.Add(cmd);
        if (extra != null && extra.Length > 0) { frame.Add((byte)extra.Length); frame.AddRange(extra); }
        d.Flush();
        if (!d.Write(frame.ToArray())) return null;
        int end = Environment.TickCount + 500;
        for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !d.Dead; )
        {
            byte[] r = d.Read(left);
            if (r == null || r.Length < 4) break;
            if (r[0] != 0x02) continue;
            status = r[1];
            if (r[1] == 0x01) return null;
            if (r[1] == 0x02) return r;
        }
        return null;
    }

    static Found AstroLegacyAsk(Coll c, string name)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            bool unnumbered = false;
            int st;
            byte[] r = AstroLegacyQuery(d, false, 0x54, null, out st);
            if (r == null && st == -1) { unnumbered = true; r = AstroLegacyQuery(d, true, 0x54, null, out st); }
            if (r == null || r.Length < 4) return null;
            if ((r[3] & 0x03) == 0) return Brands.Off(name);

            r = AstroLegacyQuery(d, unnumbered, 0x7C, null, out st);
            if (r != null && r.Length >= 4)
            {
                int pct = r[3] & 0x7F;
                if (pct <= 100) return Brands.On(name, pct, (r[3] & 0x80) != 0);
            }
            if (st == 0x01)
            {
                // A50 Gen 3 fallback: current UI read, field 04 group
                r = AstroLegacyQuery(d, unnumbered, 0x72, new byte[] { 0x01 }, out st);
                if (r != null && r.Length >= 18 && r[15] == 0x02 && r[16] == 0x04)
                {
                    int val = r[17];
                    int pct = val & 0x7F;
                    if (pct <= 100) return Brands.On(name, pct, (val & 0x80) != 0);
                }
            }
            return null;
        }
    }

    // ---- D. Razer wireless headsets (1532, routed from Batteries.cs)
    static void RazerHeadsetLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (RazerAvnera3.Contains(pid) || RazerAvnera5.Contains(pid))
        {
            int iface = RazerAvnera5.Contains(pid) ? 5 : 3;
            bool nari = RazerAvnera5.Contains(pid);
            string name = pid == "0528" ? "Razer BlackShark V2 Pro (2020)"
                        : pid == "0536" ? "Razer Barracuda X (2021)"
                        : pid == "051C" ? "Razer Nari"
                        : pid == "051A" ? "Razer Nari Ultimate"
                        : "Razer Nari Essential";
            Coll c = l.FirstOrDefault(x => x.Face == iface && x.Page == 0xFF00 && x.Usage == 0x0001 && x.Feat == 64);
            if (c != null) add("razer-avnera " + pid, s => One(RazerAvneraAsk(c, name, nari)));
        }
        else if (RazerPa2023.Contains(pid))
        {
            string name = pid == "0A49" ? "Razer BlackShark V2 Pro (Xbox)" : "Razer BlackShark V2 Pro (2023)";
            Coll c = l.FirstOrDefault(x => x.Page == 0xFF00 && x.Out >= 64 && x.In >= 16);
            if (c != null) add("razer-pa " + pid, s => One(RazerPaAsk(c, name)));
        }
        else if (pid == "053A")
        {
            Coll c = l.FirstOrDefault(x => x.Page == 0xFF00 && x.Out >= 64 && x.In >= 17);
            if (c != null) add("razer-barracuda-pro " + pid, s => One(BarracudaProAsk(c)));
        }
        else if (pid == "0565")
        {
            Coll c = l.FirstOrDefault(x => x.Page == 0xFF14 && x.Out >= 64 && x.In >= 15)
                  ?? l.FirstOrDefault(x => x.Page == 0xFF00 && x.Out >= 64 && x.In >= 15);
            if (c != null) add("razer-bsv2hs " + pid, s => One(BlackSharkV2HsAsk(c)));
        }
        else if (RazerV3.Contains(pid))
        {
            string name = pid == "0A4E" || pid == "0A55" ? "Razer BlackShark V3 Pro for Xbox"
                        : pid == "101B" || pid == "101C" ? "Razer BlackShark V3 Pro for PlayStation"
                        : pid == "0A51" || pid == "0A58" ? "Razer BlackShark V3 for Xbox"
                        : pid == "101E" ? "Razer BlackShark V3 for PlayStation"
                        : (pid == "0576" || pid == "0577") ? "Razer BlackShark V3 Pro" : "Razer BlackShark V3";
            bool cable = RazerV3Cable.Contains(pid);
            Coll c = l.FirstOrDefault(x => x.Face == 5 && x.Out >= 64 && x.In >= 15);
            if (c != null) add("razer-bsv3 " + pid, s => One(BlackSharkV3Ask(c, pid, name, cable)));
        }
    }

    static bool StartsWith(byte[] a, byte[] prefix)
    {
        if (a == null || a.Length < prefix.Length) return false;
        for (int i = 0; i < prefix.Length; i++) if (a[i] != prefix[i]) return false;
        return true;
    }

    static Found RazerAvneraAsk(Coll c, string name, bool nari)
    {
        byte[] freshHead = { 0xFF, 0x0F, 0x05, 0xFE, 0x12, 0x04, 0x1F, 0x08, 0x05 };
        byte[] staleHead = { 0xFF, 0x01, 0x00, 0xFE, 0x12, 0x04, 0x1F, 0x08, 0x05 };
        using (Line d = Line.OpenFeature(c))
        {
            if (d == null) return null;
            if (!d.SetFeature(new byte[] { 0xFF, 0x0A, 0x00, 0xFD, 0x04, 0x12, 0xF1, 0x02, 0x05 })) return null;
            for (int read = 0; read < 5; read++)
            {
                Thread.Sleep(100);
                byte[] r = d.GetFeature(0xFF);
                if (r == null || r.Length < 15) continue;
                bool fresh = StartsWith(r, freshHead);
                bool offline = read == 4 && StartsWith(r, staleHead);
                if (!fresh && !offline) continue;
                int mv = fresh ? ((r[12] << 8) | r[13]) : 0;
                if (mv == 0) return Brands.Off(name);
                bool charging = r[11] == 0x09 || (nari && r[9] == 0x05);
                bool full = r[11] == 0x06 || (nari && r[9] == 0x06);
                int pct;
                if (full) pct = 100;
                else if (!charging && r[14] <= 100) pct = r[14];
                else if (mv >= 3000) pct = Brands.Curve(mv, LiIonMv, LiIonPct);
                else return null;
                return Brands.On(name, pct, charging);
            }
            return null;
        }
    }

    static byte[] PaFrame(byte totalLen, byte innerLen, byte type, byte cmd, byte flag)
    {
        byte[] b = new byte[64];
        b[0] = 0x02; b[1] = 0x80; b[2] = totalLen; b[5] = (byte)'P'; b[6] = (byte)'A';
        b[7] = innerLen; b[9] = type; b[10] = cmd; b[11] = flag;
        return b;
    }

    static int PaQuery(Line d, byte cmd)
    {
        d.Flush();
        d.Write(PaFrame(0x07, 0x0E, 0x02, 0xE1, 1));
        Thread.Sleep(35);
        int val = -1;
        for (int attempt = 0; attempt < 3 && val < 0; attempt++)
        {
            d.Write(PaFrame(0x07, 0x0E, 0x02, 0xE1, 1));
            Thread.Sleep(35);
            if (!d.Write(PaFrame(0x08, 0x08, 0x03, cmd, 0))) break;
            byte[] r = d.Wait(150, x => x.Length >= 16 && x[0] == 0x02 && x[12] == cmd && x[13] == 0x01 && x[14] >= 1);
            if (r != null) val = r[15];
        }
        d.Write(PaFrame(0x07, 0x0E, 0x02, 0xE1, 0));
        Thread.Sleep(35);
        return val;
    }

    static Found RazerPaAsk(Coll c, string name)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            int level = PaQuery(d, 0x21);
            if (level < 0 || level > 100) return null;
            int charging = PaQuery(d, 0x2A);
            return Brands.On(name, level, charging >= 0 ? (bool?)(charging > 0) : null);
        }
    }

    static void BarracudaDrain(Line d)
    {
        for (int i = 0; i < 8; i++) if (d.Read(20) == null) break;
    }

    static int BarracudaQuery(Line d, byte cmd)
    {
        byte[] q = { 0x01, 0x80, 0x08, 0x50, 0x41, 0x08, 0x08, 0x03, cmd };
        for (int attempt = 0; attempt < 4; attempt++)
        {
            BarracudaDrain(d);
            if (!d.Write(q)) return -1;
            for (int i = 0; i < 6; i++)
            {
                byte[] r = d.Read(150);
                if (r == null) break;
                if (r.Length >= 17 && r[13] == cmd && (r[14] == 1 || r[14] == 2) && r[15] > 0 && r[15] <= 32)
                    return r[16];
            }
        }
        return -1;
    }

    static Found BarracudaProAsk(Coll c)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            bool remote = false;
            byte[] on = { 0x01, 0x80, 0x07, 0x50, 0x41, 0x0E, 0x08, 0x02, 0xE1, 1 };
            byte[] off = { 0x01, 0x80, 0x07, 0x50, 0x41, 0x0E, 0x08, 0x02, 0xE1, 0 };
            for (int attempt = 0; attempt < 3 && !remote; attempt++)
            {
                BarracudaDrain(d);
                remote = d.Write(on);
                if (!remote) Thread.Sleep(150 * (attempt + 1));
            }
            if (!remote) return null;
            try
            {
                Thread.Sleep(50);
                int level = BarracudaQuery(d, 0x21);
                if (level < 0 || level > 100) return Brands.Off("Razer Barracuda Pro");
                int charging = BarracudaQuery(d, 0x2A);
                return Brands.On("Razer Barracuda Pro", level, charging >= 0 ? (bool?)(charging > 0) : null);
            }
            finally { BarracudaDrain(d); d.Write(off); }
        }
    }

    static byte[] HsFrame(byte cmd, byte seq, byte dir)
    {
        byte[] b = new byte[64];
        b[0] = 0x02; b[2] = seq; b[6] = 0x04; b[9] = dir; b[10] = cmd;
        byte crc = 0; for (int i = 0; i < 62; i++) crc ^= b[i]; b[62] = crc;
        return b;
    }

    static Found BlackSharkV2HsAsk(Coll c)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            byte seq1 = (byte)(0x60 | ((Interlocked.Increment(ref hsSeq)) & 0x1F));
            d.Flush();
            if (!d.Write(HsFrame(0x21, seq1, 0x80))) return null;
            byte[] r = d.Wait(650, x => x.Length >= 15 && x[0] == 0x02 && (x[2] & 0xE0) == 0x60 && x[10] == 0x21);
            if (r == null || r[13] > 100) return null;
            int level = r[13];
            bool charging = r[14] != 0;
            byte seq2 = (byte)(0x60 | ((Interlocked.Increment(ref hsSeq)) & 0x1F));
            if (d.Write(HsFrame(0x2A, seq2, 0x80)))
            {
                byte[] cr = d.Wait(400, x => x.Length >= 15 && x[0] == 0x02 && (x[2] & 0xE0) == 0x60 && x[10] == 0x2A);
                if (cr != null && cr[13] == 1) charging = true;
            }
            return Brands.On("Razer BlackShark V2 HyperSpeed", level, charging);
        }
    }

    static byte[] V3Frame(byte dir, byte cls)
    {
        byte[] b = new byte[64];
        b[0] = 0x02; b[2] = 0x60; b[6] = 0x04; b[9] = dir; b[10] = cls;
        byte crc = 0; for (int i = 0; i < 62; i++) crc ^= b[i]; b[62] = crc;
        return b;
    }

    static Found BlackSharkV3Ask(Coll c, string pid, string name, bool cable)
    {
        CachedV3 cached;
        if (v3Cache.TryGetValue(pid, out cached) && unchecked(Environment.TickCount - cached.At) < V3CacheMs)
            return cached.Result;
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            d.Write(V3Frame(0x00, 0x02));
            d.Write(V3Frame(0x00, 0x2A));
            d.Write(V3Frame(0x80, 0x2A));
            Thread.Sleep(250);
            d.Flush();
            byte[] r = d.Ask(600, x => x.Length >= 15 && x[0] == 0x02 && x[2] == 0x60 && x[10] == 0x21, V3Frame(0x80, 0x21));
            Found res;
            if (r == null || r[13] > 100) res = Brands.Off(name);
            else
            {
                bool charging = r[14] != 0 || cable;
                byte[] cr = d.Ask(600, x => x.Length >= 15 && x[0] == 0x02 && x[2] == 0x60 && x[10] == 0x2A, V3Frame(0x80, 0x2A));
                if (cr != null && cr[13] == 1) charging = true;
                res = Brands.On(name, r[13], charging);
            }
            v3Cache[pid] = new CachedV3 { At = Environment.TickCount, Result = res };
            return res;
        }
    }

    // ---- E. Sony INZONE headsets / earbuds, PULSE 3D, Gold/Platinum, DualSense & DualShock 4
    static void SonyLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (pid == "0FA8" || pid == "0EBF" || pid == "0EC2")
        {
            Coll c = l.FirstOrDefault(x => x.Page == 0xFF04 && x.Out >= 64 && x.In >= 16);
            if (c == null) return;
            string name = pid == "0FA8" ? "Sony INZONE H9 II" : pid == "0EBF" ? "Sony INZONE H5" : "Sony INZONE Buds";
            bool buds = pid == "0EC2";
            add("sony-inzone " + pid, s => One(InzoneAsk(c, name, buds)));
        }
        else if (pid == "0D5E")
        {
            PulseLook("054C", pid, l, add);
        }
        else if (Brands.In(pid, "0CE6 0DF2 05C4 09CC 0BA0"))
        {
            Coll c = l.FirstOrDefault(x => x.Page == 0x0001 && x.Usage == 0x0005);
            if (c != null) add("playstation " + pid, s => One(PlayStationAsk(c, pid)));
        }
    }

    public static byte[] SonyBatteryPacket(ushort tid)
    {
        byte[] p = { 0x01, 0x00, 0xFC, 8, 0x96, 0xC3, 0x41, 0x04, 0x01, (byte)tid, (byte)(tid >> 8), 0 };
        int sum = 0; for (int i = 4; i < p.Length - 1; i++) sum += p[i];
        p[p.Length - 1] = (byte)sum;
        return p;
    }

    public static byte[] ParseSonyInzoneEvent(byte[] r, ushort tid)
    {
        if (r == null || r.Length < 14 || r[0] != 0x02) return null;
        int len = r[1];
        if (len < 12 || r.Length < 2 + len) return null;
        int o = 2;
        if (r[o] != 0x04 || r[o + 1] != 0xFF || r[o + 3] != 0x00 || r[o + 4] != 0x96 || r[o + 5] != 0xC3) return null;
        if ((r[o + 6] >> 4) != 0x1 || r[o + 7] != 0x04 || r[o + 8] != 0x10) return null;
        ushort rtid = (ushort)(r[o + 9] | (r[o + 10] << 8));
        if (rtid != tid) return null;
        int sum = 0; for (int i = o + 3; i < o + len - 1; i++) sum += r[i];
        if ((byte)sum != r[o + len - 1]) return null;
        int plen = len - 12;
        if (plen < 2) return null;
        byte[] payload = new byte[plen];
        Array.Copy(r, o + 11, payload, 0, plen);
        return payload;
    }

    static Found InzoneAsk(Coll c, string name, bool buds)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            ushort tid = (ushort)((Interlocked.Increment(ref sonyTid)) & 0xFFFF);
            byte[] pkt = SonyBatteryPacket(tid);
            byte[] frame = new byte[64];
            frame[0] = 0x02; frame[1] = (byte)pkt.Length;
            Array.Copy(pkt, 0, frame, 2, pkt.Length);
            d.Flush();
            if (!d.Write(frame)) return null;
            byte[] payload = null;
            int end = Environment.TickCount + 1200;
            for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !d.Dead; )
            {
                byte[] r = d.Read(left);
                if (r == null) break;
                payload = ParseSonyInzoneEvent(r, tid);
                if (payload != null) break;
            }
            if (payload == null) return null;
            if (buds)
            {
                if (payload.Length < 6) return null;
                int leftPct = payload[1] <= 100 ? payload[1] : -1;
                int rightPct = payload[3] <= 100 ? payload[3] : -1;
                int low = leftPct < 0 || rightPct < 0 ? Math.Max(leftPct, rightPct) : Math.Min(leftPct, rightPct);
                return low < 0 ? Brands.Off(name) : Brands.On(name, low, null);
            }
            if (payload[1] == 0xFF || payload[1] > 100) return Brands.Off(name);
            return Brands.On(name, payload[1], payload[0] != 0);
        }
    }

    static void PulseLook(string vid, string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        string name = pid == "0D5E" ? "Sony PULSE 3D" : pid == "0035" ? "Sony Gold Wireless" : pid == "0050" ? "Sony Platinum Wireless" : null;
        if (name == null) return;
        Coll c = l.FirstOrDefault(x => x.Page == 0xFF01 && x.Usage == 0x0020 && x.In >= 8);
        if (c != null) add("sony-pulse " + vid + pid, s => One(PulseAsk(c, vid + pid, name)));
    }

    static Found PulseAsk(Coll c, string key, string name)
    {
        using (Line d = Line.OpenRead(c))
        {
            if (d == null) return null;
            byte[] r = d.GetInputReport(0xB0);
            if (r == null || r.Length < 8 || r[0] != 0xB0) return null;
            if ((r[4] & 0x08) == 0) return Brands.Off(name);
            bool charging = r[3] == 0x80;
            if (r[3] <= 100) { pulseLast[key] = r[3]; return Brands.On(name, r[3], false); }
            int last;
            if (charging && pulseLast.TryGetValue(key, out last)) return Brands.On(name, last, true);
            return null;
        }
    }

    // ---- F. Turtle Beach Stealth 700 / 600 Gen 3 (10F5) & ROCCAT Syn Max Air (1E7D:3A3F)
    static void TurtleBeachLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        bool gen700 = Brands.In(pid, "2251 2262 2267 226B 2253");
        bool gen600 = Brands.In(pid, "2232 223C 2235 2238 2242 224C 224E");
        if (!gen700 && !gen600) return;
        Coll c = l.FirstOrDefault(x => x.Face == 3 && x.Page == 0xFF13 && x.Usage == 0x0001 && x.Out >= 62 && x.In >= 62);
        if (c == null) return;
        string name = gen700 ? "Turtle Beach Stealth 700 Gen 3" : "Turtle Beach Stealth 600 Gen 3";
        add("turtlebeach " + pid, s => One(TurtleBeachAsk(c, name, gen600)));
    }

    static bool SendRace(Line d, byte[] race)
    {
        byte[] buf = new byte[62];
        buf[0] = 0x06; buf[1] = (byte)race.Length; buf[2] = 0;
        Array.Copy(race, 0, buf, 3, Math.Min(race.Length, 59));
        return d.Write(buf);
    }

    static Found TurtleBeachAsk(Coll c, string name, bool gen600)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            for (int i = 0; i < 5; i++) d.GetInputReport(0x07);
            if (gen600)
            {
                byte[] req = { 0x05, 0x5A, 0x12, 0x00, 0x02, 0x99, 0x48, 0x01, 0x00, 0x01, 1, 2, 3, 4, 5, 6, 7, 8, 0xB3, (byte)'G', (byte)'S', (byte)'I' };
                if (!SendRace(d, req)) return null;
            }
            else
            {
                if (!SendRace(d, new byte[] { 0x05, 0x5A, 0x02, 0x00, 0x42, 0x99 })) return null;
                Thread.Sleep(300);
                for (int i = 0; i < 5; i++) d.GetInputReport(0x07);
                if (!SendRace(d, new byte[] { 0x05, 0x5A, 0x0A, 0x00, 0x02, 0x99, 0x40, 0x01, 0x00, 0x01, 0xB3, (byte)'G', (byte)'S', (byte)'I' })) return null;
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 25; i++)
            {
                Thread.Sleep(35);
                byte[] r = d.GetInputReport(0x07);
                if (r == null || r.Length < 4 || r[0] != 0x07) continue;
                int len = Math.Min((int)r[1], r.Length - 3);
                if (len <= 0) continue;
                sb.Append(Encoding.ASCII.GetString(r, 3, len));
                string txt = sb.ToString();
                if (txt.Contains("\"GSI\""))
                {
                    Match m = Regex.Match(txt, "\"240\":\"(\\d{1,3})\"");
                    if (m.Success)
                    {
                        int pct;
                        if (int.TryParse(m.Groups[1].Value, out pct) && pct >= 0 && pct <= 100)
                        {
                            bool? charging = null;
                            if (gen600)
                            {
                                Match mc = Regex.Match(txt, "\"250\":\"(\\d)\"");
                                if (mc.Success) charging = mc.Groups[1].Value == "1";
                            }
                            return Brands.On(name, pct, charging);
                        }
                    }
                }
            }
            return null;
        }
    }

    static void RoccatLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (pid != "3A3F") return;
        Coll c = l.FirstOrDefault(x => x.Page == 0xFF00 && x.Usage == 0x0001 && x.In >= 64 && x.Out >= 64);
        if (c != null) add("roccat " + pid, s => One(RoccatSynAsk(c)));
    }

    public static Found ParseRoccatSyn(byte[] r)
    {
        if (r == null || r.Length < 10 || r[0] != 0x8A || r[1] != 0x83 || r[2] != 0x06) return null;
        int mv = r[6] | (r[7] << 8);
        bool charging = r.Length > 10 && r[10] == 0x01;
        if (mv <= 0) return null;
        return Brands.On("ROCCAT Syn Max Air", charging && mv >= 4180 ? 100 : Brands.Curve(mv, SynMv, SynPct), charging);
    }

    static Found RoccatSynAsk(Coll c)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            byte[] r = d.Ask(1500, x => x.Length >= 10 && x[0] == 0x8A, 0x00, 0x8A, 0x07, 0x06, 0x01);
            return r == null ? null : ParseRoccatSyn(r);
        }
    }

    // ---- G. Wireless keyboards: Keychron (3434), NuPhy (19F5), Akko (25A7)
    static void KeychronLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        Coll raw = l.FirstOrDefault(x => x.Page == 0xFF60 && x.Usage == 0x0061 && (x.Out == 33 || x.Out == 32));
        if (raw != null)
        {
            bool ultra = pid == "D028" || pid == "1260" || pid == "D026";
            add("keychron-link " + pid, s => One(KeychronLinkAsk(raw, pid, ultra)));
        }
        Coll mouse = l.FirstOrDefault(x => x.Page >= 0xFF00 && x.Out == 65 && x.In == 65);
        if (mouse != null && raw == null)
        {
            add("keychron-mouse " + pid, s => One(KeychronMouseAsk(mouse, pid)));
        }
    }

    static byte[] RawQuery(Line d, byte[] cmd, int ms)
    {
        byte[] frame = new byte[33];
        frame[0] = 0x00;
        Array.Copy(cmd, 0, frame, 1, Math.Min(cmd.Length, 32));
        return d.Ask(ms, x => x.Length >= cmd.Length && StartsWith(x, cmd), frame);
    }

    static Found KeychronLinkAsk(Coll c, string pid, bool ultra)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            byte[] r = RawQuery(d, new byte[] { 0xB2 }, 300);
            if (r != null && r.Length >= 7)
            {
                bool anyConnected = false;
                if (r.Length >= 17 && (pid == "D026" || pid == "D028"))
                {
                    int[] offs = { 2, 7, 12 };
                    foreach (int off in offs)
                        if (r[off + 4] == 1) anyConnected = true;
                }
                else
                {
                    int slots = Math.Min((int)r[1], 5);
                    for (int i = 0; i < slots && 2 + 5 * i + 4 < r.Length; i++)
                    {
                        int o = 2 + 5 * i;
                        if ((r[o] | (r[o + 1] << 8)) == 0x3434 && r[o + 4] != 0) { anyConnected = true; break; }
                    }
                }
                if (!anyConnected) return Brands.Off("Keychron Wireless Keyboard");
            }
            if (ultra)
            {
                byte[] u = RawQuery(d, new byte[] { 0xA7, 0x31 }, 400);
                if (u != null && u.Length >= 4 && u[2] >= 1 && u[2] <= 100 && u[3] <= 1)
                    return Brands.On(pid == "D026" ? "Keychron Nape Pro" : "Keychron Ultra Keyboard", u[2], u[3] != 0);
            }
            byte[] q = RawQuery(d, new byte[] { 0xA4 }, 400) ?? RawQuery(d, new byte[] { 0xA4 }, 400);
            if (q != null && q.Length >= 5 && q[1] <= 100)
                return Brands.On("Keychron Wireless Keyboard", q[1], q[4] == 1);
            return null;
        }
    }

    static byte[] KeychronMouseFrame(byte cmd, byte sub)
    {
        byte[] p = new byte[64];
        p[0] = cmd; p[2] = 0x81; p[3] = sub;
        int sum = 0; for (int i = 0; i < 63; i++) sum += p[i];
        p[63] = (byte)(0xA1 - sum);
        byte[] req = new byte[65];
        req[0] = 0x00;
        Array.Copy(p, 0, req, 1, 64);
        return req;
    }

    static Found KeychronMouseAsk(Coll c, string pid)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            byte[] r = d.Ask(600, x => x.Length >= 13 && (x[0] == 0x01 || x[0] == 0x41) && x[3] == 0x01, KeychronMouseFrame(0x41, 0x01));
            if (r == null) r = d.Ask(600, x => x.Length >= 13 && x[0] == 0x01 && x[3] == 0x01, KeychronMouseFrame(0x01, 0x01));
            if (r == null) return null;
            if (r[0] == 0x01 && r[6] == 0x34 && r[7] == 0x34 && r[11] <= 100)
                return Brands.On("Keychron Wireless Mouse", r[11], r[10] == 1);
            if (r[0] == 0x41 && r[11] <= 100)
                return Brands.On("Keychron Wireless Mouse", r[11], r[10] == 1);
            return null;
        }
    }

    static void NuphyLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (!Brands.In(pid, "A011 8F01 2620")) return;
        Coll c = l.FirstOrDefault(x => x.Page == 0x0001 && x.Usage == 0x0000 && x.In == 65 && x.Out == 65);
        if (c == null) return;
        bool dongle = pid == "8F01";
        string name = pid == "2620" ? "NuPhy Kick75 IO" : "NuPhy WH80";
        add("nuphy " + pid, s => One(NuphyAsk(c, name, dongle)));
    }

    public static Found ParseNuphy(string name, byte[] r, bool dongle)
    {
        if (r == null || r.Length < 64 || r[0] != 0xAA || r[1] != 0x05 || r[2] != 0x00) return null;
        int sum = 0; for (int i = 4; i < 64; i++) sum += r[i];
        if ((sum & 0xFF) != r[3]) return null;
        if (dongle)
        {
            if (r[4] != 0x36 || r[5] != 0x40 || r[6] != 0 || r[7] != 0 || r[40] > 100) return null;
            return Brands.On(name, r[40], null);
        }
        if (r[4] != 0x01 || r[5] != 0x20 || r[6] != 0 || r[7] != 0) return null;
        int pct = r[8] & 0x7F;
        if (pct > 100) return null;
        return Brands.On(name, pct, (r[8] & 0x80) != 0);
    }

    static Found NuphyAsk(Coll c, string name, bool dongle)
    {
        using (Line d = Line.Open(c))
        {
            if (d == null) return null;
            byte[] q = dongle
                ? new byte[] { 0x00, 0x55, 0x05, 0x00, 0x76, 0x36, 0x40, 0x00, 0x00 }
                : new byte[] { 0x00, 0x55, 0x05, 0x00, 0x21, 0x01, 0x20, 0x00, 0x00 };
            byte[] r = d.Ask(400, x => ParseNuphy(name, x, dongle) != null, q);
            return r == null ? null : ParseNuphy(name, r, dongle);
        }
    }

    static void AkkoLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (pid != "2420") return;
        Coll c = l.FirstOrDefault(x => x.Face == 0 && x.Page == 0x0001 && x.Usage == 0x0006 && x.Feat == 65);
        if (c != null) add("akko " + pid, s => One(AkkoAsk(c)));
    }

    static byte[] AkkoExchange(Line d, byte[] payload)
    {
        byte[] req = new byte[65];
        Array.Copy(payload, 0, req, 1, Math.Min(payload.Length, 64));
        if (!d.SetFeature(req)) return null;
        for (int i = 0; i < 4; i++)
        {
            Thread.Sleep(20);
            byte[] r = d.GetFeature(0x00);
            if (r == null || r.Length < 65) return null;
            byte[] rep = new byte[64];
            Array.Copy(r, 1, rep, 0, 64);
            bool any = false, same = true;
            for (int j = 0; j < 64; j++) { if (rep[j] != 0) any = true; if (j < payload.Length && rep[j] != payload[j]) same = false; }
            if (any && !same) return rep;
        }
        return null;
    }

    static Found AkkoAsk(Coll c)
    {
        using (Line d = Line.OpenFeature(c))
        {
            if (d == null) return null;
            byte[] r = AkkoExchange(d, new byte[] { 0x83, 0, 0, 0, 0, 0, 0, 0x7C });
            if (r != null && r[1] >= 1 && r[1] <= 100 && r[3] == 0x01 && r[4] == 0x00 && r[5] == 0x01)
                return Brands.On("Akko Wireless Keyboard", r[1], r[2] != 0);
            byte[] lk = AkkoExchange(d, new byte[] { 0xFD });
            if (lk != null && lk[0] == 0xAA && lk[1] == 0x55)
            {
                byte[] b = AkkoExchange(d, new byte[] { 0xFB });
                if (b != null && b[0] <= 1 && b[2] <= 1 && b[3] <= 1 && b[1] >= 1 && b[1] <= 100)
                    return Brands.On("Akko Wireless Keyboard", b[1], null);
            }
            return null;
        }
    }

    // ---- H. Game controllers: PlayStation DualSense / DS4 (passive read-only), Nintendo Switch Pro, Xbox XInput
    // IMPORTANT: Never writes or sends feature report 0x05 over Bluetooth, so older games/browsers keep working.
    public static Found ParsePlayStation(string pid, bool bt, byte[] r)
    {
        if (r == null || r.Length < 10) return null;
        bool ds4 = pid == "05C4" || pid == "09CC" || pid == "0BA0";
        bool ds = pid == "0CE6" || pid == "0DF2";
        if (!ds4 && !ds) return null;
        if (ds4)
        {
            if (bt && r[0] != 0x11) return null;
            if (!bt && r[0] != 0x01) return null;
            int at = bt ? 32 : 30;
            if (r.Length <= at) return null;
            byte raw = r[at];
            string name = pid == "0BA0" ? "DualShock 4 Wireless Adapter" : "DualShock 4";
            if (pid == "0BA0" && raw == 0) return Brands.Off(name);
            int level = raw & 0x0F;
            bool cable = (raw & 0x10) != 0;
            if (!bt && pid != "0BA0" && !cable) return null;   // emulated DS4 dongle
            int pct = cable ? (level >= 11 ? 100 : Brands.Cap(level * 10)) : Brands.Cap(level * 10 + 5);
            return Brands.On(name, pct, cable && level < 11);
        }
        else
        {
            if (bt && r[0] != 0x31) return null;
            if (!bt && r[0] != 0x01) return null;
            int at = bt ? 54 : 53;
            if (r.Length <= at) return null;
            byte raw = r[at];
            int level = raw & 0x0F;
            int state = (raw >> 4) & 0x0F;
            string name = pid == "0DF2" ? "DualSense Edge" : "DualSense";
            if (state == 2) return Brands.On(name, 100, true);
            return Brands.On(name, Brands.Cap(level * 10 + 5), state == 1);
        }
    }

    static Found PlayStationAsk(Coll c, string pid)
    {
        bool bt = c.In > 64;
        using (Line d = Line.OpenRead(c))
        {
            if (d == null) return null;
            int end = Environment.TickCount + 400;
            for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !d.Dead; )
            {
                byte[] r = d.Read(Math.Min(left, 100));
                if (r == null) break;
                Found f = ParsePlayStation(pid, bt, r);
                if (f != null) return f;
            }
            return null;
        }
    }

    static void SwitchProLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (pid != "2009") return;
        Coll c = l.FirstOrDefault(x => x.Page == 0x0001 && x.Usage == 0x0005);
        if (c != null) add("switchpro " + pid, s => One(SwitchProAsk(c)));
    }

    public static Found ParseSwitchPro(byte[] r)
    {
        if (r == null || r.Length < 3 || r[0] != 0x30) return null;
        int level = (r[2] >> 5) & 0x07;
        if (level > 4) level = 4;
        return Brands.On("Nintendo Switch Pro Controller", level * 25, (r[2] & 0x10) != 0 && level < 4);
    }

    static Found SwitchProAsk(Coll c)
    {
        using (Line d = Line.OpenRead(c))
        {
            if (d == null) return null;
            int end = Environment.TickCount + 400;
            for (int left; (left = unchecked(end - Environment.TickCount)) > 0 && !d.Dead; )
            {
                byte[] r = d.Read(Math.Min(left, 100));
                if (r == null) break;
                Found f = ParseSwitchPro(r);
                if (f != null) return f;
            }
            return null;
        }
    }

    // Xbox wireless controllers via XInput (coarse 4-level fallback when Bluetooth doesn't report exact %)
    [StructLayout(LayoutKind.Sequential)] struct XInputBattery { public byte BatteryType; public byte BatteryLevel; }
    [StructLayout(LayoutKind.Sequential)] struct XInputState { public uint Packet; public ushort Buttons; public byte Lt, Rt; public short Lx, Ly, Rx, Ry; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XInputGetState14(uint i, ref XInputState s);
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")] static extern uint XInputGetBattery14(uint i, byte dev, out XInputBattery b);
    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern uint XInputGetState91(uint i, ref XInputState s);
    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetBatteryInformation")] static extern uint XInputGetBattery91(uint i, byte dev, out XInputBattery b);

    static bool xinputFallback;
    public static List<Found> XboxAsk(Func<bool> btHasXbox)
    {
        if (btHasXbox != null && btHasXbox()) return null;
        List<Found> found = new List<Found>();
        for (uint i = 0; i < 4; i++)
        {
            try
            {
                XInputState st = new XInputState();
                XInputBattery bi;
                uint rs, rb;
                if (!xinputFallback)
                {
                    rs = XInputGetState14(i, ref st);
                    if (rs != 0) continue;
                    rb = XInputGetBattery14(i, 0, out bi);
                }
                else
                {
                    rs = XInputGetState91(i, ref st);
                    if (rs != 0) continue;
                    rb = XInputGetBattery91(i, 0, out bi);
                }
                if (rb != 0 || (bi.BatteryType != 2 && bi.BatteryType != 3)) continue;   // 2 = alkaline, 3 = NiMH
                int pct = bi.BatteryLevel == 0 ? 10 : bi.BatteryLevel == 1 ? 35 : bi.BatteryLevel == 2 ? 65 : 100;
                string name = i == 0 ? "Xbox Controller" : "Xbox Controller " + (i + 1);
                found.Add(new Found { Name = name, Level = pct, Charging = false });
            }
            catch (DllNotFoundException)
            {
                if (!xinputFallback) { xinputFallback = true; i--; continue; }
                return null;
            }
            catch (EntryPointNotFoundException)
            {
                return null;
            }
        }
        return found.Count > 0 ? found : null;
    }
}
