// RevoScope - the frame around every page: the sidebar, the page title and moving between pages.
// The sidebar and the title stay exactly where they are on every page. Only the content changes.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class NavButton : Button
{
    public string Glyph = ""; public bool On, Off; bool over;   // Off: this PC can't show the page
    static readonly Font Icons = new Font("Segoe MDL2 Assets", 11f), Normal = new Font("Segoe UI", 10f), Bold = new Font("Segoe UI Semibold", 10f);
    public NavButton() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; }
    protected override void OnMouseEnter(EventArgs e) { over = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { over = false; base.OnMouseLeave(e); Invalidate(); }
    static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Color fill = On ? Skin.Pick : over ? Mix(Skin.Panel, Skin.Pick, 0.5) : Skin.Panel; g.Clear(Skin.Panel);
        if (On || over) { g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using (System.Drawing.Drawing2D.GraphicsPath q = Shape(new RectangleF(Skin.S(8), Skin.S(1), Width - Skin.S(16), Height - Skin.S(2)))) using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, q); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default; } TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, Glyph, Icons, new Rectangle(Skin.S(18), Skin.S(1), Skin.S(24), Height), On ? Skin.Accent : Skin.Muted, f); TextRenderer.DrawText(g, Text, On ? Bold : Normal, new Rectangle(Skin.S(48), 0, Width - Skin.S(52), Height), Skin.Text, f);
        if (Focused && ShowFocusCues) using (Pen p = new Pen(Skin.Accent) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }) g.DrawRectangle(p, 2, 2, Width - 5, Height - 5);
    }
}

