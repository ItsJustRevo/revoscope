// RevoScope - PC Checkup: looks for speed this PC is losing. It only reads and changes nothing.
// Every verdict is made by a small function that gets plain values, so it can be tested without the hardware.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

class Finding   // State: 0 good, 1 worth a look, 2 costs speed, 3 couldn't be checked. Open: a page of this app (#16), a Windows settings page or a website
{
    public string Name, Found, Todo = "", Open = "", Button = ""; public int State, Was;   // Was: the verdict of something the person left like this on purpose (state 4)
    public Finding(string name, int state, string found, string todo = "", string open = "", string button = "") { Name = name; State = state; Found = found; Todo = todo; Open = open; Button = button; }
    public string Verdict { get { return State == 0 ? "Good" : State == 1 ? "Worth a Look" : State == 2 ? "Losing Speed" : State == 4 ? "On Purpose" : "Not Checked"; } }
}

static class Checkup
{
    // ---- memory: the speed on the label is part of the part number. The other number Windows knows is only the standard speed every stick can fall back to
    static int Two(string s) { int n = int.Parse(s); return n == 26 ? 2666 : n == 29 ? 2933 : n == 21 ? 2133 : n * 100; }
    public static int Rated(string part)
    {
        string p = (part ?? "").Trim().ToUpperInvariant(); Match m; int v = 0;
        if ((m = Regex.Match(p, @"^F[345]-(\d{4,5})")).Success) v = int.Parse(m.Groups[1].Value);                       // G.Skill
        else if ((m = Regex.Match(p, @"^CM.*M\d[A-Z](\d{4})[CZ]")).Success) v = int.Parse(m.Groups[1].Value);            // Corsair
        else if ((m = Regex.Match(p, @"^(KF[45]|HX4)(\d{2})[CSR]")).Success) v = Two(m.Groups[2].Value);                  // Kingston
        else if ((m = Regex.Match(p, @"^KHX(\d{4})C")).Success) v = int.Parse(m.Groups[1].Value);
        else if ((m = Regex.Match(p, @"^(BL|CP)\d+G(\d{2})C")).Success) v = Two(m.Groups[2].Value);                       // Crucial Ballistix and Pro
        else if ((m = Regex.Match(p, @"UD[45]-(\d{4})")).Success) v = int.Parse(m.Groups[1].Value);                        // TeamGroup
        else if ((m = Regex.Match(p, @"^AX[45]U(\d{4})")).Success) v = int.Parse(m.Groups[1].Value);                       // XPG
        else if ((m = Regex.Match(p, @"^PV[A-Z]+\d+G(\d{3})C")).Success) v = int.Parse(m.Groups[1].Value) * 10;            // Patriot
        return v >= 2133 && v <= 12000 ? v : 0;
    }
    const string Expo = "Turn on EXPO, XMP or DOCP in the BIOS. If the PC isn't stable afterwards, turn it off again.";
    public static Finding Speed(int now, int standard, int type, string[] parts)
    {
        const string n = "Memory Speed"; if (now <= 0 || parts.Length == 0) return new Finding(n, 3, "Windows doesn't say how fast the memory runs."); int[] r = parts.Select(Rated).ToArray(); int rated = r.Any(x => x == 0) ? 0 : r.Min(); string four = parts.Length >= 4 ? " With four sticks, a somewhat lower speed can be normal." : "";
        if (rated > 0 && now >= rated * 0.97) return new Finding(n, 0, "Runs at its rated " + rated + " MT/s.");
        if (rated > 0) return new Finding(n, 2, "Runs at " + now + " MT/s but is rated for " + rated + ".", Expo + four);
        int plain = type == 34 ? 4800 : type == 26 ? 2666 : 0; if (plain > 0 && now <= plain) return new Finding(n, 1, "Runs at " + now + " MT/s, the basic speed. The part number doesn't tell what it's rated for.", "Look on the sticks or their box. If the number there is higher: " + Expo + four);
        return new Finding(n, 0, "Runs at " + now + " MT/s.");
    }
    // Intel boards have two controllers, each with a channel A
    public static string Channel(string place) { Match m = Regex.Match(place ?? "", @"CHANNEL[\s_-]*([A-H])|DIMM[\s_-]*([A-D])\d", RegexOptions.IgnoreCase); return !m.Success ? "" : (Regex.Match(place, @"Controller\s*(\d)", RegexOptions.IgnoreCase).Groups[1].Value + m.Groups[1].Value + m.Groups[2].Value).ToUpperInvariant(); }
    public static Finding Channels(string[] places)
    {
        const string n = "Memory Channels"; if (places.Length == 0) return new Finding(n, 3, "Windows doesn't list the memory sticks."); string[] c = places.Select(Channel).ToArray(); int used = c.Distinct().Count();
        if (places.Length == 1) return new Finding(n, 2, "Only one stick, so the processor uses half of its memory speed.", "Add a second, identical stick, or replace it with a matched pair.");
        if (c.Any(x => x == "")) return new Finding(n, 0, places.Length + " sticks. This board doesn't say which channel each one is on.");
        return used == 1 ? new Finding(n, 2, "All " + places.Length + " sticks are on the same channel, so half the memory speed is lost.", "Move one stick. With two sticks, the second and fourth slot from the processor are usually right. The board's manual shows it.") : new Finding(n, 0, places.Length + " sticks on " + used + " channels.");
    }

