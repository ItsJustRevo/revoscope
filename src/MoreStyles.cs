// RevoScope - three more Live page styles: Night city, Reactor and Retro terminal.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using DC = System.Drawing.Color;

// every core is a tower whose windows light up as it works, the graphics card is the skyscraper, and traffic speeds up with the load
class CityView : LiveView
{
    static readonly DC[] Tints = { DC.FromArgb(255, 206, 120), DC.FromArgb(124, 214, 255), DC.FromArgb(255, 160, 190), DC.FromArgb(160, 230, 170), DC.FromArgb(200, 170, 255), DC.FromArgb(255, 180, 120), DC.FromArgb(150, 200, 255), DC.FromArgb(230, 220, 150) };
    static readonly DC Big = DC.FromArgb(206, 160, 255);
    class Tower { public CoreInfo Core; public Rect R; public int Cols, Rows, Group; int[] order; public int[] Order { get { if (order == null) { Random r = new Random(Cols * 31 + Rows); order = Enumerable.Range(0, Cols * Rows).OrderBy(n => r.Next()).ToArray(); } return order; } } }
    List<Tower> towers; Tower gpu; DrawingVisual town, lights, cars; Size townAt; List<Cluster> townOf; string townShape; double[] aim, shown; double time, road, ground, wide;

    static Brush Down(DC a, DC b) { LinearGradientBrush g = new LinearGradientBrush(Hue(a.R, a.G, a.B), Hue(b.R, b.G, b.B), 90); g.Freeze(); return g; }
    static Rect Window(Tower t, int n) { double w = t.R.Width / (t.Cols + 0.5), h = t.R.Height / (t.Rows + 0.8); return new Rect(t.R.X + w * (n % t.Cols + 0.42), t.R.Y + h * (n / t.Cols + 0.7), w * 0.62, h * 0.52); }
    static void Body(DrawingContext d, Tower t, DC tint)
    {
        d.DrawRectangle(Down(Mix(DC.FromArgb(30, 38, 66), tint, 0.10), DC.FromArgb(16, 21, 40)), null, t.R); d.DrawRectangle(Fill(DC.FromArgb(0, 0, 0), 90), null, new Rect(t.R.Right - t.R.Width * 0.16, t.R.Y, t.R.Width * 0.16, t.R.Height)); d.DrawRectangle(Fill(Mix(tint, DC.FromArgb(40, 50, 84), 0.45), 255), null, new Rect(t.R.X - 2, t.R.Y - 3, t.R.Width + 4, 4));
        StreamGeometry g = new StreamGeometry(); using (StreamGeometryContext c = g.Open()) for (int n = 0; n < t.Cols * t.Rows; n++) Add(c, Window(t, n)); g.Freeze(); d.DrawGeometry(Solid(38, 47, 78), null, g);
    }
    static void Add(StreamGeometryContext c, Rect r) { c.BeginFigure(r.TopLeft, true, true); c.LineTo(r.TopRight, false, false); c.LineTo(r.BottomRight, false, false); c.LineTo(r.BottomLeft, false, false); }

