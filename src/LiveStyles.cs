// PC Sensor Hub - what every Live page style shares, plus two of the three styles: Inside the chip and Instrument cluster.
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
    public string[] Cpu = { "-", "", "" }, Gpu = { "-", "", "" }, Middle = { "", "", "" }; public double CpuT = double.NaN, GpuT = double.NaN, HotT = double.NaN, MemT = double.NaN; public string CpuId, GpuId, HotId;
}

abstract class LiveView : Plots
{
    public LiveData D;
    protected CpuModel Model { get { return D.Model; } }
    protected Hist Data { get { return D.Data; } }
    protected List<LiveCard> Cards { get { return D.Cards; } }
    protected string Head { get { return D.Head; } }
    protected string[] Cpu { get { return D.Cpu; } }
    protected string[] Gpu { get { return D.Gpu; } }
    protected string[] Middle { get { return D.Middle; } }
    public int Span { set { SpanMs = value; } }
    public int Delay { set { DelayMs = value; } }
    protected static DC Mix(DC a, DC b, double t) { return DC.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    protected static Brush Solid(int r, int g, int b) { return Fill(DC.FromArgb(r, g, b), 255); }
    protected static Pen Stroke(DC c, double w, bool round) { Pen p = new Pen(Fill(c, 255), w); if (round) p.StartLineCap = p.EndLineCap = PenLineCap.Round; p.Freeze(); return p; }
    protected static Geometry Poly(params double[] p) { StreamGeometry g = new StreamGeometry(); using (StreamGeometryContext c = g.Open()) { c.BeginFigure(new Point(p[0], p[1]), true, true); for (int i = 2; i < p.Length; i += 2) c.LineTo(new Point(p[i], p[i + 1]), true, false); } g.Freeze(); return g; }
    protected static FormattedText Make(string t, double size, Brush b, bool semi) { return new FormattedText(t ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(semi ? "Segoe UI Semibold" : "Segoe UI"), size, b, null, TextFormattingMode.Display, Skin.Scale); }
    protected static void Put(DrawingContext d, string t, double x, double y, double size, Brush b, bool semi, int align)   // y is the baseline, align 0 left, 1 centre, 2 right
    {
        FormattedText f = Make(t, size, b, semi); d.DrawText(f, new Point(Math.Round(x - (align == 1 ? f.Width / 2 : align == 2 ? f.Width : 0)), Math.Round(y - f.Baseline)));
    }
    protected static bool Follow(ref double[] shown, double[] goal, double dt, double speed)   // eases shown values towards the latest ones, true while something moves
    {
        if (shown == null || shown.Length != goal.Length) { shown = new double[goal.Length]; }
        double ease = 1 - Math.Exp(-dt * speed); bool moved = false;
        for (int i = 0; i < goal.Length; i++) { double g = double.IsNaN(goal[i]) ? 0 : goal[i], n = shown[i] + (g - shown[i]) * ease; if (Math.Abs(g - shown[i]) > 0.02) moved = true; shown[i] = n; }
        return moved;
    }
}

// the processor as a 3D model: one block per core, as tall as it is busy
class ChipView : LiveView
{
    static readonly DC[] Tints = { DC.FromArgb(127, 230, 234), DC.FromArgb(201, 177, 255), DC.FromArgb(140, 180, 255), DC.FromArgb(255, 170, 190), DC.FromArgb(160, 226, 180), DC.FromArgb(246, 214, 140), DC.FromArgb(170, 210, 240), DC.FromArgb(230, 180, 230) };
    static readonly DC Dark = DC.FromArgb(12, 16, 24); static readonly Brush Ink = Solid(11, 13, 18);
    class Cell { public CoreInfo Core; public double X, Y; public Brush[] Faces; public int At; }
    double u, ox, oy; double[] shown; List<Cell> cells; DrawingVisual live; readonly Dictionary<int, FormattedText> digits = new Dictionary<int, FormattedText>();

