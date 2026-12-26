// RevoScope - what every Live page style shares, plus the Instrument cluster style.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using DC = System.Drawing.Color;

class LiveData
{
    public CpuModel Model; public Hist Data; public List<LiveCard> Cards = new List<LiveCard>(); public string Head = "", MidId = "use", MidType = "Load";
    public string[] Cpu = { "-", "", "" }, Gpu = { "-", "", "" }, Middle = { "", "", "" }; public double CpuT = double.NaN, GpuT = double.NaN, HotT = double.NaN, MemT = double.NaN, GpuUse = double.NaN, GpuClock = double.NaN; public string CpuId, GpuId, HotId;
}

abstract class LiveView : Plots
{
    public LiveData D;
    protected CpuModel Model { get { return D.Model; } }
    protected Hist Data { get { return D.Data; } } protected override Hist Source { get { return D == null ? null : D.Data; } }
    protected List<LiveCard> Cards { get { return D.Cards; } }
    protected string Head { get { return D.Head; } }
    protected string[] Cpu { get { return D.Cpu; } }
    protected string[] Gpu { get { return D.Gpu; } }
    protected string[] Middle { get { return D.Middle; } }
    public int Span { set { SpanMs = value; } }
    public int Delay { set { DelayMs = value; } }
    protected static DC Mix(DC a, DC b, double t) { return DC.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    protected static Brush Solid(int r, int g, int b) { return Fill(DC.FromArgb(r, g, b), 255); }
    protected override bool Tones { get { return Skin.Scheme > 0; } }
    protected static Color Hue(int a, int r, int g, int b) { DC c = Skin.Tone(DC.FromArgb(r, g, b)); return Color.FromArgb((byte)Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B); }
    protected static Color Hue(int r, int g, int b) { return Hue(255, r, g, b); }
    protected static string Clock1(CoreInfo c, bool unit) { return c.Clock <= 0 ? "" : (c.Clock / 1000).ToString("0.0") + (unit ? " GHz" : ""); }
    protected string GpuMhz { get { return double.IsNaN(D.GpuClock) ? "" : D.GpuClock.ToString("#,0") + " MHz"; } }
    static readonly Dictionary<long, Pen> pens = new Dictionary<long, Pen>();
    protected static Pen Stroke(DC c, double w, bool round)
    {
        c = DC.FromArgb(c.A, Skin.Tone(c)); long key = (long)(uint)c.ToArgb() | (long)(Math.Min(511, w) * 32) << 32 | (round ? 1L << 50 : 0); Pen had; if (pens.TryGetValue(key, out had)) return had; if (pens.Count > 6000) pens.Clear(); bool tone = Skin.Toning; Skin.Toning = false; try { return pens[key] = NewPen(c, w, round); } finally { Skin.Toning = tone; }
    }
    static Pen NewPen(DC c, double w, bool round) { Pen p = new Pen(Fill(c, c.A), w); if (round) p.StartLineCap = p.EndLineCap = PenLineCap.Round; p.Freeze(); return p; }
    protected static Geometry Poly(params double[] p) { StreamGeometry g = new StreamGeometry(); using (StreamGeometryContext c = g.Open()) { c.BeginFigure(new Point(p[0], p[1]), true, true); for (int i = 2; i < p.Length; i += 2) c.LineTo(new Point(p[i], p[i + 1]), true, false); } g.Freeze(); return g; }
    protected static string Family;   // set while a style draws in another font
    static readonly Typeface Plain = new Typeface("Segoe UI"), Semi1 = new Typeface("Segoe UI Semibold");
    protected static string Deg(double v) { return double.IsNaN(v) ? "-" : v.ToString("0") + "°"; }
    protected static FormattedText Make(string t, double size, Brush b, bool semi) { return new FormattedText(t ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Family == null ? semi ? Semi1 : Plain : new Typeface(new FontFamily(Family), FontStyles.Normal, semi ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, b, null, TextFormattingMode.Display, Skin.Scale); }
    protected static void Put(DrawingContext d, string t, double x, double y, double size, Brush b, bool semi, int align)   // y is the baseline, align 0 left, 1 centre, 2 right
    {
        FormattedText f = Make(t, size, b, semi); d.DrawText(f, new Point(Math.Round(x - (align == 1 ? f.Width / 2 : align == 2 ? f.Width : 0)), Math.Round(y - f.Baseline)));
    }
    // C0, C1... or P0 and E0 on chips with two kinds of core
    protected static string CoreName(Cluster k, CoreInfo c) { return k.Name.StartsWith("P-") ? "P" + k.C.IndexOf(c) : k.Name.StartsWith("E-") ? "E" + k.C.IndexOf(c) : k.Name.StartsWith("Low") ? "L" + k.C.IndexOf(c) : "C" + c.Number; }

    // CPU, GPU and hot spot temperatures on one shared scale, so a higher line always means hotter
    protected void Temps(Rect a, DC cpu, DC gpu, DC hot, DC grid, Brush soft)
    {
        string[] ids = { D.CpuId, D.GpuId, D.HotId }, names = { "CPU", "GPU", "Hot spot" }; double[] now = { D.CpuT, D.GpuT, D.HotT }; DC[] c = { cpu, gpu, hot }; if (Skin.Scheme > 0) { bool second = Skin.Style == 3 || Skin.Style == 4; c = new[] { Skin.Key(1), Skin.Key(second ? 2 : 3), Skin.Key(second ? 3 : 2) }; }   // always three different colors
        Rect r = new Rect(a.X + 34, a.Y + 10, Math.Max(40, a.Width - 34 - 104), Math.Max(20, a.Height - 20));
        List<Point>[] p = ids.Select(i => Data.Points(i, Clock.Now - DelayMs - SpanMs, SpanMs / r.Width * 1.5)).ToArray(); double[] y = p.SelectMany(q => q).Select(q => q.Y).Concat(now.Where(v => !double.IsNaN(v))).ToArray(); if (y.Length == 0) return;
        double lo = Math.Floor((y.Min() - 2) / 10) * 10, hi = Math.Ceiling((y.Max() + 2) / 10) * 10; if (hi - lo < 20) hi = lo + 20; double step = hi - lo > 50 ? 20 : 10;
        using (DrawingContext d = Layer()) for (double v = lo; v <= hi + 0.1; v += step) { double at = r.Bottom - (v - lo) / (hi - lo) * r.Height; d.DrawLine(Stroke(grid, 1, false), new Point(r.X, Math.Round(at) + 0.5), new Point(r.Right, Math.Round(at) + 0.5)); Put(d, v.ToString("0") + "°", r.X - 8, at + 4, 11.5, soft, false, 2); }
        for (int i = 0; i < 3; i++) Curve(r, p[i], lo, hi, c[i], 2, 0);
        int[] order = Enumerable.Range(0, 3).Where(i => !double.IsNaN(now[i])).OrderByDescending(i => now[i]).ToArray(); double[] spot = order.Select(i => r.Bottom - (now[i] - lo) / (hi - lo) * r.Height + 4).ToArray();
        for (int i = 1; i < spot.Length; i++) spot[i] = Math.Max(spot[i], spot[i - 1] + 17); double over = spot.Length == 0 ? 0 : spot[spot.Length - 1] - (r.Bottom + 8); for (int i = spot.Length - 1; i >= 0 && over > 0; i--) { double limit = i == spot.Length - 1 ? r.Bottom + 8 : spot[i + 1] - 17; if (spot[i] > limit) spot[i] = limit; }
        using (DrawingContext d = Layer()) for (int i = 0; i < order.Length; i++) Put(d, names[order[i]] + " " + Deg(now[order[i]]), r.Right + 10, spot[i], 13, Fill(c[order[i]], 255), true, 0);
    }

    // The same, but starting gently as well as stopping gently: blocks that rise and fall glide from one reading to the next.
    protected static bool Glide(ref double[] aim, ref double[] shown, double[] goal, double dt, double speed) { double[] was = shown, copy = Form1.TestMode != 0 && shown != null ? (double[])shown.Clone() : null; bool a = Follow(ref aim, goal, dt, speed), b = Follow(ref shown, aim, dt, speed); if (copy != null && copy.Length == shown.Length) for (int i = 0; i < copy.Length; i++) Jump = Math.Max(Jump, Math.Abs(copy[i] - shown[i])); return a || b || was != shown; }
    public static double Jump;   // read by test mode: the largest move in one frame
    protected static bool Follow(ref double[] shown, double[] goal, double dt, double speed)   // eases shown values towards the latest ones, true while something moves
    {
        if (shown == null || shown.Length != goal.Length) { shown = new double[goal.Length]; }
        double ease = 1 - Math.Exp(-dt * speed); bool moved = false;
        for (int i = 0; i < goal.Length; i++) { double g = double.IsNaN(goal[i]) ? 0 : goal[i], n = shown[i] + (g - shown[i]) * ease; if (Math.Abs(g - shown[i]) > 0.02) moved = true; shown[i] = n; }
        return moved;
    }
}

// two car-style dials, a sunken frame rate display and a level meter for every core
class ClusterView : LiveView
{
    static readonly DC[] Tints = { DC.FromArgb(255, 138, 79), DC.FromArgb(233, 220, 196), DC.FromArgb(150, 200, 230), DC.FromArgb(240, 190, 90) };
    static Brush Ivory { get { return Solid(243, 239, 232); } } static Brush Sand { get { return Solid(207, 200, 188); } } static Brush Lcd { get { return Solid(185, 245, 207); } }
    DrawingVisual needles; double[] shown; Point[] mid = new Point[2]; double q;

    static double Angle(double t) { return (150 + (Math.Max(20, Math.Min(112, t)) - 20) / 90 * 240) * Math.PI / 180; }
    static Point On(Point c, double r, double t) { double a = Angle(t); return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)); }
    static void Raised(DrawingContext d, Rect r, double round) { d.DrawRoundedRectangle(Fill(DC.FromArgb(0, 0, 0), 110), null, new Rect(r.X, r.Y + 5, r.Width, r.Height + 1), round, round); d.DrawRoundedRectangle(Solid(103, 95, 85), null, r, round, round); d.DrawRoundedRectangle(Solid(54, 50, 45), null, new Rect(r.X, r.Y + 1.4, r.Width, r.Height - 1.4), round, round); }