    protected override void Draw(Size z)
    {
        double foot = z.Height > 460 ? Math.Min(150, z.Height * 0.22) : 0, m = 26, h = z.Height - foot, q = Math.Max(0.62, Math.Min(1.05, z.Width / 1180)), sky = 26 + 104 * q; ground = h - 96; road = h - 28; wide = z.Width; List<Cluster> k = Model.Clusters;
        string form = string.Join(",", k.Select(c => c.Name + c.C.Count)); bool same = town != null && townAt == z && ReferenceEquals(townOf, k) && townShape == form; townAt = z; townOf = k; townShape = form;
        if (same) Add(town); else
        {
            using (DrawingContext d = Layer())
            {
                town = Last;
                d.DrawRectangle(Back, null, new Rect(z)); d.DrawRectangle(Skin.Grounded ? Down(Skin.Back, Mix(Skin.Panel, Skin.Line, 0.7)) : Down(DC.FromArgb(9, 13, 30), DC.FromArgb(58, 44, 88)), null, new Rect(0, 0, z.Width, ground + 1));
                for (int i = 0; i < 80; i++) d.DrawEllipse(Fill(DC.FromArgb(210, 220, 255), (byte)(50 + i * 37 % 150)), null, new Point(i * 397 % 1213 / 1213.0 * z.Width, i * 211 % 487 / 487.0 * ground * 0.6), 0.9, 0.9);
                Point moon = new Point(z.Width * 0.64, 50 * q + 14); RadialGradientBrush halo = new RadialGradientBrush(Hue(90, 220, 226, 255), Hue(0, 120, 130, 200)); halo.Freeze(); d.DrawEllipse(halo, null, moon, 90 * q, 90 * q); d.DrawEllipse(Solid(232, 234, 246), null, moon, 24 * q, 24 * q); d.DrawEllipse(Solid(208, 212, 230), null, new Point(moon.X - 7 * q, moon.Y - 5 * q), 6 * q, 6 * q); d.DrawEllipse(Solid(212, 216, 233), null, new Point(moon.X + 8 * q, moon.Y + 7 * q), 4 * q, 4 * q);
                for (double x = -10; x < z.Width; ) { int s = (int)(x * 7 + 900); double w = 34 + s % 41, t = (ground - sky) * (0.18 + s % 53 / 53.0 * 0.32); d.DrawRectangle(Skin.Grounded ? Fill(Skin.Panel, 255) : Solid(28, 29, 58), null, new Rect(x, ground - t, w, t)); x += w + 3; }   // the far side of town
                int all = k.Sum(c => c.C.Count); double span = z.Width * 0.77 - m, park = 30, slot = (span - park * (k.Count - 1)) / all, tw = slot * 0.80, at = m; towers = new List<Tower>(); int seen = 0;
                for (int i = 0; i < k.Count; i++) { foreach (CoreInfo c in k[i].C) { double t = (ground - sky - 26) * (0.62 + seen * 37 % 11 / 11.0 * 0.38); int cols = Math.Max(2, (int)(tw / 11)), rows = Math.Max(4, (int)(t / 14)); Tower b = new Tower { Core = c, Group = i, Cols = cols, Rows = rows, R = new Rect(at + slot * 0.1, ground - t, tw, t) }; towers.Add(b); Body(d, b, Tints[i % Tints.Length]); at += slot; seen++; } at += park; }
                double gx = z.Width * 0.77 + 26, gw = Math.Min(150, z.Width - gx - m), gh = ground - sky - 22; gx += (z.Width - m - gx - gw) / 2; int gc = Math.Max(4, (int)(gw / 12)), gr = Math.Max(5, (int)(gh / 12)); gpu = new Tower { Cols = gc, Rows = gr, R = new Rect(gx, ground - gh, gw, gh) }; Body(d, gpu, Big); d.DrawRectangle(Solid(96, 100, 140), null, new Rect(gx + gw / 2 - 1.5, ground - gh - 20, 3, 18));
                d.DrawRectangle(Down(DC.FromArgb(14, 17, 32), DC.FromArgb(9, 11, 22)), null, new Rect(0, ground, z.Width, h - ground)); d.DrawRectangle(Solid(24, 28, 46), null, new Rect(0, road - 13, z.Width, 26)); Pen dash = new Pen(Solid(92, 98, 130), 1.4) { DashStyle = new DashStyle(new double[] { 9, 9 }, 0) }; dash.Freeze(); d.DrawLine(dash, new Point(0, road), new Point(z.Width, road));
            }
            Bake(town, new Rect(z), false);
        }
        using (DrawingContext d = Layer()) { } lights = Last; using (DrawingContext d = Layer()) { } cars = Last;   // the town is baked once; the lights and cars are plain DrawingVisuals
        using (DrawingContext d = Layer())
        {
            Put(d, Cpu[1], m, 26, 14 * q + 1, Muted, true, 0); Put(d, Cpu[0], m, 26 + 60 * q, 58 * q, Text, true, 0); Put(d, Cpu[2], m, 26 + 84 * q, 14 * q + 1, Muted, false, 0); double r = z.Width - m;
            Put(d, Gpu[1], r, 26, 14 * q + 1, Muted, true, 2); Put(d, Gpu[0], r, 26 + 60 * q, 58 * q, Text, true, 2); Put(d, Gpu[2], r, 26 + 84 * q, 14 * q + 1, Muted, false, 2);
            double cx = z.Width * 0.42; Put(d, Middle[0], cx, 26 + 52 * q, 50 * q, Text, true, 1); Put(d, Middle[1], cx, 26 + 74 * q, 13 * q + 1, Muted, false, 1); Put(d, Middle[2], cx, 26 + 92 * q, 13 * q + 1, Fill(Skin.Accent, 255), false, 1);
            foreach (Tower t in towers) { double x = t.R.X + t.R.Width / 2; if (t.R.Width > 17) { Put(d, CoreName(k[t.Group], t.Core), x, ground + 14, 11.5, Fill(Tints[t.Group % Tints.Length], 255), true, 1); Put(d, t.Core.Use.ToString("0") + (t.R.Width > 28 ? "%" : ""), x, t.R.Y - 9, 12, Text, true, 1); if (t.R.Width > 24) Put(d, Clock1(t.Core, t.R.Width > 38), x, ground + 28, 11, Muted, false, 1); } }
            Put(d, "GPU " + (double.IsNaN(D.GpuUse) ? "" : D.GpuUse.ToString("0") + "%"), gpu.R.X + gpu.R.Width / 2, ground + 14, 12, Fill(Big, 255), true, 1); Put(d, GpuMhz, gpu.R.X + gpu.R.Width / 2, ground + 28, 11, Muted, false, 1);
            for (int i = 0; i < k.Count; i++) { Tower a = towers.First(t => t.Group == i), b = towers.Last(t => t.Group == i); Put(d, k[i].Name + ", " + k[i].Use.ToString("0") + "% busy" + (k[i].Temp.HasValue ? ", " + k[i].Temp.Value.ToString("0") + " °C" : ""), (a.R.X + b.R.Right) / 2, ground + 46, 12, Muted, false, 1); }
        }
        if (foot > 0) Temps(new Rect(m, h + 2, z.Width - 2 * m, foot - 6), Tints[1], Big, DC.FromArgb(255, 132, 104), Skin.Line, Muted); Paint(0);
    }

