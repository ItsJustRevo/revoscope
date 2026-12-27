// RevoScope - hardware spec sheet. Needs neither the service nor admin rights.
// Leaves out serial numbers, MAC and IP addresses and the computer name, so the sheet is safe to share.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

class SpecSection { public string Title; public List<string[]> Lines = new List<string[]>(); }

static partial class Specs
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, X, Y, Orientation, FixedOutput;
        public short Color, Duplex, YRes, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public short LogPixels;
        public int Bpp, Width, Height, Flags, Hz, R1, R2, R3, R4, R5, R6, R7, R8;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string dev, int i, ref DisplayDevice d, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string dev, int mode, ref DevMode m);

    public static List<ManagementBaseObject> Wmi(string query, string scope = @"root\cimv2")
    {
        EnumerationOptions o = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(10) };
        using (ManagementObjectSearcher s = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(query), o))
            return s.Get().Cast<ManagementBaseObject>().ToList();
    }
    // some boards give a chip package code ("U3E1") instead of the socket
    public static string Socket(string said, string cpu)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(said, @"^(AM\d|FM\d|sTR|sWRX|TR\d|SP\d|FP\d|FL\d|(Socket )?(FC)?LGA ?\d|FCBGA|BGA)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return said; if (System.Text.RegularExpressions.Regex.IsMatch(cpu, @"i[3579]-1[234]\d00(K|KF|KS|F|T)?\b")) return "LGA1700"; return System.Text.RegularExpressions.Regex.IsMatch(cpu, @"Ultra [3579] 2\d5(K|KF|F|T)?\b") ? "LGA1851" : "";
    }
    public static string Maker(string said) { return System.Text.RegularExpressions.Regex.IsMatch(said, @"^(0x)?[0-9A-Fa-f]{4,16}$") ? "" : said; }   // a bare maker code says nothing, the part number does
    public static string Str(ManagementBaseObject o, string p)
    {
        object v = null; try { v = o[p]; } catch (ManagementException) { }
        string s = v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
        string l = s.ToLowerInvariant();
        return l.Contains("filled by o.e.m") || l == "default string" || l == "system product name" || l == "system manufacturer" || l == "unknown" ? "" : s;
    }
    public static double Val(ManagementBaseObject o, string p) { double d; return double.TryParse(Str(o, p), NumberStyles.Any, CultureInfo.InvariantCulture, out d) ? d : 0; }
    static string Join(params string[] a) { return string.Join(", ", a.Where(x => !string.IsNullOrEmpty(x))); }
    static string GiB(double b) { b /= 1073741824.0; return b.ToString(b >= 10 || b == Math.Floor(b) ? "0" : "0.0") + " GB"; }
    static string Disk(double b) { return b >= 1e12 ? (b / 1e12).ToString("0.##") + " TB" : (b / 1e9).ToString("0") + " GB"; }
    static string Date(string wmi) { try { return ManagementDateTimeConverter.ToDateTime(wmi).ToString("d MMM yyyy"); } catch { return ""; } }

    static void Add(SpecSection s, string label, string value) { if (!string.IsNullOrEmpty(value)) s.Lines.Add(new[] { label, value }); }

    static void Section(List<SpecSection> all, string title, Action<SpecSection> fill)
    {
        SpecSection s = new SpecSection { Title = title };
        try { fill(s); } catch (Exception e) { if (s.Lines.Count == 0) Add(s, "Not available", e.Message.Trim()); }
        if (s.Lines.Count > 0) all.Add(s);
    }

    public static List<SpecSection> Collect()
    {
        List<SpecSection> all = new List<SpecSection>();
        Section(all, "System", delegate(SpecSection s)
        {
            ManagementBaseObject c = Wmi("SELECT Manufacturer, Model FROM Win32_ComputerSystem").First();
            string model = Str(c, "Model"); if (model.Length > 0) Add(s, "PC", (Str(c, "Manufacturer") + " " + model).Trim());
            ManagementBaseObject o = Wmi("SELECT Caption, OSArchitecture FROM Win32_OperatingSystem").First();
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                Add(s, "Windows", Join(Str(o, "Caption").Replace("Microsoft ", ""), Convert.ToString(k.GetValue("DisplayVersion")), "build " + k.GetValue("CurrentBuild") + "." + k.GetValue("UBR"), Str(o, "OSArchitecture")));
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"))
                Add(s, "Secure Boot", k == null ? "Not supported" : Convert.ToInt32(k.GetValue("UEFISecureBootEnabled", 0)) == 1 ? "On" : "Off");
        });
        Section(all, "Processor", delegate(SpecSection s)
        {
            foreach (ManagementBaseObject c in Wmi("SELECT Name, NumberOfCores, ThreadCount, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, SocketDesignation FROM Win32_Processor"))
            {
                Add(s, "CPU", Str(c, "Name"));
                Add(s, "Cores and threads", Str(c, "NumberOfCores") + " cores, " + Str(c, "NumberOfLogicalProcessors") + " threads");
                if (Val(c, "MaxClockSpeed") > 0) Add(s, "Base clock", (Val(c, "MaxClockSpeed") / 1000).ToString("0.0#") + " GHz");
                Add(s, "Cache", Join(Val(c, "L2CacheSize") > 0 ? "L2 " + (Val(c, "L2CacheSize") / 1024).ToString("0.#") + " MB" : "", Val(c, "L3CacheSize") > 0 ? "L3 " + (Val(c, "L3CacheSize") / 1024).ToString("0.#") + " MB" : ""));
                Add(s, "Socket", Socket(Str(c, "SocketDesignation"), Str(c, "Name")));
            }
        });
        Section(all, "Motherboard", delegate(SpecSection s)
        {
            ManagementBaseObject b = Wmi("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard").First();
            Add(s, "Model", (Str(b, "Manufacturer") + " " + Str(b, "Product")).Trim()); Add(s, "Revision", Str(b, "Version"));
            ManagementBaseObject f = Wmi("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").First();
            Add(s, "BIOS", Join(Str(f, "SMBIOSBIOSVersion"), Date(Str(f, "ReleaseDate"))));
        });
        Section(all, "Memory", delegate(SpecSection s)
        {
            List<ManagementBaseObject> m = Wmi("SELECT Capacity, ConfiguredClockSpeed, Speed, SMBIOSMemoryType, Manufacturer, PartNumber, DeviceLocator, BankLabel FROM Win32_PhysicalMemory");
            Dictionary<string, string> types = new Dictionary<string, string> { { "20", "DDR" }, { "21", "DDR2" }, { "24", "DDR3" }, { "26", "DDR4" }, { "30", "LPDDR4" }, { "34", "DDR5" }, { "35", "LPDDR5" } };
            string t; types.TryGetValue(m.Count > 0 ? Str(m[0], "SMBIOSMemoryType") : "", out t);
            double speed = m.Count > 0 ? m.Min(x => Val(x, "ConfiguredClockSpeed")) : 0;
            Add(s, "Installed", Join(GiB(m.Sum(x => Val(x, "Capacity"))) + " " + t, m.Count + (m.Count == 1 ? " stick" : " sticks"), speed > 0 ? "running at " + speed + " MT/s" : ""));
            foreach (ManagementBaseObject x in m)
                Add(s, (Str(x, "BankLabel") + " " + Str(x, "DeviceLocator")).Trim(), Join(GiB(Val(x, "Capacity")), (Maker(Str(x, "Manufacturer")) + " " + Str(x, "PartNumber")).Trim()));
        });
        Section(all, "Graphics", delegate(SpecSection s)
        {
            foreach (ManagementBaseObject g in Wmi("SELECT Name, DriverVersion, DriverDate, AdapterRAM, PNPDeviceID FROM Win32_VideoController").Where(x => Str(x, "PNPDeviceID").StartsWith("PCI")).OrderByDescending(x => Vram(Str(x, "Name"))))
            {
                double v = Vram(Str(g, "Name")); if (v <= 0) v = Val(g, "AdapterRAM");
                Add(s, "GPU", Join(Str(g, "Name"), v > 0 ? GiB(v) : ""));
                Add(s, "Driver", Join(Str(g, "DriverVersion"), Date(Str(g, "DriverDate"))));
            }
        });
        Section(all, "Displays", delegate(SpecSection s)
        {
            for (int i = 0; i < 32; i++)
            {
                DisplayDevice d = new DisplayDevice(); d.cb = Marshal.SizeOf(d);
                if (!EnumDisplayDevices(null, i, ref d, 0)) break;
                if ((d.Flags & 1) == 0) continue;
                DevMode m = new DevMode(); m.Size = (short)Marshal.SizeOf(m); EnumDisplaySettings(d.Name, -1, ref m);
                DisplayDevice q = new DisplayDevice(); q.cb = Marshal.SizeOf(q); EnumDisplayDevices(d.Name, 0, ref q, 0);
                Add(s, (d.Flags & 4) != 0 ? "Main display" : "Display", Join(q.Text, m.Width + " x " + m.Height + " at " + m.Hz + " Hz"));
            }
        });
        Section(all, "Storage", delegate(SpecSection s)
        {
            try
            {
                Dictionary<string, string> bus = new Dictionary<string, string> { { "3", "ATA" }, { "7", "USB" }, { "8", "RAID" }, { "11", "SATA" }, { "12", "SD" }, { "17", "NVMe" } };
                foreach (ManagementBaseObject d in Wmi("SELECT FriendlyName, Size, MediaType, BusType FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
                {
                    string b; bus.TryGetValue(Str(d, "BusType"), out b); string k = Str(d, "MediaType") == "4" ? "SSD" : Str(d, "MediaType") == "3" ? "hard drive" : "";
                    Add(s, "Drive", Join(Str(d, "FriendlyName"), Disk(Val(d, "Size")), (b + " " + k).Trim()));
                }
            }
            catch (ManagementException) { }
            if (s.Lines.Count == 0) foreach (ManagementBaseObject d in Wmi("SELECT Model, Size FROM Win32_DiskDrive")) Add(s, "Drive", Join(Str(d, "Model"), Disk(Val(d, "Size"))));
            foreach (DriveInfo d in DriveInfo.GetDrives()) if (d.DriveType == DriveType.Fixed && d.IsReady) Add(s, "Volume " + d.Name.TrimEnd('\\'), GiB(d.TotalFreeSpace) + " free of " + GiB(d.TotalSize));
        });
        Section(all, "Network", delegate(SpecSection s)
        {
            foreach (ManagementBaseObject n in Wmi("SELECT Name, Speed, NetConnectionStatus, PNPDeviceID FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE").Where(x => Str(x, "PNPDeviceID").StartsWith("PCI") || Str(x, "PNPDeviceID").StartsWith("USB")))
            {
                bool on = Str(n, "NetConnectionStatus") == "2"; double v = Val(n, "Speed");
                Add(s, "Adapter", Join(Str(n, "Name"), !on ? "not connected" : v >= 1e9 ? "connected at " + (v / 1e9).ToString("0.#") + " Gbps" : "connected at " + (v / 1e6).ToString("0") + " Mbps"));
            }
        });
        Section(all, "Audio", delegate(SpecSection s) { foreach (string n in Wmi("SELECT Name FROM Win32_SoundDevice").Select(x => Str(x, "Name")).Distinct()) Add(s, "Device", n); });
        return all;
    }

    public static double Vram(string name)
    {
        double best = 0;
        using (RegistryKey c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
            if (c != null) foreach (string n in c.GetSubKeyNames().Where(x => x.Length == 4 && x.All(char.IsDigit)))
                try
                {
                    using (RegistryKey k = c.OpenSubKey(n))
                    {
                        if (Convert.ToString(k.GetValue("DriverDesc")) != name) continue;
                        object v = k.GetValue("HardwareInformation.qwMemorySize"); byte[] b = v as byte[];
                        best = Math.Max(best, v == null ? 0 : b != null ? BitConverter.ToInt64(b, 0) : Convert.ToDouble(v));
                    }
                }
                catch { }
        return best;
    }

    public static string ToText(List<SpecSection> all)
    {
        StringBuilder b = new StringBuilder();
        foreach (SpecSection s in all)
        {
            if (b.Length > 0) b.AppendLine();
            b.AppendLine(s.Title.ToUpperInvariant());
            foreach (string[] l in s.Lines) b.AppendLine("  " + l[0].PadRight(26) + l[1]);
        }
        return b.ToString();
    }
}
