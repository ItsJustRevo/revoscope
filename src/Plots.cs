// RevoScope - GPU-drawn graphs (WPF, part of Windows). Lines are built once per reading and then only slid along,
// 60 or more times a second, so scrolling is smooth and cheap. Nothing is drawn while the window is hidden.
using System;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using DC = System.Drawing.Color;

static class Clock
{
    [DllImport("kernel32.dll")] static extern void GetSystemTimePreciseAsFileTime(out long t);
    public static double Now { get { long t; GetSystemTimePreciseAsFileTime(out t); return t / 10000.0 - 11644473600000.0; } }   // ms since 1970
}

// One shared time line, one value track per reading. Holds 10 minutes at the fastest rate.
class Hist
{
    const int Cap = 2400;
    readonly long[] time = new long[Cap]; readonly Dictionary<string, float[]> tracks = new Dictionary<string, float[]>();
    int head; public int Count;
    public void Begin(long t) { time[head] = t; foreach (float[] a in tracks.Values) a[head] = float.NaN; }
    public void Set(string id, double v)
    {
        float[] a;
        if (!tracks.TryGetValue(id, out a)) { a = new float[Cap]; for (int i = 0; i < Cap; i++) a[i] = float.NaN; tracks[id] = a; }
        a[head] = (float)v;
    }
    public double Latest { get { return Count == 0 ? double.NaN : time[At(Count - 1)]; } }
    public void End() { head = (head + 1) % Cap; if (Count < Cap) Count++; }
    int At(int i) { return (head - Count + i + Cap) % Cap; }
    public List<Point> Points(string id, double from, double bucket)   // X is the time, Y the value. Dense data keeps each bucket's low and high.
    {
        List<Point> p = new List<Point>(); float[] a; if (id == null || !tracks.TryGetValue(id, out a)) return p;
        int first = 0; for (int i = Count - 1; i >= 0; i--) if (time[At(i)] < from) { first = i; break; }
        for (int i = first; i < Count; i++) { int k = At(i); if (!float.IsNaN(a[k])) p.Add(new Point(time[k], a[k])); }
        if (bucket <= 0 || p.Count < 400) return p;
        List<Point> q = new List<Point>();
        foreach (var g in p.GroupBy(x => Math.Floor(x.X / bucket)))
        {
            Point lo = g.First(), hi = lo; foreach (Point x in g) { if (x.Y < lo.Y) lo = x; if (x.Y > hi.Y) hi = x; }
            if (lo.X == hi.X) q.Add(lo); else if (lo.X < hi.X) { q.Add(lo); q.Add(hi); } else { q.Add(hi); q.Add(lo); }
        }
        return q;
    }
}

