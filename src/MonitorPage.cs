// RevoScope - Display page: a map of your monitors, and the picture, colors and driver of the one you click.
// A new resolution, refresh rate or orientation goes back by itself after 15 seconds unless you keep it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

// the monitors as they stand next to each other. Click one to pick it
class MonitorMap : Control
{
    List<Monitor2> all = new List<Monitor2>(); string picked; public event EventHandler PickedChanged; static readonly Font Big = new Font("Segoe UI Semibold", 10.5f), Small = new Font("Segoe UI", 8.5f);
    public MonitorMap() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); TabStop = true; AccessibleRole = AccessibleRole.List; AccessibleName = "Your monitors"; }
    public void Put(List<Monitor2> l, string path) { all = l; picked = path; Monitor2 x = l.FirstOrDefault(y => y.Path == path); AccessibleDescription = x == null ? "" : x.Name + " is picked"; Invalidate(); }
    public string Picked { get { return picked; } }
    void Choose(string path) { if (path == picked) return; picked = path; Invalidate(); if (PickedChanged != null) PickedChanged(this, EventArgs.Empty); }
    List<RectangleF> Boxes()
    {
        List<RectangleF> l = new List<RectangleF>(); if (all.Count == 0) return l; float x0 = all.Min(m => m.X), y0 = all.Min(m => m.Y), w = all.Max(m => m.X + m.W) - x0, h = all.Max(m => m.Y + m.H) - y0, pad = Skin.S(10), k = Math.Min((Width - 2 * pad) / w, (Height - 2 * pad) / h), dx = (Width - w * k) / 2, dy = (Height - h * k) / 2, gap = Skin.S(2);
        foreach (Monitor2 m in all) l.Add(new RectangleF(dx + (m.X - x0) * k + gap, dy + (m.Y - y0) * k + gap, Math.Max(8, m.W * k - 2 * gap), Math.Max(8, m.H * k - 2 * gap))); return l;
    }
    int Hit(Point p) { return Boxes().FindIndex(r => r.Contains(p)); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); int i = Hit(e.Location); if (i >= 0) Choose(all[i].Path); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = Hit(e.Location) >= 0 ? Cursors.Hand : Cursors.Default; }
    protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (all.Count == 0 || e.KeyCode != Keys.Left && e.KeyCode != Keys.Right) return; List<Monitor2> l = all.OrderBy(m => m.X).ToList(); int i = l.FindIndex(m => m.Path == picked) + (e.KeyCode == Keys.Left ? -1 : 1); if (i >= 0 && i < l.Count) Choose(l[i].Path); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); } protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.Clear(Skin.Back); g.SmoothingMode = SmoothingMode.AntiAlias; List<RectangleF> l = Boxes(); const TextFormatFlags F = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        for (int i = 0; i < l.Count; i++)
        {
            Monitor2 m = all[i]; bool on = m.Path == picked; RectangleF r = l[i]; using (GraphicsPath p = Button.Shape(r)) { using (SolidBrush b = new SolidBrush(Skin.Panel)) g.FillPath(b, p); using (Pen q = new Pen(on ? Skin.Accent : Skin.Line, on ? 2f : 1f)) g.DrawPath(q, p); }
            int mid = (int)(r.Y + r.Height / 2), h = Skin.S(19); Rectangle a = new Rectangle((int)r.X + 4, mid - h - Skin.S(6), (int)r.Width - 8, h); TextRenderer.DrawText(g, m.Name, Big, a, on ? Skin.Text : Skin.Muted, F); a.Offset(0, h); TextRenderer.DrawText(g, m.W + " x " + m.H, Small, a, Skin.Muted, F); a.Offset(0, Skin.S(16)); TextRenderer.DrawText(g, Form1.HzWord(m.Hz) + (m.HdrOn ? ", HDR" : "") + (m.Main && all.Count > 1 ? ", main" : ""), Small, a, Skin.Muted, F);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(2, 2, Width - 4, Height - 4), Skin.Text, Skin.Back);
    }
}

