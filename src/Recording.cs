// RevoScope - every frame of a game session, captures cut from it, and the graph they are picked from.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DC = System.Drawing.Color;

class Recording
{
    public static readonly string[] Sensors = { "CPU temp", "CPU power", "CPU usage", "GPU temp", "GPU hot spot", "GPU memory temp", "GPU power", "GPU usage", "GPU core clock", "VRAM used", "RAM used", "CPU clock" };   // new ones go at the end, because saved files go by position
    static readonly string[] Kinds = { "Temperature", "Power", "Load", "Temperature", "Temperature", "Temperature", "Power", "Load", "Clock", "SmallData", "Load", "Clock" }, Units = { "C", "W", "%", "C", "C", "C", "W", "%", "MHz", "MB", "%", "MHz" }; static readonly int[] Order = { 0, 1, 2, 11, 3, 4, 5, 6, 7, 8, 9, 10 };   // as shown in reports
    // the fastest core at every reading. Never above base speed during a whole capture or session means boost is off
    static readonly double Base = BaseClock(); static double BaseClock() { try { using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) return Convert.ToDouble(k.GetValue("~MHz")); } catch (Exception) { return 0; } }
    public static string BoostNote(double highest, double use, int looks) { return Boost(highest, use, looks, Base); }
    static string Boost(double highest, double use, int looks, double start) { return looks < 30 || double.IsNaN(use) || use < 5 || !(highest > 0) || start <= 0 || highest > start * 1.05 ? null : "The CPU never went above its base speed of " + (start / 1000).ToString("0.0#") + " GHz. Boost may be off in the BIOS (Turbo Boost or Core Performance Boost), or the power plan may hold it back."; }
    public class Sample { public double T; public float[] V; }
    public string Name = ""; public DateTime Start = DateTime.Now; public long Lost;
    public readonly List<double> T = new List<double>(); public readonly List<float> Ms = new List<float>(), Input = new List<float>(), Lag = new List<float>(), Gpu = new List<float>(), Cpu = new List<float>();   // T: milliseconds since the first frame
    public readonly List<Sample> Samples = new List<Sample>(); public readonly List<double[]> Marks = new List<double[]>();   // Marks: start and end of every capture
    long next = -1, seen; double shift; DateTime at = DateTime.UtcNow; const int Most = 5000000;   // about 6 hours at 240 frames a second

    public int Count { get { return T.Count; } }
    public double Length { get { return T.Count == 0 ? 0 : T[T.Count - 1]; } }
    public double Now { get { return T.Count == 0 ? double.NaN : Length + Math.Min(3000, (DateTime.UtcNow - at).TotalMilliseconds); } }

    // 14 bytes a frame: time in 0.1 ms, then frame time, input, lag, GPU and CPU time in 0.01 ms. 65535 = not measured.
    public void Take(long first, byte[] b)
    {
        int n = b.Length / 14; if (n == 0) return; if (next >= 0 && first + n < next) next = -1;   // the measurement was restarted
        bool any = false;
        for (int i = 0; i < n; i++)
        {
            long id = first + i; if (next >= 0 && id < next) continue; if (next >= 0 && id > next) Lost += id - next; float ms = Get(b, i * 14 + 4); double t = BitConverter.ToUInt32(b, i * 14) / 10.0;
            if (T.Count == 0) { shift = -t; Start = DateTime.Now; } else if (next < 0 || t + shift <= Length) shift = Length + ms - t; next = id + 1; if (T.Count >= Most) continue;
            T.Add(t + shift); Ms.Add(ms); Input.Add(Get(b, i * 14 + 6)); Lag.Add(Get(b, i * 14 + 8)); Gpu.Add(Get(b, i * 14 + 10)); Cpu.Add(Get(b, i * 14 + 12)); any = true;
        }
        if (any) at = DateTime.UtcNow;
    }
    static float Get(byte[] b, int i) { ushort v = BitConverter.ToUInt16(b, i); return v == 65535 ? float.NaN : v / 100f; }
    public void Sense(long id, params double?[] v) { if (T.Count == 0 || id == seen) return; seen = id; Samples.Add(new Sample { T = Length, V = v.Select(x => x.HasValue ? (float)x.Value : float.NaN).ToArray() }); }

    // ---- frames that took far too long, with what the service saw. Each one comes several times
    public readonly List<Hitch> Hitches = new List<Hitch>(); public double Video; readonly HashSet<long> had = new HashSet<long>();   // Video: MB of video memory in total
    public void Hit(List<IDictionary<string, object>> l, bool away)
    {
        foreach (IDictionary<string, object> x in l) { long at = Convert.ToInt64(x["at"]), back = next - Convert.ToInt64(x["n"]); if (next < 0 || back < 1 || back > T.Count || !had.Add(at)) continue; if (Hitches.Count < 2000) Hitches.Add(new Hitch(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(x), T[(int)(T.Count - back)], away)); }
    }
    double Typical(int i) { float[] v = Column(i).OrderBy(x => x).ToArray(); return v.Length < 20 ? double.NaN : v[v.Length / 2]; }
    public string Around(double t, bool gpu)   // readings come about once a second, so this only adds to a cause
    {
        Sample s = Samples.OrderBy(x => Math.Abs(x.T - t)).FirstOrDefault(); if (s == null || Math.Abs(s.T - t) > 3000) return ""; Func<int, double> v = i => i < s.V.Length ? s.V[i] : double.NaN; string b = "";
        if (gpu && Video > 0 && v(9) > Video * 0.95) b += " Video memory was " + (100 * v(9) / Video).ToString("0") + "% full."; if (gpu && v(8) < Typical(8) * 0.7) b += " Its clock was down to " + v(8).ToString("0") + " MHz."; if (!gpu && v(11) < Typical(11) * 0.75) b += " The CPU clock was down to " + v(11).ToString("0") + " MHz."; if (v(0) >= 94) b += " The CPU was at " + v(0).ToString("0") + " \u00B0C."; if (gpu && v(4) >= 105) b += " The GPU hot spot was at " + v(4).ToString("0") + " \u00B0C."; return b;
    }

    public int Find(double t) { int i = T.BinarySearch(t); return i < 0 ? ~i : i; }
    public Recording Slice(double a, double b)
    {
        int i = Find(a), n = Math.Max(0, Math.Min(T.Count, Find(b)) - i); Recording r = new Recording { Name = Name, Start = Start.AddMilliseconds(a) }; if (n == 0) return r; double zero = T[i];
        r.T.AddRange(T.GetRange(i, n).Select(x => x - zero)); r.Ms.AddRange(Ms.GetRange(i, n)); r.Input.AddRange(Input.GetRange(i, n)); r.Lag.AddRange(Lag.GetRange(i, n)); r.Gpu.AddRange(Gpu.GetRange(i, n)); r.Cpu.AddRange(Cpu.GetRange(i, n));
        r.Samples.AddRange(Samples.Where(s => s.T >= a && s.T <= b).Select(s => new Sample { T = Math.Max(0, s.T - zero), V = s.V })); r.Video = Video; r.Hitches.AddRange(Hitches.Where(h => h.T >= a && h.T <= b).Select(h => new Hitch(h.Raw, Math.Max(0, h.T - zero), h.Away))); return r;
    }

    // ---- figures
    public class Figures { public int Frames, Stutters; public double Fps, Low1, Low01, Ms, Longest, Input, Lag, GpuBound; }
    public Figures Work(double a, double b)
    {
        int i = Find(a), e = Math.Min(T.Count, Find(b + 0.001)), n = e - i; if (n < 1) return null; Figures f = new Figures { Frames = n }; double sum = 0, avg = 0, ins = 0, lags = 0; int inn = 0, lagn = 0, bound = 0, known = 0; float[] s = new float[n];
        for (int k = i; k < e; k++)
        {
            float ms = Ms[k]; s[k - i] = ms; sum += ms; if (avg > 0 && ms > 25 && ms > avg * 2.5) f.Stutters++; avg = avg == 0 ? ms : avg * 0.98 + Math.Min(ms, 100) * 0.02;
            if (!float.IsNaN(Input[k])) { ins += Input[k]; inn++; } if (!float.IsNaN(Lag[k])) { lags += Lag[k]; lagn++; } if (!float.IsNaN(Gpu[k])) { known++; if (Gpu[k] > ms * 0.88) bound++; }
        }
        Array.Sort(s); f.Fps = 1000 * n / sum; f.Ms = sum / n; f.Longest = s[n - 1]; f.Low1 = n < 200 ? double.NaN : 1000 / s[(int)(n * 0.99)]; f.Low01 = n < 2000 ? double.NaN : 1000 / s[(int)(n * 0.999)];
        f.Input = inn == 0 ? double.NaN : ins / inn; f.Lag = lagn == 0 ? double.NaN : lags / lagn; f.GpuBound = known == 0 ? double.NaN : 100.0 * bound / known; return f;
    }
    static string N(double v, string f, string unit = "") { return double.IsNaN(v) ? "-" : v.ToString(f) + unit; }
    static readonly string[] Titles = { "Average FPS", "1% low FPS", "0.1% low FPS", "Average frame time", "Longest frame", "Stutters", "Input to screen", "Frame start to screen", "Limited by the GPU" };
    static string[] Cells(Figures f) { return new[] { N(f.Fps, "0"), N(f.Low1, "0"), N(f.Low01, "0"), N(f.Ms, "0.0", " ms"), N(f.Longest, "0.0", " ms"), f.Stutters.ToString(), N(f.Input, "0.0", " ms"), N(f.Lag, "0.0", " ms"), N(f.GpuBound, "0", "% of frames") }; }
    public static string Span(double ms) { TimeSpan t = TimeSpan.FromMilliseconds(ms); return t.TotalHours >= 1 ? (int)t.TotalHours + ":" + t.ToString("mm\\:ss") : t.Minutes + ":" + t.Seconds.ToString("00"); }
    public double Mean(int i) { float[] v = Column(i).ToArray(); return v.Length == 0 ? double.NaN : v.Average(x => (double)x); }
    IEnumerable<float> Column(int i) { return Samples.Select(s => i < s.V.Length ? s.V[i] : float.NaN).Where(v => !float.IsNaN(v)); }

    public double Share = double.NaN; public List<string> Places = new List<string>(); public string Route = "", Held; public bool Overlay;   // how Windows put the frames on the screen, and whether the overlay was on that screen

    public static string PathNote(string path, bool overlay)
    {
        if (path == null || !path.StartsWith("Composed")) return null;
        return "The game was drawn through the Windows desktop (Composed), which can add response time." + (!overlay ? "" : " The overlay on the game screen can cause this. " + (System.Windows.Forms.Screen.AllScreens.Length > 1 ? "Overlay - Other Screen avoids it." : "Hiding the overlay while you play avoids it."));
    }

    public static List<string> Diagnose(double cpuTempMax, double gpuTempMax, double hotSpotMax, double gpuMemTempMax, double vramMax, double vramTotal, double ramMax, double stuttersPerMin, string displayPath, bool overlay)
    {
        List<string> w = new List<string>();
        if (!double.IsNaN(cpuTempMax) && cpuTempMax >= 95) w.Add("CPU hit " + cpuTempMax.ToString("0") + " \u00B0C \u2014 possible thermal throttling.");
        if (!double.IsNaN(gpuTempMax) && gpuTempMax >= 88) w.Add("GPU hit " + gpuTempMax.ToString("0") + " \u00B0C \u2014 possible thermal throttling.");
        if (!double.IsNaN(hotSpotMax) && hotSpotMax >= 105) w.Add("GPU hot spot hit " + hotSpotMax.ToString("0") + " \u00B0C \u2014 near thermal limit.");
        if (!double.IsNaN(gpuMemTempMax) && gpuMemTempMax >= 100) w.Add("GPU memory hit " + gpuMemTempMax.ToString("0") + " \u00B0C \u2014 high memory temperature.");
        if (vramTotal > 0 && !double.IsNaN(vramMax) && vramMax >= vramTotal * 0.92) w.Add("VRAM peaked at " + (vramMax * 100.0 / vramTotal).ToString("0") + "% \u2014 near capacity, which can cause texture-streaming stutters.");
        if (!double.IsNaN(ramMax) && ramMax >= 92) w.Add("RAM peaked at " + ramMax.ToString("0") + "% \u2014 memory pressure or paging stutters likely.");
        if (stuttersPerMin >= 4 && !string.IsNullOrEmpty(displayPath) && displayPath.StartsWith("Composed")) w.Add("Frequent stutters (" + stuttersPerMin.ToString("0.#") + "/min) while drawn through Windows desktop (Composed)" + (overlay ? " with the overlay on this screen." : "."));
        return w;
    }
    static double MaxOf(IEnumerable<float> col) { float[] v = col.ToArray(); return v.Length == 0 ? double.NaN : (double)v.Max(); }

    public string Text(string title)
    {
        StringBuilder b = new StringBuilder(); b.AppendLine(Name); b.AppendLine(title + ", " + Start.ToString("d MMM yyyy, h:mm:ss tt") + " (" + Span(Length) + ")"); b.AppendLine(); b.AppendLine("PERFORMANCE (this capture only)"); Figures f = Work(0, Length);
        if (f == null) b.AppendLine("  No frame data."); else { string[] c = Cells(f); for (int i = 0; i < c.Length; i++) b.AppendLine(("  " + Titles[i]).PadRight(28) + c[i]); if (Route.Length > 0) b.AppendLine("  Display path".PadRight(28) + Route); }
        bool anyHw = false; b.AppendLine(); b.AppendLine("HARDWARE".PadRight(28) + "Average".PadRight(16) + "Highest"); foreach (int i in Order) { float[] v = Column(i).ToArray(); if (v.Length > 0) { anyHw = true; b.AppendLine(("  " + Sensors[i]).PadRight(28) + Hub.Format(Kinds[i], v.Average(x => (double)x)).PadRight(16) + Hub.Format(Kinds[i], v.Max())); } }
        if (anyHw)
        {
            double mins = Math.Max(0.1, Length / 60000.0);
            List<string> diag = Diagnose(MaxOf(Column(0)), MaxOf(Column(3)), MaxOf(Column(4)), MaxOf(Column(5)), MaxOf(Column(9)), Video, MaxOf(Column(10)), f == null ? 0 : f.Stutters / mins, Route, Overlay);
            b.AppendLine(); b.AppendLine("DIAGNOSIS");
            if (diag.Count == 0) b.AppendLine("  No thermal throttling or memory pressure warnings detected.");
            else foreach (string x in diag) b.AppendLine("  - " + x);
        }
        string why = Hitch.Report(this, f == null ? -1 : f.Stutters); if (why.Length > 0) { b.AppendLine(); b.Append(why); }
        if (Places.Count > 0) { b.AppendLine(); b.AppendLine("WHERE THE GAME RAN"); foreach (string x in Places) b.AppendLine(x); }
        if (Lost > 0) { b.AppendLine(); b.AppendLine("  " + Lost + " frames weren't recorded because the PC was too busy."); } string note = PathNote(Route, Overlay); float[] clock = Column(11).ToArray(); string slow = clock.Length == 0 ? null : BoostNote(clock.Max(), Mean(2), clock.Length); if (note != null || Held != null || slow != null) { b.AppendLine(); b.AppendLine("NOTES"); if (note != null) b.AppendLine("  " + note); if (Held != null) b.AppendLine("  " + Held); if (slow != null) b.AppendLine("  " + slow); } return b.ToString();
    }

    public static string Compare(List<KeyValuePair<string, Recording>> all)
    {
        const int w = 20; StringBuilder b = new StringBuilder("COMPARISON\r\n\r\n"); b.AppendLine("".PadRight(26) + string.Concat(all.Select(r => (r.Key.Length > w - 2 ? r.Key.Substring(0, w - 2) : r.Key).PadRight(w)))); b.AppendLine("  Length".PadRight(26) + string.Concat(all.Select(r => Span(r.Value.Length).PadRight(w))));
        string[][] c = all.Select(r => Cells(r.Value.Work(0, r.Value.Length) ?? new Figures())).ToArray(); for (int i = 0; i < Titles.Length; i++) b.AppendLine(("  " + Titles[i]).PadRight(26) + string.Concat(c.Select(x => x[i].PadRight(w)))); b.AppendLine(); b.AppendLine("AVERAGE");
        foreach (int at in Order) { int i = at; b.AppendLine(("  " + Sensors[i]).PadRight(26) + string.Concat(all.Select(r => { float[] v = r.Value.Column(i).ToArray(); return (v.Length == 0 ? "-" : Hub.Format(Kinds[i], v.Average(x => (double)x))).PadRight(w); }))); } return b.ToString();
    }

    // ---- files. Captures are plain .csv for Excel. The whole session is a small compressed file only this app reads.
    static string C(double v, string f) { return double.IsNaN(v) ? "" : v.ToString(f, CultureInfo.InvariantCulture); }
    public void SaveCsv(string file)
    {
        using (StreamWriter w = new StreamWriter(file, false, new UTF8Encoding(true)))
        {
            w.WriteLine("Time (s),Frame time (ms),FPS,Input to screen (ms),Frame start to screen (ms),GPU busy (ms),CPU busy (ms)," + string.Join(",", Sensors.Select((s, i) => s + " (" + Units[i] + ")"))); int k = 0;
            for (int i = 0; i < T.Count; i++)   // hardware readings are filled in only on the rows where a new one came in
            {
                w.Write(C(T[i] / 1000, "0.0000")); w.Write(','); w.Write(C(Ms[i], "0.00")); w.Write(','); w.Write(Ms[i] > 0 ? C(1000 / Ms[i], "0.0") : ""); w.Write(','); w.Write(C(Input[i], "0.00")); w.Write(','); w.Write(C(Lag[i], "0.00")); w.Write(','); w.Write(C(Gpu[i], "0.00")); w.Write(','); w.Write(C(Cpu[i], "0.00"));
                Sample s = null; while (k < Samples.Count && Samples[k].T <= T[i] + 0.0001) s = Samples[k++]; for (int c = 0; c < Sensors.Length; c++) { w.Write(','); if (s != null && c < s.V.Length) w.Write(C(s.V[c], "0.#")); } w.WriteLine();
            }
        }
    }
    static float F(string s) { float v; return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : float.NaN; }
    public static Recording Load(string path)   // path without an extension, null when there is no frame data
    {
        try
        {
            if (File.Exists(path + ".frames"))
                using (BinaryReader r = new BinaryReader(new BufferedStream(new GZipStream(File.OpenRead(path + ".frames"), CompressionMode.Decompress), 1 << 16)))
                {
                    if (r.ReadString() != "PCSF1") return null; Recording q = new Recording { Name = r.ReadString(), Start = new DateTime(r.ReadInt64()), Lost = r.ReadInt64() }; int n = r.ReadInt32();
                    for (int i = 0; i < n; i++) { q.T.Add(r.ReadDouble()); q.Ms.Add(r.ReadSingle()); q.Input.Add(r.ReadSingle()); q.Lag.Add(r.ReadSingle()); q.Gpu.Add(r.ReadSingle()); q.Cpu.Add(r.ReadSingle()); }
                    n = r.ReadInt32(); for (int i = 0; i < n; i++) { Sample s = new Sample { T = r.ReadDouble(), V = new float[r.ReadInt32()] }; for (int k = 0; k < s.V.Length; k++) s.V[k] = r.ReadSingle(); q.Samples.Add(s); } n = r.ReadInt32(); for (int i = 0; i < n; i++) q.Marks.Add(new[] { r.ReadDouble(), r.ReadDouble() });
                    try { if (r.ReadString() == "HIT1") { q.Video = r.ReadDouble(); n = r.ReadInt32(); for (int i = 0; i < n; i++) { double t = r.ReadDouble(); bool away = r.ReadBoolean(); q.Hitches.Add(new Hitch(r.ReadString(), t, away)); } foreach (Hitch h in q.Hitches) h.Judge(q); } } catch (EndOfStreamException) { }   // sessions from before 1.33 end here
                    return q;
                }
            if (!File.Exists(path + ".csv")) return null; Recording c = new Recording { Name = Path.GetFileName(path) }; bool first = true;
            foreach (string l in File.ReadLines(path + ".csv"))
            {
                if (first) { first = false; continue; } string[] v = l.Split(','); if (v.Length < 7) continue; double t = F(v[0]) * 1000.0; if (double.IsNaN(t)) continue; c.T.Add(t); c.Ms.Add(F(v[1])); c.Input.Add(F(v[3])); c.Lag.Add(F(v[4])); c.Gpu.Add(F(v[5])); c.Cpu.Add(F(v[6]));
                if (v.Skip(7).Any(x => x.Length > 0)) c.Samples.Add(new Sample { T = t, V = v.Skip(7).Select(F).ToArray() });
            }
            return c.Count == 0 ? null : c;
        }
        catch (IOException) { return null; } catch (InvalidDataException) { return null; }
    }
    public void SaveFrames(string file)
    {
        using (BinaryWriter w = new BinaryWriter(new BufferedStream(new GZipStream(File.Create(file), CompressionLevel.Fastest), 1 << 16)))
        {
            w.Write("PCSF1"); w.Write(Name); w.Write(Start.Ticks); w.Write(Lost); w.Write(T.Count); for (int i = 0; i < T.Count; i++) { w.Write(T[i]); w.Write(Ms[i]); w.Write(Input[i]); w.Write(Lag[i]); w.Write(Gpu[i]); w.Write(Cpu[i]); }
            w.Write(Samples.Count); foreach (Sample s in Samples) { w.Write(s.T); w.Write(s.V.Length); foreach (float v in s.V) w.Write(v); } w.Write(Marks.Count); foreach (double[] m in Marks) { w.Write(m[0]); w.Write(m[1]); } w.Write("HIT1"); w.Write(Video); w.Write(Hitches.Count); foreach (Hitch h in Hitches) { w.Write(h.T); w.Write(h.Away); w.Write(h.Raw); }
        }
    }
}

