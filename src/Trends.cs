// RevoScope - Per-game FPS, 1% low, and stutter trends across saved session reports and captures.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

class TrendPoint
{
    public string Key, Game;
    public DateTime When;
    public bool Capture;
    public int CaptureNum, Stutters;
    public double Fps, Low1, FrameMs, Lag;
}

static class Trends
{
    const string Tail = " - capture ";

    static string Root(string s) { int i = s.IndexOf(Tail); return i > 0 ? s.Substring(0, i) : s; }
    static int Nth(string s) { int i = s.IndexOf(Tail), n; return i > 0 && int.TryParse(s.Substring(i + Tail.Length), out n) ? n : 0; }
    static string GameOf(string s) { string r = Root(s); return r.Length > 16 ? r.Substring(16).Trim() : r; }

    static double ParseNum(string s)
    {
        if (string.IsNullOrEmpty(s)) return double.NaN;
        Match m = Regex.Match(s, @"[-+]?\d+(\.\d+)?");
        double v;
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN;
    }

    public static List<TrendPoint> Load(string folder)
    {
        List<TrendPoint> outList = new List<TrendPoint>();
        if (!Directory.Exists(folder)) return outList;
        foreach (string file in Directory.GetFiles(folder, "*.txt"))
        {
            try
            {
                string key = Path.GetFileNameWithoutExtension(file);
                DateTime when;
                if (!(key.Length > 15 && DateTime.TryParseExact(key.Substring(0, 15), "yyyy-MM-dd HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out when)))
                    when = File.GetLastWriteTime(file);
                int nth = Nth(key);
                TrendPoint p = new TrendPoint
                {
                    Key = key,
                    Game = GameOf(key),
                    When = when,
                    Capture = nth > 0,
                    CaptureNum = nth,
                    Fps = double.NaN,
                    Low1 = double.NaN,
                    FrameMs = double.NaN,
                    Lag = double.NaN
                };
                string[] lines = File.ReadAllLines(file);
                bool inPerf = false;
                foreach (string raw in lines)
                {
                    if (raw.Length > 0 && raw[0] != ' ') { inPerf = raw.StartsWith("PERFORMANCE"); continue; }
                    if (!inPerf) continue;
                    string[] w = Regex.Split(raw.Trim(), @"\s{2,}");
                    if (w.Length < 2) continue;
                    if (w[0] == "Average FPS") p.Fps = ParseNum(w[1]);
                    else if (w[0] == "1% low FPS") p.Low1 = ParseNum(w[1]);
                    else if (w[0] == "Stutters") { double sv = ParseNum(w[1]); if (!double.IsNaN(sv)) p.Stutters = (int)Math.Round(sv); }
                    else if (w[0] == "Average frame time") p.FrameMs = ParseNum(w[1]);
                    else if (w[0] == "Frame start to screen") p.Lag = ParseNum(w[1]);
                }
                if (!double.IsNaN(p.Fps) && p.Fps > 0) outList.Add(p);
            }
            catch { }
        }
        return outList.OrderBy(x => x.When).ThenBy(x => x.CaptureNum).ToList();
    }
}

class TrendCanvas : Control
{
    List<TrendPoint> pts = new List<TrendPoint>();
    int hoverIdx = -1;
    RectangleF topRect, botRect;
    PointF[] fpsPts = new PointF[0];
    public event Action<string> Picked;

    static readonly Color LowColor = Color.FromArgb(255, 180, 92);
    static readonly Font AxisFont = new Font("Segoe UI", 8.5f);
    static readonly Font LabelFont = new Font("Segoe UI Semibold", 9.5f);
    static readonly Font TipTitle = new Font("Segoe UI Semibold", 9.5f);
    static readonly Font TipBody = new Font("Segoe UI", 9f);
    static readonly Font EmptyFont = new Font("Segoe UI", 10.5f);

    public TrendCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Default;
    }

    public void SetData(List<TrendPoint> list)
    {
        pts = list.Count > 30 ? list.Skip(list.Count - 30).ToList() : list.ToList();
        hoverIdx = -1;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (pts.Count < 2 || topRect.Width <= 10) { if (hoverIdx != -1) { hoverIdx = -1; Cursor = Cursors.Default; Invalidate(); } return; }
        int best = -1;
        float bestD = Skin.S(42);
        for (int i = 0; i < fpsPts.Length; i++)
        {
            float d = Math.Abs(e.X - fpsPts[i].X);
            if (d < bestD && e.Y >= topRect.Top - Skin.S(12) && e.Y <= botRect.Bottom + Skin.S(10))
            {
                bestD = d;
                best = i;
            }
        }
        if (best != hoverIdx)
        {
            hoverIdx = best;
            Cursor = best >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hoverIdx != -1) { hoverIdx = -1; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && hoverIdx >= 0 && hoverIdx < pts.Count && Picked != null)
            Picked(pts[hoverIdx].Key);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Skin.Back);
        TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        if (pts.Count < 2)
        {
            TextRenderer.DrawText(g, "Need at least 2 saved reports for this game to show a trend.", EmptyFont, ClientRectangle, Skin.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        int padL = Skin.S(54), padR = Skin.S(24), padT = Skin.S(34), padB = Skin.S(34), midGap = Skin.S(34);
        int usableH = Height - padT - padB - midGap;
        if (usableH < Skin.S(120) || Width - padL - padR < Skin.S(120)) return;
        int topH = (int)(usableH * 0.68);
        int botH = usableH - topH;
        topRect = new RectangleF(padL, padT, Width - padL - padR, topH);
        botRect = new RectangleF(padL, padT + topH + midGap, Width - padL - padR, botH);

        // Compute Y scales
        double maxFps = 60;
        foreach (TrendPoint p in pts) { if (p.Fps > maxFps) maxFps = p.Fps; if (!double.IsNaN(p.Low1) && p.Low1 > maxFps) maxFps = p.Low1; }
        maxFps = Math.Ceiling(maxFps * 1.15 / 30.0) * 30.0;
        double minFps = 0;

        int maxStut = 5;
        foreach (TrendPoint p in pts) if (p.Stutters > maxStut) maxStut = p.Stutters;
        maxStut = (int)(Math.Ceiling(maxStut * 1.2 / 5.0) * 5.0);

        // Card backgrounds
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (SolidBrush b = new SolidBrush(Skin.Panel))
        using (Pen border = new Pen(Skin.Line))
        {
            using (GraphicsPath tp = Button.Shape(topRect)) { g.FillPath(b, tp); g.DrawPath(border, tp); }
            using (GraphicsPath bp = Button.Shape(botRect)) { g.FillPath(b, bp); g.DrawPath(border, bp); }
        }
        g.SmoothingMode = SmoothingMode.Default;

        // Legends
        DrawLegend(g, (int)topRect.X, (int)topRect.Y - Skin.S(22), Skin.Accent, "Average FPS", f);
        DrawLegend(g, (int)topRect.X + Skin.S(122), (int)topRect.Y - Skin.S(22), LowColor, "1% Low FPS", f);
        DrawLegend(g, (int)botRect.X, (int)botRect.Y - Skin.S(22), Skin.Hot, "Stutters", f);

        // Horizontal gridlines & Y labels
        using (Pen gridPen = new Pen(Button.Mix(Skin.Panel, Skin.Line, 0.65)))
        {
            for (int k = 0; k <= 4; k++)
            {
                float y = topRect.Bottom - (topRect.Height - Skin.S(12)) * k / 4f - Skin.S(6);
                if (k > 0 && k < 4) g.DrawLine(gridPen, topRect.Left + 1, y, topRect.Right - 1, y);
                int val = (int)Math.Round(minFps + (maxFps - minFps) * k / 4.0);
                TextRenderer.DrawText(g, val.ToString(), AxisFont, new Rectangle(Skin.S(4), (int)y - Skin.S(8), padL - Skin.S(10), Skin.S(16)), Skin.Muted, f | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            for (int k = 0; k <= 2; k++)
            {
                float y = botRect.Bottom - (botRect.Height - Skin.S(10)) * k / 2f - Skin.S(4);
                if (k == 1) g.DrawLine(gridPen, botRect.Left + 1, y, botRect.Right - 1, y);
                int val = (int)Math.Round(maxStut * k / 2.0);
                TextRenderer.DrawText(g, val.ToString(), AxisFont, new Rectangle(Skin.S(4), (int)y - Skin.S(8), padL - Skin.S(10), Skin.S(16)), Skin.Muted, f | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
        }

        float innerL = topRect.Left + Skin.S(18), innerR = topRect.Right - Skin.S(18);
        float spanX = Math.Max(1, innerR - innerL);
        fpsPts = new PointF[pts.Count];
        List<PointF> lowPts = new List<PointF>();

        for (int i = 0; i < pts.Count; i++)
        {
            float x = innerL + (pts.Count == 1 ? 0 : spanX * i / (pts.Count - 1));
            float yf = topRect.Bottom - Skin.S(6) - (float)((pts[i].Fps - minFps) / (maxFps - minFps)) * (topRect.Height - Skin.S(12));
            fpsPts[i] = new PointF(x, yf);
            if (!double.IsNaN(pts[i].Low1) && pts[i].Low1 > 0)
            {
                float yl = topRect.Bottom - Skin.S(6) - (float)((pts[i].Low1 - minFps) / (maxFps - minFps)) * (topRect.Height - Skin.S(12));
                lowPts.Add(new PointF(x, yl));
            }
        }

        // Hover crosshair
        if (hoverIdx >= 0 && hoverIdx < fpsPts.Length)
        {
            using (Pen ch = new Pen(Button.Mix(Skin.Accent, Skin.Panel, 0.45)) { DashStyle = DashStyle.Dash })
            {
                g.DrawLine(ch, fpsPts[hoverIdx].X, topRect.Top + 1, fpsPts[hoverIdx].X, topRect.Bottom - 1);
                g.DrawLine(ch, fpsPts[hoverIdx].X, botRect.Top + 1, fpsPts[hoverIdx].X, botRect.Bottom - 1);
            }
        }

        // Plot FPS & 1% Low lines
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (lowPts.Count >= 2)
        {
            using (Pen lp = new Pen(LowColor, Skin.S(2))) g.DrawLines(lp, lowPts.ToArray());
        }
        using (Pen fp = new Pen(Skin.Accent, Math.Max(2f, Skin.S(2) * 1.2f))) g.DrawLines(fp, fpsPts);

        float dot = Skin.S(6);
        using (SolidBrush lb = new SolidBrush(LowColor))
        using (SolidBrush ab = new SolidBrush(Skin.Accent))
        using (SolidBrush pb = new SolidBrush(Skin.Panel))
        {
            for (int i = 0; i < pts.Count; i++)
            {
                float d = i == hoverIdx ? Skin.S(10) : dot;
                if (!double.IsNaN(pts[i].Low1) && pts[i].Low1 > 0)
                {
                    float yl = topRect.Bottom - Skin.S(6) - (float)((pts[i].Low1 - minFps) / (maxFps - minFps)) * (topRect.Height - Skin.S(12));
                    g.FillEllipse(pb, fpsPts[i].X - d / 2 - 1, yl - d / 2 - 1, d + 2, d + 2);
                    g.FillEllipse(lb, fpsPts[i].X - d / 2, yl - d / 2, d, d);
                }
                g.FillEllipse(pb, fpsPts[i].X - d / 2 - 1, fpsPts[i].Y - d / 2 - 1, d + 2, d + 2);
                g.FillEllipse(ab, fpsPts[i].X - d / 2, fpsPts[i].Y - d / 2, d, d);
            }
        }

        // Stutter bars
        float barW = Math.Max(Skin.S(4), Math.Min(Skin.S(20), spanX / pts.Count * 0.55f));
        for (int i = 0; i < pts.Count; i++)
        {
            float h = (float)pts[i].Stutters / Math.Max(1, maxStut) * (botRect.Height - Skin.S(10));
            if (h < 1 && pts[i].Stutters > 0) h = Skin.S(2);
            Color c = i == hoverIdx ? Button.Mix(Skin.Hot, Color.White, 0.25) : Skin.Hot;
            if (h > 0) using (SolidBrush sb = new SolidBrush(c)) g.FillRectangle(sb, fpsPts[i].X - barW / 2, botRect.Bottom - Skin.S(4) - h, barW, h);
        }
        g.SmoothingMode = SmoothingMode.Default;

        // X-axis date labels (thinned to avoid overlap)
        int step = Math.Max(1, (int)Math.Ceiling(pts.Count / Math.Max(3.0, spanX / Skin.S(76))));
        for (int i = 0; i < pts.Count; i += step)
        {
            string lbl = pts[i].When.ToString("MMM d");
            Size sz = TextRenderer.MeasureText(g, lbl, AxisFont, Size.Empty, f);
            TextRenderer.DrawText(g, lbl, AxisFont, new Point((int)(fpsPts[i].X - sz.Width / 2f), (int)botRect.Bottom + Skin.S(8)), Skin.Muted, f);
        }

        // Hover callout card
        if (hoverIdx >= 0 && hoverIdx < pts.Count)
        {
            TrendPoint hp = pts[hoverIdx];
            string t1 = hp.When.ToString("MMM d, h:mm tt") + (hp.Capture ? " (Capture " + hp.CaptureNum + ")" : "");
            string t2 = "Avg " + hp.Fps.ToString("0") + " FPS   •   1% low " + (double.IsNaN(hp.Low1) ? "-" : hp.Low1.ToString("0")) + "   •   " + hp.Stutters + (hp.Stutters == 1 ? " stutter" : " stutters");
            string t3 = "Click to open report";
            Size s1 = TextRenderer.MeasureText(g, t1, TipTitle, Size.Empty, f);
            Size s2 = TextRenderer.MeasureText(g, t2, TipBody, Size.Empty, f);
            Size s3 = TextRenderer.MeasureText(g, t3, AxisFont, Size.Empty, f);
            int tw = Math.Max(s1.Width, Math.Max(s2.Width, s3.Width)) + Skin.S(22);
            int th = s1.Height + s2.Height + s3.Height + Skin.S(18);
            int tx = (int)(fpsPts[hoverIdx].X + Skin.S(14));
            if (tx + tw > topRect.Right - Skin.S(6)) tx = (int)(fpsPts[hoverIdx].X - tw - Skin.S(14));
            if (tx < topRect.Left + Skin.S(6)) tx = (int)topRect.Left + Skin.S(6);
            int ty = (int)topRect.Top + Skin.S(10);
            RectangleF tr = new RectangleF(tx, ty, tw, th);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath tp = Button.Shape(tr))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(242, Skin.Back.R, Skin.Back.G, Skin.Back.B)))
            using (Pen te = new Pen(Skin.Accent))
            { g.FillPath(tb, tp); g.DrawPath(te, tp); }
            g.SmoothingMode = SmoothingMode.Default;
            TextRenderer.DrawText(g, t1, TipTitle, new Point(tx + Skin.S(11), ty + Skin.S(6)), Skin.Text, f);
            TextRenderer.DrawText(g, t2, TipBody, new Point(tx + Skin.S(11), ty + Skin.S(8) + s1.Height), Skin.Accent, f);
            TextRenderer.DrawText(g, t3, AxisFont, new Point(tx + Skin.S(11), ty + Skin.S(10) + s1.Height + s2.Height), Skin.Muted, f);
        }
    }

    static void DrawLegend(Graphics g, int x, int y, Color c, string text, TextFormatFlags f)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, x, y + Skin.S(4), Skin.S(9), Skin.S(9));
        g.SmoothingMode = SmoothingMode.Default;
        TextRenderer.DrawText(g, text, LabelFont, new Point(x + Skin.S(14), y), Skin.Text, f);
    }
}

class TrendsDialog : Form
{
    readonly List<TrendPoint> all;
    readonly Pick gamePick = new Pick(), kindPick = new Pick();
    readonly Label summary = new Label();
    readonly TrendCanvas canvas = new TrendCanvas();
    readonly string[] games;
    readonly Action<string> onPick;
    bool syncing;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4); }

