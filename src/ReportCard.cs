// RevoScope - 1-click shareable PNG summary card for any game session or capture report.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

class CardInfo
{
    public string Title = "", Subtitle = "", Route = "", HardwareLine = "";
    public double Fps = double.NaN, Low1 = double.NaN, FrameMs = double.NaN, Lag = double.NaN;
    public int Stutters, RefreshHz = 60;
    public List<string> CpuStats = new List<string>(), GpuStats = new List<string>(), MemStats = new List<string>();
}

static class ReportCard
{
    static double ParseNum(string s)
    {
        if (string.IsNullOrEmpty(s)) return double.NaN;
        Match m = Regex.Match(s, @"[-+]?\d+(\.\d+)?");
        double v;
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN;
    }

    static string ShortName(string n)
    {
        if (string.IsNullOrEmpty(n)) return "";
        foreach (string x in new[] { "AMD ", "NVIDIA ", "Intel ", "GeForce ", "Radeon ", "(R)", "(TM)", "Core " }) n = n.Replace(x, "");
        return Regex.Replace(n, @"\s+", " ").Trim();
    }

    public static CardInfo Build(string key, string reportText, Recording rec, double selA, double selB, bool hasSel, int hz, Snap snap)
    {
        CardInfo d = new CardInfo { RefreshHz = Math.Max(30, hz) };
        string[] lines = (reportText ?? "").Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        d.Title = lines.Length > 0 && lines[0].Trim().Length > 0 ? lines[0].Trim() : key;
        d.Subtitle = lines.Length > 1 ? lines[1].Trim() : "";
        if (hasSel && rec != null) d.Subtitle += "  •  Selected range";

        Recording.Figures f = rec != null ? (hasSel ? rec.Work(selA, selB) : rec.Work(0, rec.Length)) : null;
        if (f != null)
        {
            d.Fps = f.Fps;
            d.Low1 = f.Low1;
            d.Stutters = f.Stutters;
            d.FrameMs = f.Ms;
            d.Lag = !double.IsNaN(f.Input) ? f.Input : f.Lag;
        }

        string section = "";
        foreach (string raw in lines.Skip(1))
        {
            if (raw.Length > 0 && raw[0] != ' ') { section = raw; continue; }
            string[] w = Regex.Split(raw.Trim(), @"\s{2,}");
            if (w.Length < 2) continue;
            if (section.StartsWith("PERFORMANCE"))
            {
                if (w[0] == "Display path") d.Route = w[1];
                if (f == null)
                {
                    if (w[0] == "Average FPS") d.Fps = ParseNum(w[1]);
                    else if (w[0] == "1% low FPS") d.Low1 = ParseNum(w[1]);
                    else if (w[0] == "Stutters") { double sv = ParseNum(w[1]); if (!double.IsNaN(sv)) d.Stutters = (int)Math.Round(sv); }
                    else if (w[0] == "Average frame time") d.FrameMs = ParseNum(w[1]);
                    else if (w[0] == "Input to screen" && double.IsNaN(d.Lag)) d.Lag = ParseNum(w[1]);
                    else if (w[0] == "Frame start to screen" && double.IsNaN(d.Lag)) d.Lag = ParseNum(w[1]);
                }
            }
            else if (section.StartsWith("HARDWARE"))
            {
                string lbl = w[0].Replace(" used", "");
                string row = w.Length >= 3 ? (lbl + ":  " + w[1] + " / " + w[2]) : (lbl + ":  " + w[1]);
                string k = w[0];
                if (k.StartsWith("CPU")) d.CpuStats.Add(row.Replace("CPU ", ""));
                else if (k.StartsWith("GPU")) d.GpuStats.Add(row.Replace("GPU ", ""));
                else if (k.StartsWith("VRAM") || k.StartsWith("RAM")) d.MemStats.Add(row);
            }
        }

        if (snap != null)
        {
            Hw cpu = snap.Hardware.FirstOrDefault(h => h.Type == "Cpu");
            Hw gpu = snap.Hardware.Where(h => h.Type.StartsWith("Gpu")).OrderBy(h => Checkup.Built(h.Name) ? 1 : 0).FirstOrDefault();
            List<string> hw = new List<string>();
            if (cpu != null) hw.Add(ShortName(cpu.Name));
            if (gpu != null) hw.Add(ShortName(gpu.Name));
            d.HardwareLine = string.Join("   •   ", hw.Where(x => x.Length > 0));
        }
        return d;
    }

