// RevoScope - desktop window. Reads snapshots from the PCSensorHub service; needs no admin rights.
// Must stay C# 5 so the compiler bundled with Windows can build it.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using Microsoft.Win32;

[assembly: AssemblyVersion("1.48.8.0")]
[assembly: AssemblyTitle("RevoScope")]
[assembly: AssemblyProduct("RevoScope")]

class Reading { public string Label, Type, Id; public double? Value, Min, Max, Avg; }
class Hw { static readonly string[] Makers = { "Razer ", "Audeze ", "Logitech ", "SteelSeries ", "Corsair ", "HyperX ", "JBL " }; public string Name, Type, Id; public bool Charging, Off, CanOff; public string Brief { get { foreach (string m in Makers) if (Name.StartsWith(m) && Name.Length > m.Length + 2) return Name.Substring(m.Length); return Name; } } public List<Reading> Readings = new List<Reading>(); }
class Snap { public bool Ready; public string Driver = ""; public long Updated; public FrameStats Frames; public CoreUse Cores; public List<Hw> Hardware = new List<Hw>(); }

static class Hub
{
    public static string PipeName = "PCSensorHub";
    public static Snap Read(int rate, int game, int cores)
    {
        using (NamedPipeClientStream p = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut))
        using (MemoryStream m = new MemoryStream())
        {
            p.Connect(1500);
            byte[] b = new byte[65536]; int n;
            while ((n = p.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, n); if (b[n - 1] == 10) break; }
            if (rate > 0) { byte[] q = Encoding.ASCII.GetBytes(rate + " " + game + " " + cores + "\n"); p.Write(q, 0, q.Length); }
            return Parse(Encoding.UTF8.GetString(m.ToArray()));
        }
    }

    // asks the service to stop reading a device, or to read it again
    public static void Turn(string id, bool on)
    {
        using (NamedPipeClientStream p = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut))
        {
            p.Connect(1500);
            byte[] b = new byte[65536]; int n;
            while ((n = p.Read(b, 0, b.Length)) > 0) if (b[n - 1] == 10) break;
            byte[] q = Encoding.ASCII.GetBytes((on ? "on " : "off ") + id + "\n"); p.Write(q, 0, q.Length);
        }
    }

    static Snap Parse(string s)
    {
        JavaScriptSerializer js = new JavaScriptSerializer(); js.MaxJsonLength = 32 * 1024 * 1024;
        Dictionary<string, object> o = js.Deserialize<Dictionary<string, object>>(s);
        Snap r = new Snap(); r.Ready = Convert.ToBoolean(o["ready"]);
        if (!r.Ready) return r;
        r.Driver = Convert.ToString(o["pawnio"]); r.Updated = Convert.ToInt64(o["updated_ms"]);
        object fo; IDictionary<string, object> fr = o.TryGetValue("frames", out fo) ? fo as IDictionary<string, object> : null;
        if (fr != null) r.Frames = new FrameStats { Pid = Convert.ToInt32(fr["pid"]), Blocked = fr.ContainsKey("blocked") && Convert.ToBoolean(fr["blocked"]), Fps = Num(fr, "fps"), Ms = Num(fr, "ms"), Low = Num(fr, "low"), Input = Num(fr, "input"), Lag = Num(fr, "lag"), Cpu = Num(fr, "cpu"), Gpu = Num(fr, "gpu"), Mode = Convert.ToString(fr["mode"]), SMode = Convert.ToString(fr["s_mode"]),
            SFrames = Convert.ToInt64(fr["s_frames"]), SFps = Num(fr, "s_fps"), SLow = Num(fr, "s_low"), SStutters = Convert.ToInt64(fr["s_stutters"]), SInput = Num(fr, "s_input"), SLag = Num(fr, "s_lag"), Graph = fr.ContainsKey("graph") ? ((IEnumerable)fr["graph"]).Cast<object>().Select(v => Convert.ToDouble(v, CultureInfo.InvariantCulture)).ToArray() : new double[0] };
        if (fr != null && fr.ContainsKey("s_gapms")) { r.Frames.GapMs = Num(fr, "s_gapms") ?? 0; r.Frames.Trace = fr["s_gaps"] + " gaps, " + fr["gone"] + " events, " + fr["s_restarts"] + " restarts, " + fr["trace"]; } object lo; if (fr != null && fr.TryGetValue("longs", out lo) && lo is IEnumerable) r.Frames.Longs = ((IEnumerable)lo).Cast<object>().OfType<IDictionary<string, object>>().ToList(); object ro; IDictionary<string, object> rec = fr != null && fr.TryGetValue("rec", out ro) ? ro as IDictionary<string, object> : null; if (rec != null) { r.Frames.RecFirst = Convert.ToInt64(rec["first"]); r.Frames.Rec = Convert.FromBase64String(Convert.ToString(rec["data"])); }
        object co; IDictionary<string, object> cu = o.TryGetValue("cores", out co) ? co as IDictionary<string, object> : null;
        if (cu != null)
        {
            r.Cores = new CoreUse(); object e; if (cu.TryGetValue("error", out e)) r.Cores.Error = Convert.ToString(e);
            else { r.Cores.Seq = Convert.ToInt64(cu["seq"]); object quiet; if (cu.TryGetValue("silent", out quiet)) r.Cores.Silent = ((IEnumerable)quiet).Cast<object>().Select(z => Convert.ToInt32(z)).ToArray(); double[] v = ((IEnumerable)cu["use"]).Cast<object>().Select(z => Convert.ToDouble(z, CultureInfo.InvariantCulture)).ToArray(); for (int i = 0; i + 2 < v.Length; i += 3) r.Cores.Use.Add(new[] { v[i], v[i + 1], v[i + 2] }); IDictionary<string, object> g = cu["game"] as IDictionary<string, object>; if (g != null) { r.Cores.GamePid = Convert.ToInt32(g["pid"]); r.Cores.Counts = ((IEnumerable)g["counts"]).Cast<object>().Select(z => Convert.ToInt64(z)).ToArray(); } }
        }
        foreach (object x in (IEnumerable)o["hardware"])
        {
            IDictionary<string, object> h = (IDictionary<string, object>)x;
            Hw hw = new Hw { Name = Convert.ToString(h["name"]).Trim(), Type = Convert.ToString(h["type"]), Id = Convert.ToString(h["id"]), Charging = h.ContainsKey("charging") && Convert.ToBoolean(h["charging"]), Off = h.ContainsKey("off") && Convert.ToBoolean(h["off"]), CanOff = h.ContainsKey("can_off") && Convert.ToBoolean(h["can_off"]) };
            foreach (object y in (IEnumerable)h["readings"])
            {
                IDictionary<string, object> q = (IDictionary<string, object>)y;
                hw.Readings.Add(new Reading { Label = Convert.ToString(q["label"]), Type = Convert.ToString(q["type"]), Id = Convert.ToString(q["id"]),
                    Value = Num(q, "value"), Min = Num(q, "min"), Max = Num(q, "max"), Avg = Num(q, "avg") });
            }
            hw.Readings = hw.Readings.OrderBy(z => TypeRank(z.Type)).ToList();
            r.Hardware.Add(hw);
        }
        r.Hardware = r.Hardware.OrderBy(z => HwRank(z)).ToList();
        return r;
    }

    static double? Num(IDictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? (double?)Convert.ToDouble(v, CultureInfo.InvariantCulture) : null; }
    static readonly string[] Types = { "Temperature", "Fan", "Power", "Load", "Clock", "Voltage", "Current", "Control" };
    static int TypeRank(string t) { int i = Array.IndexOf(Types, t); return i < 0 ? 99 : i; }
    static int HwRank(Hw h)
    {
        if (h.Type == "Cpu") return 0;
        if (h.Type.StartsWith("Gpu")) return Checkup.Built(h.Name) ? 2 : 1;
        if (h.Type == "SuperIO" || h.Type == "Motherboard" || h.Type == "EmbeddedController") return 3;
        if (h.Type == "Memory") return 4;
        if (h.Type == "Storage") return 5;
        return h.Type == "Network" ? 7 : 6;
    }

    public static string Format(string type, double? v)
    {
        if (!v.HasValue) return "-";
        double d = v.Value; CultureInfo c = CultureInfo.CurrentCulture;
        switch (type)
        {
            case "Temperature": return d.ToString("0.0", c) + " °C";
            case "Fan": return d.ToString("0", c) + " RPM";
            case "Power": return d.ToString("0.0", c) + " W";
            case "Level": return d.ToString("0.#", c) + " %";
            case "Load": case "Control": case "Humidity": return d.ToString("0.0", c) + " %";
            case "Clock": return d.ToString("0", c) + " MHz";
            case "Voltage": return d.ToString("0.000", c) + " V";
            case "Current": return d.ToString("0.00", c) + " A";
            case "Data": return d.ToString("0.0", c) + " GB";
            case "SmallData": return d.ToString("0", c) + " MB";
            case "Throughput": return d >= 1048576 ? (d / 1048576).ToString("0.0", c) + " MB/s" : (d / 1024).ToString("0.0", c) + " KB/s";
            case "Timing": return d.ToString("0.##", c) + " ns";
            default: return d.ToString("0.##", c);
        }
    }

    public static bool IsLimit(string label)
    {
        string l = label.ToLowerInvariant();
        return l.Contains("limit") || l.Contains("warning") || l.Contains("critical") || l.Contains("resolution") || l.Contains("distance");
    }

    // 0 normal, 1 warm, 2 hot
    public static int Heat(Hw h, Reading r)
    {
        if (r.Type != "Temperature" || !r.Value.HasValue || IsLimit(r.Label)) return 0;
        double warm = 80, hot = 95;
        if (h.Type == "Cpu") { warm = 85; hot = 95; }
        else if (h.Type == "Storage") { warm = 65; hot = 75; }
        else if (h.Type == "Memory") { warm = 70; hot = 85; }
        else if (h.Type.StartsWith("Gpu")) { bool j = r.Label.Contains("Hot Spot") || r.Label.Contains("Memory"); warm = j ? 95 : 80; hot = j ? 105 : 90; }
        return r.Value >= hot ? 2 : r.Value >= warm ? 1 : 0;
    }
}

