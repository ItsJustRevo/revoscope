// RevoScope - USB and wireless headset hardware controls (sidetone, auto-shutoff, EQ preset, mic noise filter, ChatMix).
// Covers Audeze Maxwell / Maxwell 2, SteelSeries Arctis Nova 7 / 7+ / Nova 5 / Nova Pro Wireless,
// Logitech G (G533, G535, G633, G635, G933, G935, G733), Corsair VOID / HS70, and HyperX Cloud 3 wired.
// Rewritten in C# from Sapd/HeadsetControl (GPL-3.0, https://github.com/Sapd/HeadsetControl). See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

class Headset
{
    public string Id, Name, Brand, Path, Vid, Pid;
    public int Face;
    public bool Online = true;
    public bool CanSidetone, CanInactive, CanEq, CanNoiseFilter, CanChatMix;
    public int Sidetone = -1;       // 0..100, or -1 if write-only / unknown
    public int SidetoneMax = 31;    // Audeze max level
    public int Inactive = -1;       // minutes (0 = Off), or -1 if write-only / unknown
    public int[] InactiveChoices = new int[0];
    public int Eq = -1;             // 0-based preset index, or -1 if write-only / unknown
    public string[] EqNames = new string[0];
    public int NoiseFilter = -1;    // 0 = Off, 1 = Low, 2 = High, or -1 if unknown
    public int ChatMix = -1;        // 0..100 (50 = balanced), or -1 if unknown
}

static class Headsets
{
    static readonly object gate = new object();
    static Headset cached;
    static int cachedAt;
    const int CacheMs = 10000;

    static readonly string[] AudezePids = { "4B18", "4B19", "4B28", "4B29", "4BA9", "4B1A", "4B1E", "4B2A" };
    static readonly int[] AudezeIdle = { 0, 5, 10, 15, 30, 45, 60, 90, 120, 240, 360 };
    static readonly string[] AudezeEqNames = { "Audeze", "Treble Boost", "Bass Boost", "Immersive", "Competition", "Footsteps", "EQ1", "EQ2", "EQ3", "EQ4" };

    static readonly string[] Nova7Pids = { "2202", "22A1", "227E", "2206", "2258", "229E", "22AD", "223A", "22A9", "227A", "22A4", "22A5" };
    static readonly string[] Arctis7pPids = { "220E", "2212", "2216", "2236" };
    static readonly string[] Nova5Pids = { "2232", "2253" };
    static readonly string[] NovaProPids = { "12E0", "12E5" };
    static readonly int[] SteelIdle = { 0, 5, 10, 15, 30, 45, 60, 90 };
    static readonly int[] NovaProIdle = { 0, 1, 5, 10, 15, 30, 60 };
    static readonly string[] SteelEqNames = { "Flat", "Bass", "Focus", "Smiley" };

    static readonly string[] Logi633Pids = { "0A5C", "0A89", "0A5B", "0A87", "0AB5", "0AFE", "0B1F" };
    static readonly int[] G535Idle = { 0, 5, 10, 15, 30, 60 };

    static readonly string[] CorsairVoidPids =
    {
        "1B1C", "1B27", "0A14", "0A16", "0A17", "0A1D", "0A1A",
        "1B2A", "1B23", "1B29", "0A55", "0A51", "0A52", "0A38",
        "0A4F", "0A2B", "0A75", "0A56"
    };

    static readonly string[] HyperXCloud3Pids = { "089D", "03CC" };

    // Audeze protocol constants
    const int AudezeMsgSize = 62;
    const byte AudezeOutId = 0x06, AudezeInId = 0x07, AudezeRoute = 0x80;
    const byte AudezeMarker = 0x05, AudezeReq = 0x5A, AudezeResp = 0x5B;
    const byte KeyEq = 0x00, KeyNoise = 0x24, KeySideLevel = 0x2C, KeySideMax = 0x2D;
    const byte ParamIdle = 0x01, ParamSideOn = 0x07, ParamChatMix = 0x0B;

