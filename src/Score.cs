// PC Sensor Hub - performance score. Windows' own tool (WinSAT) no longer gives usable results on current PCs, so these are the app's own tests.
// Every part is scored against a fixed yardstick, where 1000 means "as fast as the yardstick" and twice as fast means 2000.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using DC = System.Drawing.Color;

class ScorePart { public string Name, Raw = "", About; public double Points = double.NaN; }
class ScoreResult
{
    public DateTime When; public List<ScorePart> Parts = new List<ScorePart>();
    public double Total { get { double[] p = Parts.Select(x => x.Points).Where(x => !double.IsNaN(x) && x > 0).ToArray(); return p.Length < 5 ? double.NaN : Math.Exp(p.Average(x => Math.Log(x))); } }
    static string File { get { return Path.Combine(Path.GetDirectoryName(Session.Folder), "Scores.csv"); } }
    static string N(double d) { return double.IsNaN(d) ? "" : d.ToString("0", CultureInfo.InvariantCulture); }
    public void Save() { Directory.CreateDirectory(Path.GetDirectoryName(File)); System.IO.File.AppendAllText(File, (System.IO.File.Exists(File) ? "" : "Time,Total," + string.Join(",", Parts.Select(p => p.Name.Replace(",", ""))) + "\r\n") + When.ToString("yyyy-MM-dd HH:mm:ss") + "," + N(Total) + "," + string.Join(",", Parts.Select(p => N(p.Points))) + "\r\n"); }
    public static List<KeyValuePair<DateTime, double[]>> Load()
    {
        List<KeyValuePair<DateTime, double[]>> r = new List<KeyValuePair<DateTime, double[]>>();
        try { if (System.IO.File.Exists(File)) foreach (string l in System.IO.File.ReadAllLines(File).Skip(1)) { string[] c = l.Split(','); DateTime t; if (c.Length < 7 || !DateTime.TryParse(c[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue; r.Add(new KeyValuePair<DateTime, double[]>(t, c.Skip(1).Select(x => { double v; return double.TryParse(x, NumberStyles.Any, CultureInfo.InvariantCulture, out v) ? v : double.NaN; }).ToArray())); } } catch (IOException) { }
        return r;
    }
    public string Text(string pc) { StringBuilder b = new StringBuilder("PC Sensor Hub score: " + N(Total) + "\r\n" + pc + "\r\n\r\n"); foreach (ScorePart p in Parts) b.AppendLine(p.Name.PadRight(24) + (double.IsNaN(p.Points) ? "-" : N(p.Points)).PadLeft(6) + "   " + p.Raw); return b.ToString(); }
}

class Bench
{
    // yardsticks: 1000 points each
    const double One = 100, All = 1250, MemGB = 60, MemNs = 90, ReadMB = 3500, WriteMB = 2500, SmallIO = 12000, Flops = 10, VramGB = 250;
    public volatile bool Running; public volatile string Phase = "", Error = ""; public ScoreResult Result; volatile bool stop; ScoreResult now;
    public ScoreResult Current { get { return Running ? now : Result; } }
    public void Stop() { stop = true; }

    public void Start(Action<ScoreResult> done)
    {
        if (Running) return; stop = false; Error = ""; now = new ScoreResult { When = DateTime.Now }; Running = true;
        now.Parts = new List<ScorePart> { new ScorePart { Name = "Processor, one thread", About = "Matters most for games and everyday snappiness" }, new ScorePart { Name = "Processor, all threads", About = "Rendering, video, compiling" }, new ScorePart { Name = "Memory", About = "How fast RAM feeds the processor" }, new ScorePart { Name = "Drive", About = "The drive Windows is on: loading and copying" }, new ScorePart { Name = "Graphics", About = "Raw compute and video memory speed" } };
        new Thread(delegate()
        {
            Step("Processor, one thread", 0, p => { double s = Cpu(1, 3); p.Raw = s.ToString("0") + " work units a second"; return s / One; });
            Step("Processor, all threads", 1, p => { double s = Cpu(Environment.ProcessorCount, 4); p.Raw = s.ToString("#,0") + " work units a second on " + Environment.ProcessorCount + " threads"; return s / All; });
            Step("Memory", 2, p => { double g = Copy(), n = Latency(); p.Raw = g.ToString("0") + " GB/s, " + n.ToString("0") + " ns delay"; return Math.Pow(g / MemGB, 0.6) * Math.Pow(MemNs / n, 0.4); });
            Step("Drive", 3, p => { double r, w, i; Drive.Run(out r, out w, out i); p.Raw = "Reads " + r.ToString("#,0") + " MB/s, writes " + w.ToString("#,0") + " MB/s, " + i.ToString("#,0") + " small reads a second"; return Math.Pow(r / ReadMB, 0.35) * Math.Pow(w / WriteMB, 0.2) * Math.Pow(i / SmallIO, 0.45); });
            Step("Graphics", 4, p => { double f, v; string n; Gpu.Run(out f, out v, out n); p.Raw = f.ToString("0.0") + " trillion operations a second, video memory " + v.ToString("#,0") + " GB/s"; return Math.Pow(f / Flops, 0.7) * Math.Pow(v / VramGB, 0.3); });
            ScoreResult r2 = stop ? null : now; if (stop) Error = "Stopped."; else Result = now; Phase = ""; Running = false; done(r2);
        }) { IsBackground = true }.Start();
    }
    void Step(string name, int i, Func<ScorePart, double> f)
    {
        if (stop) return; Phase = "Testing " + name.ToLowerInvariant(); Thread.Sleep(500);
        try { now.Parts[i].Points = 1000 * f(now.Parts[i]); } catch (Exception e) { now.Parts[i].Raw = "Couldn't be tested: " + e.Message; } GC.Collect();
    }

    // a mix of whole-number, decimal, branching and small-table work that stays in the processor's own cache
    static double Work(int[] t, ref uint seed)
    {
        uint x = seed; double a = 1.1, b = 0.3; int mask = t.Length - 1;
        for (int i = 0; i < 100000; i++)
        {
            x ^= x << 13; x ^= x >> 17; x ^= x << 5; int k = (int)(x & (uint)mask); t[k] += i; int v = t[(k * 31 + i) & mask];
            if ((v & 3) == 0) a = Math.Sqrt(a * a + 0.5) * 0.9; else b = b * 0.999 + a / (1.5 + b); if (((x >> 7) & 1) == 0) t[(k + 1) & mask] ^= v; else a += b * 1e-3;
        }
        seed = x; return a + b;
    }
    static double Cpu(int threads, double secs)
    {
        double[] rate = new double[threads]; double sink = 0; Thread[] t = new Thread[threads]; ManualResetEvent go = new ManualResetEvent(false); object gate = new object();
        for (int i = 0; i < threads; i++)
        {
            int n = i; t[i] = new Thread(delegate()
            {
                int[] tab = new int[4096]; uint seed = (uint)(n * 7919 + 12345); double s = 0; go.WaitOne(); Stopwatch w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < 0.5) s += Work(tab, ref seed);
                w.Restart(); int c = 0; while (w.Elapsed.TotalSeconds < secs) { s += Work(tab, ref seed); c++; } rate[n] = c / w.Elapsed.TotalSeconds; lock (gate) sink += s;
            }) { IsBackground = true }; t[i].Start();
        }
        go.Set(); foreach (Thread x in t) x.Join(); return sink == 0 ? 0 : rate.Sum() / 10;
    }

    [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr memcpy(IntPtr d, IntPtr s, IntPtr n);
    static double Copy()   // counts bytes read plus bytes written
    {
        int n = Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2)); const int size = 64 * 1048576; double[] rate = new double[n]; Thread[] t = new Thread[n]; Barrier b = new Barrier(n);
        for (int i = 0; i < n; i++) { int k = i; t[i] = new Thread(delegate() { IntPtr p = Marshal.AllocHGlobal(size * 2), q = new IntPtr(p.ToInt64() + size); byte[] fill = new byte[1048576]; new Random(k).NextBytes(fill); for (int j = 0; j < 128; j++) Marshal.Copy(fill, 0, new IntPtr(p.ToInt64() + j * 1048576L), fill.Length); b.SignalAndWait(); Stopwatch w = Stopwatch.StartNew(); long c = 0; while (w.Elapsed.TotalSeconds < 2) { memcpy(q, p, (IntPtr)size); c += size * 2L; } rate[k] = c / w.Elapsed.TotalSeconds / 1e9; Marshal.FreeHGlobal(p); }) { IsBackground = true }; t[i].Start(); }
        foreach (Thread x in t) x.Join(); return rate.Sum();
    }
    static double Latency()   // follows a random trail through 256 MB, one step at a time
    {
        const int n = 4 * 1048576, step = 16; int[] a = new int[n * step], order = new int[n]; Random r = new Random(5); for (int i = 0; i < n; i++) order[i] = i; for (int i = n - 1; i > 0; i--) { int j = r.Next(i), k = order[i]; order[i] = order[j]; order[j] = k; }
        for (int i = 0; i < n; i++) a[order[i] * step] = order[(i + 1) % n] * step; int at = 0; long c = 0; Stopwatch w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < 1.5) { for (int i = 0; i < 100000; i++) at = a[at]; c += 100000; } double ns = w.Elapsed.TotalMilliseconds * 1e6 / c; return at < 0 ? 0 : ns;
    }
}