static class Skin
{
    public static Color Back, Panel, Line, Text, Muted, Accent, Pick; public static int Ground; public static bool Grounded;   // Ground: 0 the background that belongs to style and scheme, 1 to 6 the one of that style. Grounded: it is really another one
    public static int Style, Scheme;
    public static readonly Color Warm = Color.FromArgb(250, 214, 84), Hot = Color.FromArgb(255, 104, 94);
    static Color C(int r, int g, int b) { return Color.FromArgb(r, g, b); }
    static Skin() { Use(2, 0); }

    // color schemes: background, main color, second color, third color, panels, text, quiet text
    public static readonly string[] Schemes = { "Original", "Amber CRT", "Cyber Cyan and Magenta", "Nord Frost", "Submarine Sonar", "Blood Moon" };
    static readonly Color[][] Sets = { null,
        new[] { C(13, 10, 6), C(255, 176, 0), C(255, 77, 0), C(255, 224, 160), C(46, 32, 11), C(255, 230, 186), C(199, 154, 78) },
        new[] { C(8, 12, 20), C(0, 240, 255), C(255, 42, 133), C(157, 123, 255), C(22, 36, 54), C(230, 247, 255), C(143, 169, 196) },
        new[] { C(22, 25, 32), C(136, 192, 208), C(235, 203, 139), C(180, 142, 173), C(46, 52, 64), C(236, 239, 244), C(167, 177, 196) },
        new[] { C(4, 13, 16), C(184, 240, 234), C(255, 107, 107), C(95, 184, 214), C(18, 45, 54), C(228, 251, 248), C(134, 174, 180) },
        new[] { C(10, 8, 8), C(255, 59, 48), C(255, 149, 0), C(255, 196, 180), C(38, 20, 20), C(255, 220, 214), C(192, 138, 132) } };
    // which color each family of hues becomes, per style: orange and yellow, green, cyan and blue, violet and pink. 1 main, 2 second, 3 third. Reds always become the second.
    static readonly int[][] Roles = { new[] { 2, 3, 1, 3 }, new[] { 1, 3, 3, 3 }, new[] { 1, 3, 3, 2 }, new[] { 1, 3, 3, 2 }, new[] { 2, 3, 1, 2 }, new[] { 2, 1, 3, 3 } };

    public static void Use(int style, int scheme)   // 0 inside the chip, 1 instrument cluster, 2 event horizon, 3 night city, 4 reactor, 5 retro terminal. All seven colors must differ: recoloring goes by color.
    {
        Style = style; Scheme = Math.Max(0, Math.Min(Sets.Length - 1, scheme)); tones.Clear();
        Color[] c = Own(style);
        if (Scheme > 0) { Color[] s = Sets[Scheme]; c = new[] { s[0], Blend(s[0], s[4], 0.75), Blend(s[4], s[1], 0.18), s[5], s[6], s[1], Blend(s[4], s[1], 0.25) }; }
        plain = new[] { c[0], c[1] }; Grounded = Ground > 0 && Ground <= 6 && !Alike(Ground); if (Grounded) { Color[] g = Own(Ground - 1); c[0] = g[0]; c[1] = g[1]; c[2] = g[2]; c[6] = Blend(g[2], c[5], 0.25); }   // text, bars and graphs keep their colors
        Back = c[0]; Panel = c[1]; Line = c[2]; Text = c[3]; Muted = c[4]; Accent = c[5]; Pick = c[6];
    }
    static Color[] plain; static int Off(Color a, Color b) { return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B); }
    public static bool Alike(int ground) { Color[] g = Own(ground - 1); return Off(g[0], plain[0]) <= 14 && Off(g[1], plain[1]) <= 16; }   // nobody could tell it from the background that is there anyway
    static Color[] Own(int style)   // the colors a style comes with
    {
        return style == 0 ? new[] { C(18, 20, 27), C(30, 34, 44), C(48, 54, 70), C(236, 239, 245), C(163, 171, 189), C(111, 221, 225), C(38, 62, 70) }
            : style == 1 ? new[] { C(38, 36, 33), C(52, 48, 44), C(78, 72, 65), C(243, 239, 232), C(196, 188, 176), C(255, 138, 79), C(88, 60, 44) }
            : style == 3 ? new[] { C(9, 13, 28), C(22, 29, 54), C(46, 58, 98), C(238, 243, 255), C(164, 177, 208), C(255, 200, 110), C(48, 58, 94) }
            : style == 4 ? new[] { C(5, 14, 20), C(13, 31, 41), C(30, 62, 78), C(232, 248, 251), C(148, 184, 194), C(92, 226, 255), C(16, 70, 88) }
            : style == 5 ? new[] { C(4, 12, 6), C(10, 27, 14), C(28, 68, 36), C(200, 255, 206), C(116, 184, 126), C(118, 255, 140), C(22, 74, 34) }
            : new[] { C(10, 8, 16), C(27, 22, 40), C(56, 47, 80), C(244, 240, 250), C(176, 166, 196), C(255, 180, 92), C(74, 50, 30) };
    }
    public static Color Key(int n) { return Sets[Scheme][n]; }   // 1 main, 2 second, 3 third
    static Color Blend(Color a, Color b, double t) { t = Math.Max(0, Math.Min(1, t)); return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    static double Ease(double v, double lo, double hi) { double t = Math.Max(0, Math.Min(1, (v - lo) / (hi - lo))); return t * t * (3 - 2 * t); }
    public static bool Toning; static Dictionary<int, Color> tones = new Dictionary<int, Color>();
    // a style's own color, translated into the chosen scheme: dark and gray tones follow the scheme's backgrounds, strong colors its main, second or third color
    public static Color Tone(Color c)
    {
        if (!Toning || Scheme == 0) return c; int key = c.R << 16 | c.G << 8 | c.B; Color done; if (tones.TryGetValue(key, out done)) return done; if (tones.Count > 20000) tones.Clear();
        foreach (Color q in All.Concat(Sets[Scheme])) if (q.R == c.R && q.G == c.G && q.B == c.B) return tones[key] = c;
        double v = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0, m = Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0, sat = v <= 0 ? 0 : (v - m) / v; Color[] s = Sets[Scheme];
        double[] at = { 0, 0.07, 0.2, 0.4, 0.6, 0.78, 1 }; Color[] to = { Color.Black, Back, Panel, Line, Blend(Line, Muted, 0.6), Muted, Text }; int i = 0; while (i < at.Length - 2 && v > at[i + 1]) i++; Color gray = Blend(to[i], to[i + 1], (v - at[i]) / (at[i + 1] - at[i]));
        double h = c.GetHue(); int role = h < 14 || h >= 346 ? 2 : Roles[Style][h < 72 ? 0 : h < 164 ? 1 : h < 250 ? 2 : 3]; Color strong = Blend(Blend(Color.Black, s[role], Math.Min(1, v * 1.04)), Text, (1 - sat) * 0.55);
        return tones[key] = Blend(gray, strong, Ease(v, 0.26, 0.55) * Ease(sat, 0.14, 0.36));
    }
    public static Color[] All { get { return new[] { Back, Panel, Line, Text, Muted, Accent, Pick }; } }
    public static float Scale = 1;
    public static int S(double v) { return (int)Math.Round(v * Scale); }
    public static Color ForHeat(int h) { return h == 2 ? Hot : h == 1 ? Warm : Text; }
}

class MenuColors : ProfessionalColorTable
{
    static Color On { get { return Skin.Pick; } }
    public override Color MenuItemSelected { get { return On; } }
    public override Color MenuItemBorder { get { return Skin.Accent; } }
    public override Color MenuBorder { get { return Skin.Line; } }
    public override Color ToolStripDropDownBackground { get { return Skin.Panel; } }
}

// a dark drop-down: the standard combo box ignores the window colors
class Pick : Button
{
    readonly ContextMenuStrip menu = new ContextMenuStrip(); int index = -1; public event EventHandler SelectedIndexChanged;
    public Pick() { menu.ShowImageMargin = false; menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors()); menu.BackColor = Skin.Panel; Click += delegate { menu.Show(this, 0, Height); }; }
    public void Fill(string[] items) { menu.Items.Clear(); index = -1; for (int i = 0; i < items.Length; i++) { int n = i; menu.Items.Add(items[i], null, delegate { SelectedIndex = n; }); } }
    public void Offer(int i, bool on) { menu.Items[i].Visible = on; }
    public void Repaint() { menu.BackColor = Skin.Panel; for (int i = 0; i < menu.Items.Count; i++) { menu.Items[i].BackColor = Skin.Panel; menu.Items[i].ForeColor = i == index ? Skin.Accent : Skin.Text; } }
    public int SelectedIndex
    {
        get { return index; }
        set
        {
            if (index == value) return; index = value; Text = menu.Items[value].Text + "  \u25BE";
            for (int i = 0; i < menu.Items.Count; i++) menu.Items[i].ForeColor = i == value ? Skin.Accent : Skin.Text;
            if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }
    }
}