// The clock every animation follows. WPF's own Rendering event waits on a coarse 16 ms timer, so its frames come 5 and 27 ms apart.
// This counts the refreshes of the screen the window is on instead, and draws on every second or third one: 60 to 100 evenly spaced frames a second.
static class Beat
{
    [StructLayout(LayoutKind.Sequential)] struct Luid { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] struct OpenDc { public IntPtr Dc; public uint Adapter; public Luid Id; public uint Source; }
    [StructLayout(LayoutKind.Sequential)] struct Blank { public uint Adapter, Device, Source; }
    [StructLayout(LayoutKind.Sequential)] struct Shut { public uint Adapter; }
    [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromHdc(ref OpenDc o);
    [DllImport("gdi32.dll")] static extern int D3DKMTWaitForVerticalBlankEvent(ref Blank b);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref Shut c);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string driver, string device, string port, IntPtr mode);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int i);

    static readonly List<Plots> on = new List<Plots>(); static readonly Stopwatch clock = Stopwatch.StartNew(); static readonly AutoResetEvent wake = new AutoResetEvent(false);
    static System.Windows.Threading.Dispatcher ui; static Thread loop; static volatile bool running; static volatile string screen = ""; static int busy; static double looked = -10;

    public static void Add(Plots p)
    {
        on.Add(p); running = true; Look(); if (loop == null) { ui = p.Dispatcher; loop = new Thread(Loop) { IsBackground = true, Name = "Animation clock", Priority = ThreadPriority.AboveNormal }; loop.Start(); } wake.Set();
    }
    public static void Remove(Plots p) { on.Remove(p); running = on.Count > 0; }

    static void Look()   // which screen is the window on
    {
        looked = clock.Elapsed.TotalSeconds; System.Windows.Forms.Form f = System.Windows.Forms.Application.OpenForms.Cast<System.Windows.Forms.Form>().FirstOrDefault(x => x is Form1); screen = (f == null ? System.Windows.Forms.Screen.PrimaryScreen : System.Windows.Forms.Screen.FromControl(f)).DeviceName;
    }
    static void Loop()
    {
        string at = null; Blank b = new Blank(); int every = 1, n = 0; double hz = 60;
        while (true)
        {
            if (!running) { wake.WaitOne(); continue; }
            if (at != screen)
            {
                if (b.Adapter != 0) { Shut c = new Shut { Adapter = b.Adapter }; D3DKMTCloseAdapter(ref c); b = new Blank(); } at = screen; IntPtr dc = CreateDC(null, at, null, IntPtr.Zero); hz = 60;
                if (dc != IntPtr.Zero) { int v = GetDeviceCaps(dc, 116); if (v > 1) hz = v; OpenDc o = new OpenDc { Dc = dc }; if (D3DKMTOpenAdapterFromHdc(ref o) == 0) { b.Adapter = o.Adapter; b.Source = o.Source; } DeleteDC(dc); } every = Math.Max(1, (int)Math.Round(hz / 80 + 0.01));
            }
            double t0 = clock.Elapsed.TotalMilliseconds; if (b.Adapter == 0 || D3DKMTWaitForVerticalBlankEvent(ref b) != 0) Thread.Sleep(15); else if (clock.Elapsed.TotalMilliseconds - t0 > 200) { }   // no signal, for example while the screen is off
            if (++n % every != 0 || Interlocked.CompareExchange(ref busy, 1, 0) != 0) continue;
            try { ui.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, (Action)Run); } catch { busy = 0; }
        }
    }
    static void Run()
    {
        try { TimeSpan t = clock.Elapsed; if (t.TotalSeconds - looked > 1) Look(); foreach (Plots p in on.ToArray()) p.Step(t); } finally { Interlocked.Exchange(ref busy, 0); }
    }
}

abstract class Plots : FrameworkElement
{
    readonly List<Visual> kids = new List<Visual>(); TranslateTransform shift = new TranslateTransform();
    double anchor, width = 1; TimeSpan last; bool live;
    public int Frames, Slow; public double Worst, Seconds; TimeSpan began;   // read by test mode, skips the first 5 seconds
    protected double SpanMs = 60000, DelayMs = 700;
    static readonly Typeface Regular = new Typeface("Segoe UI"), Semi = new Typeface("Segoe UI Semibold");
    protected static Brush Panel { get { return Fill(Skin.Panel, 255); } }
    protected static Brush Back { get { return Fill(Skin.Back, 255); } }
    protected static Brush Text { get { return Fill(Skin.Text, 255); } }
    protected static Brush Muted { get { return Fill(Skin.Muted, 255); } }
    static Pen Rule { get { return Line(Skin.Line, 1); } }
    protected DrawingVisual Last;   // the layer opened most recently
    protected virtual Hist Source { get { return null; } } public double Missing; public int Late;   // read by test mode: how far the newest reading was from the right edge
    protected virtual void Tick(double seconds) { }   // called every frame

