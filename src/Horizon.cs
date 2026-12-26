// PC Sensor Hub - the Live page: a black hole with one bar per CPU thread around it. Longer and brighter means busier.
// Bars ease towards the latest usage every frame. Everything else is drawn once per reading.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using DC = System.Drawing.Color;

class LiveCard { public string Title, Id, Type, Note = ""; public double? Now; public DC Tint; }

class HorizonView : LiveView
{
    const double Cx = 604, Cy = 262, Flat = 0.282;   // the scene is laid out on 1208 x 500 and scaled to the window
    static readonly DC[] Near = { DC.FromArgb(255, 180, 92), DC.FromArgb(181, 139, 255), DC.FromArgb(112, 176, 255), DC.FromArgb(255, 130, 170), DC.FromArgb(120, 214, 170), DC.FromArgb(240, 214, 120), DC.FromArgb(150, 200, 240), DC.FromArgb(230, 150, 230) };
    static readonly DC White = DC.FromArgb(255, 238, 210), Dark = DC.FromArgb(14, 10, 20);
    double s = 1, ox, oy, spin; double[] shown; DrawingVisual back, front;

    Point At(double x, double y) { return new Point(ox + x * s, oy + y * s); }
    readonly Dictionary<string, FormattedText> names = new Dictionary<string, FormattedText>();
    readonly Dictionary<int, Point> spots = new Dictionary<int, Point>(); readonly Dictionary<int, int> leads = new Dictionary<int, int>();   // where each name is, and which of the core's bars it follows
    // A bar around the ring. Bars that would sit behind the black hole are bent up over its edge, as gravity bends light.
    void Bar(double a, double length, out Point from, out Point to)
    {
        double x = 318 * Math.Cos(a), y = 318 * Flat * Math.Sin(a) + Cy - 248, far = Math.Sqrt(x * x + y * y);
        if (Math.Sin(a) >= 0 || far >= 196) { from = Orbit(318, a); to = Orbit(326 + length * 2.6, a); return; }
        double dx = x / far, dy = y / far, reach = 204 + length * 0.75; from = At(Cx + 196 * dx, 248 + 196 * dy); to = At(Cx + reach * dx, 248 + reach * dy);
    }
    Point Orbit(double r, double a) { return At(Cx + r * Math.Cos(a), Cy + r * Flat * Math.Sin(a)); }
    void Say(DrawingContext d, string t, double x, double y, double size, Brush b, bool semi, int align)   // y is the baseline, align 0 left, 1 centre, 2 right
    {
        size = Math.Max(size * s, Math.Min(size, 12)); Point p = At(x, y); double w = 420 * Math.Max(s, 0.7);
        if (align == 1) { FormattedText f = new FormattedText(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(semi ? "Segoe UI Semibold" : "Segoe UI"), size, b, null, TextFormattingMode.Display, Skin.Scale); d.DrawText(f, new Point(Math.Round(p.X - f.Width / 2), Math.Round(p.Y - f.Baseline))); }
        else Write(d, t, align == 2 ? p.X - w : p.X, p.Y - size * 1.08, w, size, b, semi, align == 2);
    }
    Geometry Arc(double rx, bool lower)
    {
        StreamGeometry g = new StreamGeometry();
        using (StreamGeometryContext c = g.Open()) { c.BeginFigure(At(Cx - rx, Cy), false, false); c.ArcTo(At(Cx + rx, Cy), new Size(rx * s, rx * Flat * s), 0, false, lower ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, true); }
        g.Freeze(); return g;
    }

