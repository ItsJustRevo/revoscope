// RevoScope - live CPU usage: overall, per core or per thread, grouped by CCD (or P-cores / E-cores).
// Usage comes straight from Windows at the chosen rate, so it works without the service. Temps and clocks come from the service.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

class Thr { public int Group, Bit, Number; public double Use; public long Idle, Total; public List<Who> Top; public float[] H = new float[CpuModel.Keep]; }
class CoreInfo { public int Number, Efficiency; public ulong Mask; public int Group; public List<Thr> T = new List<Thr>(); public float[] H = new float[CpuModel.Keep]; public double Use, Clock; public List<Who> Top; }
class Cluster { public string Name, Detail = ""; public long L3; public List<CoreInfo> C = new List<CoreInfo>(); public float[] H = new float[CpuModel.Keep]; public double Use; public double? Temp; }

class CpuModel
{
    public const int Keep = 120; public double Seconds = 0.5;   // samples kept, and the time between them
    public readonly List<Cluster> Clusters = new List<Cluster>();
    public readonly List<CoreInfo> Cores = new List<CoreInfo>();
    public readonly List<Thr> Threads = new List<Thr>();
    public readonly float[] H = new float[Keep]; public readonly double[] T = new double[Keep];   // T: when each sample was taken
    public double Use; public int Filled;

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetLogicalProcessorInformationEx(int rel, IntPtr buf, ref int len);
    [DllImport("kernel32.dll")] static extern int GetActiveProcessorCount(ushort group);
    [DllImport("kernel32.dll")] static extern ushort GetActiveProcessorGroupCount();
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformationEx(int cls, ref ushort group, int inLen, IntPtr buf, int len, out int ret);

    class Cache { public long Size; public List<KeyValuePair<int, ulong>> Masks = new List<KeyValuePair<int, ulong>>(); }

    public CpuModel()
    {
        List<Cache> l3 = new List<Cache>();
        int len = 0; GetLogicalProcessorInformationEx(0xffff, IntPtr.Zero, ref len);
        IntPtr b = Marshal.AllocHGlobal(len);
        try
        {
            if (!GetLogicalProcessorInformationEx(0xffff, b, ref len)) throw new InvalidOperationException("Windows did not report the CPU layout.");
            for (int at = 0; at < len; )
            {
                IntPtr p = b + at; int rel = Marshal.ReadInt32(p), size = Marshal.ReadInt32(p, 4);
                if (rel == 0)
                    Cores.Add(new CoreInfo { Efficiency = Marshal.ReadByte(p, 9), Mask = (ulong)Marshal.ReadInt64(p, 32), Group = Marshal.ReadInt16(p, 40) });
                else if (rel == 2 && Marshal.ReadByte(p, 8) == 3)
                {
                    Cache c = new Cache { Size = (uint)Marshal.ReadInt32(p, 12) }; int n = Math.Max(1, (int)Marshal.ReadInt16(p, 38));
                    for (int i = 0; i < n; i++) c.Masks.Add(new KeyValuePair<int, ulong>(Marshal.ReadInt16(p, 48 + 16 * i), (ulong)Marshal.ReadInt64(p, 40 + 16 * i)));
                    l3.Add(c);
                }
                at += size;
            }
        }
        finally { Marshal.FreeHGlobal(b); }

        Cores.Sort((x, y) => x.Group != y.Group ? x.Group.CompareTo(y.Group) : Low(x.Mask).CompareTo(Low(y.Mask)));
        int[] start = new int[GetActiveProcessorGroupCount() + 1];
        for (ushort g = 0; g + 1 < start.Length; g++) start[g + 1] = start[g] + GetActiveProcessorCount(g);
        for (int i = 0; i < Cores.Count; i++)
        {
            Cores[i].Number = i;
            for (int bit = 0; bit < 64; bit++) if ((Cores[i].Mask >> bit & 1) != 0)
            {
                Thr t = new Thr { Group = Cores[i].Group, Bit = bit, Number = start[Cores[i].Group] + bit }; Cores[i].T.Add(t); Threads.Add(t);
            }
        }

        // cores that share an L3 belong together; hybrid Intel chips are also split by core type
        bool hybrid = Cores.Select(c => c.Efficiency).Distinct().Count() > 1; int fast = Cores.Max(c => c.Efficiency);
        string id = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? ""; bool amd = id.Contains("AuthenticAMD");
        int family = 0; int f = id.IndexOf("Family "); if (f >= 0) int.TryParse(id.Substring(f + 7).Split(' ')[0], out family);
        foreach (var g in Cores.GroupBy(c => new { L = l3.FindIndex(x => x.Masks.Any(m => m.Key == c.Group && (m.Value & c.Mask) != 0)), E = hybrid ? c.Efficiency : 0 }).OrderBy(g => g.Min(c => c.Number)))
        {
            Cluster k = new Cluster { L3 = g.Key.L >= 0 ? l3[g.Key.L].Size : 0 }; k.C.AddRange(g);
            if (hybrid && !amd) k.Name = g.Key.L < 0 ? "Low-power E-cores" : g.Key.E == fast ? "P-cores" : "E-cores";
            Clusters.Add(k);
        }
        long small = Clusters.Min(k => k.L3), big = Clusters.Max(k => k.L3);
        for (int i = 0; i < Clusters.Count; i++)
        {
            Cluster k = Clusters[i];
            if (k.Name == null) k.Name = Clusters.Count == 1 ? "All cores" : amd ? (family >= 25 ? "CCD " : "CCX ") + i : "Group " + i;
            if (k.L3 > 0) k.Detail = (k.L3 / 1048576) + " MB L3" + (amd && k.L3 >= 96L * 1048576 && (big > small || family >= 25) && k.C.Count <= 8 ? " with 3D V-Cache" : "");
        }
        Sample(); Filled = 0;
    }

