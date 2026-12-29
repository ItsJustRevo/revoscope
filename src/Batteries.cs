// RevoScope - battery level of wireless mice, headsets and keyboards, read without the maker's app. Razer and Audeze are here, the other brands in BatteryBrands.cs.
// It only asks for the level and whether it charges, and never changes a setting. It runs on its own
// slow thread, so a device that doesn't answer can't hold up the other sensors.
// How to ask Razer and Audeze was learned from OpenRazer, razer-battery-report and HeadsetControl, see THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// something to ask: one USB device, or Windows for all Bluetooth ones. A receiver can answer for several devices
class Source { public string Key, Name; public Func<Source, List<Found>> Ask; public string Ports; public int Next, Empty, Fresh; public bool Asked, Ever, Done, Away; }

class Batteries
{
    const int LookMs = 5000, ReadMs = 120000, ChargeMs = 60000, AgainMs = 30000, KeepMs = 900000;   // look for devices and cables, read a level, the same while it charges, ask a silent one again, forget an old level

    class Item { public string Name, Id, From; public double? Level, Min, Max; public bool? Charging; public int Good; public bool Ever; }
    class Way { public bool Razer, Wired; public byte Tid; public int Wait; public List<string> Paths = new List<string>(); }

    // USB product on the cable, on the dongle (- is none), transaction id, name
    static readonly string[] RazerMice =
    {
        "0059 005A 3F Lancehead", "0070 006F 1F Lancehead Wireless", "0073 0072 3F Mamba Wireless", "0080 0077 1F Pro Click", "- 009A 1F Pro Click Mini",
        "007A 007B FF Viper Ultimate", "009E 009F 1F Viper Mini SE", "00A5 00A6 1F Viper V2 Pro", "00C0 00C1 1F Viper V3 Pro", "00DE 00DF 1F Viper V3 Pro SE", "- 00B8 1F Viper V3 HyperSpeed", "00E5 00E6 1F Viper V4 Pro",
        "007C 007D 3F DeathAdder V2 Pro", "- 009C 1F DeathAdder V2 X HyperSpeed", "00B6 00B7 1F DeathAdder V3 Pro", "00C2 00C3 1F DeathAdder V3 Pro", "00C4 00C5 1F DeathAdder V3 HyperSpeed", "00BE 00BF 1F DeathAdder V4 Pro",
        "- 0083 FF Basilisk X HyperSpeed", "0086 0088 1F Basilisk Ultimate", "00AA 00AB 1F Basilisk V3 Pro", "- 00B9 1F Basilisk V3 X HyperSpeed", "00CC 00CD 1F Basilisk V3 Pro 35K", "00D6 00D7 1F Basilisk V3 Pro 35K Phantom Green", "00D3 00D4 1F Basilisk Mobile", "00E2 00E3 1F Basilisk V4 Pro",
        "008F 0090 1F Naga Pro", "00A7 00A8 1F Naga V2 Pro", "- 00B4 1F Naga V2 HyperSpeed", "00E7 00E8 1F Naga V3 Pro", "00AF 00B0 1F Cobra Pro", "00DA 00DB 1F Cobra HyperSpeed",
        "- 0062 1F Atheris", "- 0094 1F Orochi V2", "00C7 00C8 1F Pro Click V2 Vertical", "00D0 00D1 1F Pro Click V2", "- 00B3 1F Mouse on HyperPolling Dongle"
    };
    static readonly string[] OnThree = { "00E2", "00E3", "00E5", "00E6", "00E8" }, Slow = { "0062", "0094" };   // these answer on USB interface 3, these take longer
    static readonly string[] Audeze = { "4B19 Maxwell", "4B18 Maxwell", "4B29 Maxwell 2", "4B28 Maxwell 2", "4BA9 Maxwell 2 ANC", "4B1A Maxwell", "4B1E Maxwell", "4B2A Maxwell 2" }, AudezeCable = { "4B1A", "4B1E", "4B2A" };   // a Maxwell always charges on its cable

    readonly ManualResetEvent stop = new ManualResetEvent(false); readonly Dictionary<string, Item> items = new Dictionary<string, Item>(); readonly Dictionary<string, Source> sources = new Dictionary<string, Source>(); Thread worker; volatile string json = "";

    // hardware entries for the readings, each one with a comma in front of it. Empty without a wireless device
    public string Json { get { return json; } }
    public void Start() { worker = new Thread(Run) { IsBackground = true, Name = "batteries", Priority = ThreadPriority.BelowNormal }; worker.Start(); }
    public void Stop() { stop.Set(); if (worker != null) worker.Join(3000); }

