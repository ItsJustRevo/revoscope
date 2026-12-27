// RevoScope service - which program runs on which processor thread. Windows' own event tracing notes every time a processor switches
// from one thread to another, which gives the exact time each one ran. No program is opened, paused or changed, and it runs only while the app asks.
// Until 1.29 this used samples taken 1000 times a second, but Windows stopped sampling some processors on some PCs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

class CoreWatch
{
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint StartTraceW(out ulong h, string name, IntPtr props);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint ControlTraceW(ulong h, string name, IntPtr props, uint code);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ulong OpenTraceW(IntPtr file);
    [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] h, uint n, IntPtr from, IntPtr to);
    [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong h);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, int access, out IntPtr t);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LookupPrivilegeValueW(string pc, string name, out long id);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr t, bool off, IntPtr now, int len, IntPtr old, IntPtr ret);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
    delegate void OnEvent(IntPtr record);

    const string Name = "RevoScope Cores"; const int Window = 5; static readonly byte[] Perf = new Guid("3d6fa8d1-fe05-11d0-9dda-00c04fd7ba7c").ToByteArray(); static readonly long PerfA = BitConverter.ToInt64(Perf, 0), PerfB = BitConverter.ToInt64(Perf, 8);
    class Second { public double Ms; public Dictionary<long, long> C = new Dictionary<long, long>(); }   // key: processor << 32 | process. Times are in units of 100 ns
    readonly int[] on = new int[Environment.ProcessorCount]; readonly long[] since = new long[Environment.ProcessorCount]; long latest; static int lost; public int Lost { get { return lost; } }   // the thread on each processor (-1: not known yet) and since when
    readonly Trail trail; static readonly double Scale = 10000000.0 / System.Diagnostics.Stopwatch.Frequency; static long U(long q) { return Scale == 1 ? q : (long)(q * Scale); }   // counter to 100 ns
    static readonly byte[] PerfInfo = new Guid("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc").ToByteArray(), DiskIo = new Guid("3d6fa8d4-fe05-11d0-9dda-00c04fd7ba7c").ToByteArray(); static readonly long InfoA = BitConverter.ToInt64(PerfInfo, 0), InfoB = BitConverter.ToInt64(PerfInfo, 8), DiskA = BitConverter.ToInt64(DiskIo, 0), DiskB = BitConverter.ToInt64(DiskIo, 8);
    readonly object gate = new object(); Dictionary<long, long> now = new Dictionary<long, long>(); readonly Queue<Second> past = new Queue<Second>(); readonly Dictionary<int, int> owner = new Dictionary<int, int>();   // owner: thread to process
    readonly int cpus = Environment.ProcessorCount; long[] gameCounts; int gamePid; long wantedAt; volatile bool running, ending; volatile string json = "null"; ulong session, reader = ulong.MaxValue; OnEvent hook; Thread boss; long seq; string error; DateTime failed = DateTime.MinValue; long stamp; static int size = 1 << 20;

    // Windows can stop reporting some processors in a running trace. Only a complete restart brings them back
    // mute: silent right now. quiet: missing from this game's counts, because restarting didn't help
    readonly long[] alive = new long[Environment.ProcessorCount]; readonly Queue<long[][]> looks = new Queue<long[][]>(); readonly Queue<long[]> held = new Queue<long[]>(); bool blind, fresh; List<int> mute = new List<int>(); readonly SortedSet<int> quiet = new SortedSet<int>(); int tries, restarts; DateTime begun; public int Restarts { get { return restarts; } }
    public CoreWatch() { trail = new Trail(owner); }
    public string Json() { return running || error != null ? json : "null"; }
    public void Want(int game)
    {
        Interlocked.Exchange(ref wantedAt, Environment.TickCount); lock (gate) { if (game != gamePid) { gamePid = game; fresh = true; gameCounts = new long[Math.Max(64, cpus)]; } }
        if (!running && !ending && (DateTime.UtcNow - failed).TotalSeconds > 60) lock (this) { if (!running) { running = true; boss = new Thread(Run) { IsBackground = true, Name = "cores" }; boss.Start(); } }
    }
    public void Stop() { ending = true; Thread b = boss; if (b != null) b.Join(4000); }

    static void Allow() { IntPtr t; if (!OpenProcessToken(GetCurrentProcess(), 0x28, out t)) return; try { long id; if (!LookupPrivilegeValueW(null, "SeSystemProfilePrivilege", out id)) return; IntPtr b = Marshal.AllocHGlobal(16); try { Marshal.WriteInt32(b, 1); Marshal.WriteInt64(b, 4, id); Marshal.WriteInt32(b, 12, 2); AdjustTokenPrivileges(t, false, b, 0, IntPtr.Zero, IntPtr.Zero); } finally { Marshal.FreeHGlobal(b); } } finally { CloseHandle(t); } }
    static IntPtr Props() { const int all = 120 + 128; IntPtr p = Marshal.AllocHGlobal(all); for (int i = 0; i < all; i += 8) Marshal.WriteInt64(p, i, 0); Marshal.WriteInt32(p, 0, all); Marshal.WriteInt32(p, 40, 1); Marshal.WriteInt32(p, 44, 0x20000); Marshal.WriteInt32(p, 48, 128); Marshal.WriteInt32(p, 52, 64); Marshal.WriteInt32(p, 56, 256); Marshal.WriteInt32(p, 64, 0x100 | 0x02000000); Marshal.WriteInt32(p, 68, 1); Marshal.WriteInt32(p, 72, 0x2 | 0x10 | 0x20 | 0x40 | 0x100); Marshal.WriteInt32(p, 116, 120); return p; }   // real time, system logger: new threads, thread switches, driver interrupts and drive access
    static void Kill() { IntPtr p = Props(); try { if (ControlTraceW(0, Name, p, 1) == 0) lost += Marshal.ReadInt32(p, 88) + Marshal.ReadInt32(p, 100); } finally { Marshal.FreeHGlobal(p); } }

    void Run()
    {
        tries = 0; bool again = false; do { if (again) { restarts++; Thread.Sleep(400); } again = Once(again); } while (again && !ending); running = false;
    }
    bool Once(bool again)   // true when the trace has to be started again
    {
        bool lost = false; blind = false; looks.Clear(); held.Clear(); begun = DateTime.UtcNow;
        IntPtr file = IntPtr.Zero, name = IntPtr.Zero; Thread pump = null;
        try
        {
            error = null; Allow(); Kill(); IntPtr p = Props(); uint rc; try { rc = StartTraceW(out session, Name, p); } finally { Marshal.FreeHGlobal(p); } if (rc != 0) { Fail("Windows didn't start the trace (" + rc + ")"); return false; }
            hook = Take; file = Marshal.AllocHGlobal(448); for (int i = 0; i < 448; i += 8) Marshal.WriteInt64(file, i, 0); name = Marshal.StringToHGlobalUni(Name); Marshal.WriteIntPtr(file, 8, name); Marshal.WriteInt32(file, 28, 0x100 | 0x10000000 | 0x1000); Marshal.WriteIntPtr(file, 424, Marshal.GetFunctionPointerForDelegate(hook));
            reader = OpenTraceW(file); if (reader == ulong.MaxValue) { Fail("Windows didn't open the trace (" + Marshal.GetLastWin32Error() + ")"); return false; } Owners(); stamp = System.Diagnostics.Stopwatch.GetTimestamp(); lock (gate) { now = new Dictionary<long, long>(); Array.Clear(alive, 0, alive.Length); past.Clear(); latest = 0; long begin = U(System.Diagnostics.Stopwatch.GetTimestamp()); trail.Clear(begin); for (int i = 0; i < on.Length; i++) { on[i] = -1; since[i] = begin; } }
            pump = new Thread(delegate() { try { ProcessTrace(new[] { reader }, 1, IntPtr.Zero, IntPtr.Zero); } catch (Exception) { } }) { IsBackground = true, Name = "core samples", Priority = ThreadPriority.BelowNormal }; pump.Start();
            while (!ending && unchecked(Environment.TickCount - (int)Interlocked.Read(ref wantedAt)) < 12000) { Thread.Sleep(1000); Owners(); Turn(); if (!pump.IsAlive) { Fail("The trace ended early"); break; } double age = (DateTime.UtcNow - begun).TotalSeconds; if (age > 120) tries = 0; if (blind && age > (tries < 3 ? 4 : 60)) { tries++; lost = true; break; } }
        }
        catch (Exception e) { Fail(e.GetType().Name + ": " + e.Message); }
        finally { Kill(); if (reader != ulong.MaxValue) CloseTrace(reader); if (pump != null) pump.Join(3000); reader = ulong.MaxValue; if (pump == null || !pump.IsAlive) { Marshal.FreeHGlobal(file); Marshal.FreeHGlobal(name); } }
        return lost;
    }
    void Fail(string s) { error = s; failed = DateTime.UtcNow; json = "{\"error\":\"" + s.Replace('"', '\'').Replace('\\', '/') + "\"}"; }

    void Take(IntPtr r)   // one switch: the thread that leaves a processor and the one that takes over
    {
        int op = Marshal.ReadByte(r, 45); long ga = Marshal.ReadInt64(r, 24), gb = Marshal.ReadInt64(r, 32); if (op != 36 || ga != PerfA || gb != PerfB || (ushort)Marshal.ReadInt16(r, 86) < 8) { Other(r, op, ga, gb); return; } int cpu = (ushort)Marshal.ReadInt16(r, 80); if (cpu >= on.Length) return;
        IntPtr d = Marshal.ReadIntPtr(r, 96); int next = Marshal.ReadInt32(d), left = Marshal.ReadInt32(d, 4); long t = U(Marshal.ReadInt64(r, 16)); bool more = (ushort)Marshal.ReadInt16(r, 86) >= 16; int reason = more ? Marshal.ReadByte(d, 12) : 0, state = more ? Marshal.ReadByte(d, 14) : 0;
        lock (gate) { alive[cpu]++; if (on[cpu] == left || on[cpu] == -1 && t > since[cpu]) { Credit(cpu, left, t - since[cpu]); if (gamePid > 0) trail.Ran(left, since[cpu], t); } if (gamePid > 0) trail.Switch(next, left, state, reason, t); on[cpu] = next; since[cpu] = t; if (t > latest) latest = t; }   // before the first switch the same thread ran since the start. If another thread was expected, Windows left something out, and that piece isn't counted
    }
    void Other(IntPtr r, int op, long ga, long gb)   // a driver that finished its interrupt work, or a finished read
    {
        int len = (ushort)Marshal.ReadInt16(r, 86); IntPtr d = Marshal.ReadIntPtr(r, 96);
        if ((op == 1 || op == 3) && ga == PerfA && gb == PerfB && len >= 8) { int pid = Marshal.ReadInt32(d), tid = Marshal.ReadInt32(d, 4); lock (gate) { owner[tid] = pid; if (pid == gamePid) trail.Mine(tid); else trail.NotMine(tid); } return; }   // a new thread. Windows uses the numbers of ended ones again, so the list from a second ago can be wrong
        if (gamePid <= 0) return;
        if (ga == InfoA && gb == InfoB && op >= 66 && op <= 69 && len >= 16) { long t = Marshal.ReadInt64(r, 16), a = Marshal.ReadInt64(d); if ((t - a) * Scale < 2500) return; lock (gate) trail.Driver(U(a), U(t), Marshal.ReadInt64(d, 8)); }
        else if (ga == DiskA && gb == DiskB && op == 10 && len >= 52) { long t = Marshal.ReadInt64(r, 16); lock (gate) trail.Read(U(t - Marshal.ReadInt64(d, 40)), U(t), Marshal.ReadInt32(d, 8), Marshal.ReadInt32(d, 48)); }
    }
    // what went on between two moments on the performance counter. Null: not known yet
    public string Look(long a, long b) { lock (gate) { if (!running || gamePid <= 0) return "\"seen\":false"; return trail.Ready(U(b)) ? trail.Look(U(a), U(b), gamePid, cpus) : null; } }
    void Credit(int cpu, int tid, long time)   // can be negative: Turn counts a running thread up to the latest event, and a switch from before that may still arrive
    {
        if (tid == 0) return; long key = (long)cpu << 32 | (uint)tid, n; now.TryGetValue(key, out n); now[key] = n + time;   // thread 0 is the idle thread
    }
    void Owners()   // which process every thread belongs to, from Windows' process list
    {
        IntPtr b = Marshal.AllocHGlobal(size); try
        {
            int need, rc; while ((rc = NtQuerySystemInformation(5, b, size, out need)) == unchecked((int)0xC0000004)) { Marshal.FreeHGlobal(b); size = need + 262144; b = Marshal.AllocHGlobal(size); } if (rc != 0) return; Dictionary<int, int> d = new Dictionary<int, int>(); Dictionary<int, string> names = new Dictionary<int, string>();
            for (IntPtr p = b; ; ) { int n = Marshal.ReadInt32(p, 4), pid = (int)Marshal.ReadInt64(p, 80), chars = (ushort)Marshal.ReadInt16(p, 56) / 2; if (chars > 0) names[pid] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, 64), chars); for (int i = 0; i < n; i++) d[(int)Marshal.ReadInt64(p, 256 + i * 80 + 48)] = pid; int step = Marshal.ReadInt32(p); if (step == 0) break; p += step; }
            lock (gate) { if (owner.Count > 60000) owner.Clear(); foreach (KeyValuePair<int, int> k in d) owner[k.Key] = k.Value; if (trail.Names.Count > 5000) trail.Names.Clear(); foreach (KeyValuePair<int, string> k in names) trail.Names[k.Key] = k.Value; trail.Mine(gamePid <= 0 ? new int[0] : d.Where(k => k.Value == gamePid).Select(k => k.Key)); }   // threads that ended a moment ago stay known
        }
        finally { Marshal.FreeHGlobal(b); }
    }

    bool Blind(double seconds)   // over the last 4 seconds: a processor that Windows calls busy but that sent no switches. Shorter gaps are normal, because they arrive in batches
    {
        IntPtr b = Marshal.AllocHGlobal(48 * cpus); try
        {
            int got; if (NtQuerySystemInformation(8, b, 48 * cpus, out got) != 0) return false; long[] i = new long[cpus], w = new long[cpus], n = new long[cpus]; for (int c = 0; c < cpus && c * 48 < got; c++) { i[c] = Marshal.ReadInt64(b, c * 48); w[c] = Marshal.ReadInt64(b, c * 48 + 8) + Marshal.ReadInt64(b, c * 48 + 16); lock (gate) { n[c] = alive[c]; alive[c] = 0; } }
            looks.Enqueue(new[] { i, w, n }); mute = new List<int>(); if (looks.Count < 5) return false; while (looks.Count > 5) looks.Dequeue(); long[][] old = looks.Peek();
            for (int c = 0; c < cpus; c++) { double all = w[c] - old[1][c]; if (all <= 0) continue; double busy = 1 - (i[c] - old[0][c]) / all; long seen = looks.Skip(1).Sum(x => x[2][c]); if (busy > 0.08 && busy < 0.95 && seen == 0) mute.Add(c);   // one thread that never lets go causes no switches either, so a full processor isn't called silent
            } return mute.Count > 0;
        }
        finally { Marshal.FreeHGlobal(b); }
    }

    void Turn()
    {
        long t = System.Diagnostics.Stopwatch.GetTimestamp(); Second s = new Second { Ms = (t - stamp) * 1000.0 / System.Diagnostics.Stopwatch.Frequency }; stamp = t; lock (gate) for (int c = 0; c < on.Length; c++) if (on[c] > 0 && latest > since[c]) { Credit(c, on[c], latest - since[c]); if (gamePid > 0) trail.Ran(on[c], since[c], latest); since[c] = latest; } blind = Blind(s.Ms / 1000);   // a thread that keeps running causes no switches
        if (fresh) { fresh = false; held.Clear(); quiet.Clear(); } long[] mine = new long[gameCounts == null ? 64 : gameCounts.Length]; Dictionary<long, long> raw; lock (gate) { raw = now; now = new Dictionary<long, long>(raw.Count + 64); }
        lock (gate) foreach (KeyValuePair<long, long> k in raw) { int pid; if (!owner.TryGetValue((int)(uint)k.Key, out pid)) pid = -1; int cpu = (int)(k.Key >> 32); long key = (long)cpu << 32 | (uint)pid, n; s.C.TryGetValue(key, out n); s.C[key] = n + k.Value; if (pid == gamePid && pid != 0 && cpu < mine.Length) mine[cpu] += k.Value; }
        if (blind && tries < 3) held.Clear(); else { if (blind) quiet.UnionWith(mute); held.Enqueue(mine); if (held.Count > 4) { long[] ok = held.Dequeue(); lock (gate) if (gameCounts != null && gameCounts.Length == ok.Length) for (int c = 0; c < ok.Length; c++) gameCounts[c] += ok[c]; } }   // in 100 ns, given to the app in ms
          // counted only once it's clear that no processor was silent, or that restarting doesn't bring one back. Then it's named in the report
        past.Enqueue(s); while (past.Count > Window) past.Dequeue(); Dictionary<long, long> sum = new Dictionary<long, long>(); foreach (Second x in past) foreach (KeyValuePair<long, long> k in x.C) { long n; sum.TryGetValue(k.Key, out n); sum[k.Key] = n + k.Value; }
        double full = past.Sum(x => x.Ms) * 10000; seq++; StringBuilder b = new StringBuilder("{\"seq\":").Append(seq).Append(",\"seconds\":").Append((past.Sum(x => x.Ms) / 1000).ToString("0.##", CultureInfo.InvariantCulture)).Append(",\"use\":["); bool first = true;
        foreach (KeyValuePair<long, long> k in sum.OrderBy(x => x.Key >> 32).ThenByDescending(x => x.Value)) { double use = Math.Min(100, 100 * k.Value / full); if (use < 0.15) continue; if (!first) b.Append(','); first = false; b.Append(k.Key >> 32).Append(',').Append((int)(uint)k.Key).Append(',').Append(use.ToString("0.#", CultureInfo.InvariantCulture)); }   // processor, process, percent of that processor
        b.Append("],\"game\":"); lock (gate) { if (gamePid <= 0) b.Append("null"); else b.Append("{\"pid\":").Append(gamePid).Append(",\"counts\":[").Append(string.Join(",", gameCounts.Take(cpus).Select(x => Math.Max(0, x / 10000)))).Append("]}"); } json = b.Append(",\"restarts\":").Append(restarts).Append(",\"silent\":[").Append(string.Join(",", quiet)).Append("]}").ToString();
    }
}