// reads and writes a temporary 1 GB file past Windows' cache. Windows removes the file when the test ends, even after a crash.
static class Drive
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string n, uint access, uint share, IntPtr s, uint mode, uint flags, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(IntPtr h, IntPtr b, int n, out int got, IntPtr o);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(IntPtr h, IntPtr b, int n, out int got, IntPtr o);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetFilePointerEx(IntPtr h, long at, IntPtr now, int from);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetEndOfFile(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr a, IntPtr n, int type, int prot);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr a, IntPtr n, int type);
    const long Size = 1073741824; const int Block = 4 * 1048576, Lines = 4;
    static IntPtr Open(string f, uint access, uint mode, uint flags) { IntPtr h = CreateFile(f, access, 7, IntPtr.Zero, mode, flags | 0x20000000u, IntPtr.Zero); if (h == (IntPtr)(-1)) throw new Win32Exception(); return h; }
    static void Need(bool ok) { if (!ok) throw new Win32Exception(); }

    public static void Run(out double read, out double write, out double small)
    {
        string root = Path.GetPathRoot(Environment.SystemDirectory), dir = Path.GetTempPath(); if (!dir.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("the temporary folder isn't on the Windows drive.");
        if (new DriveInfo(root).AvailableFreeSpace < Size * 4) throw new IOException("the Windows drive needs at least 4 GB free."); string f = Path.Combine(dir, "pc-sensor-hub-" + Guid.NewGuid().ToString("N") + ".tmp");
        IntPtr keep = Open(f, 0xC0000000u, 1, 0x04000000u);
        try
        {
            Need(SetFilePointerEx(keep, Size, IntPtr.Zero, 0)); Need(SetEndOfFile(keep)); Pass(f, true); write = Pass(f, true); Pass(f, false); read = Math.Max(Pass(f, false), Pass(f, false));
            IntPtr h = Open(f, 0x80000000u, 3, 0x10000000u), b = VirtualAlloc(IntPtr.Zero, (IntPtr)4096, 0x3000, 4); int got; long c = 0; Random r = new Random(9); Stopwatch w = Stopwatch.StartNew();
            try { while (w.Elapsed.TotalSeconds < 2) { Need(SetFilePointerEx(h, (long)r.Next((int)(Size / 4096)) * 4096, IntPtr.Zero, 0)); Need(ReadFile(h, b, 4096, out got, IntPtr.Zero)); c++; } } finally { CloseHandle(h); VirtualFree(b, IntPtr.Zero, 0x8000); } small = c / w.Elapsed.TotalSeconds;
        }
        finally { CloseHandle(keep); }
    }
    static double Pass(string f, bool write)   // MB/s with four requests at a time
    {
        long next = 0; Exception bad = null; Thread[] t = new Thread[Lines]; Stopwatch w = Stopwatch.StartNew();
        for (int i = 0; i < Lines; i++)
        {
            int k = i; t[i] = new Thread(delegate()
            {
                IntPtr h = IntPtr.Zero, b = VirtualAlloc(IntPtr.Zero, (IntPtr)Block, 0x3000, 4);
                try { byte[] d = new byte[Block]; new Random(k).NextBytes(d); Marshal.Copy(d, 0, b, Block); h = Open(f, write ? 0xC0000000u : 0x80000000u, 3, 0); long at; int got; while ((at = Interlocked.Add(ref next, Block) - Block) < Size) { Need(SetFilePointerEx(h, at, IntPtr.Zero, 0)); Need(write ? WriteFile(h, b, Block, out got, IntPtr.Zero) : ReadFile(h, b, Block, out got, IntPtr.Zero)); } }
                catch (Exception e) { bad = e; } finally { if (h != IntPtr.Zero) CloseHandle(h); VirtualFree(b, IntPtr.Zero, 0x8000); }
            }) { IsBackground = true }; t[i].Start();
        }
        foreach (Thread x in t) x.Join(); if (bad != null) throw bad; return Size / 1e6 / w.Elapsed.TotalSeconds;
    }
}