    protected virtual bool Tones { get { return false; } }   // true where the chosen color scheme recolors the drawing
    static readonly Dictionary<int, Brush> brushes = new Dictionary<int, Brush>();
    protected static Brush Fill(DC c, byte alpha)
    {
        c = Skin.Tone(c); int key = alpha << 24 | c.R << 16 | c.G << 8 | c.B; Brush had; if (brushes.TryGetValue(key, out had)) return had; if (brushes.Count > 6000) brushes.Clear();
        SolidColorBrush b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); b.Freeze(); return brushes[key] = b;
    }
    static Pen Line(DC c, double w) { Pen p = new Pen(Fill(c, 255), w) { LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }

    protected override int VisualChildrenCount { get { return kids.Count; } }
    protected override Visual GetVisualChild(int i) { return kids[i]; }
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); Update(); }

    public bool Live
    {
        get { return live; }
        set { if (live == value) return; live = value; if (value) { Update(); Beat.Add(this); } else Beat.Remove(this); }
    }
    public void Step(TimeSpan t)   // one frame, called by Beat
    {
        double gap = (t - last).TotalMilliseconds; if (began == TimeSpan.Zero) began = t; Seconds = (t - began).TotalSeconds - 5; if (Seconds > 0) { Frames++; Worst = Math.Max(Worst, gap); if (gap > 30) Slow++; } if (Form1.TestMode != 0 && Seconds > 0 && Source != null) { double off = Clock.Now - DelayMs - Source.Latest; if (off > 0) { Late++; Missing = Math.Max(Missing, off); } } last = t; Slide(); Skin.Toning = Tones; try { Tick(Math.Max(0.001, Math.Min(0.1, gap / 1000))); } finally { Skin.Toning = false; }
    }
    // shown slightly in the past, so the next reading is already known and the line glides instead of jumping
    void Slide() { shift.X = width * (1 - (Clock.Now - DelayMs - anchor) / SpanMs); }

    public void Update()
    {
        foreach (Visual v in kids)   // let go of the scrolling too, or every old line keeps being moved for as long as the app runs
        { RemoveVisualChild(v); ContainerVisual box = v as ContainerVisual; if (box != null && !(v is DrawingVisual)) { foreach (Visual k in box.Children) { DrawingVisual line = k as DrawingVisual; if (line != null) line.Transform = null; } box.Children.Clear(); } }
        kids.Clear(); shift = new TranslateTransform();
        if (ActualWidth < 40 || ActualHeight < 40) return;
        anchor = Clock.Now; Skin.Toning = Tones; try { Draw(new Size(ActualWidth, ActualHeight)); } finally { Skin.Toning = false; } Slide();
    }
    protected abstract void Draw(Size s);

    protected DrawingContext Layer() { DrawingVisual v = new DrawingVisual(); Last = v; Add(v); return v.RenderOpen(); }
    void Add(Visual v) { kids.Add(v); AddVisualChild(v); }

    protected static double Write(DrawingContext d, string s, double x, double y, double w, double size, Brush b, bool semi = false, bool right = false)
    {
        FormattedText t = new FormattedText(s ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, semi ? Semi : Regular, size, b, null, TextFormattingMode.Display, Skin.Scale);
        if (w <= 1) return 0; t.MaxTextWidth = w; t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis; double used = t.WidthIncludingTrailingWhitespace;
        d.DrawText(t, new Point(Math.Round(right ? x + w - used : x), Math.Round(y))); return used;
    }

    protected void Frame(Rect r, int rows, bool box)
    {
        using (DrawingContext d = Layer())
        {
            d.PushGuidelineSet(new GuidelineSet(new[] { r.Left + 0.5, r.Right + 0.5 }, Enumerable.Range(0, rows + 1).Select(i => Math.Round(r.Top + r.Height * i / rows) + 0.5).ToArray()));
            if (box) d.DrawRectangle(Panel, Rule, r);
            for (int i = box ? 1 : 0; i < (box ? rows : rows + 1); i++) { double y = Math.Round(r.Top + r.Height * i / rows); d.DrawLine(Rule, new Point(r.Left, y), new Point(r.Right, y)); }
        }
    }

    protected void Curve(Rect r, List<Point> p, double lo, double hi, DC tint, double thick, byte fill)
    {
        width = r.Width; if (p.Count < 2) return; p.Add(new Point(p[p.Count - 1].X + 1500, p[p.Count - 1].Y));   // a late reading: the line goes on level for a moment instead of falling short of the edge
        Point[] q = p.Select(x => new Point(r.Left + (x.X - anchor) / SpanMs * r.Width, r.Bottom - (x.Y - lo) / (hi - lo) * r.Height)).ToArray();
        DrawingVisual v = new DrawingVisual { Transform = shift };
        using (DrawingContext d = v.RenderOpen())
        {
            if (fill > 0)
            {
                StreamGeometry a = new StreamGeometry();
                using (StreamGeometryContext c = a.Open()) { c.BeginFigure(new Point(q[0].X, r.Bottom), true, true); c.PolyLineTo(q, false, false); c.LineTo(new Point(q[q.Length - 1].X, r.Bottom), false, false); }
                a.Freeze(); d.DrawGeometry(Fill(tint, fill), null, a);
            }
            StreamGeometry l = new StreamGeometry();
            using (StreamGeometryContext c = l.Open()) { c.BeginFigure(q[0], false, false); c.PolyLineTo(q.Skip(1).ToArray(), true, true); }
            l.Freeze(); d.DrawGeometry(null, Line(tint, thick), l);
        }
        RectangleGeometry clip = new RectangleGeometry(new Rect(r.Left, r.Top - 1, r.Width, r.Height + 2)); clip.Freeze();
        ContainerVisual box = new ContainerVisual { Clip = clip }; box.Children.Add(v); Add(box);
    }
}