    // SteelSeries EQ preset bands (10 bands)
    static readonly byte[][] Nova7EqBands =
    {
        new byte[] { 0x14, 0x14, 0x14, 0x14, 0x14, 0x14, 0x14, 0x14, 0x14, 0x14 }, // Flat
        new byte[] { 0x1B, 0x1C, 0x16, 0x11, 0x11, 0x12, 0x12, 0x12, 0x12, 0x1F }, // Bass
        new byte[] { 0x14, 0x14, 0x14, 0x16, 0x1A, 0x1C, 0x1A, 0x16, 0x14, 0x14 }, // Focus
        new byte[] { 0x1A, 0x17, 0x11, 0x0C, 0x0C, 0x0F, 0x17, 0x1A, 0x1C, 0x1B }  // Smiley
    };
    static readonly byte[][] Arctis7pEqBands =
    {
        new byte[] { 0x18, 0x18, 0x18, 0x18, 0x18, 0x18, 0x18, 0x18, 0x18, 0x18 }, // Flat
        new byte[] { 0x1F, 0x20, 0x1A, 0x15, 0x15, 0x16, 0x16, 0x16, 0x16, 0x23 }, // Bass
        new byte[] { 0x1E, 0x1B, 0x15, 0x10, 0x10, 0x13, 0x1B, 0x1E, 0x20, 0x1F }, // Focus
        new byte[] { 0x0E, 0x16, 0x11, 0x13, 0x20, 0x24, 0x1F, 0x11, 0x18, 0x11 }  // Smiley
    };

    // ---- Pure static protocol builders / parsers (unit-tested)
    public static byte[] BuildAudezeMessage(byte type, byte[] body)
    {
        byte[] m = new byte[4 + body.Length];
        m[0] = AudezeMarker; m[1] = type;
        m[2] = (byte)(body.Length & 0xFF); m[3] = (byte)(body.Length >> 8);
        Array.Copy(body, 0, m, 4, body.Length);
        return m;
    }

    public static List<byte[]> BuildAudezeReports(byte[] message)
    {
        List<byte[]> list = new List<byte[]>();
        const int maxFrag = AudezeMsgSize - 3;
        for (int off = 0; off < message.Length; off += maxFrag)
        {
            int len = Math.Min(maxFrag, message.Length - off);
            byte[] r = new byte[AudezeMsgSize];
            r[0] = AudezeOutId; r[1] = (byte)len; r[2] = AudezeRoute;
            Array.Copy(message, off, r, 3, len);
            list.Add(r);
        }
        return list;
    }

    public static byte[] ExtractAudezeMessage(List<byte> stream)
    {
        while (stream.Count > 0)
        {
            if (stream[0] != AudezeMarker) { stream.RemoveAt(0); continue; }
            if (stream.Count < 4) return null;
            int size = 4 + (stream[2] | (stream[3] << 8));
            if (size > 1024) { stream.RemoveAt(0); continue; }
            if (stream.Count < size) return null;
            byte[] msg = stream.GetRange(0, size).ToArray();
            stream.RemoveRange(0, size);
            return msg;
        }
        return null;
    }

    public static byte[] BuildAudezeIdlePayload(int minutes)
    {
        ushort secs = minutes <= 0 ? (ushort)0 : (ushort)(Math.Min(minutes, 360) * 60);
        byte en = secs > 0 ? (byte)1 : (byte)0;
        byte lo = (byte)(secs & 0xFF);
        byte hi = (byte)(secs >> 8);
        return new byte[] { en, 0x00, lo, hi, en, 0x00, lo, hi };
    }

    public static int EqPresetToDevice(int idx)
    {
        if (idx < 0 || idx >= AudezeEqNames.Length) return -1;
        return idx + 1;
    }

