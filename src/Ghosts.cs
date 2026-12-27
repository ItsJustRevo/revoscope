// RevoScope - devices Windows remembers although they aren't connected, the ones Device Manager only shows with "Show hidden devices".
// One mouse or headset leaves a dozen entries, so they're put together by the container ID Windows gives each physical device.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

class Ghost { public string Name, Box; public List<string> Ids = new List<string>(); public DateTime Seen; public bool Here; }   // Here: the same device is also connected right now, so these are left from another port or mode

static class Ghosts
{
    [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Set; public int Id; public PropKey(string g, int i) { Set = new Guid(g); Id = i; } }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int len, string filter, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, int len, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out int node, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(int node, ref PropKey key, out int type, byte[] buffer, ref int size, int flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Uninstall_DevNode(int node, int flags);
    const int NoSuchDevice = 13, Phantom = 1; const string Device = "a45c254e-df1c-4efd-8020-67d146a850e0", When = "83da6326-97a6-4088-9453-a1923f573b29";
    static readonly PropKey Desc = new PropKey(Device, 2), Class = new PropKey(Device, 9), Friendly = new PropKey(Device, 14), Bus = new PropKey("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4), Box = new PropKey("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2), Arrived = new PropKey(When, 102), Left = new PropKey(When, 103);
    static readonly Guid Computer = new Guid("00000000-0000-0000-ffff-ffffffffffff");   // parts inside the PC all carry this one
    static readonly string[] Hardware = { "USB", "HID", "PCI", "DISPLAY", "USBSTOR", "SCSI", "HDAUDIO" }, Inside = { "PCI", "DISPLAY", "SCSI", "HDAUDIO", "USB", "USBSTOR" };
    static readonly string[] Windows_ = { "System", "Processor", "Firmware", "Computer", "Volume", "VolumeSnapshot", "SoftwareDevice", "SoftwareComponent" }, Printers = { "Printer", "PrintQueue", "PNPPrinters", "WSDPrintDevice" };

    class Entry { public string Id, Kind, Name, Bus, Class; public Guid Box; public bool Here; public DateTime Seen; }
    static byte[] Raw(int node, PropKey k) { int type, n = 0; CM_Get_DevNode_PropertyW(node, ref k, out type, null, ref n, 0); if (n <= 0) return null; byte[] b = new byte[n]; return CM_Get_DevNode_PropertyW(node, ref k, out type, b, ref n, 0) == 0 ? b : null; }
    static string Text(int node, PropKey k) { byte[] b = Raw(node, k); return b == null ? "" : Encoding.Unicode.GetString(b).TrimEnd('\0').Trim(); }
    static DateTime Time(int node, PropKey k) { byte[] b = Raw(node, k); try { return b == null || b.Length != 8 ? DateTime.MinValue : DateTime.FromFileTime(BitConverter.ToInt64(b, 0)); } catch (ArgumentException) { return DateTime.MinValue; } }
    public static bool Connected(string id) { int node; return CM_Locate_DevNodeW(out node, id, 0) != NoSuchDevice; }   // anything but a clear "not there" counts as connected

    static List<Entry> All()
    {
        int n; List<Entry> l = new List<Entry>(); if (CM_Get_Device_ID_List_SizeW(out n, null, 0) != 0 || n < 2) return l; char[] c = new char[n]; if (CM_Get_Device_ID_ListW(null, c, n, 0) != 0) return l;
        foreach (string id in new string(c).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int node; if (id.IndexOf('\\') < 1 || CM_Locate_DevNodeW(out node, id, Phantom) != 0) continue; byte[] g = Raw(node, Box); Entry e = new Entry { Id = id, Kind = id.Substring(0, id.IndexOf('\\')).ToUpperInvariant(), Class = Text(node, Class), Box = g != null && g.Length == 16 ? new Guid(g) : Guid.Empty, Here = Connected(id) };
            e.Name = Text(node, Friendly); if (e.Name == "") e.Name = Text(node, Desc); e.Bus = Text(node, Bus); if (!e.Here) { DateTime a = Time(node, Arrived), b = Time(node, Left); e.Seen = a > b ? a : b; } l.Add(e);
        }
        return l;
    }
    static string Called(List<Entry> l)   // what the device calls itself, instead of "USB Input Device"
    {
        Entry top = l.FirstOrDefault(e => e.Kind == "USB" && e.Id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0 && e.Bus != ""); if (top != null) return top.Bus; string bus = l.Where(e => e.Bus != "" && e.Kind == "USB").GroupBy(e => e.Bus).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(); if (bus != null) return bus;
        return l.OrderBy(e => Array.IndexOf(Hardware, e.Kind) < 0 ? 1 : 0).ThenBy(e => e.Name.StartsWith("HID") || e.Name.StartsWith("USB ") || e.Name.StartsWith("Generic") ? 1 : 0).Select(e => e.Name).FirstOrDefault(x => x != "") ?? "Unknown device";
    }
    // Left out: what Windows makes itself, Bluetooth, because removing it can undo the pairing, and printers, because their queue would stop working
    public static List<Ghost> Find(bool any)   // any: also software-only devices, for tests
    {
        List<Ghost> found = new List<Ghost>();
        foreach (IGrouping<Guid, Entry> g in All().GroupBy(e => e.Box))
        {
            if (g.Key == Guid.Empty) continue; List<Entry> gone = g.Where(e => !e.Here && e.Kind != "ROOT").ToList(); if (gone.Count == 0) continue;
            if (g.Key == Computer) { foreach (Entry e in gone) if (Inside.Contains(e.Kind) && !Windows_.Contains(e.Class) && !Printers.Contains(e.Class) && !e.Id.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase)) found.Add(new Ghost { Name = e.Name != "" ? e.Name : Called(new List<Entry> { e }), Box = e.Id, Ids = { e.Id }, Seen = e.Seen }); continue; }
            if (g.Any(e => e.Kind.StartsWith("BTH") || e.Kind == "ROOT" || Printers.Contains(e.Class)) || !any && !gone.Any(e => Hardware.Contains(e.Kind))) continue;
            found.Add(new Ghost { Name = Called(g.ToList()), Box = g.Key.ToString(), Ids = gone.Select(e => e.Id).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(), Seen = gone.Max(e => e.Seen), Here = g.Any(e => e.Here) });
        }
        return found.OrderBy(x => x.Seen).ToList();
    }
    public static string Say(Ghost g)
    {
        string n = g.Ids.Count + (g.Ids.Count == 1 ? " entry" : " entries"); return g.Here ? "Connected now. " + n + " left from another port or mode" : n + (g.Seen == DateTime.MinValue ? ", not connected" : ", last connected " + g.Seen.ToString("MMM d, yyyy"));
    }
    public static int Drop(IEnumerable<string> ids)   // needs administrator rights. Each one is looked at again, and skipped if it's connected by now
    {
        int done = 0, node; foreach (string id in ids.OrderByDescending(x => x.StartsWith("USB", StringComparison.OrdinalIgnoreCase) ? 0 : 1)) if (!Connected(id) && CM_Locate_DevNodeW(out node, id, Phantom) == 0 && CM_Uninstall_DevNode(node, 0) == 0) done++; return done;
    }
}