class Grid : DataGridView
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);
    public Grid() { DoubleBuffered = true; VerticalScrollBar.HandleCreated += delegate { SetWindowTheme(VerticalScrollBar.Handle, "DarkMode_Explorer", null); }; }
}
class Row { public Hw H; public Reading R; }
class Acc { public double Min = double.MaxValue, Max = double.MinValue, Sum; public int N; }

partial class Form1 : Form
{
    static readonly int[] Rates = { 250, 500, 1000, 2000, 5000 }, Spans = { 1, 5, 10 };
    readonly Tile[] tiles = new Tile[6];
    readonly Grid grid = new Grid();
    readonly Graph[] graphs = { new Graph(), new Graph { Tint = Color.FromArgb(178, 144, 246) } };   // left: anything but GPU, right: GPU
    readonly TableLayoutPanel graphPanel = new TableLayoutPanel(); readonly Pick rateBox = new Pick(), spanBox = new Pick(); readonly Hist hist = new Hist();
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer(), anim = new System.Windows.Forms.Timer(); volatile int rate = 500; volatile bool showing; bool still, drawn;
    readonly TextBox find = new TextBox();
    readonly CheckBox hide = new CheckBox(); readonly ContextMenuStrip optionMenu = new ContextMenuStrip(); bool quit;
    readonly Label status = new Label(), message = new Label();
    readonly Button startSvc = new Button();
    readonly Panel offline = new Panel();
    readonly Grid specGrid = new Grid();
    readonly Button[] modes = { new Button(), new Button(), new Button() };
    CpuView cpuView; ElementHost cpuHost; int view;   // view: 0 sensors, 1 CPU, 2 specs, 3 GPU, 4 processes, 5 games, 6 live, 7 network, 8 home network, 9 score

