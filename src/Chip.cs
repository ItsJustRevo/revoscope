// RevoScope - Live page style "Inside the chip": the processor package and the graphics chip as 3D models.
// Every core is a block that rises and warms up as it works. The graphics chip lights up with its own load.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using DC = System.Drawing.Color;

class ChipView : LiveView
{
    static readonly DC[] Tints = { DC.FromArgb(96, 214, 222), DC.FromArgb(184, 152, 255), DC.FromArgb(120, 168, 255), DC.FromArgb(255, 150, 180), DC.FromArgb(140, 220, 168), DC.FromArgb(246, 208, 120), DC.FromArgb(150, 200, 240), DC.FromArgb(226, 164, 226) };
    static readonly DC Dark = DC.FromArgb(10, 13, 20), Warm = DC.FromArgb(255, 146, 58), White = DC.FromArgb(255, 255, 255), Violet = DC.FromArgb(150, 132, 255);
    static Brush Ink { get { return Solid(9, 11, 16); } } static Pen Faint(double o) { return Stroke(DC.FromArgb((int)Math.Round(255 * o), 255, 255, 255), 1, false); }   // see-through pens. PushOpacity around several lines makes the graphics card draw them in a layer of their own, 60 times a frame
     double[] flow;
    const int Heats = 20;   // brushes are made once for every step from idle to flat out

    class Iso   // turns board positions into places on the screen
    {
        public double U, X, Y;
        public Point P(double x, double y, double z) { return new Point(X + (x - y) * U * 0.866, Y + (x + y) * U * 0.5 - z * U); }
        public Geometry Top(double x0, double y0, double x1, double y1, double z) { return Quad(P(x0, y0, z), P(x1, y0, z), P(x1, y1, z), P(x0, y1, z)); }
        public Geometry Left(double x0, double x1, double y, double z0, double z1) { return Quad(P(x0, y, z1), P(x1, y, z1), P(x1, y, z0), P(x0, y, z0)); }
        public Geometry Right(double x, double y0, double y1, double z0, double z1) { return Quad(P(x, y0, z1), P(x, y1, z1), P(x, y1, z0), P(x, y0, z0)); }
        static Geometry Quad(Point a, Point b, Point c, Point d) { return Poly(a.X, a.Y, b.X, b.Y, c.X, c.Y, d.X, d.Y); }
    }
    class Heat { public Brush Top, Left, Right, Glow; }
    class Cell { public CoreInfo Core; public FormattedText Name; public double X, Y; public int Group, At; }
    class Pipe { public double[] P; public int Group; public double Phase; }
    Iso cpu = new Iso(), gpu = new Iso(); double[] aim, shown, gpuAim, gpuShown; List<Cell> cells; List<Pipe> pipes = new List<Pipe>(); Heat[][] heats; Brush[] tiles; int[] tileOrder; DrawingVisual live, chip; double time; const int Tiles = 6;
    readonly Dictionary<int, FormattedText> digits = new Dictionary<int, FormattedText>(), clocks = new Dictionary<int, FormattedText>();

    DrawingVisual board, face; Size boardAt; List<Cluster> boardOf; string shape = "";
    static Brush Fade(DC a, DC b, double angle) { LinearGradientBrush g = new LinearGradientBrush(Hue(a.A, a.R, a.G, a.B), Hue(b.A, b.R, b.G, b.B), angle); g.Freeze(); return g; }
    static void Box(DrawingContext d, Iso i, double x0, double y0, double x1, double y1, double z0, double z1, Brush top, Brush left, Brush right) { d.DrawGeometry(left, null, i.Left(x0, x1, y1, z0, z1)); d.DrawGeometry(right, null, i.Right(x1, y0, y1, z0, z1)); d.DrawGeometry(top, null, i.Top(x0, y0, x1, y1, z1)); }
    static void Edge(DrawingContext d, Iso i, double x0, double y0, double x1, double y1, double z, double strength) { Pen p = Faint(strength); d.DrawLine(p, i.P(x0, y1, z), i.P(x1, y1, z)); d.DrawLine(p, i.P(x1, y0, z), i.P(x1, y1, z)); }