// a temperature (or any other reading) on the Sensors page
class Graph : Plots
{
    public string Caption = "", Type = "", Id; public double? Now; public DC Tint = Skin.Accent; public Hist Data; protected override Hist Source { get { return Data; } }
    public int Span { set { SpanMs = value; } }
    public int Delay { set { DelayMs = value; } }

    protected override void Draw(Size s)
    {
        using (DrawingContext d = Layer())
        {
            d.DrawRectangle(Panel, null, new Rect(s));
            Write(d, Caption, 12, 9, s.Width - 24 - 96, 12.5, Text); Write(d, Hub.Format(Type, Now), s.Width - 12 - 90, 9, 90, 12.5, Fill(Tint, 255), true, true);
        }
        Rect r = new Rect(12, 38, Math.Max(1, s.Width - 24 - 62), Math.Max(1, s.Height - 52));
        List<Point> p = Data == null ? new List<Point>() : Data.Points(Id, Clock.Now - DelayMs - SpanMs, SpanMs / r.Width * 1.5);
        if (p.Count == 0) return;
        double lo = p.Min(x => x.Y), hi = p.Max(x => x.Y);
        if (Type == "Temperature") { lo = Math.Floor((lo - 2) / 5) * 5; hi = Math.Ceiling((hi + 2) / 5) * 5; }
        else { double pad = Math.Max((hi - lo) * 0.15, Math.Max(Math.Abs(hi) * 0.02, 0.01)); hi += pad; lo = lo >= 0 ? Math.Max(0, lo - pad) : lo - pad; }
        Frame(r, 2, false); Curve(r, p, lo, hi, Tint, 1.8, 40);
        using (DrawingContext d = Layer()) { Write(d, Hub.Format(Type, hi), r.Right + 7, r.Top - 9, 66, 12, Muted); Write(d, Hub.Format(Type, lo), r.Right + 7, r.Bottom - 9, 66, 12, Muted); }
    }
}

// CPU usage: overall, per core or per thread
class CpuView : Plots
{
    public readonly CpuModel Model; public int Mode; public string CpuName = "";   // 0 overall, 1 cores, 2 threads
    static readonly DC[] Tints = { DC.FromArgb(86, 196, 200), DC.FromArgb(178, 144, 246), DC.FromArgb(112, 164, 255), DC.FromArgb(240, 140, 190), DC.FromArgb(150, 210, 120), DC.FromArgb(240, 180, 120), DC.FromArgb(130, 200, 240), DC.FromArgb(210, 200, 120) };
    public CpuView(CpuModel m) { Model = m; }

    List<Point> Of(float[] h) { List<Point> p = new List<Point>(); for (int i = CpuModel.Keep - Model.Filled; i < CpuModel.Keep; i++) p.Add(new Point(Model.T[i], h[i])); return p; }