    Point P(double x, double y, double z) { return new Point(ox + (x - y) * u * 0.866, oy + (x + y) * u * 0.5 - z * u); }
    static Geometry Face(Point a, Point b, Point c, Point d) { return Poly(a.X, a.Y, b.X, b.Y, c.X, c.Y, d.X, d.Y); }
    void Box(DrawingContext d, double x0, double y0, double x1, double y1, double z0, double z1, Brush top, Brush left, Brush right)
    {
        d.DrawGeometry(left, null, Face(P(x0, y1, z1), P(x1, y1, z1), P(x1, y1, z0), P(x0, y1, z0))); d.DrawGeometry(right, null, Face(P(x1, y0, z1), P(x1, y1, z1), P(x1, y1, z0), P(x1, y0, z0)));
        d.DrawGeometry(top, null, Face(P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1)));
    }

    protected override void Draw(Size z)
    {
        double ridge = z.Height > 460 ? Math.Min(150, z.Height * 0.2) : 0, m = 26, tall = z.Height - ridge - 16, wide = z.Width * 0.70;
        List<Cluster> k = Model.Clusters; int across = k.Count > 2 ? 2 : 1, most = k.Max(c => c.C.Count), cols = (int)Math.Ceiling(Math.Sqrt(most * 2.0)), rows = (most + cols - 1) / cols; const double gap = 0.7;
        double sx = across * (cols + gap) - gap, sy = ((k.Count + across - 1) / across) * (rows + gap) - gap, sum = sx + sy + 1.1;
        u = Math.Min((wide - m) / (sum * 0.866), (tall - 8) / (sum * 0.5 + 2.2)); ox = m / 2 + (sy + 0.55) * u * 0.866 + Math.Max(0, (wide - m - sum * 0.866 * u) / 2); oy = 4 + 1.75 * u + 0.28 * u + Math.Max(0, (tall - 8 - (sum * 0.5 + 2.2) * u) / 2);
        using (DrawingContext d = Layer())
        {
            d.DrawRectangle(Back, null, new Rect(z)); Point mid = P(sx / 2, sy / 2, -0.9); d.DrawEllipse(Fill(DC.FromArgb(0, 0, 0), 90), null, mid, sum * u * 0.45, sum * u * 0.22);
            Box(d, -0.5, -0.5, sx + 0.5, sy + 0.5, -0.38, -0.17, Solid(29, 64, 50), Solid(18, 41, 31), Solid(13, 31, 24));
            cells = new List<Cell>(); int at = 0;
            for (int i = 0; i < k.Count; i++)
            {
                double x = i % across * (cols + gap), y = i / across * (rows + gap); DC t = Tints[i % Tints.Length]; Brush[] f = { Fill(t, 255), Fill(Mix(t, Dark, 0.38), 255), Fill(Mix(t, Dark, 0.58), 255) };
                Box(d, x - 0.12, y - 0.12, x + cols + 0.06, y + rows + 0.06, -0.17, 0, Solid(82, 91, 112), Solid(58, 65, 82), Solid(43, 48, 64));
                for (int c = 0; c < k[i].C.Count; c++) cells.Add(new Cell { Core = k[i].C[c], X = x + c % cols, Y = y + c / cols, Faces = f, At = at++ });
            }
            cells = cells.OrderBy(c => c.X + c.Y).ToList();
        }
        using (DrawingContext d = Layer()) { } live = Last; digits.Clear();
        double q = Math.Max(0.62, Math.Min(1.05, z.Width / 1180)), rx = z.Width * 0.72, rw = z.Width - rx - m;
        using (DrawingContext d = Layer())
        {
            Put(d, Cpu[1], m, 26, 14 * q + 1, Muted, true, 0); Put(d, Cpu[0], m, 26 + 60 * q, 58 * q, Text, true, 0); Put(d, Cpu[2], m, 26 + 84 * q, 14 * q + 1, Muted, false, 0);
            if (k.Count == 2)
            {
                Put(d, k[0].Name + ", " + k[0].Use.ToString("0") + "% busy", wide, 26, 15 * q + 1, Fill(Tints[0], 255), true, 2); Put(d, Under(k[0]), wide, 26 + 21 * q, 13 * q + 1, Muted, false, 2);
                Put(d, k[1].Name + ", " + k[1].Use.ToString("0") + "% busy", m, tall - 24 * q, 15 * q + 1, Fill(Tints[1], 255), true, 0); Put(d, Under(k[1]), m, tall - 3, 13 * q + 1, Muted, false, 0);
            }
            Put(d, Gpu[1], rx, 26, 14 * q + 1, Muted, true, 0); Put(d, Gpu[0], rx, 26 + 60 * q, 58 * q, Text, true, 0); Put(d, Gpu[2], rx, 26 + 84 * q, 14 * q + 1, Muted, false, 0);
            double sy0 = 26 + 104 * q; Stack(d, new Rect(rx, sy0, rw, Math.Max(60, tall - sy0 - 62)));
            Put(d, Middle[0], rx, tall - 22, 30 * q, Text, true, 0); double after = Make(Middle[0], 30 * q, Text, true).Width + 10; Put(d, Middle[1], rx + after, tall - 22, 13 * q + 1, Muted, false, 0); Put(d, Middle[2], rx, tall - 2, 13 * q + 1, Muted, false, 0);
        }
        if (ridge > 0)
        {
            string[] ids = { D.HotId, D.GpuId, D.CpuId }; DC[] c = { DC.FromArgb(255, 138, 92), DC.FromArgb(125, 163, 242), DC.FromArgb(111, 221, 225) }; double top = z.Height - ridge + 4, h = ridge - 60;
            for (int i = 0; i < 3; i++) { Rect r = new Rect(m, top + i * 14, z.Width - 2 * m, h); List<Point> p = Data.Points(ids[i], Clock.Now - DelayMs - SpanMs, SpanMs / r.Width * 1.5); Curve(r, p, 20, 100, c[i], 1.8, 95); }
            using (DrawingContext d = Layer()) { double x = m; string[] n = { "CPU " + Deg(D.CpuT), "GPU " + Deg(D.GpuT), "Hot spot " + Deg(D.HotT) }; for (int i = 0; i < 3; i++) { Brush b = Fill(c[2 - i], 255); Put(d, n[i], x, z.Height - 8, 13, b, true, 0); x += Make(n[i], 13, b, true).Width + 26; } }
        }
        Paint(1);
    }
    static string Under(Cluster k) { return (k.Temp.HasValue ? k.Temp.Value.ToString("0") + " °C, " : "") + k.Detail; }
    static string Deg(double v) { return double.IsNaN(v) ? "-" : v.ToString("0") + "°"; }