    protected override void Tick(double dt) { time += dt; Paint(dt); }
    void Paint(double dt)
    {
        if (lights == null || towers == null) return; double[] goal = towers.Select(t => t.Core.Use).Concat(new[] { D.GpuUse }).ToArray(); Glide(ref aim, ref shown, goal, dt, 8); int[] now = shown.Select((v, i) => { Tower t = i == towers.Count ? gpu : towers[i]; int all = t.Cols * t.Rows; return Math.Min(all, (int)Math.Ceiling(v / 100 * all)); }).ToArray(); bool change = dt <= 0 || lit == null || !lit.SequenceEqual(now); lit = now;
        if (change) using (DrawingContext d = lights.RenderOpen())
        {
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, wide, ground));   // keeps the picture the same size and on whole pixels
            for (int g = 0; g <= Model.Clusters.Count; g++)
            {
                bool big = g == Model.Clusters.Count; StreamGeometry s = new StreamGeometry();
                using (StreamGeometryContext c = s.Open()) for (int i = 0; i <= towers.Count; i++) { Tower t = i == towers.Count ? gpu : towers[i]; if (i == towers.Count ? !big : big || t.Group != g) continue; int all = t.Cols * t.Rows, on = Math.Min(all, (int)Math.Ceiling(shown[i] / 100 * all)); for (int n = 0; n < on; n++) Add(c, Window(t, t.Order[n])); }
                s.Freeze(); d.DrawGeometry(Fill(big ? Big : Tints[g % Tints.Length], 255), null, s);
            }
        }
        using (DrawingContext d = cars.RenderOpen())
        {
            double hot = double.IsNaN(D.HotT) ? 0 : Math.Max(0, Math.Min(1, (D.HotT - 50) / 45)); DC lamp = Mix(DC.FromArgb(120, 230, 160), DC.FromArgb(255, 84, 72), hot); Point p = new Point(gpu.R.X + gpu.R.Width / 2, gpu.R.Y - 22); double beat = 0.55 + 0.45 * Math.Sin(time * 2.2); d.DrawEllipse(Fill(lamp, (byte)(70 * beat)), null, p, 11, 11); d.DrawEllipse(Fill(lamp, 255), null, p, 3.6, 3.6);   // the light on the roof goes from green to red with the hot spot
            travel += dt < 1 ? dt * (40 + Model.Use * 5) : 0;
            for (int i = 0; i < 16; i++) { bool right = i % 2 == 0; double run = (travel * (0.8 + i % 5 * 0.12) + i * 173.0) % (wide + 80) - 40, x = right ? run : wide - run, y = road + (right ? 7 : -7), tail = right ? -1 : 1; d.DrawRoundedRectangle(Solid(58, 66, 98), null, new Rect(x - 9, y - 3, 18, 6), 2, 2); d.DrawRectangle(Fill(DC.FromArgb(255, 240, 200), 235), null, new Rect(x - tail * 9 - 1.5, y - 2, 3, 4)); d.DrawRectangle(Fill(DC.FromArgb(255, 70, 70), 220), null, new Rect(x + tail * 9 - 1.5, y - 2, 3, 4)); d.DrawRectangle(Fill(DC.FromArgb(255, 240, 200), 40), null, right ? new Rect(x + 11, y - 2.5, 26, 5) : new Rect(x - 37, y - 2.5, 26, 5)); }
        }
    }
    double travel; int[] lit;
}