// the wireless batteries in the top bar: name, a battery that shows how full it is, and the level. While one charges, it fills up again and again
class BatteryStrip : Control
{
    public class One { public string Name; public double? Level; public bool Charging, Low, Phone; }
    List<One> all = new List<One>(), full = new List<One>(); readonly Timer beat = new Timer { Interval = 50 }; bool live; int step; static readonly Font Words = new Font("Segoe UI", 9f), Strong = new Font("Segoe UI Semibold", 9f); const TextFormatFlags F = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    static int Gap { get { return Skin.S(20); } } static int Cell { get { return Skin.S(25); } }
    public BatteryStrip() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; beat.Tick += delegate { step++; int x = 0; foreach (One o in all) { if (Moves(o)) Invalidate(new Rectangle(x + Lead(o), 0, Cell + Skin.S(2), Height)); x += Wide(o) + Gap; } }; }
    static bool Moves(One o) { return o.Charging && o.Level < 100; }
    public bool Live { set { live = value; bool on = live && Visible && all.Any(Moves); if (beat.Enabled != on) beat.Enabled = on; } }   // nothing runs while nobody can see it
    static string Say(One o) { return o.Level.HasValue ? Hub.Format("Level", o.Level) : o.Phone ? "Connected" : "off or asleep"; }
    static int Name(One o) { return TextRenderer.MeasureText(o.Name, Words, Size.Empty, F).Width; }
    static int Lead(One o) { return Name(o) + Skin.S(7) + (o.Phone ? Skin.S(15) : 0); }   // a phone has a dot after its name
    static int Wide(One o) { return Lead(o) + (o.Level.HasValue ? Cell + Skin.S(7) : 0) + TextRenderer.MeasureText(Say(o), Strong, Size.Empty, F).Width; }
    static Size Room(List<One> l) { return new Size(Math.Max(1, l.Sum(o => Wide(o) + Gap) - Gap + 1), Skin.S(22)); }
    public bool Fit(int wide)   // where it's tight the phone goes first, so the batteries stay. False when even they don't fit
    {
        List<One> now = new List<One>(full); if (Room(now).Width > wide && now.Any(o => o.Phone)) now = now.Where(o => !o.Phone).ToList(); while (now.Count > 1 && Room(now).Width > wide) now.RemoveAt(now.Count - 1);
        if (now.Count != all.Count || !now.SequenceEqual(all)) { all = now; Size = Room(all); Invalidate(); } return all.Count > 0 && Width <= wide;
    }
    public bool OnPhone(int at) { int x = 0; foreach (One o in all) { if (o.Phone && at >= x && at < x + Wide(o)) return true; x += Wide(o) + Gap; } return false; }
    public bool Set(List<One> now)   // true when the room it needs may have changed
    {
        string t = string.Join(", ", now.Select(o => o.Name + " " + Say(o) + (o.Charging ? ", charging" : "") + (o.Low ? ", low" : ""))); if (t == Text) return false; full = all = now; Text = t; AccessibleName = "Batteries: " + t; Size = Room(all); Invalidate(); return true;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.Clear(BackColor); int x = 0;
        foreach (One o in all)
        {
            int w = Name(o); TextRenderer.DrawText(g, o.Name, Words, new Rectangle(x, 0, w + 2, Height), Skin.Muted, F); int at = x + Lead(o); if (o.Phone) { g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using (SolidBrush b = new SolidBrush(Skin.Accent)) g.FillEllipse(b, x + w + Skin.S(7), (Height - Skin.S(8)) / 2f, Skin.S(8), Skin.S(8)); } if (o.Level.HasValue) { Cellular(g, o, at); at += Cell + Skin.S(7); }
            TextRenderer.DrawText(g, Say(o), Strong, new Rectangle(at, 0, Skin.S(120), Height), o.Low ? Skin.ForHeat(1) : o.Level.HasValue || o.Phone ? Skin.Text : Skin.Muted, F); x += Wide(o) + Gap;
        }
    }
    void Cellular(Graphics g, One o, int x)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; float s = Skin.S(100) / 100f, h = 11 * s, w = 21 * s, y = (Height - h) / 2f, full = w - 4 * s, part = full * (float)Math.Max(0.06, Math.Min(1, o.Level.Value / 100)); Color c = o.Low ? Skin.ForHeat(1) : Skin.Accent;
        using (Pen p = new Pen(o.Charging ? c : Skin.Muted, 1.2f * s)) using (System.Drawing.Drawing2D.GraphicsPath q = Round(x, y, w, h, 2.5f * s)) g.DrawPath(p, q);
        using (SolidBrush b = new SolidBrush(o.Charging ? c : Skin.Muted)) g.FillRectangle(b, x + w + 1.2f * s, y + h / 2 - 2 * s, 1.8f * s, 4 * s);
        using (SolidBrush b = new SolidBrush(Moves(o) ? Color.FromArgb(120, c) : c)) g.FillRectangle(b, x + 2 * s, y + 2 * s, part, h - 4 * s); if (!o.Charging) return;
        if (Moves(o)) { double t = step % 40 / 40.0, f = Math.Min(1, t / 0.65); using (SolidBrush b = new SolidBrush(Color.FromArgb(t < 0.75 ? 255 : (int)(255 * (1 - t) / 0.25), c))) g.FillRectangle(b, x + 2 * s, y + 2 * s, full * (float)(1 - (1 - f) * (1 - f)), h - 4 * s); }   // two seconds: fill, stay, fade back to the level
        PointF[] bolt = { P(x, y, s, 12.4f, -1.6f), P(x, y, s, 6.6f, 6.2f), P(x, y, s, 10.0f, 6.2f), P(x, y, s, 8.6f, 12.6f), P(x, y, s, 14.4f, 4.8f), P(x, y, s, 11.0f, 4.8f) };
        using (Pen p = new Pen(BackColor, 2.4f * s) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round }) g.DrawPolygon(p, bolt); using (SolidBrush b = new SolidBrush(Skin.Text)) g.FillPolygon(b, bolt);
    }
    static PointF P(float x, float y, float s, float a, float b) { return new PointF(x + a * s, y + b * s); }
    static System.Drawing.Drawing2D.GraphicsPath Round(float x, float y, float w, float h, float r) { System.Drawing.Drawing2D.GraphicsPath q = new System.Drawing.Drawing2D.GraphicsPath(); r *= 2; q.AddArc(x, y, r, r, 180, 90); q.AddArc(x + w - r, y, r, r, 270, 90); q.AddArc(x + w - r, y + h - r, r, r, 0, 90); q.AddArc(x, y + h - r, r, r, 90, 90); q.CloseFigure(); return q; }
}

// one reading at the bottom of the sidebar
class Tile : Control
{
    public string Caption = "", Value = "-"; public int Heat; static readonly Font Small = new Font("Segoe UI", 9f), Strong = new Font("Segoe UI Semibold", 10f);
    public Tile() { DoubleBuffered = true; Cursor = Cursors.Hand; }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Skin.Panel); TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding; TextRenderer.DrawText(e.Graphics, Caption, Small, new Rectangle(Skin.S(18), 0, Width / 2 + Skin.S(8), Height), Skin.Muted, f); TextRenderer.DrawText(e.Graphics, Value, Strong, new Rectangle(Caption == "" ? 0 : Skin.S(40), 0, Width - Skin.S(16) - (Caption == "" ? 0 : Skin.S(40)), Height), Skin.ForHeat(Heat), f | TextFormatFlags.Right);
    }
}