    // ---- processor. perf: percent of the base clock that one busy core reached
    public static Finding Boost(double perf, double baseMhz, int cap, int mode, bool battery)
    {
        const string n = "CPU Boost"; if (battery) return new Finding(n, 3, "The PC runs on battery. Plug it in and run the checkup again."); if (!(perf > 0) || !(baseMhz > 0)) return new Finding(n, 3, "Windows didn't give a clock speed."); string at = (baseMhz * perf / 100000).ToString("0.0") + " GHz", b = (baseMhz / 1000).ToString("0.0#") + " GHz";
        if (perf >= 106) return new Finding(n, 0, "A busy core reached " + at + ", above its base speed of " + b + ".");
        if (cap > 0 && cap < 100) return new Finding(n, 2, "Stays at " + at + ". The power plan holds the processor to " + cap + "%.", "In the power plan's advanced settings, set Maximum processor state to 100%, or pick the Balanced plan.", "#16", "Open Graphics & Power");
        if (mode == 0) return new Finding(n, 2, "Stays at " + at + ". Boost is turned off in the power plan.", "Pick another power plan, for example Balanced.", "#16", "Open Graphics & Power");
        return new Finding(n, 2, "Stays at " + at + " and never goes above its base speed of " + b + ".", "Look in the BIOS for Turbo Boost (Intel) or Core Performance Boost (AMD) and turn it on.");
    }
    public static Finding Plan(string id, string name) { return id == "a1841308-3541-4fab-bc81-f71556f20b4a" ? new Finding("Power Plan", 2, "Power Saver is on, which keeps the processor slow.", "Pick Balanced. It's just as fast in games as the high performance plans on most PCs.", "#16", "Open Graphics & Power") : new Finding("Power Plan", 0, (name == "" ? "Your power plan" : name) + " doesn't hold the PC back."); }