// cores are fuel rods in a glowing pool, the graphics card is a plasma ring
class ReactorView : LiveView
{
    static readonly DC[] Tints = { DC.FromArgb(92, 226, 255), DC.FromArgb(120, 255, 190), DC.FromArgb(140, 170, 255), DC.FromArgb(255, 190, 120), DC.FromArgb(230, 150, 255), DC.FromArgb(255, 240, 140), DC.FromArgb(150, 220, 255), DC.FromArgb(255, 160, 170) };
    static readonly DC Hot = DC.FromArgb(255, 150, 84), White = DC.FromArgb(255, 255, 255), Plasma = DC.FromArgb(176, 128, 255);
    class Rod { public CoreInfo Core; public Rect R; public int Group; }
    Brush emberMade; Brush ember { get { return emberMade ?? (emberMade = Rounded(DC.FromArgb(255, 138, 56))); } } double[] rise; List<Rod> rods; Rect pool;
    static Brush Rounded(DC t) { DC a = Mix(t, DC.FromArgb(255, 250, 220), 0.75), b = Mix(t, DC.FromArgb(60, 14, 6), 0.45); LinearGradientBrush f = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Hue(b.R, b.G, b.B), 0), new GradientStop(Hue(a.R, a.G, a.B), 0.42), new GradientStop(Hue(t.R, t.G, t.B), 0.62), new GradientStop(Hue(b.R, b.G, b.B), 1) }, 0); f.Freeze(); return f; } DrawingVisual live; double[] aim, shown; double time, turn; Point ring; double radius; Brush[] fills, halos;

    protected override void Draw(Size z)
    {
        double foot = z.Height > 460 ? Math.Min(150, z.Height * 0.22) : 0, m = 26, h = z.Height - foot, q = Math.Max(0.62, Math.Min(1.05, z.Width / 1180)); List<Cluster> k = Model.Clusters; int all = k.Sum(c => c.C.Count), lanes = all > 24 ? k.Count : 1;
        double top = 26 + 100 * q; pool = new Rect(m, top, z.Width * 0.64 - m, h - top - 8); double rx = z.Width * 0.64 + 24; rods = new List<Rod>();
        if (fills == null || fills.Length != k.Count) { fills = new Brush[k.Count]; halos = new Brush[k.Count]; for (int i = 0; i < k.Count; i++) { DC t = Tints[i % Tints.Length], a = Mix(t, White, 0.7), b = Mix(t, DC.FromArgb(4, 20, 34), 0.35); LinearGradientBrush f = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Hue(b.R, b.G, b.B), 0), new GradientStop(Hue(a.R, a.G, a.B), 0.42), new GradientStop(Hue(t.R, t.G, t.B), 0.62), new GradientStop(Hue(b.R, b.G, b.B), 1) }, 0); f.Freeze(); fills[i] = f; RadialGradientBrush g = new RadialGradientBrush(Hue(200, t.R, t.G, t.B), Hue(0, t.R, t.G, t.B)); g.Freeze(); halos[i] = g; } }
        using (DrawingContext d = Layer())
        {
            d.DrawRectangle(Back, null, new Rect(z)); DC deep = Skin.Back, light = Mix(Skin.Panel, Skin.Line, 0.8); LinearGradientBrush water = Skin.Grounded ? new LinearGradientBrush(Hue(light.R, light.G, light.B), Hue(deep.R, deep.G, deep.B), 90) : new LinearGradientBrush(Hue(10, 52, 74), Hue(4, 18, 30), 90); water.Freeze(); d.DrawRoundedRectangle(Solid(50, 84, 100), null, new Rect(pool.X - 3, pool.Y - 3, pool.Width + 6, pool.Height + 6), 10, 10); d.DrawRoundedRectangle(water, null, pool, 8, 8);
            Pen tile = Stroke(DC.FromArgb(14, 60, 82), 1, false); for (double x = pool.X + 44; x < pool.Right; x += 44) d.DrawLine(tile, new Point(x, pool.Y + 2), new Point(x, pool.Bottom - 2)); for (double y = pool.Y + 44; y < pool.Bottom; y += 44) d.DrawLine(tile, new Point(pool.X + 2, y), new Point(pool.Right - 2, y));
            double lane = pool.Height / lanes, gap = 26;
            for (int l = 0; l < lanes; l++)
            {
                int[] mine = lanes == 1 ? Enumerable.Range(0, k.Count).ToArray() : new[] { l }; int n = mine.Sum(i => k[i].C.Count); double slot = (pool.Width - 36 - gap * (mine.Length - 1)) / n, w = Math.Min(34, slot * 0.62), at = pool.X + 18, y0 = pool.Y + l * lane + 46, y1 = pool.Y + (l + 1) * lane - 58; if (y1 - y0 < 10) y1 = y0 + 10;
                foreach (int i in mine)
                {
                    Put(d, k[i].Name + ", " + k[i].Use.ToString("0") + "% busy" + (k[i].Temp.HasValue ? ", " + k[i].Temp.Value.ToString("0") + " °C" : ""), at + slot * k[i].C.Count / 2, pool.Y + l * lane + 22, 12.5, Fill(Tints[i % Tints.Length], 255), true, 1);
                    foreach (CoreInfo c in k[i].C)
                    {
                        Rect r = new Rect(at + (slot - w) / 2, y0, w, y1 - y0); rods.Add(new Rod { Core = c, Group = i, R = r }); at += slot; d.DrawRoundedRectangle(Fill(DC.FromArgb(2, 10, 18), 200), Stroke(DC.FromArgb(58, 108, 128), 1.2, false), r, w / 2, w / 2);
                        d.DrawRoundedRectangle(Solid(118, 142, 154), null, new Rect(r.X - 2, r.Bottom - 4, w + 4, 9), 2, 2); d.DrawRoundedRectangle(Solid(118, 142, 154), null, new Rect(r.X - 2, r.Y - 5, w + 4, 9), 2, 2);
                        if (slot > 17) Put(d, CoreName(k[i], c), r.X + w / 2, r.Bottom + 20, 11.5, Muted, true, 1); if (slot > 24) Put(d, c.Use.ToString("0") + "%", r.X + w / 2, r.Bottom + 34, 12, Text, true, 1); if (slot > 24) Put(d, Clock1(c, slot > 44), r.X + w / 2, r.Bottom + 48, 11, Muted, false, 1);
                    }
                    at += gap;
                }
            }
            radius = Math.Max(40, Math.Min((z.Width - rx - m) / 2 - 8, (h - top - 74) / 2)); ring = new Point(rx + (z.Width - m - rx) / 2, top + radius + 4); d.DrawEllipse(Solid(8, 24, 34), Stroke(DC.FromArgb(44, 84, 104), 2, false), ring, radius, radius); d.DrawEllipse(null, Stroke(DC.FromArgb(24, 58, 76), radius * 0.16, false), ring, radius * 0.84, radius * 0.84); d.DrawEllipse(Solid(5, 14, 22), Stroke(DC.FromArgb(44, 84, 104), 1.5, false), ring, radius * 0.7, radius * 0.7);
        }
        using (DrawingContext d = Layer()) { } live = Last;
        using (DrawingContext d = Layer())
        {
            Put(d, Cpu[1], m, 26, 14 * q + 1, Muted, true, 0); Put(d, Cpu[0], m, 26 + 60 * q, 58 * q, Text, true, 0); Put(d, Cpu[2], m, 26 + 84 * q, 14 * q + 1, Muted, false, 0); double cx = z.Width * 0.46;
            Put(d, Middle[0], cx, 26 + 52 * q, 46 * q, Text, true, 1); Put(d, Middle[1], cx, 26 + 73 * q, 13 * q + 1, Muted, false, 1); Put(d, Middle[2], cx, 26 + 91 * q, 13 * q + 1, Fill(Skin.Accent, 255), false, 1);
            Put(d, Gpu[1], ring.X, 40, 15 * q + 1, Muted, true, 1); Put(d, Head, ring.X, 62, 13, Fill(Skin.Accent, 255), true, 1);
            Put(d, Gpu[0], ring.X, ring.Y + radius * 0.10, radius * 0.42, Text, true, 1); Put(d, double.IsNaN(D.GpuUse) ? "" : D.GpuUse.ToString("0") + "% busy", ring.X, ring.Y + radius * 0.30, Math.Max(11, radius * 0.11), Muted, false, 1);
            double y = ring.Y + radius + 26; string t = (double.IsNaN(D.HotT) ? "" : "Hot spot " + Deg(D.HotT) + "    ") + (double.IsNaN(D.MemT) ? "" : "Memory " + Deg(D.MemT)); Put(d, t, ring.X, y, 13.5, Text, true, 1); LiveCard p = Cards.FirstOrDefault(c => c.Title == "GPU Power"), v = Cards.FirstOrDefault(c => c.Title == "Video Memory"); Put(d, (p == null ? "" : Hub.Format(p.Type, p.Now) + "    ") + (GpuMhz.Length > 0 ? GpuMhz + "    " : "") + (v == null || !v.Now.HasValue ? "" : (v.Now.Value / 1024).ToString("0.0") + " GB VRAM"), ring.X, y + 20, 12.5, Muted, false, 1);
        }
        if (foot > 0) Temps(new Rect(m, h + 2, z.Width - 2 * m, foot - 6), Tints[0], Plasma, Hot, Skin.Line, Muted); Paint(0);
    }

    readonly Dictionary<Brush, Brush[]> dims = new Dictionary<Brush, Brush[]>();   // the same brush at 65 strengths, kept, because a layer for every one costs the graphics card a lot
    Brush Dim(Brush b, double o) { Brush[] l; if (!dims.TryGetValue(b, out l)) { if (dims.Count > 40) dims.Clear(); dims[b] = l = new Brush[65]; } int n = Math.Max(0, Math.Min(64, (int)Math.Round(o * 64))); if (l[n] == null) { Brush c = b.Clone(); c.Opacity = n / 64.0; c.Freeze(); l[n] = c; } return l[n]; }
    static Point On(Point c, double r, double a) { return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)); }
    protected override void Tick(double dt) { time += dt; Paint(dt); }
    void Paint(double dt)
    {
        if (live == null || rods == null) return; Glide(ref aim, ref shown, rods.Select(r => r.Core.Use).Concat(new[] { D.GpuUse }).ToArray(), dt, 8); double g = Math.Max(0, Math.Min(100, shown[rods.Count])); if (dt < 1) turn += dt * (0.25 + g / 45);
        using (DrawingContext d = live.RenderOpen())
        {
            d.PushClip(new RectangleGeometry(pool, 8, 8)); double glow = Math.Min(1, Model.Use / 60) * (0.9 + 0.1 * Math.Sin(time * 1.7)); RadialGradientBrush blue = new RadialGradientBrush(Hue((byte)(36 + 130 * glow), 40, 170, 255), Hue(0, 10, 60, 120)); blue.Freeze(); d.DrawEllipse(blue, null, new Point(pool.X + pool.Width / 2, pool.Bottom - pool.Height * 0.3), pool.Width * 0.62, pool.Height * 0.75);
            for (int i = 0; i < rods.Count; i++)
            {
                Rod r = rods[i]; double v = shown[i], w = r.R.Width, f = Math.Max(w * 0.8, (r.R.Height - 8) * v / 100), top = r.R.Bottom - 4 - f, cx = r.R.X + w / 2; d.DrawEllipse(Dim(halos[r.Group], 0.18 + 0.72 * Math.Min(1, v / 70)), null, new Point(cx, top + f / 2), w * 1.7, f / 2 + w * 1.3);
                d.DrawRoundedRectangle(Dim(fills[r.Group], 0.6 + 0.4 * Math.Min(1, v / 25)), null, new Rect(r.R.X + 3, top, w - 6, f), (w - 6) / 2, (w - 6) / 2);
                if (v > 60) d.DrawRoundedRectangle(Dim(ember, Math.Min(1, (v - 60) / 40)), null, new Rect(r.R.X + 3, top, w - 6, f), (w - 6) / 2, (w - 6) / 2);
                if (rise == null || rise.Length != rods.Count) rise = new double[rods.Count]; if (dt < 1) rise[i] = (rise[i] + dt * (0.16 + v / 260)) % 1000; int n = 1 + (int)(v / 18); for (int b = 0; b < n; b++) { double phase = (rise[i] + b * 0.618 + i * 0.37) % 1, y = r.R.Bottom - phase * (r.R.Bottom - pool.Y - 26), x = cx + (b % 2 == 0 ? 1 : -1) * (w / 2 + 5) + Math.Sin(time * 2 + b * 2 + i) * 3; d.DrawEllipse(null, Stroke(DC.FromArgb((int)(170 * (1 - phase)) + 20, 190, 236, 255), 1, false), new Point(x, y), 1.6 + b % 3, 1.6 + b % 3); }
            }
            d.Pop();
            const int seg = 60; double lit = g / 100 * seg; DC heat = Mix(Plasma, Hot, double.IsNaN(D.HotT) ? 0 : Math.Max(0, Math.Min(1, (D.HotT - 55) / 45))); Pen off = Stroke(DC.FromArgb(34, 72, 92), radius * 0.05, false), on = Stroke(Mix(heat, White, 0.25), radius * 0.075, false), aura = Stroke(DC.FromArgb(70, heat.R, heat.G, heat.B), radius * 0.13, false);
            for (int i = 0; i < seg; i++) { double a = -Math.PI / 2 + (i + 0.5) * 2 * Math.PI / seg; bool l = i < lit; Point p = On(ring, radius * 0.77, a), e = On(ring, radius * 0.93, a); if (l) d.DrawLine(aura, p, e); d.DrawLine(l ? on : off, p, e); }
            for (int i = 0; i < 3; i++) { double a = turn * (i == 1 ? -0.8 : 1) + i * 2.1, r = radius * (0.64 - i * 0.045); StreamGeometry s = new StreamGeometry(); using (StreamGeometryContext c = s.Open()) { c.BeginFigure(On(ring, r, a), false, false); c.ArcTo(On(ring, r, a + 1.5 + g / 100), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true); } s.Freeze(); d.DrawGeometry(null, Stroke(DC.FromArgb(90 + (int)(g * 1.4), heat.R, heat.G, heat.B), 3 - i * 0.6, true), s); }
        }
    }
}

