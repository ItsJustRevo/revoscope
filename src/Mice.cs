// RevoScope - mouse settings: DPI, DPI stages and polling rate for Razer (90-byte feature report, learned from OpenRazer)
// and Logitech G HID++ 2.0 mice (features 0x2201 & 0x8060, learned from libratbag), plus Windows' own pointer settings.
// See THIRD-PARTY-NOTICES.txt. Only call this from a background thread: a sleeping mouse answers late.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

class MouseState { public int Dpi, Hz, Stage; public List<int> Stages = new List<int>(); public List<int> Numbers = new List<int>(); }   // Stage: position in Stages, -1 when the mouse didn't say. Numbers: what the mouse calls each stage

class Mouse2
{
    // USB product on the cable, on the dongle (- is none), transaction id, highest DPI, name
    static readonly string[] Known =
    {
        "0059 005A 3F 16000 Lancehead", "0070 006F 1F 16000 Lancehead Wireless", "0073 0072 3F 16000 Mamba Wireless",
        "0080 0077 1F 16000 Pro Click", "- 009A 1F 18000 Pro Click Mini",
        "007A 007B FF 20000 Viper Ultimate", "009E 009F 1F 30000 Viper Mini SE", "00A5 00A6 1F 30000 Viper V2 Pro",
        "00C0 00C1 1F 35000 Viper V3 Pro", "00DE 00DF 1F 35000 Viper V3 Pro SE", "- 00B8 1F 30000 Viper V3 HyperSpeed", "00E5 00E6 1F 45000 Viper V4 Pro",
        "007C 007D 3F 20000 DeathAdder V2 Pro", "- 009C 1F 14000 DeathAdder V2 X HyperSpeed",
        "00B6 00B7 1F 30000 DeathAdder V3 Pro", "00C2 00C3 1F 30000 DeathAdder V3 Pro", "00C4 00C5 1F 26000 DeathAdder V3 HyperSpeed", "00BE 00BF 1F 45000 DeathAdder V4 Pro",
        "- 0083 FF 16000 Basilisk X HyperSpeed", "0086 0088 1F 20000 Basilisk Ultimate", "00AA 00AB 1F 30000 Basilisk V3 Pro",
        "- 00B9 1F 18000 Basilisk V3 X HyperSpeed", "00CC 00CD 1F 35000 Basilisk V3 Pro 35K", "00D6 00D7 1F 35000 Basilisk V3 Pro 35K Phantom Green",
        "00D3 00D4 1F 18000 Basilisk Mobile", "00E2 00E3 1F 45000 Basilisk V4 Pro",
        "008F 0090 1F 20000 Naga Pro", "00A7 00A8 1F 30000 Naga V2 Pro", "- 00B4 1F 30000 Naga V2 HyperSpeed", "00E7 00E8 1F 45000 Naga V3 Pro",
        "00AF 00B0 1F 30000 Cobra Pro", "00DA 00DB 1F 26000 Cobra HyperSpeed",
        "- 0062 1F 7200 Atheris", "- 0094 1F 18000 Orochi V2", "- 00E0 1F 18000 Orochi V2 (2026)",
        "00C7 00C8 1F 30000 Pro Click V2 Vertical", "00D0 00D1 1F 30000 Pro Click V2", "- 00B3 1F 35000 Mouse on HyperPolling Dongle",
        // Wired Razer mice (OpenRazer razermouse_driver.c)
        "005C - 3F 16000 DeathAdder Elite", "0064 - 3F 16000 Basilisk", "0065 - 3F 6400 Basilisk Essential",
        "0067 - FF 16000 Naga Trinity", "006C - 1F 16000 Mamba Elite",
        "006E - FF 6400 DeathAdder Essential", "0071 - FF 6400 DeathAdder Essential White", "0098 - FF 6400 DeathAdder Essential 2021",
        "0078 - FF 16000 Viper", "008A - FF 8500 Viper Mini", "0091 - FF 20000 Viper 8KHz",
        "0084 - 3F 20000 DeathAdder V2", "008C - 3F 8500 DeathAdder V2 Mini", "00A1 - 1F 8500 DeathAdder V2 Lite", "00B2 - 1F 30000 DeathAdder V3",
        "0085 - 1F 20000 Basilisk V2", "0099 - 1F 26000 Basilisk V3", "00CB - 1F 35000 Basilisk V3 35K",
        "008D - 1F 20000 Naga Left-Handed 2020", "0096 - 1F 18000 Naga X", "00A3 - FF 8500 Cobra"
    };
    static readonly string[] OnThree = { "00E2", "00E3", "00E5", "00E6", "00E8" };
    public static readonly int[] Rates = { 1000, 500, 125 }; static readonly byte[] Codes = { 1, 2, 8 };
    public const int Lowest = 100, MostStages = 5;
    static readonly object one = new object();   // one question at a time