// asks if the new picture is good, and answers no by itself
class KeepDialog : Form
{
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 250 }; readonly Stopwatch since = Stopwatch.StartNew(); public const int Seconds = 15;
    public KeepDialog(string what)
    {
        Text = "Display"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterScreen; TopMost = true; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f); ClientSize = new Size(Skin.S(440), Skin.S(160));
        Label h = new Label { Text = "Keep this picture?", Font = new Font("Segoe UI Semibold", 13f), Bounds = new Rectangle(Skin.S(18), Skin.S(16), Skin.S(404), Skin.S(28)) }, t = new Label { UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(20), Skin.S(50), Skin.S(402), Skin.S(50)) };
        Button go = new Button { Text = "Keep", DialogResult = DialogResult.Yes }, no = new Button { Text = "Go Back", DialogResult = DialogResult.Cancel }; no.SetBounds(Skin.S(326), Skin.S(112), Skin.S(96), Skin.S(32)); go.SetBounds(Skin.S(202), Skin.S(112), Skin.S(116), Skin.S(32));
        foreach (Button b in new[] { go, no }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; } go.FlatAppearance.BorderColor = Skin.Accent; Controls.AddRange(new Control[] { h, t, no, go }); CancelButton = AcceptButton = no;
        Action say = delegate { int left = Seconds - (int)since.Elapsed.TotalSeconds; if (left <= 0) { tick.Stop(); DialogResult = DialogResult.Cancel; return; } t.Text = what + ". The old one comes back in " + left + (left == 1 ? " second." : " seconds."); }; say(); tick.Tick += delegate { say(); }; tick.Start();
    }
    protected override void Dispose(bool on) { if (on) tick.Dispose(); base.Dispose(on); }
}

partial class Form1
{
    readonly Panel monPanel = new Panel(); readonly MonitorMap monMap = new MonitorMap(); readonly SoundCard monPicture = new SoundCard { Title = "Picture" }, monColor = new SoundCard { Title = "Colors and Driver" }; readonly System.Windows.Forms.Timer monTick = new System.Windows.Forms.Timer { Interval = 2000 };
    readonly Pick monSize = new Pick(), monHz = new Pick(), monTurn = new Pick(), monScale = new Pick(), monSdr = new Pick(), monHdrFile = new Pick(); readonly Button monHdr = new Button(), monMain = new Button(), monFind = new Button(), monWindows = new Button(); readonly Slide monBright = new Slide(), monContrast = new Slide(); readonly Label monBrightNo = new Label(), monContrastNo = new Label(), monDriver = new Label();
    bool monFill, monBusy, monAgain, monAsking; string monSig = "", monPicked, monCable; Monitor2 monNow; List<PictureMode> monModes = new List<PictureMode>(); List<Size> monSizes = new List<Size>(); List<int> monRates = new List<int>(); int monStep, monBest; List<string> monSdrFiles = new List<string>(), monHdrFiles = new List<string>();
    readonly Dictionary<byte, KeyValuePair<string, double>> monSend = new Dictionary<byte, KeyValuePair<string, double>>(); bool monSending;
    static readonly string[] Turns = { "Landscape", "Portrait", "Landscape (flipped)", "Portrait (flipped)" };
    public static string HzWord(int hz) { return (hz == 23 ? "23.976" : hz == 29 ? "29.97" : hz == 59 ? "59.94" : hz == 119 ? "119.88" : hz.ToString()) + " Hz"; }
    void Later2(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }

    void BuildMonitors()
    {
        monPanel.Dock = DockStyle.Fill; monPanel.Visible = false; monPanel.BackColor = Skin.Back; monPanel.AccessibleName = "Display"; int w = Skin.S(100); string[] none = { "-" };
        Drop(monSize, "Resolution", none, w); Drop(monHz, "Refresh rate", none, w); Drop(monTurn, "Orientation", Turns, w); Drop(monScale, "Scale", none, w); Drop(monSdr, "Color profile", none, w); Drop(monHdrFile, "Color profile for HDR", none, w);
        foreach (Button b in new[] { monHdr, monMain, monFind, monWindows }) Flat(b); monHdr.AccessibleName = "HDR"; monMain.Text = "Make This the Main Monitor"; monFind.Text = "Find the Maker's Driver"; monWindows.Text = "Windows Settings"; monBright.AccessibleName = "Brightness"; monContrast.AccessibleName = "Contrast";
        foreach (Label n in new[] { monBrightNo, monContrastNo }) { n.ForeColor = Skin.Text; n.BackColor = Skin.Panel; n.TextAlign = ContentAlignment.MiddleRight; } monDriver.ForeColor = Skin.Text; monDriver.BackColor = Skin.Panel; monDriver.UseMnemonic = false; monDriver.AutoEllipsis = true;
        string[] left = { "Resolution", "Refresh rate", "Orientation", "Scale", "HDR", "Main" }, right = { "Brightness", "Contrast", "Profile", "HDR profile", "Driver" }; for (int i = 0; i < 6; i++) monPicture.Lines.Add(new KeyValuePair<int, string>(SoundY(i), left[i])); for (int i = 0; i < 5; i++) monColor.Lines.Add(new KeyValuePair<int, string>(SoundY(i), right[i]));
        monPicture.Controls.AddRange(new Control[] { monSize, monHz, monTurn, monScale, monHdr, monMain }); monColor.Controls.AddRange(new Control[] { monBright, monBrightNo, monContrast, monContrastNo, monSdr, monHdrFile, monDriver, monFind, monWindows });
        foreach (Pick p in new[] { monSize, monHz, monTurn, monScale, monSdr, monHdrFile }) { p.AutoSize = false; p.TextAlign = ContentAlignment.MiddleLeft; }
        monPanel.Controls.Add(monMap); monPanel.Controls.Add(monPicture); monPanel.Controls.Add(monColor); monPanel.Resize += delegate { MonLayout(); };
        monMap.PickedChanged += delegate { monPicked = monMap.Picked; monSig = ""; monCable = null; MonSay("", false); MonLook(); };
        monSize.SelectedIndexChanged += delegate { if (monFill || monNow == null) return; Size s = monSizes[monSize.SelectedIndex]; List<int> r = monModes.Where(m => m.W == s.Width && m.H == s.Height).Select(m => m.Hz).ToList(); int hz = r.Contains(monNow.Hz) ? monNow.Hz : r.Where(v => v <= monNow.Hz).DefaultIfEmpty(r.Max()).Max(); MonMode(s.Width, s.Height, hz, monNow.Turn); };
        monHz.SelectedIndexChanged += delegate { if (!monFill && monNow != null) MonMode(monNow.W, monNow.H, monRates[monHz.SelectedIndex], monNow.Turn); }; monTurn.SelectedIndexChanged += delegate { if (!monFill && monNow != null) MonMode(monNow.W, monNow.H, monNow.Hz, monTurn.SelectedIndex); };
        monScale.SelectedIndexChanged += delegate { if (monFill || monNow == null) return; Monitor2 x = monNow; int was = monStep, to = monScale.SelectedIndex; string a = MonScaleWord(was), b = MonScaleWord(to); MonDo(delegate { Monitors.SetScale(x, to); }, "scale|" + x.Path, x.Name + " scale", a + " to " + b, was.ToString()); };
        monHdr.Click += delegate { if (monNow == null) return; Monitor2 x = monNow; bool on = !x.HdrOn; MonDo(delegate { Monitors.SetHdr(x, on); }, "hdr|" + x.Path, x.Name + " HDR", on ? "Off to On" : "On to Off", on ? "0" : "1"); };
        monMain.Click += delegate { if (monNow == null || monNow.Main) return; Monitor2 x = monNow; string old = null; try { old = Monitors.List().Where(y => y.Main).Select(y => y.Path).FirstOrDefault(); } catch (Exception) { } MonDo(delegate { Monitors.MakeMain(x); }, "main|main", "Main monitor", "To " + x.Name, old); };
        monSdr.SelectedIndexChanged += delegate { if (!monFill) MonColor(false); }; monHdrFile.SelectedIndexChanged += delegate { if (!monFill) MonColor(true); };
        monBright.Moved += delegate { monBrightNo.Text = Math.Round(monBright.At * 100) + " %"; MonCable(Monitors.Brightness, monBright.At); }; monContrast.Moved += delegate { monContrastNo.Text = Math.Round(monContrast.At * 100) + " %"; MonCable(Monitors.Contrast, monContrast.At); };
        monFind.Click += delegate { if (monNow != null) try { Process.Start("https://www.google.com/search?q=" + Uri.EscapeDataString(monNow.Name + " monitor driver")); } catch (Exception) { } }; monWindows.Click += delegate { try { Process.Start("ms-settings:display"); } catch (Exception) { } };
        monTick.Tick += delegate { if (view != 25) { monTick.Stop(); return; } if (drawn) MonLook(); };
    }
    void MonLayout()
    {
        int gap = Skin.S(12), left = Skin.S(8), w = (monPanel.Width - left - 2 * gap) / 2, x = Skin.S(112), row = Skin.S(30), h = Skin.S(48 + 6 * 40 + 44); if (w < Skin.S(260)) return; int top = Math.Max(Skin.S(110), Math.Min(Skin.S(210), monPanel.Height - h - 2 * gap)), r = w - x - Skin.S(16), n = Skin.S(48);
        monMap.SetBounds(left, Skin.S(4), 2 * w + gap, top - Skin.S(4)); monPicture.SetBounds(left, top + gap / 2, w, h); monColor.SetBounds(left + w + gap, top + gap / 2, w, h);
        Control[] a = { monSize, monHz, monTurn, monScale }; for (int i = 0; i < 4; i++) a[i].SetBounds(x, SoundY(i), r, row); monHdr.SetBounds(x, SoundY(4), Skin.S(90), row); monMain.SetBounds(x, SoundY(5), Math.Min(r, Skin.S(220)), row);
        monBright.SetBounds(x - Skin.S(9), SoundY(0), r - n + Skin.S(9), row); monBrightNo.SetBounds(x + r - n, SoundY(0), n, row); monContrast.SetBounds(x - Skin.S(9), SoundY(1), r - n + Skin.S(9), row); monContrastNo.SetBounds(x + r - n, SoundY(1), n, row); monSdr.SetBounds(x, SoundY(2), r, row); monHdrFile.SetBounds(x, SoundY(3), r, row);
        monDriver.SetBounds(x, SoundY(4) + Skin.S(6), r, Skin.S(40)); int k = Math.Min(Skin.S(180), (r - Skin.S(8)) * 11 / 20); monFind.SetBounds(x, SoundY(5) + Skin.S(8), k, row); monWindows.SetBounds(x + k + Skin.S(8), SoundY(5) + Skin.S(8), Math.Min(Skin.S(150), r - k - Skin.S(8)), row);
    }
    void MonView(int v) { bool on = v == 25; monPanel.Visible = on; if (!on) { monTick.Stop(); return; } monSig = ""; monCable = null; MonLayout(); MonLook(); monTick.Start(); }
    void MonSay(string t, bool bad) { monPicture.Say(t, bad); }