// a small Direct3D 11 compute test on the graphics card with the most memory
static class Gpu
{
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid g, out IntPtr f);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, int flags, IntPtr levels, int n, int sdk, out IntPtr dev, out int level, out IntPtr ctx);
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)] static extern int D3DCompile(byte[] src, IntPtr n, string name, IntPtr def, IntPtr inc, string entry, string target, int f1, int f2, out IntPtr code, out IntPtr errors);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FEnum(IntPtr t, int i, out IntPtr a);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FDesc(IntPtr t, IntPtr d);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr FPtr(IntPtr t);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FBuffer(IntPtr t, int[] desc, IntPtr data, out IntPtr b);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FView(IntPtr t, IntPtr res, IntPtr desc, out IntPtr v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FShader(IntPtr t, IntPtr code, IntPtr n, IntPtr link, out IntPtr s);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FQuery(IntPtr t, int[] desc, out IntPtr q);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void FEnd(IntPtr t, IntPtr q);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FData(IntPtr t, IntPtr q, out int v, int n, int flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void FDispatch(IntPtr t, int x, int y, int z);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void FSet(IntPtr t, int at, int n, IntPtr[] v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void FSetU(IntPtr t, int at, int n, IntPtr[] v, IntPtr counts);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void FUse(IntPtr t, IntPtr s, IntPtr c, int n);
    static T M<T>(IntPtr o, int i) where T : class { return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), i * IntPtr.Size), typeof(T)) as T; }
    static void Ok(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    const int Iter = 1024, Groups = 4096, Big = 256 * 1048576;
    const string Code = @"
RWStructuredBuffer<float4> o : register(u0); StructuredBuffer<float4> big : register(t0);
[numthreads(64,1,1)] void math(uint3 i : SV_DispatchThreadID) {
  float4 s = float4(0.1,0.2,0.3,0.4) + i.x * 1e-6, p = 0.5 + s * 0.1, q = 0.25 - s * 0.1, a=s, b=s+1, c=s+2, d=s+3, e=s+4, f=s+5, g=s+6, h=s+7;
  [loop] for (uint n = 0; n < 1024; n++) { a=mad(a,p,q); b=mad(b,p,q); c=mad(c,p,q); d=mad(d,p,q); e=mad(e,p,q); f=mad(f,p,q); g=mad(g,p,q); h=mad(h,p,q); }
  o[i.x] = a+b+c+d+e+f+g+h; }
[numthreads(64,1,1)] void fill(uint3 i : SV_DispatchThreadID) { [loop] for (uint n = 0; n < 64; n++) { uint k = i.x * 64 + n; o[k] = frac(float4(k,k+1,k+2,k+3) * 0.6180339); } }
[numthreads(64,1,1)] void read(uint3 i : SV_DispatchThreadID) { float4 s = 0; [loop] for (uint n = 0; n < 64; n += 4) { uint k = i.x * 64 + n; s += big[k] + big[k+1] + big[k+2] + big[k+3]; } o[i.x] = s; }";

    public static void Run(out double tera, out double gbs, out string name)
    {
        List<IntPtr> all = new List<IntPtr>(); Action<IntPtr> own = x => { if (x != IntPtr.Zero) all.Add(x); };
        try
        {
            Guid id = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); IntPtr fac, best = IntPtr.Zero; Ok(CreateDXGIFactory1(ref id, out fac)); own(fac); long most = -1; name = "";
            for (int i = 0; ; i++)
            {
                IntPtr a; if (M<FEnum>(fac, 12)(fac, i, out a) < 0) break; own(a); IntPtr d = Marshal.AllocHGlobal(512);
                try { Ok(M<FDesc>(a, 8)(a, d)); long mem = Marshal.ReadInt64(d, 272); if (Marshal.ReadInt32(d, 256) != 0x1414 && mem > most) { most = mem; best = a; name = Marshal.PtrToStringUni(d); } } finally { Marshal.FreeHGlobal(d); }
            }
            if (best == IntPtr.Zero) throw new Exception("no graphics card found."); IntPtr dev, ctx; int level; Ok(D3D11CreateDevice(best, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, out dev, out level, out ctx)); own(dev); own(ctx); if (level < 0xB000) throw new Exception("this graphics card is too old for the test.");
            Func<string, IntPtr> make = n =>
            {
                byte[] src = Encoding.ASCII.GetBytes(Code); IntPtr code, err, sh; int hr = D3DCompile(src, (IntPtr)src.Length, null, IntPtr.Zero, IntPtr.Zero, n, "cs_5_0", 0x8000, 0, out code, out err); own(code); own(err);
                if (hr < 0) throw new Exception(err == IntPtr.Zero ? "shader error" : Marshal.PtrToStringAnsi(M<FPtr>(err, 3)(err))); Ok(M<FShader>(dev, 18)(dev, M<FPtr>(code, 3)(code), M<FPtr>(code, 4)(code), IntPtr.Zero, out sh)); own(sh); return sh;
            };
            Func<int, IntPtr> buffer = n => { IntPtr b; Ok(M<FBuffer>(dev, 3)(dev, new[] { n, 0, 0x88, 0, 0x40, 16 }, IntPtr.Zero, out b)); own(b); return b; };
            IntPtr math = make("math"), fill = make("fill"), read = make("read"), outB = buffer(Groups * 64 * 16), bigB = buffer(Big), uOut, uBig, sBig, query;
            Ok(M<FView>(dev, 8)(dev, outB, IntPtr.Zero, out uOut)); own(uOut); Ok(M<FView>(dev, 8)(dev, bigB, IntPtr.Zero, out uBig)); own(uBig); Ok(M<FView>(dev, 7)(dev, bigB, IntPtr.Zero, out sBig)); own(sBig); Ok(M<FQuery>(dev, 24)(dev, new[] { 0, 0 }, out query)); own(query);
            FSetU setU = M<FSetU>(ctx, 68); FSet setR = M<FSet>(ctx, 67); FUse use = M<FUse>(ctx, 69); FDispatch go = M<FDispatch>(ctx, 41); FEnd end = M<FEnd>(ctx, 28); FData data = M<FData>(ctx, 29);
            Action<int> run = n => { for (int i = 0; i < n; i++) go(ctx, Groups, 1, 1); end(ctx, query); int v, hr; while ((hr = data(ctx, query, out v, 4, 0)) == 1) Thread.Sleep(0); Ok(hr); };
            Func<double> speed = () =>   // runs a second, in batches of about 30 ms
            {
                int n = 1; Stopwatch w = Stopwatch.StartNew(); run(1); while (w.Elapsed.TotalSeconds < 1) { double t = w.Elapsed.TotalMilliseconds; run(n); t = w.Elapsed.TotalMilliseconds - t; if (t < 15 && n < 512) n *= 2; }
                w.Restart(); long c = 0; while (w.Elapsed.TotalSeconds < 2) { run(n); c += n; } return c / w.Elapsed.TotalSeconds;
            };
            setU(ctx, 0, 1, new[] { uOut }, IntPtr.Zero); use(ctx, math, IntPtr.Zero, 0); tera = speed() * Groups * 64.0 * Iter * 64 / 1e12;
            setU(ctx, 0, 1, new[] { uBig }, IntPtr.Zero); use(ctx, fill, IntPtr.Zero, 0); run(1); setU(ctx, 0, 1, new[] { uOut }, IntPtr.Zero); setR(ctx, 0, 1, new[] { sBig }); use(ctx, read, IntPtr.Zero, 0); gbs = speed() * Big / 1e9;
        }
        finally { all.Reverse(); foreach (IntPtr p in all) Marshal.Release(p); }
    }
}