    protected override void Draw(Size z)
    {
        List<Cluster> k = Model.Clusters; int rows = (k.Count + 1) / 2; double m = 24, bank = Math.Max(70, Math.Min(186, z.Height * 0.27) / Math.Max(1, rows * 0.8)), low = rows * (bank + 14), high = z.Height - low - 14;
        double lw = Math.Min(300, z.Width * 0.26), dial = Math.Max(120, Math.Min(Math.Min(high - 8, 440), (z.Width - 2 * m - lw - 44) / 2)); q = dial / 420; double x0 = (z.Width - 2 * dial - lw - 44) / 2, cy = 4 + high / 2;
        mid[0] = new Point(x0 + dial / 2, cy - 4); mid[1] = new Point(x0 + dial * 1.5 + lw + 44, cy - 4); bool hot = !double.IsNaN(D.HotT);
        using (DrawingContext d = Layer()) { d.DrawRectangle(Back, null, new Rect(z)); for (int i = 0; i < 2; i++) Dial(d, mid[i]); }
        using (DrawingContext d = Layer()) { } needles = Last;
        using (DrawingContext d = Layer())
        {
            for (int i = 0; i < 2; i++)
            {
                Point c = mid[i]; d.DrawEllipse(Solid(5, 4, 4), null, new Point(c.X, c.Y + 7 * q), 32 * q, 32 * q); d.DrawEllipse(Solid(103, 95, 85), null, c, 32 * q, 32 * q); d.DrawEllipse(Solid(55, 51, 46), null, new Point(c.X, c.Y + 1.6), 30 * q, 30 * q);
                string[] s = i == 0 ? Cpu : Gpu; double v = i == 0 ? D.CpuT : hot ? D.HotT : D.GpuT; Put(d, double.IsNaN(v) ? "-" : v.ToString("0") + "°", c.X, c.Y + 98 * q, 46 * q, Ivory, true, 1);
                Put(d, s[1] + (i == 1 && hot ? " hot spot" : ""), c.X, c.Y + 122 * q, Math.Max(10.5, 16 * q), Sand, false, 1); Put(d, s[2].Split(',')[0] + (i == 1 && GpuMhz.Length > 0 ? ", " + GpuMhz : ""), c.X, c.Y + 143 * q, Math.Max(10.5, 16 * q), Sand, false, 1);
            }
            double lx = x0 + dial + 22, lh = Math.Min(high - 90, lw * 0.98), ly = cy - (lh + 84) / 2; Rect p = new Rect(lx, ly, lw, lh);
            d.DrawRoundedRectangle(Solid(84, 78, 70), null, new Rect(p.X, p.Y + 1.5, p.Width, p.Height), 18, 18); d.DrawRoundedRectangle(Solid(0, 0, 0), null, p, 18, 18); d.DrawRoundedRectangle(Solid(12, 20, 16), null, new Rect(p.X + 1, p.Y + 5, p.Width - 2, p.Height - 6), 17, 17);
            double fs = Math.Min(lw * 0.33, lh * 0.36); Put(d, Middle[0], lx + 20, ly + fs + 6, fs, Lcd, true, 0); Put(d, Middle[1], lx + 20, ly + fs + 28, 14, Lcd, false, 0); Put(d, Middle[2], lx + 20, ly + lh - 16, 14, Lcd, false, 0);
            for (int i = 0; i < 2 && Cards.Count > 3; i++) { LiveCard c = Cards[i == 0 ? 3 : 0]; Rect t = new Rect(lx + i * (lw / 2 + 6), ly + lh + 18, lw / 2 - 6, 60); Raised(d, t, 12); Put(d, Hub.Format(c.Type, c.Now), t.X + 12, t.Y + 28, 17, Ivory, true, 0); Put(d, c.Title, t.X + 12, t.Y + 47, 12, Sand, false, 0); }
        }
        {
            double lx = x0 + dial + 22, lh = Math.Min(high - 90, lw * 0.98), ly = cy - (lh + 84) / 2, fs = Math.Min(lw * 0.33, lh * 0.36); Rect g = new Rect(lx + 18, ly + fs + 40, lw - 36, Math.Max(12, lh - fs - 40 - 40));
            List<Point> p = Data.Points(D.MidId, Clock.Now - DelayMs - SpanMs, SpanMs / g.Width * 1.5); if (p.Count > 1) Curve(g, p, 0, D.MidType == "Load" ? Math.Max(20, p.Max(a => a.Y) * 1.1) : p.Max(a => a.Y) * 1.1 + 1, DC.FromArgb(127, 224, 162), 2, 0);
        }
        using (DrawingContext d = Layer())
            for (int i = 0; i < k.Count; i++)
            {
                int per = Math.Min(2, k.Count); double w = (z.Width - 2 * m - 18 * (per - 1)) / per; Rect b = new Rect(m + i % 2 * (w + 18), z.Height - low + i / 2 * (bank + 14), w, bank); Raised(d, b, 16);
                Put(d, k[i].Name + (k[i].Detail.Length > 0 ? "  " + k[i].Detail : ""), b.X + 18, b.Y + 23, 13.5, Ivory, true, 0); Put(d, (k[i].Temp.HasValue ? k[i].Temp.Value.ToString("0") + "°   " : "") + k[i].Use.ToString("0") + "% busy", b.Right - 18, b.Y + 23, 13.5, Sand, false, 2);
                int n = k[i].C.Count; double gap = n > 12 ? 5 : 10, cw = (w - 36 - gap * (n - 1)) / n, top = b.Y + 34, ch = bank - 34 - 58, seg = ch / 12; Brush on = Fill(Tints[i % Tints.Length], 255), off = Solid(43, 40, 36), well = Solid(12, 11, 10);
                for (int c = 0; c < n; c++)
                {
                    double x = b.X + 18 + c * (cw + gap), v = k[i].C[c].Use; int lit = Math.Max(1, (int)Math.Round(v / 100 * 12)); d.DrawRoundedRectangle(well, null, new Rect(x, top, cw, ch), 4, 4);
                    for (int s = 0; s < 12; s++) d.DrawRectangle(s < lit ? on : off, null, new Rect(x + cw * 0.14, top + ch - (s + 1) * seg + seg * 0.2, cw * 0.72, seg * 0.62)); if (cw > 13) Put(d, CoreName(k[i], k[i].C[c]), x + cw / 2, b.Bottom - 41, 11.5, Fill(Mix(DC.FromArgb(196, 188, 176), Tints[i % Tints.Length], Math.Min(1, v / 20)), 255), true, 1);   // lights up with load
                    if (cw > 20) Put(d, v.ToString("0") + (cw > 30 ? "%" : ""), x + cw / 2, b.Bottom - 26, 12.5, Ivory, true, 1); if (cw > 20) Put(d, Clock1(k[i].C[c], cw > 40), x + cw / 2, b.Bottom - 10, 11, Sand, false, 1);
                }
            }
        Paint(0.0001);
    }