    public TrendsDialog(List<TrendPoint> data, string initialGame, Action<string> onPickReport)
    {
        all = data ?? new List<TrendPoint>();
        onPick = onPickReport;
        Text = "FPS & Stutter Trends";
        BackColor = Skin.Back; ForeColor = Skin.Text;
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false; ShowIcon = false;
        KeyPreview = true;
        ClientSize = new Size(Skin.S(880), Skin.S(560));
        MinimumSize = new Size(Skin.S(700), Skin.S(460));
        KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };

        games = all.Select(p => p.Game).Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToArray();
        string[] gameLabels = games.Length > 0 ? games : new[] { "No reports yet" };

        Panel top = new Panel { Dock = DockStyle.Top, Height = Skin.S(48), BackColor = Skin.Back, Padding = new Padding(Skin.S(16), Skin.S(8), Skin.S(16), Skin.S(4)) };
        Dress(gamePick); gamePick.UseMnemonic = false; gamePick.AutoSize = true; gamePick.MinimumSize = new Size(Skin.S(180), Skin.S(30)); gamePick.Location = new Point(Skin.S(16), Skin.S(9));
        Dress(kindPick); kindPick.AutoSize = true; kindPick.MinimumSize = new Size(Skin.S(140), Skin.S(30));
        gamePick.Fill(gameLabels);
        kindPick.Fill(new[] { "Full Sessions", "Manual Captures", "All Reports" });
        summary.AutoSize = true; summary.ForeColor = Skin.Muted; summary.UseMnemonic = false; summary.TextAlign = ContentAlignment.MiddleRight;