    FlowLayoutPanel bar, gameBar2;
    readonly Button copyButton = new Button(), saveButton = new Button(), devCopyButton = new Button(), reset = new Button();
    List<SpecSection> specs; int beat;
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Dictionary<string, Acc> local = new Dictionary<string, Acc>();
    readonly HashSet<string> collapsed = new HashSet<string>();
    readonly HashSet<string> seenNetwork = new HashSet<string>();
    List<Row> rows = new List<Row>();
    Snap snap; string signature = "", selected; bool useLocal, rebuilding; long lastUpdate;
    volatile bool closing;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "PCSensorHub";

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);

    public Form1(bool startHidden)
    {
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Skin.Scale = g.DpiX / 96f;
        int look = Math.Max(0, Math.Min(5, Setting("Style", 2))); Skin.Ground = Setting("Background", 0); Skin.Use(look, Setting("Colors", Setting("Colors" + look, 0)));   // before 1.36.1 every style had colors of its own graphs[0].Tint = Skin.Accent;
        Text = "RevoScope"; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f);
        using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) Icon = new Icon(s);
        Rectangle desk = Screen.PrimaryScreen.WorkingArea; ClientSize = new Size(Math.Min(Skin.S(1330), desk.Width - Skin.S(40)), Math.Min(Skin.S(880), desk.Height - Skin.S(60))); MinimumSize = new Size(Skin.S(1240), Skin.S(724)); StartPosition = FormStartPosition.CenterScreen;

        bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Skin.S(44), Padding = new Padding(Skin.S(6), Skin.S(6), 0, 0), WrapContents = false };
        gameBar2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Skin.S(38), Padding = new Padding(Skin.S(6), 0, 0, 0), WrapContents = false, Visible = false };
        find.Width = Skin.S(220); find.BackColor = Skin.Panel; find.ForeColor = Skin.Text; find.BorderStyle = BorderStyle.FixedSingle; find.Margin = new Padding(Skin.S(3), Skin.S(4), Skin.S(12), 0);
        find.AccessibleName = "Search sensors"; find.HandleCreated += delegate { SendMessage(find.Handle, 0x1501, (IntPtr)1, "Search"); };
        find.TextChanged += delegate { if (view == 4) ShowProcs(); else if (view == 10) ShowConns(); else if (view == 11) ShowSvcs(); else if (view == 12) ShowBoots(); else if (view == 13) ShowSofts(); else if (view == 17) ShowCrashes(); else if (view == 19) ShowDrvs(); else Rebuild(true); };
        hide.Text = "Hide Unused"; hide.Checked = true; hide.AutoSize = true; hide.Margin = new Padding(0, Skin.S(6), Skin.S(12), 0); hide.CheckedChanged += delegate { Rebuild(true); };
        optionMenu.ShowImageMargin = false; optionMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColors());
        reset.Text = "Reset Min/Max"; copyButton.Text = "Copy"; saveButton.Text = "Save as Text"; devCopyButton.Text = "Copy Device Info";
        foreach (Button b in modes.Concat(new[] { reset, copyButton, saveButton, devCopyButton })) { b.AutoSize = true; Flat(b); }
        copyButton.Visible = saveButton.Visible = devCopyButton.Visible = false;
        string[] modeText = { "All", "Cores", "Threads" }; for (int i = 0; i < 3; i++) { int n = i; modes[i].Text = modeText[i]; modes[i].Click += delegate { SetMode(n); }; }
        Drop(rateBox, "Refresh rate", Rates.Select(q => "Refresh - " + (q / 1000.0) + " s").ToArray(), Skin.S(120)); BuildShell();
        Drop(spanBox, "Graph length", Spans.Select(q => "Graph - " + q + (q == 1 ? " Minute" : " Minutes")).ToArray(), Skin.S(130)); spanBox.Margin = new Padding(0, Skin.S(3), Skin.S(6), 0);
        rateBox.SelectedIndex = Math.Max(0, Array.IndexOf(Rates, Setting("Rate", 500))); spanBox.SelectedIndex = Math.Max(0, Array.IndexOf(Spans, Setting("GraphMinutes", 1)));
        rateBox.SelectedIndexChanged += delegate { SetRate(Rates[rateBox.SelectedIndex]); Remember("Rate", rate); }; spanBox.SelectedIndexChanged += delegate { SetSpan(); Remember("GraphMinutes", Spans[spanBox.SelectedIndex]); };
        copyButton.Click += delegate { CopySpecs(); }; saveButton.Click += delegate { SaveSpecs(); }; devCopyButton.Click += delegate { CopyDeviceInfo(devCopyButton, null); };
        reset.Click += delegate { local.Clear(); useLocal = true; if (snap != null) Accumulate(snap); grid.Invalidate(); };
        RadeonInit(); bar.Controls.AddRange(barOrder = new Control[] { radeonFix, find, hide, endTask, newTask, moveCores, coreRules, coreWalls, connBox, connNote, svcBox, svcStart, svcStop, svcRestart, svcType, bootSwitch, bootFile, bootNote, softBox, softRemove, softFolder, upOne, upAll, softNote, cleanRun, cleanScan, cleanMore, cleanNote, runJob, stopJob, copyJob, jobNote, planBox, tweakSwitch, tweakPower, firmBox, firmRun, firmOne, firmCopy, firmNote, checkRun, checkOpen, checkMine, checkCopy, checkNote, phoneSwitch, phonePair, phoneGet, phoneAllow, phoneUnlock, phoneDrop, phoneNote, crashBox, crashCopy, crashDumps, crashLogs, crashNote, undoButton, pointButton, restoreButton, undoNote, drvBox, drvCheck, drvPage, drvCopy, drvNote, deadRun, deadScan, deadNote, spanBox, reset, modes[0], modes[1], modes[2], copyButton, saveButton, devCopyButton, storRefresh, storDiskMgmt, storOptimize, storCleanup, storCopy, captureButton, testButton, trendsButton, profButton, limitButton, keysButton, styleBox, colorBox, groundBox, siteBox, runSpeed, runScore, copyScore, runWei }); foreach (Button b in barOrder.OfType<Button>()) b.Margin = new Padding(Skin.S(3), Skin.S(3), Skin.S(3), 0);
        gameBar2.Controls.AddRange(new Control[] { overlayBox, dataButton, preview, folder });
        foreach (Button b in gameBar2.Controls.OfType<Button>()) b.Margin = new Padding(Skin.S(3), Skin.S(2), Skin.S(3), 0);

        grid.Dock = DockStyle.Fill; grid.VirtualMode = true; grid.ReadOnly = true; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false; grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.MultiSelect = false; grid.BorderStyle = BorderStyle.None;
        grid.BackgroundColor = Skin.Back; grid.GridColor = Skin.Line; grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal; grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None; grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing; grid.ColumnHeadersHeight = Skin.S(28);
        grid.ColumnHeadersDefaultCellStyle.BackColor = Skin.Back; grid.ColumnHeadersDefaultCellStyle.ForeColor = Skin.Muted; grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Skin.Back;
        grid.DefaultCellStyle.BackColor = Skin.Back; grid.DefaultCellStyle.ForeColor = Skin.Text; grid.DefaultCellStyle.SelectionBackColor = Skin.Pick; grid.DefaultCellStyle.SelectionForeColor = Skin.Text;
        grid.RowTemplate.Height = Skin.S(25); grid.AccessibleName = "Sensor readings";
        string[] cols = { "Sensor", "Current", "Min", "Max", "Average" };
        for (int i = 0; i < 5; i++)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn { HeaderText = cols[i], SortMode = DataGridViewColumnSortMode.NotSortable, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = i == 0 ? 40 : 15 };
            if (i > 0) { c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight; c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight; }
            grid.Columns.Add(c);
        }
        grid.CellValueNeeded += CellValue; grid.CellFormatting += CellFormat;
        grid.CellMouseClick += delegate(object o, DataGridViewCellMouseEventArgs e) { if (e.Button == MouseButtons.Left) Toggle(e.RowIndex); else if (e.Button == MouseButtons.Right) SensorMenu(e.RowIndex); };
        grid.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Enter && grid.CurrentCell != null) { Toggle(grid.CurrentCell.RowIndex); e.Handled = true; } else if (e.KeyCode == Keys.Apps && grid.CurrentCell != null) { SensorMenu(grid.CurrentCell.RowIndex); e.Handled = true; } };
        grid.SelectionChanged += delegate { if (!rebuilding) { Row r = Current(); if (r != null && r.R != null) { selected = r.R.Id; graphs[r.H.Type.StartsWith("Gpu") ? 1 : 0].Id = selected; ShowGraph(); } } };

        BuildPages(); BuildNet(); StyleSpecs();
        graphPanel.Dock = DockStyle.Bottom; graphPanel.Height = Skin.S(172); graphPanel.ColumnCount = 2; graphPanel.RowCount = 1; graphPanel.Padding = new Padding(Skin.S(6), Skin.S(6), Skin.S(6), 0);
        for (int i = 0; i < 2; i++) { graphPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); graphs[i].Data = hist; graphPanel.Controls.Add(new ElementHost { Dock = DockStyle.Fill, Margin = new Padding(Skin.S(3)), BackColor = Skin.Panel, AccessibleName = i == 0 ? "Left graph" : "Right graph", Child = graphs[i] }, i, 0); }
        anim.Interval = 100; anim.Tick += delegate { showing = Visible && WindowState != FormWindowState.Minimized; drawn = showing && (TestMode != 0 || Sight.Seen(Handle)); Beat.Calm = still && TestMode == 0 && game != null && GameFinder.WindowOf(game.Pid) != IntPtr.Zero; charge.Live = drawn && !Beat.Calm; foreach (Graph q in graphs) q.Live = drawn && view == 0; if (cpuView != null) cpuView.Live = drawn && view == 1; gpuView.Live = drawn && view == 3; NetLive(); if (live.Model != null) for (int i = 0; i < styles.Length; i++) styles[i].Live = drawn && view == 6 && i == Skin.Style && snap != null; if (++beat % 4 == 0) OverlayTick(); }; anim.Start();
        status.Dock = DockStyle.Bottom; status.Height = Skin.S(26); status.ForeColor = Skin.Muted; status.TextAlign = ContentAlignment.MiddleLeft; status.Padding = new Padding(Skin.S(8), 0, 0, 0);

        offline.Dock = DockStyle.Fill; offline.BackColor = Skin.Back;
        message.Dock = DockStyle.Top; message.Height = Skin.S(120); message.TextAlign = ContentAlignment.BottomCenter; message.Text = "Connecting to the sensor service...";
        startSvc.Text = "Start the Service"; startSvc.AutoSize = true; Flat(startSvc); startSvc.Visible = false; startSvc.Click += delegate { StartService(); };
        offline.Controls.Add(startSvc); offline.Controls.Add(message);
        offline.Resize += delegate { startSvc.Location = new Point((offline.Width - startSvc.Width) / 2, message.Height + Skin.S(14)); };

        try { cpuView = new CpuView(new CpuModel()); live.Model = cpuView.Model; cpuView.Clicked += OpenCore; coreOn = Setting("Cores", 1) == 1; still = Setting("Still", 0) == 1; string fast = FastName(cpuView.Model); if (fast != null) Trial.What[7] = fast; cpuHost = new ElementHost { Dock = DockStyle.Fill, Visible = false, BackColor = Skin.Back, AccessibleName = "CPU usage graphs", Child = cpuView }; Controls.Add(cpuHost); } catch { nav[1].Off = true; }
        Controls.Add(liveHost); Controls.Add(gpuHost); Controls.Add(netHost); Controls.Add(healthHost); Controls.Add(scoreHost); Controls.Add(procGrid); Controls.Add(connGrid); Controls.Add(svcGrid); Controls.Add(bootGrid); Controls.Add(softGrid); Controls.Add(cleanGrid); Controls.Add(repairPanel); Controls.Add(tweakPanel); Controls.Add(checkPanel); Controls.Add(phonePanel); Controls.Add(soundPanel); Controls.Add(monPanel); Controls.Add(mousePanel); Controls.Add(kbdPanel); Controls.Add(firmPanel); Controls.Add(crashPanel); Controls.Add(undoGrid); Controls.Add(drvGrid); Controls.Add(deadGrid); Controls.Add(gamesPanel); Controls.Add(specGrid); Controls.Add(storagePanel); Controls.Add(grid); Controls.Add(offline); Controls.Add(graphPanel); Controls.Add(status); Controls.Add(gameBar2); Controls.Add(bar); Controls.Add(header); Controls.Add(side);
        offline.BringToFront(); grid.Visible = false;

        SetRate(Rates[rateBox.SelectedIndex]); SetSpan(); SetMode(0); nav[6].Off = live.Model == null; LayoutSide(); Inset(grid); Inset(procGrid); Inset(connGrid); Inset(svcGrid); Inset(bootGrid); Inset(softGrid); Inset(cleanGrid); Inset(jobGrid); Inset(tweakGrid); Inset(checkGrid); Inset(firmGrid); Inset(crashGrid); Inset(undoGrid); Inset(drvGrid); Inset(deadGrid); Inset(specGrid); SetView(live.Model == null ? 0 : 6);
        if (cpuView != null)
        {
            tick.Tick += delegate { cpuView.Model.Sample(); if (cpuView.Live) cpuView.Update(); }; tick.Start();
        }
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("Open RevoScope", null, delegate { Reveal(); });
        menu.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem trayCap = new ToolStripMenuItem("Start Capture"); trayCap.Click += delegate { ToggleCapture(); };
        ToolStripMenuItem trayOverlay = new ToolStripMenuItem("Overlay");
        ToolStripMenuItem traySound = new ToolStripMenuItem("Sound Output");
        ToolStripMenuItem trayPlan = new ToolStripMenuItem("Power Plan");
        menu.Items.Add(trayCap); menu.Items.Add(trayOverlay); menu.Items.Add(traySound); menu.Items.Add(trayPlan);
        menu.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem auto = new ToolStripMenuItem("Start with Windows"); auto.Click += delegate { SetAutoStart(!AutoStart()); };
        menu.Opening += delegate
        {
            auto.Checked = AutoStart();
            trayCap.Text = Capturing ? "Stop Capture" : "Start Capture";
            trayOverlay.DropDownItems.Clear();
            for (int i = 0; i < OverlayText.Length; i++)
            {
                int pos = i;
                ToolStripMenuItem oi = new ToolStripMenuItem(OverlayText[i].Replace("Overlay - ", ""), null, delegate { overlayBox.SelectedIndex = pos; }) { Checked = overlayPos == pos };
                trayOverlay.DropDownItems.Add(oi);
            }
            trayOverlay.DropDownItems.Add(new ToolStripSeparator());
            trayOverlay.DropDownItems.Add(new ToolStripMenuItem("Compact Horizontal Bar", null, delegate { SetOverlayCompact(!overlayCompact); }) { Checked = overlayCompact });

            traySound.DropDownItems.Clear();
            try
            {
                string def = Sound.Default(false, false);
                foreach (SoundDevice sd in Sound.List(false))
                {
                    string sid = sd.Id;
                    ToolStripMenuItem si = new ToolStripMenuItem(sd.Name, null, delegate { try { Sound.SetDefault(sid, false); if (view == 24) SoundFill(soundOut, true); } catch { } }) { Checked = def != null && def.Equals(sid, StringComparison.OrdinalIgnoreCase) };
                    traySound.DropDownItems.Add(si);
                }
            }
            catch { }
            traySound.Enabled = traySound.DropDownItems.Count > 0;

            trayPlan.DropDownItems.Clear();
            try
            {
                Guid act = Plans.Active();
                foreach (KeyValuePair<Guid, string> pl in Plans.All())
                {
                    Guid pg = pl.Key;
                    ToolStripMenuItem pi = new ToolStripMenuItem(pl.Value, null, delegate { try { Plans.Use(pg); } catch { } }) { Checked = pg == act };
                    trayPlan.DropDownItems.Add(pi);
                }
            }
            catch { }
            trayPlan.Enabled = trayPlan.DropDownItems.Count > 0;
        };
        menu.Items.Add(auto); menu.Items.Add(new ToolStripSeparator()); menu.Items.Add("Exit", null, delegate { Quit(); }); BuildUpdates(menu);
        tray.Icon = new Icon(Icon, SystemInformation.SmallIconSize); tray.Text = "RevoScope"; tray.ContextMenuStrip = menu; tray.Visible = true;
        tray.MouseClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Reveal(); };

        mayShow = !startHidden;
        Resize += delegate { if (WindowState == FormWindowState.Minimized && Visible && !revealing) Hide(); };
        FormClosing += delegate(object o, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !quit && TestMode == 0 && Setting("CloseToTray", 1) == 1)
            {
                e.Cancel = true; Hide(); if (Setting("TrayTold", 0) == 0) { Remember("TrayTold", 1); tray.ShowBalloonTip(8000, "Still running", "RevoScope is in the tray. Right-click its icon to exit, or change this under Settings.", ToolTipIcon.Info); }
                return;
            }
            closing = true; GearBack(); speed.Stop(); bench.Stop(); firm.Stop("RevoScope closed before the test was done."); if (game != null) EndGame(); SaveSession(); tray.Visible = false; };
        
        IntPtr force = Handle;   // needed for BeginInvoke when starting hidden
        int dark = 1; DwmSetWindowAttribute(force, 20, ref dark, 4);
        Shown += delegate { MaybePromptIgpu(); };
        new Thread(Loop) { IsBackground = true }.Start(); new Thread(Watch) { IsBackground = true }.Start();
    }

    static void Flat(Button b) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; b.Padding = new Padding(Skin.S(6), 0, Skin.S(6), 0); }

    bool mayShow = true, revealing;
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
    protected override void SetVisibleCore(bool v) { base.SetVisibleCore(v && mayShow); }   // a hidden start stays hidden until the window is asked for
    public void Reveal() { mayShow = revealing = true; try { Show(); if (WindowState == FormWindowState.Minimized) ShowWindow(Handle, 9); Activate(); MaybePromptIgpu(); } finally { revealing = false; } }
    void Quit() { quit = true; Close(); }

    public ContextMenuStrip ShowOptions()
    {
        optionMenu.Items.Clear(); optionMenu.BackColor = Skin.Panel; bool auto = AutoStart();
        Option("Always on Top", TopMost, true, delegate { TopMost = !TopMost; });
        Option("Close Button Hides to Tray", Setting("CloseToTray", 1) == 1, true, delegate { Remember("CloseToTray", 1 - Setting("CloseToTray", 1)); });
        Option("Start with Windows", auto, true, delegate { SetAutoStart(!auto); });
        Option("Start Hidden in Tray", Setting("StartHidden", 1) == 1, auto, delegate { Remember("StartHidden", 1 - Setting("StartHidden", 1)); SetAutoStart(true); });
        Option("Alerts (Heat, Stopped Fans, Stuck Programs)", alerts.Checked, true, delegate { alerts.Checked = !alerts.Checked; });
        LowMenu();
        Option("Pause Animations While You Play", still, true, delegate { still = !still; Remember("Still", still ? 1 : 0); });
        Option("Show Which Apps Use Each Core", coreOn, true, delegate { coreOn = !coreOn; Remember("Cores", coreOn ? 1 : 0); if (!coreOn) TakeCores(null); if (cpuView != null) cpuView.Update(); });
        Option("Auto-Save Full Game Sessions", Setting("AutoSession", 1) == 1, true, delegate { SetAutoSession(Setting("AutoSession", 1) != 1); });
        optionMenu.Items.Add(new ToolStripSeparator());
        Option("Check for Updates Automatically", Setting("CheckUpdates", 1) == 1, true, delegate { Remember("CheckUpdates", 1 - Setting("CheckUpdates", 1)); if (Setting("CheckUpdates", 1) == 1) LookForUpdate(false); });
        Option(newer != null ? "Update to " + newer.V : "Check for Updates Now (You Have " + Updates.Mine + ")", false, true, delegate { if (newer != null) ShowUpdate(); else LookForUpdate(true); });
        Option("Join the RevoScope Discord", false, true, delegate { try { Process.Start("https://discord.gg/P2dc452cVe"); } catch { } }); Option("Support RevoScope on Ko-fi", false, true, delegate { try { Process.Start("https://ko-fi.com/itsjustrevo"); } catch { } }); optionMenu.Items.Add(new ToolStripSeparator()); Option("Exit", false, true, delegate { Quit(); }); optionMenu.Show(options, new Point(Skin.S(12), 0), ToolStripDropDownDirection.AboveRight); return optionMenu;
    }
    void Option(string text, bool on, bool can, Action act) { ToolStripMenuItem i = new ToolStripMenuItem((on ? "\u2713  " : "      ") + text) { ForeColor = on && can ? Skin.Accent : Skin.Text, BackColor = Skin.Panel, Enabled = can, Checked = on, AccessibleName = text + (on ? ", on" : "") }; i.Click += delegate { act(); }; optionMenu.Items.Add(i); }

    void Loop()
    {
        while (!closing)
        {
            Stopwatch took = Stopwatch.StartNew(); bool live = showing; int pid = wantPid, every = live ? rate : pid != 0 && overlayPos > 0 && !overlayOff ? (Shows(5) ? 500 : 1000) : 2000;
            Snap s = null; try { s = Hub.Read(live || pid != 0 ? every : 0, pid, WantCores(live, pid)); } catch { }
            if (closing) return;
            try { BeginInvoke((Action)delegate { Apply(s); }); } catch { return; }
            int left = s == null || !s.Ready ? 1500 : Math.Max(30, every - (int)took.ElapsedMilliseconds);
            if (live && s != null && s.Ready && Clock.Now - s.Updated < every * 3) left = (int)Math.Max(30, Math.Min(every, s.Updated + every + 60 - Clock.Now));   // ask just after the service has fresh readings, so the graphs never wait for one
            for (; left > 0 && !closing && (live || !showing); left -= 100) Thread.Sleep(Math.Min(100, left));   // wakes early when the window is opened
        }
    }

    void Apply(Snap s)
    {
        bool stale = s != null && s.Ready && (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds - s.Updated > 20000;
        if (s == null || !s.Ready)
        {
            offline.Visible = view == 0 || view == 6; grid.Visible = liveHost.Visible = false; startSvc.Visible = s == null;
            message.Text = s == null ? "The sensor service isn't running." : "The sensor service is starting...";
            status.Text = ""; tray.Text = "RevoScope"; foreach (Tile t in tiles) { t.Value = "-"; t.Heat = 0; t.Invalidate(); }
            return;
        }
        snap = s;
        if (s.Updated != lastUpdate) { lastUpdate = s.Updated; Accumulate(s); }
        offline.Visible = false; grid.Visible = view == 0; liveHost.Visible = view == 6;
        Hw chip = s.Hardware.FirstOrDefault(h => h.Type == "Cpu"); if (cpuView != null && chip != null && !chip.Off) { cpuView.Model.Attach(chip); cpuView.CpuName = chip.Name; }
        Rebuild(false); Tiles(); OnSnap(s);
        if (graphs[0].Id == null) graphs[0].Id = FirstTemp(false, "Tctl", "Package", "Core Max", "Core");
        if (graphs[1].Id == null) graphs[1].Id = FirstTemp(true, "GPU Core", "GPU");
        ShowGraph(); grid.Invalidate();
        bool driver = s.Driver != "not installed";
        status.Text = (stale ? "Readings have stopped updating. " : "") + s.Hardware.Sum(h => h.Readings.Count(r => r.Value.HasValue)) + " readings, updated every " + (rate / 1000.0) + (rate == 1000 ? " second" : " seconds") +
            (driver ? "" : ". The PawnIO driver isn't installed, so CPU temps and board fans are missing");
        status.ForeColor = stale || !driver ? Skin.Warm : Skin.Muted;
    }

    void Accumulate(Snap s)
    {
        hist.Begin(s.Updated); if (cpuView != null) hist.Set("use", cpuView.Model.Use); if (s.Frames != null && s.Frames.Fps.HasValue) hist.Set("fps", s.Frames.Fps.Value);
        foreach (Hw h in s.Hardware) foreach (Reading r in h.Readings) if (r.Value.HasValue) hist.Set(r.Id, r.Value.Value);
        hist.End();
        foreach (Hw h in s.Hardware) foreach (Reading r in h.Readings)
        {
            if (!r.Value.HasValue) continue;
            Acc a; if (!local.TryGetValue(r.Id, out a)) local[r.Id] = a = new Acc();
            a.Min = Math.Min(a.Min, r.Value.Value); a.Max = Math.Max(a.Max, r.Value.Value); a.Sum += r.Value.Value; a.N++;
        }
    }

    bool Wanted(Hw h, Reading r)
    {
        if ((!r.Value.HasValue && h.Type != "Battery") || (r.Label == "Fullscreen FPS" && r.Max < 0)) return false;
        string q = find.Text.Trim();
        if (q.Length > 0) return (h.Name + " " + r.Label + " " + r.Type).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        if (!hide.Checked) return true;
        if (Ignored(h, r)) return false;
        if (h.Type == "Battery") return true;
        if (r.Type == "Fan" && h.Type.StartsWith("Gpu")) return true;   // 0 RPM is normal for an idle GPU
        return r.Max.HasValue && (r.Max.Value != 0 || r.Min.Value != 0);
    }

    void Rebuild(bool resetScroll)
    {
        if (snap == null) return;
        foreach (Hw h in snap.Hardware) if (h.Type == "Network" && seenNetwork.Add(h.Id)) collapsed.Add(h.Id);
        List<Row> n = new List<Row>(); StringBuilder sig = new StringBuilder();
        bool searching = find.Text.Trim().Length > 0;
        foreach (Hw h in snap.Hardware)
        {
            List<Reading> rs = h.Readings.Where(r => Wanted(h, r)).ToList();
            if (rs.Count == 0 && !(h.Off && (!searching || h.Name.IndexOf(find.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0))) continue;
            n.Add(new Row { H = h }); sig.Append(h.Id).Append(h.Off ? '!' : ';');
            if (collapsed.Contains(h.Id) && !searching) { sig.Append("-;"); continue; }
            foreach (Reading r in rs) { n.Add(new Row { H = h, R = r }); sig.Append(r.Id).Append(';'); }
        }
        rows = n; string g = sig.ToString();
        if (g == signature) return;
        signature = g; rebuilding = true;
        int first = resetScroll ? 0 : Math.Max(0, grid.FirstDisplayedScrollingRowIndex);
        grid.RowCount = rows.Count;
        if (rows.Count > 0)
        {
            int at = selected == null ? -1 : rows.FindIndex(r => r.R != null && r.R.Id == selected);
            grid.ClearSelection();
            try { if (at >= 0) { grid.CurrentCell = grid.Rows[at].Cells[0]; } if (grid.Visible) grid.FirstDisplayedScrollingRowIndex = Math.Min(first, rows.Count - 1); } catch (InvalidOperationException) { }
        }
        rebuilding = false; grid.Invalidate();
    }

    Row Current() { return grid.CurrentCell != null && grid.CurrentCell.RowIndex < rows.Count ? rows[grid.CurrentCell.RowIndex] : null; }

    void Toggle(int i)
    {
        if (i < 0 || i >= rows.Count || rows[i].R != null) return;
        if (!collapsed.Remove(rows[i].H.Id)) collapsed.Add(rows[i].H.Id);
        Rebuild(false);
    }

    void CellValue(object o, DataGridViewCellValueEventArgs e)
    {
        if (e.RowIndex >= rows.Count) return;
        Row r = rows[e.RowIndex];
        if (r.R == null) { e.Value = e.ColumnIndex == 0 ? (collapsed.Contains(r.H.Id) && find.Text.Trim().Length == 0 ? "\u25B8  " : "\u25BE  ") + r.H.Name + (r.H.Off ? "  (not being read)" : ignored.Contains(r.H.Id) ? "  (ignored)" : "") : ""; return; }
        Acc a = null; if (useLocal) local.TryGetValue(r.R.Id, out a);
        switch (e.ColumnIndex)
        {
            case 0: e.Value = "      " + r.R.Label + Kind(r.R.Type) + (Ignored(r.H, r.R) ? "  (ignored)" : ""); break;
            case 1: e.Value = Hub.Format(r.R.Type, r.R.Value); break;
            case 2: e.Value = Hub.Format(r.R.Type, a != null ? a.Min : r.R.Min); break;
            case 3: e.Value = Hub.Format(r.R.Type, a != null ? a.Max : r.R.Max); break;
            case 4: e.Value = Hub.Format(r.R.Type, a != null ? a.Sum / a.N : r.R.Avg); break;
        }
    }

    // ---- ignoring sensors (no alerts, hidden with Hide Unused) and turning devices off (the service stops reading them)
    readonly HashSet<string> ignored = LoadIgnored();
    readonly ContextMenuStrip sensorMenu = new ContextMenuStrip { ShowImageMargin = false };
    static HashSet<string> LoadIgnored() { try { return new HashSet<string>((Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCSensorHub", "Ignored", null) as string[]) ?? new string[0]); } catch { return new HashSet<string>(); } }
    bool Ignored(Hw h, Reading r) { return ignored.Contains(r.Id) || ignored.Contains(h.Id); }
    void Ignore(string id)
    {
        if (!ignored.Remove(id)) ignored.Add(id);
        try { Registry.SetValue(@"HKEY_CURRENT_USER\Software\PCSensorHub", "Ignored", ignored.ToArray(), RegistryValueKind.MultiString); } catch { }
        signature = null; Rebuild(false); grid.Invalidate();
    }
    void TurnDevice(Hw h)
    {
        bool on = h.Off; string id = h.Id;
        if (!on && MessageBox.Show(this, "Stop reading " + h.Name + "?\n\nUse this if reading it causes stutter, fans changing speed or crashes. Its readings and alerts are gone until you turn it back on. This applies to everyone who uses this PC.", "RevoScope", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { Hub.Turn(id, on); } catch { } });
    }
    void SensorMenu(int i)
    {
        if (i < 0 || i >= rows.Count) return;
        Row r = rows[i]; if (r.R != null) grid.CurrentCell = grid.Rows[i].Cells[0];
        Hw h = r.H; string id = r.R != null ? r.R.Id : h.Id;
        sensorMenu.Items.Clear(); sensorMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColors()); sensorMenu.BackColor = Skin.Panel; sensorMenu.ForeColor = Skin.Text;
        if (!h.Off) sensorMenu.Items.Add((ignored.Contains(id) ? "Stop Ignoring This " : "Ignore This ") + (r.R != null ? "Sensor" : "Device"), null, delegate { Ignore(id); });
        if (h.CanOff) sensorMenu.Items.Add(h.Off ? "Read This Device Again" : "Stop Reading This Device", null, delegate { TurnDevice(h); });
        if (sensorMenu.Items.Count > 0) sensorMenu.Show(Cursor.Position);
    }

    static string Kind(string t) { return t == "Load" ? " load" : t == "Clock" ? " clock" : t == "Control" ? " duty" : t == "Power" ? " power" : t == "Voltage" ? " voltage" : ""; }

    void CellFormat(object o, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex >= rows.Count) return;
        Row r = rows[e.RowIndex];
        if (r.R == null) { e.CellStyle.BackColor = Skin.Panel; e.CellStyle.SelectionBackColor = Skin.Panel; e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = Skin.Accent; return; }
        if (Ignored(r.H, r.R)) { e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = Skin.Muted; return; }
        if (e.ColumnIndex == 1) e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = Skin.ForHeat(Hub.Heat(r.H, r.R));
        else if (e.ColumnIndex > 1) e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = Skin.Muted;
    }

    void ShowGraph()
    {
        if (snap == null) return;
        foreach (Graph q in graphs) foreach (Hw h in snap.Hardware) foreach (Reading r in h.Readings)
            if (r.Id == q.Id) { q.Caption = h.Name + ": " + r.Label + Kind(r.Type); q.Type = r.Type; q.Now = r.Value; }
        foreach (Graph q in graphs) if (q.Live) q.Update();
    }

    string FirstTemp(bool gpu, params string[] labels)
    {
        foreach (string l in labels) foreach (Hw h in snap.Hardware.Where(x => gpu ? x.Type.StartsWith("Gpu") : x.Type == "Cpu"))
        {
            Reading r = h.Readings.FirstOrDefault(x => x.Type == "Temperature" && x.Value.HasValue && x.Label.Contains(l)); if (r != null) return r.Id;
        }
        return null;
    }

    static void Drop(Pick c, string name, string[] items, int width)
    {
        Flat(c); c.AutoSize = true; c.MinimumSize = new Size(width, 0); c.AccessibleName = name; c.Fill(items);
    }

    void SetRate(int ms)
    {
        rate = ms; int cpu = Math.Max(500, ms); foreach (Graph q in graphs) q.Delay = ms + 300; gpuView.Delay = ms + 300; foreach (LiveView q in styles) q.Delay = ms + 300;   // Windows can't measure CPU usage well in under half a second
        if (cpuView != null && (tick.Interval != cpu || !tick.Enabled)) { cpuView.Model.Filled = 0; cpuView.Model.Seconds = cpu / 1000.0; tick.Interval = cpu; }
    }

    void SetSpan() { netView.Span = Spans[spanBox.SelectedIndex] * 60000; gpuView.Span = Spans[spanBox.SelectedIndex] * 60000; foreach (LiveView q in styles) q.Span = Spans[spanBox.SelectedIndex] * 60000; foreach (Graph q in graphs) { q.Span = Spans[spanBox.SelectedIndex] * 60000; if (q.Live) q.Update(); } }

    // test mode: windows can't print GPU-drawn graphs, so they are rendered and pasted in
    public void Shoot(string file)
    {
        using (Bitmap b = new Bitmap(Width, Height)) using (Graphics g = Graphics.FromImage(b))
        {
            DrawToBitmap(b, new Rectangle(0, 0, Width, Height));
            foreach (ElementHost h in new[] { cpuHost, gpuHost, liveHost, netHost, healthHost, scoreHost, view == 5 ? cutHost : null }.Concat(graphPanel.Controls.OfType<ElementHost>()).Where(h => h != null && h.Visible))
            {
                System.Windows.Media.Imaging.RenderTargetBitmap t = new System.Windows.Media.Imaging.RenderTargetBitmap(h.Width, h.Height, 96 * Skin.Scale, 96 * Skin.Scale, System.Windows.Media.PixelFormats.Pbgra32);
                t.Render(h.Child); System.Windows.Media.Imaging.PngBitmapEncoder e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(t));
                using (MemoryStream m = new MemoryStream()) { e.Save(m); using (Image i = Image.FromStream(m)) { Point p = h.PointToScreen(Point.Empty); g.DrawImage(i, p.X - Left, p.Y - Top, h.Width, h.Height); } }
            }
            b.Save(file); if (optionMenu.Visible) using (Bitmap c = new Bitmap(optionMenu.Width, optionMenu.Height)) { optionMenu.DrawToBitmap(c, new Rectangle(Point.Empty, c.Size)); c.Save(file + ".menu.png"); } if (overlay != null) using (Bitmap c = new Bitmap(overlay.Width, overlay.Height)) { overlay.DrawToBitmap(c, new Rectangle(Point.Empty, c.Size)); c.Save(file + ".overlay.png"); }
            Plots q = view == 1 ? (Plots)cpuView : view == 3 ? (Plots)gpuView : view == 6 ? (Plots)styles[Skin.Style] : view == 7 ? (Plots)netView : view == 8 ? (Plots)healthView : view == 9 ? (Plots)scoreView : graphs[0]; File.WriteAllText(file + ".txt", (q.Frames / q.Seconds).ToString("0.0") + " fps, longest gap " + q.Worst.ToString("0") + " ms, gaps over 30 ms: " + q.Slow + " of " + q.Frames + ", largest core move in one frame " + LiveView.Jump.ToString("0.0") + " of 100, graph ran out in " + q.Late + " frames, by up to " + q.Missing.ToString("0") + " ms");
        }
    }

    static int Setting(string n, int fallback) { try { return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCSensorHub", n, fallback) ?? fallback); } catch { return fallback; } }
    static void Remember(string n, int v) { try { Registry.SetValue(@"HKEY_CURRENT_USER\Software\PCSensorHub", n, v); } catch { } }
    static Reading Pick(Hw h, string type, params string[] names)
    {
        if (h == null) return null;
        foreach (string n in names) { Reading r = h.Readings.FirstOrDefault(x => x.Type == type && x.Value.HasValue && x.Label.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0 && !Hub.IsLimit(x.Label)); if (r != null) return r; }
        return null;
    }

    void Tiles()
    {
        Hw cpu = snap.Hardware.FirstOrDefault(h => h.Type == "Cpu"), gpu = snap.Hardware.FirstOrDefault(h => h.Type.StartsWith("Gpu")),
            mem = snap.Hardware.FirstOrDefault(h => h.Type == "Memory" && h.Name.Contains("Total"));
        Reading ct = Pick(cpu, "Temperature", "Tctl", "Package", "Core Max", "Core"), gt = Pick(gpu, "Temperature", "GPU Core", "GPU");
        Set(0, cpu, ct); Set(1, cpu, Pick(cpu, "Power", "Package")); Set(2, gpu, gt); Set(3, gpu, Pick(gpu, "Temperature", "Hot Spot"));
        Set(4, gpu, Pick(gpu, "Power", "Package", "Board", "GPU Power", "GPU")); Set(5, mem, Pick(mem, "Load", "Memory"));
        Strip(); LookPhones();
        tray.Text = "CPU " + Hub.Format("Temperature", ct == null ? null : ct.Value) + "\nGPU " + Hub.Format("Temperature", gt == null ? null : gt.Value);
    }

    void Set(int i, Hw h, Reading r) { tiles[i].Value = r == null ? "-" : Hub.Format(r.Type, r.Value); tiles[i].Heat = r == null ? 0 : Hub.Heat(h, r); tiles[i].Invalidate(); }

    void StyleSpecs()
    {
        specGrid.Dock = DockStyle.Fill; specGrid.Visible = false; specGrid.ReadOnly = true; specGrid.AllowUserToAddRows = false; specGrid.AllowUserToDeleteRows = false; specGrid.AllowUserToResizeRows = false;
        specGrid.RowHeadersVisible = false; specGrid.ColumnHeadersVisible = false; specGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; specGrid.BorderStyle = BorderStyle.None;
        specGrid.BackgroundColor = Skin.Back; specGrid.GridColor = Skin.Line; specGrid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        specGrid.DefaultCellStyle = new DataGridViewCellStyle(grid.DefaultCellStyle); specGrid.RowTemplate.Height = Skin.S(27); specGrid.AccessibleName = "Hardware specs";
        for (int i = 0; i < 2; i++) specGrid.Columns.Add(new DataGridViewTextBoxColumn { SortMode = DataGridViewColumnSortMode.NotSortable, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = i == 0 ? 28 : 72 });
    }

    static void Mark(Button[] set, int on)
    {
        for (int i = 0; i < set.Length; i++) { set[i].BackColor = i == on ? Skin.Pick : Skin.Panel; set[i].FlatAppearance.BorderColor = i == on ? Skin.Accent : Skin.Line; set[i].AccessibleDescription = i == on ? "Selected" : ""; }
    }

    public void SetMode(int m) { Mark(modes, m); if (cpuView != null) { cpuView.Mode = m; cpuView.Update(); } }

    void ChangeView(int v)
    {
        view = v;
        find.Visible = v == 0 || v == 4 || v > 9 && v < 14 || v == 17 || v == 19; connBox.Visible = connNote.Visible = v == 10; endTask.Visible = newTask.Visible = moveCores.Visible = coreRules.Visible = coreWalls.Visible = v == 4; hide.Visible = reset.Visible = spanBox.Visible = graphPanel.Visible = v == 0;
        foreach (Button b in modes) b.Visible = v == 1;
        copyButton.Visible = saveButton.Visible = devCopyButton.Visible = v == 2; copyButton.Enabled = saveButton.Enabled = specs != null; copyButton.Text = "Copy"; devCopyButton.Text = "Copy Device Info";
        offline.Visible = (v == 0 || v == 6) && snap == null; grid.Visible = v == 0 && snap != null; specGrid.Visible = v == 2;
        if (cpuHost != null) cpuHost.Visible = v == 1; PagesView(v);
        if (v == 2 && specGrid.Rows.Count == 0)
        {
            specGrid.Rows.Add("Reading your hardware...", "");
            Thread t = new Thread(delegate() { List<SpecSection> s = Specs.Collect(); try { BeginInvoke((Action)delegate { FillSpecs(s); }); } catch { } });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.MTA); t.Start();
        }
    }
    void FillSpecs(List<SpecSection> s)
    {
        specs = s; specGrid.Rows.Clear();
        foreach (SpecSection c in s)
        {
            DataGridViewRow h = specGrid.Rows[specGrid.Rows.Add(c.Title, "")];
            h.DefaultCellStyle.BackColor = h.DefaultCellStyle.SelectionBackColor = Skin.Panel; h.DefaultCellStyle.ForeColor = h.DefaultCellStyle.SelectionForeColor = Skin.Accent;
            foreach (string[] l in c.Lines) { DataGridViewRow w = specGrid.Rows[specGrid.Rows.Add("   " + l[0], l[1])]; w.Cells[0].Style.ForeColor = w.Cells[0].Style.SelectionForeColor = Skin.Muted; w.Cells[1].ToolTipText = l[1]; }
        }
        specGrid.ClearSelection(); copyButton.Enabled = saveButton.Enabled = true;
    }

    void CopySpecs() { try { Clipboard.SetText(Specs.ToText(specs)); copyButton.Text = "Copied"; } catch (ExternalException) { copyButton.Text = "Try Again"; } }
    void CopyDeviceInfo(Button btn, Action<string> say)
    {
        btn.Enabled = false; btn.Text = "Reading...";
        string ver = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        List<string> det = snap == null ? new List<string>() : snap.Hardware.Where(h => h.Type == "Battery").Select(h => h.Name + "  (" + (h.Readings.Count > 0 && h.Readings[0].Value.HasValue ? Math.Round(h.Readings[0].Value.Value) + "%" + (h.Charging ? ", charging" : "") : "off or asleep") + ")").ToList();
        ThreadPool.QueueUserWorkItem(delegate
        {
            string report = Hid.DeviceReport(ver, det);
            try
            {
                BeginInvoke((Action)delegate
                {
                    btn.Enabled = true;
                    try
                    {
                        Clipboard.SetText(report);
                        btn.Text = "Copied";
                        if (say != null) say("Device info copied (no personal data). Paste it in Discord so we can add support for your mouse, headset, keyboard or controller.");
                        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 4000 };
                        t.Tick += delegate { t.Stop(); t.Dispose(); if (!btn.IsDisposed && btn.Text == "Copied") btn.Text = "Copy Device Info"; };
                        t.Start();
                    }
                    catch (ExternalException) { btn.Text = "Try Again"; }
                });
            }
            catch (InvalidOperationException) { }
        });
    }

    void SaveSpecs()
    {
        using (System.Windows.Forms.SaveFileDialog d = new System.Windows.Forms.SaveFileDialog { FileName = "PC specs.txt", Filter = "Text file|*.txt" })
            if (d.ShowDialog(this) == DialogResult.OK)
                try { File.WriteAllText(d.FileName, Specs.ToText(specs), Encoding.UTF8); } catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    void StartService()
    {
        try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), "start PCSensorHub") { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }); message.Text = "Starting the service..."; }
        catch { message.Text = "The service wasn't started."; }
    }

    public static void StartAgain() { if (Setting("StartAgain", 0) == 0) return; Remember("StartAgain", 0); SetAutoStart(true); }   // it started with Windows before it was uninstalled
    static bool AutoStart() { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
    static void SetAutoStart(bool on) { using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey)) { if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"" + (Setting("StartHidden", 1) == 1 ? " --tray" : "")); else k.DeleteValue(RunName, false); } }
}