    void Stack(DrawingContext d, Rect r)   // the graphics card as three heat layers, thicker when hotter
    {
        string[] n = { "Core", "Memory", "Hot spot" }; double[] v = { D.GpuT, D.MemT, D.HotT }; DC[] c = { DC.FromArgb(79, 127, 224), DC.FromArgb(192, 127, 208), DC.FromArgb(255, 138, 92) };
        int have = v.Count(x => !double.IsNaN(x)); if (have == 0) return; double w = Math.Min(r.Width, r.Height * 1.25), hw = w / 2, hh = hw * 0.42, cx = r.X + hw, step = Math.Max(16, (r.Height - 2 * hh - 26) / Math.Max(1, have - 1)); if (have == 1) step = 0; step = Math.Min(step, hh * 1.25); int i = 0;
        double bottom = Math.Min(r.Bottom - hh - 22, r.Y + hh + step * (have - 1) + 8); d.DrawEllipse(Fill(DC.FromArgb(0, 0, 0), 90), null, new Point(cx, bottom + 22), hw, hh * 0.7);
        for (int j = 0; j < 3; j++)
        {
            if (double.IsNaN(v[j])) continue; double y = bottom - i++ * step, t = 6 + Math.Max(0, Math.Min(14, (v[j] - 25) * 0.2));
            d.DrawGeometry(Fill(Mix(c[j], Dark, 0.42), 255), null, Poly(cx - hw, y, cx, y + hh, cx, y + hh + t, cx - hw, y + t)); d.DrawGeometry(Fill(Mix(c[j], Dark, 0.6), 255), null, Poly(cx, y + hh, cx + hw, y, cx + hw, y + t, cx, y + hh + t));
            d.DrawGeometry(Fill(c[j], 255), null, Poly(cx - hw, y, cx, y - hh, cx + hw, y, cx, y + hh)); Put(d, n[j] + " " + Deg(v[j]), cx, y + hh * 0.62, Math.Max(11, Math.Min(15, w / 17)), Ink, true, 1);
        }
    }

