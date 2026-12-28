// RevoScope - stability test: works one core at a time at its highest clock, checks every result and watches for hardware errors.
// The work runs in a program of its own (RevoScope.exe --steady), so a core that isn't stable can't take the window down with it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// ---- the work. Every job gives the same number each time on a healthy core
class Work
{
    readonly double[] re, im, cos, sin, re2, im2, cos2, sin2; readonly byte[] raw = new byte[1 << 17]; readonly uint[] mix = new uint[1 << 14];
    readonly AesCryptoServiceProvider aes = new AesCryptoServiceProvider { Mode = CipherMode.CBC, Padding = PaddingMode.None, Key = Enumerable.Range(1, 32).Select(i => (byte)(i * 7)).ToArray(), IV = new byte[16] }; readonly SHA256CryptoServiceProvider sha = new SHA256CryptoServiceProvider();
    public const int Jobs = 4; public static readonly string[] Names = { "Small math", "Large math", "Encryption", "Whole numbers" };
    public Work() { Table(1 << 10, out re, out im, out cos, out sin); Table(1 << 16, out re2, out im2, out cos2, out sin2); }
    static void Table(int n, out double[] a, out double[] b, out double[] c, out double[] s) { a = new double[n]; b = new double[n]; c = new double[n / 2]; s = new double[n / 2]; for (int i = 0; i < n / 2; i++) { c[i] = Math.Cos(2 * Math.PI * i / n); s[i] = Math.Sin(2 * Math.PI * i / n); } }

    public ulong Do(int job) { return job == 0 ? Waves(re, im, cos, sin, 260) : job == 1 ? Waves(re2, im2, cos2, sin2, 2) : job == 2 ? Seal() : Whole(); }