    protected override void Draw(Size z)
    {
        double cards = z.Height > 430 ? Math.Min(176, z.Height * 0.27) : 0;
        s = Math.Max(0.3, Math.Min((z.Width - 48) / 1208, (z.Height - cards - 24) / 500)); ox = (z.Width - 1208 * s) / 2; oy = 6 + Math.Max(0, (z.Height - cards - 24 - 500 * s) / 2);
        using (DrawingContext d = Layer())
        {
            d.DrawRectangle(Back, null, new Rect(z));
            for (int i = 0; i < 90; i++) d.DrawEllipse(Fill(DC.FromArgb(150, 140, 175), (byte)(60 + i * 37 % 150)), null, new Point(i * 397 % 1213 / 1213.0 * z.Width, i * 211 % 487 / 487.0 * (z.Height - cards)), 0.9, 0.9);
            RadialGradientBrush glow = new RadialGradientBrush(Hue(120, 200, 100, 30), Hue(0, 60, 20, 10)); glow.Freeze(); d.DrawEllipse(glow, null, At(Cx, 250), 330 * s, 250 * s);
            Pen guide = Stroke(DC.FromArgb(48, 39, 70), 1.5, false); d.DrawEllipse(null, guide, At(Cx, Cy), 586 * s, 586 * Flat * s); d.DrawEllipse(null, guide, At(Cx, Cy), 456 * s, 456 * Flat * s);
        }
        using (DrawingContext d = Layer()) { } back = Last;
        using (DrawingContext d = Layer())
        {
            Point c = At(Cx, 248);
            d.DrawEllipse(Fill(DC.FromArgb(70, 32, 10), 255), null, c, 180 * s, 180 * s); d.DrawEllipse(Fill(DC.FromArgb(217, 121, 43), 255), null, c, 172 * s, 172 * s);
            d.DrawEllipse(Fill(DC.FromArgb(255, 226, 176), 255), null, At(Cx, 250), 162 * s, 162 * s); d.DrawEllipse(Fill(DC.FromArgb(3, 2, 5), 255), null, At(Cx, 252), 156.5 * s, 156.5 * s);
            d.DrawGeometry(null, Stroke(DC.FromArgb(255, 157, 63), 24 * s, false), Arc(262, true)); d.DrawGeometry(null, Stroke(DC.FromArgb(255, 226, 176), 4 * s, false), Arc(254, true));
        }
        using (DrawingContext d = Layer()) { } front = Last;
        using (DrawingContext d = Layer())
        {
            Say(d, Middle[0], Cx, 236, 88, Text, true, 1); Say(d, Middle[1], Cx, 268, 17, Soft, false, 1); Say(d, Middle[2], Cx, 296, 17, Gold, false, 1); Say(d, Head, Cx, 40, 18, Soft, true, 1);
            Say(d, Cpu[0], 0, 60, 56, Text, false, 0); Say(d, Cpu[1], 0, 92, 17, Soft, true, 0); Say(d, Cpu[2], 0, 116, 16, Soft, false, 0);
            Say(d, Gpu[0], 1208, 60, 56, Text, false, 2); Say(d, Gpu[1], 1208, 92, 17, Soft, true, 2); Say(d, Gpu[2], 1208, 116, 16, Soft, false, 2);
            List<Cluster> k = Model.Clusters;
            if (k.Count <= 2) for (int i = 0; i < k.Count; i++)
            {
                double x = i == 0 ? 0 : 1208; int al = i == 0 ? 0 : 2;
                Say(d, k[i].Name + ", " + k[i].Use.ToString("0") + "% busy", x, 462, 17, Fill(Near[i], 255), true, al);
                Say(d, (k[i].Temp.HasValue ? k[i].Temp.Value.ToString("0") + " °C, " : "") + k[i].Detail, x, 486, 15, Soft, false, al);
            }
        }
        names.Clear(); spots.Clear(); if (cards > 0 && Cards.Count > 0) Deck(z, cards);
        Paint(0);
    }
    static Brush Shade { get { return Fill(DC.FromArgb(10, 8, 16), 190); } }
    static Brush Soft { get { return Fill(DC.FromArgb(217, 209, 230), 255); } } static Brush Gold { get { return Fill(DC.FromArgb(255, 200, 130), 255); } } static Brush Quiet { get { return Fill(DC.FromArgb(192, 183, 208), 255); } }


    // four slabs leaning back, each with its own live graph
    void Deck(Size z, double tall)
    {
        double gap = 18, m = 24, w = (z.Width - 2 * m - gap * (Cards.Count - 1)) / Cards.Count, y = z.Height - tall - 6, h = tall - 16;
        for (int i = 0; i < Cards.Count; i++)
        {
            LiveCard c = Cards[i]; double x = m + i * (w + gap); Rect r = new Rect(x + 18, y + 44, Math.Max(10, w - 36), Math.Max(10, h - 74));
            using (DrawingContext d = Layer())
            {
                d.DrawGeometry(Fill(DC.FromArgb(0, 0, 0), 150), null, Poly(x + 6, y + h, x + w - 6, y + h, x + w + 6, y + h + 16, x - 6, y + h + 16));
                d.DrawGeometry(Fill(DC.FromArgb(15, 11, 24), 255), null, Poly(x, y + h, x + w, y + h, x + w - 3, y + h + 8, x + 3, y + h + 8));
                d.DrawGeometry(Panel, null, Poly(x + 10, y, x + w - 10, y, x + w, y + h, x, y + h)); d.DrawLine(Stroke(DC.FromArgb(102, 88, 136), 1.4, false), new Point(x + 10, y + 0.7), new Point(x + w - 10, y + 0.7));
                double used = Write(d, Hub.Format(c.Type, c.Now), x + w / 2 - 8, y + 9, w / 2 - 8, 17, Text, true, true); Write(d, c.Title, x + 18, y + 13, w - used - 40, 12.5, Soft); Write(d, c.Note, x + 18, y + h - 23, w - 36, 11.5, Quiet);
            }
            List<Point> p = Data.Points(c.Id, Clock.Now - DelayMs - SpanMs, SpanMs / r.Width * 1.5); if (p.Count < 2) continue;
            double lo = p.Min(q => q.Y), hi = p.Max(q => q.Y), pad = Math.Max((hi - lo) * 0.25, Math.Max(hi * 0.08, 0.1)); Curve(r, p, Math.Max(0, lo - pad), hi + pad, c.Tint, 1.8, 60);
        }
    }