    public static int EqDeviceToPreset(int val)
    {
        if (val < 1 || val > AudezeEqNames.Length) return -1;
        return val - 1;
    }

    public static byte[] BuildSteelSeriesSidetone(string pid, int pct)
    {
        pct = Math.Max(0, Math.Min(100, pct));
        if (Nova5Pids.Contains(pid)) return new byte[] { 0x00, 0x39, (byte)Math.Round(pct * 10.0 / 100.0) };
        if (NovaProPids.Contains(pid)) return new byte[] { 0x06, 0x39, (byte)Math.Round(pct * 3.0 / 100.0) };
        return new byte[] { 0x00, 0x39, (byte)Math.Round(pct * 3.0 / 100.0) };
    }

    public static byte[] BuildSteelSeriesIdle(string pid, int mins)
    {
        mins = Math.Max(0, Math.Min(90, mins));
        if (NovaProPids.Contains(pid))
        {
            int idx = Array.IndexOf(NovaProIdle, mins);
            if (idx < 0) idx = 0;
            return new byte[] { 0x06, 0xC1, (byte)idx };
        }
        return new byte[] { 0x00, 0xA3, (byte)mins };
    }

    public static byte[] BuildSteelSeriesEq(string pid, int idx)
    {
        if (idx < 0 || idx >= SteelEqNames.Length) return null;
        if (NovaProPids.Contains(pid)) return new byte[] { 0x06, 0x2E, (byte)idx };
        byte[] bands = Arctis7pPids.Contains(pid) ? Arctis7pEqBands[idx] : Nova7EqBands[idx];
        byte[] cmd = new byte[bands.Length + 3];
        cmd[0] = 0x00; cmd[1] = 0x33;
        Array.Copy(bands, 0, cmd, 2, bands.Length);
        cmd[cmd.Length - 1] = 0x00;
        return cmd;
    }

    public static byte[] BuildLogitechSidetone(string pid, int pct)
    {
        pct = Math.Max(0, Math.Min(100, pct));
        if (pid == "0A66") return new byte[] { 0x11, 0xFF, 0x04, 0x0E, 0xFF, 0x05, 0x01, 0x04, 0x00, (byte)(pct == 0 ? 0 : 200 + Math.Round(pct * 55.0 / 100.0)) };
        if (pid == "0AC4") return new byte[] { 0x11, 0xFF, 0x04, 0x1D, (byte)pct };
        return new byte[] { 0x11, 0xFF, 0x07, 0x1A, (byte)pct };
    }

    public static byte[] BuildLogitechIdle(int mins)
    {
        return new byte[] { 0x11, 0xFF, 0x05, 0x2D, (byte)Math.Max(0, Math.Min(60, mins)) };
    }

    public static byte[] BuildCorsairSidetone(int pct)
    {
        pct = Math.Max(0, Math.Min(100, pct));
        byte val = (byte)(pct == 0 ? 200 : 200 + (int)Math.Round(pct * 55.0 / 100.0));
        return new byte[] { 0xFF, 0x0B, 0x00, 0xFF, 0x04, 0x0E, 0xFF, 0x05, 0x01, 0x04, 0x00, val };
    }

    public static byte[] BuildHyperXCloud3Sidetone(int pct)
    {
        byte[] cmd = new byte[62];
        cmd[0] = 0x20; cmd[1] = 0x86; cmd[2] = pct > 0 ? (byte)1 : (byte)0;
        return cmd;
    }

    // ---- Discovery & cached state
    public static Headset Current(bool fresh)
    {
        lock (gate)
        {
            if (!fresh && cached != null && unchecked(Environment.TickCount - cachedAt) < CacheMs)
                return cached;
            Headset h = Find();
            if (h != null && h.Brand == "Audeze") RefreshAudeze(h);
            cached = h;
            cachedAt = Environment.TickCount;
            return h;
        }
    }

