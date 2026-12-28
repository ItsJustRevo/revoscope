// RevoScope - the strip on top of a game report: the most important numbers at a glance. Classic shows them in a plain square panel without rings.
// The bright ring is the average FPS and the darker one the 1% low, both as a share of the fastest screen's refresh rate. A full ring reaches it.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

class Glance : Control
{
    static readonly Font Big = new Font("Segoe UI Semibold", 24f), Mid = new Font("Segoe UI Semibold", 19f), Small = new Font("Segoe UI", 10f), Tiny = new Font("Segoe UI", 9f);
    double fps = double.NaN, low, ms, lag; int hz = 60, stutters; bool part;
    public Glance() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); TabStop = false; }

    public void Show(Recording.Figures f, int screen, bool selection)
    {
        fps = f.Fps; low = f.Low1; ms = f.Ms; lag = f.Lag; stutters = f.Stutters; hz = Math.Max(30, screen); part = selection;
        AccessibleName = "Average " + N(fps, "0") + " FPS, 1% low " + N(low, "0") + ", " + stutters + (stutters == 1 ? " stutter" : " stutters") + ", frame time " + N(ms, "0.0") + " ms, frame to screen " + N(lag, "0.0") + " ms"; Invalidate();
    }
    static string N(double d, string how) { return double.IsNaN(d) || double.IsInfinity(d) || d <= 0 ? "-" : d.ToString(how, CultureInfo.CurrentCulture); }
    void Arc(Graphics g, Color c, float wide, RectangleF r, float from, float sweep) { if (sweep < 1) return; using (Pen p = new Pen(c, wide) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, r, from, sweep); }
    float Part(double v) { return double.IsNaN(v) ? 0 : (float)(300 * Math.Max(0, Math.Min(1, v / hz))); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.Clear(Skin.Back); if (Width < 10) return; if (Skin.Look == 0) { Plain(g); return; } g.SmoothingMode = SmoothingMode.AntiAlias;
        int gap = Skin.S(8), tall = Height - gap; using (GraphicsPath p = Button.Shape(new RectangleF(0.5f, 0.5f, Width - Skin.S(9) - 1, tall - 1))) using (SolidBrush b = new SolidBrush(Skin.Panel)) g.FillPath(b, p);
        float d = tall - Skin.S(14), x = Skin.S(20), y = Skin.S(7), w = Skin.S(1); Color second = Skin.Look == 2 && Skin.Scheme == 0 ? Color.FromArgb(196, 96, 44) : Button.Mix(Skin.Accent, Skin.Back, 0.42), track = Button.Mix(Skin.Panel, Skin.Line, 0.55);
        RectangleF outer = new RectangleF(x + 2 * w, y + 2 * w, d - 4 * w, d - 4 * w), main = RectangleF.Inflate(outer, -7 * w, -7 * w), core = RectangleF.Inflate(main, -6 * w, -6 * w);
        using (SolidBrush b = new SolidBrush(Button.Mix(Skin.Back, Color.Black, 0.55))) g.FillEllipse(b, core); using (Pen p = new Pen(Button.Mix(Skin.Accent, Color.White, 0.75), 1.5f * w)) g.DrawEllipse(p, core);
        Arc(g, track, 2.5f * w, outer, 120, 300); Arc(g, track, 5 * w, main, 120, 300); Arc(g, second, 2.5f * w, outer, 120, Part(low)); Arc(g, Skin.Accent, 5 * w, main, 120, Part(fps)); g.SmoothingMode = SmoothingMode.Default;
        TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine; int mid = (int)(y + d / 2), cx = (int)(x + d / 2);
        Middle(g, N(fps, "0"), Big, cx, mid - Skin.S(27), Skin.Text, f); Middle(g, "avg FPS", Tiny, cx, mid + Skin.S(13), Skin.Muted, f);
        Numbers(g, (int)(x + d) + Skin.S(30), mid, false);
    }
    void Plain(Graphics g)
    {
        int tall = Height - Skin.S(8); Rectangle r = new Rectangle(0, 0, Width - Skin.S(9) - 1, tall - 1); using (SolidBrush b = new SolidBrush(Skin.Panel)) g.FillRectangle(b, r); using (Pen p = new Pen(Skin.Line)) g.DrawRectangle(p, r);
        Numbers(g, Skin.S(16), tall / 2, true);
    }
    void Numbers(Graphics g, int at, int mid, bool all)
    {
        TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine; string[] v = { N(fps, "0"), N(low, "0"), stutters.ToString(), N(ms, "0.0"), N(lag, "0.0") }, name = { "Average FPS", "1% low", stutters == 1 ? "Stutter" : "Stutters", "Frame time", "Frame to screen" };
        for (int i = all ? 0 : 1; i < 5; i++)
        {
            Size s = TextRenderer.MeasureText(g, v[i], Mid, Size.Empty, f); TextRenderer.DrawText(g, v[i], Mid, new Point(at, mid - Skin.S(29)), Skin.Text, f); int right = at + s.Width;
            if (i > 2 && v[i] != "-") { Size u = TextRenderer.MeasureText(g, "ms", Small, Size.Empty, f); TextRenderer.DrawText(g, "ms", Small, new Point(right + Skin.S(4), mid - Skin.S(29) + s.Height - u.Height - Skin.S(5)), Skin.Muted, f); right += Skin.S(4) + u.Width; }
            Size t = TextRenderer.MeasureText(g, name[i], Small, Size.Empty, f); TextRenderer.DrawText(g, name[i], Small, new Point(at, mid + Skin.S(6)), Skin.Muted, f); at = Math.Max(right, at + t.Width) + Skin.S(30);
        }
        if (part) { Size t = TextRenderer.MeasureText(g, "Your selection", Small, Size.Empty, f); int to = Width - Skin.S(9) - Skin.S(18) - t.Width; if (to > at) TextRenderer.DrawText(g, "Your selection", Small, new Point(to, Skin.S(12)), Skin.Accent, f); }
    }
    static void Middle(Graphics g, string s, Font o, int cx, int y, Color c, TextFormatFlags f) { Size m = TextRenderer.MeasureText(g, s, o, Size.Empty, f); TextRenderer.DrawText(g, s, o, new Point(cx - m.Width / 2, y), c, f); }
}

partial class Form1
{
    readonly Glance glance = new Glance(); Recording glanceOf; Recording.Figures glanceAll;
    void BuildGlance(Panel pad)
    {
        glance.Dock = DockStyle.Top; glance.Height = Skin.S(132); glance.Visible = false; pad.Controls.Add(glance); pad.SizeChanged += delegate { GlanceView(); };
        ToolTip t = new ToolTip(); t.Popup += delegate(object o, PopupEventArgs e) { e.Cancel = Skin.Look == 0; }; t.SetToolTip(glance, "Bright ring: average FPS. Darker ring: 1% low. A full ring reaches your fastest screen's refresh rate.");
    }
    void GlanceView()
    {
        Recording r = cutView.R; if (r != glanceOf) { glanceOf = r; glanceAll = r == null ? null : r.Work(0, r.Length); }
        bool part = r != null && cutView.Has; Recording.Figures f = part ? r.Work(cutView.A, cutView.B) ?? glanceAll : glanceAll;
        int tall = Skin.S(Skin.Look == 0 ? 72 : 132); if (glance.Height != tall) glance.Height = tall; bool on = f != null && glance.Parent != null && glance.Parent.Height >= Skin.S(540); if (on) glance.Show(f, TopHz(), part); if (glance.Visible != on) glance.Visible = on;
    }
}
