// RevoScope - the service's part of Core Rules: once a second it gives newly started programs the cores you chose. It does nothing while there are no rules.
// Every program is handled once. If you or another tool change it afterwards, that stands.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

class Running { public int Pid; public string Name; public long Born; }

class Placer
{
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
    class Seen { public long Born; public int Turn; public int Tries; public ulong Mask; public bool Lock; }   // Mask: what RevoScope gave it, 0 for nothing
    readonly Dictionary<int, Seen> seen = new Dictionary<int, Seen>(); readonly ManualResetEvent stop = new ManualResetEvent(false); Thread boss; string last; CorePlan plan = new CorePlan(); int turn; bool was; int game; int gameAt; static int size = 1 << 20;

    public void Start() { if (!Pins.Able) return; boss = new Thread(Loop) { IsBackground = true, Name = "core rules", Priority = ThreadPriority.BelowNormal }; boss.Start(); }
    public void Stop() { stop.Set(); if (boss != null) boss.Join(3000); }
    public void Playing(int pid) { game = pid; gameAt = Environment.TickCount; }   // the window tells the service which game runs

    void Loop()
    {
        do
            try
            {
                string[] s = CorePlan.Stored(); string now = s == null ? "" : string.Join("\n", s); if (now != last) { last = now; plan = CorePlan.From(s); turn++; }
                if (!plan.Any && !seen.Values.Any(x => x.Mask != 0)) { seen.Clear(); continue; } List<Running> l = List(); if (l.Count > 0) Step(plan, l, game != 0 && unchecked(Environment.TickCount - gameAt) < 15000 && l.Any(x => x.Pid == game));
            }
            catch (Exception) { }
        while (!stop.WaitOne(1000));
    }

    public void Step(CorePlan p, List<Running> l, bool playing)
    {
        if (p != plan) { plan = p; turn++; } playing = playing && p.When == 1; if (playing != was) { was = playing; turn++; }
        HashSet<int> alive = new HashSet<int>(l.Select(x => x.Pid)); foreach (int d in seen.Keys.Where(k => !alive.Contains(k)).ToList()) seen.Remove(d);
        foreach (Running x in l) { Seen e; if (!seen.TryGetValue(x.Pid, out e) || e.Born != x.Born) seen[x.Pid] = e = new Seen { Born = x.Born, Turn = -1 }; if (e.Turn == turn) continue; if (e.Turn != -2) e.Tries = 0; e.Turn = turn; CoreRule r = p.Target(x.Name, PathOf(x.Pid), playing); if ((r != null || e.Mask != 0) && !Place(x, e, r) && ++e.Tries < 5) e.Turn = -2; }   // a program that has just started may not be ready, so up to five tries
    }
    static bool Place(Running x, Seen e, CoreRule r)
    {
        bool limit; int error; IntPtr h = Pins.Open(x.Pid, out limit, out error); if (h == IntPtr.Zero) return false;
        try
        {
            ulong s, m; if (!Pins.Read(h, out s, out m)) return false; bool mine = e.Mask != 0 && Pins.Is(s, m, e.Mask, e.Lock); ulong want = r == null ? Pins.Full : r.Mask; bool locked = r != null && r.Lock;
            if (r == null) { if (mine) Pins.Put(h, limit, want, false); e.Mask = 0; return true; }
            if (!Pins.Is(s, m, want, locked)) { bool free = s == 0 && m == Pins.Full; if (r.Exe == null && !free && !mine) { e.Mask = 0; return true; } if (Pins.Put(h, limit, want, locked) != 0) { e.Mask = 0; return false; } }   // the rules for all games and all background apps leave alone what already has a place
            e.Mask = want; e.Lock = locked; return true;
        }
        finally { Pins.CloseHandle(h); }
    }

    public static List<Running> List()
    {
        List<Running> all = new List<Running>(); IntPtr b = Marshal.AllocHGlobal(size); try
        {
            int need, rc; while ((rc = NtQuerySystemInformation(5, b, size, out need)) == unchecked((int)0xC0000004)) { Marshal.FreeHGlobal(b); b = IntPtr.Zero; size = need + 262144; b = Marshal.AllocHGlobal(size); } if (rc != 0) return all;
            for (IntPtr p = b; ; ) { int id = (int)Marshal.ReadInt64(p, 80), n = (ushort)Marshal.ReadInt16(p, 56) / 2; if (id > 4 && n > 0) all.Add(new Running { Pid = id, Born = Marshal.ReadInt64(p, 32), Name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, 64), n) }); int step = Marshal.ReadInt32(p); if (step == 0) break; p += step; }
        }
        finally { Marshal.FreeHGlobal(b); } return all;
    }
    public static string PathOf(int pid)   // asks Windows, not the program
    {
        const int room = 2048; IntPtr b = Marshal.AllocHGlobal(room), q = Marshal.AllocHGlobal(24); try { Marshal.WriteInt64(q, 0, pid); Marshal.WriteInt64(q, 8, 0); Marshal.WriteInt16(q, 10, room); Marshal.WriteIntPtr(q, 16, b); int got; if (NtQuerySystemInformation(88, q, 24, out got) != 0) return ""; return Marshal.PtrToStringUni(b, (ushort)Marshal.ReadInt16(q, 8) / 2); } finally { Marshal.FreeHGlobal(b); Marshal.FreeHGlobal(q); }
    }
}
