// RevoScope - running programs, game detection, session reports and the in-game overlay.
// Game safety: programs are listed through Windows' system snapshot, so no handle to a game is ever opened,
// and the overlay is an ordinary click-through window. Nothing is injected or hooked.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

class Proc { public int Pid; public string Name; public double Cpu; public long Mem, Time; }   // Cpu: 1.0 = one full thread

static class Procs
{
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
    static Dictionary<int, long> before = new Dictionary<int, long>(); static long at; static int size = 1 << 20;

    public static List<Proc> Sample()
    {
        List<Proc> all = new List<Proc>(); IntPtr b = Marshal.AllocHGlobal(size);
        try
        {
            int need, rc;
            while ((rc = NtQuerySystemInformation(5, b, size, out need)) == unchecked((int)0xC0000004)) { Marshal.FreeHGlobal(b); size = need + 262144; b = Marshal.AllocHGlobal(size); }
            if (rc != 0) return all;
            long now = DateTime.UtcNow.Ticks; double span = now - at; Dictionary<int, long> next = new Dictionary<int, long>();
            for (IntPtr p = b; ; )
            {
                int id = (int)Marshal.ReadInt64(p, 80); long t = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48), old; int n = (ushort)Marshal.ReadInt16(p, 56) / 2;
                if (id != 0)
                {
                    Proc x = new Proc { Pid = id, Time = t, Mem = Marshal.ReadInt64(p, 8), Name = n > 0 ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, 64), n) : "System" };
                    if (before.TryGetValue(id, out old) && span > 0 && t >= old) x.Cpu = (t - old) / span;
                    next[id] = t; all.Add(x);
                }
                int step = Marshal.ReadInt32(p); if (step == 0) break; p += step;
            }
            before = next; at = now;
        }
        finally { Marshal.FreeHGlobal(b); }
        return all;
    }

    public static string PathOf(int pid)   // like \Device\HarddiskVolume3\SteamLibrary\..., read without opening the process
    {
        IntPtr s = Marshal.AllocHGlobal(1024), q = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.WriteInt64(q, 0, pid); Marshal.WriteInt64(q, 8, 0); Marshal.WriteInt16(q, 10, 1024); Marshal.WriteIntPtr(q, 16, s); int ret;
            return NtQuerySystemInformation(88, q, 24, out ret) == 0 ? Marshal.PtrToStringUni(s, (ushort)Marshal.ReadInt16(q, 8) / 2) : "";
        }
        finally { Marshal.FreeHGlobal(s); Marshal.FreeHGlobal(q); }
    }
}

static class GpuUse   // GPU use per program, the busiest engine, as Task Manager shows it
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string src, IntPtr data, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr data, out IntPtr c);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr c, uint fmt, ref int size, out int count, IntPtr buf);
    static IntPtr query, counter; static bool failed;

    public static Dictionary<int, double> Sample()
    {
        Dictionary<int, double> best = new Dictionary<int, double>(); if (failed) return best;
        if (query == IntPtr.Zero && (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0 || PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out counter) != 0)) { failed = true; return best; }
        if (PdhCollectQueryData(query) != 0) return best;
        int size = 0, n; PdhGetFormattedCounterArrayW(counter, 0x8200, ref size, out n, IntPtr.Zero); if (size == 0) return best;
        IntPtr b = Marshal.AllocHGlobal(size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, 0x8200, ref size, out n, b) != 0) return best;
            for (int i = 0; i < n; i++)
            {
                if ((uint)Marshal.ReadInt32(b, i * 24 + 8) > 1) continue;
                string s = Marshal.PtrToStringUni(Marshal.ReadIntPtr(b, i * 24)); int pid, u; if (!s.StartsWith("pid_") || (u = s.IndexOf('_', 4)) < 0 || !int.TryParse(s.Substring(4, u - 4), out pid)) continue;
                double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(b, i * 24 + 16)), o; best.TryGetValue(pid, out o); best[pid] = Math.Max(o, v);
            }
        }
        finally { Marshal.FreeHGlobal(b); }
        return best;
    }
}

class Game { public int Pid; public string Name, Exe = ""; public IntPtr Window; public DateTime Start = DateTime.Now; }

