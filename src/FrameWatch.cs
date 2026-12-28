// PCSensorHub service - frame rate and response time of one game, measured by Intel PresentMon from Windows' own event log (ETW).
// Nothing is loaded into the game and no handle to it is opened. Runs only while a client keeps asking for it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;

// Radeon Software keeps a trace session of its own. Once that is full, Windows stops handing out the frame events to everybody,
// until the session is stopped (seen 27 Dec 2026). Only looked for while a game's frames have gone silent.
static class RadeonBlock
{
    public const string Name = "RSXTraceSession";
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint ControlTraceW(ulong h, string name, IntPtr props, uint code);
    public static uint Ask(string name, uint code)   // 0: is it there, 3: hand over what has been collected so far
    {
        const int size = 120 + 4096; IntPtr p = Marshal.AllocHGlobal(size);
        try { for (int i = 0; i < size; i += 4) Marshal.WriteInt32(p, i, 0); Marshal.WriteInt32(p, 0, size); Marshal.WriteInt32(p, 112, 120 + 2048); Marshal.WriteInt32(p, 116, 120); return ControlTraceW(0, name, p, code); }
        finally { Marshal.FreeHGlobal(p); }
    }
    // back: how many seconds ago Windows may have written down that the session is full
    public static bool On(double back)
    {
        if (Ask(Name, 0) != 0) return false;
        EventLogQuery q = new EventLogQuery("Microsoft-Windows-Kernel-EventTracing/Admin", PathType.LogName, "*[System[(EventID=1) and TimeCreated[timediff(@SystemTime) <= " + (long)(back * 1000) + "]]]") { ReverseDirection = true };
        using (EventLogReader r = new EventLogReader(q)) for (int i = 0; i < 50; i++) using (EventRecord e = r.ReadEvent()) { if (e == null) return false; if (e.Properties.Any(v => (v.Value as string) == Name)) return true; }
        return false;
    }
}

class FrameWatch
{
    class Long { public long N, At; public double Ms, Usual, Cpu, Gpu, Seen; public string Text; }   // At: on the performance counter
    readonly List<Long> longs = new List<Long>(); public Func<long, long, string> Look; long zero; static readonly double PerMs = Stopwatch.Frequency / 1000.0;
    struct Frame { public double T, At, Ms, Lag, Input, Cpu, Gpu; }
    const string Session = "PCSensorHubFrames"; public static int FlushMs = 250; Timer early;   // Windows holds the events back for a second or two, unless it is asked for them
    readonly object gate = new object(); readonly Queue<Frame> recent = new Queue<Frame>();
    readonly int[] hist = new int[5001];   // whole session, 0.1 ms steps
    readonly Dictionary<string, int> chains = new Dictionary<string, int>(), modes = new Dictionary<string, int>();
    static readonly string Exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PresentMon.exe");
    readonly Stopwatch clock = Stopwatch.StartNew(); readonly double[] gpus = new double[5];
    int pid, stutters, inputs, lags; long count; double sum, inputSum, lagSum, avg; string[] head; string mode = ""; Process tool; double asked = -1e9, heard, revived = -1e9, looked = -1e9; bool blocked, looking, sure;

