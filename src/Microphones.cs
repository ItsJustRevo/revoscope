// RevoScope - USB microphone hardware controls (HyperX QuadCast S / DuoCast LEDs, Shure MV7+ / MV6 / MVX2U gain, mute & HPF).
// Rewritten in C# from OpenRGB (GPL-2.0-or-later, https://gitlab.com/CalcProgrammer1/OpenRGB)
// and Humblemonk/shurectl (GPL-3.0, https://github.com/Humblemonk/shurectl). See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

class UsbMic
{
    public string Id, Name, Brand, Path, Vid, Pid;
    public int InLen, OutLen, FeatLen;
    public bool CanLed, CanGain, CanMute, CanHpf;
    public int LedPreset = -1;      // 0..7 in Microphones.LedNames
    public int Gain = -1, MaxGain = 36;
    public bool? Muted;
    public int Hpf = -1;            // 0 = Off, 1 = 75 Hz, 2 = 150 Hz
}

static class Microphones
{
    static readonly object gate = new object();
    static UsbMic cached;
    static int cachedAt;
    const int CacheMs = 10000;
    static byte shureSeq;

    public static readonly string[] LedNames = { "Off", "Warm White", "Red", "Blue", "Green", "Purple", "Cyan", "Amber" };
    public static readonly byte[][] LedColors =
    {
        new byte[] { 0x00, 0x00, 0x00 }, // Off
        new byte[] { 0xFF, 0xDC, 0xB4 }, // Warm White
        new byte[] { 0xFF, 0x20, 0x20 }, // Red
        new byte[] { 0x28, 0x80, 0xFF }, // Blue
        new byte[] { 0x20, 0xE0, 0x60 }, // Green
        new byte[] { 0xA0, 0x30, 0xFF }, // Purple
        new byte[] { 0x20, 0xE0, 0xF0 }, // Cyan
        new byte[] { 0xFF, 0xA0, 0x10 }  // Amber
    };
    public static readonly string[] HpfNames = { "Off", "75 Hz", "150 Hz" };

    static readonly Dictionary<string, int> ledCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    static readonly string[] QuadCastHpPids = { "0F8B", "068C", "0294", "028C", "048C", "0D8B" };
    static readonly string[] ShurePids = { "1013", "1033", "1026", "1035", "1019" };

    // ---- Pure static HyperX QuadCast S / DuoCast builders (OpenRGB, unit-tested)
    public static byte[] BuildQuadCastDirect(byte r, byte g, byte b)
    {
        byte[] buf = new byte[65];
        buf[1] = 0x81; buf[2] = r; buf[3] = g; buf[4] = b;
        buf[5] = 0x81; buf[6] = r; buf[7] = g; buf[8] = b;
        return buf;
    }

    public static byte[] BuildQuadCastReg(byte reg, byte p1, byte p2)
    {
        byte[] buf = new byte[65];
        buf[1] = 0x04; buf[2] = reg; buf[8] = p1; buf[9] = p2;
        return buf;
    }