    protected override void Tick(double dt) { Paint(dt); }
    void Paint(double dt)
    {
        if (live == null || cells == null) return; if (!Follow(ref shown, Model.Cores.Select(c => c.Use).ToArray(), dt, 6) && dt < 1) return;
        using (DrawingContext d = live.RenderOpen())
            foreach (Cell c in cells)
            {
                double v = shown[Math.Min(c.Core.Number, shown.Length - 1)], h = 0.1 + v / 100 * 1.65; Box(d, c.X + 0.07, c.Y + 0.07, c.X + 0.87, c.Y + 0.87, 0, h, c.Faces[0], c.Faces[1], c.Faces[2]);
                if (u < 38) continue; int n = (int)Math.Round(v); FormattedText t; if (!digits.TryGetValue(n, out t)) digits[n] = t = Make(n.ToString(), u * 0.2, Ink, true);
                Point p = P(c.X + 0.47, c.Y + 0.47, h); d.DrawText(t, new Point(Math.Round(p.X - t.Width / 2), Math.Round(p.Y - t.Height / 2)));
            }
    }
}

// two car-style dials, a sunken frame rate display and a level meter for every core
class ClusterView : LiveView
{
    static readonly DC[] Tints = { DC.FromArgb(255, 138, 79), DC.FromArgb(233, 220, 196), DC.FromArgb(150, 200, 230), DC.FromArgb(240, 190, 90) };
    static readonly Brush Ivory = Solid(243, 239, 232), Sand = Solid(207, 200, 188), Lcd = Solid(185, 245, 207);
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
                Put(d, s[1] + (i == 1 && hot ? " hot spot" : ""), c.X, c.Y + 122 * q, Math.Max(10.5, 16 * q), Sand, false, 1); Put(d, s[2].Split(',')[0], c.X, c.Y + 143 * q, Math.Max(10.5, 16 * q), Sand, false, 1);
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
                int n = k[i].C.Count; double gap = n > 12 ? 5 : 10, cw = (w - 36 - gap * (n - 1)) / n, top = b.Y + 34, ch = bank - 34 - 30, seg = ch / 12; Brush on = Fill(Tints[i % Tints.Length], 255), off = Solid(43, 40, 36), well = Solid(12, 11, 10);
                for (int c = 0; c < n; c++)
                {
                    double x = b.X + 18 + c * (cw + gap), v = k[i].C[c].Use; int lit = Math.Max(1, (int)Math.Round(v / 100 * 12)); d.DrawRoundedRectangle(well, null, new Rect(x, top, cw, ch), 4, 4);
                    for (int s = 0; s < 12; s++) d.DrawRectangle(s < lit ? on : off, null, new Rect(x + cw * 0.14, top + ch - (s + 1) * seg + seg * 0.2, cw * 0.72, seg * 0.62)); if (cw > 20) Put(d, v.ToString("0") + (cw > 30 ? "%" : ""), x + cw / 2, b.Bottom - 11, 12.5, Ivory, true, 1);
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