partial class Form1
{
    class Place { public string Name, About, Icon, Group; public int View; }
    static readonly Place[] Places = {
        new Place { View = 6, Name = "Dashboard", About = "Your PC at a glance", Icon = "\uE80F" },
        new Place { View = 1, Name = "CPU", About = "How busy each core is, and what runs on it. Click a core for the full list", Icon = "\uE950", Group = "HARDWARE" },
        new Place { View = 3, Name = "GPU", About = "Usage, temperatures, clocks and memory", Icon = "\uE7F4" },
        new Place { View = 0, Name = "Sensors", About = "Every reading from your hardware. Click one to graph it", Icon = "\uE9D9" },
        new Place { View = 2, Name = "System", About = "What's inside this PC", Icon = "\uE946" },
        new Place { View = 27, Name = "Storage", About = "Drive health, SMART life, temperatures, partitions and volumes", Icon = "\uEDA2" },
        new Place { View = 25, Name = "Display", About = "Resolution, refresh rate, HDR, colors and driver of each monitor", Icon = "\uE706", Group = "DEVICES" },
        new Place { View = 24, Name = "Sound", About = "Your output, microphone and the volume of each program", Icon = "\uE767" },
        new Place { View = 26, Name = "Mouse", About = "DPI, polling rate and Windows' pointer settings", Icon = "\uE962" },
        new Place { View = 28, Name = "Keyboard", About = "Polling rate, Fn-lock, lighting and Windows' repeat settings", Icon = "\uE765" },
        new Place { View = 23, Name = "Phone Access", About = "See this PC's readings on your phone, on your home network only", Icon = "\uE8EA" },
        new Place { View = 5, Name = "Gaming", About = "Overlay, captures and reports", Icon = "\uE7FC", Group = "PERFORMANCE" },
        new Place { View = 16, Name = "Graphics & Power", About = "Windows' gaming, graphics, per-app GPU and power settings", Icon = "\uE9E9" },
        new Place { View = 21, Name = "PC Checkup", About = "Finds speed this PC is losing. It only looks and changes nothing", Icon = "\uE9D5" },
        new Place { View = 9, Name = "Benchmark", About = "How fast this PC is", Icon = "\uEC4A" },
        new Place { View = 22, Name = "Stability Test", About = "Finds a core that makes mistakes at its highest clock", Icon = "\uEA18" },
        new Place { View = 4, Name = "Processes", About = "What's using your PC right now. End, start or move programs here", Icon = "\uE9F5", Group = "WINDOWS" },
        new Place { View = 11, Name = "Services", About = "What Windows runs in the background", Icon = "\uE912" },
        new Place { View = 12, Name = "Startup Apps", About = "What starts when you sign in. Changes apply from the next sign-in", Icon = "\uE7E8" },
        new Place { View = 13, Name = "Installed Apps", About = "Everything installed on this PC", Icon = "\uE71D" },
        new Place { View = 19, Name = "Drivers", About = "Which drivers and BIOS this PC uses, and how old they are", Icon = "\uE964", Group = "MAINTENANCE" },
        new Place { View = 14, Name = "Disk Cleanup", About = "Free up space. Your documents, downloads and saves are never touched", Icon = "\uE74D" },
        new Place { View = 20, Name = "Stale Entries", About = "Things left behind by apps, drivers and devices that are gone", Icon = "\uE74C" },
        new Place { View = 15, Name = "Repair", About = "Fix Windows, Windows Update and the network", Icon = "\uE90F" },
        new Place { View = 17, Name = "Crash History", About = "Blue screens, driver resets and app crashes, and what they mean", Icon = "\uE7BA" },
        new Place { View = 18, Name = "Undo Changes", About = "Everything you changed with RevoScope, and the way back", Icon = "\uE7A7" },
        new Place { View = 7, Name = "Network Speed", About = "Live traffic and speed test", Icon = "\uE968", Group = "NETWORK" },
        new Place { View = 8, Name = "Network Health", About = "Router, internet, DNS and cable or Wi-Fi", Icon = "\uE95E" },
        new Place { View = 10, Name = "Connections", About = "Which programs are connected, and to where", Icon = "\uE71B" } };
    readonly NavButton[] nav = Enumerable.Range(0, 29).Select(i => new NavButton()).ToArray(); readonly NavButton options = new NavButton { Glyph = "\uE713", Text = "Settings" };
    readonly Panel side = new Panel(), slider = new Panel(), rule = new Panel(), header = new Panel(); readonly Label pageName = new Label(), pageAbout = new Label(); readonly Dictionary<string, Label> groups = new Dictionary<string, Label>();
    readonly System.Windows.Forms.Timer glide = new System.Windows.Forms.Timer { Interval = 15 }; double slideAt = -1; int slideTo;
    static readonly int[][] TileRows = { new[] { 0, 1 }, new[] { 2, 4 }, new[] { 3 }, new[] { 5 } };   // which readings share a line
    static readonly int[] TileOpens = { 1, 1, 3, 3, 3, 4 };   // the page behind each reading