    // ---- Pure static Shure framing & CRC-16/ANSI (shurectl, unit-tested)
    public static ushort ShureCrc16(byte[] data, int off, int len)
    {
        ushort crc = 0x0000;
        for (int i = off; i < off + len; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++)
            {
                if ((crc & 1) != 0) crc = (ushort)((crc >> 1) ^ 0xA001);
                else crc >>= 1;
            }
        }
        return crc;
    }

    public static byte[] BuildShurePacket(byte seq, byte hdrConst, byte[] cmd, byte[] payload)
    {
        int plen = payload == null ? 0 : payload.Length;
        byte dataLen = (byte)(3 + plen + 2);
        byte[] inner = new byte[8 + 3 + plen];
        inner[0] = 0x11; inner[1] = 0x22; inner[2] = seq; inner[3] = hdrConst; inner[4] = 0x08;
        inner[5] = dataLen; inner[6] = 0x70; inner[7] = dataLen;
        Array.Copy(cmd, 0, inner, 8, 3);
        if (plen > 0) Array.Copy(payload, 0, inner, 11, plen);
        ushort crc = ShureCrc16(inner, 0, inner.Length);
        byte[] pkt = new byte[64];
        pkt[0] = 0x01;
        pkt[1] = (byte)(inner.Length + 2);
        Array.Copy(inner, 0, pkt, 2, inner.Length);
        pkt[2 + inner.Length] = (byte)(crc >> 8);
        pkt[3 + inner.Length] = (byte)(crc & 0xFF);
        return pkt;
    }

    // ---- Discovery & cached state
    public static UsbMic Current(bool fresh)
    {
        lock (gate)
        {
            if (!fresh && cached != null && unchecked(Environment.TickCount - cachedAt) < CacheMs)
                return cached;
            UsbMic m = Find();
            if (m != null && m.Brand == "Shure") RefreshShure(m);
            cached = m;
            cachedAt = Environment.TickCount;
            return m;
        }
    }

    static UsbMic Find()
    {
        foreach (string path in Hid.Paths())
        {
            Match m = Regex.Match(path, @"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            string vid = m.Groups[1].Value.ToUpperInvariant();
            string pid = m.Groups[2].Value.ToUpperInvariant();

            if ((vid == "0951" && pid == "171F") || (vid == "03F0" && (QuadCastHpPids.Contains(pid) || pid == "098C")))
            {
                ushort[] c = CapsOf(path);
                if (c == null || c[1] != 0xFF90 || c[0] != 0xFF00 || c[4] != 65) continue;
                string id = "hyperx-mic:" + pid;
                int led;
                return new UsbMic
                {
                    Id = id, Brand = "HyperX",
                    Name = pid == "098C" ? "HyperX DuoCast" : "HyperX QuadCast S",
                    Path = path, Vid = vid, Pid = pid, InLen = c[2], OutLen = c[3], FeatLen = c[4],
                    CanLed = true, LedPreset = ledCache.TryGetValue(id, out led) ? led : -1
                };
            }
            if (vid == "14ED" && ShurePids.Contains(pid))
            {
                ushort[] c = CapsOf(path);
                if (c == null || c[3] < 64 || c[2] < 64) continue;
                string name = pid == "1013" ? "Shure MVX2U"
                            : pid == "1033" ? "Shure MVX2U Gen 2"
                            : pid == "1026" ? "Shure MV6"
                            : pid == "1035" ? "Shure MV6 Gen 2"
                            : "Shure MV7+";
                return new UsbMic
                {
                    Id = "shure:" + pid, Brand = "Shure", Name = name,
                    Path = path, Vid = vid, Pid = pid, InLen = c[2], OutLen = c[3], FeatLen = c[4],
                    CanGain = true, CanMute = true, CanHpf = true,
                    MaxGain = (pid == "1013" || pid == "1033") ? 60 : 36
                };
            }
        }
        return null;
    }

    static ushort[] CapsOf(string path)
    {
        using (SafeFileHandle h = Hid.Open(path, false))
        {
            if (h.IsInvalid) return null;
            return Hid.Caps(h);
        }
    }

    static byte[] ShureExchange(string path, byte[] pkt)
    {
        using (SafeFileHandle h = Hid.OpenAsync(path))
        {
            if (h.IsInvalid) return null;
            using (FileStream s = new FileStream(h, FileAccess.ReadWrite, 1, true))
            {
                Hid.HidD_FlushQueue(h);
                IAsyncResult w = s.BeginWrite(pkt, 0, pkt.Length, null, null);
                if (!w.AsyncWaitHandle.WaitOne(500)) return null;
                s.EndWrite(w);
                byte[] buf = new byte[64];
                IAsyncResult r = s.BeginRead(buf, 0, 64, null, null);
                if (!r.AsyncWaitHandle.WaitOne(400)) return null;
                int n = s.EndRead(r);
                return n >= 16 ? buf : null;
            }
        }
    }

    static byte[] ShureGet(UsbMic mic, byte f0, byte f1)
    {
        byte[] pkt = BuildShurePacket(++shureSeq, 0x03, new byte[] { 0x01, 0x02, 0x02 }, new byte[] { 0x00, f0, f1 });
        byte[] r = ShureExchange(mic.Path, pkt);
        if (r == null || r[10] != 0x03 || r[11] != 0x02 || r[12] != 0x02) return null;
        return r;
    }

    static bool ShureSet(UsbMic mic, byte f0, byte f1, params byte[] val)
    {
        byte hdr = mic.Pid == "1019" ? (byte)0x00 : (byte)0x03;
        byte[] payload = new byte[3 + val.Length];
        payload[0] = 0x00; payload[1] = f0; payload[2] = f1;
        Array.Copy(val, 0, payload, 3, val.Length);
        byte[] pkt = BuildShurePacket(++shureSeq, hdr, new byte[] { 0x02, 0x02, 0x02 }, payload);
        byte[] r = ShureExchange(mic.Path, pkt);
        return r != null && r[10] == 0x04;
    }

    static void RefreshShure(UsbMic mic)
    {
        byte[] g = ShureGet(mic, 0x01, 0x02);
        if (g != null && g.Length >= 18)
        {
            int raw = (g[16] << 8) | g[17];
            mic.Gain = Math.Max(0, Math.Min(mic.MaxGain, (int)Math.Round(raw / 100.0)));
        }
        byte[] m = ShureGet(mic, 0x01, 0x04);
        if (m != null && m.Length >= 17) mic.Muted = m[16] != 0;
        byte[] hpf = ShureGet(mic, 0x01, 0x06);
        if (hpf != null && hpf.Length >= 17 && hpf[16] <= 2) mic.Hpf = hpf[16];
    }

    public static bool SetLed(UsbMic mic, int preset, out string err)
    {
        err = "";
        if (mic == null || !mic.CanLed || preset < 0 || preset >= LedColors.Length) { err = "LED preset isn't supported."; return false; }
        lock (gate)
        {
            cached = null;
            byte[] rgb = LedColors[preset];
            using (SafeFileHandle h = Hid.Open(mic.Path, false))
            {
                if (h.IsInvalid) { err = "Couldn't open the microphone."; return false; }
                byte[] d = BuildQuadCastDirect(rgb[0], rgb[1], rgb[2]);
                if (!Hid.HidD_SetFeature(h, d, d.Length)) { err = "Microphone didn't accept that LED change."; return false; }
                Thread.Sleep(15);
                byte[] a = BuildQuadCastReg(0xF2, 0, 1);
                if (!Hid.HidD_SetFeature(h, a, a.Length)) { err = "Microphone didn't apply the LED change."; return false; }
                ledCache[mic.Id] = preset;
                mic.LedPreset = preset;
                return true;
            }
        }
    }

    public static bool SetGain(UsbMic mic, int db, out string err)
    {
        err = "";
        if (mic == null || !mic.CanGain) { err = "Gain isn't supported on this microphone."; return false; }
        db = Math.Max(0, Math.Min(mic.MaxGain, db));
        lock (gate)
        {
            cached = null;
            int raw = db * 100;
            bool ok = ShureSet(mic, 0x01, 0x02, (byte)(raw >> 8), (byte)(raw & 0xFF));
            if (!ok) err = "Microphone didn't answer.";
            else mic.Gain = db;
            return ok;
        }
    }

    public static bool SetMute(UsbMic mic, bool muted, out string err)
    {
        err = "";
        if (mic == null || !mic.CanMute) { err = "Hardware mute isn't supported on this microphone."; return false; }
        lock (gate)
        {
            cached = null;
            bool ok = ShureSet(mic, 0x01, 0x04, muted ? (byte)1 : (byte)0);
            if (!ok) err = "Microphone didn't answer.";
            else mic.Muted = muted;
            return ok;
        }
    }

    public static bool SetHpf(UsbMic mic, int mode, out string err)
    {
        err = "";
        if (mic == null || !mic.CanHpf || mode < 0 || mode > 2) { err = "High-pass filter isn't supported on this microphone."; return false; }
        lock (gate)
        {
            cached = null;
            bool ok = ShureSet(mic, 0x01, 0x06, (byte)mode);
            if (!ok) err = "Microphone didn't answer.";
            else mic.Hpf = mode;
            return ok;
        }
    }
}
