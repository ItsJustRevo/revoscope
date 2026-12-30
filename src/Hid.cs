// RevoScope - finds USB input devices and talks to them. Shared by the battery reader in the service and the Mouse page in the app.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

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
    public static SafeFileHandle OpenReadAsync(string path) { return CreateFileW(path, 0x80000000u, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero); }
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

    // ---- read-only, privacy-safe device report for testers (no serials, MAC addresses, or instance IDs)
    [StructLayout(LayoutKind.Sequential)] struct DevInfo { public int Size; public Guid Class; public int Inst; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct DevKey { public Guid G; public int N; public DevKey(string g, int n) { G = new Guid(g); N = n; } }
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevsW(IntPtr g, string e, IntPtr w, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInfo(IntPtr s, int n, ref DevInfo d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstanceIdW(IntPtr s, ref DevInfo d, StringBuilder b, int size, out int need);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDevicePropertyW(IntPtr s, ref DevInfo d, ref DevKey k, out int type, byte[] b, int size, out int need, int flags);

    static byte[] DevProp(IntPtr s, ref DevInfo d, DevKey k) { int t, n; byte[] b = new byte[512]; return SetupDiGetDevicePropertyW(s, ref d, ref k, out t, b, b.Length, out n, 0) && n > 0 ? b.Take(n).ToArray() : null; }

    public static string DeviceReport(string version, IEnumerable<string> detected)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("RevoScope " + version + " - Wireless & USB Device Info (read-only, no personal info)");
        sb.AppendLine();

        sb.AppendLine("Detected Wireless Batteries:");
        List<string> det = detected == null ? new List<string>() : detected.Where(x => !string.IsNullOrEmpty(x)).ToList();
        if (det.Count == 0) sb.AppendLine("  (none)");
        else foreach (string x in det) sb.AppendLine("  " + x);
        sb.AppendLine();

        sb.AppendLine("USB HID Devices:");
        SortedDictionary<string, string> prod = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        SortedDictionary<string, HashSet<string>> capsMap = new SortedDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string path in Paths())
            {
                Match m = Regex.Match(path, @"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})(?:&mi_([0-9a-f]{2}))?", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                string key = m.Groups[1].Value.ToUpperInvariant() + ":" + m.Groups[2].Value.ToUpperInvariant();
                int face = m.Groups[3].Success ? Convert.ToInt32(m.Groups[3].Value, 16) : 0;
                ushort[] c;
                using (SafeFileHandle h = Open(path, false)) { if (h.IsInvalid) continue; c = Caps(h); }
                if (!prod.ContainsKey(key)) prod[key] = Product(path) ?? "";
                HashSet<string> lines;
                if (!capsMap.TryGetValue(key, out lines)) capsMap[key] = lines = new HashSet<string>(StringComparer.Ordinal);
                lines.Add(string.Format("  face {0}  usage {1:X4}:{2:X4}  in {3}  out {4}  feat {5}", face, c[1], c[0], c[2], c[3], c[4]));
            }
        }
        catch (Exception) { }
        if (capsMap.Count == 0) sb.AppendLine("  (none)");
        else
        {
            foreach (KeyValuePair<string, HashSet<string>> kv in capsMap)
            {
                string pn = prod.ContainsKey(kv.Key) && prod[kv.Key] != "" ? "  " + prod[kv.Key] : "";
                sb.AppendLine(kv.Key + pn);
                foreach (string line in kv.Value.OrderBy(x => x, StringComparer.Ordinal)) sb.AppendLine(line);
            }
        }
        sb.AppendLine();

        sb.AppendLine("USB Serial Devices:");
        List<string> serLines = new List<string>();
        try
        {
            HashSet<string> active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (RegistryKey sc = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
                if (sc != null) foreach (string vn in sc.GetValueNames()) { string v = sc.GetValue(vn) as string; if (!string.IsNullOrEmpty(v)) active.Add(v); }
            if (active.Count > 0)
            {
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (RegistryKey usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB"))
                {
                    if (usb != null) foreach (string sub in usb.GetSubKeyNames())
                    {
                        Match m = Regex.Match(sub, @"^VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        string vp = m.Groups[1].Value.ToUpperInvariant() + ":" + m.Groups[2].Value.ToUpperInvariant();
                        using (RegistryKey k = usb.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            foreach (string inst in k.GetSubKeyNames())
                            {
                                using (RegistryKey ik = k.OpenSubKey(inst))
                                using (RegistryKey dp = k.OpenSubKey(inst + @"\Device Parameters"))
                                {
                                    string pn = dp == null ? null : dp.GetValue("PortName") as string;
                                    if (string.IsNullOrEmpty(pn) || !active.Contains(pn)) continue;
                                    string fn = ik == null ? "" : (ik.GetValue("FriendlyName") as string ?? ik.GetValue("DeviceDesc") as string ?? "");
                                    fn = Regex.Replace(fn, @"\s*\(COM\d+\)\s*$", "", RegexOptions.IgnoreCase).Trim();
                                    int semi = fn.LastIndexOf(';'); if (semi >= 0) fn = fn.Substring(semi + 1).Trim();
                                    string line = "  " + vp + (fn != "" ? "  " + fn : "");
                                    if (seen.Add(line)) serLines.Add(line);
                                }
                            }
                        }
                    }
                }
            }
        }
        catch (Exception) { }
        if (serLines.Count == 0) sb.AppendLine("  (none)");
        else foreach (string line in serLines.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) sb.AppendLine(line);
        sb.AppendLine();

        sb.AppendLine("Connected Bluetooth Devices:");
        List<string> btLines = new List<string>();
        try
        {
            DevKey batKey = new DevKey("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
            DevKey connKey = new DevKey("83DA6326-97A6-4088-9453-A1923F573B29", 15);
            DevKey nameKey = new DevKey("B725F130-47EF-101A-A5F1-02608C9EEBAC", 10);
            HashSet<string> here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> bats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string bus in new[] { "BTHLE", "BTHENUM" })
            {
                IntPtr s = SetupDiGetClassDevsW(IntPtr.Zero, bus, IntPtr.Zero, 6);
                if (s == new IntPtr(-1)) continue;
                try
                {
                    DevInfo d = new DevInfo(); d.Size = Marshal.SizeOf(typeof(DevInfo));
                    for (int n = 0; SetupDiEnumDeviceInfo(s, n, ref d); n++)
                    {
                        int need; StringBuilder id = new StringBuilder(400);
                        if (!SetupDiGetDeviceInstanceIdW(s, ref d, id, id.Capacity, out need)) continue;
                        Match m = Regex.Match(id.ToString(), @"DEV_([0-9A-F]{12})|&([0-9A-F]{12})_", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        string at = (m.Groups[1].Value + m.Groups[2].Value).ToUpperInvariant();
                        byte[] x = DevProp(s, ref d, nameKey);
                        string t = x == null ? "" : Encoding.Unicode.GetString(x).TrimEnd('\0').Trim();
                        if (m.Groups[1].Success)
                        {
                            if (t != "") names[at] = t;
                            x = DevProp(s, ref d, connKey);
                            if (x != null && x[0] != 0) here.Add(at);
                        }
                        x = DevProp(s, ref d, batKey);
                        if (x != null && x[0] <= 100 && !bats.ContainsKey(at)) bats[at] = x[0];
                    }
                }
                finally { SetupDiDestroyDeviceInfoList(s); }
            }
            HashSet<string> seenBt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string at in here)
            {
                string nm; if (!names.TryGetValue(at, out nm) || nm == "") continue;
                int lv; string line = "  " + nm + (bats.TryGetValue(at, out lv) ? "  (battery: " + lv + "%)" : "  (battery: not reported by Windows)");
                if (seenBt.Add(line)) btLines.Add(line);
            }
        }
        catch (Exception) { }
        if (btLines.Count == 0) sb.AppendLine("  (none)");
        else foreach (string line in btLines.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) sb.AppendLine(line);
        return sb.ToString().TrimEnd();
    }
}