#if TRY
static class Try
{
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread(); [DllImport("kernel32.dll")] static extern UIntPtr SetThreadAffinityMask(IntPtr t, UIntPtr m); [DllImport("kernel32.dll")] static extern int GetCurrentThreadId(); [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long i, out long k, out long u); static volatile bool stop;
    static void Load(int cpu, double part) { new Thread(delegate() { SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)(1UL << cpu)); System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); while (!stop) { double at = w.Elapsed.TotalMilliseconds % 50; if (at >= 50 * part) Thread.Sleep(1); } }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start(); }
    static double Busy(int ms) { long i, k, u, i2, k2, u2; GetSystemTimes(out i, out k, out u); Thread.Sleep(ms); GetSystemTimes(out i2, out k2, out u2); return 100.0 * (1 - (double)(i2 - i) / (k2 - k + u2 - u)); }
    static void Main(string[] a)
    {
        StringBuilder o = new StringBuilder(); try
        {
            System.Diagnostics.Process me = System.Diagnostics.Process.GetCurrentProcess(); double off = (Busy(4000) + Busy(4000)) / 2; CoreWatch c = new CoreWatch(); c.Want(me.Id); Thread.Sleep(3000); TimeSpan t0 = me.TotalProcessorTime; c.Want(me.Id); double on = Busy(4000); c.Want(me.Id); on = (on + Busy(4000)) / 2; me.Refresh(); double own = (me.TotalProcessorTime - t0).TotalMilliseconds / 8000 * 100;
            o.AppendLine("whole PC busy: without " + off.ToString("0.00") + " %, with " + on.ToString("0.00") + " %. The watcher itself: " + own.ToString("0.0") + " % of one thread");
            Load(5, 1); Load(20, 0.5); Load(30, 0.2); for (int i = 0; i < 4; i++) { c.Want(me.Id); Thread.Sleep(2500); } o.AppendLine("expected from me (" + me.Id + "): thread 5 near 100, thread 20 near 50, thread 30 near 20"); o.AppendLine(c.Json()); stop = true; c.Stop(); o.AppendLine("after stop: " + c.Json());
        }
        catch (Exception e) { o.AppendLine(e.ToString()); } System.IO.File.WriteAllText(a[0], o.ToString());
    }
}
#endif