        syncing = true;
        int gi = !string.IsNullOrEmpty(initialGame) ? Array.FindIndex(games, g => g.Equals(initialGame, StringComparison.OrdinalIgnoreCase)) : -1;
        gamePick.SelectedIndex = gi >= 0 ? gi : 0;
        kindPick.SelectedIndex = 0;
        gamePick.Repaint(); kindPick.Repaint();
        syncing = false;

        gamePick.SelectedIndexChanged += delegate { if (!syncing) RefreshData(); };
        kindPick.SelectedIndexChanged += delegate { if (!syncing) RefreshData(); };

        top.Controls.Add(gamePick); top.Controls.Add(kindPick); top.Controls.Add(summary);
        top.Layout += delegate
        {
            kindPick.Location = new Point(gamePick.Right + Skin.S(8), gamePick.Top);
            summary.Location = new Point(Math.Max(kindPick.Right + Skin.S(12), top.ClientSize.Width - summary.Width - Skin.S(16)), gamePick.Top + Skin.S(6));
        };

        canvas.Dock = DockStyle.Fill;
        canvas.Picked += delegate(string key) { if (onPick != null) onPick(key); Close(); };

        Controls.Add(canvas);
        Controls.Add(top);
        RefreshData();
    }

    static void Dress(Pick p)
    {
        p.FlatStyle = FlatStyle.Flat;
        p.FlatAppearance.BorderColor = Skin.Line;
        p.BackColor = Skin.Panel;
        p.ForeColor = Skin.Text;
        p.Padding = new Padding(Skin.S(6), 0, Skin.S(6), 0);
    }

    void RefreshData()
    {
        if (games.Length == 0) { summary.Text = ""; canvas.SetData(new List<TrendPoint>()); return; }
        string g = games[Math.Max(0, gamePick.SelectedIndex)];
        int ki = kindPick.SelectedIndex;
        List<TrendPoint> filtered = all.Where(p => p.Game.Equals(g, StringComparison.OrdinalIgnoreCase) && (ki == 2 || (ki == 0 ? !p.Capture : p.Capture))).ToList();
        if (filtered.Count > 30) filtered = filtered.Skip(filtered.Count - 30).ToList();
        canvas.SetData(filtered);
        if (filtered.Count == 0) { summary.Text = "No matching reports"; }
        else
        {
            double avgFps = filtered.Average(p => p.Fps);
            List<double> lows = filtered.Where(p => !double.IsNaN(p.Low1) && p.Low1 > 0).Select(p => p.Low1).ToList();
            string delta = "";
            if (filtered.Count >= 4)
            {
                int half = filtered.Count / 2;
                double early = filtered.Take(half).Average(p => p.Fps);
                double recent = filtered.Skip(filtered.Count - half).Average(p => p.Fps);
                if (early > 0)
                {
                    double pct = (recent - early) / early * 100.0;
                    delta = "  •  Recent vs earlier: " + (pct >= 0 ? "+" : "") + pct.ToString("0.#") + "%";
                }
            }
            string noun = ki == 1 ? (filtered.Count == 1 ? "capture" : "captures") : (ki == 0 ? (filtered.Count == 1 ? "session" : "sessions") : (filtered.Count == 1 ? "report" : "reports"));
            summary.Text = filtered.Count + " " + noun + "  •  Avg " + avgFps.ToString("0") + " FPS" + (lows.Count > 0 ? "  •  1% low " + lows.Average().ToString("0") : "") + delta;
        }
        if (summary.Parent != null) summary.Parent.PerformLayout();
    }
}

partial class Form1
{
    readonly Button trendsButton = new Button();

    void BuildTrends()
    {
        trendsButton.Text = "Trends";
        trendsButton.AutoSize = true;
        Flat(trendsButton);
        trendsButton.Visible = false;
        trendsButton.Click += delegate { OpenTrends(null); };
    }

    void OpenTrends(string preferGame)
    {
        string g = preferGame;
        if (string.IsNullOrEmpty(g) && list.SelectedItem is string) g = GameOf((string)list.SelectedItem);
        List<TrendPoint> data = Trends.Load(Session.Folder);
        using (TrendsDialog d = new TrendsDialog(data, g, key =>
        {
            if (view != 5) SetView(5);
            ShowSessions(key);
        }))
        {
            d.ShowDialog(this);
        }
    }

    public void TestTrends(string file)
    {
        List<TrendPoint> data = Trends.Load(Session.Folder);
        string g = list.SelectedItem is string ? GameOf((string)list.SelectedItem) : null;
        using (TrendsDialog d = new TrendsDialog(data, g, null))
        {
            d.Show(this);
            Application.DoEvents();
            using (Bitmap b = new Bitmap(d.Width, d.Height)) { d.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".trends.png"); }
            d.Close();
        }
    }
}