static class GameFinder
{
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Box r);
    struct Box { public int L, T, R, B; }

    static IntPtr Front()
    {
        if (Form1.TestMode != 2) return GetForegroundWindow();
        System.Diagnostics.Process t = System.Diagnostics.Process.GetProcessesByName("TestGame").FirstOrDefault(); return t == null ? IntPtr.Zero : t.MainWindowHandle;
    }
    public static IntPtr WindowOf(int pid) { IntPtr w = Front(); int p; return w != IntPtr.Zero && GetWindowThreadProcessId(w, out p) != 0 && p == pid ? w : IntPtr.Zero; }   // zero when the game is not in front

    public static Game Foreground()
    {
        IntPtr w = Front(); int pid; if (w == IntPtr.Zero || GetWindowThreadProcessId(w, out pid) == 0) return null;
        Box b; if (!GetClientRect(w, out b) || b.R < 800 || b.B < 600) return null;
        string path = Procs.PathOf(pid), low = path.ToLowerInvariant();
        foreach (string h in Pins.Homes)
        {
            int i = low.IndexOf(h, StringComparison.Ordinal); if (i < 0) continue;
            string rest = path.Substring(i + h.Length); if (Pins.IsTool(rest)) return null; int e = rest.IndexOf('\\'); return new Game { Pid = pid, Exe = Path.GetFileName(path), Window = w, Name = e > 0 ? rest.Substring(0, e) : Path.GetFileNameWithoutExtension(rest) };
        }
        return null;
    }
}

class FrameStats
{
    public bool Blocked;   // Radeon Software's full trace session keeps the frame events away
    public int Pid; public double? Fps, Ms, Low, Input, Lag, Cpu, Gpu, SFps, SLow, SInput, SLag; public string Mode = "", SMode = ""; public long SFrames, SStutters; public List<IDictionary<string, object>> Longs = new List<IDictionary<string, object>>(); public double GapMs; public string Trace = ""; public long RecFirst; public byte[] Rec = new byte[0]; public double[] Graph = new double[0];   // shortest and longest frame of every 50 ms
    public string Limit { get { return !Ms.HasValue || !Gpu.HasValue ? "" : Gpu.Value > Ms.Value * 0.88 ? "GPU" : "CPU or cap"; } }
}

class Session
{
    class Agg { public double Max = double.MinValue, Sum; public int N; }
    readonly Dictionary<string, Agg> data = new Dictionary<string, Agg>(); readonly List<string> order = new List<string>();
    public Game Game; public DateTime End; public FrameStats Last; public double? MemBefore, MemAfter; public bool Overlay; public List<string> Places = new List<string>();
    public readonly Recording Rec = new Recording(); public static string Folder = Path.Combine(Home(), "Sessions");

