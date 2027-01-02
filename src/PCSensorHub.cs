// PCSensorHub - reads hardware sensors with LibreHardwareMonitorLib and hands the
// latest snapshot (JSON) to any local client that connects to \\.\pipe\PCSensorHub.
// Read-only: it never sets fan speeds, voltages or clocks.
// Must stay C# 5 so the compiler bundled with Windows can build it.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

[assembly: AssemblyVersion("1.48.8.0")]
[assembly: AssemblyTitle("RevoScope service")]
[assembly: AssemblyProduct("RevoScope")]

class Stat { public double Min = double.MaxValue, Max = double.MinValue, Sum, N; }

class Poller
{
    public readonly FrameWatch Frames = new FrameWatch(); public readonly CoreWatch Cores = new CoreWatch(); public readonly Placer Rules = new Placer(); readonly Batteries wireless = new Batteries(); readonly GpuFallback gpuFallback = new GpuFallback();
    const int BaseMs = 2000, FastestMs = 250, SlowestMs = 5000, LeaseMs = 12000, SpdMs = 5000;
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    volatile int wantedMs = BaseMs; long wantedAt; double weight = 1;
    DateTime lastSpd = DateTime.MinValue, lastPoll = DateTime.MinValue;

    // An open window asks for a faster rate with every read. When it stops asking, the rate returns to normal.
    public void Request(int ms)
    {
        ms = Math.Max(FastestMs, Math.Min(SlowestMs, ms)); bool faster = ms < PollMs;
        Interlocked.Exchange(ref wantedAt, Environment.TickCount); wantedMs = ms; if (faster) wake.Set();
    }
    int PollMs { get { int ms = unchecked(Environment.TickCount - (int)Interlocked.Read(ref wantedAt)) < LeaseMs ? wantedMs : BaseMs; return System.Diagnostics.Stopwatch.GetTimestamp() < Interlocked.Read(ref phoneEnds) ? Math.Min(ms, PhoneMs) : ms; } }

    // The phone app is on screen. Kept apart from the window's rate, and the faster of the two counts, so a phone never slows the Dashboard down.
    const int PhoneMs = 500; long phoneEnds;
    public void Phone()
    {
        bool faster = PhoneMs < PollMs; Interlocked.Exchange(ref phoneEnds, System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency * LeaseMs / 1000); if (faster) wake.Set();
    }

    const int StorageMs = 30000;   // drives are read less often
    readonly Dictionary<string, Stat> stats = new Dictionary<string, Stat>();
    readonly Dictionary<string, string> errors = new Dictionary<string, string>();
    readonly Dictionary<string, double> cost = new Dictionary<string, double>();
    readonly ManualResetEvent stop = new ManualResetEvent(false);
    readonly DateTime started = DateTime.UtcNow;
    volatile string[] json = { "{\"ready\":false}" };   // the readings, cut in two where the frames go
    Thread worker; bool spd;
    DateTime lastStorage = DateTime.MinValue;