    void Dial(DrawingContext d, Point c)
    {
        d.DrawEllipse(Fill(DC.FromArgb(0, 0, 0), 120), null, new Point(c.X, c.Y + 12 * q), 197 * q, 197 * q); d.DrawEllipse(Solid(103, 95, 85), null, c, 200 * q, 200 * q); d.DrawEllipse(Solid(53, 49, 45), null, new Point(c.X, c.Y + 3 * q), 196 * q, 196 * q);
        d.DrawEllipse(Solid(8, 7, 6), null, c, 180 * q, 180 * q); d.DrawEllipse(Solid(21, 19, 16), null, new Point(c.X, c.Y + 5 * q), 176 * q, 175 * q);
        StreamGeometry g = new StreamGeometry(); using (StreamGeometryContext s = g.Open()) { s.BeginFigure(On(c, 162 * q, 95), false, false); s.ArcTo(On(c, 162 * q, 110), new Size(162 * q, 162 * q), 0, false, SweepDirection.Clockwise, true, false); } g.Freeze(); d.DrawGeometry(null, Stroke(DC.FromArgb(216, 69, 42), 12 * q, false), g);
        Pen small = Stroke(DC.FromArgb(141, 134, 123), 2 * q, false), big = Stroke(DC.FromArgb(243, 239, 232), 4 * q, false);
        for (int t = 20; t <= 110; t += 2) d.DrawLine(t % 10 == 0 ? big : small, On(c, (t % 10 == 0 ? 148 : 156) * q, t), On(c, 168 * q, t));
        foreach (int t in new[] { 20, 40, 60, 80, 100 }) { Point p = On(c, 124 * q, t); Put(d, t.ToString(), p.X, p.Y + 7 * q, 20 * q, Ivory, true, 1); }
    }

    protected override void Tick(double dt) { Paint(dt); }
    void Paint(double dt)
    {
        if (needles == null) return; bool fresh = dt < 0.001; if (!Follow(ref shown, new[] { D.CpuT, double.IsNaN(D.HotT) ? D.GpuT : D.HotT }, dt, 5) && !fresh) return;
        using (DrawingContext d = needles.RenderOpen())
            for (int i = 0; i < 2; i++)
            {
                Point c = mid[i], tip = On(c, 140 * q, shown[i]), tail = new Point(c.X - (tip.X - c.X) * 0.21, c.Y - (tip.Y - c.Y) * 0.21); double o = 9 * q;
                Pen shade = new Pen(Fill(DC.FromArgb(0, 0, 0), 150), 9 * q) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; shade.Freeze(); d.DrawLine(shade, new Point(tail.X, tail.Y + o), new Point(tip.X, tip.Y + o)); d.DrawLine(Stroke(DC.FromArgb(255, 106, 43), 7 * q, true), tail, tip);
            }
    }
}