    public void Want(int id)
    {
        lock (gate)
        {
            asked = clock.Elapsed.TotalSeconds; if (id == pid) return;
            Stop(); if (id <= 0 || !File.Exists(Exe)) return;
            pid = id; recent.Clear(); chains.Clear(); modes.Clear(); Array.Clear(hist, 0, hist.Length); stutters = inputs = lags = 0; count = 0; sum = inputSum = lagSum = avg = 0; head = null; mode = ""; longs.Clear(); zero = 0;
            Begin(id);
        }
    }
    void Begin(int id)
    {
        {
            try
            {
                Process p = new Process { StartInfo = new ProcessStartInfo(Exe, "--output_stdout --no_console_stats --stop_existing_session --session_name " + Session + " --qpc_time --process_id " + id)
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true } };
                p.OutputDataReceived += delegate(object o, DataReceivedEventArgs e) { if (e.Data != null) Line(p, e.Data); };
                p.Start(); p.BeginOutputReadLine(); tool = p; heard = clock.Elapsed.TotalSeconds; if (early == null && FlushMs > 0) early = new Timer(delegate { try { RadeonBlock.Ask(Session, 3); } catch { } }, null, FlushMs, FlushMs);
            }
            catch { pid = 0; }
        }
    }

    // called on every poll: ends the measurement when nobody asks any more
    public void Tick()
    {
        lock (gate)
        {
            double now = clock.Elapsed.TotalSeconds; if (pid == 0) return; if (now - asked > 12) { Stop(); return; }
            if (now - heard <= 6) { blocked = sure = false; return; }
            if (!looking && now - looked > 10)
            {
                looking = true; looked = now; double back = count > 0 ? now - heard + 120 : 43200;
                ThreadPool.QueueUserWorkItem(delegate { bool b = false; try { b = RadeonBlock.On(back); } catch { } lock (gate) { looking = false; sure = true; blocked = b && clock.Elapsed.TotalSeconds - heard > 6; } });
            }
            if (sure && !blocked && now - revived > 30) Revive(now);
        }
    }

    // PresentMon can go silent in the middle of a game (seen when Radeon Software restarted, 27 Dec 2026). A new one takes over and the session's numbers stay.
    void Revive(double now)
    {
        revived = now; Process p = tool; tool = null; head = null; chains.Clear();
        if (p != null) try { if (!p.HasExited) p.Kill(); } catch { }
        Begin(pid);   // also ends the trace session the old one left behind
    }

    public void Stop()
    {
        lock (gate)
        {
            Process p = tool; tool = null; pid = 0; if (early != null) { early.Dispose(); early = null; } if (p == null) return;
            try
            {
                using (Process q = Process.Start(new ProcessStartInfo(Exe, "--terminate_existing_session --session_name " + Session) { UseShellExecute = false, CreateNoWindow = true })) q.WaitForExit(3000);
                if (!p.WaitForExit(1500)) p.Kill();
            }
            catch { }
        }
    }

    void Line(Process from, string s)
    {
        string[] c = s.Split(',');
        lock (gate)
        {
            if (from != tool) return; heard = clock.Elapsed.TotalSeconds;
            if (head == null) { if (Array.IndexOf(c, "MsBetweenPresents") >= 0) head = c; return; }
            string chain = Text(c, "SwapChainAddress"); int n; chains.TryGetValue(chain, out n); chains[chain] = n + 1;
            if (chains.Values.Max() > n + 1) return;   // follow the busiest swap chain only
            double ms = Num(c, "MsBetweenPresents"); if (double.IsNaN(ms) || ms <= 0) return;
            long at; if (!long.TryParse(Text(c, "TimeInQPC"), out at)) return; if (zero == 0) zero = at; Frame f = new Frame { T = Math.Max(0, (at - zero) / PerMs), At = clock.Elapsed.TotalSeconds, Ms = ms, Input = Num(c, "MsAllInputToPhotonLatency"), Cpu = Num(c, "MsCPUBusy"), Gpu = Num(c, "MsGPUBusy") };
            f.Lag = (at - Num(c, "CPUStartQPC")) / PerMs + Num(c, "MsUntilDisplayed");
            Long prev = longs.Count == 0 ? null : longs[longs.Count - 1]; if (prev != null && prev.N == count - 1 && f.Gpu > prev.Gpu) prev.Gpu = f.Gpu;   // the graphics card works a few frames behind, so the work that held a frame up can be listed with one just before or after it
            recent.Enqueue(f); while (recent.Count > 20000 || recent.Peek().At < f.At - 30) recent.Dequeue();
            string m = Text(c, "PresentMode"); int k; modes.TryGetValue(m, out k); modes[m] = k + 1; mode = m;
            hist[Math.Min(hist.Length - 1, (int)(ms * 10))]++; count++; sum += ms;
            if (avg > 0 && ms > 25 && ms > avg * 2.5) { stutters++; double g = double.IsNaN(f.Gpu) ? 0 : Math.Max(f.Gpu, gpus.Max()); longs.Add(new Long { N = count - 1, At = at, Ms = ms, Usual = avg, Cpu = f.Cpu, Gpu = g, Seen = f.At }); if (longs.Count > 200) longs.RemoveAt(0); } gpus[count % gpus.Length] = double.IsNaN(f.Gpu) ? 0 : f.Gpu; avg = avg == 0 ? ms : avg * 0.98 + Math.Min(ms, 100) * 0.02;
            if (!double.IsNaN(f.Input) && f.Input < 1000) { inputs++; inputSum += f.Input; }
            if (!double.IsNaN(f.Lag) && f.Lag < 1000) { lags++; lagSum += f.Lag; }
        }
    }
    string Text(string[] c, string n) { int i = Array.IndexOf(head, n); return i >= 0 && i < c.Length ? c[i] : ""; }
    double Num(string[] c, string n) { double d; return double.TryParse(Text(c, n), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : double.NaN; }

    static string V(double d) { return double.IsNaN(d) || double.IsInfinity(d) ? "null" : Math.Round(d, 2).ToString(CultureInfo.InvariantCulture); }
    static double Mean(IEnumerable<double> x) { double s = 0; int n = 0; foreach (double v in x) if (!double.IsNaN(v) && v < 1000) { s += v; n++; } return n == 0 ? double.NaN : s / n; }

    // the last 10 seconds in 50 ms steps, oldest first: shortest and longest frame of each step, so no spike gets lost. 0 = no frame.
    const int Steps = 200; const double Step = 50;
    static string Graph(Frame[] a)
    {
        double end = double.NaN; for (int i = a.Length - 1; i >= 0 && double.IsNaN(end); i--) end = a[i].T; if (double.IsNaN(end)) return "[]";
        long first = (long)Math.Floor(end / Step) - Steps; double[] lo = new double[Steps], hi = new double[Steps];
        for (int i = a.Length - 1; i >= 0; i--)
        {
            if (double.IsNaN(a[i].T)) continue; long k = (long)Math.Floor(a[i].T / Step) - first; if (k < 0) break; if (k >= Steps) continue;
            if (hi[k] == 0 || a[i].Ms < lo[k]) lo[k] = a[i].Ms; if (a[i].Ms > hi[k]) hi[k] = a[i].Ms;
        }
        StringBuilder b = new StringBuilder("["); for (int i = 0; i < Steps; i++) { if (i > 0) b.Append(','); b.Append(lo[i].ToString("0.#", CultureInfo.InvariantCulture)).Append(',').Append(hi[i].ToString("0.#", CultureInfo.InvariantCulture)); } return b.Append(']').ToString();
    }

    // every frame of the last 8 seconds, so a client that asks at least that often can keep them all. 14 bytes a frame.
    string Raw(double now)
    {
        Frame[] a = recent.Where(f => f.At > now - 8).ToArray(); MemoryStream m = new MemoryStream(a.Length * 14); BinaryWriter w = new BinaryWriter(m);
        foreach (Frame f in a) { w.Write((uint)(double.IsNaN(f.T) ? 0 : f.T * 10)); foreach (double v in new[] { f.Ms, f.Input, f.Lag, f.Gpu, f.Cpu }) w.Write(double.IsNaN(v) || v < 0 ? ushort.MaxValue : (ushort)Math.Min(65534, v * 100)); }
        return "{\"first\":" + (count - a.Length) + ",\"data\":\"" + Convert.ToBase64String(m.ToArray()) + "\"}";
    }

    string Longs(double now)   // looked into once Windows has delivered everything about that moment, then offered for 15 seconds
    {
        List<string> l = new List<string>(); foreach (Long x in longs) { if (x.Text == null) { if (now - x.Seen < 1.5) continue; string s = Look == null ? null : Look(x.At - (long)(x.Ms * PerMs), x.At); if (s == null && now - x.Seen < 5) continue; x.Text = s ?? "\"seen\":false"; x.Seen = now; } if (now - x.Seen < 15) l.Add("{\"at\":" + x.At + ",\"n\":" + x.N + ",\"ms\":" + V(x.Ms) + ",\"usual\":" + V(x.Usual) + ",\"cpu\":" + V(x.Cpu) + ",\"gpu\":" + V(x.Gpu) + "," + x.Text + "}"); }
        return "[" + string.Join(",", l) + "]";
    }

    public string Json()
    {
        lock (gate)
        {
            if (pid == 0) return "null";
            double now = clock.Elapsed.TotalSeconds; Frame[] a = recent.ToArray(); double end = a.Length > 0 && now - a[a.Length - 1].At < 3 ? a[a.Length - 1].At : now; Frame[] last = a.Where(f => f.At > end - 1).ToArray();   // frames can arrive late, so a short gap keeps the last value
            double ms = Mean(last.Select(f => f.Ms)), low = double.NaN, sessionLow = double.NaN;
            if (a.Length >= 200) { double[] t = a.Select(f => f.Ms).ToArray(); Array.Sort(t); low = 1000 / t[(int)(t.Length * 0.99)]; }
            if (count >= 1000) { long left = count / 100; for (int i = hist.Length - 1; i >= 0; i--) { left -= hist[i]; if (left <= 0) { sessionLow = 1000 / (i / 10.0 + 0.05); break; } } }
            string main = modes.Count == 0 ? "" : modes.OrderByDescending(m => m.Value).First().Key;
            return "{\"pid\":" + pid + ",\"blocked\":" + (blocked ? "true" : "false") + ",\"fps\":" + V(1000 / ms) + ",\"ms\":" + V(ms) + ",\"low\":" + V(low) + ",\"input\":" + V(Mean(a.Where(f => f.At > now - 3).Select(f => f.Input))) + ",\"lag\":" + V(Mean(last.Select(f => f.Lag)))
                + ",\"cpu\":" + V(Mean(last.Select(f => f.Cpu))) + ",\"gpu\":" + V(Mean(last.Select(f => f.Gpu))) + ",\"mode\":\"" + mode.Replace("\"", "") + "\",\"s_mode\":\"" + main.Replace("\"", "") + "\",\"s_frames\":" + count
                + ",\"s_fps\":" + V(count == 0 ? double.NaN : 1000 * count / sum) + ",\"s_low\":" + V(sessionLow) + ",\"s_stutters\":" + stutters + ",\"s_input\":" + V(inputs == 0 ? double.NaN : inputSum / inputs) + ",\"s_lag\":" + V(lags == 0 ? double.NaN : lagSum / lags) + ",\"graph\":" + Graph(a) + ",\"longs\":" + Longs(now) + ",\"rec\":" + Raw(now) + "}";
        }
    }
}