    // ---- looking, on another thread: some monitors take their time
    void MonLook()
    {
        if (monAsking) return; if (monBusy) { monAgain = true; return; } monBusy = true; string want = monPicked, had = monSig, cable = monCable;
        ThreadPool.QueueUserWorkItem(delegate
        {
            List<Monitor2> l = null; Monitor2 x = null; List<PictureMode> modes = null; int[] scales = null; int step = -1, best = -1; string sdr = null, hdr = null, sig = ""; List<Monitors.ColorProfile> files = null; string bad = null;
            try
            {
                l = Monitors.List(); x = l.FirstOrDefault(y => y.Path == want) ?? l.FirstOrDefault();
                if (x != null) { scales = Monitors.Scales(x, out step, out best); sdr = Monitors.ColorNow(x, false); hdr = Monitors.ColorNow(x, true); sig = string.Join("|", l.Select(y => y.Path + y.W + "," + y.H + "," + y.Hz + "," + y.Turn + "," + y.X + "," + y.Y + y.HdrOn)) + x.Path + step + sdr + "/" + hdr; if (sig != had) { modes = Monitors.Modes(x); files = Monitors.ColorProfiles(); } }
            }
            catch (Exception e) { bad = e.Message; }
            Later2(delegate { monBusy = false; if (monAgain) { monAgain = false; MonLook(); return; } if (bad != null) { MonSay("Windows didn't say which monitors there are. " + bad, true); return; } if (sig != had) MonShow(l, x, modes, scales, step, best, sdr, hdr, files, sig); });
            if (x != null && cable != x.Path) { double b = Monitors.Read(x.Gdi, Monitors.Brightness), c = Monitors.Read(x.Gdi, Monitors.Contrast); string p = x.Path; Later2(delegate { if (monNow == null || monNow.Path != p) return; monCable = p; MonLevel(monBright, monBrightNo, b); MonLevel(monContrast, monContrastNo, c); monColor.Say(b < 0 && c < 0 ? "This monitor doesn't take brightness over its cable. Some have a DDC/CI switch in their own menu." : MonHint(), false); }); }
        });
    }
    static void MonLevel(Slide s, Label n, double v) { if (s.Dragging) return; s.Enabled = v >= 0; s.Dim = v < 0; s.At = (float)Math.Max(0, v); n.Text = v < 0 ? "-" : Math.Round(v * 100) + " %"; }
    string MonHint() { return monNow != null && monNow.HdrOn && monHdrFile.Enabled && monHdrFile.SelectedIndex <= 0 ? "HDR is on without an HDR profile. The Windows HDR Calibration app makes one." : ""; }
    int[] monScales; string MonScaleWord(int i) { return monScales == null || i < 0 || i >= monScales.Length ? "?" : monScales[i] + " %"; }
    void MonShow(List<Monitor2> l, Monitor2 x, List<PictureMode> modes, int[] scales, int step, int best, string sdr, string hdr, List<Monitors.ColorProfile> files, string sig)
    {
        monFill = true;
        try
        {
            monSig = sig; monNow = x; monPicked = x == null ? null : x.Path; monMap.Put(l, monPicked); foreach (Control c in new Control[] { monSize, monHz, monTurn, monScale, monHdr, monMain, monSdr, monHdrFile, monFind }) c.Enabled = x != null; if (x == null) { MonSay("No monitor found.", true); return; }
            monModes = modes; long most = modes.Count == 0 ? 0 : modes.Max(m => (long)m.W * m.H); monSizes = modes.Where(m => Math.Min(m.W, m.H) >= 720 || x.Same(m)).Select(m => new Size(m.W, m.H)).Distinct().ToList(); if (!monSizes.Contains(new Size(x.W, x.H))) monSizes.Insert(0, new Size(x.W, x.H));
            SoundPut(monSize, monSizes.Select(s => s.Width + " x " + s.Height + ((long)s.Width * s.Height == most ? "  (highest)" : "")).ToArray(), monSizes.IndexOf(new Size(x.W, x.H)));
            monRates = modes.Where(x.Same).Select(m => m.Hz).Distinct().ToList(); if (!monRates.Contains(x.Hz)) monRates.Insert(0, x.Hz); SoundPut(monHz, monRates.Select(HzWord).ToArray(), monRates.IndexOf(x.Hz)); SoundPut(monTurn, Turns, x.Turn);
            monScales = scales; monStep = step; monBest = best; monScale.Enabled = scales != null; SoundPut(monScale, scales == null ? new[] { "Unknown" } : scales.Select((v, i) => v + " %" + (i == best ? "  (recommended)" : "")).ToArray(), scales == null ? 0 : step);
            monHdr.Enabled = x.HdrCan; monHdr.Text = !x.HdrCan ? "No HDR" : x.HdrOn ? "On" : "Off"; monHdr.ForeColor = x.HdrOn ? Skin.Accent : Skin.Text; monMain.Enabled = !x.Main; monMain.Text = x.Main ? "This Is the Main Monitor" : "Make This the Main Monitor";
            MonFiles(monSdr, monSdrFiles, files.Where(f => !f.Hdr), sdr); MonFiles(monHdrFile, monHdrFiles, files.Where(f => f.Hdr), hdr); monHdrFile.Enabled = x.HdrCan;
            MonitorDriver d = x.Driver; monDriver.Text = d == null ? "Windows didn't say." : d.Generic ? "Windows' own. The maker's only adds a name and a color profile." : d.Name + (d.Date == "" ? "" : ", " + d.Date) + (d.Profile == null ? ". It has no color profile." : d.HasProfile ? ". Color profile installed." : ". Its color profile is missing."); monDriver.ForeColor = d != null && !d.Generic && d.Profile != null && !d.HasProfile ? Skin.Warm : Skin.Text; if (monCable == x.Path && monBright.Enabled) monColor.Say(MonHint(), false);
        }
        finally { monFill = false; }
    }
    static void MonFiles(Pick p, List<string> keep, IEnumerable<Monitors.ColorProfile> files, string now) { keep.Clear(); keep.Add(null); keep.AddRange(files.Select(f => f.File)); int at = now == null ? 0 : keep.FindIndex(f => string.Equals(f, now, StringComparison.OrdinalIgnoreCase)); if (at < 0) { keep.Add(now); at = keep.Count - 1; } SoundPut(p, keep.Select(f => f == null ? "None chosen" : System.IO.Path.GetFileNameWithoutExtension(f).Trim()).ToArray(), at); if (now != null) p.Offer(0, false); }