    // Documents\RevoScope. Before 1.15 it was called PC Sensor Hub, and moves over the first time.
    static string Home()
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), now = Path.Combine(docs, "RevoScope"), old = Path.Combine(docs, "PC Sensor Hub");
        if (!Directory.Exists(now) && Directory.Exists(old)) try { Directory.Move(old, now); } catch { return old; }   // in use right now: try again next time
        return now;
    }

    public void Add(string name, string type, double? v)
    {
        if (!v.HasValue) return; string k = name + "|" + type; Agg a;
        if (!data.TryGetValue(k, out a)) { data[k] = a = new Agg(); order.Add(k); }
        a.Max = Math.Max(a.Max, v.Value); a.Sum += v.Value; a.N++;
    }
    public string Peak(string name) { string k = order.FirstOrDefault(x => x.StartsWith(name + "|")); return k == null ? "" : Hub.Format(k.Split('|')[1], data[k].Max); }
    static string Ms(double? v) { return v.HasValue ? v.Value.ToString("0.0") + " ms" : "not measured"; }

    public int Clocks; public double TopClock, CpuUse; public int Looks, HeldLooks; public string HeldSay = "";   // how often the FPS was looked at, and how often RTSS was holding it
    public string Held { get { double part = Looks == 0 ? 0 : HeldLooks / (double)Looks; return part < 0.1 ? null : Rtss.Mark + " for " + (part * 100).ToString("0") + "% of the session (" + HeldSay + "). Response time can't be measured correctly then, so it's left out."; } }   // a moment in a menu doesn't spoil the average
    public string Text()
    {
        TimeSpan t = End - Game.Start; StringBuilder b = new StringBuilder();
        b.AppendLine(Game.Name); b.AppendLine(Game.Start.ToString("d MMM yyyy, h:mm tt") + " to " + End.ToString("h:mm tt") + " (" + (t.TotalHours >= 1 ? (int)t.TotalHours + " h " : "") + t.Minutes + " min)"); b.AppendLine();
        b.AppendLine("PERFORMANCE (whole session, includes menus and loading)");
        if (Last == null || Last.SFrames < 100) b.AppendLine("  No frame data was captured.");
        else
        {
            Row(b, "Average FPS", Last.SFps.HasValue ? Last.SFps.Value.ToString("0") : "-", ""); Row(b, "1% low FPS", Last.SLow.HasValue ? Last.SLow.Value.ToString("0") : "-", ""); Row(b, "Stutters", Last.SStutters.ToString(), "");
            Row(b, "Input to screen", Ms(Held != null ? null : Last.SInput), ""); Row(b, "Frame start to screen", Ms(Held != null ? null : Last.SLag), ""); Row(b, "Display path", Last.SMode, "");
        }
        b.AppendLine(); Row(b, "HARDWARE", "Average", "Highest", "");
        foreach (string k in order) { string[] n = k.Split('|'); Row(b, n[0], Hub.Format(n[1], data[k].Sum / data[k].N), Hub.Format(n[1], data[k].Max)); }
        if (order.Count > 0)
        {
            Func<string, double> maxOf = k => data.ContainsKey(k) ? data[k].Max : double.NaN;
            double mins = Math.Max(0.1, (End - Game.Start).TotalMinutes);
            List<string> diag = Recording.Diagnose(maxOf("CPU temp|Temperature"), maxOf("GPU temp|Temperature"), maxOf("GPU hot spot|Temperature"), maxOf("GPU memory temp|Temperature"), maxOf("VRAM used|SmallData"), Rec.Video, maxOf("RAM used|Load"), Last == null ? 0 : Last.SStutters / mins, Last == null ? "" : Last.SMode, Overlay);
            b.AppendLine(); b.AppendLine("DIAGNOSIS");
            if (diag.Count == 0) b.AppendLine("  No thermal throttling or memory pressure warnings detected.");
            else foreach (string x in diag) b.AppendLine("  - " + x);
        }
        string why = Hitch.Report(Rec, Last == null ? -1 : Last.SStutters); if (why.Length > 0) { b.AppendLine(); b.Append(why); }
        if (Places.Count > 0) { b.AppendLine(); b.AppendLine("WHERE THE GAME RAN"); foreach (string x in Places) b.AppendLine(x); }
        List<string> notes = new List<string>(); if (Held != null) notes.Add(Held);; string slow = Clocks == 0 ? null : Recording.BoostNote(TopClock, CpuUse / Clocks, Clocks); if (slow != null) notes.Add(slow);
        if (MemBefore.HasValue && MemAfter.HasValue && MemAfter > MemBefore + 40 && MemAfter > 1000)
            notes.Add("GPU memory speed didn't go back down: " + MemBefore.Value.ToString("0") + " MHz before the game, " + MemAfter.Value.ToString("0") + " MHz after. A game's memory overclock may still be applied.");
        string path = Last != null && Last.SFrames > 100 ? Recording.PathNote(Last.SMode, Overlay) : null; if (path != null) notes.Add(path);
        if (notes.Count > 0) { b.AppendLine(); b.AppendLine("NOTES"); foreach (string n in notes) b.AppendLine("  " + n); }
        return b.ToString();
    }
    static void Row(StringBuilder b, string a, string c, string d, string pad = "  ") { b.AppendLine((pad + a).PadRight(28) + c.PadRight(16) + d); }

    public string FileName { get { return Game.Start.ToString("yyyy-MM-dd HHmm") + " " + string.Concat(Game.Name.Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-')); } }
    public string Save()
    {
        Directory.CreateDirectory(Folder); string n = FileName + ".txt"; if (Rec.Count > 100) { Rec.Name = Game.Name; Rec.SaveFrames(Path.Combine(Folder, FileName + ".frames")); }
        string f = Path.Combine(Folder, n); File.WriteAllText(f, Text(), Encoding.UTF8); return f;
    }
}

class Overlay : Form
{
    public class Line { public string Name, Value; public int Heat; }
    List<Line> lines = new List<Line>(); bool graph, compact; double zoom = 1; bool guide; Font name = new Font("Segoe UI", 9f), value = new Font("Segoe UI Semibold", 11f);
    int P(int n) { return (int)Math.Round(Skin.S(n) * zoom); }
    public bool Compact { get { return compact; } set { if (compact == value) return; compact = value; Size = Want(); Invalidate(); } }
    Size Want() { return compact ? WantCompact() : new Size(P(236), P(12) + lines.Count * P(22) + (graph ? P(66) : 0) + (guide ? P(20) : 0)); }
    Size WantCompact()
    {
        TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        int w = P(16);
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) w += P(17);
            if (!string.IsNullOrEmpty(lines[i].Name)) w += TextRenderer.MeasureText(lines[i].Name, name, Size.Empty, f).Width + P(5);
            if (!string.IsNullOrEmpty(lines[i].Value)) w += TextRenderer.MeasureText(lines[i].Value, value, Size.Empty, f).Width;
        }
        if (graph) w += P(116);
        int maxW = Math.Max(P(400), Screen.PrimaryScreen.Bounds.Width - Skin.S(28));
        return new Size(Math.Max(P(180), Math.Min(maxW, w)), P(30) + (guide ? P(18) : 0));
    }

    // The whole overlay scales together: text, spacing and graph.
    public int Zoom
    {
        get { return (int)Math.Round(zoom * 100); }
        set { double z = Math.Max(60, Math.Min(300, value)) / 100.0; if (z == zoom) return; zoom = z; name.Dispose(); NewFonts(); Size = Want(); Invalidate(); }
    }
    void NewFonts() { value.Dispose(); name = new Font("Segoe UI", (float)(9 * zoom)); value = new Font("Segoe UI Semibold", (float)(11 * zoom)); }
    public bool Guide { set { if (guide == value) return; guide = value; Size = Want(); Invalidate(); } }   // outline and hint while it is being set up
[DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint f);
    public Overlay() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; BackColor = Color.FromArgb(12, 14, 18); Opacity = 0.82; DoubleBuffered = true; Text = "RevoScope overlay"; scroll.Tick += delegate { if (Visible && shots.Count > 0) Invalidate(area); }; Disposed += delegate { scroll.Dispose(); }; }
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    bool movable, moved; Point grab; Rectangle was; int wasZoom, side; public bool Dragging; public event Action<Point> Dropped; public event Action Resized;

    // which edges the mouse is on: 1 left, 2 right, 4 top, 8 bottom
    int Side(Point p) { int m = Skin.S(9); return (p.X < m ? 1 : p.X >= Width - m ? 2 : 0) | (p.Y < m ? 4 : p.Y >= Height - m ? 8 : 0); }
    static Cursor CursorFor(int s) { return s == 0 ? Cursors.SizeAll : s < 4 ? Cursors.SizeWE : s == 4 || s == 8 ? Cursors.SizeNS : s == 5 || s == 10 ? Cursors.SizeNWSE : Cursors.SizeNESW; }
