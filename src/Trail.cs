// RevoScope service - the last 12 seconds in detail: who ran, who pushed the game off a processor, slow drivers and reads from the drives.
// CoreWatch fills it from Windows' event tracing while a game is measured, and it's only read when a frame took far too long.
// All times are in units of 100 ns on Windows' performance counter, the clock PresentMon stamps the frames with.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

class Trail   // the caller holds CoreWatch's lock
{
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
    struct Piece { public long A, B, Who; public int Tid, Bytes, Pid; }   // Who: the process that took over, or a driver's address
    const int Slots = 1200, Width = 100000, Keep = 120000000;   // 1200 steps of 10 ms
    readonly Dictionary<int, long>[] run = new Dictionary<int, long>[Slots]; readonly Dictionary<int, long>[] own = new Dictionary<int, long>[Slots]; readonly long[] id = new long[Slots];   // running time per process in every step. own: the same for each thread of the game
    readonly Dictionary<int, long[]> off = new Dictionary<int, long[]>(); readonly Dictionary<int, long> back = new Dictionary<int, long>(); HashSet<int> mine = new HashSet<int>();   // off: the game's threads that were pushed aside, since when and by which process
    readonly Queue<Piece> cuts = new Queue<Piece>(), drivers = new Queue<Piece>(), reads = new Queue<Piece>(); public Dictionary<int, string> Names = new Dictionary<int, string>(); long first, last;
    readonly Dictionary<int, int> owner; int Pid(int tid) { int p; return owner.TryGetValue(tid, out p) ? p : -1; }   // thread to process, looked up right away because the numbers get used again
    public Trail(Dictionary<int, int> threads) { owner = threads; for (int i = 0; i < Slots; i++) { run[i] = new Dictionary<int, long>(); own[i] = new Dictionary<int, long>(); id[i] = -1; } }

    public void Clear(long now) { for (int i = 0; i < Slots; i++) { run[i].Clear(); own[i].Clear(); id[i] = -1; } off.Clear(); back.Clear(); cuts.Clear(); drivers.Clear(); reads.Clear(); first = last = now; }
    public void Mine(IEnumerable<int> threads) { mine = new HashSet<int>(threads); if (back.Count > 4000) back.Clear(); }

    public void Mine(int tid) { mine.Add(tid); } public void NotMine(int tid) { if (mine.Remove(tid)) off.Remove(tid); }

    public void Ran(int tid, long a, long b)
    {
        if (tid == 0 || b <= a) return; if (b > last) last = b; if (b - a > Keep) a = b - Keep; int pid = Pid(tid); bool ours = mine.Contains(tid);
        while (a < b) { long k = a / Width, e = Math.Min(b, (k + 1) * Width); int i = (int)(k % Slots); if (id[i] < k) { run[i].Clear(); own[i].Clear(); id[i] = k; } if (id[i] == k) { long n; run[i].TryGetValue(pid, out n); run[i][pid] = n + e - a; if (ours) { own[i].TryGetValue(tid, out n); own[i][tid] = n + e - a; } } a = e; }
    }
    // state 1 means the thread that left still wanted to run, so it was pushed aside. Reason 33: it stepped aside by itself
    public void Switch(int next, int left, int state, int reason, long t)
    {
        if (mine.Contains(next)) { long[] o; back[next] = t; if (off.TryGetValue(next, out o)) { off.Remove(next); if (t - o[0] >= 5000) Put(cuts, new Piece { A = o[0], B = t, Who = o[1], Tid = next }); } }
        long seen; if (state == 1 && reason != 33 && mine.Contains(left) && !(back.TryGetValue(left, out seen) && seen > t)) off[left] = new[] { t, (long)Pid(next) };   // events of different processors can arrive slightly out of order
    }
    public void Driver(long a, long b, long routine) { if (b - a >= 2500 && b - a < 100000000) Put(drivers, new Piece { A = a, B = b, Who = routine }); }
    public void Read(long a, long b, int bytes, int tid) { if (b > a && b - a < 100000000) Put(reads, new Piece { A = a, B = b, Bytes = bytes, Pid = Pid(tid) }); }
    static void Put(Queue<Piece> q, Piece p) { q.Enqueue(p); while (q.Count > 100000 || q.Peek().B < p.B - Keep) q.Dequeue(); }