    void Run()
    {
        while (!stop.WaitOne(json.Length == 0 ? 3000 : 0))
        {
            try { Look(); json = Write(); foreach (Source s in sources.Values.ToList()) { if (stop.WaitOne(0)) return; if (!s.Done && (!s.Asked || unchecked(Environment.TickCount - s.Next) >= 0)) { Ask(s); json = Write(); } } }
            catch (Exception) { }   // without batteries everything else still works
            if (stop.WaitOne(LookMs)) return;
        }
    }

    static string IdOf(string name) { return "/wireless/" + Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-'); }
    static string Clean(string name) { string t = Regex.Replace(name ?? "", "[^ -~]", "").Replace("\"", "").Replace("\\", "").Trim(); return t.Length > 50 ? t.Substring(0, 50).Trim() : t; }   // some names come from the device itself

    void Look()
    {
        Dictionary<string, Source> now = new Dictionary<string, Source>(); Dictionary<string, List<Way>> ways = new Dictionary<string, List<Way>>(); List<Coll> others = new List<Coll>();
        Action<string, string, Func<Source, List<Found>>> add = (key, name, ask) => { Source s; if (!sources.TryGetValue(key, out s)) s = new Source { Key = key, Name = name }; s.Ask = ask; now[key] = s; };
        foreach (string path in Hid.Paths())
        {
            Match m = Regex.Match(path, @"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})(?:&mi_([0-9a-f]{2}))?", RegexOptions.IgnoreCase); if (!m.Success) continue;
            string vid = m.Groups[1].Value.ToUpperInvariant(), pid = m.Groups[2].Value.ToUpperInvariant(); int face = m.Groups[3].Success ? Convert.ToInt32(m.Groups[3].Value, 16) : 0;
            string name = null; Way way = null; if (Brands.Vids.Contains(vid)) { Coll c = Coll.Of(path, m); if (c != null) others.Add(c); continue; }
            if (vid == "1532")
            {
                if (face != (OnThree.Contains(pid) ? 3 : 0)) continue;
                foreach (string line in RazerMice) { string[] p = line.Split(new[] { ' ' }, 4); if (p[0] != pid && p[1] != pid) continue; name = "Razer " + p[3]; way = new Way { Razer = true, Wired = p[0] == pid, Tid = Convert.ToByte(p[2], 16), Wait = Slow.Contains(pid) ? 400 : 60 }; break; }
            }
            else if (vid == "3329") foreach (string line in Audeze) if (line.StartsWith(pid + " ")) { name = "Audeze " + line.Substring(5); way = new Way { Wired = AudezeCable.Contains(pid) }; break; }
            if (name == null) continue;
            List<Way> l; if (!ways.TryGetValue(name, out l)) ways[name] = l = new List<Way>(); Way same = l.FirstOrDefault(w => w.Razer == way.Razer && w.Wired == way.Wired); if (same == null) l.Add(same = way); same.Paths.Add(path);
        }
        foreach (KeyValuePair<string, List<Way>> w in ways) { string name = w.Key; List<Way> l = w.Value; add(name, name, s => AskWays(name, l)); string ports = string.Join("|", l.SelectMany(x => x.Paths).OrderBy(x => x)); Source it = now[name]; if (it.Ports != ports) { it.Ports = ports; it.Asked = false; it.Fresh = 4; }   /* new, or a cable came or went: ask now */ if (!items.ContainsKey(IdOf(name))) items[IdOf(name)] = new Item { Name = name, Id = IdOf(name), From = name }; }
        Brands.Look(others, (key, ask) => add(key, null, ask)); add("bluetooth", null, s => Blue.Ask());
        sources.Clear(); foreach (KeyValuePair<string, Source> k in now) sources[k.Key] = k.Value;
        foreach (Item i in items.Values.ToList()) if (!sources.ContainsKey(i.From)) items.Remove(i.Id);   // unplugged
    }

    void Ask(Source s)
    {
        List<Found> l = null; try { l = s.Ask(s); } catch (Exception) { } int t = Environment.TickCount; s.Asked = true; bool good = false; HashSet<string> told = new HashSet<string>();
        foreach (Found f in l ?? new List<Found>())
        {
            string name = Clean(f.Name); if (name.Length < 2) continue; string id = IdOf(name); Item i; if (!items.TryGetValue(id, out i)) { if (!f.Level.HasValue && s.Name == null && !s.Ever) continue; items[id] = i = new Item { Name = name, Id = id }; }
            if (!f.Level.HasValue) { if (i.From == null) i.From = s.Key; if (i.From == s.Key) { told.Add(id); i.Level = null; i.Charging = null; } continue; }   // it says it is off
            told.Add(id); i.From = s.Key; i.Level = f.Level; i.Charging = f.Charging; i.Min = Math.Min(i.Min ?? 100, f.Level.Value); i.Max = Math.Max(i.Max ?? 0, f.Level.Value); i.Good = t; i.Ever = good = s.Ever = true;
        }
        foreach (Item i in items.Values.Where(x => x.From == s.Key && !told.Contains(x.Id)).ToList()) if (!i.Ever || unchecked(t - i.Good) > KeepMs) { i.Level = null; i.Charging = null; if (s.Key == "bluetooth") items.Remove(i.Id); }   // silent: the last level counts for 15 minutes, then it is unknown
        if (!good) s.Empty++; else s.Empty = 0;
        s.Next = unchecked(t + (s.Key == "bluetooth" ? 30000 : good ? (l.Any(x => x.Charging == true) ? ChargeMs : ReadMs) : s.Fresh-- > 0 ? 3000 : s.Name != null || s.Ever || s.Empty < 5 ? AgainMs : 600000));   // one that never says anything is left alone most of the time
    }

    List<Found> AskWays(string name, List<Way> ways)
    {
        int? level = null; bool? charging = null;
        foreach (Way w in ways.OrderByDescending(x => x.Wired))   // a mouse on its cable answers there, not through the dongle
        {
            foreach (string p in w.Paths) { try { level = w.Razer ? RazerLevel(p, w, out charging) : AudezeLevel(p); } catch (Exception) { level = null; } if (level.HasValue || stop.WaitOne(0)) break; }
            if (level.HasValue) return new List<Found> { new Found { Name = name, Level = level, Charging = w.Wired && !charging.HasValue ? true : charging } };
        }
        return null;
    }

    // ---- Razer: 90 bytes there and back as a feature report
    int? RazerLevel(string path, Way w, out bool? charging)
    {
        charging = null;
        using (SafeFileHandle h = Hid.Open(path, false))
        {
            if (h.IsInvalid || Hid.Caps(h)[4] != 91) return null;
            int? v = RazerAsk(h, w, 0x80); if (!v.HasValue || v.Value == 0) return null;   // some answer 0 when they don't know
            int? c = RazerAsk(h, w, 0x84); if (c.HasValue) charging = c.Value != 0;
            return Math.Max(1, (int)Math.Round(v.Value / 255.0 * 100));
        }
    }
    int? RazerAsk(SafeFileHandle h, Way w, byte what)
    {
        byte[] q = new byte[91]; q[2] = w.Tid; q[6] = 2; q[7] = 7; q[8] = what; for (int i = 3; i < 89; i++) q[89] ^= q[i];
        for (int n = 0; n < 3; n++)
        {
            if (!Hid.HidD_SetFeature(h, q, q.Length)) return null;
            for (int k = 0; k < 4; k++)
            {
                if (stop.WaitOne(w.Wait)) return null; byte[] r = new byte[91]; if (!Hid.HidD_GetFeature(h, r, r.Length)) return null;
                if (r[2] != w.Tid || r[7] != 7 || r[8] != what) break;   // the answer to someone else's question, such as Synapse's
                if (r[1] == 2) return r[10]; if (r[1] == 5) return null; if (r[1] > 1) break;   // 0 and 1: not ready yet
            }
        }
        return null;
    }

    // ---- Audeze: a short message, then the answer in pieces. The Audeze app can take a piece away, so it asks up to three times
    int? AudezeLevel(string path)
    {
        using (SafeFileHandle h = Hid.Open(path, true))
        {
            if (h.IsInvalid) return null; ushort[] c = Hid.Caps(h); if (c[1] != 0xFF13 || c[0] != 1 || c[2] != 62 || c[3] != 62) return null;
            byte[] q = new byte[62]; new byte[] { 6, 7, 0x80, 5, 0x5A, 3, 0, 0xD6, 0x0C, 0 }.CopyTo(q, 0); byte[] want = { 5, 0x5D, 5, 0, 0xD6, 0x0C, 0, 0 };
            for (int n = 0; n < 3; n++)
            {
                int wrote; if (!Hid.WriteFile(h, q, q.Length, out wrote, IntPtr.Zero)) return null; List<byte> got = new List<byte>();
                for (int k = 0; k < 25; k++)
                {
                    if (stop.WaitOne(50)) return null; byte[] r = new byte[62]; r[0] = 7; if (!Hid.HidD_GetInputReport(h, r, r.Length)) return null;
                    got.AddRange(r.Skip(3).Take(Math.Min((int)r[1], 59)));
                    for (int i = 0; i + want.Length < got.Count; i++) if (got.Skip(i).Take(want.Length).SequenceEqual(want)) { int v = got[i + want.Length]; return v <= 100 ? (int?)v : null; }
                }
            }
            return null;
        }
    }

    string Write()
    {
        StringBuilder b = new StringBuilder();
        foreach (Item i in items.Values.OrderBy(x => x.Name))
        {
            b.Append(",{\"name\":\"").Append(i.Name).Append("\",\"type\":\"Battery\",\"id\":\"").Append(i.Id).Append("\",\"update_ms\":0"); if (i.Charging.HasValue) b.Append(",\"charging\":").Append(i.Charging.Value ? "true" : "false");
            b.Append(",\"readings\":[{\"label\":\"Battery").Append(i.Charging == true ? " \\u26A1" : "").Append("\",\"type\":\"Level\",\"id\":\"").Append(i.Id).Append("/level/0\",\"value\":").Append(N(i.Level)); if (i.Ever) b.Append(",\"min\":").Append(N(i.Min)).Append(",\"max\":").Append(N(i.Max));
            b.Append("}]}");
        }
        return b.ToString();
    }
    static string N(double? d) { return d.HasValue ? d.Value.ToString("0", CultureInfo.InvariantCulture) : "null"; }
}

static class Hid
{
    [StructLayout(LayoutKind.Sequential)] struct Face { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevsW(ref Guid g, IntPtr e, IntPtr w, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int n, ref Face f);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr s, ref Face f, IntPtr d, int size, out int need, IntPtr x);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint a, uint s, IntPtr p, uint c, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool WriteFile(SafeFileHandle h, byte[] b, int n, out int w, IntPtr o);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, [Out] ushort[] c);