static class Bin   // deleted reports go to the Recycle Bin
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Op { public IntPtr Window; public uint Func; public string From, To; public ushort Flags; public int Aborted; public IntPtr Maps; public string Title; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref Op o);
    public static bool Send(IEnumerable<string> files) { string[] f = files.Where(File.Exists).ToArray(); if (f.Length == 0) return true; Op o = new Op { Func = 3, From = string.Join("\0", f) + "\0\0", Flags = 0x40 | 0x10 | 0x4 | 0x400 }; return SHFileOperation(ref o) == 0 && o.Aborted == 0; }
}

// frame rate on top, frame times below, over the whole recording. Dragging across it picks a part.
class CaptureView : Plots
{
    public Recording R; public double A = double.NaN, B = double.NaN; public event Action Picked; double v0, v1, grab; bool drag; Rect top, low; DrawingVisual pick, tip;
    static readonly DC FpsTint = DC.FromArgb(111, 221, 225), MsTint = DC.FromArgb(178, 144, 246), MarkTint = DC.FromArgb(255, 180, 92);
    public bool Has { get { return R != null && !double.IsNaN(A) && B - A > 500; } }
    public bool Zoomed { get { return R != null && (v0 > 0 || v1 < R.Length); } }
    public void Show(Recording r) { R = r; A = B = double.NaN; v0 = 0; v1 = r == null ? 1 : Math.Max(1, r.Length); Update(); if (Picked != null) Picked(); }
    public void Zoom() { if (Zoomed) { v0 = 0; v1 = R.Length; } else if (Has) { v0 = A; v1 = B; } Update(); }
    double X(double t) { return top.X + (t - v0) / (v1 - v0) * top.Width; }
    double At(double x) { return Math.Max(v0, Math.Min(v1, v0 + (x - top.X) / top.Width * (v1 - v0))); }