    static double Cover(IEnumerable<Piece> all, long a, long b)   // ms of a to b with at least one of them going on
    {
        long sum = 0, at = a; foreach (Piece p in all.OrderBy(x => x.A)) { long s = Math.Max(at, p.A), e = Math.Min(b, p.B); if (e > s) { sum += e - s; at = e; } } return sum / 10000.0;
    }
    Dictionary<int, long> Sum(Dictionary<int, long>[] run, long a, long b, out bool full)
    {
        Dictionary<int, long> d = new Dictionary<int, long>(); full = true; for (long k = a / Width; k <= (b - 1) / Width; k++) { int i = (int)(k % Slots); if (id[i] != k) { full = false; continue; } double part = (Math.Min(b, (k + 1) * Width) - Math.Max(a, k * Width)) / (double)Width; foreach (KeyValuePair<int, long> x in run[i]) { long n; d.TryGetValue(x.Key, out n); d[x.Key] = n + (long)(x.Value * part); } } return d;
    }
    string Name(int pid) { string n; return pid == 4 ? "System" : Names.TryGetValue(pid, out n) ? n : "?"; }
    static string N(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
    static string Q(string s) { return "\"" + s.Replace("\\", "/").Replace("\"", "'") + "\""; }

    public bool Ready(long b) { return last > b + 3000000; }
    public string Look(long a, long b, int game, int cpus)   // everything known about this stretch
    {
        bool full, was; Dictionary<int, long> d = Sum(run, a, b, out full); if (a < first || !full) return "\"seen\":false"; double ms = (b - a) / 10000.0;
        long back2 = Math.Max(first, a - 20000000); double msb = (a - back2) / 10000.0; Dictionary<int, long> before = Sum(run, back2, a, out was), threads = Sum(own, a, b, out was);
        StringBuilder s = new StringBuilder("\"seen\":true,\"busy\":").Append(N(100 * d.Values.Sum() / 10000.0 / ms / cpus)).Append(",\"mine\":").Append(N(d.Where(x => x.Key == game).Sum(x => x.Value) / 10000.0 / ms)).Append(",\"was\":").Append(N(msb < 1 ? 0 : before.Where(x => x.Key == game).Sum(x => x.Value) / 10000.0 / msb));
        s.Append(",\"top\":").Append(N(threads.Count == 0 ? 0 : threads.Values.Max() / 10000.0 / ms)); s.Append(",\"run\":[").Append(string.Join(",", d.Where(x => x.Key != game).GroupBy(x => Name(x.Key)).Select(g => new { g.Key, V = g.Sum(x => x.Value) / 10000.0 }).OrderByDescending(x => x.V).Take(5).Where(x => x.V >= 0.5).Select(x => "[" + Q(x.Key) + "," + N(x.V) + "]")));
        // per program: the game thread that lost the most time to it
        s.Append("],\"cut\":[").Append(string.Join(",", cuts.Concat(off.Select(o => new Piece { A = o.Value[0], B = last, Who = o.Value[1], Tid = o.Key })).Where(p => p.B > a && p.A < b && (int)p.Who != game).GroupBy(p => Name((int)p.Who)).Select(g => new { g.Key, V = g.GroupBy(p => p.Tid).Max(t => Cover(t, a, b)) }).OrderByDescending(x => x.V).Take(4).Where(x => x.V >= 0.5).Select(x => "[" + Q(x.Key) + "," + N(x.V) + "]")));
        List<Piece> dr = drivers.Where(p => p.B > a && p.A < b).ToList(); List<object[]> mods = dr.Count == 0 ? null : Modules(); s.Append("],\"drv\":[").Append(string.Join(",", dr.GroupBy(p => Module(mods, p.Who)).Select(g => new { g.Key, V = Cover(g, a, b), M = g.Max(p => (p.B - p.A) / 10000.0) }).OrderByDescending(x => x.V).Take(3).Select(x => "[" + Q(x.Key) + "," + N(x.V) + "," + N(x.M) + "]")));
        List<Piece> r = reads.Where(p => p.B > a && p.A < b).ToList(), g1 = r.Where(p => p.Pid == game).ToList(); List<Piece> g0 = reads.Where(p => p.B > back2 && p.A < a && p.Pid == game).ToList(); var top = r.Where(p => p.Pid != game).GroupBy(p => Name(p.Pid)).OrderByDescending(x => x.Sum(p => (long)p.Bytes)).FirstOrDefault();
        s.Append("],\"read\":[").Append(N(g1.Sum(p => (long)p.Bytes) / 1048576.0)).Append(',').Append(N(Cover(g1, a, b))).Append(',').Append(N(msb < 1 ? 0 : 100 * Cover(g0, back2, a) / msb)).Append(',').Append(N(top == null ? 0 : top.Sum(p => (long)p.Bytes) / 1048576.0)).Append(',').Append(N(top == null ? 0 : Cover(top, a, b))).Append(',').Append(Q(top == null ? "" : top.Key)).Append(']');   // game: MB, ms, usual percent of the time. Busiest other program: MB, ms, name
        return s.ToString();
    }

    static List<object[]> Modules()   // loaded drivers: address, size, file name
    {
        List<object[]> l = new List<object[]>(); int need, len = 1 << 20; IntPtr b = Marshal.AllocHGlobal(len); try
        {
            if (NtQuerySystemInformation(11, b, len, out need) != 0) return l; int n = Marshal.ReadInt32(b);
            for (int i = 0; i < n && 8 + (i + 1) * 296 <= len; i++) { IntPtr p = b + 8 + i * 296; l.Add(new object[] { Marshal.ReadInt64(p, 16), (long)(uint)Marshal.ReadInt32(p, 24), Marshal.PtrToStringAnsi(p + 40 + (ushort)Marshal.ReadInt16(p, 38)) }); }
        }
        finally { Marshal.FreeHGlobal(b); } return l;
    }
    static string Module(List<object[]> l, long at) { foreach (object[] m in l) { long a = (long)m[0]; if (a != 0 && at >= a && at < a + (long)m[1]) return (string)m[2]; } return "?"; }
}