    // ---- screens and graphics
    public static Finding Refresh(string screen, int w, int h, int now, int best)
    {
        string n = "Refresh Rate, " + screen, size = w + " x " + h; if (now <= 1 || best <= 1) return new Finding(n, 3, "Windows doesn't say how fast this screen runs."); if (now >= best - 2) return new Finding(n, 0, now + " Hz, the fastest this screen offers at " + size + ".");
        return new Finding(n, best - now >= 15 ? 2 : 1, "Runs at " + now + " Hz but can do " + best + " Hz at " + size + ".", "Pick " + best + " Hz in Windows' display settings. If you lowered it on purpose, leave it.", "ms-settings:display-advanced", "Open Display Settings");
    }
    public static bool Built(string gpu) { return Regex.IsMatch(gpu ?? "", @"Intel(?!.*Arc\(TM\) [AB]\d)|Radeon(\(TM\))? (\d{3}M? )?Graphics|Radeon(\(TM\))? \d{3}M|Vega \d+ Graphics|Qualcomm|Adreno", RegexOptions.IgnoreCase); }
    public static bool DualGpu(out string igpu, out string dgpu)
    {
        igpu = ""; dgpu = "";
        try
        {
            List<ManagementBaseObject> all = Specs.Wmi("SELECT Name, PNPDeviceID, ConfigManagerErrorCode FROM Win32_VideoController")
                .Where(x => Specs.Str(x, "PNPDeviceID").StartsWith("PCI", StringComparison.OrdinalIgnoreCase) && Specs.Val(x, "ConfigManagerErrorCode") == 0)
                .ToList();
            ManagementBaseObject integrated = all.FirstOrDefault(x => Built(Specs.Str(x, "Name")));
            ManagementBaseObject discrete = all.Where(x => !Built(Specs.Str(x, "Name"))).OrderByDescending(x => Specs.Vram(Specs.Str(x, "Name"))).FirstOrDefault();
            if (integrated != null && discrete != null) { igpu = Specs.Str(integrated, "Name"); dgpu = Specs.Str(discrete, "Name"); return true; }
        }
        catch (Exception) { }
        return false;
    }
    public static Finding Plugged(string main, string card, bool laptop) { return card == "" || laptop ? null : Built(main) && !Built(card) ? new Finding("Screen Connection", 2, "The main screen runs on the processor's own graphics (" + main + "), not on the " + card + ".", "Plug the screen's cable into the graphics card, lower on the back of the PC, instead of the motherboard.") : new Finding("Screen Connection", 0, "The main screen runs on the " + main + "."); }
    public static Finding SelfGpu(string igpu, string dgpu, bool onIgpu)
    {
        if (string.IsNullOrEmpty(igpu) || string.IsNullOrEmpty(dgpu)) return null;
        const string n = "RevoScope GPU";
        return onIgpu
            ? new Finding(n, 0, "Set to render on integrated graphics (" + igpu + ") instead of the " + dgpu + ".")
            : new Finding(n, 1, "This PC has integrated graphics (" + igpu + "), so RevoScope doesn't need to render on the " + dgpu + ".", "Set RevoScope to render on your integrated GPU in Graphics & Power so your discrete GPU stays free for games. Takes effect next time RevoScope opens.", "#16", "Open Graphics & Power");
    }
    public static bool Resizes(string card) { return Regex.IsMatch(card ?? "", @"RTX\s*(PRO\s*)?[3-9]\d{3}|RX\s*(5[5-7]\d\d|[6-9]\d{3})|Arc\(TM\)\s*[AB]\d{3}", RegexOptions.IgnoreCase); }
    public static string RebarState(out bool? on)
    {
        on = null;
        try
        {
            ManagementBaseObject g = Specs.Wmi("SELECT Name, PNPDeviceID FROM Win32_VideoController").Where(x => Specs.Str(x, "PNPDeviceID").StartsWith("PCI")).OrderBy(x => Built(Specs.Str(x, "Name")) ? 1 : 0).ThenByDescending(x => Specs.Vram(Specs.Str(x, "Name"))).FirstOrDefault();
            if (g == null) return "Unknown";
            string card = Specs.Str(g, "Name"), id = Specs.Str(g, "PNPDeviceID");
            if (Built(card) || !Resizes(card)) return "Not supported";
            uint d;
            if (CM_Locate_DevNodeW(out d, id, 0) != 0) return "Unknown";
            long win = Window(d);
            if (win <= 0) return "Unknown";
            on = win > 512;
            return on.Value ? "Enabled" : "Disabled";
        }
        catch (Exception) { return "Unknown"; }
    }
    public static Finding Bar(string card, long windowMb)
    {
        const string n = "Resizable BAR"; if (!Resizes(card)) return card == "" ? null : new Finding(n, 0, "The " + card + " doesn't support it, so there's nothing to turn on."); if (windowMb <= 0) return new Finding(n, 3, "Windows doesn't say how the card is reached.");
        return windowMb > 512 ? new Finding(n, 0, "On. The processor reaches all of the card's memory at once.") : new Finding(n, 2, "Off. The processor reaches the card's memory only in " + windowMb + " MB pieces, which costs speed in many games.", "In the BIOS, turn on Above 4G Decoding and Resizable BAR (also called Smart Access Memory), and turn CSM off if it's on. If Windows doesn't start afterwards, turn CSM back on.");
    }
    public static Finding Lanes(string card, int now, int max) { const string n = "Graphics Card Slot"; if (card == "") return null; if (now <= 0 || max <= 0) return new Finding(n, 3, "Windows doesn't say how the card is connected."); return now >= max ? new Finding(n, 0, "Uses all " + max + " lanes the card has.") : new Finding(n, now * 2 >= max && now >= 8 ? 1 : 2, "Uses " + now + " of the " + max + " lanes the card has.", now >= 8 ? "This usually costs very little. On some boards, an SSD in a certain slot takes half of the lanes. The manual tells which one." : "Put the card in the top slot and check that it sits firmly. On some boards, an SSD in a certain slot takes lanes away."); }
    static string Ago(DateTime d, DateTime now) { int m = Math.Max(0, (now.Year - d.Year) * 12 + now.Month - d.Month); return m < 1 ? "this month" : m < 24 ? m + (m == 1 ? " month ago" : " months ago") : m / 12 + " years ago"; }
    public static Finding Driver(string card, DateTime at, DateTime now) { const string n = "Graphics Driver"; if (card == "") return null; if (at.Year < 2010) return new Finding(n, 3, "The driver has no date."); return (now - at).TotalDays > 270 ? new Finding(n, 1, "From " + at.ToString("d MMM yyyy") + ", " + Ago(at, now) + ".", "Newer drivers often run new games better. If everything runs well, there's no hurry.", "#19", "Open Drivers") : new Finding(n, 0, "From " + at.ToString("d MMM yyyy") + ", " + Ago(at, now) + "."); }
    public static Finding Bios(string version, DateTime at, DateTime now) { const string n = "BIOS"; if (at.Year < 2010) return new Finding(n, 3, "The BIOS has no date."); string v = (version == "" ? "" : "Version " + version + ", ") + at.ToString("d MMM yyyy") + ", " + Ago(at, now) + "."; return (now - at).TotalDays > 540 ? new Finding(n, 1, v, "Look for a newer one on the board maker's page. Newer versions can fix stability, memory and processor problems. Follow the maker's steps, and never turn the PC off during the update.", "#19", "Open Drivers") : new Finding(n, 0, v); }