    // a circuit board with gold contacts along the front, copper traces and small parts
    static void Board(DrawingContext d, Iso i, double x0, double y0, double x1, double y1, double keepX0, double keepY0, double keepX1, double keepY1)
    {
        Point m = i.P((x0 + x1) / 2, (y0 + y1) / 2, -1.1); double w = (x1 - x0 + y1 - y0) * i.U; RadialGradientBrush shade = new RadialGradientBrush(Hue(150, 0, 0, 0), Hue(0, 0, 0, 0)); shade.Freeze(); d.DrawEllipse(shade, null, m, w * 0.56, w * 0.3);
        Box(d, i, x0, y0, x1, y1, -0.42, -0.18, Fade(DC.FromArgb(22, 74, 66), DC.FromArgb(12, 42, 44), 60), Fade(DC.FromArgb(16, 50, 46), DC.FromArgb(7, 24, 24), 90), Fade(DC.FromArgb(12, 40, 38), DC.FromArgb(5, 18, 19), 90)); Edge(d, i, x0, y0, x1, y1, -0.18, 0.28);
        d.DrawGeometry(null, Stroke(DC.FromArgb(48, 120, 104), 1, false), i.Top(x0 + 0.14, y0 + 0.14, x1 - 0.14, y1 - 0.14, -0.18));
        Pen copper = Stroke(DC.FromArgb(40, 104, 92), 1, false); Brush gold = Solid(214, 172, 92), goldDark = Solid(150, 112, 50);
        for (double x = x0 + 0.4; x < x1 - 0.35; x += 0.26) { d.DrawGeometry(gold, null, i.Top(x, y1 - 0.42, x + 0.13, y1 - 0.24, -0.18)); d.DrawLine(copper, i.P(x + 0.065, y1 - 0.42, -0.18), i.P(x + 0.065, keepY1, -0.18)); }
        for (double y = y0 + 0.4; y < y1 - 0.6; y += 0.26) { d.DrawGeometry(goldDark, null, i.Top(x1 - 0.42, y, x1 - 0.24, y + 0.13, -0.18)); d.DrawLine(copper, i.P(x1 - 0.42, y + 0.065, -0.18), i.P(keepX1, y + 0.065, -0.18)); }
        Brush ceramic = Solid(196, 170, 132), side = Solid(120, 100, 74), metal = Solid(206, 212, 222);   // capacitors along the two back edges
        for (double x = x0 + 0.45; x < x1 - 0.5; x += 0.46) Part(d, i, x, y0 + 0.3, 0.26, 0.13, ceramic, side, metal);
        for (double y = y0 + 0.65; y < y1 - 0.7; y += 0.46) Part(d, i, x0 + 0.3, y, 0.13, 0.26, ceramic, side, metal);
        Point a = i.P(x0 + 0.16, y1 - 0.16, -0.18), b = i.P(x0 + 0.5, y1 - 0.16, -0.18), c = i.P(x0 + 0.16, y1 - 0.5, -0.18); d.DrawGeometry(gold, null, Poly(a.X, a.Y, b.X, b.Y, c.X, c.Y));   // the gold corner that shows which way round a processor goes
    }
    static void Part(DrawingContext d, Iso i, double x, double y, double w, double h, Brush top, Brush side, Brush metal)
    {
        Box(d, i, x, y, x + w, y + h, -0.18, -0.08, top, side, side); if (w > h) { d.DrawGeometry(metal, null, i.Top(x, y, x + w * 0.22, y + h, -0.08)); d.DrawGeometry(metal, null, i.Top(x + w * 0.78, y, x + w, y + h, -0.08)); } else { d.DrawGeometry(metal, null, i.Top(x, y, x + w, y + h * 0.22, -0.08)); d.DrawGeometry(metal, null, i.Top(x, y + h * 0.78, x + w, y + h, -0.08)); }
    }
    static void Silicon(DrawingContext d, Iso i, double x0, double y0, double x1, double y1, double z)
    {
        Box(d, i, x0, y0, x1, y1, -0.18, z, Fade(DC.FromArgb(74, 84, 108), DC.FromArgb(40, 46, 62), 50), Fade(DC.FromArgb(62, 70, 90), DC.FromArgb(28, 32, 44), 90), Fade(DC.FromArgb(46, 52, 68), DC.FromArgb(20, 23, 32), 90)); Edge(d, i, x0, y0, x1, y1, z, 0.4);
    }