// Windows' own scores, read from the files its test (WinSAT) leaves behind. Each part is run by itself, because the full run stops when one part fails.
class Wei
{
    public double Cpu = double.NaN, Memory = double.NaN, Graphics = double.NaN, Gaming = double.NaN, Disk = double.NaN; public bool Fixed; public DateTime When;
    public double[] All { get { return new[] { Cpu, Memory, Graphics, Gaming, Disk }; } }
    public double Lowest { get { return new[] { Cpu, Memory, Graphics, Fixed ? double.NaN : Gaming, Disk }.Where(v => !double.IsNaN(v)).DefaultIfEmpty(double.NaN).Min(); } }
    static void Take(System.Xml.XmlNode s, string name, ref double v) { System.Xml.XmlNode n = s.SelectSingleNode(name); double d; if (double.IsNaN(v) && n != null && double.TryParse(n.InnerText, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0) v = d; }
    public static Wei Load()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Performance", "WinSAT", "DataStore"); Wei w = new Wei();
        try
        {
            if (!Directory.Exists(dir)) return null; foreach (FileInfo f in new DirectoryInfo(dir).GetFiles("*.xml").OrderByDescending(x => x.LastWriteTime).Take(30))
            {
                System.Xml.XmlDocument d = new System.Xml.XmlDocument { XmlResolver = null }; try { d.Load(f.FullName); } catch (System.Xml.XmlException) { continue; } System.Xml.XmlNode s = d.SelectSingleNode("//WinSPR"); if (s == null) continue;
                if (double.IsNaN(w.Gaming)) w.Fixed = s.OuterXml.Contains("NoD3DTestRun"); Take(s, "CpuScore", ref w.Cpu); Take(s, "MemoryScore", ref w.Memory); Take(s, "GraphicsScore", ref w.Graphics); Take(s, "GamingScore", ref w.Gaming); Take(s, "DiskScore", ref w.Disk); if (f.LastWriteTime > w.When) w.When = f.LastWriteTime;
            }
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { } return w.All.All(double.IsNaN) ? null : w;
    }
}

class ScoreView : Plots
{
    public Bench B; public List<KeyValuePair<DateTime, double[]>> Past = new List<KeyValuePair<DateTime, double[]>>(); public string Note = "", Pc = "", WeiNote = ""; public Wei Win;
    static readonly DC[] Tints = { DC.FromArgb(86, 196, 200), DC.FromArgb(112, 164, 255), DC.FromArgb(150, 210, 120), DC.FromArgb(240, 180, 120), DC.FromArgb(178, 144, 246) };