    protected override void Draw(Size s)
    {
        using (DrawingContext d = Layer()) { d.DrawRectangle(Back, null, new Rect(s)); if (R == null || R.Count < 2) { Write(d, "No graph for this one. Reports from before version 1.11 only have the summary below.", 2, 8, s.Width - 4, 12.5, Muted); return; } }
        double h = s.Height - 62; top = new Rect(46, 22, Math.Max(40, s.Width - 58), Math.Max(20, h * 0.58)); low = new Rect(46, top.Bottom + 16, top.Width, Math.Max(16, h - top.Height));
        int i0 = R.Find(v0), i1 = Math.Min(R.Count, R.Find(v1 + 0.001)), wide = (int)top.Width; if (i1 - i0 < 2) return; int groups = (int)Math.Max(2, Math.Min(wide / 2, (v1 - v0) / 400));
        double[] sum = new double[groups]; int[] n = new int[groups]; float[] hi = new float[wide];
        for (int i = i0; i < i1; i++) { double f = (R.T[i] - v0) / (v1 - v0); int g = Math.Min(groups - 1, (int)(f * groups)), c = Math.Max(0, Math.Min(wide - 1, (int)(f * wide))); float ms = R.Ms[i]; sum[g] += ms; n[g]++; if (ms > hi[c]) hi[c] = ms; }
        List<Point> line = new List<Point>(); double best = 1; for (int g = 0; g < groups; g++) if (n[g] > 0 && sum[g] > 0) { double f = 1000 * n[g] / sum[g]; best = Math.Max(best, f); line.Add(new Point((g + 0.5) / groups, f)); } double[] usual = line.Select(p => p.Y).OrderBy(v => v).ToArray(); if (usual.Length > 0) best = Math.Min(best, usual[(int)(usual.Length * 0.97)] * 1.3); best = Net.Ceil(best * 1.08);   // a loading screen at 1000 FPS would flatten everything else
        float[] sorted = hi.Where(v => v > 0).OrderBy(v => v).ToArray(); double cap = Net.Ceil(Math.Max(20, Math.Min(sorted[sorted.Length - 1] * 1.05, sorted[(int)(sorted.Length * 0.98)] * 3))), mid = sorted[sorted.Length / 2];
        Frame(top, 2, true); Frame(low, 2, true);
        using (DrawingContext d = Layer())
        {
            foreach (double[] m in R.Marks) { double a = Math.Max(top.X, X(m[0])), b = Math.Min(top.Right, X(m[1])); if (b > a) { d.DrawRectangle(Fill(MarkTint, 34), null, new Rect(a, top.Y, b - a, low.Bottom - top.Y)); Write(d, "captured", a + 5, top.Y + 3, b - a - 6, 10.5, Fill(MarkTint, 255)); } }
            StreamGeometry l = new StreamGeometry(); using (StreamGeometryContext c = l.Open()) for (int i = 0; i < line.Count; i++) { Point p = new Point(top.X + line[i].X * top.Width, top.Bottom - Math.Min(1, line[i].Y / best) * top.Height); if (i == 0) c.BeginFigure(p, false, false); else c.LineTo(p, true, true); } l.Freeze(); d.DrawGeometry(null, new Pen(Fill(FpsTint, 255), 1.7), l);
            StreamGeometry ok = new StreamGeometry(), bad = new StreamGeometry();
            using (StreamGeometryContext c1 = ok.Open()) using (StreamGeometryContext c2 = bad.Open()) for (int i = 0; i < wide; i++) { if (hi[i] <= 0) continue; double x = low.X + i + 0.5, y0 = low.Bottom - Math.Min(1, hi[i] / cap) * low.Height; StreamGeometryContext c = hi[i] > 25 && hi[i] > mid * 2.2 ? c2 : c1; c.BeginFigure(new Point(x, y0), false, false); c.LineTo(new Point(x, low.Bottom), true, false); }
            ok.Freeze(); bad.Freeze(); d.DrawGeometry(null, new Pen(Fill(MsTint, 255), 1), ok); d.DrawGeometry(null, new Pen(Fill(Skin.Hot, 255), 1), bad);
            Write(d, best.ToString("0"), 0, top.Y - 2, 40, 11, Muted, false, true); Write(d, "0", 0, top.Bottom - 14, 40, 11, Muted, false, true); Write(d, cap.ToString("0") + " ms", 0, low.Y - 2, 40, 11, Muted, false, true); Write(d, "0", 0, low.Bottom - 14, 40, 11, Muted, false, true);
            Write(d, "Frames per Second", 46, 2, 150, 12, Fill(FpsTint, 255), true); Write(d, "Frame Times (Red = Stutter)", 170, 2, 190, 12, Fill(MsTint, 255), true);
            double[] steps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600 }; double step = steps.FirstOrDefault(q => (v1 - v0) / 1000 / q <= top.Width / 70); if (step == 0) step = 7200;
            for (double t = Math.Ceiling(v0 / 1000 / step) * step; t * 1000 <= v1; t += step) { double x = X(t * 1000); if (x > top.Right - 16) break; Write(d, Recording.Span(t * 1000), x - 2, low.Bottom + 3, 60, 11, Muted); }
        }
        using (DrawingContext d = Layer()) { } pick = Last; using (DrawingContext d = Layer()) { } tip = Last; Shade();
    }
    void Shade()
    {
        if (pick == null) return; using (DrawingContext d = pick.RenderOpen())
        {
            if (double.IsNaN(A) || R == null || B <= A) return; double a = Math.Max(top.X, X(A)), b = Math.Min(top.Right, X(B)); if (b <= a) return; d.DrawRectangle(Fill(Skin.Accent, 46), null, new Rect(a, top.Y, b - a, low.Bottom - top.Y)); Pen p = new Pen(Fill(Skin.Accent, 255), 1.5); d.DrawLine(p, new Point(a, top.Y), new Point(a, low.Bottom)); d.DrawLine(p, new Point(b, top.Y), new Point(b, low.Bottom));
        }
    }
    void Hint(double x)
    {
        if (tip == null || R == null || R.Count < 2) return; using (DrawingContext d = tip.RenderOpen())
        {
            string t; if (Has) { Recording.Figures f = R.Work(A, B); t = f == null ? "" : "Selected " + Recording.Span(A) + " to " + Recording.Span(B) + ":  " + f.Fps.ToString("0") + " FPS" + (double.IsNaN(f.Low1) ? "" : ", 1% low " + f.Low1.ToString("0")) + ", " + f.Stutters + (f.Stutters == 1 ? " stutter" : " stutters"); }
            else if (x >= top.X && x <= top.Right) { double at = At(x); int i = Math.Min(R.Count - 1, R.Find(at)); d.DrawLine(new Pen(Fill(Skin.Muted, 150), 1), new Point(x, top.Y), new Point(x, low.Bottom)); Hitch h = R.Hitches.OrderBy(q => Math.Abs(X(q.T) - x)).FirstOrDefault(); t = h != null && Math.Abs(X(h.T) - x) <= 5 ? Recording.Span(h.T) + "   " + h.Ms.ToString("0") + " ms: " + h.Title : Recording.Span(at) + "   " + R.Ms[i].ToString("0.0") + " ms"; } else t = "Drag across the graph to pick a part";
            Write(d, t, 370, 2, ActualWidth - 382, 12, Text, true, true);
        }
    }
    public void Select(double a, double b) { A = a; B = b; Shade(); Hint(-1); if (Picked != null) Picked(); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (R == null || R.Count < 2) return; grab = At(e.GetPosition(this).X); A = B = grab; drag = true; CaptureMouse(); Shade(); }
    protected override void OnMouseMove(MouseEventArgs e) { double x = e.GetPosition(this).X; Cursor = R != null && R.Count > 1 ? Cursors.Cross : Cursors.Arrow; if (drag) { double t = At(x); A = Math.Min(grab, t); B = Math.Max(grab, t); Shade(); } Hint(x); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (!drag) return; drag = false; ReleaseMouseCapture(); if (!Has) A = B = double.NaN; Shade(); Hint(e.GetPosition(this).X); if (Picked != null) Picked(); }
    protected override void OnMouseLeave(MouseEventArgs e) { if (!drag) Hint(-1); }
}