    protected override void Draw(Size z)
    {
        double ridge = z.Height > 460 ? Math.Min(160, z.Height * 0.23) : 0, m = 26, tall = z.Height - ridge - 14, wide = z.Width * 0.68; List<Cluster> k = Model.Clusters;
        int across = k.Count > 2 ? 2 : 1, most = k.Max(c => c.C.Count), cols = (int)Math.Ceiling(Math.Sqrt(most * 2.0)), rows = (most + cols - 1) / cols; const double gap = 0.8; bool hub = k.Count == 2 && k[0].Name.StartsWith("CCD");
        double sx = across * (cols + gap) - gap, sy = ((k.Count + across - 1) / across) * (rows + gap) - gap, full = hub ? sx + 2.5 : sx, pad = 0.75, sum = full + sy + 4 * pad, high = (full + sy) * 0.5 + pad + 1.9;
        cpu.U = Math.Min((wide - m) / (sum * 0.866), (tall - 8) / high); double u = cpu.U; cpu.X = m / 2 + (sy + 2 * pad) * u * 0.866 + Math.Max(0, (wide - m - sum * 0.866 * u) / 2); cpu.Y = 6 + 1.45 * u + Math.Max(0, (tall - 8 - high * u) / 2);
        if (heats == null || heats.Length != k.Count) heats = Enumerable.Range(0, k.Count).Select(i => Make(Tints[i % Tints.Length])).ToArray();
        string form = string.Join(",", k.Select(c => c.Name + c.C.Count)); bool same = board != null && boardAt == z && ReferenceEquals(boardOf, k) && shape == form; boardAt = z; boardOf = k; shape = form;
        if (same) Add(board); else
        {
            using (DrawingContext d = Layer())
            {
                board = Last; d.DrawRectangle(Back, null, new Rect(z)); RadialGradientBrush air = new RadialGradientBrush(Hue(70, 60, 120, 150), Hue(0, 20, 40, 60)); air.Freeze(); d.DrawEllipse(air, null, cpu.P(full / 2, sy / 2, 0), wide * 0.55, tall * 0.55);
                Board(d, cpu, -pad, -pad, full + pad, sy + pad, 0, 0, full, sy); cells = new List<Cell>(); pipes.Clear(); int at = 0; Pen etch = Stroke(DC.FromArgb(104, 116, 146), 1, false);
                if (hub)   // desktop Ryzen: a separate chip handles memory and I/O, and every CCD talks to it
                {
                    double hx = sx + 1.0, hy0 = 0.35, hy1 = sy - 0.35;
                    for (int g = 0; g < 2; g++) for (int n = 0; n < 5; n++) { double y = g * (rows + gap) + rows * (0.18 + 0.16 * n), to = hy0 + (hy1 - hy0) * (0.1 + 0.09 * (g * 5 + n)), bend = sx + 0.36 + (g == 0 ? n : 4 - n) * 0.09; double[] p = { sx + 0.1, y, bend, y, bend, to, hx, to }; pipes.Add(new Pipe { P = p, Group = g, Phase = (g * 5 + n) * 0.37 }); Pen q = Stroke(DC.FromArgb(70, 150, 136), 1.3, false); for (int s = 0; s < 6; s += 2) d.DrawLine(q, cpu.P(p[s], p[s + 1], -0.18), cpu.P(p[s + 2], p[s + 3], -0.18)); }
                    Silicon(d, cpu, hx, hy0, sx + 2.5, hy1, 0.02); for (int n = 1; n < 6; n++) { double y = hy0 + (hy1 - hy0) * n / 6; d.DrawLine(etch, cpu.P(hx + 0.12, y, 0.02), cpu.P(hx + 0.62, y, 0.02)); } d.DrawLine(etch, cpu.P(hx + 0.75, hy0 + 0.15, 0.02), cpu.P(hx + 0.75, hy1 - 0.15, 0.02));
                    Etched(d, cpu, "MEMORY + I/O", hx + 0.98, hy1 - 0.3, 0.02, Math.Max(8, u * 0.17), Fill(DC.FromArgb(186, 198, 224), 255));
                }
                for (int i = 0; i < k.Count; i++)
                {
                    double x = i % across * (cols + gap), y = i / across * (rows + gap); Silicon(d, cpu, x - 0.12, y - 0.12, x + cols + 0.06, y + rows + 0.06, 0);
                    for (int c = 1; c < cols; c++) d.DrawLine(etch, cpu.P(x + c - 0.03, y - 0.04, 0), cpu.P(x + c - 0.03, y + rows - 0.02, 0)); for (int c = 1; c < rows; c++) d.DrawLine(etch, cpu.P(x - 0.04, y + c - 0.03, 0), cpu.P(x + cols - 0.02, y + c - 0.03, 0));
                    for (int c = 0; c < k[i].C.Count; c++) cells.Add(new Cell { Core = k[i].C[c], X = x + c % cols, Y = y + c / cols, Group = i, At = at++, Name = Make(CoreName(k[i], k[i].C[c]), Math.Max(9, u * 0.165), Fill(DC.FromArgb(9, 11, 16), 225), true) });
                }
                cells = cells.OrderBy(c => c.X + c.Y).ToList();
            }
            Bake(board, new Rect(z), false);
        }
        using (DrawingContext d = Layer()) { } live = Last; digits.Clear(); clocks.Clear();
        double t = Math.Max(0.62, Math.Min(1.05, z.Width / 1180)), rx = z.Width * 0.70, rw = z.Width - rx - m, top = 26 + 100 * t; Rect card = new Rect(rx, top, rw, Math.Max(60, tall - top - 84));
        if (same) Add(face); else { using (DrawingContext d = Layer()) Card(d, card); face = Last; Rect fb = face.ContentBounds; if (!fb.IsEmpty) { fb.Inflate(4, 4); fb.Intersect(new Rect(z)); if (!fb.IsEmpty) Bake(face, fb, false); } } using (DrawingContext d = Layer()) { } chip = Last;
        using (DrawingContext d = Layer())
        {
            Put(d, Cpu[1], m, 26, 14 * t + 1, Muted, true, 0); Put(d, Cpu[0], m, 26 + 60 * t, 58 * t, Text, true, 0); Put(d, Cpu[2], m, 26 + 84 * t, 14 * t + 1, Muted, false, 0);
            if (k.Count == 2)
            {
                Put(d, k[0].Name + ", " + k[0].Use.ToString("0") + "% busy", wide, 26, 15 * t + 1, Fill(Tints[0], 255), true, 2); Put(d, Under(k[0]), wide, 26 + 21 * t, 13 * t + 1, Muted, false, 2);
                Put(d, k[1].Name + ", " + k[1].Use.ToString("0") + "% busy", m, tall - 24 * t, 15 * t + 1, Fill(Tints[1], 255), true, 0); Put(d, Under(k[1]), m, tall - 3, 13 * t + 1, Muted, false, 0);
            }
            Put(d, Gpu[1], rx, 26, 14 * t + 1, Muted, true, 0); Put(d, Gpu[0], rx, 26 + 60 * t, 58 * t, Text, true, 0); Put(d, Gpu[2].Split(new[] { ", hot" }, StringSplitOptions.None)[0] + (GpuMhz.Length > 0 ? ", " + GpuMhz : ""), rx, 26 + 84 * t, 14 * t + 1, Muted, false, 0);
            double lx = rx; string[] n = { "Core ", "Memory ", "Hot spot " }; double[] v = { D.GpuT, D.MemT, D.HotT }; for (int i = 0; i < 3; i++) if (!double.IsNaN(v[i])) { string s = n[i] + Deg(v[i]); Brush b = Fill(GpuTints[i], 255); Put(d, s, lx, tall - 62, 12.5, b, true, 0); lx += Make(s, 12.5, b, true).Width + 16; }
            Put(d, Middle[0], rx, tall - 20, 30 * t, Text, true, 0); double after = Make(Middle[0], 30 * t, Text, true).Width + 10; Put(d, Middle[1], rx + after, tall - 20, 13 * t + 1, Muted, false, 0); Put(d, Middle[2], rx, tall - 1, 13 * t + 1, Muted, false, 0);
        }
        if (ridge > 0) Temps(new Rect(m, z.Height - ridge, z.Width - 2 * m, ridge - 4), Tints[0], GpuTints[0], GpuTints[2], DC.FromArgb(44, 50, 66), Muted);
        Paint(0);
    }
    static readonly DC[] GpuTints = { DC.FromArgb(150, 132, 255), DC.FromArgb(214, 150, 226), DC.FromArgb(255, 146, 92) };
    static string Under(Cluster k) { return (k.Temp.HasValue ? k.Temp.Value.ToString("0") + " °C, " : "") + k.Detail; }