    // ---- changing
    bool MonFree() { if (gearKept != null) { MonSay("The phone is being asked if the new refresh rate is good. Wait for the answer first.", true); monSig = ""; MonLook(); return false; } if (!Gaming) return true; MonSay("A game is running. Changing the monitor now could minimize or crash it, so close it first.", true); monSig = ""; MonLook(); return false; }
    void MonNote(string id, string name, string what, string old) { if (TestMode == 0) Note("Display", id, name, what, old); }
    void MonDo(Action a, string id, string name, string what, string old)
    {
        if (!MonFree()) return; try { a(); MonNote(id, name, what, old); MonSay(name + ": " + what.Substring(0, 1).ToLowerInvariant() + what.Substring(1) + ".", false); } catch (Exception e) { MonSay(e.Message, true); } monSig = ""; MonLook();
    }
    void MonMode(int w, int h, int hz, int turn)
    {
        if (!MonFree()) return; Monitor2 x = monNow; Monitors.Kept was; try { was = Monitors.Keep(); } catch (Exception e) { MonSay(e.Message, true); return; } bool side = ((turn ^ x.Turn) & 1) != 0; string a = x.W + " x " + x.H + ", " + HzWord(x.Hz) + ", " + Turns[x.Turn], b = (side ? h + " x " + w : w + " x " + h) + ", " + HzWord(hz) + ", " + Turns[turn]; monAsking = true;
        try
        {
            Monitors.Try(x, w, h, hz, turn); bool keep; using (KeepDialog d = new KeepDialog(x.Name + ": " + b)) keep = d.ShowDialog() == DialogResult.Yes;
            if (keep) { Monitors.SaveNow(); MonNote("mode|" + x.Path, x.Name + " picture", a + " to " + b, x.W + "," + x.H + "," + x.Hz + "," + x.Turn); MonSay("Kept.", false); } else { Monitors.Back(was); MonSay("The old picture is back.", false); }
        }
        catch (Exception e) { try { Monitors.Back(was); } catch (Exception) { } MonSay(e.Message, true); }
        finally { monAsking = false; } monSig = ""; MonLook();
    }
    void MonColor(bool hdr)
    {
        Monitor2 x = monNow; if (x == null) return; string to = hdr ? monHdrFiles[monHdrFile.SelectedIndex] : monSdrFiles[monSdr.SelectedIndex]; if (to == null) return;
        try { string old = Monitors.ColorNow(x, hdr); Monitors.SetColor(x, to, hdr); MonNote((hdr ? "hdrfile|" : "file|") + x.Path, x.Name + (hdr ? " HDR profile" : " color profile"), (old ?? "None") + " to " + to, old); monColor.Say("", false); } catch (Exception e) { monColor.Say("Windows didn't take that profile. " + e.Message, true); } monSig = ""; MonLook();
    }
    void MonCable(byte code, double v)   // only the newest value counts while you drag
    {
        if (monNow == null) return; lock (monSend) { monSend[code] = new KeyValuePair<string, double>(monNow.Gdi, v); if (monSending) return; monSending = true; }
        ThreadPool.QueueUserWorkItem(delegate { while (true) { byte c; KeyValuePair<string, double> k; lock (monSend) { if (monSend.Count == 0) { monSending = false; return; } c = monSend.Keys.First(); k = monSend[c]; monSend.Remove(c); } bool ok = false; try { ok = Monitors.Write(k.Key, c, k.Value); } catch (Exception) { } if (!ok) Later2(delegate { monColor.Say("The monitor didn't take that. Some lock brightness in HDR or in certain picture modes.", true); }); Thread.Sleep(50); } });
    }
    int MonUndo(Change c)   // 0 when it worked
    {
        if (Gaming) throw new InvalidOperationException("A game is running. Close it first."); int cut = c.Id.IndexOf('|'); string what = c.Id.Substring(0, cut), path = what == "main" ? c.Old : c.Id.Substring(cut + 1); Monitor2 x = Monitors.List().FirstOrDefault(y => y.Path == path); if (x == null) throw new InvalidOperationException("That monitor isn't connected.");
        if (what == "mode") { int[] n = c.Old.Split(',').Select(int.Parse).ToArray(); bool side = ((n[3] ^ x.Turn) & 1) != 0; Monitors.Try(x, side ? n[1] : n[0], side ? n[0] : n[1], n[2], n[3]); Monitors.SaveNow(); } else if (what == "scale") Monitors.SetScale(x, int.Parse(c.Old)); else if (what == "hdr") Monitors.SetHdr(x, c.Old == "1"); else if (what == "main") Monitors.MakeMain(x); else if (what == "file" || what == "hdrfile") Monitors.SetColor(x, c.Old, what == "hdrfile"); else return 87; return 0;
    }