// Over a game the overlay ignores the mouse. On another screen, or during a preview, it can be dragged. It never takes focus.
    public bool Movable
    {
        set
        {
            if (movable == value) return; movable = value; Cursor = value ? Cursors.SizeAll : Cursors.Default; if (!value) Dragging = false;
            int s = GetWindowLong(Handle, -20); SetWindowLong(Handle, -20, value ? s & ~0x20 : s | 0x20);
        }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (!movable || e.Button != MouseButtons.Left) return;
        if (e.Clicks == 2) { Dragging = false; Zoom = 100; if (Resized != null) Resized(); return; }
        Dragging = true; moved = false; grab = PointToScreen(e.Location); was = Bounds; wasZoom = Zoom; side = Side(e.Location); Capture = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!movable) return; if (!Dragging) { Cursor = CursorFor(Side(e.Location)); return; }
        Point c = PointToScreen(e.Location); int dx = c.X - grab.X, dy = c.Y - grab.Y; if (!moved && Math.Abs(dx) + Math.Abs(dy) < 3) return; moved = true;
        if (side == 0) { Location = new Point(was.X + dx, was.Y + dy); return; }
        int h = side & 3, v = side & 12; double grow = (h == 1 ? -dx : h == 2 ? dx : 0) + (v == 4 ? -dy : v == 8 ? dy : 0), full = (h != 0 ? was.Width : 0) + (v != 0 ? was.Height : 0);
        Zoom = (int)Math.Round(wasZoom * (1 + grow / full)); Location = new Point(h == 1 ? was.Right - Width : was.X, v == 4 ? was.Bottom - Height : was.Y);   // the opposite edge stays put
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!Dragging) return; Dragging = false; if (!moved) return;
        if (side == 0) { if (Dropped != null) Dropped(Location); } else if (Resized != null) Resized();
    }