    protected override void Tick(double seconds) { Paint(seconds); }

    void Paint(double dt)
    {
        if (back == null || front == null || Model == null) return; int n = Model.Threads.Count, i = 0;
        if (shown == null || shown.Length != n) shown = new double[n]; double ease = 1 - Math.Exp(-dt * 7); spin += dt * 3.2;
        using (DrawingContext b = back.RenderOpen()) using (DrawingContext f = front.RenderOpen())
        {
            b.DrawGeometry(null, Stroke(DC.FromArgb(150, 78, 24), 22 * s, false), Arc(262, false));
            if (spin > 1e5) spin = 0; Pen flow = new Pen(Fill(DC.FromArgb(255, 214, 150), 170), 3 * s) { DashStyle = new DashStyle(new double[] { 9, 14, 3, 11 }, -spin * 3) }; flow.Freeze();
            Pen flowBack = new Pen(Fill(DC.FromArgb(230, 150, 70), 140), 3 * s) { DashStyle = new DashStyle(new double[] { 9, 14, 3, 11 }, spin * 3) }; flowBack.Freeze();
            b.DrawGeometry(null, flowBack, Arc(264, false)); f.DrawGeometry(null, flow, Arc(266, true));
            for (int k = 0; k < Model.Clusters.Count; k++)
            {
                DC tint = Near[k % Near.Length];
                foreach (CoreInfo core in Model.Clusters[k].C)
                {
                double most = -1; int lead, nth = 0; leads.TryGetValue(core.Number, out lead); if (lead >= core.T.Count) lead = 0; int from = i;
                for (int w = 0; w < core.T.Count; w++) if (shown[from + w] > shown[from + lead] + 5) lead = w; leads[core.Number] = lead;   // changes bars only for a clearly busier one
                Point q0 = new Point(), q1 = new Point(); double mid = 0;
                foreach (Thr t in core.T)
                {
                    double go = double.IsNaN(t.Use) ? 0 : t.Use; shown[i] += (go - shown[i]) * ease; double v = shown[i], a = (90 + 180.0 / n + i * 360.0 / n) * Math.PI / 180, depth = (Math.Sin(a) + 1) / 2;
                    DC c = Mix(Mix(tint, Dark, (1 - depth) * 0.45 + (1 - Math.Min(1, v / 25)) * 0.35), White, Math.Max(0, (v - 55) / 45) * 0.8);
                    double wide = Math.Min(17, 544.0 / n) * (0.72 + 0.28 * depth) * s;
                    Point p0, p1; Bar(a, v, out p0, out p1); (Math.Sin(a) < 0 ? b : f).DrawLine(Stroke(c, wide, true), p0, p1); if (nth++ == lead) { q0 = p0; q1 = p1; mid = a; most = v; } i++;
                }
                if (n > 72 && core.Number % 2 == 1) continue;   // too crowded to name every core
                // the name rides just past the tip of the core's busiest bar, and brightens with it
                string label = CoreName(Model.Clusters[k], core) + (core.Clock > 0 && n <= 40 ? "  " + Clock1(core, false) + "G" : ""); FormattedText name; if (!names.TryGetValue(k + label, out name)) names[k + label] = name = Make(label, Math.Max(10, 14 * s), Fill(Mix(tint, White, 0.55), 255), true);
                double ux = q1.X - q0.X, uy = q1.Y - q0.Y, ul = Math.Max(0.01, Math.Sqrt(ux * ux + uy * uy)), off = Math.Min(17, 544.0 / n) * s * 0.5 + 5; ux /= ul; uy /= ul;
                Point goal = new Point(q1.X + ux * (off + name.Width / 2 + 3), q1.Y + uy * (off + name.Height / 2)), at; if (!spots.TryGetValue(core.Number, out at)) at = goal; double glide = dt <= 0 ? 0 : 1 - Math.Exp(-dt * 9);
                at = new Point(at.X + (goal.X - at.X) * glide, at.Y + (goal.Y - at.Y) * glide); spots[core.Number] = at;
                DrawingContext on = Math.Sin(mid) < 0 ? b : f; on.PushOpacity(0.62 + 0.13 * (Math.Sin(mid) + 1) / 2 + 0.25 * Math.Min(1, most / 25));
                on.DrawRoundedRectangle(Shade, null, new Rect(at.X - name.Width / 2 - 4, at.Y - name.Height / 2, name.Width + 8, name.Height), 5, 5); on.DrawText(name, new Point(at.X - name.Width / 2, at.Y - name.Height / 2)); on.Pop();
                }
            }
        }
    }
}