    static string Fmt(double v, string fmt) { return double.IsNaN(v) || double.IsInfinity(v) || v <= 0 ? "-" : v.ToString(fmt, CultureInfo.CurrentCulture); }
    static float ArcSweep(double v, int hz) { return double.IsNaN(v) || v <= 0 ? 0 : (float)(300.0 * Math.Max(0, Math.Min(1, v / Math.Max(30, hz)))); }

    public static Bitmap Render(CardInfo d)
    {
        const int W = 960, H = 468;
        Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Skin.Back);

            RectangleF card = new RectangleF(18, 18, W - 36, H - 36);
            using (GraphicsPath cp = Round(card, 14))
            {
                using (SolidBrush cb = new SolidBrush(Skin.Panel)) g.FillPath(cb, cp);
                using (Pen border = new Pen(Skin.Line, 1.5f)) g.DrawPath(border, cp);
                g.SetClip(cp);
                using (SolidBrush ab = new SolidBrush(Skin.Accent)) g.FillRectangle(ab, card.Left, card.Top, card.Width, 4);
                g.ResetClip();
            }

            TextFormatFlags ff = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            Color gold = Skin.Style == 2 && Skin.Scheme == 0 ? Color.FromArgb(255, 180, 92) : Button.Mix(Skin.Accent, Color.White, 0.25);