    public string Name;
    public bool Wired;
    public int Low = Lowest, Highest = 30000;
    public int[] SupportedRates = Rates;
    public bool CanStages = true;
    public bool WriteOnly;

    // Razer fields
    byte tid; string path;

    // Logitech HID++ 2.0 fields
    bool isLogi;
    string logiShortPath, logiLongPath;
    byte logiIdx, featDpi, featRate;
    int dpiStep = 50;
    const byte LogiMe = 0x0E;   // distinct from BatteryBrands (0x0D) and G HUB

    // ASUS ROG / TUF fields (libratbag asus.c, MIT)
    bool isAsus, asusDoubleDpi, asusSettingsV2;
    int asusDpiCount, asusInLen, asusOutLen;
    string asusPath;
    public static readonly int[] AsusRatesAsc = { 125, 250, 500, 1000 };
    static readonly int[] AsusRatesDesc = { 1000, 500, 250, 125 };

    // SteelSeries fields (rivalcfg, WTFPL)
    bool isSteel;
    string steelFamily, steelPath;
    int steelInLen, steelOutLen;
    static readonly int[] SteelRatesDesc = { 1000, 500, 250, 125 };
    static readonly Dictionary<string, int[]> steelCache = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);

    static readonly byte[] TrueMoveAir =
    {
        0x00,0x02,0x03,0x04,0x05,0x06,0x07,0x09,0x0A,0x0B,0x0C,0x0D,0x0E,0x10,0x11,0x12,0x13,0x14,0x16,0x17,0x18,0x19,0x1A,0x1B,0x1D,0x1E,0x1F,0x20,0x21,0x23,
        0x25,0x26,0x27,0x28,0x29,0x2A,0x2C,0x2D,0x2E,0x2F,0x30,0x32,0x33,0x34,0x35,0x36,0x38,0x39,0x3A,0x3B,0x3C,0x3E,0x3F,0x40,0x41,0x42,0x44,0x45,0x46,0x47,
        0x48,0x4A,0x4B,0x4C,0x4D,0x4E,0x50,0x51,0x52,0x53,0x54,0x56,0x57,0x58,0x59,0x5A,0x5C,0x5D,0x5E,0x5F,0x60,0x62,0x63,0x64,0x65,0x66,0x68,0x69,0x6A,0x6B,
        0x6C,0x6E,0x6F,0x70,0x71,0x72,0x74,0x75,0x76,0x77,0x78,0x7A,0x7B,0x7C,0x7D,0x7E,0x80,0x81,0x82,0x83,0x84,0x86,0x87,0x88,0x89,0x8A,0x8C,0x8D,0x8E,0x8F,
        0x90,0x92,0x93,0x94,0x95,0x96,0x98,0x99,0x9A,0x9B,0x9C,0x9E,0x9F,0xA0,0xA1,0xA2,0xA4,0xA5,0xA6,0xA7,0xA8,0xAA,0xAB,0xAC,0xAD,0xAE,0xB0,0xB1,0xB2,0xB3,
        0xB4,0xB5,0xB6,0xB7,0xB8,0xB9,0xBA,0xBB,0xBC,0xBD,0xBF,0xC0,0xC2,0xC3,0xC4,0xC5,0xC6,0xC7,0xC9,0xCA,0xCB,0xCC,0xCD,0xCF,0xD0,0xD1,0xD2,0xD3,0xD5,0xD6
    };
    static readonly byte[] TrueMoveCore =
    {
        0x00,0x04,0x06,0x08,0x0B,0x0D,0x0F,0x12,0x14,0x16,0x19,0x1B,0x1D,0x20,0x22,0x24,0x27,0x29,0x2B,0x2E,0x30,0x32,0x34,0x37,0x39,0x3B,0x3E,0x40,0x42,0x45,
        0x47,0x49,0x4C,0x4E,0x50,0x53,0x55,0x57,0x5A,0x5C,0x5E,0x61,0x63,0x65,0x68,0x6A,0x6C,0x6F,0x71,0x73,0x76,0x78,0x7A,0x7D,0x7F,0x81,0x84,0x86,0x88,0x8B,
        0x8D,0x8F,0x92,0x94,0x96,0x99,0x9B,0x9D,0xA0,0xA2,0xA4,0xA7,0xA9,0xAB,0xAD,0xB0,0xB2,0xB4,0xB7,0xB9,0xBC,0xBE,0xC0,0xC3,0xC5
    };

    class AsusDef { public string Pid, Name; public bool Wired, DoubleDpi, SettingsV2; public int DpiCount, Low, High, Step; }
    static readonly AsusDef[] AsusKnown =
    {
        new AsusDef { Pid = "1845", Wired = true, DpiCount = 2, Low = 100, High = 12000, Step = 100, Name = "ASUS ROG Gladius II" },
        new AsusDef { Pid = "195C", Wired = true, DpiCount = 4, Low = 100, High = 16000, Step = 100, DoubleDpi = true, Name = "ASUS ROG Keris" },
        new AsusDef { Pid = "195E", Wired = true, DpiCount = 4, Low = 100, High = 16000, Step = 100, DoubleDpi = true, Name = "ASUS ROG Keris Wireless" },
        new AsusDef { Pid = "1960", Wired = false, DpiCount = 4, Low = 100, High = 16000, Step = 100, DoubleDpi = true, Name = "ASUS ROG Keris Wireless" },
        new AsusDef { Pid = "1A66", Wired = true, DpiCount = 4, Low = 100, High = 36000, Step = 50, Name = "ASUS ROG Keris Wireless AimPoint" },
        new AsusDef { Pid = "1A68", Wired = false, DpiCount = 4, Low = 100, High = 36000, Step = 50, Name = "ASUS ROG Keris Wireless AimPoint" },
        new AsusDef { Pid = "1A92", Wired = false, DpiCount = 4, Low = 100, High = 36000, Step = 50, Name = "ASUS ROG Harpe Ace Wireless" },
        new AsusDef { Pid = "1A18", Wired = true, DpiCount = 4, Low = 100, High = 36000, Step = 100, DoubleDpi = true, Name = "ASUS ROG Chakram X" },
        new AsusDef { Pid = "1A1A", Wired = false, DpiCount = 4, Low = 100, High = 36000, Step = 100, DoubleDpi = true, Name = "ASUS ROG Chakram X" },
        new AsusDef { Pid = "1979", Wired = true, DpiCount = 4, Low = 100, High = 19000, Step = 50, Name = "ASUS ROG Spatha X" },
        new AsusDef { Pid = "1977", Wired = false, DpiCount = 4, Low = 100, High = 19000, Step = 50, Name = "ASUS ROG Spatha X" },
        new AsusDef { Pid = "18E1", Wired = true, DpiCount = 4, Low = 200, High = 6200, Step = 100, Name = "ASUS ROG Strix Impact II" },
        new AsusDef { Pid = "1A88", Wired = true, DpiCount = 4, Low = 100, High = 12000, Step = 50, SettingsV2 = true, Name = "ASUS ROG Strix Impact III" },
        new AsusDef { Pid = "1A9B", Wired = true, DpiCount = 4, Low = 100, High = 8000, Step = 100, Name = "ASUS TUF Gaming M3 Gen II" },
        new AsusDef { Pid = "1A03", Wired = true, DpiCount = 4, Low = 100, High = 16000, Step = 100, Name = "ASUS TUF Gaming M4 Air" }
    };

    class SteelDef { public string Pid, Family, Name; public bool Wired; public int Face, Low, High, Step; }
    static readonly SteelDef[] SteelKnown =
    {
        new SteelDef { Pid = "1836", Wired = true, Face = 3, Family = "AeroxCore", Low = 200, High = 8500, Step = 100, Name = "SteelSeries Aerox 3" },
        new SteelDef { Pid = "183A", Wired = true, Face = 3, Family = "Aerox", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Aerox 3 Wireless" },
        new SteelDef { Pid = "187A", Wired = true, Face = 3, Family = "Aerox", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Aerox 3 Wireless" },
        new SteelDef { Pid = "1838", Wired = false, Face = 3, Family = "Aerox", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Aerox 3 Wireless" },
        new SteelDef { Pid = "1878", Wired = false, Face = 3, Family = "Aerox", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Aerox 3 Wireless" },
        new SteelDef { Pid = "1850", Wired = true, Face = 3, Family = "Aerox", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Aerox 5" },
        new SteelDef { Pid = "1854", Wired = true, Face = 3, Family = "Aerox", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Aerox 5 Wireless" },
        new SteelDef { Pid = "1852", Wired = false, Face = 3, Family = "Aerox", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Aerox 5 Wireless" },
        new SteelDef { Pid = "185C", Wired = false, Face = 3, Family = "Aerox", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Aerox 5 Wireless" },
        new SteelDef { Pid = "1860", Wired = false, Face = 3, Family = "Aerox", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Aerox 5 Wireless" },
        new SteelDef { Pid = "1824", Wired = true, Face = 3, Family = "Rival3", Low = 200, High = 8500, Step = 100, Name = "SteelSeries Rival 3" },
        new SteelDef { Pid = "184C", Wired = true, Face = 3, Family = "Rival3", Low = 200, High = 8500, Step = 100, Name = "SteelSeries Rival 3" },
        new SteelDef { Pid = "1830", Wired = false, Face = 3, Family = "Rival3", Low = 100, High = 18000, Step = 100, Name = "SteelSeries Rival 3 Wireless" },
        new SteelDef { Pid = "182E", Wired = true, Face = 0, Family = "Prime", Low = 50, High = 18000, Step = 50, Name = "SteelSeries Prime" },
        new SteelDef { Pid = "182A", Wired = true, Face = 0, Family = "Prime", Low = 50, High = 18000, Step = 50, Name = "SteelSeries Prime" },
        new SteelDef { Pid = "1856", Wired = true, Face = 0, Family = "Prime", Low = 50, High = 18000, Step = 50, Name = "SteelSeries Prime" },
        new SteelDef { Pid = "1832", Wired = true, Face = 0, Family = "SenseiTen", Low = 50, High = 18000, Step = 50, Name = "SteelSeries Sensei TEN" },
        new SteelDef { Pid = "1834", Wired = true, Face = 0, Family = "SenseiTen", Low = 50, High = 18000, Step = 50, Name = "SteelSeries Sensei TEN" }
    };

    public static string FindRazerName(string pid)
    {
        if (string.IsNullOrEmpty(pid)) return null;
        pid = pid.ToUpperInvariant();
        foreach (string k in Known)
        {
            string[] w = k.Split(new[] { ' ' }, 5);
            if (w[0] == pid || w[1] == pid) return "Razer " + w[4];
        }
        return null;
    }

    public static List<Mouse2> Find()
    {
        List<string> paths = Hid.Paths();
        List<Mouse2> l = new List<Mouse2>();
        foreach (string p in paths)
        {
            Match m = Regex.Match(p, @"vid_1532&pid_([0-9a-f]{4})&mi_([0-9a-f]{2})", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            string pid = m.Groups[1].Value.ToUpperInvariant();
            int face = Convert.ToInt32(m.Groups[2].Value, 16);
            if (face != (OnThree.Contains(pid) ? 3 : 0)) continue;
            foreach (string k in Known)
            {
                string[] w = k.Split(new[] { ' ' }, 5);
                if (w[0] != pid && w[1] != pid) continue;
                using (SafeFileHandle h = Hid.Open(p, false))
                    if (h.IsInvalid || Hid.Caps(h)[4] != 91) continue;
                l.Add(new Mouse2 { Name = "Razer " + w[4], Wired = w[0] == pid, tid = Convert.ToByte(w[2], 16), Highest = int.Parse(w[3]), path = p });
                break;
            }
        }
        l.AddRange(FindLogitech(paths));
        l.AddRange(FindAsus(paths));
        l.AddRange(FindSteel(paths));
        return l.GroupBy(x => x.Name).Select(g => g.OrderByDescending(x => x.Wired).First()).ToList();   // on its cable it answers there, not through the dongle
    }

    static List<Mouse2> FindAsus(List<string> paths)
    {
        List<Mouse2> found = new List<Mouse2>();
        foreach (string p in paths)
        {
            Match m = Regex.Match(p, @"vid_0b05&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            string pid = m.Groups[1].Value.ToUpperInvariant();
            AsusDef def = AsusKnown.FirstOrDefault(x => x.Pid == pid);
            if (def == null) continue;
            ushort[] cap;
            using (SafeFileHandle h = Hid.Open(p, false)) { if (h.IsInvalid) continue; cap = Hid.Caps(h); }
            if (cap[1] < 0xFF00 || cap[2] < 64 || cap[3] < 64) continue;
            found.Add(new Mouse2
            {
                Name = def.Name, Wired = def.Wired, Low = def.Low, Highest = def.High, dpiStep = def.Step,
                SupportedRates = AsusRatesDesc, CanStages = true,
                isAsus = true, asusPath = p, asusDpiCount = def.DpiCount, asusDoubleDpi = def.DoubleDpi, asusSettingsV2 = def.SettingsV2,
                asusInLen = cap[2], asusOutLen = cap[3]
            });
        }
        return found;
    }

    static List<Mouse2> FindSteel(List<string> paths)
    {
        List<Mouse2> found = new List<Mouse2>();
        foreach (string p in paths)
        {
            Match m = Regex.Match(p, @"vid_1038&pid_([0-9a-f]{4})(?:&mi_([0-9a-f]{2}))?", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            string pid = m.Groups[1].Value.ToUpperInvariant();
            int face = m.Groups[2].Success ? Convert.ToInt32(m.Groups[2].Value, 16) : 0;
            SteelDef def = SteelKnown.FirstOrDefault(x => x.Pid == pid && x.Face == face);
            if (def == null) continue;
            ushort[] cap;
            using (SafeFileHandle h = Hid.Open(p, false)) { if (h.IsInvalid) continue; cap = Hid.Caps(h); }
            if (cap[3] < 16) continue;
            found.Add(new Mouse2
            {
                Name = def.Name, Wired = def.Wired, Low = def.Low, Highest = def.High, dpiStep = def.Step,
                SupportedRates = SteelRatesDesc, CanStages = false, WriteOnly = true,
                isSteel = true, steelFamily = def.Family, steelPath = p, steelInLen = cap[2], steelOutLen = cap[3]
            });
        }
        return found;
    }

    // ---- pure static ASUS ROG / TUF parsers & builders (unit-tested)
    public static bool ParseAsusSettings(byte[] r, int dpiCount, bool doubleDpi, bool settingsV2, out List<int> stages, out int hz)
    {
        stages = new List<int>(); hz = 0;
        if (r == null || r.Length < 18 || (r[0] == 0xFF && r[1] == 0xAA)) return false;
        for (int i = 0; i < dpiCount; i++)
        {
            int raw = r[4 + i * 2] | (r[5 + i * 2] << 8);
            int dpi = raw * 50 + 50;
            if (doubleDpi) dpi *= 2;
            stages.Add(dpi);
        }
        int rIdx = settingsV2 ? (r[12] & 0x07) : (dpiCount == 2 ? (r[8] | (r[9] << 8)) : (r[12] | (r[13] << 8)));
        hz = (rIdx >= 0 && rIdx < AsusRatesAsc.Length) ? AsusRatesAsc[rIdx] : 0;
        return true;
    }

    public static byte[] BuildAsusSetDpi(int index, int dpi, bool doubleDpi)
    {
        int idpi = doubleDpi ? dpi / 2 : dpi;
        idpi = Math.Max(0, (idpi - 50) / 50);
        byte[] p = new byte[64];
        p[0] = 0x51; p[1] = 0x31; p[2] = (byte)index; p[3] = 0x00;
        p[4] = (byte)(idpi & 0xFF); p[5] = (byte)((idpi >> 8) & 0xFF);
        return p;
    }

    public static byte[] BuildAsusSetRate(int dpiCount, int hz)
    {
        int rIdx = Array.IndexOf(AsusRatesAsc, hz);
        if (rIdx < 0) return null;
        byte[] p = new byte[64];
        p[0] = 0x51; p[1] = 0x31; p[2] = (byte)dpiCount; p[3] = 0x00; p[4] = (byte)rIdx;
        return p;
    }

    byte[] AsusTalk(byte[] payload)
    {
        lock (one)
        using (LogiPipe pipe = LogiPipe.Open(asusPath, asusInLen, asusOutLen))
        {
            if (pipe == null) return null;
            byte[] q = asusOutLen == 65 ? new byte[65] : new byte[64];
            Array.Copy(payload, 0, q, asusOutLen == 65 ? 1 : 0, Math.Min(payload.Length, 64));
            pipe.Flush();
            if (!pipe.Write(q)) return null;
            byte[] r = pipe.Read(500);
            if (r == null || r.Length < 4 || (r[0] == 0xFF && r[1] == 0xAA)) return null;
            return r;
        }
    }

    // ---- pure static SteelSeries builders (rivalcfg, unit-tested)
    public static byte[] BuildSteelDpi(string family, bool wired, int dpi, int step)
    {
        dpi = Math.Max(50, Math.Min(18000, dpi));
        if (family == "AeroxCore")
        {
            int idx = Math.Max(1, Math.Min(TrueMoveCore.Length - 1, (int)Math.Round(dpi / 100.0) - 1));
            return new byte[] { 0x2D, 0x01, 0x01, TrueMoveCore[idx] };
        }
        if (family == "Aerox")
        {
            int idx = Math.Max(0, Math.Min(TrueMoveAir.Length - 1, (int)Math.Round(dpi / 100.0) - 1));
            return new byte[] { (byte)(wired ? 0x2D : 0xAD), 0x01, 0x01, TrueMoveAir[idx] };
        }
        if (family == "Rival3")
        {
            if (wired)
            {
                int idx = Math.Max(1, Math.Min(TrueMoveCore.Length - 1, (int)Math.Round(dpi / 100.0) - 1));
                return new byte[] { 0x0B, 0x00, 0x01, 0x01, TrueMoveCore[idx] };
            }
            int idxW = Math.Max(0, Math.Min(TrueMoveAir.Length - 1, (int)Math.Round(dpi / 100.0) - 1));
            return new byte[] { 0x20, 0x01, 0x01, TrueMoveAir[idxW], 0x00 };
        }
        if (family == "Prime")
        {
            int val = Math.Max(1, Math.Min(0x0168, (int)Math.Round(dpi / 50.0)));
            return new byte[] { 0x61, 0x01, 0x01, (byte)(val & 0xFF), (byte)(val >> 8) };
        }
        if (family == "SenseiTen")
        {
            int val = Math.Max(1, Math.Min(0x0168, (int)Math.Round(dpi / 50.0)));
            return new byte[] { 0x55, 0x00, 0x01, 0x01, (byte)(val & 0xFF), (byte)(val >> 8) };
        }
        return null;
    }

    public static byte[] BuildSteelRate(string family, bool wired, int hz)
    {
        int code;
        bool wlCode = !wired && (family == "Aerox" || family == "Rival3");
        if (wlCode) code = hz == 1000 ? 0x00 : hz == 500 ? 0x01 : hz == 250 ? 0x02 : hz == 125 ? 0x03 : -1;
        else code = hz == 1000 ? 0x01 : hz == 500 ? 0x02 : hz == 250 ? 0x03 : hz == 125 ? 0x04 : -1;
        if (code < 0) return null;
        if (family == "AeroxCore") return new byte[] { 0x2B, (byte)code };
        if (family == "Aerox") return new byte[] { (byte)(wired ? 0x2B : 0xAB), (byte)code };
        if (family == "Rival3") return wired ? new byte[] { 0x04, 0x00, (byte)code } : new byte[] { 0x17, (byte)code };
        if (family == "Prime") return new byte[] { 0x5D, (byte)code };
        if (family == "SenseiTen") return new byte[] { 0x54, 0x00, (byte)code };
        return null;
    }

    public static byte[] BuildSteelSave(string family, bool wired)
    {
        if (family == "AeroxCore") return new byte[] { 0x11, 0x00 };
        if (family == "Aerox") return new byte[] { (byte)(wired ? 0x11 : 0x91), 0x00 };
        if (family == "Rival3") return wired ? new byte[] { 0x09, 0x00 } : new byte[] { 0x09 };
        if (family == "Prime") return new byte[] { 0x59 };
        if (family == "SenseiTen") return new byte[] { 0x59, 0x00 };
        return null;
    }

    bool SteelSend(byte[] payload)
    {
        if (payload == null) return false;
        lock (one)
        using (LogiPipe pipe = LogiPipe.Open(steelPath, steelInLen, steelOutLen))
        {
            if (pipe == null) return false;
            byte[] q = new byte[steelOutLen];
            bool prependZero = steelOutLen == 65 || (payload.Length < steelOutLen && steelOutLen == 33);
            Array.Copy(payload, 0, q, prependZero ? 1 : 0, Math.Min(payload.Length, q.Length - (prependZero ? 1 : 0)));
            return pipe.Write(q);
        }
    }

    // ---- pure static Logitech HID++ 2.0 parsers (unit-tested)
    public static int[] ParseLogiRates(byte mask)
    {
        List<int> rates = new List<int>();
        for (int i = 0; i < 8; i++)
        {
            if (((mask >> i) & 1) == 0) continue;
            int ms = i + 1;
            if (1000 % ms == 0) rates.Add(1000 / ms);
        }
        rates.Sort();
        rates.Reverse();
        return rates.ToArray();
    }

    public static bool ParseLogiDpiList(byte[] p, out int min, out int max, out int step)
    {
        min = 0; max = 0; step = 0;
        if (p == null || p.Length < 3) return false;
        int lo = int.MaxValue, hi = 0;
        for (int i = 1; i + 1 < p.Length; i += 2)
        {
            int v = (p[i] << 8) | p[i + 1];
            if (v == 0) break;
            if (v > 0xE000) step = v - 0xE000;
            else { if (v < lo) lo = v; if (v > hi) hi = v; }
        }
        if (hi == 0 || lo == int.MaxValue) return false;
        min = lo; max = hi;
        if (step <= 0) step = 50;
        return true;
    }

    // ---- Logitech HID++ 2.0 discovery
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

    static List<Mouse2> FindLogitech(List<string> paths)
    {
        List<Mouse2> found = new List<Mouse2>();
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
            byte[] slots = isReceiver ? ((lc ?? sc).Pid == "C54F" ? new byte[] { 1 } : new byte[] { 1, 2, 3, 4, 5, 6 }) : new byte[] { 0xFF, 1, 2, 3, 4, 5, 6 };
            bool directOk = false;

            using (LogiPipe sp = sc == null ? null : LogiPipe.Open(sc.Path, sc.In, sc.Out))
            using (LogiPipe lp = lc == null ? null : LogiPipe.Open(lc.Path, lc.In, lc.Out))
            {
                if (sp == null && lp == null) continue;
                foreach (byte idx in slots)
                {
                    if (directOk) break;
                    byte[] ping = LogiSend(sp, lp, idx, 0, (byte)(0x10 | LogiMe), idx == 0xFF ? 300 : 450, 0, 0, 0x5A);
                    if (ping == null || ping.Length < 2 || ping[0] < 2) continue;
                    if (idx == 0xFF) directOk = true;
                    byte fDpi = LogiFeature(sp, lp, idx, 0x2201);
                    if (fDpi == 0) continue; // only devices with Adjustable DPI
                    byte[] listResp = LogiSend(sp, lp, idx, fDpi, (byte)((1 << 4) | LogiMe), 500, 0);
                    int minDpi, maxDpi, stepDpi;
                    if (!ParseLogiDpiList(listResp, out minDpi, out maxDpi, out stepDpi)) continue;
                    byte fRate = LogiFeature(sp, lp, idx, 0x8060);
                    int[] rates = new int[0];
                    if (fRate != 0)
                    {
                        byte[] rl = LogiSend(sp, lp, idx, fRate, (byte)((0 << 4) | LogiMe), 400);
                        if (rl != null && rl.Length >= 1) rates = ParseLogiRates(rl[0]);
                    }
                    string name = LogiName(sp, lp, idx);
                    if (string.IsNullOrEmpty(name)) name = !isReceiver && prod != "" ? prod : "Logitech G Mouse";
                    if (!name.StartsWith("Logitech", StringComparison.OrdinalIgnoreCase)) name = "Logitech " + name;
                    found.Add(new Mouse2
                    {
                        Name = name,
                        Wired = !isReceiver && idx == 0xFF,
                        Low = Math.Max(50, minDpi),
                        Highest = maxDpi,
                        SupportedRates = rates,
                        CanStages = false,
                        isLogi = true,
                        logiShortPath = sc == null ? null : sc.Path,
                        logiLongPath = lc == null ? null : lc.Path,
                        logiIdx = idx,
                        featDpi = fDpi,
                        featRate = fRate,
                        dpiStep = stepDpi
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

    // ---- Razer 90-byte feature report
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
        if (isSteel)
        {
            int[] st;
            if (!steelCache.TryGetValue(Name, out st)) steelCache[Name] = st = new[] { 800, 1000 };
            return new MouseState { Dpi = st[0], Hz = st[1], Stage = -1 };
        }
        if (isAsus)
        {
            int preset = 0;
            byte[] prof = AsusTalk(new byte[] { 0x12, 0x00 });
            if (prof != null && prof.Length > 11 && prof[11] > 0) preset = prof[11] - 1;
            byte[] raw = AsusTalk(new byte[] { 0x12, 0x04, 0x00 });
            List<int> stages; int hz;
            if (!ParseAsusSettings(raw, asusDpiCount, asusDoubleDpi, asusSettingsV2, out stages, out hz) || stages.Count == 0) return null;
            int idx = Math.Max(0, Math.Min(stages.Count - 1, preset));
            return new MouseState { Dpi = stages[idx], Hz = hz, Stage = idx, Stages = stages, Numbers = Enumerable.Range(1, stages.Count).ToList() };
        }
        if (isLogi)
        {
            byte[] d = LogiCall(featDpi, 2, 500, 0);
            if (d == null || d.Length < 3) return null;
            int dpi = (d[1] << 8) | d[2];
            if (dpi < Low || dpi > Highest) return null;
            int hz = 0;
            if (featRate != 0)
            {
                byte[] r = LogiCall(featRate, 1, 400, 0);
                if (r != null && r.Length >= 1 && r[0] > 0 && 1000 % r[0] == 0) hz = 1000 / r[0];
            }
            return new MouseState { Dpi = dpi, Hz = hz, Stage = -1 };
        }
        byte[] rd = Talk(7, 4, 0x85, 0); if (rd == null) return null; MouseState s = new MouseState { Dpi = rd[1] << 8 | rd[2], Stage = -1 }; if (s.Dpi < Low || s.Dpi > Highest) return null;
        byte[] rr = Talk(1, 0, 0x85); int at = rr == null ? -1 : Array.IndexOf(Codes, rr[0]); s.Hz = at < 0 ? 0 : Rates[at];
        byte[] g = Talk(0x26, 4, 0x86, 1);
        if (g != null && g[2] >= 1 && g[2] <= MostStages) for (int i = 0; i < g[2]; i++) { int o = 3 + 7 * i, v = g[o + 1] << 8 | g[o + 2]; if (v < Low || v > Highest) { s.Stages.Clear(); s.Numbers.Clear(); break; } s.Stages.Add(v); s.Numbers.Add(g[o]); if (g[o] == g[1]) s.Stage = i; }
        return s;
    }

    static bool Fits(int v, int low, int most) { return v >= low && v <= most; }

    public bool SetDpi(int v)   // checked by asking again. Razer's 1 stores it in the mouse, with 0 it was gone after sleep
    {
        if (!Fits(v, Low, Highest)) return false;
        if (isSteel)
        {
            v = Math.Max(Low, Math.Min(Highest, (int)Math.Round(v / (double)dpiStep) * dpiStep));
            if (!SteelSend(BuildSteelDpi(steelFamily, Wired, v, dpiStep))) return false;
            SteelSend(BuildSteelSave(steelFamily, Wired));
            int[] st; if (!steelCache.TryGetValue(Name, out st)) steelCache[Name] = st = new[] { v, 1000 }; else st[0] = v;
            return true;
        }
        if (isAsus)
        {
            if (dpiStep > 1) v = Math.Max(Low, Math.Min(Highest, (int)Math.Round(v / (double)dpiStep) * dpiStep));
            MouseState cur = Read();
            int idx = cur != null && cur.Stage >= 0 ? cur.Stage : 0;
            if (AsusTalk(BuildAsusSetDpi(idx, v, asusDoubleDpi)) == null) return false;
            AsusTalk(new byte[] { 0x50, 0x03 });
            MouseState chk = Read();
            return chk != null && chk.Dpi == v;
        }
        byte a = (byte)(v >> 8), b = (byte)v;
        if (isLogi)
        {
            if (dpiStep > 1) v = Math.Max(Low, Math.Min(Highest, (int)Math.Round(v / (double)dpiStep) * dpiStep));
            a = (byte)(v >> 8); b = (byte)v;
            if (LogiCall(featDpi, 3, 500, 0, a, b) == null) return false;
            byte[] chk = LogiCall(featDpi, 2, 500, 0);
            return chk != null && chk.Length >= 3 && ((chk[1] << 8) | chk[2]) == v;
        }
        if (Talk(7, 4, 5, 1, a, b, a, b, 0, 0) == null) return false;
        byte[] d = Talk(7, 4, 0x85, 0);
        return d != null && (d[1] << 8 | d[2]) == v;
    }

    public bool SetRate(int hz)
    {
        if (isSteel)
        {
            if (!SupportedRates.Contains(hz) || !SteelSend(BuildSteelRate(steelFamily, Wired, hz))) return false;
            SteelSend(BuildSteelSave(steelFamily, Wired));
            int[] st; if (!steelCache.TryGetValue(Name, out st)) steelCache[Name] = st = new[] { 800, hz }; else st[1] = hz;
            return true;
        }
        if (isAsus)
        {
            byte[] cmd = BuildAsusSetRate(asusDpiCount, hz);
            if (cmd == null || AsusTalk(cmd) == null) return false;
            AsusTalk(new byte[] { 0x50, 0x03 });
            MouseState chk = Read();
            return chk != null && chk.Hz == hz;
        }
        if (isLogi)
        {
            if (featRate == 0 || !SupportedRates.Contains(hz) || 1000 % hz != 0) return false;
            byte ms = (byte)(1000 / hz);
            if (LogiCall(featRate, 2, 500, ms) == null) return false;
            byte[] r = LogiCall(featRate, 1, 400, 0);
            return r != null && r.Length >= 1 && r[0] == ms;
        }
        int at = Array.IndexOf(Rates, hz);
        if (at < 0 || Talk(1, 0, 5, Codes[at]) == null) return false;
        byte[] rr = Talk(1, 0, 0x85);
        return rr != null && rr[0] == Codes[at];
    }

    public bool SetStages(List<int> dpi, List<int> numbers, int active)   // kept in the mouse, for the DPI button. Razer & ASUS
    {
        if (isAsus)
        {
            if (dpi.Count < 1 || dpi.Count > asusDpiCount || dpi.Any(v => !Fits(v, Low, Highest))) return false;
            for (int i = 0; i < dpi.Count; i++)
                if (AsusTalk(BuildAsusSetDpi(i, dpi[i], asusDoubleDpi)) == null) return false;
            AsusTalk(new byte[] { 0x50, 0x03 });
            MouseState chk = Read();
            return chk != null && chk.Stages.Take(dpi.Count).SequenceEqual(dpi);
        }
        if (!CanStages || dpi.Count < 1 || dpi.Count > MostStages || active < 0 || active >= dpi.Count || numbers.Count != dpi.Count || dpi.Any(v => !Fits(v, Low, Highest))) return false;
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