    // ---- drives and network
    public static Finding Room(string drive, double free, double size) { string n = "Space on Drive " + drive.TrimEnd(':'), gb = (free / 1073741824.0).ToString("0") + " GB free"; return free < size * 0.08 || free < 15e9 ? new Finding(n, 1, "Only " + gb + ". Windows and SSDs get slower when they're nearly full.", "Free up some space.", "#14", "Open Disk Cleanup") : new Finding(n, 0, gb + "."); }
    public static Finding Disk(string drive, bool? spins, bool windows) { return spins != true ? null : windows ? new Finding("Windows Drive", 2, "Windows is on a hard drive (" + drive + "), which makes everything slow.", "Moving Windows to an SSD is the biggest upgrade this PC can get.") : new Finding("Drive " + drive.TrimEnd(':'), 1, "This is a hard drive. Games on it load slowly and can stutter.", "Keep the games you play on an SSD."); }
    public static Finding Cable(string card, double bits) { if (Regex.IsMatch(card, @"Wi-?Fi|Wireless|802\.11|WLAN|Bluetooth|Virtual|VPN|TAP", RegexOptions.IgnoreCase) || bits < 1e6) return null; return bits <= 1.01e8 ? new Finding("Network Cable", 1, "Connected at only " + (bits / 1e6).ToString("0") + " Mbps.", "This is often a damaged or very old cable. Try another one, and another port on the router.") : new Finding("Network Cable", 0, "Connected at " + (bits / 1e9).ToString("0.#") + " Gbps."); }
    public static Finding Mode(bool? on) { return on == false ? new Finding("Game Mode", 1, "Off, so Windows may start updates and other work while you play.", "Turn it on, unless you turned it off for a reason.", "#16", "Open Graphics & Power") : new Finding("Game Mode", 0, "On."); }