    static ulong Waves(double[] a, double[] b, double[] c, double[] s, int times)   // Fourier transform there and back again
    {
        int n = a.Length; uint x = 2463534242; for (int i = 0; i < n; i++) { x ^= x << 13; x ^= x >> 17; x ^= x << 5; a[i] = x / 4294967296.0 - 0.5; b[i] = 0.5 - a[i] * a[i]; }
        for (int t = 0; t < times; t++) { Turn(a, b, c, s, 1); Turn(a, b, c, s, -1); double f = 1.0 / n; for (int i = 0; i < n; i++) { a[i] *= f; b[i] *= f; } }
        ulong h = 14695981039346656037; for (int i = 0; i < n; i++) { h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(a[i])) * 1099511628211; h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(b[i])) * 1099511628211; } return h;
    }
    static void Turn(double[] a, double[] b, double[] c, double[] s, double way)
    {
        int n = a.Length; for (int i = 1, j = 0; i < n; i++) { int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { double t = a[i]; a[i] = a[j]; a[j] = t; t = b[i]; b[i] = b[j]; b[j] = t; } }
        for (int len = 2; len <= n; len <<= 1) { int half = len >> 1, step = n / len; for (int i = 0; i < n; i += len) for (int k = 0, w = 0; k < half; k++, w += step) { int p = i + k, q = p + half; double wr = c[w], wi = way * s[w], xr = a[q] * wr - b[q] * wi, xi = a[q] * wi + b[q] * wr; a[q] = a[p] - xr; b[q] = b[p] - xi; a[p] += xr; b[p] += xi; } }
    }
    ulong Seal()
    {
        for (int i = 0; i < raw.Length; i++) raw[i] = (byte)(i * 31 + (i >> 8)); using (ICryptoTransform e = aes.CreateEncryptor()) for (int t = 0; t < 60; t++) e.TransformBlock(raw, 0, raw.Length, raw, 0); return BitConverter.ToUInt64(sha.ComputeHash(raw), 0);
    }
    ulong Whole()
    {
        ulong x = 88172645463325252, sum = 0; for (int r = 0; r < 12; r++) { for (int i = 0; i < mix.Length; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; mix[i] = (uint)x; } Array.Sort(mix); for (int i = 1; i < mix.Length; i++) { ulong d = (ulong)(mix[i] - mix[i - 1]) + 3; sum = sum * 6364136223846793005 + x / d + x % d; if ((sum & 7) == 0) sum ^= (ulong)i; } } return sum;
    }

    // ---- the program that does it: --steady group mask seconds parent [flaw]
    [StructLayout(LayoutKind.Sequential)] struct Aff { public UIntPtr Mask; public ushort Group, A, B, C; }
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread(); [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetThreadGroupAffinity(IntPtr t, ref Aff a, IntPtr old); [DllImport("kernel32.dll")] static extern bool GetProcessAffinityMask(IntPtr p, out UIntPtr mine, out UIntPtr all); [DllImport("kernel32.dll")] static extern bool SetProcessAffinityMask(IntPtr p, UIntPtr m); [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint m); [DllImport("kernel32.dll")] static extern int GetCurrentProcessorNumber();
    static bool Pin(ushort group, ulong mask) { Aff a = new Aff { Mask = (UIntPtr)mask, Group = group }; return SetThreadGroupAffinity(GetCurrentThread(), ref a, IntPtr.Zero); }
    static ulong[] Truth(ushort group, ulong mask, ulong all)   // worked out on three other cores. Two have to agree
    {
        List<int> free = Enumerable.Range(0, 64).Where(i => (all >> i & 1) != 0 && (mask >> i & 1) == 0).ToList(); ulong[][] got = new ulong[3][]; Thread[] t = new Thread[3];
        for (int i = 0; i < 3; i++) { int n = i; t[n] = new Thread(delegate() { Thread.BeginThreadAffinity(); if (free.Count > 0) Pin(group, 1UL << free[n * (free.Count - 1) / 2]); Work w = new Work(); got[n] = Enumerable.Range(0, Jobs).Select(j => w.Do(j)).ToArray(); }); t[n].Start(); } foreach (Thread x in t) x.Join();
        for (int i = 0; i < 3; i++) for (int k = i + 1; k < 3; k++) if (got[i].SequenceEqual(got[k])) return got[i]; return null;
    }
    public static int Run(string[] a)
    {
        SetErrorMode(0x8007); ushort group = ushort.Parse(a[1]); ulong mask = ulong.Parse(a[2]); int secs = int.Parse(a[3]), parent = int.Parse(a[4]); string flaw = a.Length > 5 ? a[5] : ""; UIntPtr mine, all; IntPtr me = Process.GetCurrentProcess().Handle; if (GetProcessAffinityMask(me, out mine, out all) && mine != all) SetProcessAffinityMask(me, all);
        Thread w = new Thread(delegate() { try { using (Process p = Process.GetProcessById(parent)) p.WaitForExit(); } catch (Exception) { } Environment.Exit(3); }) { IsBackground = true }; w.Start();   // never outlives the window
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal; } catch (Exception) { }
        ulong[] want = Truth(group, mask, (ulong)all == 0 ? ~0UL : (ulong)all); if (want == null) { Say("UNSURE"); return 0; }
        Thread.BeginThreadAffinity(); if (!Pin(group, mask)) { Say("NOPIN"); return 0; } Work k = new Work(); Stopwatch t = Stopwatch.StartNew(); long n = 0; double told = -1; Random pause = new Random(7); Say("GO");
        while (t.Elapsed.TotalSeconds < secs)
        {
            int job = (int)(n % Jobs); ulong h = k.Do(job); n++; double at = t.Elapsed.TotalSeconds; if (flaw != "" && at > 2) { if (flaw == "bad") h ^= 1; else if (flaw == "crash") Marshal.WriteInt32((IntPtr)16, 1); else if (flaw == "hang") Thread.Sleep(-1); }
            if (h != want[job]) { Say("BAD " + job + " " + at.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)); return 0; } if (at - told >= 1) { told = at; Say("T " + (int)at + " " + n + " " + GetCurrentProcessorNumber()); }
            if ((int)at % 30 >= 18) Thread.Sleep(pause.Next(1, 45));   // 18 seconds flat out, then 12 of short bursts: jumping between idle and full clock is where a low voltage shows first
        }
        Say("DONE " + n); return 0;
    }
    static void Say(string s) { Console.Out.WriteLine(s); Console.Out.Flush(); }
}