protected override void WndProc(ref Message m) { if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } base.WndProc(ref m); }   // clicking it doesn't switch away from the game

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 8; return c; } }   // layered, click-through, tool window, never takes focus, on top

    public void Set(List<Line> l, bool g) { lines = l; graph = g; Size s = Want(); if (Size != s) Size = s; Invalidate(); if (scroll.Enabled != g) scroll.Enabled = g; }

    // ---- the frame time graph. New frames arrive once or twice a second, so it runs that much behind and glides on in between
    struct Shot { public double T; public float Ms; }   // one frame
    const double SpanMs = 5000; readonly List<Shot> shots = new List<Shot>(); readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(); readonly Timer scroll = new Timer { Interval = 15 }; Rectangle area; PointF[] line = new PointF[0];
    long nextId = -1; int pid; double lastT, behind, shown, scale = 10, painted; double Ms { get { return clock.Elapsed.TotalMilliseconds; } }

    public void Feed(FrameStats f)
    {
        if (f == null || f.Rec.Length < 14) return; int n = f.Rec.Length / 14; double now = Ms, t0 = BitConverter.ToUInt32(f.Rec, (n - 1) * 14) / 10.0; if (f.Pid != pid || f.RecFirst + n < nextId || t0 < lastT - 1) { shots.Clear(); nextId = -1; pid = f.Pid; behind = shown = 0; lastT = 0; }
        bool fresh = shots.Count == 0; double stale = now - lastT, before = lastT;
        for (int i = 0; i < n; i++)
        {
            if (f.RecFirst + i < nextId) continue; double t = BitConverter.ToUInt32(f.Rec, i * 14) / 10.0, ms = BitConverter.ToUInt16(f.Rec, i * 14 + 4) / 100.0; if (ms <= 0 || t < lastT) continue; shots.Add(new Shot { T = t, Ms = (float)ms }); lastT = t;
        }
        nextId = f.RecFirst + n; int old = 0; while (old < shots.Count && shots[old].T < lastT - SpanMs - 4000) old++; shots.RemoveRange(0, old); if (lastT <= before) return;
        // how old the newest frame had become just before this delivery: that far behind, the line never reaches its end
        if (fresh) { behind = now - lastT + 1100; shown = behind; } else { double want = Math.Min(stale + 80, now - lastT + 3000); behind = want > behind ? want : behind + (want - behind) * 0.1; }
    }
    double Edge()   // the moment at the right end of the graph
    {
        double now = Ms, gone = Math.Min(200, now - painted); painted = now; double pull = (behind - shown) * Math.Min(1, gone / 700); double most = Math.Abs(behind - shown) > 4000 ? 1e9 : gone * 0.25; shown += Math.Max(-most, Math.Min(most, pull)); return now - shown;   // never more than a quarter faster or slower, so a correction isn't seen
    }
