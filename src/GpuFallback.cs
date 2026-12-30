// RevoScope - Windows DXGI + PDH fallback for GPUs LibreHardwareMonitor does not enumerate (e.g. Qualcomm Adreno).
// Read-only, zero PDH overhead when LibreHardwareMonitor already reports every hardware adapter.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;

class GpuFallback
{
    class Adapter
    {
        public string Name;
        public string LuidTag;
        public uint VendorId;
        public double DedicatedMb;
        public double SharedMb;
        public double CoreLoad;
        public double Load3d;
        public double UsedDedMb;
        public double UsedShrMb;
        public double UpdateMs;
    }

    class GStat { public double Min = double.MaxValue, Max = double.MinValue, Sum, N; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIFactory1
    {
        // IDXGIObject (4 slots)
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);
        // IDXGIFactory (5 slots)
        [PreserveSig] int EnumAdapters(uint adapter, out IntPtr ppAdapter);
        [PreserveSig] int MakeWindowAssociation(IntPtr windowHandle, uint flags);
        [PreserveSig] int GetWindowAssociation(out IntPtr windowHandle);
        [PreserveSig] int CreateSwapChain(IntPtr device, IntPtr desc, out IntPtr swapChain);
        [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr adapter);
        // IDXGIFactory1 (2 slots)
        [PreserveSig] int EnumAdapters1(uint adapter, out IDXGIAdapter1 ppAdapter);
        [PreserveSig] int IsCurrent();
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIAdapter1
    {
        // IDXGIObject (4 slots)
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);
        // IDXGIAdapter (3 slots)
        [PreserveSig] int EnumOutputs(uint output, out IntPtr outputObj);
        [PreserveSig] int GetDesc(IntPtr desc);
        [PreserveSig] int CheckInterfaceSupport(ref Guid interfaceName, out long umdVersion);
        // IDXGIAdapter1 (1 slot)
        [PreserveSig] int GetDesc1(out DXGI_ADAPTER_DESC1 pDesc);
    }

    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, out IDXGIFactory1 factory);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string src, IntPtr data, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr data, out IntPtr c);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr c, uint fmt, ref int size, out int count, IntPtr buf);

    readonly List<Adapter> adapters = new List<Adapter>();
    readonly Dictionary<string, GStat> stats = new Dictionary<string, GStat>();
    IntPtr query, cEng, cDed, cShr;
    int lastSampleTick;
    bool hasSampled;
    public bool Active { get; private set; }
    public int AdapterCount { get { return adapters.Count; } }

    public void Init(IEnumerable<IHardware> lhmHardware)
    {
        List<KeyValuePair<string, string>> lhmGpus = new List<KeyValuePair<string, string>>();
        if (lhmHardware != null)
        {
            foreach (IHardware h in lhmHardware) CollectLhmGpus(h, lhmGpus);
        }
        InitFromPairs(lhmGpus);
    }

    static void CollectLhmGpus(IHardware h, List<KeyValuePair<string, string>> list)
    {
        if (h == null) return;
        string t = h.HardwareType.ToString();
        if (t.StartsWith("Gpu")) list.Add(new KeyValuePair<string, string>(t, h.Name ?? ""));
        if (h.SubHardware != null) foreach (IHardware s in h.SubHardware) CollectLhmGpus(s, list);
    }

    public void InitFromPairs(List<KeyValuePair<string, string>> lhmGpus)
    {
        Close();
        adapters.Clear();
        stats.Clear();
        hasSampled = false;
        Active = false;

        List<Adapter> found = EnumDxgiAdapters();
        if (found.Count == 0) return;

        List<KeyValuePair<string, string>> pool = new List<KeyValuePair<string, string>>(lhmGpus ?? new List<KeyValuePair<string, string>>());
        Dictionary<string, int> vendorCount = new Dictionary<string, int>();
        foreach (Adapter a in found)
        {
            string vt = VendorType(a.VendorId);
            if (vt != null) { int n; vendorCount.TryGetValue(vt, out n); vendorCount[vt] = n + 1; }
        }

        // First pass: exact normalized name match / substring match.
        HashSet<int> usedLhm = new HashSet<int>();
        List<Adapter> unmatched = new List<Adapter>();
        foreach (Adapter a in found)
        {
            string an = Norm(a.Name);
            int hit = -1;
            for (int i = 0; i < pool.Count; i++)
            {
                if (usedLhm.Contains(i)) continue;
                string ln = Norm(pool[i].Value);
                if (an.Length > 0 && ln.Length > 0 && (an == ln || an.Contains(ln) || ln.Contains(an))) { hit = i; break; }
            }
            if (hit >= 0) usedLhm.Add(hit); else unmatched.Add(a);
        }

        // Second pass: match by vendor when counts of remaining DXGI/LHM GPUs for that vendor match.
        List<Adapter> missing = new List<Adapter>();
        foreach (Adapter a in unmatched)
        {
            string vt = VendorType(a.VendorId);
            if (vt != null)
            {
                int remDxgi = unmatched.Count(x => VendorType(x.VendorId) == vt);
                int remLhm = 0;
                int hit = -1;
                for (int i = 0; i < pool.Count; i++)
                {
                    if (usedLhm.Contains(i) || pool[i].Key != vt) continue;
                    remLhm++;
                    if (hit < 0) hit = i;
                }
                if (remLhm > 0 && remDxgi == remLhm && hit >= 0) { usedLhm.Add(hit); continue; }
            }
            missing.Add(a);
        }

        if (missing.Count == 0) return;

        adapters.AddRange(missing);
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) { query = IntPtr.Zero; return; }
            if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out cEng) != 0) cEng = IntPtr.Zero;
            if (PdhAddEnglishCounterW(query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out cDed) != 0) cDed = IntPtr.Zero;
            if (PdhAddEnglishCounterW(query, @"\GPU Adapter Memory(*)\Shared Usage", IntPtr.Zero, out cShr) != 0) cShr = IntPtr.Zero;
            PdhCollectQueryData(query);
            lastSampleTick = Environment.TickCount;
        }
        catch { Close(); return; }
        Active = true;
    }

    static List<Adapter> EnumDxgiAdapters()
    {
        List<Adapter> list = new List<Adapter>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IDXGIFactory1 factory = null;
        try
        {
            Guid g = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            if (CreateDXGIFactory1(ref g, out factory) != 0 || factory == null) return list;
            for (uint i = 0; i < 16; i++)
            {
                IDXGIAdapter1 adapter = null;
                if (factory.EnumAdapters1(i, out adapter) != 0 || adapter == null) break;
                try
                {
                    DXGI_ADAPTER_DESC1 desc;
                    if (adapter.GetDesc1(out desc) != 0) continue;
                    if ((desc.Flags & 2) != 0 || desc.VendorId == 0x1414) continue;   // skip software / Microsoft Basic Render Driver
                    string tag = "luid_0x" + ((uint)desc.LuidHigh).ToString("x8", CultureInfo.InvariantCulture) + "_0x" + desc.LuidLow.ToString("x8", CultureInfo.InvariantCulture);
                    if (!seen.Add(tag)) continue;
                    list.Add(new Adapter
                    {
                        Name = (desc.Description ?? "GPU").Trim(),
                        LuidTag = tag,
                        VendorId = desc.VendorId,
                        DedicatedMb = desc.DedicatedVideoMemory.ToUInt64() / 1048576.0,
                        SharedMb = desc.SharedSystemMemory.ToUInt64() / 1048576.0
                    });
                }
                finally { Marshal.ReleaseComObject(adapter); }
            }
        }
        catch { }
        finally { if (factory != null) try { Marshal.ReleaseComObject(factory); } catch { } }
        return list;
    }

    static string VendorType(uint vid)
    {
        if (vid == 0x1002) return "GpuAmd";
        if (vid == 0x10DE) return "GpuNvidia";
        if (vid == 0x8086) return "GpuIntel";
        return null;
    }

    static string Norm(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.ToLowerInvariant();
        foreach (string w in new[] { "(r)", "(tm)", "amd", "nvidia", "intel", "qualcomm", "geforce", "radeon" }) s = s.Replace(w, " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    public void Sample()
    {
        if (!Active || query == IntPtr.Zero) return;
        int now = Environment.TickCount;
        if (hasSampled && unchecked(now - lastSampleTick) < 900) return;
        lastSampleTick = now;
        hasSampled = true;

        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (PdhCollectQueryData(query) != 0) return;
            foreach (Adapter a in adapters) { a.CoreLoad = 0; a.Load3d = 0; a.UsedDedMb = 0; a.UsedShrMb = 0; }

            if (cEng != IntPtr.Zero)
            {
                Dictionary<string, double>[] engSums = new Dictionary<string, double>[adapters.Count];
                for (int i = 0; i < adapters.Count; i++) engSums[i] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                ReadCounter(cEng, (name, val) =>
                {
                    if (val <= 0) return;
                    for (int i = 0; i < adapters.Count; i++)
                    {
                        if (name.IndexOf(adapters[i].LuidTag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        int et = name.IndexOf("_engtype_", StringComparison.OrdinalIgnoreCase);
                        string key = et >= 0 ? name.Substring(et + 9) : "other";
                        double prev; engSums[i].TryGetValue(key, out prev); engSums[i][key] = prev + val;
                        break;
                    }
                });
                for (int i = 0; i < adapters.Count; i++)
                {
                    double l3d; engSums[i].TryGetValue("3d", out l3d);
                    adapters[i].Load3d = Clamp100(l3d);
                    double mx = 0;
                    foreach (double v in engSums[i].Values) if (v > mx) mx = v;
                    adapters[i].CoreLoad = Clamp100(mx);
                }
            }

            if (cDed != IntPtr.Zero)
            {
                ReadCounter(cDed, (name, val) =>
                {
                    for (int i = 0; i < adapters.Count; i++)
                    {
                        if (name.IndexOf(adapters[i].LuidTag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        adapters[i].UsedDedMb += val / 1048576.0;
                        break;
                    }
                });
            }

            if (cShr != IntPtr.Zero)
            {
                ReadCounter(cShr, (name, val) =>
                {
                    for (int i = 0; i < adapters.Count; i++)
                    {
                        if (name.IndexOf(adapters[i].LuidTag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        adapters[i].UsedShrMb += val / 1048576.0;
                        break;
                    }
                });
            }
        }
        catch { }
        double ms = sw.Elapsed.TotalMilliseconds;
        foreach (Adapter a in adapters) a.UpdateMs = ms;
    }

    static double Clamp100(double v) { return v < 0 ? 0 : (v > 100 ? 100 : v); }

    static void ReadCounter(IntPtr counter, Action<string, double> onItem)
    {
        int size = 0, n = 0;
        PdhGetFormattedCounterArrayW(counter, 0x8200, ref size, out n, IntPtr.Zero);
        if (size <= 0) return;
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, 0x8200, ref size, out n, buf) != 0) return;
            for (int i = 0; i < n; i++)
            {
                if ((uint)Marshal.ReadInt32(buf, i * 24 + 8) > 1) continue;
                IntPtr sp = Marshal.ReadIntPtr(buf, i * 24);
                if (sp == IntPtr.Zero) continue;
                string s = Marshal.PtrToStringUni(sp);
                if (string.IsNullOrEmpty(s)) continue;
                double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(buf, i * 24 + 16));
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                onItem(s, v);
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public string BuildJson(double weight)
    {
        if (!Active || adapters.Count == 0) return "";
        StringBuilder b = new StringBuilder(1024);
        for (int i = 0; i < adapters.Count; i++)
        {
            Adapter a = adapters[i];
            string hid = "/gpu-dxgi/" + i;
            b.Append(",{\"name\":").Append(Q(a.Name)).Append(",\"type\":\"GpuGeneric\",\"id\":").Append(Q(hid)).Append(",\"update_ms\":").Append(Num(a.UpdateMs)).Append(",\"readings\":[");
            bool uma = a.DedicatedMb < 512 && a.SharedMb > a.DedicatedMb;
            double memUsed = uma ? (a.UsedDedMb + a.UsedShrMb) : a.UsedDedMb;
            double memTotal = uma ? (a.DedicatedMb + a.SharedMb) : a.DedicatedMb;
            AppendReading(b, true, "GPU Core", "Load", hid + "/load/0", a.CoreLoad, weight);
            AppendReading(b, false, "D3D 3D", "Load", hid + "/load/1", a.Load3d, weight);
            AppendReading(b, false, "GPU Memory Used", "SmallData", hid + "/smalldata/0", memUsed, weight);
            AppendReading(b, false, "GPU Memory Total", "SmallData", hid + "/smalldata/1", memTotal, weight);
            AppendReading(b, false, "D3D Shared Memory Used", "SmallData", hid + "/smalldata/2", a.UsedShrMb, weight);
            b.Append("]}");
        }
        return b.ToString();
    }

    void AppendReading(StringBuilder b, bool first, string label, string type, string id, double val, double weight)
    {
        GStat st;
        if (!stats.TryGetValue(id, out st)) { st = new GStat(); stats[id] = st; }
        bool ok = !double.IsNaN(val) && !double.IsInfinity(val);
        if (ok)
        {
            if (val < st.Min) st.Min = val;
            if (val > st.Max) st.Max = val;
            st.Sum += val * weight;
            st.N += weight;
        }
        if (!first) b.Append(',');
        b.Append("{\"label\":").Append(Q(label)).Append(",\"type\":").Append(Q(type)).Append(",\"id\":").Append(Q(id)).Append(",\"value\":").Append(ok ? Num(val) : "null");
        if (st.N > 0) b.Append(",\"min\":").Append(Num(st.Min)).Append(",\"max\":").Append(Num(st.Max)).Append(",\"avg\":").Append(Num(st.Sum / st.N));
        b.Append('}');
    }

    public void Close()
    {
        Active = false;
        cEng = cDed = cShr = IntPtr.Zero;
        if (query != IntPtr.Zero) { try { PdhCloseQuery(query); } catch { } query = IntPtr.Zero; }
    }

    static string Num(double d) { return Math.Round(d, 3).ToString("0.###", CultureInfo.InvariantCulture); }
    static string Q(string s)
    {
        StringBuilder b = new StringBuilder("\"");
        foreach (char c in s ?? "")
        {
            if (c == '"' || c == '\\') b.Append('\\').Append(c);
            else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4"));
            else b.Append(c);
        }
        return b.Append('"').ToString();
    }
}