    static Heat[] Make(DC tint)
    {
        return Enumerable.Range(0, Heats + 1).Select(n =>
        {
            double v = n / (double)Heats; DC c = Mix(Mix(tint, Dark, 0.3 * (1 - Math.Min(1, v * 3))), Warm, Math.Max(0, (v - 0.45) / 0.55) * 0.85), hot = Mix(c, White, 0.38);
            RadialGradientBrush g = new RadialGradientBrush(Hue((byte)(30 + 190 * v), c.R, c.G, c.B), Hue(0, c.R, c.G, c.B)); g.Freeze();
            return new Heat { Top = Fade(hot, c, 55), Left = Fade(Mix(c, Dark, 0.22), Mix(c, Dark, 0.72), 90), Right = Fade(Mix(c, Dark, 0.46), Mix(c, Dark, 0.84), 90), Glow = g };
        }).ToArray();
    }
    static void Etched(DrawingContext d, Iso i, string s, double x, double y, double z, double size, Brush b)   // text lying on the chip, running away from the viewer
    {
        FormattedText f = Make(s, size, b, true); Point p = i.P(x, y, z); d.PushTransform(new MatrixTransform(0.866, -0.5, 0.866, 0.5, p.X, p.Y)); d.DrawText(f, new Point(0, 0)); d.Pop();
    }