// a green phosphor screen: block bars, big figures and a slow scan beam
class TerminalView : LiveView
{
    static readonly DC Green = DC.FromArgb(118, 255, 140), Amber = DC.FromArgb(255, 200, 84), Red = DC.FromArgb(255, 112, 92), Dim = DC.FromArgb(24, 62, 32), Cyan = DC.FromArgb(120, 230, 230);
    class Line { public CoreInfo Core; public double X, Y, W, H; } List<Line> lines; Line gpu; DrawingVisual live, beam; double[] aim, shown; double time; Size size; const int Blocks = 24;

    static void Frame2(DrawingContext d, Rect r, string title) { Pen p = Stroke(DC.FromArgb(52, 128, 66), 1.4, false); d.DrawRectangle(null, p, r); double w = Make(" " + title + " ", 13, Text, true).Width; d.DrawRectangle(Back, null, new Rect(r.X + 14, r.Y - 9, w, 18)); Put(d, " " + title + " ", r.X + 14, r.Y + 4.5, 13, Fill(Green, 255), true, 0); }

    protected override void Draw(Size z)
    {
        Family = "Consolas"; try { Screen(z); } finally { Family = null; }
        if (Foot > 0) { Family = "Consolas"; try { Temps(new Rect(34, z.Height - Foot + 6, z.Width - 68, Foot - 24), Cyan, Green, Amber, Dim, Muted); } finally { Family = null; } }
        using (DrawingContext d = Layer()) { Pen s = Stroke(DC.FromArgb(46, 0, 0, 0), 1, false); for (double y = 1.5; y < z.Height; y += 3) d.DrawLine(s, new Point(0, y), new Point(z.Width, y)); RadialGradientBrush v = new RadialGradientBrush(Hue(0, 0, 0, 0), Hue(70, 0, 0, 0)) { RadiusX = 0.8, RadiusY = 0.8 }; v.Freeze(); d.DrawRectangle(v, null, new Rect(z)); }
        using (DrawingContext d = Layer()) { } beam = Last; Paint(0);
    }
    double Foot { get { return size.Height > 460 ? Math.Min(156, size.Height * 0.24) : 0; } }