    readonly BatteryStrip charge = new BatteryStrip();   // the wireless batteries, on every page that has room for them
    void BuildShell()
    {
        side.Dock = DockStyle.Left; side.Width = Skin.S(200); side.BackColor = Skin.Panel; side.AccessibleName = "Pages";
        foreach (Place p in Places)
        {
            int v = p.View; nav[v].Text = p.Name; nav[v].Glyph = p.Icon; nav[v].AccessibleDescription = p.About; nav[v].Click += delegate { SetView(v); };
            if (p.Group != null) { Label l = new Label { Text = p.Group, ForeColor = Skin.Muted, BackColor = Skin.Panel, Font = new Font("Segoe UI Semibold", 8f), AutoSize = false, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(Skin.S(16), 0, 0, Skin.S(3)) }; groups[p.Group] = l; side.Controls.Add(l); } side.Controls.Add(nav[v]);
        }
        string[] cap = { "CPU Temp", "CPU Power", "GPU Temp", "GPU Hot Spot", "GPU Power", "Memory Used" }; for (int i = 0; i < 6; i++) { int n = i; tiles[i] = new Tile { Caption = i == 0 ? "CPU" : i == 2 ? "GPU" : i == 1 || i == 4 ? "" : cap[i], AccessibleName = cap[i] }; tiles[i].Click += delegate { SetView(TileOpens[n]); }; side.Controls.Add(tiles[i]); }
        options.Click += delegate { ShowOptions(); }; side.Controls.Add(options); rule.BackColor = Skin.Line; slider.BackColor = Skin.Accent; side.Controls.Add(rule); side.Controls.Add(slider); slider.BringToFront(); side.Resize += delegate { LayoutSide(); };

        header.Dock = DockStyle.Top; header.Height = Skin.S(50); header.BackColor = Skin.Back; pageName.AutoSize = pageAbout.AutoSize = true; pageName.UseMnemonic = pageAbout.UseMnemonic = false; pageName.Font = new Font("Segoe UI Semibold", 16f); pageName.ForeColor = Skin.Text; pageAbout.ForeColor = Skin.Muted; pageName.Location = new Point(Skin.S(7), Skin.S(11)); header.Controls.Add(pageName); header.Controls.Add(pageAbout); header.Controls.Add(rateBox); updateButton.AutoSize = true; updateButton.Visible = false; Flat(updateButton); updateButton.BackColor = Skin.Accent; updateButton.ForeColor = Skin.Back; updateButton.FlatAppearance.BorderColor = Skin.Accent; updateButton.Click += delegate { ShowUpdate(); }; header.Controls.Add(updateButton);
        charge.Visible = false; charge.MouseClick += delegate(object who, MouseEventArgs hit) { if (charge.OnPhone(hit.X)) SetView(23); else { SetView(0); find.Text = "battery"; } }; header.Controls.Add(charge);
        header.Layout += delegate { pageAbout.Location = new Point(pageName.Right + Skin.S(8), Skin.S(20)); rateBox.Location = new Point(header.Width - rateBox.Width - Skin.S(12), Skin.S(12)); updateButton.Location = new Point(rateBox.Left - updateButton.Width - Skin.S(8), rateBox.Top + (rateBox.Height - updateButton.Height) / 2); int end = (updateButton.Visible ? updateButton.Left : rateBox.Left) - Skin.S(12); bool room = charge.Fit(end - pageAbout.Right - Skin.S(12) - 1); charge.Location = new Point(end - charge.Width, rateBox.Top + (rateBox.Height - charge.Height) / 2); if (charge.Visible != room) charge.Visible = room; };
        glide.Tick += delegate { double d = slideTo - slideAt; if (Math.Abs(d) < 0.6) { slideAt = slideTo; glide.Stop(); } else slideAt += d * 0.3; slider.Top = (int)Math.Round(slideAt); };
    }