    protected override void Draw(Size s)
    {
        SpanMs = Model.Seconds * 1000 * (CpuModel.Keep - 3); DelayMs = Model.Seconds * 1000 + 60;
        double m = 12, w = s.Width - 2 * m;
        using (DrawingContext d = Layer())
        {
            d.DrawRectangle(Back, null, new Rect(s));
            Write(d, Model.Use.ToString("0") + "%", m, 4, 104, 27, Text, true); Write(d, CpuName, m + 112, 8, w - 112, 13.5, Text, true);
            double secs = Model.Seconds * CpuModel.Keep;
            Write(d, (Mode == 0 ? "Overall usage" : Mode == 1 ? "Usage per core" : "Usage per thread") + ", last " + (secs >= 120 ? (secs / 60) + " minutes. " : "60 seconds. ") + Model.Cores.Count + " cores, " + Model.Threads.Count + " threads", m + 112, 28, w - 112, 11.5, Muted);
        }
        Rect a = new Rect(m, 56, Math.Max(1, w), Math.Max(1, s.Height - 56 - m)); if (a.Height < 60 || w < 200) return;
        if (Mode == 0) Overall(a); else Cells(a);
    }

    void Head(DrawingContext d, Cluster k, Rect r, Brush c)
    {
        double used = Write(d, k.Name, r.X, r.Y, r.Width / 2, 13.5, c, true); Write(d, k.Detail, r.X + used + 12, r.Y + 2, r.Width - used - 160, 11.5, Muted);
        Write(d, (k.Temp.HasValue ? k.Temp.Value.ToString("0") + " °C     " : "") + k.Use.ToString("0") + "%", r.Right - 140, r.Y, 140, 13.5, Text, true, true);
    }

    void Overall(Rect a)
    {
        int n = Model.Clusters.Count; bool multi = n > 1; Rect r = new Rect(a.X, a.Y, a.Width, Math.Max(20, a.Height - (multi ? 24 * n + 8 : 0)));
        Frame(r, 4, true); Curve(r, Of(Model.H), 0, 100, multi ? DC.FromArgb(200, 206, 216) : Tints[0], 2, 30);
        if (multi) for (int i = 0; i < n; i++) Curve(r, Of(Model.Clusters[i].H), 0, 100, Tints[i % Tints.Length], 1.8, 0);
        using (DrawingContext d = Layer())
        {
            Write(d, "100%", r.X + 6, r.Y + 4, 50, 11.5, Muted); Write(d, "0%", r.X + 6, r.Bottom - 20, 50, 11.5, Muted);
            if (multi) for (int i = 0; i < n; i++)
            {
                double y = r.Bottom + 8 + i * 24; d.DrawRectangle(Fill(Tints[i % Tints.Length], 255), null, new Rect(a.X, y + 8, 16, 4));
                Head(d, Model.Clusters[i], new Rect(a.X + 26, y, a.Width - 26, 20), Text);
            }
        }
    }

    void Cells(Rect a)
    {
        bool th = Mode == 2; double head = 26, gap = 6; int n = Model.Clusters.Count, best = 1; double score = double.MinValue;
        int[] count = Model.Clusters.Select(k => th ? k.C.Sum(c => c.T.Count) : k.C.Count).ToArray();
        for (int cols = 1; cols <= 32; cols++)   // pick the column count that gives the largest readable cells
        {
            double cw = (a.Width - gap * (cols - 1)) / cols, ch = (a.Height - n * head) / count.Sum(c => (c + cols - 1) / cols) - gap;
            double q = Math.Min(cw / 1.7, ch) - 5 * count.Sum(c => (cols - c % cols) % cols); if (cw >= 56 && ch > 0 && q > score) { score = q; best = cols; }
        }
        double w = Math.Floor((a.Width - gap * (best - 1)) / best), h = Math.Floor((a.Height - n * head) / count.Sum(c => (c + best - 1) / best) - gap); if (h < 6) return;
        List<Action<DrawingContext>> labels = new List<Action<DrawingContext>>(); double y = a.Y;
        for (int i = 0; i < n; i++)
        {
            Cluster k = Model.Clusters[i]; DC tint = Tints[i % Tints.Length]; double top = y; labels.Add(d => Head(d, k, new Rect(a.X, top, a.Width, head), Fill(tint, 255))); y += head; int at = 0;
            foreach (CoreInfo core in k.C)
                for (int t = 0; t < (th ? core.T.Count : 1); t++, at++)
                {
                    CoreInfo c = core; Thr one = c.T[t]; Rect r = new Rect(a.X + at % best * (w + gap), y + at / best * (h + gap), w, h);
                    Frame(r, 2, true); Curve(r, Of(th ? one.H : c.H), 0, 100, tint, 1.4, 55);
                    if (h < 18) continue;
                    labels.Add(delegate(DrawingContext d)
                    {
                        Write(d, th ? (w > 90 ? "Thread " : "") + one.Number : (w > 80 ? "Core " : "") + c.Number, r.X + 6, r.Y + 3, w - 44, 11.5, Muted);
                        Write(d, (th ? one.Use : c.Use).ToString("0") + "%", r.X + 6, r.Y + 3, w - 12, 11.5, Text, false, true);
                        if (!th && c.Clock > 0 && h > 52) Write(d, (c.Clock / 1000).ToString("0.00") + " GHz", r.X + 6, r.Y + 19, w - 12, 11.5, Muted, false, true);
                    });
                }
            y += (count[i] + best - 1) / best * (h + gap);
        }
        using (DrawingContext d = Layer()) foreach (Action<DrawingContext> l in labels) l(d);
    }
}