    // devices the user turned off, kept for the whole PC
    const string OffKey = @"SOFTWARE\PCSensorHub";
    readonly object offGate = new object();
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> known = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
    volatile HashSet<string> off = LoadOff();
    static HashSet<string> LoadOff() { try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(OffKey)) return new HashSet<string>((k == null ? null : k.GetValue("SensorsOff") as string[]) ?? new string[0]); } catch { return new HashSet<string>(); } }
    public void Turn(string id, bool read)
    {
        if (!known.ContainsKey(id)) return;
        lock (offGate)
        {
            HashSet<string> n = new HashSet<string>(off);
            if (read ? !n.Remove(id) : !n.Add(id)) return;
            off = n;
            try { using (RegistryKey k = Registry.LocalMachine.CreateSubKey(OffKey)) k.SetValue("SensorsOff", new List<string>(n).ToArray(), RegistryValueKind.MultiString); } catch { }
        }
        wake.Set();
    }

    public string Json { get { string[] j = json; return j.Length < 2 ? j[0] : j[0] + Frames.Json() + j[1]; } }   // frames are as new as the question, however slowly the sensors are read

    public void Start()
    {
        worker = new Thread(Run) { IsBackground = true, Name = "poller", Priority = ThreadPriority.BelowNormal };
        worker.Start(); wireless.Start();
    }

    public void Stop() { stop.Set(); wireless.Stop(); if (worker != null) worker.Join(8000); }

    void Run()
    {
        Computer pc = new Computer();
        pc.IsCpuEnabled = true;
        pc.IsGpuEnabled = true;
        pc.IsMotherboardEnabled = true;
        pc.IsMemoryEnabled = true;
        pc.IsStorageEnabled = true;
        pc.IsNetworkEnabled = true;
        pc.IsControllerEnabled = false;   // leave USB fan/RGB controllers alone
        try { pc.Open(); }
        catch (Exception e) { errors["open"] = e.GetType().Name + ": " + e.Message; }
        try { gpuFallback.Init(pc.Hardware); } catch { }

        do
        {
            DateTime t0 = DateTime.UtcNow;
            bool storage = (t0 - lastStorage).TotalMilliseconds >= StorageMs;
            if (storage) lastStorage = t0;
            spd = (t0 - lastSpd).TotalMilliseconds >= SpdMs; if (spd) lastSpd = t0;
            weight = lastPoll == DateTime.MinValue ? 1 : Math.Min(10, Math.Max(0.05, (t0 - lastPoll).TotalSeconds)); lastPoll = t0;
            try
            {
                List<IHardware> all = new List<IHardware>();
                foreach (IHardware h in pc.Hardware) Refresh(h, storage, all);
                gpuFallback.Sample();
                Frames.Tick(); json = Build(all, (DateTime.UtcNow - t0).TotalMilliseconds).Split('\u0001');
            }
            catch (Exception e) { errors["poll"] = e.GetType().Name + ": " + e.Message; }
            int left = PollMs - (int)(DateTime.UtcNow - t0).TotalMilliseconds;
            if (WaitHandle.WaitAny(new WaitHandle[] { stop, wake }, Math.Max(50, left)) == 0) break;
        } while (true);

        gpuFallback.Close(); Frames.Stop(); Cores.Stop(); try { pc.Close(); } catch { }
    }

    void Refresh(IHardware h, bool storage, List<IHardware> all)
    {
        bool stick = h.HardwareType == HardwareType.Memory && h.Sensors.Any(z => z.SensorType == SensorType.Temperature);   // read over a slow bus
        string hid = h.Identifier.ToString(); known[hid] = true;
        if (off.Contains(hid)) { errors.Remove(hid); cost.Remove(hid); }
        else if (stick ? spd : (h.HardwareType != HardwareType.Storage || storage))
        {
            string key = h.Identifier.ToString();
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            try { h.Update(); errors.Remove(key); cost[key] = sw.Elapsed.TotalMilliseconds; }
            catch (Exception e) { errors[key] = h.Name + ": " + e.GetType().Name + ": " + e.Message; }
        }
        all.Add(h);
        foreach (IHardware s in h.SubHardware) Refresh(s, storage, all);
    }

    string Build(List<IHardware> all, double pollCost)
    {
        StringBuilder b = new StringBuilder(65536);
        b.Append("{\"ready\":true,\"version\":").Append(Q(System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3))).Append(",\"library\":").Append(Q("LibreHardwareMonitorLib " + typeof(Computer).Assembly.GetName().Version));
        b.Append(",\"pawnio\":").Append(Q(PawnIoVersion()));
        b.Append(",\"started_ms\":").Append(Ms(started)).Append(",\"updated_ms\":").Append(Ms(DateTime.UtcNow));
        b.Append(",\"polling_ms\":").Append(PollMs).Append(",\"poll_cost_ms\":").Append(Num(pollCost));
        b.Append(",\"frames\":").Append('\u0001').Append(",\"cores\":").Append(Cores.Json()).Append(",\"errors\":[");
        bool first = true;
        foreach (string e in errors.Values) { if (!first) b.Append(','); first = false; b.Append(Q(e)); }
        b.Append("],\"hardware\":[");
        first = true;
        foreach (IHardware h in all)
        {
            ISensor[] sensors = h.Sensors;
            bool gone = off.Contains(h.Identifier.ToString()); if (gone) sensors = new ISensor[0]; else if (sensors.Length == 0) continue;
            if (!first) b.Append(','); first = false;
            b.Append("{\"name\":").Append(Q(h.Name)).Append(",\"type\":").Append(Q(h.HardwareType.ToString()));
            double ms; cost.TryGetValue(h.Identifier.ToString(), out ms);
            b.Append(",\"id\":").Append(Q(h.Identifier.ToString())).Append(",\"can_off\":true").Append(gone ? ",\"off\":true" : "").Append(",\"update_ms\":").Append(Num(ms)).Append(",\"readings\":[");
            bool f2 = true;
            foreach (ISensor s in sensors)
            {
                if (s.ValuesTimeWindow != TimeSpan.Zero) s.ValuesTimeWindow = TimeSpan.Zero;  // no history: keeps memory flat
                string id = s.Identifier.ToString();
                Stat st;
                if (!stats.TryGetValue(id, out st)) { st = new Stat(); stats[id] = st; }
                bool ok = s.Value.HasValue && !float.IsNaN(s.Value.Value) && !float.IsInfinity(s.Value.Value);
                if (ok)
                {
                    double v = s.Value.Value;
                    if (v < st.Min) st.Min = v;
                    if (v > st.Max) st.Max = v;
                    st.Sum += v * weight; st.N += weight;
                }
                if (!f2) b.Append(','); f2 = false;
                b.Append("{\"label\":").Append(Q(s.Name)).Append(",\"type\":").Append(Q(s.SensorType.ToString()));
                b.Append(",\"id\":").Append(Q(id)).Append(",\"value\":").Append(ok ? Num(s.Value.Value) : "null");
                if (st.N > 0)
                    b.Append(",\"min\":").Append(Num(st.Min)).Append(",\"max\":").Append(Num(st.Max)).Append(",\"avg\":").Append(Num(st.Sum / st.N));
                b.Append('}');
            }
            b.Append("]}");
        }
        string gf = gpuFallback.BuildJson(weight);
        if (gf.Length > 0) { b.Append(first ? gf.TrimStart(',') : gf); first = false; }
        string w = wireless.Json; b.Append(first ? w.TrimStart(',') : w);
        return b.Append("]}").ToString();
    }

    static string pawn;
    static string PawnIoVersion()
    {
        if (pawn != null) return pawn;
        string v = "not installed";
        try
        {
            using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
                if (k != null) v = Convert.ToString(k.GetValue("DisplayVersion", "installed"));
        }
        catch { v = "unknown"; }
        pawn = v;
        return v;
    }

    static string Ms(DateTime t) { return ((long)(t - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds).ToString(CultureInfo.InvariantCulture); }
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

class PipeHost
{
    readonly Poller poller; readonly string name;
    volatile bool stopping;
    NamedPipeServerStream waiting;

    public PipeHost(Poller p, string n = "PCSensorHub") { poller = p; name = n; }

    public void Start() { new Thread(Accept) { IsBackground = true, Name = "pipe" }.Start(); }
    public void Stop() { stopping = true; NamedPipeServerStream w = waiting; if (w != null) try { w.Dispose(); } catch { } }

    static PipeSecurity Security()
    {
        PipeSecurity s = new PipeSecurity();
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier("S-1-5-80-1435438698-503679172-4044784843-1118876067-3681186388"), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));   // NT SERVICE\RevoScopeLink, the phone link (sc showsid)
        return s;
    }

    void Accept()
    {
        while (!stopping)
        {
            try
            {
                NamedPipeServerStream p = new NamedPipeServerStream(name, PipeDirection.InOut, 8,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 256, 262144, Security());
                waiting = p;
                p.WaitForConnection();
                waiting = null;
                ThreadPool.QueueUserWorkItem(delegate { Serve(p); });
            }
            catch { if (!stopping) Thread.Sleep(500); }
        }
    }

    void Serve(NamedPipeServerStream p)
    {
        try
        {
            byte[] data = Encoding.UTF8.GetBytes(poller.Json + "\n");
            IAsyncResult w = p.BeginWrite(data, 0, data.Length, null, null);
            if (w.AsyncWaitHandle.WaitOne(3000))
            {
                p.EndWrite(w);
                byte[] ask = new byte[256];   // optional: the update rate the client wants in ms, the id of a game to measure, and 1 to see which program runs on which core. Or the word phone, while the phone app is on screen. Then the client hangs up.
                IAsyncResult q = p.BeginRead(ask, 0, ask.Length, null, null);
                if (q.AsyncWaitHandle.WaitOne(3000)) { int n = p.EndRead(q), ms; string[] w2 = Encoding.ASCII.GetString(ask, 0, Math.Max(0, n)).Trim().Split(' '); int id;
                    if (poller.Frames.Look == null) poller.Frames.Look = poller.Cores.Look; if ((w2[0] == "off" || w2[0] == "on") && w2.Length == 2) poller.Turn(w2[1], w2[0] == "on"); else if (w2[0] == "phone") poller.Phone(); else if (int.TryParse(w2[0], out ms)) poller.Request(ms); if (w2.Length > 1 && int.TryParse(w2[1], out id) && id > 0) { poller.Frames.Want(id); poller.Rules.Playing(id); } else id = 0; if (w2.Length > 2 && w2[2] == "1") poller.Cores.Want(id); }
            }
        }
        catch { }
        finally { try { p.Dispose(); } catch { } }
    }
}