    static void Inset(DataGridView g) { if (g.Columns.Count == 0) return; Padding p = new Padding(Skin.S(8), 0, 0, 0); g.Columns[0].DefaultCellStyle.Padding = p; g.Columns[0].HeaderCell.Style.Padding = p; }   // tables start where the page title starts

    void LayoutSide()
    {
        int w = side.Width, y = Skin.S(8), h = Skin.S(30), low = side.Height - Skin.S(8) - h; if (low < 100) return; side.SuspendLayout(); int many = Places.Count(x => !nav[x.View].Off), title = Skin.S(24); h = Math.Max(Skin.S(20), Math.Min(h, (low - y - Skin.S(28) - TileRows.Length * Skin.S(23) - groups.Count * title) / many)); if (y + groups.Count * title + many * h > low) { title = Skin.S(21); h = Math.Max(Skin.S(18), (low - y - groups.Count * title) / many); }   // a small window: closer together, so all pages stay above Settings
        foreach (Place p in Places) { if (p.Group != null) { groups[p.Group].SetBounds(0, y, w, title); y += title; } nav[p.View].Visible = !nav[p.View].Off; if (nav[p.View].Off) continue; nav[p.View].SetBounds(0, y, w, h); y += h; }
        options.SetBounds(0, low, w, h); int t = Skin.S(23), fit = Math.Max(0, Math.Min(TileRows.Length, (low - Skin.S(20) - y) / t)), first = Skin.S(128), top = low - Skin.S(8) - fit * t; for (int r = 0; r < TileRows.Length; r++) foreach (int i in TileRows[r]) tiles[i].Visible = r < fit; rule.Visible = fit > 0; rule.SetBounds(Skin.S(16), top - Skin.S(8), w - Skin.S(32), 1); for (int r = 0; r < TileRows.Length; r++) { int[] l = TileRows[r]; tiles[l[0]].SetBounds(0, top + r * t, l.Length > 1 ? first : w, t); if (l.Length > 1) tiles[l[1]].SetBounds(first, top + r * t, w - first, t); } side.ResumeLayout(); Slide(false);
    }
    void Slide(bool smooth)   // the marker glides to the page you picked
    {
        slider.SetBounds(0, slider.Top, Skin.S(3), nav[view].Height); slideTo = nav[view].Top; if (smooth && slideAt >= 0 && Visible) glide.Start(); else { glide.Stop(); slideAt = slideTo; slider.Top = slideTo; }
    }
    void ShowPlace(int v) { Place p = Places.First(x => x.View == v); foreach (Place q in Places) { NavButton b = nav[q.View]; bool on = q.View == v; if (b.On != on) { b.On = on; b.Invalidate(); } b.AccessibleName = q.Name + (on ? ", current page" : ""); } pageName.Text = p.Name; pageAbout.Text = p.About; header.PerformLayout(); Slide(true); }

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    public void SetView(int v)   // the whole change is prepared first and then shown at once
    {
        if (nav[v].Off) return; bool freeze = Visible && IsHandleCreated && WindowState != FormWindowState.Minimized; if (freeze) SendMessage(Handle, 0x0B, IntPtr.Zero, IntPtr.Zero); SuspendLayout();
        try { if (v != view && find.TextLength > 0) find.Text = ""; ChangeView(v); ShowPlace(v); } finally { ResumeLayout(true); if (freeze) { SendMessage(Handle, 0x0B, (IntPtr)1, IntPtr.Zero); Invalidate(true); Update(); } }
    }

    protected override bool ProcessCmdKey(ref Message m, Keys k)   // Ctrl+Tab and Ctrl+Shift+Tab step through the pages, Ctrl+1 to Ctrl+0 jump to one
    {
        if (soundWait) return SoundPressed(k);
        Place[] open = Places.Where(p => !nav[p.View].Off).ToArray(); int at = Array.FindIndex(open, p => p.View == view);
        if (k == (Keys.Control | Keys.Tab)) { SetView(open[(at + 1) % open.Length].View); return true; } if (k == (Keys.Control | Keys.Shift | Keys.Tab)) { SetView(open[(at + open.Length - 1) % open.Length].View); return true; }
        Keys c = k & Keys.KeyCode; if ((k & Keys.Modifiers) == Keys.Control && c >= Keys.D0 && c <= Keys.D9) { int n = c == Keys.D0 ? 9 : c - Keys.D1; if (n < Places.Length) SetView(Places[n].View); return true; } return base.ProcessCmdKey(ref m, k);
    }
}