    void Screen(Size z)
    {
        size = z; double m = 20, h = z.Height - Foot, left = z.Width * 0.62; List<Cluster> k = Model.Clusters; int all = k.Sum(c => c.C.Count);
        using (DrawingContext d = Layer())
        {
            d.DrawRectangle(Back, null, new Rect(z)); Put(d, "REVOSCOPE  >  live" + (Head.Length > 0 ? "  >  " + Head : ""), m, 24, 14, Fill(Green, 255), true, 0); Put(d, DateTime.Now.ToString("HH:mm:ss"), z.Width - m, 24, 14, Muted, true, 2);
            Rect a = new Rect(m, 46, left - m - 12, h - 46 - 10), b = new Rect(left + 4, 46, z.Width - left - 4 - m, h - 46 - 10); Frame2(d, a, "PROCESSOR  " + Cpu[1]); Frame2(d, b, "GRAPHICS  " + Gpu[1]); if (Foot > 0) Frame2(d, new Rect(m, h + 6, z.Width - 2 * m, Foot - 14), "TEMPERATURES");
            double big = Math.Min(62, h * 0.11); Put(d, Cpu[0], a.X + 18, a.Y + 18 + big * 0.8, big, Fill(Green, 255), true, 0); Put(d, Cpu[2], a.X + 18, a.Y + 40 + big * 0.8, 13.5, Muted, false, 0); Put(d, Middle[0], a.Right - 18, a.Y + 18 + big * 0.8, big, Fill(Amber, 255), true, 2); Put(d, Middle[1] + (Middle[2].Length > 0 ? ", " + Middle[2].ToLowerInvariant() : ""), a.Right - 18, a.Y + 40 + big * 0.8, 13.5, Muted, false, 2);
            double y0 = a.Y + 58 + big * 0.8, y1 = a.Bottom - 8; int cols = all > 32 ? 3 : all > 8 ? 2 : 1; lines = new List<Line>(); double cw = (a.Width - 36 - 26 * (cols - 1)) / cols; int perCol = k.Count == cols ? k.Max(c => c.C.Count) : (all + cols - 1) / cols; double row = Math.Min(38, (y1 - y0 - 24) / perCol), fs = Math.Max(9.5, Math.Min(15, row * 0.62)); int i = 0;
            for (int g = 0; g < k.Count; g++) for (int c = 0; c < k[g].C.Count; c++, i++)
            {
                int col = k.Count == cols ? g : i / perCol, r = k.Count == cols ? c : i % perCol; double x = a.X + 18 + col * (cw + 26), y = y0 + 24 + r * row; CoreInfo core = k[g].C[c]; if (r == 0) Put(d, k.Count == cols ? k[g].Name + "  " + k[g].Use.ToString("0") + "%" + (k[g].Temp.HasValue ? "  " + k[g].Temp.Value.ToString("0") + "°" : "") + "  " + k[g].Detail : "CORES", x, y0 + 12, 13, Fill(Amber, 255), true, 0);
                double nameW = fs * 2.3, endW = cw > 230 ? fs * 7.2 : fs * 2.9; Put(d, CoreName(k[g], core), x, y + row * 0.7, fs, Fill(Green, 255), true, 0); Put(d, core.Use.ToString("0") + "%" + (cw > 230 ? (core.Clock > 0 ? (core.Clock / 1000).ToString("0.0") : "-").PadLeft(5) + "G" : ""), x + cw, y + row * 0.7, fs, Text, false, 2); lines.Add(new Line { Core = core, X = x + nameW, Y = y + row * 0.18, W = Math.Max(20, cw - nameW - endW), H = row * 0.62 });
            }
            double top = b.Y + 18 + big * 0.8; Put(d, Gpu[0], b.X + 18, top, big, Fill(Green, 255), true, 0); Put(d, double.IsNaN(D.GpuUse) ? "" : D.GpuUse.ToString("0") + "%", b.Right - 18, top, big, Fill(Amber, 255), true, 2); Put(d, "core temperature", b.X + 18, top + 22, 13.5, Muted, false, 0); Put(d, "busy", b.Right - 18, top + 22, 13.5, Muted, false, 2);
            gpu = new Line { X = b.X + 18, Y = top + 40, W = b.Width - 36, H = Math.Min(26, h * 0.05) }; double ly = gpu.Y + gpu.H + 34; List<string[]> info = new List<string[]>(); if (!double.IsNaN(D.HotT)) info.Add(new[] { "Hot spot", Deg(D.HotT) }); if (!double.IsNaN(D.MemT)) info.Add(new[] { "Memory temp", Deg(D.MemT) }); foreach (LiveCard c in Cards) info.Add(new[] { c.Title, Hub.Format(c.Type, c.Now) });
            double step = Math.Min(30, (b.Bottom - 12 - ly) / Math.Max(1, info.Count - 1)); if (step < 13) step = 13;
            foreach (string[] n in info) { if (ly > b.Bottom - 6) break; int dots = Math.Max(2, (int)((b.Width - 36) / 7.7) - n[0].Length - n[1].Length - 2); Put(d, n[0], b.X + 18, ly, 14, Text, false, 0); Put(d, new string('.', dots), b.X + 18 + (n[0].Length + 1) * 7.7, ly, 14, Fill(DC.FromArgb(46, 104, 56), 255), false, 0); Put(d, n[1], b.Right - 18, ly, 14, Fill(Amber, 255), true, 2); ly += step; }
        }
        using (DrawingContext d = Layer()) { } live = Last;
    }