static class App
{
    static void Later(int ms, Action a) { System.Windows.Forms.Timer w = new System.Windows.Forms.Timer { Interval = ms }; w.Tick += delegate { w.Stop(); a(); }; w.Start(); }
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--service") return Svcs.Change(args[1], args[2]);
        if (args.Length == 2 && args[0] == "--unlock") return UnlockPart.Set(args[1] == "on");
        if (args.Length == 4 && args[0] == "--startup") return Boots.Set(true, args[1], args[3], args[2] == "on");
        if (args.Length >= 2 && args[0] == "--wall") { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); return Walls.Open(args[1], args.Contains("--start")); }
        if (args.Length >= 5 && args[0] == "--steady") return Work.Run(args);
        if (args.Length == 2 && args[0] == "--after") { int rc = 0; Thread t = new Thread(delegate() { rc = Profiles.Guard(args[1]); }); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); return rc; }
        if (args.Length == 1 && args[0] == "--walls-rest") { Walls.Rest(); return 0; }
        if (args.Length == 1 && args[0] == "--walls-off") { Walls.DropAll(); return 0; }
        if (args.Length == 5 && args[0] == "--rtss") return Rtss.Elevated(args[1], args[2], args[3], args[4]);
        if (args.Length == 2 && args[0] == "--plan") return Pins.Save(args[1]);
        if (args.Length == 5 && args[0] == "--cores") return Pins.Elevated(args[1], args[2], args[3], args[4]);
        if (args.Length == 3 && args[0] == "--tool") return Toolbox.Run(args[1], args[2]);
        if (args.Length == 3 && args[0] == "--tweak" && args[1] == "hags") return args[2] == "default" ? Tweaks.Restore("hags", "-") : Tweaks.Set("hags", args[2] == "on");
        Run(args); return 0;
    }
    static void Run(string[] args)
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length == 2 && args[0] == "--specs") { File.WriteAllText(args[1], Specs.ToText(Specs.Collect()), Encoding.UTF8); return; }
        if (args.Length >= 2 && args[0] == "--shot")   // test mode: save a picture of the window and exit
        {
            foreach (string x in args) if (x.StartsWith("pipe:")) Hub.PipeName = x.Substring(5); Form1.TestMode = args.Contains("gametest") ? 2 : 1; Form1.TestGame = args.Contains("ingame"); Form1 f = new Form1(false); System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = args.Contains("gametest") ? 55000 : args.Contains("speed") ? 32000 : args.Contains("wei") ? 140000 : args.Contains("score") ? 48000 : args.Contains("capture") ? 34000 : args.Contains("states") ? 30000 : args.Contains("rulesave") ? 44000 : args.Contains("soak") ? 250000 : args.Contains("guard") ? 170000 : args.Contains("try") ? 75000 : 20000 };
            t.Tick += delegate { t.Stop(); if (args.Contains("core")) f.TestCore(args[1] + ".core.png"); f.Shoot(args[1]); f.Close(); };
            foreach (string x in args) if (x.StartsWith("low:")) f.TestLow(int.Parse(x.Substring(4))); if (args.Length > 2) f.Shown += delegate { if (args[2].StartsWith("live")) { f.SetView(6); f.SetLook(args[2][4] - '0', args.Length > 3 && args[3][0] == 'c' ? args[3][1] - '0' : 0); if (args.Contains("soak")) f.Soak(args[1] + ".soak.txt"); } else if (args[2] == "main") f.SetView(0); else if (args[2] == "specs") f.SetView(2); else if (args[2] == "storage") f.SetView(27); else if (args[2] == "sound") f.SetView(24); else if (args[2] == "display") { f.SetView(25); if (args.Contains("try")) Later(4000, delegate { f.TestMonitors(args[1]); }); } else if (args[2] == "mouse") { f.SetView(26); if (args.Contains("guard")) Later(4000, delegate { f.TestGuard(args[1]); }); if (args.Contains("try")) Later(4000, delegate { f.TestMouse(args[1]); }); } else if (args[2] == "gpu") f.SetView(3); else if (args[2] == "svcs") { f.SetView(11); Later(6000, f.TestPick); } else if (args[2] == "boots") { f.SetView(12); Later(6000, f.TestPick); } else if (args[2] == "tweaks") f.SetView(16); else if (args[2] == "checkup") f.SetView(21); else if (args[2] == "phoneapp") { f.SetView(23); Later(6000, f.TestPhoneApp); } else if (args[2] == "phone") { f.SetView(23); Later(4000, delegate { f.AskPhones("on"); }); Later(8000, delegate { f.AskPhones("pair"); }); } else if (args[2] == "firm") { f.SetView(22); Later(5000, f.TestFirm); } else if (args[2] == "profiles") { f.SetView(5); Later(6000, delegate { f.TestProfiles(args[1]); }); } else if (args[2] == "crashes") f.SetView(17); else if (args[2] == "drivers") f.SetView(19); else if (args[2] == "ups") { f.SetView(13); Later(3000, f.TestUps); } else if (args[2] == "trial") { f.SetView(5); Later(4000, delegate { f.TestTrials(args[1] + ".trial.png"); }); } else if (args[2] == "stale") f.SetView(20); else if (args[2] == "undo") { f.SetView(18); Later(5000, delegate { f.TestLeft(args[1] + ".left.png"); }); } else if (args[2] == "softs") f.SetView(13); else if (args[2] == "clean") f.SetView(14); else if (args[2] == "repair") { f.SetView(15); Later(3000, f.TestRepair); } else if (args[2] == "conns") { f.SetView(10); if (args.Length > 3) f.TestConns(int.Parse(args[3])); } else if (args[2] == "procs") { f.SetView(4); Later(5000, delegate { f.Choose("explorer.exe"); }); Later(12000, delegate { f.TestTasks(args[1]); f.TestMove(args[1]); f.TestWall(args[1]); f.TestLimits(args[1]); }); } else if (args[2] == "rulesave") { f.SetView(4); Later(4000, delegate { f.TestSave(args[1]); }); } else if (args[2] == "firm") { f.SetView(4); Later(5000, delegate { f.TestFirm(args[1]); }); } else if (args[2] == "states") { f.SetView(4); Later(5000, delegate { f.OpenRules(); }); Later(26000, delegate { f.TestStates(args[1]); }); } else if (args[2] == "rtss") { f.SetView(5); Later(3000, delegate { f.TestRtss(args[1], args[3]); }); } else if (args[2] == "games") f.SetView(5); else if (args[2] == "trends") { f.SetView(5); Later(4000, delegate { f.TestTrends(args[1]); }); } else if (args[2] == "card") { f.SetView(5); Later(4000, delegate { f.TestCard(args[1]); }); } else if (args[2] == "compact") { f.SetView(5); Later(5000, delegate { f.TestCompactOverlay(args[1]); }); } else if (args[2] == "update") { f.TestUpdate(); Later(16000, delegate { using (Form d = f.TestDialog()) using (Bitmap b = new Bitmap(d.Width, d.Height)) { d.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(args[1] + ".dialog.png"); } f.ShowOptions(); }); } else if (args[2] == "preview") { f.SetView(5); Later(3000, f.TestPreview); } else if (args[2] == "capture") f.CaptureTest(int.Parse(args[3])); else if (args[2] == "frames") f.SelfTest(args.Length > 3 ? int.Parse(args[3]) : 0); else if (args[2] == "options") Later(18000, delegate { f.ShowOptions(); }); else if (args[2] == "net") { f.SetView(7); if (args.Contains("libre")) f.UseSite(1); if (args.Contains("speed")) Later(3000, f.RunSpeed); } else if (args[2] == "health") f.SetView(8); else if (args[2] == "score") { f.SetView(9); if (args.Contains("wei")) Later(3000, f.RunWei); else Later(3000, f.RunScore); } else { f.SetView(1); f.SetMode(int.Parse(args[2])); } };
            if (args.Contains("small")) f.Shown += delegate { f.Size = f.MinimumSize; }; t.Start(); Application.Run(f); return;
        }
        bool first;
        using (Mutex m = new Mutex(true, @"Local\PCSensorHubWindow", out first))
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PCSensorHubShow"))
        {
            if (!first) { show.Set(); return; }
            Walls.Wake(); Form1.StartAgain(); Form1 f = new Form1(args.Contains("--tray"));
            new Thread(delegate() { while (true) { show.WaitOne(); try { f.BeginInvoke((Action)f.Reveal); } catch { return; } } }) { IsBackground = true }.Start();
            Application.Run(f);
            GC.KeepAlive(m);
        }
        if (Form1.RestartAfterExit)
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true }); } catch (Exception) { }
        }
    }
}