class Service : ServiceBase
{
    Poller poller; PipeHost pipe;
    public Service() { ServiceName = "PCSensorHub"; CanShutdown = true; }
    protected override void OnStart(string[] args)
    {
        poller = new Poller(); pipe = new PipeHost(poller);
        poller.Start(); pipe.Start(); poller.Rules.Start();
    }
    protected override void OnStop() { poller.Rules.Stop(); pipe.Stop(); poller.Stop(); }
    protected override void OnShutdown() { OnStop(); }
}

static class Program
{
    static void Main(string[] args)
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object o, ResolveEventArgs e)
        {
            string f = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(f) ? Assembly.LoadFrom(f) : null;
        };
        Go(args);
    }

    static void Go(string[] args)
    {
        if (args.Length == 2 && args[0] == "--once")   // test mode: poll for 8 s, write one snapshot
        {
            Poller p = new Poller(); p.Start(); Thread.Sleep(8000);
            File.WriteAllText(args[1], p.Json, new UTF8Encoding(false)); p.Stop();
            return;
        }
        if (args.Length == 3 && args[0] == "--serve")   // test mode: a second copy under another name, for some seconds
        {
            Poller p = new Poller(); PipeHost h = new PipeHost(p, args[1]); p.Start(); h.Start(); Thread.Sleep(int.Parse(args[2]) * 1000); h.Stop(); p.Stop(); return;
        }
        ServiceBase.Run(new Service());
    }
}