    protected override void Tick(double dt) { time += dt; Paint(dt); }
    static void Bar(DrawingContext d, Line l, double v, int blocks) { double w = l.W / blocks; double lit = v / 100 * blocks; for (int i = 0; i < blocks; i++) { DC c = i >= blocks * 0.85 ? Red : i >= blocks * 0.6 ? Amber : Green; double on = Math.Max(i == 0 ? 0.35 : 0, Math.Min(1, lit - i)); Rect r = new Rect(l.X + i * w, l.Y, w * 0.74, l.H); d.DrawRectangle(Solid(Dim.R, Dim.G, Dim.B), null, r); if (on > 0.02) d.DrawRectangle(Fill(c, (byte)(60 + 195 * on)), null, r); } }
    void Paint(double dt)
    {
        if (live == null || beam == null || lines == null) return; bool moved = Glide(ref aim, ref shown, lines.Select(l => l.Core.Use).Concat(new[] { D.GpuUse }).ToArray(), dt, 9);
        if (moved || dt <= 0) using (DrawingContext d = live.RenderOpen()) { for (int i = 0; i < lines.Count; i++) Bar(d, lines[i], shown[i], lines[i].W > 150 ? Blocks : 12); Bar(d, gpu, shown[lines.Count], 32); }
        using (DrawingContext d = beam.RenderOpen()) { double y = time * 90 % (size.Height + 160) - 80; LinearGradientBrush b = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Hue(0, 120, 255, 140), 0), new GradientStop(Hue(20, 120, 255, 140), 0.8), new GradientStop(Hue(0, 120, 255, 140), 1) }, 90); b.Freeze(); d.PushClip(new RectangleGeometry(new Rect(size))); d.DrawRectangle(b, null, new Rect(0, y, size.Width, 80)); d.Pop(); }
    }
}