    static int Low(ulong m) { int i = 0; while (i < 64 && (m >> i & 1) == 0) i++; return i; }
    static void Push(float[] h, double v) { Array.Copy(h, 1, h, 0, h.Length - 1); h[h.Length - 1] = (float)v; }

    public void Sample()
    {
        foreach (var g in Threads.GroupBy(t => t.Group))
        {
            int n = GetActiveProcessorCount((ushort)g.Key), ret; ushort grp = (ushort)g.Key; IntPtr b = Marshal.AllocHGlobal(n * 48);
            try
            {
                if (NtQuerySystemInformationEx(8, ref grp, 2, b, n * 48, out ret) != 0) continue;
                foreach (Thr t in g)
                {
                    if (t.Bit >= n) continue;
                    long idle = Marshal.ReadInt64(b, t.Bit * 48), total = Marshal.ReadInt64(b, t.Bit * 48 + 8) + Marshal.ReadInt64(b, t.Bit * 48 + 16);   // kernel time includes idle time
                    long dt = total - t.Total; if (dt > 0) t.Use = Math.Max(0, Math.Min(100, 100.0 * (1 - (double)(idle - t.Idle) / dt)));
                    t.Idle = idle; t.Total = total;
                }
            }
            finally { Marshal.FreeHGlobal(b); }
        }
        foreach (Thr t in Threads) Push(t.H, t.Use);
        foreach (CoreInfo c in Cores) { c.Use = c.T.Average(t => t.Use); Push(c.H, c.Use); }
        foreach (Cluster k in Clusters) { k.Use = k.C.SelectMany(c => c.T).Average(t => t.Use); Push(k.H, k.Use); }
        Use = Threads.Average(t => t.Use); Push(H, Use);
        Array.Copy(T, 1, T, 0, Keep - 1); T[Keep - 1] = Clock.Now;
        if (Filled < Keep) Filled++;
    }

    public void Attach(Hw cpu)
    {
        if (cpu == null) return;
        List<Reading> clocks = cpu.Readings.Where(r => r.Type == "Clock" && r.Value.HasValue && r.Label.Contains("#") && !r.Label.Contains("Effective") && !r.Label.Contains("Bus")).ToList();
        if (clocks.Count == Cores.Count) for (int i = 0; i < clocks.Count; i++) Cores[i].Clock = clocks[i].Value.Value;
        if (Clusters.Count > 1) for (int i = 0; i < Clusters.Count; i++)
        {
            Reading r = cpu.Readings.FirstOrDefault(x => x.Type == "Temperature" && x.Label.StartsWith("CCD" + (i + 1) + " ")); if (r != null) Clusters[i].Temp = r.Value;
        }
    }
}