    static Headset Find()
    {
        List<Headset> list = new List<Headset>();
        foreach (string path in Hid.Paths())
        {
            Match m = Regex.Match(path, @"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})(?:&mi_([0-9a-f]{2}))?", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            string vid = m.Groups[1].Value.ToUpperInvariant();
            string pid = m.Groups[2].Value.ToUpperInvariant();
            int face = m.Groups[3].Success ? Convert.ToInt32(m.Groups[3].Value, 16) : 0;

            if (vid == "3329" && AudezePids.Contains(pid))
            {
                ushort[] c = CapsOf(path);
                if (c != null && c[1] == 0xFF13 && c[0] == 1 && c[2] == 62 && c[3] == 62)
                {
                    bool m2 = pid == "4B28" || pid == "4B29" || pid == "4BA9" || pid == "4B2A";
                    list.Add(new Headset { Id = "audeze:" + pid, Brand = "Audeze", Name = m2 ? "Audeze Maxwell 2" : "Audeze Maxwell", Path = path, Vid = vid, Pid = pid, Face = face, CanSidetone = true, CanInactive = true, CanEq = true, CanNoiseFilter = true, CanChatMix = true, InactiveChoices = AudezeIdle, EqNames = AudezeEqNames });
                }
            }
            else if (vid == "1038" && (Nova7Pids.Contains(pid) || Arctis7pPids.Contains(pid) || Nova5Pids.Contains(pid) || NovaProPids.Contains(pid)))
            {
                ushort[] c = CapsOf(path);
                if (c == null) continue;
                bool pro = NovaProPids.Contains(pid);
                if (pro && (face != 4 || c[3] < 31)) continue;
                if (!pro && (face != 3 || c[1] != 0xFFC0 || c[0] != 1)) continue;
                string name = pro ? "SteelSeries Arctis Nova Pro Wireless"
                            : Nova5Pids.Contains(pid) ? "SteelSeries Arctis Nova 5"
                            : Arctis7pPids.Contains(pid) ? "SteelSeries Arctis 7+"
                            : "SteelSeries Arctis Nova 7";
                list.Add(new Headset { Id = "steelseries:" + pid, Brand = "SteelSeries", Name = name, Path = path, Vid = vid, Pid = pid, Face = face, CanSidetone = true, CanInactive = true, CanEq = !Nova5Pids.Contains(pid), InactiveChoices = pro ? NovaProIdle : SteelIdle, EqNames = Nova5Pids.Contains(pid) ? new string[0] : SteelEqNames });
            }
            else if (vid == "046D" && (pid == "0A66" || pid == "0AC4" || Logi633Pids.Contains(pid)))
            {
                ushort[] c = CapsOf(path);
                if (c == null || c[1] != 0xFF43 || c[0] != 0x0202 || c[3] < 20) continue;
                string name = pid == "0A66" ? "Logitech G533" : pid == "0AC4" ? "Logitech G535" : (pid == "0AB5" || pid == "0AFE" || pid == "0B1F") ? "Logitech G733" : "Logitech G Headset";
                list.Add(new Headset { Id = "logitech:" + pid, Brand = "Logitech", Name = name, Path = path, Vid = vid, Pid = pid, Face = face, CanSidetone = true, CanInactive = pid == "0AC4", InactiveChoices = pid == "0AC4" ? G535Idle : new int[0] });
            }
            else if (vid == "1B1C" && CorsairVoidPids.Contains(pid))
            {
                ushort[] c = CapsOf(path);
                if (c == null || c[1] != 0xFF00 || c[0] != 1 || c[4] < 12) continue;
                list.Add(new Headset { Id = "corsair:" + pid, Brand = "Corsair", Name = "Corsair Wireless Headset", Path = path, Vid = vid, Pid = pid, Face = face, CanSidetone = true });
            }
            else if (vid == "03F0" && HyperXCloud3Pids.Contains(pid))
            {
                ushort[] c = CapsOf(path);
                if (c == null || c[4] < 62) continue;
                list.Add(new Headset { Id = "hyperx:" + pid, Brand = "HyperX", Name = "HyperX Cloud 3", Path = path, Vid = vid, Pid = pid, Face = face, CanSidetone = true });
            }
        }
        return list.FirstOrDefault();
    }

    static ushort[] CapsOf(string path)
    {
        using (SafeFileHandle h = Hid.Open(path, false))
        {
            if (h.IsInvalid) return null;
            return Hid.Caps(h);
        }
    }

    // ---- Audeze Maxwell / Maxwell 2 I/O
    static byte[] AudezeRequest(SafeFileHandle h, byte[] body, Func<byte[], bool> match, int attempts)
    {
        List<byte[]> reports = BuildAudezeReports(BuildAudezeMessage(AudezeReq, body));
        for (int a = 0; a < attempts; a++)
        {
            foreach (byte[] rep in reports)
            {
                int wrote;
                if (!Hid.WriteFile(h, rep, rep.Length, out wrote, IntPtr.Zero)) return null;
            }
            List<byte> stream = new List<byte>();
            int end = Environment.TickCount + 1250;
            while (unchecked(end - Environment.TickCount) > 0)
            {
                Thread.Sleep(50);
                byte[] r = new byte[AudezeMsgSize];
                r[0] = AudezeInId;
                if (!Hid.HidD_GetInputReport(h, r, r.Length)) return null;
                int len = r[1];
                if (len > 0 && len <= AudezeMsgSize - 3)
                    for (int i = 0; i < len; i++) stream.Add(r[3 + i]);
                byte[] msg;
                while ((msg = ExtractAudezeMessage(stream)) != null)
                    if (match(msg)) return msg;
            }
        }
        return null;
    }

    static bool IsResp(byte[] m, byte c0, byte c1)
    {
        return m.Length >= 6 && m[1] == AudezeResp && m[4] == c0 && m[5] == c1;
    }

    static int? AudezeReadKey(SafeFileHandle h, byte key)
    {
        byte[] m = AudezeRequest(h, new byte[] { 0x01, 0x09, key, 0x00 }, x => IsResp(x, 0x01, 0x09) && x.Length >= 10 && x[6] == key && x[7] == 0x00, 3);
        if (m == null || m[8] != 0x00) return null;
        return m[9];
    }

    static bool AudezeWriteKey(SafeFileHandle h, byte key, byte val)
    {
        // Writes are sent strictly ONCE
        byte[] m = AudezeRequest(h, new byte[] { 0x00, 0x09, key, 0x00, val }, x => IsResp(x, 0x00, 0x09) && x.Length >= 9 && x[6] == key && x[7] == 0x00, 1);
        return m != null;
    }

    static int? AudezeReadParam(SafeFileHandle h, byte param)
    {
        byte[] m = AudezeRequest(h, new byte[] { 0x83, 0x2C, param, 0x00 }, x => IsResp(x, 0x83, 0x2C) && x.Length >= 10 && x[7] == param && x[8] == 0x00, 3);
        if (m == null || m[6] != 0x00) return null;
        return m[9];
    }

    static bool AudezeWriteParam(SafeFileHandle h, byte param, byte[] val)
    {
        byte[] body = new byte[4 + val.Length];
        body[0] = 0x82; body[1] = 0x2C; body[2] = param; body[3] = 0x00;
        Array.Copy(val, 0, body, 4, val.Length);
        // Writes are sent strictly ONCE (sidetone enable parameter toggles regardless of value!)
        byte[] m = AudezeRequest(h, body, x => IsResp(x, 0x82, 0x2C) && x.Length >= 9 && x[7] == param && x[8] == 0x00, 1);
        return m != null && m[6] == 0x00;
    }

    static void RefreshAudeze(Headset hs)
    {
        using (SafeFileHandle h = Hid.Open(hs.Path, true))
        {
            if (h.IsInvalid) { hs.Online = false; return; }
            int? eq = AudezeReadKey(h, KeyEq);
            if (!eq.HasValue)
            {
                // Headset is off or asleep — stop early so we don't block on 5 sequential timeouts
                hs.Online = false;
                return;
            }
            hs.Online = true;
            hs.Eq = EqDeviceToPreset(eq.Value);
            int? nf = AudezeReadKey(h, KeyNoise);
            if (nf.HasValue && nf.Value <= 2) hs.NoiseFilter = nf.Value;
            int? max = AudezeReadKey(h, KeySideMax);
            hs.SidetoneMax = (max.HasValue && max.Value > 0) ? max.Value : 31;
            int? sideOn = AudezeReadParam(h, ParamSideOn);
            int? sideLvl = AudezeReadKey(h, KeySideLevel);
            if (sideOn.HasValue && sideLvl.HasValue)
                hs.Sidetone = sideOn.Value == 0 ? 0 : (int)Math.Max(0, Math.Min(100, Math.Round(sideLvl.Value * 100.0 / hs.SidetoneMax)));
            int? cm = AudezeReadParam(h, ParamChatMix);
            if (cm.HasValue) hs.ChatMix = Math.Max(0, Math.Min(20, cm.Value)) * 5;
        }
    }

    // ---- Write operations (thread-safe, invalidates cache)
    static void Invalidate() { cached = null; }

    static bool WriteReport(string path, byte[] data, bool feature)
    {
        using (SafeFileHandle h = Hid.Open(path, true))
        {
            if (h.IsInvalid) return false;
            ushort[] c = Hid.Caps(h);
            int len = feature ? c[4] : c[3];
            if (len <= 0) return false;
            byte[] b = new byte[Math.Max(len, data.Length)];
            Array.Copy(data, b, data.Length);
            if (feature) return Hid.HidD_SetFeature(h, b, b.Length);
            int wrote;
            return Hid.WriteFile(h, b, Math.Min(len, b.Length), out wrote, IntPtr.Zero);
        }
    }

    public static bool SetSidetone(Headset hs, int pct, out string err)
    {
        err = "";
        if (hs == null || !hs.CanSidetone) { err = "Sidetone isn't supported on this headset."; return false; }
        pct = Math.Max(0, Math.Min(100, pct));
        lock (gate)
        {
            Invalidate();
            if (hs.Brand == "Audeze")
            {
                using (SafeFileHandle h = Hid.Open(hs.Path, true))
                {
                    if (h.IsInvalid) { err = "Couldn't open the headset."; return false; }
                    bool wantOn = pct > 0;
                    int? cur = AudezeReadParam(h, ParamSideOn);
                    if (!cur.HasValue) { err = "Headset didn't answer. Is it turned on?"; return false; }
                    // CRITICAL: writing PARAM_SIDETONE_ENABLED toggles it regardless of value, so only write if state differs!
                    if ((cur.Value != 0) != wantOn)
                    {
                        if (!AudezeWriteParam(h, ParamSideOn, new byte[] { wantOn ? (byte)1 : (byte)0 }))
                        { err = "Couldn't switch sidetone."; return false; }
                    }
                    if (wantOn)
                    {
                        int max = hs.SidetoneMax > 0 ? hs.SidetoneMax : 31;
                        byte raw = (byte)Math.Max(1, Math.Min(max, (int)Math.Round(pct * max / 100.0)));
                        if (!AudezeWriteKey(h, KeySideLevel, raw)) { err = "Couldn't set sidetone level."; return false; }
                    }
                    hs.Sidetone = pct;
                    return true;
                }
            }
            byte[] cmd; bool feat = false;
            if (hs.Brand == "SteelSeries") cmd = BuildSteelSeriesSidetone(hs.Pid, pct);
            else if (hs.Brand == "Logitech") cmd = BuildLogitechSidetone(hs.Pid, pct);
            else if (hs.Brand == "Corsair") { cmd = BuildCorsairSidetone(pct); feat = true; }
            else { cmd = BuildHyperXCloud3Sidetone(pct); feat = true; }
            if (!WriteReport(hs.Path, cmd, feat)) { err = "Couldn't reach the headset."; return false; }
            if (hs.Brand == "SteelSeries") WriteReport(hs.Path, hs.Pid == "227E" || Arctis7pPids.Contains(hs.Pid) || Nova5Pids.Contains(hs.Pid) ? new byte[] { 0x00, 0x09 } : new byte[] { 0x06, 0x09 }, false);
            hs.Sidetone = pct;
            return true;
        }
    }

    public static bool SetInactive(Headset hs, int minutes, out string err)
    {
        err = "";
        if (hs == null || !hs.CanInactive) { err = "Auto-shutoff isn't supported on this headset."; return false; }
        lock (gate)
        {
            Invalidate();
            if (hs.Brand == "Audeze")
            {
                using (SafeFileHandle h = Hid.Open(hs.Path, true))
                {
                    if (h.IsInvalid) { err = "Couldn't open the headset."; return false; }
                    if (!AudezeWriteParam(h, ParamIdle, BuildAudezeIdlePayload(minutes)))
                    { err = "Headset didn't answer. Is it turned on?"; return false; }
                    hs.Inactive = minutes;
                    return true;
                }
            }
            byte[] cmd = hs.Brand == "SteelSeries" ? BuildSteelSeriesIdle(hs.Pid, minutes) : BuildLogitechIdle(minutes);
            if (!WriteReport(hs.Path, cmd, false)) { err = "Couldn't reach the headset."; return false; }
            if (hs.Brand == "SteelSeries") WriteReport(hs.Path, NovaProPids.Contains(hs.Pid) ? new byte[] { 0x06, 0x09 } : new byte[] { 0x00, 0x09 }, false);
            hs.Inactive = minutes;
            return true;
        }
    }

    public static bool SetEq(Headset hs, int idx, out string err)
    {
        err = "";
        if (hs == null || !hs.CanEq || idx < 0 || idx >= hs.EqNames.Length) { err = "EQ preset isn't supported on this headset."; return false; }
        lock (gate)
        {
            Invalidate();
            if (hs.Brand == "Audeze")
            {
                using (SafeFileHandle h = Hid.Open(hs.Path, true))
                {
                    if (h.IsInvalid) { err = "Couldn't open the headset."; return false; }
                    if (!AudezeWriteKey(h, KeyEq, (byte)EqPresetToDevice(idx)))
                    { err = "Headset didn't answer. Is it turned on?"; return false; }
                    hs.Eq = idx;
                    return true;
                }
            }
            byte[] cmd = BuildSteelSeriesEq(hs.Pid, idx);
            if (cmd == null || !WriteReport(hs.Path, cmd, false)) { err = "Couldn't reach the headset."; return false; }
            WriteReport(hs.Path, NovaProPids.Contains(hs.Pid) ? new byte[] { 0x06, 0x09 } : new byte[] { 0x00, 0x09 }, false);
            hs.Eq = idx;
            return true;
        }
    }

    public static bool SetNoiseFilter(Headset hs, int level, out string err)
    {
        err = "";
        if (hs == null || !hs.CanNoiseFilter || level < 0 || level > 2) { err = "Noise filter isn't supported on this headset."; return false; }
        lock (gate)
        {
            Invalidate();
            using (SafeFileHandle h = Hid.Open(hs.Path, true))
            {
                if (h.IsInvalid) { err = "Couldn't open the headset."; return false; }
                if (!AudezeWriteKey(h, KeyNoise, (byte)level))
                { err = "Headset didn't answer. Is it turned on?"; return false; }
                hs.NoiseFilter = level;
                return true;
            }
        }
    }
}