    [DllImport("hid.dll")] public static extern bool HidD_FlushQueue(SafeFileHandle h);
    [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle h, byte[] b, int n);
    public static SafeFileHandle OpenAsync(string path) { return CreateFileW(path, 0xC0000000u, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero); }
    public static string Product(string path) { using (SafeFileHandle h = Open(path, false)) { byte[] b = new byte[252]; if (h.IsInvalid || !HidD_GetProductString(h, b, b.Length)) return null; string t = Encoding.Unicode.GetString(b); int z = t.IndexOf('\0'); t = (z < 0 ? t : t.Substring(0, z)).Trim(); return t.Length == 0 ? null : t; } }
    // shared with everyone, so the maker's app keeps working
    public static SafeFileHandle Open(string path, bool write) { return CreateFileW(path, write ? 0xC0000000u : 0u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); }
    // usage, usage page, then the sizes of the input, output and feature reports
    public static ushort[] Caps(SafeFileHandle h) { ushort[] c = new ushort[64]; IntPtr p; if (HidD_GetPreparsedData(h, out p)) { HidP_GetCaps(p, c); HidD_FreePreparsedData(p); } return c; }

    public static List<string> Paths()
    {
        List<string> l = new List<string>(); Guid g; HidD_GetHidGuid(out g); IntPtr s = SetupDiGetClassDevsW(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); if (s == new IntPtr(-1)) return l;   // the ones that are here now
        try
        {
            Face f = new Face(); f.Size = Marshal.SizeOf(typeof(Face));
            for (int n = 0; SetupDiEnumDeviceInterfaces(s, IntPtr.Zero, ref g, n, ref f); n++)
            {
                int need; SetupDiGetDeviceInterfaceDetailW(s, ref f, IntPtr.Zero, 0, out need, IntPtr.Zero); if (need < 6) continue; IntPtr d = Marshal.AllocHGlobal(need);
                try { Marshal.WriteInt32(d, IntPtr.Size == 8 ? 8 : 6); if (SetupDiGetDeviceInterfaceDetailW(s, ref f, d, need, out need, IntPtr.Zero)) l.Add(Marshal.PtrToStringUni(new IntPtr(d.ToInt64() + 4))); } finally { Marshal.FreeHGlobal(d); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(s); }
        return l;
    }
}