class GpuPlot
{
    public string Title, Type; public string[] Ids, Names; public double?[] Now;
    public void Refresh(Hw g) { if (g != null) for (int i = 0; i < Ids.Length; i++) { Reading r = g.Readings.FirstOrDefault(x => x.Id == Ids[i]); Now[i] = r == null ? null : r.Value; } }
}

// the GPU page: one graph per kind of reading
class GpuView : Plots
{
    public Hist Data; public string GpuName = ""; public List<GpuPlot> Items; protected override Hist Source { get { return Data; } }
    public int Span { set { SpanMs = value; } }
    public int Delay { set { DelayMs = value; } }
    static readonly DC[] Tints = { DC.FromArgb(178, 144, 246), DC.FromArgb(246, 140, 120), DC.FromArgb(112, 200, 220) };

    protected override void Draw(Size s)
    {
        using (DrawingContext d = Layer()) { d.DrawRectangle(Back, null, new Rect(s)); Write(d, GpuName, 12, 4, s.Width - 24, 15, Text, true); }
        if (Items == null || Items.Count == 0 || s.Width < 200) return;
        int cols = 2, rows = (Items.Count + 1) / 2; double gap = 10, w = Math.Floor((s.Width - 24 - gap) / cols), h = Math.Floor((s.Height - 34 - 10) / rows); if (h < 50) return;
        for (int i = 0; i < Items.Count; i++)
        {
            GpuPlot p = Items[i]; double x = 12 + i % cols * (w + gap), y = 34 + i / cols * h; Rect r = new Rect(x, y + 22, w, h - 32);
            List<List<Point>> all = p.Ids.Select(k => Data.Points(k, Clock.Now - DelayMs - SpanMs, SpanMs / w * 1.5)).ToList(); List<Point> flat = all.SelectMany(q => q).ToList();
            double lo = 0, hi = 100;
            if (p.Type != "Load" && flat.Count > 0) { hi = flat.Max(q => q.Y); lo = p.Type == "Temperature" ? Math.Floor((flat.Min(q => q.Y) - 5) / 10) * 10 : 0; hi = p.Type == "Temperature" ? Math.Ceiling((hi + 5) / 10) * 10 : Math.Max(hi * 1.15, 0.01); }
            Frame(r, 2, true); for (int k = 0; k < all.Count; k++) Curve(r, all[k], lo, hi, Tints[k % 3], 1.6, (byte)(all.Count == 1 ? 45 : 0));
            using (DrawingContext d = Layer())
            {
                double used = Write(d, p.Title, x, y + 2, w / 2, 12.5, Muted), at = x + w;
                for (int k = p.Ids.Length - 1; k >= 0; k--) { string t = (p.Ids.Length > 1 ? p.Names[k] + " " : "") + Hub.Format(p.Type, p.Now[k]); at -= Write(d, t, x + used, y + 2, Math.Max(2, at - x - used), 12.5, Fill(Tints[k % 3], 255), true, true) + 14; }
                Write(d, Hub.Format(p.Type, hi), r.X + 5, r.Y + 2, 90, 10.5, Muted);
            }
        }
    }
}