    // test mode: uses the page on the second monitor. First the picture goes back by itself, then it is kept and undone
    static void TestWait(int ms) { Stopwatch w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(20); } }
    public void TestMonitors(string file)
    {
        List<string> o = new List<string>(); Func<Monitor2> two = () => Monitors.List().First(m => !m.Main); Monitor2 was = two(); Action<string, bool> say = (t, ok) => o.Add((ok ? "pass  " : "FAIL  ") + t);
        try
        {
            monPicked = was.Path; monSig = ""; MonLook(); TestWait(2500); say("second monitor picked: " + monNow.Name, monNow.Path == was.Path); int sixty = monRates.IndexOf(60); int seen = 0; System.Windows.Forms.Timer look = new System.Windows.Forms.Timer { Interval = 4000 };
            look.Tick += delegate { look.Stop(); seen = two().Hz; KeepDialog d = Application.OpenForms.OfType<KeepDialog>().FirstOrDefault(); if (d != null) using (Bitmap b = new Bitmap(d.Width, d.Height)) { d.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".keep.png"); } }; look.Start();
            Stopwatch w = Stopwatch.StartNew(); monHz.SelectedIndex = sixty; say("60 Hz while it asks", seen == 60); TestWait(3000); say("nobody answered, back to " + was.Hz + " after " + (int)w.Elapsed.TotalSeconds + " s", two().Hz == was.Hz && monHz.SelectedIndex == monRates.IndexOf(was.Hz)); say("position the same", two().X == was.X && two().Y == was.Y);
            System.Windows.Forms.Timer yes = new System.Windows.Forms.Timer { Interval = 2500 }; yes.Tick += delegate { yes.Stop(); foreach (KeepDialog d in Application.OpenForms.OfType<KeepDialog>().ToList()) d.DialogResult = DialogResult.Yes; }; yes.Start(); monHz.SelectedIndex = sixty; TestWait(3000); say("kept 60 Hz", two().Hz == 60);
            MonUndo(new Change { Id = "mode|" + was.Path, Old = was.W + "," + was.H + "," + was.Hz + "," + was.Turn }); TestWait(4500); say("undone, page shows it", two().Hz == was.Hz && monHz.SelectedIndex == monRates.IndexOf(was.Hz)); say("nothing written to Undo Changes in test mode", TestMode != 0);
        }
        catch (Exception e) { o.Add("FAIL  " + e); } finally { Monitor2 n = two(); if (n.Hz != was.Hz) { Monitors.Try(n, was.W, was.H, was.Hz, was.Turn); Monitors.SaveNow(); o.Add("put back at the end"); } System.IO.File.WriteAllLines(file + ".try.txt", o); }
    }
}