    void Index(DrawingContext d, Rect r)
    {
        double low = Win == null ? double.NaN : Win.Lowest; double t = Write(d, "Windows Experience Index", r.X, r.Y, 200, 13.5, Text, true); if (!double.IsNaN(low)) t += Write(d, low.ToString("0.0"), r.X + t + 12, r.Y - 2, 60, 16, Fill(Skin.Accent, 255), true) + 12;
        Write(d, WeiNote.Length > 0 ? WeiNote : Win == null ? "Windows' own score, 1.0 to 9.9. Press Run Windows' test above." : "the lowest part counts. Tested " + Win.When.ToString("d MMM, h:mm tt"), r.X + t + 14, r.Y + 2, r.Width - t - 14, 12, WeiNote.Length > 0 ? Fill(Skin.Warm, 255) : Muted);
        string[] n = { "Processor", "Memory", "Graphics", "Gaming graphics", "Primary hard disk" }; double w = (r.Width - 32) / 5; double[] v = Win == null ? Enumerable.Repeat(double.NaN, 5).ToArray() : Win.All;
        for (int i = 0; i < 5; i++)
        {
            Rect b = new Rect(r.X + i * (w + 8), r.Y + 26, w, 66); d.DrawRoundedRectangle(Panel, null, b, 6, 6); bool on = !double.IsNaN(v[i]), fake = i == 3 && on && Win.Fixed; Write(d, n[i], b.X + 12, b.Y + 7, w - 20, 12, Muted); Write(d, on ? v[i].ToString("0.0") : "-", b.X + 12, b.Y + 22, 60, 19, fake || !on ? Muted : Text, true);
            Write(d, fake ? "Fixed by Windows, not tested" : on ? v[i] >= 8 ? "High" : v[i] >= 6 ? "Good" : v[i] >= 4 ? "Moderate" : "Basic" : Win == null ? "Not tested" : i == 1 ? "Windows' test fails here" : "Not tested", b.X + 12, b.Y + 47, w - 18, 11, Muted);
        }
    }