    // the graphics chip: one big die that lights up tile by tile, with memory chips around it
    void Card(DrawingContext d, Rect r)
    {
        const double w = 6.4, h = 5.2; gpu.U = Math.Min(r.Width / ((w + h) * 0.866), r.Height / ((w + h) * 0.5 + 0.7)); gpu.X = r.X + h * gpu.U * 0.866 + Math.Max(0, (r.Width - (w + h) * 0.866 * gpu.U) / 2); gpu.Y = r.Y + 0.25 * gpu.U + Math.Max(0, (r.Height - ((w + h) * 0.5 + 0.7) * gpu.U) / 2);
        Board(d, gpu, 0, 0, w, h, 1.7, 1.1, 4.7, 4.1); Brush top = Fade(DC.FromArgb(58, 60, 74), DC.FromArgb(34, 36, 46), 50), left = Solid(30, 31, 40), right = Solid(21, 22, 29); Pen mark = Stroke(Mix(GpuTints[1], Dark, 0.15), 2, true);
        for (int s = 0; s < 2; s++) for (int n = 0; n < 3; n++) { double x = s == 0 ? 0.62 : 4.98, y = 0.75 + n * 1.25; Box(d, gpu, x, y, x + 0.78, y + 0.98, -0.18, 0.06, top, left, right); Edge(d, gpu, x, y, x + 0.78, y + 0.98, 0.06, 0.3); d.DrawLine(mark, gpu.P(x + 0.16, y + 0.2, 0.06), gpu.P(x + 0.16, y + 0.78, 0.06)); }
        Silicon(d, gpu, 1.62, 1.02, 4.78, 4.18, -0.02); Silicon(d, gpu, 1.8, 1.2, 4.6, 4.0, 0.16);
    }