// ---- one run over the cores
class CoreTest { public int Number { get; set; } public int State { get; set; } public double Secs { get; set; } public long Checks { get; set; } public double Clock { get; set; } public double Temp { get; set; } public string Why { get; set; } public CoreTest() { Why = ""; } }   // State: 0 waiting, 1 testing, 2 passed, 3 not stable, 4 not finished
class SteadyRun { public long At { get; set; } public long Beat { get; set; } public int Secs { get; set; } public bool Open { get; set; } public string Halt { get; set; } public string Other { get; set; } public List<CoreTest> Cores { get; set; } public SteadyRun() { Halt = ""; Other = ""; Cores = new List<CoreTest>(); } }

class Steady
{
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f); [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    public const double Hot = 97; public SteadyRun Now; public volatile bool Running; public volatile int Left; public static string Flaw = ""; volatile string halt; volatile Process work; Dictionary<int, double> clocks = new Dictionary<int, double>(); double temp = double.NaN, hotSince = -1; readonly Stopwatch clock = Stopwatch.StartNew(); public static bool Keep = true;
    static string FileName { get { return Path.Combine(Path.GetDirectoryName(Session.Folder), "Stability.json"); } }
    public static DateTime Booted { get { return DateTime.UtcNow.AddMilliseconds(-(double)GetTickCount64()); } }

    void Save()   // straight to the disk, because the PC may go down in the next second
    {
        if (!Keep || Now == null) return; Now.Beat = DateTime.UtcNow.Ticks; byte[] b = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(Now)); try { Directory.CreateDirectory(Path.GetDirectoryName(FileName)); string t = FileName + ".new"; using (FileStream f = new FileStream(t, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) { f.Write(b, 0, b.Length); f.Flush(true); } if (File.Exists(FileName)) File.Replace(t, FileName, null); else File.Move(t, FileName); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    public CoreTest Load()   // the last results. Returns the core that took the PC down, if one did
    {
        if (!Keep || Running) return null; SteadyRun r; try { if (!File.Exists(FileName)) return null; r = new JavaScriptSerializer().Deserialize<SteadyRun>(File.ReadAllText(FileName)); } catch (Exception) { return null; } if (r == null || r.Cores == null) return null; CoreTest c = null;
        if (r.Open) { c = Mend(r, Booted, r.Beat != 0 && Booted.Ticks > r.Beat && Fell(new DateTime(r.Beat, DateTimeKind.Utc))); Now = r; Save(); } else Now = r; return c;
    }
    public static CoreTest Mend(SteadyRun r, DateTime booted, bool fell)
    {
        r.Open = false; CoreTest c = r.Cores.FirstOrDefault(x => x.State == 1); if (c == null) { if (r.Halt == "") r.Halt = "RevoScope closed before the test was done."; return null; }
        if (fell) { c.State = 3; c.Why = "The PC froze, crashed or restarted while this core was tested."; r.Halt = "The PC went down while Core " + c.Number + " was tested."; return c; }
        c.State = 4; c.Why = "RevoScope closed or the PC was restarted during this core."; r.Halt = "RevoScope closed before the test was done."; return null;
    }
    static bool Fell(DateTime since) { return Events("(EventID=41 and Provider[@Name='Microsoft-Windows-Kernel-Power']) or (EventID=1001 and Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'])", since).Count > 0; }
    static List<KeyValuePair<int, string>> Events(string what, DateTime since)
    {
        List<KeyValuePair<int, string>> l = new List<KeyValuePair<int, string>>(); try { using (EventLogReader r = new EventLogReader(new EventLogQuery("System", PathType.LogName, "*[System[(" + what + ") and TimeCreated[@SystemTime>='" + since.ToUniversalTime().ToString("o") + "']]]"))) for (int i = 0; i < 200; i++) { EventRecord e = r.ReadEvent(); if (e == null) break; using (e) { string s = ""; try { s = e.FormatDescription() ?? ""; } catch (Exception) { } l.Add(new KeyValuePair<int, string>(e.Id, s.Trim())); } } } catch (Exception) { } return l;
    }
    public static bool OfCore(int id) { return id == 18 || id == 19 || id == 20; }   // the others are PCI Express and memory

    public void Sense(double? t, CpuModel m) { if (!Running) return; if (t.HasValue) temp = t.Value; if (m != null) lock (clocks) foreach (CoreInfo c in m.Cores) clocks[c.Number] = c.Clock; }
    public void Stop(string why) { if (!Running || halt != null) return; halt = why; Process p = work; if (p != null) try { p.Kill(); } catch (Exception) { } }
    public static List<CoreInfo> Order(CpuModel m) { return m.Cores.OrderBy(c => m.Clusters.Where(k => k.C.Contains(c)).Select(k => k.C.IndexOf(c)).DefaultIfEmpty(0).First()).ThenBy(c => c.Number).ToList(); }   // from one half of the chip to the other, so each can cool down

    public void Start(CpuModel m, int secs, int only)
    {
        if (Running) return; SteadyRun was = Now; halt = null; hotSince = -1; temp = double.NaN; Running = true; List<CoreInfo> todo = only >= 0 ? m.Cores.Where(c => c.Number == only).ToList() : Order(m); Left = todo.Count;
        SteadyRun r = new SteadyRun { At = DateTime.UtcNow.Ticks, Secs = secs, Open = true, Cores = m.Cores.OrderBy(c => c.Number).Select(c => only >= 0 && c.Number != only && was != null ? was.Cores.FirstOrDefault(x => x.Number == c.Number) ?? new CoreTest { Number = c.Number } : new CoreTest { Number = c.Number }).ToList() }; Now = r; Save();
        Thread t = new Thread(delegate()
        {
            SetThreadExecutionState(0x80000001); try { foreach (CoreInfo c in todo) { if (halt != null) break; Left--; One(c, r.Cores.First(x => x.Number == c.Number), secs, r); } } catch (Exception e) { halt = "The test stopped: " + e.Message; }
            finally { SetThreadExecutionState(0x80000000); foreach (CoreTest c in r.Cores.Where(x => x.State == 1)) c.State = 4; r.Halt = halt ?? ""; r.Open = false; Save(); Running = false; }
        }) { IsBackground = true, Name = "stability" }; t.Start();
    }
    void One(CoreInfo c, CoreTest q, int secs, SteadyRun r)
    {
        q.State = 1; q.Why = ""; q.Secs = q.Clock = q.Temp = 0; q.Checks = 0; Save(); DateTime from = DateTime.UtcNow; string end = null; double heard = clock.Elapsed.TotalSeconds, looked = heard; ulong bit = c.Mask & (~c.Mask + 1); string flaw = Flaw.StartsWith(c.Number + ":") ? " " + Flaw.Substring(Flaw.IndexOf(':') + 1) : "";
        ProcessStartInfo s = new ProcessStartInfo(typeof(Steady).Assembly.Location, "--steady " + c.Group + " " + bit + " " + secs + " " + Process.GetCurrentProcess().Id + flaw) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using (Process p = new Process { StartInfo = s })
        {
            p.OutputDataReceived += delegate(object o, DataReceivedEventArgs e) { if (e.Data == null) return; heard = clock.Elapsed.TotalSeconds; string[] w = e.Data.Split(' '); if (w[0] == "T") { q.Secs = double.Parse(w[1]); q.Checks = long.Parse(w[2]); } else if (w[0] != "GO") end = e.Data; };
            p.Start(); work = p; p.BeginOutputReadLine(); if (halt != null) try { p.Kill(); } catch (Exception) { } bool hung = false;
            while (!p.WaitForExit(500))
            {
                double now = clock.Elapsed.TotalSeconds; if (now - heard > 20) { hung = true; try { p.Kill(); } catch (Exception) { } p.WaitForExit(5000); break; } double f; lock (clocks) if (q.Secs >= 2 && clocks.TryGetValue(c.Number, out f)) q.Clock = Math.Max(q.Clock, f); if (q.Secs >= 2 && !double.IsNaN(temp)) q.Temp = Math.Max(q.Temp, temp);
                if (temp >= Hot) { if (hotSince < 0) hotSince = now; else if (now - hotSince > 10) Stop("Stopped, because the processor stayed above " + Hot + " \u00B0C. Check its cooling first."); } else hotSince = -1;
                if (now - looked > 5) { looked = now; if (Machine(q, from, r)) { try { p.Kill(); } catch (Exception) { } p.WaitForExit(5000); break; } }
            }
            if (!hung) p.WaitForExit(); work = null; int code = 0; try { code = p.ExitCode; } catch (Exception) { }
            if (q.State == 3) { Save(); return; } if (halt != null) { q.State = 4; Save(); return; }
            if (hung) Fail(q, "The test stopped answering on this core."); else if (end != null && end.StartsWith("BAD")) { string[] w = end.Split(' '); q.Secs = double.Parse(w[2], System.Globalization.CultureInfo.InvariantCulture); Fail(q, "Wrong result after " + Math.Round(q.Secs) + " s (" + Work.Names[int.Parse(w[1])].ToLowerInvariant() + ")."); }
            else if (end == "UNSURE") { halt = "The other cores didn't agree on the right answers, so more than one isn't stable. Set Curve Optimizer, undervolts and memory back to default, then test again."; q.State = 4; }
            else if (end == "NOPIN") { q.State = 4; q.Why = "Windows wouldn't run the test on this core."; } else if (end == null || !end.StartsWith("DONE")) Fail(q, "The test crashed on this core (code " + ((uint)code).ToString("X8") + ")."); else { q.Checks = long.Parse(end.Split(' ')[1]); q.Secs = secs; Thread.Sleep(Keep ? 1500 : 200); if (!Machine(q, from, r)) q.State = 2; }
        }
        Save();
    }
    static void Fail(CoreTest q, string why) { q.State = 3; q.Why = why; }
    static bool Machine(CoreTest q, DateTime from, SteadyRun r)   // what the hardware itself reported since this core started
    {
        List<KeyValuePair<int, string>> l = Events("Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2 or Level=3)", from); int n = l.Count(e => OfCore(e.Key)), rest = l.Count - n; if (rest > 0) r.Other = "Windows also logged hardware errors that aren't from the processor cores. See Crash History."; if (n == 0) return false; Fail(q, "The processor reported " + (n == 1 ? "a hardware error" : n + " hardware errors") + " (WHEA) during this core."); return true;
    }

    // ---- words
    public static string Verdict(CoreTest c) { return c.State == 0 ? "Waiting" : c.State == 1 ? "Testing" : c.State == 2 ? "Passed" : c.State == 3 ? "Not Stable" : "Not Finished"; }
    public static string Clocked(double s) { TimeSpan t = TimeSpan.FromSeconds(Math.Round(s)); return (int)t.TotalMinutes + ":" + t.Seconds.ToString("00"); }
    public static string Advice(int failed, bool amd)
    {
        string s = amd ? "If you use Curve Optimizer, make this core's value 3 to 5 steps less negative, for example from -30 to -26, and test it again. " : "If you undervolted, give the processor a little more voltage and test again. "; s += "If you don't, set any overclock back to default first.";
        return failed < 3 ? s : s + " " + failed + " cores failed, so the memory can be the cause too: try it once with " + (amd ? "EXPO" : "XMP") + " off.";
    }
    public static string Summary(SteadyRun r, bool running, bool amd)
    {
        if (r == null) return "This works each core on its own at its highest clock and checks every result. That finds a Curve Optimizer value, undervolt or overclock that a normal stress test misses, because with all cores busy none of them reaches its top clock.\r\n\r\nPick how long to test each core, then Start Test. Save your work first: a core that isn't stable can freeze or restart the PC. RevoScope remembers which core it was.";
        List<CoreTest> bad = r.Cores.Where(c => c.State == 3).ToList(); int ok = r.Cores.Count(c => c.State == 2); StringBuilder s = new StringBuilder(); if (r.Halt != "" && !running) s.Append(r.Halt + "\r\n\r\n");
        if (bad.Count > 0) s.Append((bad.Count == 1 ? "Core " + bad[0].Number + " isn't stable. " : bad.Count + " cores aren't stable: " + string.Join(", ", bad.Select(c => c.Number)) + ". ") + Advice(bad.Count, amd)); else if (running) s.Append("No errors so far. You can keep using the PC for light things. Games would spoil the test, so it stops when one starts."); else if (ok == r.Cores.Count) s.Append("Every core passed" + (r.Secs < 300 ? ". This short test finds the worst problems. For a value you want to keep, run a longer one as well." : ". That's a good sign, though no test can prove a PC is stable forever.")); else s.Append(ok + " of " + r.Cores.Count + " cores passed.");
        if (r.Other != "") s.Append("\r\n\r\n" + r.Other); return s.ToString();
    }
    public static string Text(SteadyRun r, string cpu, bool amd)
    {
        StringBuilder s = new StringBuilder("RevoScope Stability Test, " + new DateTime(r.At, DateTimeKind.Utc).ToLocalTime().ToString("g") + "\r\n" + cpu + ", " + Clocked(r.Secs) + " per core\r\n\r\n"); foreach (CoreTest c in r.Cores) s.Append(("Core " + c.Number).PadRight(10) + Verdict(c).PadRight(14) + (c.Clock > 0 ? (c.Clock / 1000).ToString("0.00") + " GHz" : "").PadRight(12) + (c.Temp > 0 ? c.Temp.ToString("0") + " \u00B0C" : "").PadRight(8) + c.Why + "\r\n"); return s.Append("\r\n" + Summary(r, r.Open, amd)).ToString();
    }
}

partial class Form1
{
    readonly Panel firmPanel = new Panel(); readonly Grid firmGrid = new Grid(); readonly TextBox firmText = new TextBox(); readonly Button firmRun = new Button(), firmOne = new Button(), firmCopy = new Button(); readonly Pick firmBox = new Pick(); readonly Label firmNote = new Label(); readonly ContextMenuStrip firmMenu = new ContextMenuStrip(); readonly Steady firm = new Steady(); string firmPicked; readonly System.Windows.Forms.Timer firmTick = new System.Windows.Forms.Timer { Interval = 500 };
    static readonly int[] FirmSecs = { 60, 360, 1200 }; static bool Amd { get { return (Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "").Contains("AuthenticAMD"); } }

    void BuildFirm()
    {
        Sheet(firmGrid, "Stability of each core", new[] { "Core", "Result", "Time", "Highest Clock", "Hottest", "What Happened" }, new[] { 14, 12, 14, 12, 9, 39 }, delegate(int i) { }, delegate(string k) { firmPicked = k; ShowFirm(); }, firmMenu); firmMenu.Items.Add("Test This Core", null, delegate { StartFirm(true); }); firmMenu.Items.Add("Copy Results", null, delegate { CopyFirm(); }); Dress(firmMenu); firmGrid.Visible = true;
        firmText.Multiline = true; firmText.ReadOnly = true; firmText.ScrollBars = ScrollBars.Vertical; firmText.BorderStyle = BorderStyle.None; firmText.BackColor = Skin.Panel; firmText.ForeColor = Skin.Text; firmText.Dock = DockStyle.Fill; firmText.AccessibleName = "What the result means"; firmText.HandleCreated += delegate { SetWindowTheme(firmText.Handle, "DarkMode_Explorer", null); };
        Panel edge = new Panel { Dock = DockStyle.Bottom, Height = Skin.S(130), BackColor = Skin.Panel, Padding = new Padding(Skin.S(12), Skin.S(10), Skin.S(4), Skin.S(8)) }; edge.Controls.Add(firmText); firmPanel.Dock = DockStyle.Fill; firmPanel.Visible = false; firmPanel.BackColor = Skin.Back; firmPanel.Controls.Add(firmGrid); firmPanel.Controls.Add(edge);
        Drop(firmBox, "How long to test each core", new[] { "Quick - 1 Minute per Core", "Normal - 6 Minutes per Core", "Long - 20 Minutes per Core" }, Skin.S(230)); firmBox.Visible = false; firmBox.SelectedIndex = Math.Max(0, Math.Min(2, Setting("Steady", 0))); firmBox.SelectedIndexChanged += delegate { if (TestMode == 0) Remember("Steady", firmBox.SelectedIndex); ShowFirm(); };
        firmRun.Text = "Start Test"; firmOne.Text = "Test This Core"; firmCopy.Text = "Copy Results"; foreach (Button b in new[] { firmRun, firmOne, firmCopy }) { b.AutoSize = true; Flat(b); b.Visible = false; } firmNote.AutoSize = true; firmNote.Visible = false; firmNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0); firmNote.ForeColor = Skin.Muted;
        firmRun.Click += delegate { if (firm.Running) firm.Stop("You stopped the test."); else StartFirm(false); }; firmOne.Click += delegate { StartFirm(true); }; firmCopy.Click += delegate { CopyFirm(); };
        firmTick.Tick += delegate { if (firm.Running && game != null) firm.Stop("Stopped, because " + game.Name + " started."); if (view == 22 && showing || !firm.Running) ShowFirm(); if (!firm.Running) firmTick.Stop(); };
        Steady.Keep = TestMode == 0; if (TestMode == 0) { System.Windows.Forms.Timer late = new System.Windows.Forms.Timer { Interval = 3000 }; late.Tick += delegate { late.Dispose(); new Thread(delegate() { CoreTest c = firm.Load(); try { BeginInvoke((Action)delegate { ShowFirm(); if (c != null) try { tray.ShowBalloonTip(15000, "Core " + c.Number + " isn't stable", "The PC went down while RevoScope tested it. Open Stability Test to see what helps.", ToolTipIcon.Warning); } catch (Exception) { } }); } catch (InvalidOperationException) { } }) { IsBackground = true, Name = "stability load" }.Start(); }; late.Start(); }
    }
    void FirmView(int v) { bool on = v == 22; firmPanel.Visible = firmRun.Visible = firmBox.Visible = firmCopy.Visible = firmNote.Visible = on; firmOne.Visible = false; if (on) ShowFirm(); }
    void CopyFirm() { if (firm.Now == null) return; CopyText(Steady.Text(firm.Now, cpuView == null ? "" : cpuView.CpuName, Amd)); firmNote.Text = "Copied."; }
    void StartFirm(bool one)
    {
        if (firm.Running) return; if (Chip == null) { Message("Stability Test", "The test can't start", "Windows doesn't describe this CPU."); return; } if (game != null) { Message("Stability Test", "Close " + game.Name + " first", "A running game keeps the cores from reaching their highest clock."); return; } int n = -1; if (one && (!int.TryParse(firmPicked, out n) || !Chip.Cores.Any(c => c.Number == n))) return;
        int secs = FirmSecs[Math.Max(0, firmBox.SelectedIndex)]; double mins = secs / 60.0 * (one ? 1 : Chip.Cores.Count); using (AskDialog d = new AskDialog("Stability Test", "Save your work first", "This takes about " + (mins < 90 ? mins.ToString("0") + (mins == 1 ? " minute" : " minutes") : (mins / 60).ToString("0.#") + " hours") + ". If a core isn't stable, the PC can freeze or restart. RevoScope remembers which core it was. You can stop at any time.", "Start Test")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        GoFirm(secs, n);
    }
    void GoFirm(int secs, int only)
    {
        firm.Start(Chip, secs, only); firmTick.Start(); ShowFirm();
    }
    void ShowFirm()
    {
        SteadyRun r = firm.Now; bool on = firm.Running; firmRun.Text = on ? "Stop Test" : "Start Test"; firmBox.Enabled = !on; if (view != 22) return; List<CoreTest> l = r == null ? Chip == null ? new List<CoreTest>() : Chip.Cores.OrderBy(c => c.Number).Select(c => new CoreTest { Number = c.Number }).ToList() : r.Cores;
        Func<int, string> place = n => { CpuModel m = Chip; if (m == null || m.Clusters.Count < 2) return ""; Cluster k = m.Clusters.FirstOrDefault(x => x.C.Any(c => c.Number == n)); return k == null ? "" : ", " + k.Name; };
        Fill(firmGrid, l.Select(c => c.Number.ToString()).ToList(), l.Select(c => new[] { "Core " + c.Number + place(c.Number), r == null ? "Not Tested" : on || c.State != 0 ? Steady.Verdict(c) : "Not Tested", c.State == 1 ? Steady.Clocked(c.Secs) + " of " + Steady.Clocked(r.Secs) : c.Secs > 0 ? Steady.Clocked(c.Secs) : "", c.Clock > 0 ? (c.Clock / 1000).ToString("0.00") + " GHz" : "", c.Temp > 0 ? c.Temp.ToString("0") + " \u00B0C" : "", c.Why }).ToList(), l.Select(c => c.State == 0 || c.State == 4).ToList(), l.Select(c => Wrap(c.Why)).ToArray(), -1, firmPicked);
        for (int i = 0; i < l.Count && i < firmGrid.RowCount; i++) firmGrid.Rows[i].Cells[1].Style.ForeColor = l[i].State == 3 ? Color.FromArgb(255, 110, 100) : l[i].State == 1 ? Skin.Accent : l[i].State == 2 ? Skin.Text : Skin.Muted;
        CoreTest p = l.FirstOrDefault(c => c.Number.ToString() == firmPicked); firmOne.Visible = !on && p != null; string t = p != null && p.State == 3 ? "Core " + p.Number + " isn't stable. " + p.Why + "\r\n\r\n" + Steady.Advice(l.Count(c => c.State == 3), Amd) : Steady.Summary(r, on, Amd); if (firmText.Text != t) firmText.Text = t;
        if (on) { CoreTest c = l.FirstOrDefault(x => x.State == 1); int done = l.Count(x => x.State == 2 || x.State == 3), wait = firm.Left; double left = (wait * r.Secs + (c == null ? 0 : r.Secs - c.Secs)) / 60; firmNote.Text = (c == null ? "Starting" : "Testing Core " + c.Number) + ", about " + (left < 1 ? "a minute" : left < 90 ? Math.Ceiling(left) + " minutes" : (left / 60).ToString("0.#") + " hours") + " left"; }
        else if (firmNote.Text != "Copied.") firmNote.Text = r == null ? "" : "Tested " + new DateTime(r.At, DateTimeKind.Utc).ToLocalTime().ToString("g");
    }
    public void TestFirm()   // a picture with made-up results
    {
        if (Chip == null) return; SteadyRun r = new SteadyRun { At = DateTime.UtcNow.Ticks, Secs = 60 }; foreach (CoreInfo c in Chip.Cores) r.Cores.Add(new CoreTest { Number = c.Number, State = c.Number == 5 ? 3 : 2, Secs = c.Number == 5 ? 34 : 60, Clock = 5480 + c.Number * 11, Temp = 58 + c.Number % 4, Why = c.Number == 5 ? "Wrong result after 34 s (small math)." : "" }); firm.Now = r; ShowFirm();
    }
}
