// PC Sensor Hub - GPU, Processes and Games pages, the in-game overlay, session reports and alerts.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

partial class Form1
{
    public static int TestMode;   // 0 normal, 1 pictures only, 2 try out game detection
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public int Size; public uint Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);

    readonly Grid procGrid = new Grid(); readonly GpuView gpuView = new GpuView(); ElementHost gpuHost; readonly Panel gamesPanel = new Panel(); readonly ListBox list = new ListBox(); readonly TextBox report = new TextBox();
    readonly Pick overlayBox = new Pick(); readonly CheckBox alerts = new CheckBox(); readonly Button preview = new Button(), folder = new Button();
    Overlay overlay; int overlayPos; Point overlayAt; bool overlayOff; DateTime previewUntil = DateTime.MinValue;
    volatile Game game; volatile int wantPid; Session session, finished; int sortBy = 1; List<Proc> procs = new List<Proc>(); Dictionary<int, double> gpuUse = new Dictionary<int, double>();
    readonly Queue<KeyValuePair<DateTime, double>> memClock = new Queue<KeyValuePair<DateTime, double>>();
    readonly Dictionary<string, DateTime> since = new Dictionary<string, DateTime>(), told = new Dictionary<string, DateTime>(); readonly HashSet<string> spun = new HashSet<string>();
    static readonly string[] OverlayText = { "Overlay off", "Overlay top left", "Overlay top right", "Overlay bottom left", "Overlay bottom right", "Overlay on other screen", "Overlay where I put it" };

    readonly LiveData live = new LiveData(); readonly LiveView[] styles = { new ChipView(), new ClusterView(), new HorizonView() }; ElementHost liveHost; readonly Pick styleBox = new Pick();

    public void SetStyle(int n)
    {
        Color[] old = Skin.All; Skin.Use(n); Color[] now = Skin.All; Dictionary<int, Color> map = new Dictionary<int, Color>(); for (int i = 0; i < old.Length; i++) map[old[i].ToArgb()] = now[i];
        SuspendLayout(); Recolor(this, map); ResumeLayout(); graphs[0].Tint = Skin.Accent; liveHost.Child = styles[n]; styleBox.Repaint(); rateBox.Repaint(); spanBox.Repaint(); overlayBox.Repaint(); if (styleBox.SelectedIndex != n) styleBox.SelectedIndex = n;
        foreach (Plots p in new Plots[] { graphs[0], graphs[1], gpuView, cpuView }) if (p != null) p.Update(); Invalidate(true);
    }
    static Color To(Color c, Dictionary<int, Color> m) { Color n; return m.TryGetValue(c.ToArgb(), out n) ? n : c; }
    static void Recolor(DataGridViewCellStyle s, Dictionary<int, Color> m) { s.BackColor = To(s.BackColor, m); s.ForeColor = To(s.ForeColor, m); s.SelectionBackColor = To(s.SelectionBackColor, m); s.SelectionForeColor = To(s.SelectionForeColor, m); }
    static void Recolor(Control c, Dictionary<int, Color> m)
    {
        c.BackColor = To(c.BackColor, m); c.ForeColor = To(c.ForeColor, m); Button b = c as Button; if (b != null) b.FlatAppearance.BorderColor = To(b.FlatAppearance.BorderColor, m);
        DataGridView g = c as DataGridView;
        if (g != null)
        {
            g.BackgroundColor = To(g.BackgroundColor, m); g.GridColor = To(g.GridColor, m); Recolor(g.DefaultCellStyle, m); Recolor(g.ColumnHeadersDefaultCellStyle, m); foreach (DataGridViewColumn k in g.Columns) if (k.HeaderCell.HasStyle) Recolor(k.HeaderCell.Style, m);
            if (!g.VirtualMode) foreach (DataGridViewRow r in g.Rows) { if (r.HasDefaultCellStyle) Recolor(r.DefaultCellStyle, m); foreach (DataGridViewCell x in r.Cells) if (x.HasStyle) Recolor(x.Style, m); }
        }
        foreach (Control k in c.Controls) Recolor(k, m);
    }

    void BuildPages()
    {
        live.Data = hist; foreach (LiveView v in styles) v.D = live; liveHost = new ElementHost { Dock = DockStyle.Fill, Visible = false, BackColor = Skin.Back, AccessibleName = "Live overview", Child = styles[Skin.Style] };
        Drop(styleBox, "Live page style", new[] { "Style: Inside the chip", "Style: Instrument cluster", "Style: Event horizon" }, Skin.S(210)); styleBox.SelectedIndex = Skin.Style; styleBox.SelectedIndexChanged += delegate { if (styleBox.SelectedIndex != Skin.Style) SetStyle(styleBox.SelectedIndex); if (TestMode == 0) Remember("Style", Skin.Style); };
        gpuView.Data = hist; gpuHost = new ElementHost { Dock = DockStyle.Fill, Visible = false, BackColor = Skin.Back, AccessibleName = "GPU graphs", Child = gpuView };
        Table(procGrid, "Running programs"); string[] cols = { "Program", "CPU", "Threads busy", "GPU", "Memory" };
        for (int i = 0; i < 5; i++)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn { HeaderText = cols[i], SortMode = DataGridViewColumnSortMode.Programmatic, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = i == 0 ? 40 : 15 };
            if (i > 0) c.DefaultCellStyle.Alignment = c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight; procGrid.Columns.Add(c);
        }
        procGrid.ColumnHeaderMouseClick += delegate(object o, DataGridViewCellMouseEventArgs e) { sortBy = e.ColumnIndex; ShowProcs(); };

        list.Dock = DockStyle.Left; list.Width = Skin.S(250); list.BackColor = Skin.Panel; list.ForeColor = Skin.Text; list.BorderStyle = BorderStyle.None; list.IntegralHeight = false; list.AccessibleName = "Game sessions";
        report.Dock = DockStyle.Fill; report.Multiline = report.ReadOnly = true; report.ScrollBars = ScrollBars.Vertical; report.BackColor = Skin.Back; report.ForeColor = Skin.Text; report.BorderStyle = BorderStyle.None; report.Font = new Font("Consolas", 10f); report.AccessibleName = "Session report";
        DarkBars(list); DarkBars(report);
        Panel pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Skin.S(16), Skin.S(6), 0, 0) }; pad.Controls.Add(report);
        gamesPanel.Dock = DockStyle.Fill; gamesPanel.Visible = false; gamesPanel.Padding = new Padding(Skin.S(9), Skin.S(4), 0, 0); gamesPanel.Controls.Add(pad); gamesPanel.Controls.Add(list);
        list.SelectedIndexChanged += delegate { if (list.SelectedItem != null) try { report.Text = File.ReadAllText(Path.Combine(Session.Folder, list.SelectedItem + ".txt")); report.Select(0, 0); } catch (IOException) { } };

        Drop(overlayBox, "In-game overlay", OverlayText, Skin.S(190)); overlayPos = Math.Max(0, Math.Min(6, Setting("Overlay", 0))); overlayBox.SelectedIndex = overlayPos; overlayAt = new Point(Setting("OverlayX", 40), Setting("OverlayY", 40));
        overlayBox.SelectedIndexChanged += delegate { overlayPos = overlayBox.SelectedIndex; overlayOff = false; Remember("Overlay", overlayPos); if (overlayPos > 0) previewUntil = DateTime.Now.AddSeconds(10); OverlayTick(); };
        preview.Text = "Preview and move"; preview.AutoSize = true; Flat(preview); preview.Click += delegate { previewUntil = DateTime.Now.AddSeconds(20); OverlayTick(); };
        folder.Text = "Open folder"; folder.AutoSize = true; Flat(folder); folder.Click += delegate { try { Directory.CreateDirectory(Session.Folder); Process.Start(Session.Folder); } catch { } };
        alerts.Text = "Alerts"; alerts.AutoSize = true; alerts.Checked = Setting("Alerts", 1) == 1; alerts.Margin = new Padding(Skin.S(8), Skin.S(6), 0, 0); alerts.CheckedChanged += delegate { Remember("Alerts", alerts.Checked ? 1 : 0); };
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);
    static void DarkBars(Control c) { c.HandleCreated += delegate { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); }; }

    void Table(Grid g, string name)
    {
        g.Dock = DockStyle.Fill; g.Visible = false; g.ReadOnly = true; g.AllowUserToAddRows = g.AllowUserToDeleteRows = g.AllowUserToResizeRows = false; g.RowHeadersVisible = false; g.MultiSelect = false;
        g.SelectionMode = DataGridViewSelectionMode.FullRowSelect; g.BorderStyle = BorderStyle.None; g.BackgroundColor = Skin.Back; g.GridColor = Skin.Line; g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal; g.EnableHeadersVisualStyles = false;
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None; g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing; g.ColumnHeadersHeight = Skin.S(28);
        g.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Skin.Back, ForeColor = Skin.Muted, SelectionBackColor = Skin.Back, SelectionForeColor = Skin.Muted };
        g.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Skin.Back, ForeColor = Skin.Text, SelectionBackColor = Skin.Pick, SelectionForeColor = Skin.Text }; g.RowTemplate.Height = Skin.S(25); g.AccessibleName = name;
    }

    void PagesView(int v)
    {
        head.Visible = v != 6; liveHost.Visible = v == 6 && snap != null; styleBox.Visible = v == 6; gpuHost.Visible = v == 3; procGrid.Visible = v == 4; gamesPanel.Visible = v == 5; spanBox.Visible = v == 0 || v == 3 || v == 6;
        overlayBox.Visible = preview.Visible = alerts.Visible = folder.Visible = v == 5; bar.Visible = v != 4;
        if (v == 4) ShowProcs(); if (v == 5) ShowSessions(null);
    }

    // ---- processes
    void ShowProcs()
    {
        int threads = Environment.ProcessorCount;
        var all = procs.GroupBy(p => p.Name).Select(g => new { Name = g.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g.Key.Substring(0, g.Key.Length - 4) : g.Key, N = g.Count(), Cpu = g.Sum(p => p.Cpu), Gpu = g.Sum(p => gpuUse.ContainsKey(p.Pid) ? gpuUse[p.Pid] : 0), Mem = g.Sum(p => p.Mem) });
        var top = (sortBy == 0 ? all.OrderBy(p => p.Name) : sortBy == 3 ? all.OrderByDescending(p => p.Gpu).ThenByDescending(p => p.Cpu) : sortBy == 4 ? all.OrderByDescending(p => p.Mem) : all.OrderByDescending(p => p.Cpu).ThenByDescending(p => p.Mem)).Take(80).ToList();
        if (procGrid.RowCount != top.Count) procGrid.RowCount = top.Count;
        for (int i = 0; i < top.Count; i++)
        {
            var p = top[i]; DataGridViewCellCollection c = procGrid.Rows[i].Cells;
            c[0].Value = p.Name + (p.N > 1 ? " (" + p.N + ")" : ""); c[1].Value = (p.Cpu / threads * 100).ToString("0.0") + " %"; c[2].Value = p.Cpu.ToString("0.0"); c[3].Value = p.Gpu.ToString("0.0") + " %"; c[4].Value = (p.Mem / 1048576.0).ToString("#,0") + " MB";
            c[2].Style.ForeColor = p.Cpu >= 0.9 ? Skin.Warm : Skin.Text;
        }
        for (int i = 0; i < 5; i++) procGrid.Columns[i].HeaderCell.Style.ForeColor = i == sortBy ? Skin.Accent : Skin.Muted;
    }

    void Watch()
    {
        while (!closing)
        {
            List<Proc> p = null; Dictionary<int, double> g = null; Game found = null, now = game; bool gone = false;
            try
            {
                p = Procs.Sample(); if (showing && view == 4) g = GpuUse.Sample();
                if (TestMode != 1) { if (now == null) found = GameFinder.Foreground(); else gone = p.Count > 0 && !p.Any(x => x.Pid == now.Pid); }
            }
            catch { }
            if (closing) return;
            if (p != null) try { BeginInvoke((Action)delegate { OnWatch(p, g, found, gone); }); } catch { return; }
            Thread.Sleep(2000);
        }
    }

    void OnWatch(List<Proc> p, Dictionary<int, double> g, Game found, bool gone)
    {
        procs = p; if (g != null) gpuUse = g; if (view == 4 && showing) ShowProcs();
        if (gone && game != null) EndGame();
        if (found != null && game == null)
        {
            game = found; wantPid = found.Pid; DateTime cut = DateTime.Now.AddSeconds(-20); List<double> old = memClock.Where(m => m.Key < cut).Select(m => m.Value).ToList();
            session = new Session { Game = found, MemBefore = old.Count > 5 ? (double?)old.Max() : null }; memClock.Clear();
        }
        if (finished != null && (DateTime.Now - finished.End).TotalSeconds > (TestMode == 2 ? 6 : 25))
        {
            DateTime cut = finished.End.AddSeconds(10); List<double> now = memClock.Where(m => m.Key > cut).Select(m => m.Value).ToList(); if (now.Count > 2) finished.MemAfter = now.Max(); SaveSession();
        }
        Idle();
    }

    // ---- game sessions
    void EndGame() { SaveSession(); if (session != null) { session.End = DateTime.Now; finished = session; } session = null; game = null; wantPid = 0; OverlayTick(); }

    void SaveSession()
    {
        Session s = finished; finished = null; if (s == null || ((s.End - s.Game.Start).TotalMinutes < 2 && TestMode != 2)) return;
        try
        {
            string f = s.Save(), cpu = s.Peak("CPU temp"), gpu = s.Peak("GPU hot spot"); if (view == 5) ShowSessions(Path.GetFileNameWithoutExtension(f));
            if (!closing && TestMode == 0) tray.ShowBalloonTip(8000, s.Game.Name + " session saved", (s.Last != null && s.Last.SFps.HasValue ? "Average " + s.Last.SFps.Value.ToString("0") + " FPS. " : "") + "Highest temps: CPU " + cpu + ", GPU hot spot " + gpu + ".", ToolTipIcon.Info);
        }
        catch (Exception e) { report.Text = "The session couldn't be saved: " + e.Message; }
    }

    void ShowSessions(string pick)
    {
        string[] f = Directory.Exists(Session.Folder) ? Directory.GetFiles(Session.Folder, "*.txt").Select(Path.GetFileNameWithoutExtension).OrderByDescending(x => x).ToArray() : new string[0];
        string keep = pick ?? list.SelectedItem as string; list.BeginUpdate(); list.Items.Clear(); list.Items.AddRange(f); list.EndUpdate();
        if (f.Length == 0) { report.Text = "No sessions yet.\r\n\r\nPlay a game for at least 2 minutes with this app open or in the tray.\r\nA report appears here about 25 seconds after you quit.\r\n\r\nTurn the in-game overlay on with the menu above.\r\nCtrl+Shift+F10 hides or shows it while you play.\r\nTo move it, click Preview and move, then drag it anywhere."; return; }
        list.SelectedItem = keep != null && f.Contains(keep) ? keep : f[0];
    }

    // ---- every new set of readings
    void OnSnap(Snap s)
    {
        Hw cpu = s.Hardware.FirstOrDefault(h => h.Type == "Cpu"), gpu = s.Hardware.FirstOrDefault(h => h.Type.StartsWith("Gpu")), mem = s.Hardware.FirstOrDefault(h => h.Type == "Memory" && h.Name.Contains("Total"));
        Reading ct = Pick(cpu, "Temperature", "Tctl", "Package", "Core Max", "Core"), cp = Pick(cpu, "Power", "Package"), gt = Pick(gpu, "Temperature", "GPU Core", "GPU"), hs = Pick(gpu, "Temperature", "Hot Spot"), mt = Pick(gpu, "Temperature", "GPU Memory"),
            gp = Pick(gpu, "Power", "Package", "Board", "GPU"), gl = Pick(gpu, "Load", "GPU Core", "D3D 3D"), gc = Pick(gpu, "Clock", "GPU Core"), mc = Pick(gpu, "Clock", "GPU Memory"), vu = Pick(gpu, "SmallData", "GPU Memory Used", "Dedicated Memory Used"), ml = Pick(mem, "Load", "Memory"), gf = Pick(gpu, "Fan", "Fan");
        CpuModel m = cpuView == null ? null : cpuView.Model;
        if (gpuView.Items == null && gpu != null) { gpuView.GpuName = gpu.Name; gpuView.Items = new List<GpuPlot>(); Plot("Usage", gl); Plot("Power", gp); Plot("Temperature", gt, hs, mt); Plot("Fan", gf); Plot("Core clock", gc); Plot("Memory clock", mc); Plot("VRAM used", vu); Plot("Voltage", Pick(gpu, "Voltage", "GPU Core", "GPU")); }
        if (gpuView.Items != null) foreach (GpuPlot p in gpuView.Items) p.Refresh(gpu);
        if (gpuView.Live) gpuView.Update();
        if (game == null && mc != null) { memClock.Enqueue(new KeyValuePair<DateTime, double>(DateTime.Now, mc.Value.Value)); while (memClock.Peek().Key < DateTime.Now.AddMinutes(-3)) memClock.Dequeue(); }

        FrameStats f = s.Frames != null && game != null && s.Frames.Pid == game.Pid ? s.Frames : null;
        if (session != null)
        {
            Session q = session; if (f != null && f.SFrames > 0) q.Last = f; if (overlay != null && overlay.Visible && !Elsewhere(game)) q.Overlay = true;
            Put(q, "CPU temp", ct); Put(q, "CPU power", cp); if (m != null) { q.Add("CPU usage", "Load", m.Use); if (m.Clusters.Count > 1) foreach (Cluster k in m.Clusters) q.Add(k.Name + " usage", "Load", k.Use); }
            Put(q, "GPU temp", gt); Put(q, "GPU hot spot", hs); Put(q, "GPU memory temp", mt); Put(q, "GPU power", gp); Put(q, "GPU usage", gl); Put(q, "GPU core clock", gc); Put(q, "GPU memory clock", mc); Put(q, "VRAM used", vu); Put(q, "RAM used", ml);
        }

        LiveCard[] want = { Card("GPU power", gp, 0), Card("Core clock", gc, 1), Card("Video memory", vu, 2), Card("Pump and fans", BoardFan(s), 3) }; live.Cards.Clear(); live.Cards.AddRange(want.Where(c => c != null));
        double use = m == null ? 0 : m.Use; live.Head = game == null ? "" : game.Name; live.CpuT = T(ct); live.GpuT = T(gt); live.HotT = T(hs); live.MemT = T(mt); live.CpuId = Id(ct); live.GpuId = Id(gt); live.HotId = Id(hs);
        live.Cpu = new[] { ct == null ? "-" : ct.Value.Value.ToString("0") + "°", cpu == null ? "" : Short(cpu.Name), (cp == null ? "" : cp.Value.Value.ToString("0") + " W, ") + use.ToString("0") + "% busy" };
        live.Gpu = new[] { gt == null ? "-" : gt.Value.Value.ToString("0") + "°", gpu == null ? "" : Short(gpu.Name), (gp == null ? "" : gp.Value.Value.ToString("0") + " W") + (gl == null ? "" : ", " + gl.Value.Value.ToString("0") + "% busy") + (hs == null ? "" : ", hot spot " + hs.Value.Value.ToString("0") + "°") };
        bool play = f != null && f.Fps.HasValue; live.MidId = play ? "fps" : "use"; live.MidType = play ? "Fps" : "Load";
        live.Middle = play ? new[] { f.Fps.Value.ToString("0"), "frames per second", f.Input.HasValue ? f.Input.Value.ToString("0.0") + " ms to screen" : f.Lag.HasValue ? f.Lag.Value.ToString("0.0") + " ms frame to screen" : "" } : new[] { use.ToString("0") + "%", "processor use", game == null ? "No game running" : "Waiting for frames" };
        if (styles[Skin.Style].Live) styles[Skin.Style].Update();

        if (overlayPos > 0)
        {
            List<Overlay.Line> l = new List<Overlay.Line>();
            if (f != null && f.Fps.HasValue)
            {
                l.Add(Say("FPS", f.Fps.Value.ToString("0"))); if (f.Low.HasValue) l.Add(Say("1% low", f.Low.Value.ToString("0"))); l.Add(Say("Frame time", f.Ms.Value.ToString("0.0") + " ms"));
                if (f.Input.HasValue) l.Add(Say("Input to screen", f.Input.Value.ToString("0.0") + " ms")); else if (f.Lag.HasValue) l.Add(Say("Frame to screen", f.Lag.Value.ToString("0.0") + " ms"));
                if (f.Limit.Length > 0) l.Add(Say("Limited by", f.Limit));
            }
            l.Add(Say("CPU", Three(ct, cp, m == null ? null : (double?)m.Use), ct == null ? 0 : Hub.Heat(cpu, ct))); l.Add(Say("GPU", Three(gt, gp, gl == null ? null : gl.Value), gt == null ? 0 : Hub.Heat(gpu, gt)));
            if (hs != null) l.Add(Say("Hot spot", hs.Value.Value.ToString("0") + " °C", Hub.Heat(gpu, hs)));
            if (m != null && m.Clusters.Count > 1 && m.Clusters.Count < 4) l.Add(Say(string.Join(" / ", m.Clusters.Select(k => k.Name)), string.Join(" / ", m.Clusters.Select(k => k.Use.ToString("0") + "%"))));
            if (vu != null) l.Add(Say("VRAM", (vu.Value.Value / 1024).ToString("0.0") + " GB"));
            if (overlay == null)
            {
                overlay = new Overlay();
                overlay.Dropped += delegate(Point p) { overlayAt = p; Remember("OverlayX", p.X); Remember("OverlayY", p.Y); overlayBox.SelectedIndex = 6; };
            }
            overlay.Set(l);
        }
        Heat(s, ct, gt);
    }
    void Plot(string title, params Reading[] r) { r = r.Where(x => x != null).ToArray(); if (r.Length > 0) gpuView.Items.Add(new GpuPlot { Title = title, Type = r[0].Type, Ids = r.Select(x => x.Id).ToArray(), Names = r.Select(x => x.Label.Replace("GPU ", "")).ToArray(), Now = new double?[r.Length] }); }
    static double T(Reading r) { return r == null || !r.Value.HasValue ? double.NaN : r.Value.Value; }
    static string Id(Reading r) { return r == null ? null : r.Id; }
    static string Short(string n) { foreach (string x in new[] { "AMD ", "NVIDIA ", "Intel ", "GeForce ", "Radeon ", "(R)", "(TM)", "Core " }) n = n.Replace(x, ""); return n.Trim(); }
    static readonly Color[] CardTints = { Color.FromArgb(255, 180, 92), Color.FromArgb(255, 217, 160), Color.FromArgb(181, 139, 255), Color.FromArgb(143, 208, 255) };
    static LiveCard Card(string title, Reading r, int tint) { return r == null ? null : new LiveCard { Title = title == "Pump and fans" ? r.Label : title, Id = r.Id, Type = r.Type, Now = r.Value, Tint = CardTints[tint], Note = r.Max.HasValue ? "Highest " + Hub.Format(r.Type, r.Max) : "" }; }
    static Reading BoardFan(Snap s)
    {
        List<Reading> f = s.Hardware.Where(h => h.Type == "SuperIO" || h.Type == "EmbeddedController").SelectMany(h => h.Readings).Where(r => r.Type == "Fan" && r.Value > 0).ToList(); if (f.Count == 0) f = s.Hardware.Where(h => h.Type.StartsWith("Gpu")).SelectMany(h => h.Readings).Where(r => r.Type == "Fan" && r.Value.HasValue).ToList();
        return f.FirstOrDefault(r => r.Label.IndexOf("pump", StringComparison.OrdinalIgnoreCase) >= 0) ?? f.FirstOrDefault();
    }
    static void Put(Session q, string name, Reading r) { if (r != null) q.Add(name, r.Type, r.Value); }
    static Overlay.Line Say(string n, string v, int heat = 0) { return new Overlay.Line { Name = n, Value = v, Heat = heat }; }
    static string Three(Reading t, Reading p, double? use) { return (t == null ? "" : t.Value.Value.ToString("0") + "°   ") + (p == null ? "" : p.Value.Value.ToString("0") + " W   ") + (use.HasValue ? use.Value.ToString("0") + "%" : ""); }

    // true when the overlay sits on a screen the game isn't on
    bool Elsewhere(Game g)
    {
        if (g == null) return false; if (overlayPos == 5) return Screen.AllScreens.Length > 1; if (overlayPos != 6 || overlay == null) return false;
        return !Screen.FromHandle(g.Window).Bounds.IntersectsWith(new Rectangle(overlayAt, overlay.Size)) && Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(new Rectangle(overlayAt, overlay.Size)));
    }

    void OverlayTick()
    {
        if (overlay == null) return; Game g = game; bool look = overlayPos > 0 && DateTime.Now < previewUntil, on = look || overlay.Dragging;
        if (!on && overlayPos > 0 && !overlayOff && g != null) { IntPtr w = GameFinder.WindowOf(g.Pid); if (w != IntPtr.Zero) g.Window = w; on = Elsewhere(g) || w != IntPtr.Zero; }
        if (on) { if (!overlay.Visible) overlay.Show(); overlay.Movable = look || overlay.Dragging || Elsewhere(g); overlay.Place(g == null ? IntPtr.Zero : g.Window, overlayPos, overlayAt); } else if (overlay.Visible) overlay.Hide();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (TestMode == 0) RegisterHotKey(Handle, 1, 0x4006, 0x79); }   // Ctrl+Shift+F10
    protected override void OnHandleDestroyed(EventArgs e) { UnregisterHotKey(Handle, 1); base.OnHandleDestroyed(e); }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x312) { overlayOff = !overlayOff; OverlayTick(); } base.WndProc(ref m); }

    // ---- alerts
    void Tell(string key, string title, string text)
    {
        DateTime t; if (!alerts.Checked || TestMode != 0 || (told.TryGetValue(key, out t) && (DateTime.Now - t).TotalMinutes < 15)) return;
        told[key] = DateTime.Now; tray.ShowBalloonTip(10000, title, text, ToolTipIcon.Warning);
    }
    bool For(string key, bool on, double seconds) { DateTime t; if (!on) { since.Remove(key); return false; } if (!since.TryGetValue(key, out t)) { since[key] = DateTime.Now; return false; } return (DateTime.Now - t).TotalSeconds >= seconds; }

    void Heat(Snap s, Reading ct, Reading gt)
    {
        bool warm = (ct != null && ct.Value > 60) || (gt != null && gt.Value > 60);
        foreach (Hw h in s.Hardware) foreach (Reading r in h.Readings)
        {
            if (r.Type == "Temperature") { if (For(r.Id, Hub.Heat(h, r) == 2, 10)) Tell(r.Id, "Running hot", h.Name + ": " + r.Label + " is at " + Hub.Format(r.Type, r.Value) + "."); }
            else if (r.Type == "Fan" && h.Type == "SuperIO" && r.Value.HasValue)
            {
                if (r.Value > 300) spun.Add(r.Id); bool pump = r.Label.IndexOf("pump", StringComparison.OrdinalIgnoreCase) >= 0;
                if (For(r.Id, spun.Contains(r.Id) && r.Value < 1 && (pump || warm), 8)) Tell(r.Id, r.Label + " has stopped", r.Label + " was spinning and now reads 0 RPM.");
            }
        }
    }

    void Idle()
    {
        LastInput i = new LastInput { Size = 8 }; GetLastInputInfo(ref i); bool away = unchecked((uint)Environment.TickCount - i.Time) > 180000 && game == null;
        HashSet<string> busy = new HashSet<string>();
        foreach (Proc p in procs.Where(x => x.Cpu >= 0.9)) { string k = "busy" + p.Pid; busy.Add(k); if (For(k, away, 120)) Tell(k, "Busy while idle", p.Name + " has been using " + p.Cpu.ToString("0.0") + " CPU threads while you were away. It may be stuck."); }
        foreach (string k in since.Keys.Where(x => x.StartsWith("busy") && !busy.Contains(x)).ToList()) since.Remove(k);
    }
}