            // Header
            using (Font tf = new Font("Segoe UI Semibold", 20f))
            using (Font sf = new Font("Segoe UI", 10.5f))
            {
                TextRenderer.DrawText(g, d.Title, tf, new Point(46, 40), Skin.Text, ff);
                TextRenderer.DrawText(g, d.Subtitle, sf, new Point(48, 76), Skin.Muted, ff);
                if (!string.IsNullOrEmpty(d.Route))
                {
                    Size rs = TextRenderer.MeasureText(g, d.Route, sf, Size.Empty, ff);
                    int pw = rs.Width + 24, px = W - 46 - pw, py = 46;
                    RectangleF pill = new RectangleF(px, py, pw, 28);
                    using (GraphicsPath pp = Round(pill, 14))
                    using (SolidBrush pb = new SolidBrush(Button.Mix(Skin.Back, Skin.Accent, 0.14)))
                    using (Pen pe = new Pen(Button.Mix(Skin.Line, Skin.Accent, 0.45)))
                    { g.FillPath(pb, pp); g.DrawPath(pe, pp); }
                    TextRenderer.DrawText(g, d.Route, sf, new Rectangle(px, py, pw, 28), Skin.Accent, ff | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }

            // Hero Glance Ring + 4 KPI columns
            float ringD = 128, rx = 46, ry = 116;
            Color track = Button.Mix(Skin.Panel, Skin.Line, 0.6);
            RectangleF outer = new RectangleF(rx + 2, ry + 2, ringD - 4, ringD - 4);
            RectangleF main = RectangleF.Inflate(outer, -10, -10);
            RectangleF core = RectangleF.Inflate(main, -8, -8);
            using (SolidBrush kb = new SolidBrush(Button.Mix(Skin.Back, Color.Black, 0.45))) g.FillEllipse(kb, core);
            using (Pen kp = new Pen(Button.Mix(Skin.Accent, Color.White, 0.65), 1.4f)) g.DrawEllipse(kp, core);
            using (Pen p = new Pen(track, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, outer, 120, 300);
            using (Pen p = new Pen(track, 7) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, main, 120, 300);
            float ls = ArcSweep(d.Low1, d.RefreshHz), fs = ArcSweep(d.Fps, d.RefreshHz);
            if (ls > 1) using (Pen p = new Pen(gold, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, outer, 120, ls);
            if (fs > 1) using (Pen p = new Pen(Skin.Accent, 7) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, main, 120, fs);

            using (Font big = new Font("Segoe UI Semibold", 30f))
            using (Font sm = new Font("Segoe UI", 9.5f))
            {
                string fv = Fmt(d.Fps, "0");
                Size ms = TextRenderer.MeasureText(g, fv, big, Size.Empty, ff);
                float cx = rx + ringD / 2f, cy = ry + ringD / 2f;
                TextRenderer.DrawText(g, fv, big, new Point((int)(cx - ms.Width / 2f), (int)(cy - 28)), Skin.Text, ff);
                Size asz = TextRenderer.MeasureText(g, "avg FPS", sm, Size.Empty, ff);
                TextRenderer.DrawText(g, "avg FPS", sm, new Point((int)(cx - asz.Width / 2f), (int)(cy + 18)), Skin.Muted, ff);
            }

            string[] kpiVals = { Fmt(d.Low1, "0"), d.Stutters.ToString(), Fmt(d.FrameMs, "0.0"), Fmt(d.Lag, "0.0") };
            string[] kpiUnits = { "FPS", "", "ms", "ms" };
            string[] kpiNames = { "1% Low", d.Stutters == 1 ? "Stutter" : "Stutters", "Frame Time", "Frame to Screen" };
            using (Font kv = new Font("Segoe UI Semibold", 24f))
            using (Font ku = new Font("Segoe UI", 10.5f))
            using (Font kn = new Font("Segoe UI", 10f))
            {
                int colX = 216, colW = 175, midY = 174;
                for (int i = 0; i < 4; i++)
                {
                    int x = colX + i * colW;
                    Size vs = TextRenderer.MeasureText(g, kpiVals[i], kv, Size.Empty, ff);
                    Color vc = i == 0 ? gold : (i == 1 && d.Stutters >= 15 ? Skin.Hot : Skin.Text);
                    TextRenderer.DrawText(g, kpiVals[i], kv, new Point(x, midY - 26), vc, ff);
                    if (kpiUnits[i].Length > 0 && kpiVals[i] != "-")
                        TextRenderer.DrawText(g, kpiUnits[i], ku, new Point(x + vs.Width + 5, midY - 8), Skin.Muted, ff);
                    TextRenderer.DrawText(g, kpiNames[i], kn, new Point(x, midY + 18), Skin.Muted, ff);
                }
            }

            // Hardware 3-card strip
            string[] titles = { "CPU", "GPU", "MEMORY" };
            List<string>[] groups = { d.CpuStats, d.GpuStats, d.MemStats };
            int cardY = 266, cardH = 122, gap = 16, cw = (W - 92 - 2 * gap) / 3;
            using (Font hf = new Font("Segoe UI Semibold", 9.5f))
            using (Font bf = new Font("Segoe UI", 9.2f))
            {
                for (int i = 0; i < 3; i++)
                {
                    int x = 46 + i * (cw + gap);
                    RectangleF sub = new RectangleF(x, cardY, cw, cardH);
                    using (GraphicsPath sp = Round(sub, 10))
                    using (SolidBrush sb = new SolidBrush(Skin.Back))
                    using (Pen se = new Pen(Skin.Line))
                    { g.FillPath(sb, sp); g.DrawPath(se, sp); }
                    TextRenderer.DrawText(g, titles[i], hf, new Point(x + 14, cardY + 11), Skin.Accent, ff);
                    if (groups[i].Count > 0) using (Font pf = new Font("Segoe UI", 8f)) TextRenderer.DrawText(g, "avg / peak", pf, new Rectangle(x + 14, cardY + 12, cw - 28, 16), Skin.Muted, ff | TextFormatFlags.Right);
                    int ly = cardY + 36;
                    List<string> lines = groups[i].Take(4).ToList();
                    if (lines.Count == 0) TextRenderer.DrawText(g, "No readings saved", bf, new Point(x + 14, ly), Skin.Muted, ff);
                    else foreach (string ln in lines)
                    {
                        TextRenderer.DrawText(g, ln, bf, new Rectangle(x + 14, ly, cw - 24, 19), Skin.Text, ff | TextFormatFlags.EndEllipsis);
                        ly += 20;
                    }
                }
            }

            // Footer
            using (Pen sep = new Pen(Skin.Line)) g.DrawLine(sep, 46, 405, W - 46, 405);
            using (Font ft = new Font("Segoe UI", 9.5f))
            using (Font fb = new Font("Segoe UI Semibold", 10f))
            {
                TextRenderer.DrawText(g, d.HardwareLine, ft, new Rectangle(46, 413, 560, 24), Skin.Muted, ff | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                string brand = "RevoScope\u2122", tag = "  •  Free & Open Source";
                Size ts = TextRenderer.MeasureText(g, tag, ft, Size.Empty, ff);
                Size bs = TextRenderer.MeasureText(g, brand, fb, Size.Empty, ff);
                int rxEnd = W - 46;
                TextRenderer.DrawText(g, tag, ft, new Point(rxEnd - ts.Width, 416), Skin.Muted, ff);
                TextRenderer.DrawText(g, brand, fb, new Point(rxEnd - ts.Width - bs.Width, 415), Skin.Accent, ff);
            }
        }
        return bmp;
    }

    static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = radius * 2;
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

class CardDialog : Form
{
    readonly Bitmap bmp;
    readonly Label note = new Label();

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4); }

    public CardDialog(Bitmap image, string defaultName)
    {
        bmp = image;
        Text = "Share Report Card";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Skin.Back; ForeColor = Skin.Text;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(Skin.S(820), Skin.S(458));

        PictureBox pic = new PictureBox { Image = bmp, SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill, BackColor = Skin.Back };
        Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = Skin.S(54), BackColor = Skin.Back };
        note.AutoSize = true; note.ForeColor = Skin.Accent; note.Location = new Point(Skin.S(20), Skin.S(17)); note.Text = "Ready to share on Discord or Reddit.";

        Button copy = new Button { Text = "Copy Image", Role = 1, Size = new Size(Skin.S(118), Skin.S(32)), FlatStyle = FlatStyle.Flat, BackColor = Skin.Panel, ForeColor = Skin.Text };
        Button save = new Button { Text = "Save PNG...", Size = new Size(Skin.S(110), Skin.S(32)), FlatStyle = FlatStyle.Flat, BackColor = Skin.Panel, ForeColor = Skin.Text };
        Button close = new Button { Text = "Close", DialogResult = DialogResult.Cancel, Size = new Size(Skin.S(88), Skin.S(32)), FlatStyle = FlatStyle.Flat, BackColor = Skin.Panel, ForeColor = Skin.Text };
        copy.FlatAppearance.BorderColor = Skin.Accent; save.FlatAppearance.BorderColor = Skin.Line; close.FlatAppearance.BorderColor = Skin.Line;

        int right = ClientSize.Width - Skin.S(20);
        close.Location = new Point(right - close.Width, Skin.S(11));
        save.Location = new Point(close.Left - save.Width - Skin.S(8), Skin.S(11));
        copy.Location = new Point(save.Left - copy.Width - Skin.S(8), Skin.S(11));

        copy.Click += delegate
        {
            try { Clipboard.SetImage(bmp); note.ForeColor = Skin.Accent; note.Text = "Copied to Clipboard!"; }
            catch (Exception ex) { note.ForeColor = Skin.Hot; note.Text = "Copy failed: " + ex.Message; }
        };
        save.Click += delegate
        {
            string safe = string.Concat((defaultName ?? "Report").Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            using (SaveFileDialog dlg = new SaveFileDialog { InitialDirectory = Session.Folder, Filter = "PNG Image|*.png", FileName = safe + " - Card.png" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { bmp.Save(dlg.FileName, ImageFormat.Png); note.ForeColor = Skin.Accent; note.Text = "Saved " + Path.GetFileName(dlg.FileName); }
                catch (Exception ex) { note.ForeColor = Skin.Hot; note.Text = "Save failed: " + ex.Message; }
            }
        };

        bottom.Controls.AddRange(new Control[] { note, copy, save, close });
        Controls.Add(pic);
        Controls.Add(bottom);
        CancelButton = close;
        FormClosed += delegate { pic.Image = null; bmp.Dispose(); };
    }
}

partial class Form1
{
    readonly Button shareCard = new Button();

    void ShareCurrentCard()
    {
        if (list.SelectedItems.Count != 1) { Message("Share Report Card", "Pick one report first", "Select a single session or capture in the list to build its card."); return; }
        string key = list.SelectedItem as string;
        CardInfo info = ReportCard.Build(key, report.Text, cutView.R, cutView.A, cutView.B, cutView.Has, TopHz(), snap);
        Bitmap bmp = ReportCard.Render(info);
        using (CardDialog d = new CardDialog(bmp, key)) d.ShowDialog(this);
    }

    public void TestCard(string file)
    {
        if (list.SelectedItems.Count != 1 && list.Items.Count > 0) list.SelectedIndex = 0;
        if (list.SelectedItems.Count != 1) return;
        string key = list.SelectedItem as string;
        CardInfo info = ReportCard.Build(key, report.Text, cutView.R, cutView.A, cutView.B, cutView.Has, TopHz(), snap);
        using (Bitmap bmp = ReportCard.Render(info)) bmp.Save(file + ".card.png", ImageFormat.Png);
    }
}