    protected override void Tick(double dt) { time += dt; Paint(dt); }
    void Paint(double dt)
    {
        if (live == null || cells == null) return; Glide(ref aim, ref shown, Model.Cores.Select(c => c.Use).ToArray(), dt, 9); Glide(ref gpuAim, ref gpuShown, new[] { D.GpuUse }, dt, 8); double u = cpu.U;
        using (DrawingContext d = live.RenderOpen())
        {
            if (flow == null || flow.Length != pipes.Count) flow = pipes.Select(p => p.Phase % 1).ToArray(); int each = 0;
            foreach (Pipe p in pipes)   // data on its way to the memory and I/O chip, faster when that half of the processor is busier
            {
                double use = Model.Clusters[p.Group].Use, l1 = p.P[2] - p.P[0], l2 = Math.Abs(p.P[5] - p.P[3]), l3 = p.P[6] - p.P[4], all = l1 + l2 + l3; Brush b = Fill(Mix(Tints[p.Group], White, 0.5), 255); if (dt < 1) flow[each] = (flow[each] + dt * (0.22 + use / 64)) % 1; double go = flow[each++] * all;   // moved step by step, so a change in load changes the speed and never the place
                double x, y; if (go < l1) { x = p.P[0] + go; y = p.P[1]; } else if (go < l1 + l2) { x = p.P[2]; y = p.P[3] + (p.P[5] - p.P[3]) * (go - l1) / l2; } else { x = p.P[4] + go - l1 - l2; y = p.P[5]; } d.DrawEllipse(b, null, cpu.P(x, y, -0.18), Math.Max(1.6, u * 0.035), Math.Max(1.2, u * 0.026));
            }
            Pen low = Faint(0.2), mid = Faint(0.35);
            foreach (Cell c in cells)
            {
                double v = shown[Math.Min(c.Core.Number, shown.Length - 1)], h = 0.12 + v / 100 * 1.25; Heat k = heats[c.Group][Math.Max(0, Math.Min(Heats, (int)Math.Round(v / 100 * Heats)))]; double x0 = c.X + 0.07, y0 = c.Y + 0.07, x1 = c.X + 0.87, y1 = c.Y + 0.87;
                d.DrawEllipse(k.Glow, null, cpu.P(c.X + 0.47, c.Y + 0.47, 0), u * 1.05, u * 0.6); Box(d, cpu, x0, y0, x1, y1, 0, h, k.Top, k.Left, k.Right);
                for (double s = 0.2; s < h - 0.06; s += 0.2) { d.DrawLine(low, cpu.P(x0, y1, s), cpu.P(x1, y1, s)); d.DrawLine(low, cpu.P(x1, y0, s), cpu.P(x1, y1, s)); }   // layers in the side of the block
                Edge(d, cpu, x0, y0, x1, y1, h, 0.75); d.DrawLine(mid, cpu.P(x1, y1, h), cpu.P(x1, y1, 0)); d.DrawGeometry(null, mid, cpu.Top(x0 + 0.09, y0 + 0.09, x1 - 0.09, y1 - 0.09, h));
                if (u < 38) { if (u > 20) { Point m = cpu.P(c.X + 0.47, c.Y + 0.47, h); d.DrawText(c.Name, new Point(Math.Round(m.X - c.Name.Width / 2), Math.Round(m.Y - c.Name.Height / 2))); } continue; }
                int n = (int)Math.Round(v), g10 = (int)Math.Round(c.Core.Clock / 100); FormattedText t, g = null; if (!digits.TryGetValue(n, out t)) digits[n] = t = Make(n + "%", u * 0.21, Ink, true); if (g10 > 0 && !clocks.TryGetValue(g10, out g)) clocks[g10] = g = Make((g10 / 10.0).ToString("0.0") + " GHz", u * 0.13, Ink, true);
                Point p = cpu.P(c.X + 0.47, c.Y + 0.47, h); double y = p.Y - t.Height * 0.46 - (g == null ? 0 : u * 0.02); d.DrawText(t, new Point(Math.Round(p.X - t.Width / 2), Math.Round(y))); d.DrawText(c.Name, new Point(Math.Round(p.X - c.Name.Width / 2), Math.Round(y - c.Name.Height * 0.74))); if (g != null) d.DrawText(g, new Point(Math.Round(p.X - g.Width / 2), Math.Round(y + t.Height * 0.82)));
            }
        }
        if (tiles == null)
        {
            tiles = Enumerable.Range(0, Heats + 1).Select(n => Fill(Mix(Mix(DC.FromArgb(44, 48, 66), Violet, Math.Min(1, n / 12.0)), White, Math.Max(0, (n - 12) / 8.0) * 0.45), 255)).ToArray();
            tileOrder = new int[Tiles * Tiles]; int[] near = Enumerable.Range(0, Tiles * Tiles).OrderBy(n => Math.Pow(n % Tiles - 2.4, 2) + Math.Pow(n / Tiles - 2.6, 2)).ToArray(); for (int n = 0; n < near.Length; n++) tileOrder[near[n]] = n;
        }
        using (DrawingContext d = chip.RenderOpen())
        {
            double use = Math.Max(0, Math.Min(100, gpuShown[0])), lit = use / 100 * Tiles * Tiles, step = 2.6 / Tiles; double heat = double.IsNaN(D.HotT) ? 0 : Math.Max(0, Math.Min(1, (D.HotT - 45) / 50)); DC glow = Mix(Violet, GpuTints[2], heat);
            RadialGradientBrush g = new RadialGradientBrush(Hue((byte)(30 + use * 1.3), glow.R, glow.G, glow.B), Hue(0, glow.R, glow.G, glow.B)); g.Freeze(); d.DrawEllipse(g, null, gpu.P(3.2, 2.6, 0.16), gpu.U * 3.4, gpu.U * 1.95);
            for (int n = 0; n < Tiles * Tiles; n++)
            {
                double on = Math.Max(0, Math.Min(1, lit - tileOrder[n])), wave = on * (0.82 + 0.18 * Math.Sin(time * 3 + tileOrder[n] * 0.9)), x = 1.9 + n % Tiles * step, y = 1.3 + n / Tiles * step; d.DrawGeometry(tiles[(int)Math.Round(wave * Heats)], null, gpu.Top(x + 0.03, y + 0.03, x + step - 0.03, y + step - 0.03, 0.16 + on * 0.05));
            }
        }
    }
}
