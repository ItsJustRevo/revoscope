// RevoScope - read-only wireless mouse battery protocols for enthusiast and major brands, rewritten in C#
// from BatteryHub (GPL-3.0-or-later, https://github.com/krisgfx9/Wireless-Device-Battery-Monitor).
// Covers LAMZU, WLmouse, Glorious/Sinowealth, Hitscan, G-Wolves, Kysona/ATK/VXE/Attack Shark/Redragon (CompX),
// Pulsar (Sonix64, B4, XS-1), ASUS ROG/TUF mice, BenQ ZOWIE (EC-CW, DW, U2), VAXEE, Finalmouse, and Endgame Gear 4K.
// Only read-only battery/status queries are sent; never writes configuration or touches unrelated devices.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static class MouseBatteries
{
    public static readonly string[] Vids =
    {
        "373E", "37B0", // LAMZU
        "36A7",         // WLmouse
        "258A",         // Glorious / Sinowealth
        "3770",         // Hitscan
        "33E4",         // G-Wolves
        "3554", "373B", // CompX (Kysona, ATK, VXE, Attack Shark, Redragon)
        "3710",         // Pulsar (Sonix64, B4, XS-1)
        "0B05",         // ASUS ROG / TUF wireless mice (strict PID allowlist)
        "04A5",         // BenQ ZOWIE
        "3057",         // VAXEE
        "361D",         // Finalmouse
        "3367"          // Endgame Gear 4K
    };

    static readonly string[] DriverCoreVids = { "373E", "37B0", "36A7", "258A", "3770", "33E4" };

    public static void Look(List<Coll> all, Action<string, Func<Source, List<Found>>> add)
    {
        foreach (IGrouping<string, Coll> g in all.Where(c => Vids.Contains(c.Vid)).GroupBy(c => c.Vid + c.Pid))
        {
            List<Coll> l = g.ToList();
            string vid = l[0].Vid, pid = l[0].Pid;

            if (vid == "0B05")
            {
                RogLook(pid, l, add);
            }
            else if (vid == "04A5")
            {
                ZowieLook(pid, l, add);
            }
            else if (vid == "3057")
            {
                VaxeeLook(pid, l, add);
            }
            else if (vid == "361D")
            {
                FinalmouseLook(pid, l, add);
            }
            else if (vid == "3367")
            {
                EndgameLook(pid, l, add);
            }
            else if (vid == "3710")
            {
                PulsarLook(pid, l, add);
            }
            else if (vid == "3554" || vid == "373B")
            {
                CompxLook(vid, pid, l, add);
            }
            else if (DriverCoreVids.Contains(vid))
            {
                Coll dc = DriverCoreColl(vid, pid, l);
                Coll cx = (vid == "33E4" || vid == "3770") ? CompxColl(l) : null;
                if (dc != null && cx != null)
                {
                    int delay = vid == "3770" ? 200 : vid == "36A7" ? 60 : vid == "258A" ? 50 : 100;
                    add("mouse " + vid + pid, s =>
                    {
                        List<Found> r = DriverCoreAsk(dc, vid, pid, delay);
                        return r != null ? r : CompxAsk(cx, vid, pid);
                    });
                }
                else if (dc != null)
                {
                    int delay = vid == "3770" ? 200 : vid == "36A7" ? 60 : vid == "258A" ? 50 : 100;
                    add("mouse " + vid + pid, s => DriverCoreAsk(dc, vid, pid, delay));
                }
                else if (cx != null)
                {
                    add("mouse " + vid + pid, s => CompxAsk(cx, vid, pid));
                }
            }
        }
    }

    // ---- Shared public decoders (unit-tested)
    public static bool DecodeDriverCore(byte[] r, out int level, out bool charging, out bool asleep)
    {
        level = -1; charging = false; asleep = false;
        if (r == null || r.Length < 9) return false;
        int status, chg, pct;
        if (r.Length >= 10 && (r[1] & 0xF0) == 0xA0 && r[4] == 0x02 && r[6] == 0x83)
        {
            status = r[1]; chg = r[7]; pct = r[8];
        }
        else if ((r[0] & 0xF0) == 0xA0 && r[3] == 0x02 && r[5] == 0x83)
        {
            status = r[0]; chg = r[6]; pct = r[7];
        }
        else
        {
            return false;
        }
        if (status == 0xA0) { asleep = true; return true; }
        if (status != 0xA1 && status != 0xA2) return false;
        if (pct > 100) return false;
        charging = chg == 1;
        level = pct;
        return true;
    }

    public static bool DecodePulsarB4(byte[] r, out int level, out bool charging)
    {
        level = -1; charging = false;
        if (r == null || r.Length < 7 || r[0] != 0xB4 || r[1] > 100 || r[5] != 0x40 || r[6] > 1) return false;
        level = r[1];
        charging = r[6] != 0;
        return true;
    }

    public static int ZowiePercent(int mv)
    {
        int[] v = { 4200, 4000, 3890, 3760, 3680, 3500 };
        int[] p = { 100, 75, 50, 25, 10, 0 };
        return Brands.Curve(mv, v, p);
    }

    public static bool DecodeZowieDw(byte[] r, out int mv)
    {
        mv = 0;
        if (r == null || r.Length < 5 || r[0] != 0x09 || r[1] == 0xE6 || r[4] != 0xC8) return false;
        int v = (r[1] * 256 + r[2]) * 10;
        if (v < 3000 || v > 4600) return false;
        mv = v;
        return true;
    }

    public static int FinalmousePercent(int mv)
    {
        int[] kMv = { 3000, 3620, 3660, 3740, 3880, 4170, 4380 };
        double[] kPct = { 0.2, 5, 10, 25, 50, 75, 100 };
        if (mv <= kMv[0]) return 0;
        for (int i = 1; i < kMv.Length; i++)
        {
            if (mv > kMv[i]) continue;
            double f = (double)(mv - kMv[i - 1]) / (kMv[i] - kMv[i - 1]);
            return (int)Math.Floor(kPct[i - 1] + (kPct[i] - kPct[i - 1]) * f + 0.5);
        }
        return 100;
    }

    public static void DecodeFinalmouse(byte[] r, byte inId, ref int soc, ref int mv, ref int charging, ref int link)
    {
        if (r == null || r.Length < 4 || r[0] != inId) return;
        int inner = Math.Min((int)r[1], r.Length - 2);
        if (inner < 2) return;
        int n = Math.Min((int)r[3], inner - 2);
        int o = 4;
        if (o + n > r.Length) return;
        switch (r[2])
        {
            case 5:
                if (n >= 2) { int v = r[o] | (r[o + 1] << 8); if (v > 0 && v < 5000) mv = v; }
                break;
            case 38:
                if (n >= 3 && r[o] <= 100)
                {
                    soc = r[o];
                    int v = r[o + 1] | (r[o + 2] << 8);
                    if (v > 0 && v < 5000) mv = v;
                }
                break;
            case 37:
                if (n >= 1) charging = r[o];
                break;
            case 36:
                if (n >= 1) link = r[o];
                break;
        }
    }

    // ---- 1. DriverCore ("XVI") 65-byte Feature 0x83: LAMZU, WLmouse, Glorious, Hitscan, G-Wolves
    static Coll DriverCoreColl(string vid, string pid, List<Coll> l)
    {
        if (vid == "36A7")
        {
            if (pid == "A887" || pid == "A888") return null; // Beast X 4K / OG disagree across sources
            return l.FirstOrDefault(c => c.Feat == 65 && c.Page == 0xFFFF && c.Usage == 0) ?? l.FirstOrDefault(c => c.Feat == 65);
        }
        return l.FirstOrDefault(c => c.Feat == 65);
    }

    static string DriverCoreName(string vid, string pid, string path)
    {
        if (vid == "373E")
        {
            if (Brands.In(pid, "001C 001D 001E")) return "LAMZU Maya X";
            if (pid == "0016") return "LAMZU Maya X V2";
            return "LAMZU Wireless Mouse";
        }
        if (vid == "37B0")
        {
            if (pid == "001F") return "LAMZU Maya X V2";
            if (Brands.In(pid, "0005 000B 000C")) return "LAMZU Tachi";
            if (Brands.In(pid, "001C 001E")) return "LAMZU Tachi Lite";
            if (Brands.In(pid, "0009 000F 0010")) return "LAMZU Inca";
            if (Brands.In(pid, "0011 0013 0015")) return "LAMZU Maya";
            if (Brands.In(pid, "0007 000D 000E")) return "LAMZU Paro";
            if (Brands.In(pid, "0017 0019 001B")) return "LAMZU Thorn";
            if (Brands.In(pid, "0021 0003 0023 0030 0032 0040")) return "LAMZU Thorn V2";
            if (Brands.In(pid, "0025 0027")) return "LAMZU Atlantis OG Champion";
            if (Brands.In(pid, "0028 002B 002A 003E 003F")) return "LAMZU Atlantis Mini";
            if (Brands.In(pid, "002C 0052")) return "LAMZU Maya M";
            if (Brands.In(pid, "003A 003B 0044")) return "LAMZU Maya X";
            if (Brands.In(pid, "003C 0050")) return "LAMZU Maya";
            if (Brands.In(pid, "0042 0056")) return "LAMZU Orcus";
            if (Brands.In(pid, "0046 0054")) return "LAMZU Mini";
            return "LAMZU Wireless Mouse";
        }
        if (vid == "36A7")
        {
            switch (pid)
            {
                case "A878": case "A879": return "WLMouse Sword X 8K";
                case "A883": case "A884": return "WLMouse Beast X 8K";
                case "A860": case "A861": return "WLMouse Beast G";
                case "A868": case "A869": return "WLMouse Beast X Mini Pro";
                case "A870": case "A871": return "WLMouse Beast X Pro";
                case "A885": case "A886": return "WLMouse Beast X Mini";
                case "A856": return "WLMouse Beast X V2";
                case "A863": case "A864": return "WLMouse HUAN";
                case "A859": return "WLMouse HUAN M";
                case "A872": case "A873": return "WLMouse STRIDER";
                case "A880": case "A881": return "WLMouse Beast MAX";
                case "A874": case "A875": return "WLMouse YING";
                default: return "WLMouse Wireless Mouse";
            }
        }
        if (vid == "258A")
        {
            switch (pid)
            {
                case "2022": case "2011": return "Glorious Model O Wireless";
                case "2023": case "2012": return "Glorious Model D Wireless";
                case "2024": case "2013": return "Glorious Model O- Wireless";
                case "2025": case "2014": return "Glorious Model D- Wireless";
                case "2033": return "Glorious Model O 2 Wireless";
                case "2034": case "2036": case "201A": return "Glorious Model D 2 PRO";
                default:
                    string prod = path == null ? null : Hid.Product(path);
                    return string.IsNullOrEmpty(prod) ? "Wireless Device" : prod;
            }
        }
        if (vid == "3770")
        {
            if (pid == "0136") return "Hitscan Hyperlight X";
            if (pid == "0194") return "Hitscan Hyperlight N";
            return "Hitscan Hyperlight";
        }
        if (vid == "33E4")
        {
            string prod = path == null ? null : Hid.Product(path);
            return string.IsNullOrEmpty(prod) ? "G-Wolves Wireless Mouse" : prod;
        }
        return "Wireless Gaming Mouse";
    }

    static bool DriverCoreCable(string vid, string pid)
    {
        if (vid == "373E") return pid == "001C";
        if (vid == "37B0") return Brands.In(pid, "0005 0007 0009 0011 0017 001C 001F 0021 0025 0028 002C 0030 0034 0038 003A 003C 003E 0040 0042 0044 0046 0050 0052 0056");
        if (vid == "36A7") return Brands.In(pid, "A879 A884 A861 A869 A866 A867 A871 A886 A864 A859 A873 A881 A875");
        if (vid == "258A") return Brands.In(pid, "2011 2012 2013 2014 201A");
        if (vid == "3770") return pid == "0136" || pid == "0194";
        return false;
    }

    static List<Found> DriverCoreAsk(Coll c, string vid, string pid, int delayMs)
    {
        using (SafeFileHandle h = Hid.Open(c.Path, false))
        {
            if (h.IsInvalid) return null;
            byte[] req = new byte[65];
            req[3] = 0x02; req[4] = 0x02; req[6] = 0x83;
            bool cable = DriverCoreCable(vid, pid);
            string name = DriverCoreName(vid, pid, c.Path);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!Hid.HidD_SetFeature(h, req, req.Length)) return null;
                for (int read = 0; read < (vid == "36A7" ? 6 : 1); read++)
                {
                    Thread.Sleep(delayMs);
                    byte[] r = new byte[65];
                    if (!Hid.HidD_GetFeature(h, r, r.Length)) return null;
                    int pct; bool chg, asleep;
                    if (!DecodeDriverCore(r, out pct, out chg, out asleep))
                    {
                        if (vid == "36A7") continue;
                        return null;
                    }
                    if (asleep)
                    {
                        if (attempt == 0 && vid == "258A") { Thread.Sleep(400); break; }
                        return new List<Found> { Brands.Off(name) };
                    }
                    if (pct == 0 && !cable) return new List<Found> { Brands.Off(name) };
                    if (pct == 0 && cable) pct = 1;
                    return new List<Found> { Brands.On(name, pct, cable || chg) };
                }
            }
            return null;
        }
    }

    // ---- 2. CompX 17-byte Report 0x08: Kysona, ATK, VXE R1, Attack Shark, Redragon, Pulsar XS-1 8K
    static Coll CompxColl(List<Coll> l)
    {
        return l.FirstOrDefault(c => c.Page == 0xFF02 && c.Usage == 2 && c.In == 17 && c.Out == 17);
    }

    static string CompxName(string vid, string pid, string path)
    {
        if (vid == "3554")
        {
            if (Brands.In(pid, "F58A F58C F58E F58F F505 F506")) return "VXE Dragonfly R1";
            if (Brands.In(pid, "F55D F5D5 F55E")) return "Redragon Wireless Mouse";
            if (Brands.In(pid, "FB43 FB44")) return "Attack Shark R11 Ultra";
        }
        if (vid == "373B")
        {
            if (pid == "1085") return "VXE Dragonfly R1 SE+";
            if (pid == "1272") return "VXE Dragonfly R1 Pro";
        }
        if (vid == "3710" && pid == "5406") return "Pulsar Wireless Mouse";
        if (vid == "3770" && pid == "0200") return "Hitscan Hyperlight";
        string prod = path == null ? null : Hid.Product(path);
        if (string.IsNullOrEmpty(prod) || prod.IndexOf("Receiver", StringComparison.OrdinalIgnoreCase) >= 0 || prod.IndexOf("Dongle", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Wireless Gaming Mouse";
        return prod;
    }

    static void CompxLook(string vid, string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        Coll c = CompxColl(l);
        if (c == null) return;
        add("compx " + vid + pid, s => CompxAsk(c, vid, pid));
    }

    static List<Found> CompxAsk(Coll c, string vid, string pid)
    {
        return Brands.One(c, d =>
        {
            string name = CompxName(vid, pid, c.Path);
            byte[] on = Brands.Compx(d, 3);
            if (on != null && on[6] == 0) return Brands.Off(name);
            byte[] r = Brands.Compx(d, 4);
            if (r == null || r[6] > 100) return null;
            if (r[6] == 0) return Brands.Off(name);
            return Brands.On(name, r[6], r[7] != 0);
        });
    }

    // ---- 3. Pulsar Sonix64 + B4 + XS-1 (VID 3710)
    static void PulsarLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (pid == "5406")
        {
            CompxLook("3710", pid, l, add);
            return;
        }
        if (pid == "5405" || pid == "7401")
        {
            Coll c = l.FirstOrDefault(x => x.Out == 65 && x.In == 65);
            if (c != null)
            {
                string name = pid == "7401" ? "Pulsar ZYWOO" : "Pulsar Wireless Mouse";
                add("pulsar " + pid, s => Brands.One(c, d =>
                {
                    byte[] req = new byte[65]; req[1] = 0xB4;
                    d.Flush();
                    if (!d.Write(req)) return null;
                    int end = Environment.TickCount + 1000;
                    for (int left; (left = unchecked(end - Environment.TickCount)) > 0; )
                    {
                        byte[] r = d.Read(left);
                        if (r == null) break;
                        int pct; bool chg;
                        if (DecodePulsarB4(r, out pct, out chg)) return Brands.On(name, pct, chg);
                    }
                    return null;
                }));
            }
            return;
        }
        if (Brands.In(pid, "3402 3406 5402 5403 5404"))
        {
            // Interface 3 before interface 2 (interface 2 rejects SET_FEATURE on Sonix64)
            List<Coll> cols = l.Where(x => x.Page == 0xFFFF && x.Usage == 1 && x.Feat == 65).OrderByDescending(x => x.Face).ToList();
            if (cols.Count == 0) return;
            string name = pid == "3402" ? "Pulsar X2 V3" : pid == "3406" ? "Pulsar X2 V3 eS" : pid == "5404" ? "Pulsar Feinmann FO1" : "Pulsar Wireless Mouse";
            bool cable = pid == "3402" || pid == "3406";
            add("pulsar " + pid, s =>
            {
                foreach (Coll c in cols)
                {
                    List<Found> res = PulsarSonixAsk(c, name, cable);
                    if (res != null) return res;
                }
                return null;
            });
        }
    }

    static List<Found> PulsarSonixAsk(Coll c, string name, bool cable)
    {
        using (SafeFileHandle h = Hid.Open(c.Path, false))
        {
            if (h.IsInvalid) return null;
            byte[] req = new byte[65];
            req[1] = 0x08; req[2] = 0x81; req[3] = 0x01;
            int sum = 0;
            for (int i = 1; i <= 62; i++) sum += req[i];
            req[63] = (byte)(sum & 0xFF);
            req[64] = (byte)((sum >> 8) & 0xFF);
            if (!Hid.HidD_SetFeature(h, req, req.Length)) return null;
            for (int k = 0; k < 20; k++)
            {
                Thread.Sleep(50);
                byte[] r = new byte[65];
                if (!Hid.HidD_GetFeature(h, r, r.Length)) return null;
                if (r[2] != 0x08 || r[3] != 0x81 || r[4] != 0x01) continue;
                if (r[1] == 5) return new List<Found> { Brands.Off(name) };
                if (r[1] == 1)
                {
                    int pct = r[7];
                    if (pct > 100) return null;
                    if (pct == 0 && !cable) return new List<Found> { Brands.Off(name) };
                    return new List<Found> { Brands.On(name, pct == 0 ? 1 : pct, cable) };
                }
            }
            return null;
        }
    }

    // ---- 4. ASUS ROG & TUF wireless mice (VID 0B05) — strict mouse PID allowlist only
    static readonly string[] RogMice =
    {
        "1A1A 0 0 0 5 1 ROG Chakram X",
        "1A18 0 0 0 5 1 ROG Chakram X",
        "18A0 0 2 0 5 25 ROG Gladius II Wireless",
        "197F 0 0 0 5 1 ROG Gladius III Wireless",
        "197D 0 0 0 5 1 ROG Gladius III Wireless",
        "1A72 3 2 1 5 1 ROG Gladius III Aimpoint",
        "1A72 0 0 0 5 1 ROG Gladius III Aimpoint",
        "1A70 0 0 0 5 1 ROG Gladius III Aimpoint",
        "1B0C 0 0 0 5 1 ROG Gladius III Aimpoint EVA-02",
        "1B0A 0 0 0 5 1 ROG Gladius III Aimpoint EVA-02",
        "1A94 3 2 1 5 1 ROG Harpe Ace Aim Lab Edition",
        "1A94 0 0 0 5 1 ROG Harpe Ace Aim Lab Edition",
        "1A92 0 0 0 5 1 ROG Harpe Ace Aim Lab Edition",
        "1B68 3 2 1 5 1 ROG Harpe Ace Extreme",
        "1B69 3 2 1 5 1 ROG Harpe Ace Extreme",
        "1B67 0 0 0 5 1 ROG Harpe Ace Extreme",
        "1B65 3 2 1 5 1 ROG Harpe Ace Mini",
        "1B63 0 0 0 5 1 ROG Harpe Ace Mini",
        "1AD0 3 2 1 5 1 ROG Harpe II Ace",
        "1C69 0 0 0 5 1 ROG Harpe II Ace",
        "1960 0 0 0 5 25 ROG Keris Wireless",
        "195E 0 0 0 5 25 ROG Keris Wireless",
        "1A59 0 0 0 5 25 ROG Keris Wireless EVA Edition",
        "1A57 0 0 0 5 25 ROG Keris Wireless EVA Edition",
        "1A68 3 2 1 5 1 ROG Keris Wireless Aimpoint",
        "1A6A 3 2 1 5 1 ROG Keris Wireless Aimpoint",
        "1A68 0 0 0 5 1 ROG Keris Wireless Aimpoint",
        "1A66 0 0 0 5 1 ROG Keris Wireless Aimpoint",
        "1B1A 3 2 1 5 1 ROG Keris II Ace",
        "1B18 3 2 1 5 1 ROG Keris II Ace",
        "1B16 0 0 0 5 1 ROG Keris II Ace",
        "1C0E 3 2 1 5 1 ROG Keris II Origin",
        "1C0C 0 0 0 5 1 ROG Keris II Origin",
        "1D4E 3 2 1 5 1 ROG Keris II Origin KJP",
        "1D4C 0 0 0 5 1 ROG Keris II Origin KJP",
        "1908 0 0 0 5 25 ROG Pugio II",
        "1906 0 0 0 5 25 ROG Pugio II",
        "1979 0 0 0 5 1 ROG Spatha X",
        "1977 0 0 0 5 1 ROG Spatha X",
        "18B4 0 1 0 7 25 ROG Strix Carry",
        "1949 0 0 0 5 25 ROG Strix Impact II Wireless",
        "1947 0 0 0 5 25 ROG Strix Impact II Wireless",
        "1AD7 3 2 1 5 1 ROG Strix Impact III Wireless",
        "19F4 0 0 0 5 1 TUF Gaming M4 Wireless",
        "1A8D 0 0 0 5 1 TX Gaming Mouse",
        "1AF5 0 0 0 5 1 TX Gaming Mouse Mini",
        "1AF3 0 0 0 5 1 TX Gaming Mouse Mini",
        "1C57 0 0 0 5 1 TUF Gaming Mini Miku Edition",
        "1C56 0 0 0 5 1 TUF Gaming Mini Miku Edition"
    };

    static void RogLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        List<string[]> defs = RogMice.Select(x => x.Split(new[] { ' ' }, 7)).Where(p => p[0] == pid).ToList();
        if (defs.Count == 0) return;
        add("rog " + pid, s =>
        {
            foreach (string[] p in defs)
            {
                byte rid = byte.Parse(p[1]);
                int face = int.Parse(p[2]);
                bool col03 = p[3] == "1";
                int off = int.Parse(p[4]);
                int scale = int.Parse(p[5]);
                string name = "ASUS " + p[6];
                Coll c = l.FirstOrDefault(x => x.Face == face && x.Out > 0 && x.In >= 11 && (!col03 || x.Path.IndexOf("col03", StringComparison.OrdinalIgnoreCase) >= 0));
                if (c == null) continue;
                List<Found> r = Brands.One(c, d =>
                {
                    d.Flush();
                    if (!d.Write(rid, 0x12, 0x07)) return null;
                    int end = Environment.TickCount + 500;
                    for (int left; (left = unchecked(end - Environment.TickCount)) > 0; )
                    {
                        byte[] raw = d.Read(left);
                        if (raw == null || raw.Length < 11) break;
                        byte[] b = raw;
                        if (rid == 0)
                        {
                            b = new byte[raw.Length + 1];
                            Array.Copy(raw, 0, b, 1, raw.Length);
                        }
                        if (b.Length < 12) continue;
                        if (b[1] == 0xFF && b[2] == 0xAA) return Brands.Off(name);
                        if (b[1] == 0x12 && b[2] == 0x07)
                        {
                            int v = b[off] * scale;
                            if (v <= 0 || v > 100) return Brands.Off(name);
                            return Brands.On(name, v, b[10] != 0);
                        }
                    }
                    return null;
                });
                if (r != null) return r;
            }
            return null;
        });
    }

    // ---- 5. BenQ ZOWIE (VID 04A5)
    static void ZowieLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (pid == "8005" || pid == "8006")
        {
            Coll c = l.FirstOrDefault(x => (x.Page >= 0xFF00 || x.Page == 0x00FF) && x.Out == 65);
            if (c != null)
            {
                bool cable = pid == "8005";
                add("zowie " + pid, s => Brands.One(c, d =>
                {
                    d.Flush();
                    if (!d.Write(0x00, 0xA5, 0x03)) return null;
                    byte[] r = d.Read(1000);
                    if (r == null || r.Length < 3) return null;
                    int mv = r[0] | (r[1] << 8);
                    if (mv == 0) return Brands.Off("ZOWIE EC-CW");
                    if (mv < 3000 || mv > 4500) return null;
                    int pct = (r[2] >= 1 && r[2] <= 100) ? r[2] : ZowiePercent(mv);
                    return Brands.On("ZOWIE EC-CW", pct, cable);
                }));
            }
        }
        else if (pid == "8008" || pid == "800A")
        {
            Coll cmd = l.FirstOrDefault(x => x.Page == 0xFF03 && x.Out == 16);
            Coll rep = l.FirstOrDefault(x => x.Page == 0xFF04 && x.In == 16);
            if (cmd != null && rep != null)
            {
                string name = pid == "8008" ? "ZOWIE U2" : (Hid.Product(cmd.Path) ?? "ZOWIE Wireless Mouse");
                if (name.IndexOf("Receiver", StringComparison.OrdinalIgnoreCase) >= 0) name = "ZOWIE Wireless Mouse";
                add("zowie " + pid, s =>
                {
                    using (Line rx = Line.OpenRead(rep))
                    using (Line tx = Line.Open(cmd))
                    {
                        if (rx == null || tx == null) return null;
                        rx.Flush();
                        if (!tx.Write(0x08, 0xB4, 0x15)) return null;
                        int end = Environment.TickCount + 1500;
                        for (int left; (left = unchecked(end - Environment.TickCount)) > 0; )
                        {
                            byte[] r = rx.Read(left);
                            if (r == null) break;
                            int mv;
                            if (DecodeZowieDw(r, out mv)) return new List<Found> { Brands.On(name, ZowiePercent(mv), null) };
                        }
                        return null;
                    }
                });
            }
        }
    }

    // ---- 6. VAXEE (VID 3057)
    static void VaxeeLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        bool cable = Brands.In(pid, "1011 1013 1014 1015");
        if (!cable && !Brands.In(pid, "1002 1007 2001 2002")) return;
        Coll c = l.FirstOrDefault(x => x.Page == 0xFF05 && x.Usage == 1 && x.Feat == 64);
        if (c == null) return;
        string name = pid == "1011" ? "ZYGEN NP-01S V2 Wireless" : pid == "2002" ? "VAXEE 8K Wireless" : "VAXEE Wireless Mouse";
        add("vaxee " + pid, s =>
        {
            using (SafeFileHandle h = Hid.Open(c.Path, false))
            {
                if (h.IsInvalid) return null;
                byte val = 0; bool ok = false;
                for (int i = 0; i < 2 && !ok; i++)
                    ok = VaxeeQuery(h, 0x0B, out val) && val <= 20;
                if (!ok) return null;
                byte chg = 0;
                bool? isChg = VaxeeQuery(h, 0x10, out chg) ? (bool?)(chg != 0) : null;
                return new List<Found> { Brands.On(name, val * 5, isChg) };
            }
        });
    }

    static bool VaxeeQuery(SafeFileHandle h, byte cmd, out byte value)
    {
        value = 0;
        byte[] req = new byte[64];
        req[0] = 0x0E; req[1] = 0xA5; req[2] = cmd; req[3] = 0x01; req[4] = 0x01;
        if (!Hid.HidD_SetFeature(h, req, req.Length)) return false;
        Thread.Sleep(100);
        byte[] r = new byte[64];
        r[0] = 0x0E;
        if (!Hid.HidD_GetFeature(h, r, r.Length) || r[0] != 0x0E || r[1] != 0xA5 || r[2] != cmd || r[4] != 1) return false;
        value = r[5];
        return true;
    }

    // ---- 7. Finalmouse UltralightX / Starlight X (VID 361D)
    static void FinalmouseLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        bool slx = pid == "0300" || pid == "0301";
        if (pid != "0100" && !slx) return;
        Coll c = l.Where(x => x.Page == 0xFF00 && (slx || x.Usage == 1) && x.In >= 4 && x.Out >= 4)
                  .OrderByDescending(x => x.Usage == 1 ? 1 : 0).FirstOrDefault();
        if (c == null) return;
        string name = slx ? "Finalmouse Starlight X" : "Finalmouse UltralightX";
        byte outId = slx ? (byte)0x01 : (byte)0x04;
        byte inId = slx ? (byte)0x02 : (byte)0x05;
        byte firstGet = slx ? (byte)57 : (byte)21;
        add("finalmouse " + pid, s => Brands.One(c, d =>
        {
            if (!d.Write(outId, 2, (byte)(0x80 | firstGet), 0) || !d.Write(outId, 2, (byte)(0x80 | 96), 0)) return null;
            int soc = -1, mv = 0, chg = -1, link = -1;
            int end = Environment.TickCount + 1000;
            bool shortened = false;
            while (true)
            {
                bool hasLevel = soc >= 0 || (!slx && mv > 0);
                if (hasLevel && chg >= 0) break;
                if (hasLevel && !shortened) { int cap = unchecked(Environment.TickCount + 150); if (unchecked(cap - end) < 0) end = cap; shortened = true; }
                int left = unchecked(end - Environment.TickCount);
                if (left <= 0) break;
                byte[] r = d.Read(left);
                if (r == null) break;
                DecodeFinalmouse(r, inId, ref soc, ref mv, ref chg, ref link);
            }
            if (soc >= 0) return Brands.On(name, soc, chg < 0 ? (bool?)null : chg == 1);
            if (mv > 0) return Brands.On(name, FinalmousePercent(mv), chg < 0 ? (bool?)null : chg == 1);
            if (link == 0) return Brands.Off(name);
            return null;
        }));
    }

    // ---- 8. Endgame Gear 4K receiver (VID 3367:1954)
    static readonly Dictionary<string, string> endgameNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static void EndgameLook(string pid, List<Coll> l, Action<string, Func<Source, List<Found>>> add)
    {
        if (pid != "1954") return;
        Coll c = l.FirstOrDefault(x => x.Page == 0xFF01 && x.Usage == 2 && x.Feat >= 64);
        if (c == null) return;
        add("endgame " + pid, s =>
        {
            using (SafeFileHandle h = Hid.Open(c.Path, false))
            {
                if (h.IsInvalid) return null;
                byte[] r;
                int st = EndgameCmd(h, 0xB4, 0x00, out r);
                if (st != 0x01)
                {
                    byte[] tmp;
                    if (EndgameCmd(h, 0x0F, 0x0F, out tmp) != 0x01) EndgameCmd(h, 0x0F, 0x01, out tmp);
                    st = EndgameCmd(h, 0xB4, 0x00, out r);
                }
                bool awake = st == 0x01 && r != null && r.Length > 16 && r[16] <= 100;
                bool asleep = st == 0x08 || st == 0x11;
                if (!awake && !asleep) return null;
                string name;
                if (awake)
                {
                    byte[] info;
                    if (EndgameCmd(h, 0x0E, 0x00, out info) == 0x01 && info != null && info.Length >= 20 && info[16] == 0x67 && info[17] == 0x33)
                    {
                        int id = info[18] | (info[19] << 8);
                        string found = id == 0x1956 ? "Endgame Gear OP1w 4k" : id == 0x1984 ? "Endgame Gear OP1w 4k v2" : id == 0x1968 ? "Endgame Gear XM2w 4k" : id == 0x1982 ? "Endgame Gear XM2w 4k v2" : null;
                        if (found != null) endgameNames[c.Path] = found;
                    }
                    if (!endgameNames.TryGetValue(c.Path, out name)) name = "Endgame Gear 4k Wireless Mouse";
                    return new List<Found> { Brands.On(name, r[16], null) };
                }
                if (!endgameNames.TryGetValue(c.Path, out name)) name = "Endgame Gear 4k Wireless Mouse";
                return new List<Found> { Brands.Off(name) };
            }
        });
    }

    static int EndgameCmd(SafeFileHandle h, byte cmd, byte target, out byte[] reply)
    {
        reply = null;
        byte[] req = new byte[64];
        req[0] = 0xA1; req[1] = cmd; req[2] = target;
        if (!Hid.HidD_SetFeature(h, req, req.Length)) return -1;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            Thread.Sleep(150 + attempt * 100);
            byte[] r = new byte[64]; r[0] = 0xA1;
            if (!Hid.HidD_GetFeature(h, r, r.Length) || r.Length < 20 || r[0] != 0xA1) return -1;
            if (r[1] != 0x03) { reply = r; return r[1]; }
        }
        return 0x03;
    }
}