    // ---- reading the PC
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string src, IntPtr data, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr data, out IntPtr c);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q); [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr c, uint fmt, ref int size, out int count, IntPtr buf);
    [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid plan, ref Guid sub, ref Guid what, out uint v);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFileW(string n, uint a, uint s, IntPtr p, uint c, uint f, IntPtr t);
    [DllImport("kernel32.dll")] static extern bool DeviceIoControl(SafeFileHandle h, uint code, int[] i, int n, byte[] o, int m, out int got, IntPtr z);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint d, string id, uint f); [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint p, uint d, uint f); [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint d, StringBuilder b, int n, uint f);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_First_Log_Conf(out IntPtr c, uint d, uint f); [DllImport("cfgmgr32.dll")] static extern int CM_Free_Log_Conf_Handle(IntPtr c); [DllImport("cfgmgr32.dll")] static extern int CM_Free_Res_Des_Handle(IntPtr r);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Next_Res_Des(out IntPtr r, IntPtr from, uint type, out uint got, uint f); [DllImport("cfgmgr32.dll")] static extern int CM_Get_Res_Des_Data_Size(out uint n, IntPtr r, uint f); [DllImport("cfgmgr32.dll")] static extern int CM_Get_Res_Des_Data(IntPtr r, byte[] b, uint n, uint f);
    [StructLayout(LayoutKind.Sequential)] struct Key { public Guid G; public uint Id; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint d, ref Key k, out uint type, byte[] b, ref uint n, uint f);

    static double TopPerf()   // keeps one core busy for a moment and asks Windows how far above its base clock the fastest one went
    {
        IntPtr q, c; if (PdhOpenQueryW(null, IntPtr.Zero, out q) != 0) return 0; bool stop = false; Thread t = new Thread(delegate() { double x = 1; while (!Volatile.Read(ref stop)) x = Math.Sqrt(x + 1); GC.KeepAlive(x); }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        try
        {
            if (PdhAddEnglishCounterW(q, @"\Processor Information(*)\% Processor Performance", IntPtr.Zero, out c) != 0) return 0; t.Start(); double best = 0; Thread.Sleep(300); PdhCollectQueryData(q);
            for (int k = 0; k < 4; k++)
            {
                Thread.Sleep(400); PdhCollectQueryData(q); int size = 0, n; PdhGetFormattedCounterArrayW(c, 0x8200, ref size, out n, IntPtr.Zero); if (size == 0) continue; IntPtr b = Marshal.AllocHGlobal(size);
                try { if (PdhGetFormattedCounterArrayW(c, 0x8200, ref size, out n, b) != 0) continue; for (int i = 0; i < n; i++) if ((uint)Marshal.ReadInt32(b, i * 24 + 8) <= 1 && !Marshal.PtrToStringUni(Marshal.ReadIntPtr(b, i * 24)).Contains("_Total")) best = Math.Max(best, BitConverter.Int64BitsToDouble(Marshal.ReadInt64(b, i * 24 + 16))); } finally { Marshal.FreeHGlobal(b); }
            }
            return best;
        }
        finally { Volatile.Write(ref stop, true); PdhCloseQuery(q); }
    }
    static int Setting(Guid plan, string what) { Guid sub = new Guid("54533251-82be-4824-96c1-47b60b740d00"), w = new Guid(what); uint v; return PowerReadACValueIndex(IntPtr.Zero, ref plan, ref sub, ref w, out v) == 0 ? (int)v : -1; }
    static bool? Spins(string root) { using (SafeFileHandle h = CreateFileW(@"\\.\" + root.Substring(0, 2), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { if (h.IsInvalid) return null; byte[] o = new byte[12]; int got; return DeviceIoControl(h, 0x2D1400, new[] { 7, 0, 0 }, 12, o, 12, out got, IntPtr.Zero) && got >= 9 ? (bool?)(o[8] != 0) : null; } }
    static long Window(uint d)   // the largest piece of the card's memory the processor can reach at once, in MB. Large ones have a type of their own that Win32_DeviceMemoryAddress leaves out
    {
        IntPtr c; if (CM_Get_First_Log_Conf(out c, d, 2) != 0) return 0; long best = 0; IntPtr r = c, next; uint t, n; List<IntPtr> all = new List<IntPtr>();
        while (all.Count < 60 && CM_Get_Next_Res_Des(out next, r, 0, out t, 0) == 0) { all.Add(next); if ((t == 1 || t == 7) && CM_Get_Res_Des_Data_Size(out n, next, 0) == 0 && n >= 24) { byte[] b = new byte[n]; if (CM_Get_Res_Des_Data(next, b, n, 0) == 0) best = Math.Max(best, (long)((BitConverter.ToUInt64(b, 16) - BitConverter.ToUInt64(b, 8) + 1) / 1048576)); } r = next; }
        foreach (IntPtr x in all) CM_Free_Res_Des_Handle(x); CM_Free_Log_Conf_Handle(c); return best;
    }
    static int Prop(uint d, uint id) { Key k = new Key { G = new Guid("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62"), Id = id }; uint t, n = 4; byte[] b = new byte[4]; return CM_Get_DevNode_PropertyW(d, ref k, out t, b, ref n, 0) == 0 && n == 4 ? BitConverter.ToInt32(b, 0) : 0; }
    static int[] Width(uint d, string maker)   // AMD cards have a bridge of their own in front of the chip, and only that one shows how the card is really connected
    {
        int now = Prop(d, 10), max = Prop(d, 12); uint p = d; for (int i = 0; i < 4 && CM_Get_Parent(out p, p, 0) == 0; i++) { StringBuilder s = new StringBuilder(300); if (CM_Get_Device_IDW(p, s, 300, 0) != 0 || s.ToString().IndexOf(maker, StringComparison.OrdinalIgnoreCase) < 0) break; int a = Prop(p, 10), b = Prop(p, 12); if (a > 0 && (now == 0 || a < now)) now = a; if (b > 0 && (max == 0 || b < max)) max = b; }
        return new[] { now, max };
    }

    public static List<Finding> Run(Action<string> say)
    {
        List<Finding> l = new List<Finding>(); DateTime now = DateTime.Now; bool battery = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline, laptop = (SystemInformation.PowerStatus.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0 && SystemInformation.PowerStatus.BatteryChargeStatus != BatteryChargeStatus.Unknown;
        Action<string, Action> part = delegate(string name, Action a) { say(name); try { a(); } catch (Exception e) { l.Add(new Finding(name, 3, e.Message.Trim())); } }; Action<Finding> add = c => { if (c != null) l.Add(c); };
        part("CPU Boost", delegate { Guid p = Plans.Active(); double mhz = 0; using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) mhz = Convert.ToDouble(k.GetValue("~MHz")); add(Boost(battery ? 0 : TopPerf(), mhz, Setting(p, "bc5038f7-23e0-4960-96da-33abaf5935ec"), Setting(p, "be337238-0d82-4146-a960-4f3749d470c7"), battery)); });
        part("Power Plan", delegate { Guid p = Plans.Active(); add(Plan(p.ToString(), Plans.All().Where(x => x.Key == p).Select(x => x.Value).FirstOrDefault() ?? "")); });
        part("Memory Speed", delegate { List<ManagementBaseObject> m = Specs.Wmi("SELECT ConfiguredClockSpeed, Speed, SMBIOSMemoryType, PartNumber, DeviceLocator, BankLabel FROM Win32_PhysicalMemory"); if (m.Count == 0) { add(Speed(0, 0, 0, new string[0])); return; } add(Speed((int)m.Min(x => Specs.Val(x, "ConfiguredClockSpeed")), (int)m.Min(x => Specs.Val(x, "Speed")), (int)Specs.Val(m[0], "SMBIOSMemoryType"), m.Select(x => Specs.Str(x, "PartNumber")).ToArray())); if (!laptop) add(Channels(m.Select(x => Specs.Str(x, "BankLabel") + " " + Specs.Str(x, "DeviceLocator")).ToArray())); });
        string card = ""; part("Graphics Card", delegate
        {
            List<ManagementBaseObject> allGpus = Specs.Wmi("SELECT Name, DriverDate, PNPDeviceID, ConfigManagerErrorCode FROM Win32_VideoController").Where(x => Specs.Str(x, "PNPDeviceID").StartsWith("PCI", StringComparison.OrdinalIgnoreCase)).ToList();
            ManagementBaseObject g = allGpus.OrderBy(x => Built(Specs.Str(x, "Name")) ? 1 : 0).ThenByDescending(x => Specs.Vram(Specs.Str(x, "Name"))).FirstOrDefault(); if (g == null) return; card = Specs.Str(g, "Name"); string id = Specs.Str(g, "PNPDeviceID"); uint d;
            if (!Built(card) && CM_Locate_DevNodeW(out d, id, 0) == 0) { add(Bar(card, Window(d))); Match v = Regex.Match(id, @"VEN_[0-9A-F]{4}", RegexOptions.IgnoreCase); int[] w = Width(d, v.Value); if (!laptop) add(Lanes(card, w[0], w[1])); }
            DateTime at; try { at = ManagementDateTimeConverter.ToDateTime(Specs.Str(g, "DriverDate")); } catch (Exception) { at = DateTime.MinValue; } add(Driver(card, at, now));
            List<ManagementBaseObject> activeGpus = allGpus.Where(x => Specs.Val(x, "ConfigManagerErrorCode") == 0).ToList();
            ManagementBaseObject integrated = activeGpus.FirstOrDefault(x => Built(Specs.Str(x, "Name")));
            ManagementBaseObject discrete = activeGpus.Where(x => !Built(Specs.Str(x, "Name"))).OrderByDescending(x => Specs.Vram(Specs.Str(x, "Name"))).FirstOrDefault();
            if (integrated != null && discrete != null) add(SelfGpu(Specs.Str(integrated, "Name"), Specs.Str(discrete, "Name"), AppGpu.SelfOnIgpu()));
        });
        part("Screens", delegate { List<Specs.Screen> s = Specs.Screens(); if (s.Count > 0) add(Plugged(s.OrderByDescending(x => x.Main).First().Card, card, laptop)); int n = 1; foreach (Specs.Screen x in s.OrderByDescending(y => y.Main)) add(Refresh(x.Main ? "Main Screen" : "Screen " + ++n, x.W, x.H, x.Hz, x.Best)); });
        part("Game Mode", delegate { Tweak t = Tweaks.Sample().FirstOrDefault(x => x.Id == "gamemode"); add(Mode(t == null ? null : t.On)); });
        part("Drives", delegate { string win = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); foreach (DriveInfo d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady && x.TotalSize > 60e9)) { bool w = d.Name.Equals(win, StringComparison.OrdinalIgnoreCase); add(Disk(d.Name.Substring(0, 2), Spins(d.Name), w)); if (w || d.TotalFreeSpace < d.TotalSize * 0.08) add(Room(d.Name.Substring(0, 2), d.TotalFreeSpace, d.TotalSize)); } });
        part("Network Cable", delegate { foreach (ManagementBaseObject n in Specs.Wmi("SELECT Name, Speed, NetConnectionStatus, PNPDeviceID FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE").Where(x => Specs.Str(x, "NetConnectionStatus") == "2" && (Specs.Str(x, "PNPDeviceID").StartsWith("PCI") || Specs.Str(x, "PNPDeviceID").StartsWith("USB")))) add(Cable(Specs.Str(n, "Name"), Specs.Val(n, "Speed"))); });
        part("BIOS", delegate { ManagementBaseObject b = Specs.Wmi("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").First(); DateTime at; try { at = ManagementDateTimeConverter.ToDateTime(Specs.Str(b, "ReleaseDate")).Date; } catch (Exception) { at = DateTime.MinValue; } add(Bios(Specs.Str(b, "SMBIOSBIOSVersion"), at, now)); });
        int[] rank = { 4, 1, 0, 2, 3 }; return l.Select((c, i) => new { c, i }).OrderBy(x => rank[x.c.State]).ThenBy(x => x.i).Select(x => x.c).ToList();   // what costs speed first
    }
    public static string Summary(List<Finding> l)
    {
        int bad = l.Count(c => c.State == 2), look = l.Count(c => c.State == 1), good = l.Count(c => c.State == 0), no = l.Count(c => c.State == 3), own = l.Count(c => c.State == 4);
        return (bad + look == 0 ? "Nothing found that costs this PC speed." : (bad > 0 ? (bad == 1 ? "One thing costs" : bad + " things cost") + " this PC speed. " : "") + (look > 0 ? (look == 1 ? "One thing is" : look + " things are") + " worth a look." : "")).Trim() + " " + good + " of " + l.Count + " checks are good" + (no > 0 ? ", and " + no + " couldn't be done" : "") + "." + (own == 0 ? "" : " " + own + (own == 1 ? " is" : " are") + " as you want " + (own == 1 ? "it." : "them."));
    }
    public static string Text(List<Finding> l) { StringBuilder b = new StringBuilder("PC CHECKUP, " + DateTime.Now.ToString("d MMM yyyy") + "\r\n" + Summary(l) + "\r\n\r\n"); foreach (Finding c in l) { b.AppendLine(c.Verdict.PadRight(14) + c.Name + ": " + c.Found); if (c.Todo != "") b.AppendLine("".PadRight(14) + c.Todo); } return b.ToString(); }
}

static partial class Specs
{
    public class Screen { public bool Main; public string Card; public int W, H, Hz, Best; }
    public static List<Screen> Screens()   // the ones in use, with the fastest rate each one offers at the resolution it runs now
    {
        List<Screen> l = new List<Screen>(); for (int i = 0; i < 32; i++)
        {
            DisplayDevice d = new DisplayDevice(); d.cb = Marshal.SizeOf(d); if (!EnumDisplayDevices(null, i, ref d, 0)) break; if ((d.Flags & 1) == 0) continue; DevMode m = new DevMode(); m.Size = (short)Marshal.SizeOf(m); if (!EnumDisplaySettings(d.Name, -1, ref m)) continue; Screen s = new Screen { Main = (d.Flags & 4) != 0, Card = d.Text, W = m.Width, H = m.Height, Hz = m.Hz, Best = m.Hz };
            for (int k = 0; k < 4000; k++) { DevMode x = new DevMode(); x.Size = (short)Marshal.SizeOf(x); if (!EnumDisplaySettings(d.Name, k, ref x)) break; if (x.Width == m.Width && x.Height == m.Height && x.Bpp == m.Bpp && (x.Flags & 2) == 0) s.Best = Math.Max(s.Best, x.Hz); } l.Add(s);
        }
        return l;
    }
}

partial class Form1
{
    readonly Panel checkPanel = new Panel(); readonly Grid checkGrid = new Grid(); readonly TextBox checkText = new TextBox(); readonly Button checkRun = new Button(), checkOpen = new Button(), checkCopy = new Button(), checkMine = new Button(); readonly Label checkNote = new Label(); readonly ContextMenuStrip checkMenu = new ContextMenuStrip(); List<Finding> checks; string checkPicked; bool checkBusy;
    void BuildCheckup()
    {
        Sheet(checkGrid, "Checks", new[] { "Check", "Result", "What It Found", "What Helps" }, new[] { 18, 11, 35, 36 }, delegate(int i) { }, delegate(string k) { checkPicked = k; ShowChecks(); }, checkMenu); checkMenu.Items.Add("Copy Results", null, delegate { if (checks != null) CopyText(Checkup.Text(checks)); }); Dress(checkMenu); checkGrid.Visible = true;
        checkText.Multiline = true; checkText.ReadOnly = true; checkText.ScrollBars = ScrollBars.Vertical; checkText.BorderStyle = BorderStyle.None; checkText.BackColor = Skin.Panel; checkText.ForeColor = Skin.Text; checkText.Dock = DockStyle.Fill; checkText.AccessibleName = "What the check means"; checkText.HandleCreated += delegate { SetWindowTheme(checkText.Handle, "DarkMode_Explorer", null); };
        Panel edge = new Panel { Dock = DockStyle.Bottom, Height = Skin.S(130), BackColor = Skin.Panel, Padding = new Padding(Skin.S(12), Skin.S(10), Skin.S(4), Skin.S(8)) }; edge.Controls.Add(checkText); checkPanel.Dock = DockStyle.Fill; checkPanel.Visible = false; checkPanel.BackColor = Skin.Back; checkPanel.Controls.Add(checkGrid); checkPanel.Controls.Add(edge);
        checkRun.Text = "Run Checkup"; checkOpen.Text = "Open Drivers"; checkCopy.Text = "Copy Results"; checkMine.Text = "This Is on Purpose"; checkMine.Click += delegate { Finding f = PickedCheck(); if (f == null) return; bool own = f.State != 4; if (own) f.Was = f.State; f.State = own ? 4 : f.Was; if (TestMode == 0) Remember("Purpose " + f.Name, own ? 1 : 0); ShowChecks(); }; foreach (Button b in new[] { checkRun, checkOpen, checkMine, checkCopy }) { b.AutoSize = true; Flat(b); b.Visible = false; } checkNote.AutoSize = true; checkNote.Visible = false; checkNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0); checkNote.ForeColor = Skin.Muted;
        checkRun.Click += delegate { RunChecks(); }; checkCopy.Click += delegate { if (checks != null) { CopyText(Checkup.Text(checks)); checkNote.Text = "Copied. It has no serial numbers or addresses."; } }; checkOpen.Click += delegate { OpenCheck(); };
    }
    void CheckView(int v) { bool on = v == 21; checkPanel.Visible = checkRun.Visible = checkCopy.Visible = checkNote.Visible = on; checkOpen.Visible = checkMine.Visible = false; if (!on) return; if (checks == null) RunChecks(); else ShowChecks(); }
    Finding PickedCheck() { return checks == null ? null : checks.FirstOrDefault(c => c.Name == checkPicked); }
    void OpenCheck() { Finding c = PickedCheck(); if (c == null || c.Open == "") return; if (c.Open[0] == '#') SetView(int.Parse(c.Open.Substring(1))); else Settings(c.Open); }
    void RunChecks()
    {
        if (checkBusy) return; checkBusy = true; checkRun.ForeColor = Skin.Muted; checkNote.Text = "Checking..."; checkText.Text = "This takes a few seconds. It only looks and changes nothing.";
        new Thread(delegate() { List<Finding> l = null; string bad = null; try { l = Checkup.Run(s => { try { BeginInvoke((Action)delegate { if (checkBusy) checkNote.Text = "Checking: " + s; }); } catch (InvalidOperationException) { } }); } catch (Exception e) { bad = e.Message; } try { BeginInvoke((Action)delegate { checkBusy = false; checkRun.ForeColor = Skin.Text; checkNote.Text = bad ?? ""; if (l != null) { foreach (Finding f in l.Where(q => (q.State == 1 || q.State == 2) && Setting("Purpose " + q.Name, 0) == 1)) { f.Was = f.State; f.State = 4; } checks = l; checkPicked = null; } ShowChecks(); }); } catch (InvalidOperationException) { } }) { IsBackground = true, Name = "checkup" }.Start();
    }
    void ShowChecks()
    {
        List<Finding> l = checks ?? new List<Finding>(); Fill(checkGrid, l.Select(c => c.Name).ToList(), l.Select(c => new[] { c.Name, c.Verdict, c.Found, c.Todo }).ToList(), l.Select(c => c.State == 0 || c.State == 4).ToList(), l.Select(c => Wrap(c.Found) + (c.Todo == "" ? "" : "\n\n" + Wrap(c.Todo))).ToArray(), -1, checkPicked); if (view != 21) return;
        Finding p = PickedCheck(); checkMine.Visible = p != null && (p.State == 1 || p.State == 2 || p.State == 4); checkMine.Text = p != null && p.State == 4 ? "Check It Again" : "This Is on Purpose"; checkOpen.Visible = p != null && p.Open != ""; if (p != null && p.Open != "") checkOpen.Text = p.Button; if (checks != null && !checkBusy) checkText.Text = p == null ? Checkup.Summary(l) + "\r\n\r\nClick a line above to read all of it." : p.Name + ": " + p.Verdict + "\r\n\r\n" + p.Found + (p.Todo == "" ? "" : "\r\n\r\n" + p.Todo);
    }
}