public void Place(IntPtr game, int where, Point custom)   // 1 top left, 2 top right, 3 bottom left, 4 bottom right, 5 other screen, 6 custom
    {
        if (Dragging) return;
        if (where == 6)
        {
            if (Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(new Rectangle(custom, Size)))) { SetWindowPos(Handle, (IntPtr)(-1), custom.X, custom.Y, 0, 0, 0x11); return; }
            where = 2;   // that screen is gone
        }
        Screen on = game == IntPtr.Zero ? Screen.PrimaryScreen : Screen.FromHandle(game);
        if (where == 5) { on = Screen.AllScreens.FirstOrDefault(s => !s.Equals(on)) ?? on; where = 1; }
        Rectangle b = on.Bounds; int m = Skin.S(14);
        SetWindowPos(Handle, (IntPtr)(-1), where % 2 == 1 ? b.Left + m : b.Right - m - Width, where < 3 ? b.Top + m : b.Bottom - m - Height, 0, 0, 0x11);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        if (compact)
        {
            if (graph && !area.IsEmpty && area.Contains(e.ClipRectangle)) { Frames(e.Graphics, area); return; }
            int band = P(30), x = P(10), limit = Width - P(10) - (graph ? P(114) : 0);
            using (Pen edge = new Pen(Color.FromArgb(42, 48, 60))) e.Graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
            using (Pen div = new Pen(Color.FromArgb(52, 58, 72)))
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    Line l = lines[i];
                    Size ns = string.IsNullOrEmpty(l.Name) ? Size.Empty : TextRenderer.MeasureText(e.Graphics, l.Name, name, Size.Empty, f | TextFormatFlags.SingleLine);
                    Size vs = string.IsNullOrEmpty(l.Value) ? Size.Empty : TextRenderer.MeasureText(e.Graphics, l.Value, value, Size.Empty, f | TextFormatFlags.SingleLine);
                    int need = (i > 0 ? P(17) : 0) + (ns.Width > 0 ? ns.Width + P(5) : 0) + vs.Width;
                    if (x + need > limit && i > 0) break;
                    if (i > 0) { int dx = x + P(8); e.Graphics.DrawLine(div, dx, P(7), dx, band - P(7)); x += P(17); }
                    if (ns.Width > 0) { TextRenderer.DrawText(e.Graphics, l.Name, name, new Rectangle(x, 0, ns.Width + 2, band), Color.FromArgb(178, 186, 200), f | TextFormatFlags.SingleLine); x += ns.Width + P(5); }
                    if (vs.Width > 0) { TextRenderer.DrawText(e.Graphics, l.Value, value, new Rectangle(x, 0, vs.Width + 2, band), Skin.ForHeat(l.Heat), f | TextFormatFlags.SingleLine); x += vs.Width; }
                }
            }
            if (graph) { area = new Rectangle(Width - P(112), P(4), P(104), band - P(8)); Frames(e.Graphics, area); }
            if (!guide) return;
            using (Font small = new Font("Segoe UI", (float)(7.5 * zoom))) TextRenderer.DrawText(e.Graphics, Dragging && side != 0 ? "Size " + Zoom + "%" : "Drag to move, pull an edge to resize", small, new Rectangle(0, band, Width, P(18)), Skin.Accent, f | TextFormatFlags.HorizontalCenter);
            int c2 = Skin.S(6); using (Pen p2 = new Pen(Skin.Accent)) e.Graphics.DrawRectangle(p2, 0, 0, Width - 1, Height - 1);
            using (SolidBrush b2 = new SolidBrush(Skin.Accent)) foreach (Point q in new[] { new Point(0, 0), new Point(Width - c2, 0), new Point(0, Height - c2), new Point(Width - c2, Height - c2) }) e.Graphics.FillRectangle(b2, q.X, q.Y, c2, c2);
            return;
        }
        int y = P(6), h = P(22);
        if (graph && !area.IsEmpty && area.Contains(e.ClipRectangle) && area.Y == y + lines.Count * h + P(2)) { Frames(e.Graphics, new Rectangle(P(10), area.Y + P(2), Width - P(20), P(56))); return; }   // only the graph moved
        foreach (Line l in lines)
        {
            TextRenderer.DrawText(e.Graphics, l.Name, name, new Rectangle(P(10), y, Width / 2, h), Color.FromArgb(178, 186, 200), f);
            TextRenderer.DrawText(e.Graphics, l.Value, value, new Rectangle(P(80), y, Width - P(90), h), Skin.ForHeat(l.Heat), f | TextFormatFlags.Right); y += h;
        }
        if (graph) { area = new Rectangle(P(4), y + P(2), Width - P(8), P(60)); Frames(e.Graphics, new Rectangle(P(10), y + P(4), Width - P(20), P(56))); y += P(66); }
        if (!guide) return;
        using (Font small = new Font("Segoe UI", (float)(7.5 * zoom))) TextRenderer.DrawText(e.Graphics, Dragging && side != 0 ? "Size " + Zoom + "%" : "Drag to move, pull an edge to resize", small, new Rectangle(0, y, Width, P(20)), Skin.Accent, f | TextFormatFlags.HorizontalCenter);
        int c = Skin.S(7); using (Pen p = new Pen(Skin.Accent)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        using (SolidBrush b = new SolidBrush(Skin.Accent)) foreach (Point q in new[] { new Point(0, 0), new Point(Width - c, 0), new Point(0, Height - c), new Point(Width - c, Height - c) }) e.Graphics.FillRectangle(b, q.X, q.Y, c, c);
    }
    void Frames(Graphics g, Rectangle r)
    {
        TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix; Color dim = Color.FromArgb(178, 186, 200);
        using (Pen p = new Pen(Color.FromArgb(58, 64, 76))) { g.DrawLine(p, r.Left, r.Top, r.Right, r.Top); g.DrawLine(p, r.Left, r.Bottom, r.Right, r.Bottom); }
        using (Font small = new Font("Segoe UI", (float)(7.5 * zoom)))
        {
            if (shots.Count < 2) { TextRenderer.DrawText(g, r.Width < P(150) ? "Frame graph" : "Frame times show here in a game", small, new Rectangle(r.X, r.Y, r.Width, r.Height), dim, f | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
            double gone = Math.Min(200, Ms - painted), edge = Edge(), from = edge - SpanMs; int a = 0; while (a + 1 < shots.Count && shots[a + 1].T < from) a++; int b = a; while (b < shots.Count && shots[b].T <= edge) b++; if (b < shots.Count) b++; int n = b - a; if (n < 2) return;
            float[] all = new float[n]; for (int i = 0; i < n; i++) all[i] = shots[a + i].Ms; Array.Sort(all); double mid = all[n / 2], most = all[n - 1];
            double hi = Math.Max(mid * 2, Math.Min(most * 1.1, mid * 5)); hi = hi <= 10 ? 10 : hi <= 20 ? 20 : hi <= 34 ? 34 : hi <= 50 ? 50 : hi <= 100 ? 100 : Math.Ceiling(hi / 100) * 100; scale = Math.Abs(hi - scale) < 0.2 ? hi : scale + (hi - scale) * Math.Min(1, gone / 250);   // the scale glides too
            Func<double, float> Y = v => (float)(r.Bottom - Math.Min(1, v / scale) * r.Height), X = at => (float)(r.Left + (at - from) / SpanMs * r.Width); System.Drawing.Drawing2D.GraphicsState was = g.Save(); g.SetClip(r, System.Drawing.Drawing2D.CombineMode.Intersect); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            float thin = (float)Math.Max(1, Skin.S(100) / 100.0 * zoom); if (line.Length != n) line = new PointF[n]; for (int i = 0; i < n; i++) line[i] = new PointF(X(shots[a + i].T), Y(shots[a + i].Ms));
            using (Pen main = new Pen(Color.FromArgb(111, 221, 225), thin) { LineJoin = System.Drawing.Drawing2D.LineJoin.Bevel }) g.DrawLines(main, line);   // every single frame, nothing averaged
            using (Pen hot = new Pen(Skin.Hot, thin * 1.6f)) for (int i = 0; i < n; i++) if (shots[a + i].Ms > 20 && shots[a + i].Ms > mid * 2.2) g.DrawLine(hot, line[i].X, r.Bottom - (float)(Math.Min(1, mid / scale) * r.Height), line[i].X, line[i].Y);
            g.Restore(was); TextRenderer.DrawText(g, hi.ToString("0") + " ms", small, new Point(r.Left, r.Top + 1), dim, f); TextRenderer.DrawText(g, "last 5 s", small, new Rectangle(r.X, r.Top + 1, r.Width, P(14)), dim, f | TextFormatFlags.Right);
        }
    }
}