    protected override void Draw(Size s)
    {
        double m = 12, w = s.Width - 2 * m; if (w < 300) return; ScoreResult r = B.Current; bool run = B.Running;
        using (DrawingContext d = Layer())
        {
            d.DrawRectangle(Back, null, new Rect(s)); double total = r == null || run ? double.NaN : r.Total;
            Write(d, double.IsNaN(total) ? run ? "..." : "-" : total.ToString("#,0"), m, 2, 170, 40, Fill(Skin.Accent, 255), true); Write(d, "Performance score", m + 180, 8, w - 180, 16, Text, true);
            string say = run ? B.Phase + "..." : Note.Length > 0 ? Note : B.Error.Length > 0 ? B.Error : r == null ? "Press Run the test above. It takes about 30 seconds and the fans will speed up." : "Tested " + r.When.ToString("d MMM, h:mm tt") + ".  " + Pc;
            Write(d, say, m + 180, 32, w - 180, 12.5, run ? Fill(Skin.Accent, 255) : Note.Length > 0 || B.Error.Length > 0 ? Fill(Skin.Warm, 255) : Muted);
            double y = 68, foot = 24 + 106 + (Past.Count > 0 && s.Height > 560 ? 84 : 0), h = Math.Floor(Math.Min(78, (s.Height - y - foot - 8) / 5)); if (h < 34) return; double most = Math.Max(2000, r == null ? 0 : r.Parts.Select(p => double.IsNaN(p.Points) ? 0 : p.Points).Max()); string[] names = { "Processor, one thread", "Processor, all threads", "Memory", "Drive", "Graphics" };
            for (int i = 0; i < 5; i++, y += h)   // our own five parts
            {
                ScorePart p = r == null ? null : r.Parts[i]; Rect b = new Rect(m, y, w, h - 7); d.DrawRoundedRectangle(Panel, null, b, 6, 6); double bx = m + 200, bw = w - 200 - 110, mid = y + (h - 7) / 2; Write(d, names[i], m + 16, mid - 10, 180, 13.5, Text, true);
                bool on = p != null && !double.IsNaN(p.Points); d.DrawRoundedRectangle(Fill(Skin.Line, 255), null, new Rect(bx, mid - 14, bw, 9), 4, 4); if (on) d.DrawRoundedRectangle(Fill(Tints[i], 255), null, new Rect(bx, mid - 14, Math.Max(9, bw * p.Points / most), 9), 4, 4);
                double mark = bx + bw * 1000 / most; d.DrawRectangle(Fill(Skin.Text, 170), null, new Rect(mark, mid - 18, 2, 17)); Write(d, p == null || p.Raw.Length == 0 ? run && B.Phase == "Testing " + names[i].ToLowerInvariant() ? "Testing..." : p == null ? "" : p.About : p.Raw, bx, mid + 2, bw, 12, Muted);
                Write(d, on ? p.Points.ToString("#,0") : "-", m + w - 106, mid - 14, 90, 20, on ? Text : Muted, true, true);
            }
            Write(d, "The white line marks 1,000, this app's own fixed yardstick. Twice as fast scores 2,000. Compare only with other PCs running this app.", m, y + 1, w, 11.5, Muted); y += 26; Index(d, new Rect(m, y, w, 96)); y += 106; if (Past.Count == 0 || s.Height - y < 40) return;
            Write(d, "Earlier results", m, y, 200, 12, Muted); y += 20; int n = Math.Min(Past.Count, (int)((s.Height - y - 4) / 20));
            for (int i = 0; i < n; i++, y += 20) { KeyValuePair<DateTime, double[]> q = Past[Past.Count - 1 - i]; Write(d, q.Key.ToString("d MMM yyyy, h:mm tt"), m, y, 160, 12.5, Muted); Write(d, q.Value[0].ToString("#,0"), m + 170, y, 60, 12.5, Text, true); Write(d, "one thread " + q.Value[1].ToString("#,0") + "    all threads " + q.Value[2].ToString("#,0") + "    memory " + q.Value[3].ToString("#,0") + "    drive " + q.Value[4].ToString("#,0") + "    graphics " + q.Value[5].ToString("#,0"), m + 236, y, w - 236, 12.5, Muted); }
        }
    }
}
