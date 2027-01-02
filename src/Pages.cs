// RevoScope - GPU, Processes and Games pages, the in-game overlay, session reports and alerts.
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



    readonly Grid procGrid = new Grid(); readonly GpuView gpuView = new GpuView(); ElementHost gpuHost; readonly Panel gamesPanel = new Panel(); readonly ListBox list = new ListBox(); readonly TextBox report = new TextBox();
    readonly Pick overlayBox = new Pick(), sessionFilter = new Pick(); readonly CheckBox alerts = new CheckBox(); readonly Button preview = new Button(), folder = new Button(); bool filterSync; string[] filterOpts = new string[0]; readonly ToolTip gameTips = new ToolTip { InitialDelay = 450, ReshowDelay = 200, AutoPopDelay = 8000 };
    Control[] barOrder; readonly Button dataButton = new Button(); readonly ContextMenuStrip dataMenu = new ContextMenuStrip(); volatile int items;
    static readonly string[] ItemText = { "FPS", "1% Low", "Frame Time", "Response Time", "Limited By", "Frame Time Graph", "CPU Temperature", "CPU Power", "CPU Use", "CPU Use per CCD or Core Type", "GPU Temperature", "GPU Power", "GPU Use", "GPU Hot Spot", "GPU Memory Temperature", "GPU Clock", "Video Memory Used", "RAM Used", "Pump or Fan Speed", "Time of Day", "Wireless Battery" };
    const int ItemDefault = 0x13FFF;   // the first 14 and video memory
    bool Shows(int i) { return (items >> i & 1) == 1; }
    Overlay overlay; int overlayPos; Point overlayAt; bool overlayOff, overlayCompact; DateTime previewUntil = DateTime.MinValue;
    volatile Game game; volatile int wantPid; Session session, finished; int sortBy = 1; List<Proc> procs = new List<Proc>(); Dictionary<int, double> gpuUse = new Dictionary<int, double>();
    readonly Queue<KeyValuePair<DateTime, double>> memClock = new Queue<KeyValuePair<DateTime, double>>();
    readonly Dictionary<string, DateTime> since = new Dictionary<string, DateTime>(), told = new Dictionary<string, DateTime>(); readonly HashSet<string> spun = new HashSet<string>();
    static readonly string[] OverlayText = { "Overlay - Off", "Overlay - Top Left", "Overlay - Top Right", "Overlay - Bottom Left", "Overlay - Bottom Right", "Overlay - Other Screen", "Overlay - Where I Put It" };

    readonly LiveData live = new LiveData(); readonly LiveView[] styles = Enumerable.Range(0, 6).Select(NewStyle).ToArray(); readonly Pick colorBox = new Pick(); ElementHost liveHost; readonly Pick styleBox = new Pick();

    static LiveView NewStyle(int n) { return n == 0 ? new ChipView() : n == 1 ? new ClusterView() : n == 2 ? new HorizonView() : n == 3 ? new CityView() : n == 4 ? (LiveView)new ReactorView() : new TerminalView(); }
    public void SetStyle(int n) { SetLook(n, Skin.Scheme); }
    public void SetLook(int n, int scheme)
    {
        Color[] old = Skin.All; Skin.Use(n, scheme); foreach (LiveView v in styles) v.Live = false; styles[n] = NewStyle(n); styles[n].D = live; styles[n].Delay = rate + 300; styles[n].Span = Spans[spanBox.SelectedIndex] * 60000;   // a fresh view, so nothing keeps the old colors
        Color[] now = Skin.All; Dictionary<int, Color> map = new Dictionary<int, Color>(); for (int i = 0; i < old.Length; i++) map[old[i].ToArgb()] = now[i];
        SuspendLayout(); Recolor(this, map); ResumeLayout(); graphs[0].Tint = Skin.Accent; liveHost.Child = styles[n]; GroundMenu(); styleBox.Repaint(); groundBox.Repaint(); rateBox.Repaint(); spanBox.Repaint(); overlayBox.Repaint(); sessionFilter.Repaint(); siteBox.Repaint(); if (styleBox.SelectedIndex != n) styleBox.SelectedIndex = n; colorBox.Repaint(); if (colorBox.SelectedIndex != Skin.Scheme) colorBox.SelectedIndex = Skin.Scheme;
        foreach (Plots p in new Plots[] { graphs[0], graphs[1], gpuView, cpuView, netView, healthView, scoreView, cutView }) if (p != null) p.Update(); Invalidate(true);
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
        Drop(styleBox, "Dashboard style", new[] { "Style - Inside the Chip", "Style - Instrument Cluster", "Style - Event Horizon", "Style - Night City", "Style - Reactor", "Style - Retro Terminal" }, Skin.S(210)); styleBox.SelectedIndex = Skin.Style; styleBox.SelectedIndexChanged += delegate { if (styleBox.SelectedIndex != Skin.Style) SetStyle(styleBox.SelectedIndex); if (TestMode == 0) Remember("Style", Skin.Style); };
        Drop(colorBox, "Colors of text, bars and graphs", Skin.Schemes.Select(s => "Colors - " + s).ToArray(), Skin.S(230)); colorBox.SelectedIndex = Skin.Scheme; colorBox.SelectedIndexChanged += delegate { if (colorBox.SelectedIndex == Skin.Scheme) return; if (TestMode == 0) Remember("Colors", colorBox.SelectedIndex); SetLook(Skin.Style, colorBox.SelectedIndex); };
        BuildLooks(); gpuView.Data = hist; gpuHost = new ElementHost { Dock = DockStyle.Fill, Visible = false, BackColor = Skin.Back, AccessibleName = "GPU graphs", Child = gpuView };
        Table(procGrid, "Running programs"); string[] cols = { "Program", "CPU", "Threads Busy", "GPU", "Memory", "Runs On" };
        for (int i = 0; i < 6; i++)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn { HeaderText = cols[i], SortMode = DataGridViewColumnSortMode.Programmatic, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = i == 0 ? 40 : i == 5 ? 20 : 15 };
            if (i > 0) c.DefaultCellStyle.Alignment = c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight; procGrid.Columns.Add(c);
        }
        BuildTasks(); BuildMove(); BuildConns(); BuildManage(); BuildSoftware(); BuildRepair(); BuildTweaks(); BuildCheckup(); BuildSound(); BuildMonitors(); BuildMouse(); BuildKeyboard(); BuildStorage(); BuildPhone(); BuildPhoneTests(); BuildFirm(); BuildCrashes(); BuildUndo(); BuildDrivers(); BuildStale(); BuildUps(); BuildTrials(); procGrid.ColumnHeaderMouseClick += delegate(object o, DataGridViewCellMouseEventArgs e) { sortBy = e.ColumnIndex; ShowProcs(); };

        list.Dock = DockStyle.Fill; list.BackColor = Skin.Panel; list.ForeColor = Skin.Text; list.BorderStyle = BorderStyle.None; list.IntegralHeight = false; list.AccessibleName = "Game sessions";
        report.Dock = DockStyle.Fill; report.Multiline = report.ReadOnly = true; report.ScrollBars = ScrollBars.Vertical; report.BackColor = Skin.Back; report.ForeColor = Skin.Text; report.BorderStyle = BorderStyle.None; report.Font = new Font("Consolas", 10f); report.AccessibleName = "Session report";
        DarkBars(list); DarkBars(report);
        Flat(sessionFilter); sessionFilter.Dock = DockStyle.Fill; sessionFilter.UseMnemonic = false; sessionFilter.AccessibleName = "Filter game sessions"; sessionFilter.TextAlign = ContentAlignment.MiddleLeft;
        sessionFilter.SelectedIndexChanged += delegate { if (!filterSync) ShowSessions(null); };
        Panel filterWrap = new Panel { Dock = DockStyle.Top, Height = Skin.S(34), Padding = new Padding(0, 0, 0, Skin.S(4)), BackColor = Skin.Back };
        filterWrap.Controls.Add(sessionFilter);
        Panel listCol = new Panel { Dock = DockStyle.Left, Width = Skin.S(286), BackColor = Skin.Back };
        listCol.Controls.Add(list); listCol.Controls.Add(filterWrap);
        Panel pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Skin.S(16), Skin.S(6), 0, 0) }; pad.Controls.Add(report);
        gamesPanel.Dock = DockStyle.Fill; gamesPanel.Visible = false; gamesPanel.Padding = new Padding(Skin.S(9), Skin.S(4), 0, 0); gamesPanel.Controls.Add(pad); gamesPanel.Controls.Add(listCol);
        overlayNote.Dock = DockStyle.Top; overlayNote.Height = Skin.S(26); overlayNote.TextAlign = ContentAlignment.MiddleLeft; overlayNote.AutoEllipsis = true; overlayNote.UseMnemonic = false; overlayNote.Visible = false; gamesPanel.Controls.Add(overlayNote);
        BuildCaptures(pad); BuildTrends(); list.SelectedIndexChanged += delegate { ShowReport(); };

        Drop(overlayBox, "In-game overlay", OverlayText, Skin.S(190)); overlayPos = Math.Max(0, Math.Min(6, Setting("Overlay", 0))); overlayCompact = Setting("OverlayCompact", 0) == 1; overlayBox.SelectedIndex = overlayPos; overlayAt = new Point(Setting("OverlayX", 40), Setting("OverlayY", 40));
        overlayBox.SelectedIndexChanged += delegate { overlayPos = overlayBox.SelectedIndex; overlayOff = false; Remember("Overlay", overlayPos); if (overlayPos > 0) previewUntil = DateTime.Now.AddSeconds(10); OverlayTick(); };
        preview.Text = "Preview and Move"; preview.AutoSize = true; Flat(preview); preview.Click += delegate { if (overlayPos == 0) overlayBox.SelectedIndex = Screen.AllScreens.Length > 1 ? 5 : 1; previewUntil = DateTime.Now.AddSeconds(20); OverlayTick(); };
        dataButton.Text = "Choose Data  \u25BE"; dataButton.AutoSize = true; Flat(dataButton); dataButton.Click += delegate { ShowItems(); }; items = Setting("OverlayItems", ItemDefault);
        dataMenu.ShowImageMargin = false; dataMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColors()); dataMenu.Closing += delegate(object o, ToolStripDropDownClosingEventArgs e) { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true; };   // stays open while you tick things
        folder.Text = "Open Folder"; folder.AutoSize = true; Flat(folder); folder.Click += delegate { try { Directory.CreateDirectory(Session.Folder); Process.Start(Session.Folder); } catch { } };
        gameTips.SetToolTip(captureButton, "Start or stop a manual match capture while a game is running.");
        gameTips.SetToolTip(testButton, "Compare before-and-after captures to test whether a tweak helped.");
        gameTips.SetToolTip(trendsButton, "Plot FPS, 1% low, and stutters across past sessions for any game.");
        gameTips.SetToolTip(profButton, "Switch power plan, HDR, refresh rate, sound output, mouse, and overlay per game.");
        gameTips.SetToolTip(limitButton, "Set per-game or global FPS limits using RivaTuner (RTSS).");
        gameTips.SetToolTip(keysButton, "Configure capture and overlay hotkeys, auto-stop, and full game session options.");
        gameTips.SetToolTip(overlayBox, "Choose where the in-game performance overlay appears, or turn it off.");
        gameTips.SetToolTip(dataButton, "Pick which FPS, frame time, CPU, GPU, and battery readings appear in the overlay.");
        gameTips.SetToolTip(preview, "Show the overlay for 20 seconds so you can drag or resize it on screen.");
        gameTips.SetToolTip(folder, "Open the folder where game session reports and CSV frame logs are saved.");
        gameTips.SetToolTip(sessionFilter, "Filter saved reports by game or show only manual captures.");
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
        liveHost.Visible = v == 6 && snap != null; styleBox.Visible = colorBox.Visible = groundBox.Visible = v == 6; gpuHost.Visible = v == 3; procGrid.Visible = v == 4; gamesPanel.Visible = v == 5; spanBox.Visible = v == 0 || v == 3 || v == 6;
        radeonFix.Visible = radeonOn && v == 6; testButton.Visible = trendsButton.Visible = profButton.Visible = limitButton.Visible = captureButton.Visible = keysButton.Visible = gameBar2.Visible = v == 5; if (v == 5) GlanceView(); bar.Visible = v != 8 && v != 24 && v != 25 && v != 26 && v != 28; NetView2(v); ManageView(v); SoftView(v); TweakView(v); CheckView(v); PhoneView(v); SoundView(v); MonView(v); MouseView(v); KeyboardView(v); StorageView(v); FirmView(v); CrashView(v); UndoView(v); DrvView(v); DeadView(v); for (int i = 0; i < barOrder.Length; i++) bar.Controls.SetChildIndex(barOrder[i], i);   // Windows reorders buttons when they are first shown
        connGrid.Visible = v == 10; if (v == 4) ShowProcs(); if (v == 10) ShowConns(); if (v == 4 || v == 10) procNudge.Set(); if (v == 5) ShowSessions(null);
    }

    // ---- processes
    void ShowProcs()
    {
        int threads = Environment.ProcessorCount;
        var all = procs.GroupBy(p => p.Name).Select(g => new { Key = g.Key, Name = g.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g.Key.Substring(0, g.Key.Length - 4) : g.Key, N = g.Count(), Cpu = g.Sum(p => p.Cpu), Gpu = g.Sum(p => gpuUse.ContainsKey(p.Pid) ? gpuUse[p.Pid] : 0), Mem = g.Sum(p => p.Mem), On = RunsOn(g.Select(p => p.Pid)) });
        string want = view == 4 ? find.Text.Trim() : ""; if (want.Length > 0) all = all.Where(p => p.Name.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
        var top = (sortBy == 0 ? all.OrderBy(p => p.Name) : sortBy == 3 ? all.OrderByDescending(p => p.Gpu).ThenByDescending(p => p.Cpu) : sortBy == 4 ? all.OrderByDescending(p => p.Mem) : sortBy == 5 ? all.OrderBy(p => p.On == "").ThenBy(p => p.On).ThenByDescending(p => p.Cpu) : all.OrderByDescending(p => p.Cpu).ThenByDescending(p => p.Mem)).Take(80).ToList();
        if (procGrid.RowCount != top.Count) procGrid.RowCount = top.Count;
        for (int i = 0; i < top.Count; i++)
        {
            var p = top[i]; DataGridViewCellCollection c = procGrid.Rows[i].Cells; procGrid.Rows[i].Tag = p.Key;
            c[0].Value = p.Name + (p.N > 1 ? " (" + p.N + ")" : ""); c[1].Value = (p.Cpu / threads * 100).ToString("0.0") + " %"; c[2].Value = p.Cpu.ToString("0.0"); c[3].Value = p.Gpu.ToString("0.0") + " %"; c[4].Value = (p.Mem / 1048576.0).ToString("#,0") + " MB"; c[5].Value = p.On;
            c[2].Style.ForeColor = p.Cpu >= 0.9 ? Skin.Warm : Skin.Text;
        }
        for (int i = 0; i < 6; i++) procGrid.Columns[i].HeaderCell.Style.ForeColor = i == sortBy ? Skin.Accent : Skin.Muted; Mark();
    }

    void Watch()
    {
        while (!closing)
        {
            List<Proc> p = null; Dictionary<int, double> g = null; List<Conn> c = null; List<Svc> s = null; List<Boot> b = null; Game found = null, now = game; bool gone = false;
            try
            {
                p = Procs.Sample(); if (showing && view == 4 || PhoneWantsGpu) g = GpuUse.Sample(); if (showing && view == 10) c = Conns.Sample(); if (showing && (view == 11 || (view == 1 || view == 4) && svcTurn++ % 5 == 0)) s = Svcs.Sample(); if (showing && view == 12) b = Boots.Sample(p);
                if (TestMode != 1) { if (now == null) { found = GameFinder.Foreground(); if (found == null) Quiet.Look(); } else gone = p.Count > 0 && !p.Any(x => x.Pid == now.Pid); }
            }
            catch { }
            if (closing) return;
            if (p != null) try { BeginInvoke((Action)delegate { if (c != null) conns = c; if (s != null) svcs = s; if (b != null) boots = b; OnWatch(p, g, found, gone); }); } catch { return; }
            procNudge.WaitOne(2000);
        }
    }

    void OnWatch(List<Proc> p, Dictionary<int, double> g, Game found, bool gone)
    {
        procs = p; NameCores(p, svcs); if (g != null) gpuUse = g; if (view == 4 && showing) ShowProcs(); if (view == 10 && showing) ShowConns(); if (view == 11 && showing) ShowSvcs(); if (view == 12 && showing) ShowBoots(); if (view == 16 && showing) WatchPlan();
        if (gone && game != null) EndGame();
        if (found != null && game == null)
        {
            game = found; wantPid = found.Pid; DateTime cut = DateTime.Now.AddSeconds(-20); List<double> old = memClock.Where(m => m.Key < cut).Select(m => m.Value).ToList();
            Quiet.Mark(); StartProfile(found); session = new Session { Game = found, MemBefore = old.Count > 5 ? (double?)old.Max() : null }; memClock.Clear();
        }
        if (finished != null && (DateTime.Now - finished.End).TotalSeconds > (TestMode == 2 ? 6 : 25))
        {
            DateTime cut = finished.End.AddSeconds(10); List<double> now = memClock.Where(m => m.Key > cut).Select(m => m.Value).ToList(); if (now.Count > 2) finished.MemAfter = now.Max(); SaveSession();
        }
        Idle();
    }

    // ---- game sessions
    void EndGame() { SaveSession(); StopCapture(); FlushCuts(true); if (session != null) { session.End = DateTime.Now; finished = session; } session = null; game = null; wantPid = 0; StopProfile(); OverlayTick(); }

    void SaveSession()
    {
        Session s = finished; finished = null; if (s == null) return;
        if (TestMode == 0 && Setting("AutoSession", 1) != 1) return;
        int minMins = Math.Max(1, Setting("SessionMinMins", 2)); if ((s.End - s.Game.Start).TotalMinutes < minMins && TestMode == 0) return;
        try
        {
            string f = s.Save(), cpu = s.Peak("CPU temp"), gpu = s.Peak("GPU hot spot"); PruneSessions(); if (view == 5) ShowSessions(Path.GetFileNameWithoutExtension(f));
            if (!closing && TestMode == 0 && Setting("SessionNotify", 1) == 1) tray.ShowBalloonTip(8000, s.Game.Name + " session saved", (s.Last != null && s.Last.SFps.HasValue ? "Average " + s.Last.SFps.Value.ToString("0") + " FPS. " : "") + "Highest temps: CPU " + cpu + ", GPU hot spot " + gpu + ".", ToolTipIcon.Info);
        }
        catch (Exception e) { report.Text = "The session couldn't be saved: " + e.Message; }
    }

    void ShowSessions(string pick)
    {
        string[] all = Directory.Exists(Session.Folder) ? Directory.GetFiles(Session.Folder, "*.txt").Select(Path.GetFileNameWithoutExtension).OrderByDescending(x => Root(x)).ThenBy(x => Nth(x)).ToArray() : new string[0];
        string[] opts = new[] { "All Games", "Captures Only" }.Concat(all.Select(GameOf).Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase)).ToArray();
        string cur = sessionFilter.SelectedIndex >= 0 && sessionFilter.SelectedIndex < filterOpts.Length ? filterOpts[sessionFilter.SelectedIndex] : "All Games";
        if (!opts.SequenceEqual(filterOpts))
        {
            filterSync = true;
            try
            {
                filterOpts = opts;
                sessionFilter.Fill(opts);
                int wantIdx = Array.FindIndex(opts, o => o.Equals(cur, StringComparison.OrdinalIgnoreCase));
                sessionFilter.SelectedIndex = wantIdx >= 0 ? wantIdx : 0;
                sessionFilter.Repaint();
            }
            finally { filterSync = false; }
        }
        int fi = sessionFilter.SelectedIndex;
        string[] f = fi == 1 ? all.Where(x => Nth(x) > 0).ToArray() : (fi >= 2 && fi < filterOpts.Length ? all.Where(x => GameOf(x).Equals(filterOpts[fi], StringComparison.OrdinalIgnoreCase)).ToArray() : all);
        if (pick != null && all.Contains(pick) && !f.Contains(pick)) { filterSync = true; try { sessionFilter.SelectedIndex = 0; sessionFilter.Repaint(); } finally { filterSync = false; } f = all; }
        string keep = pick ?? list.SelectedItem as string; filling = true; list.BeginUpdate(); list.Items.Clear(); list.Items.AddRange(f); list.EndUpdate(); filling = false;
        int minMins = Math.Max(1, Setting("SessionMinMins", 2)); string minWord = minMins == 1 ? "1 minute" : minMins + " minutes";
        string autoLine = Setting("AutoSession", 1) != 1 ? "Automatic full-game session reports are turned off (turn them back on under Gaming, Hotkeys & Captures, or Settings)." : "Play a game for at least " + minWord + " with this app open or in the tray.\r\nA report appears here about 25 seconds after you quit.";
        if (all.Length == 0) { cutView.Show(null); CutButtons(); report.Text = "No sessions yet.\r\n\r\n" + autoLine + "\r\n\r\nTo measure only a match, press " + HotKey.Name(captureKey) + " when it starts and again when it ends.\r\nEach capture gets its own report. You can also cut one out of the graph afterwards.\r\n\r\nTurn the in-game overlay on with the menu above.\r\n" + HotKey.Name(overlayKey) + " hides or shows it while you play.\r\nTo move it, click Preview and Move, then drag it anywhere. Pull an edge or corner to resize it, double-click for the normal size."; return; }
        if (f.Length == 0) { cutView.Show(null); CutButtons(); report.Text = "No matching sessions.\r\n\r\nSwitch the filter on the left back to All Games to see your other reports."; return; }
        list.SelectedItem = keep != null && f.Contains(keep) ? keep : f[0];
    }

    // ---- every new set of readings
    DateTime awayAt;   // when the game was last seen behind another window
    void OnSnap(Snap s)
    {
        List<Hw> gpus = s.Hardware.Where(h => h.Type.StartsWith("Gpu")).ToList();
        Hw cpu = s.Hardware.FirstOrDefault(h => h.Type == "Cpu"), gpu = gpus.FirstOrDefault(), mem = s.Hardware.FirstOrDefault(h => h.Type == "Memory" && h.Name.Contains("Total"));
        Reading ct = Pick(cpu, "Temperature", "Tctl", "Package", "Core Max", "Core"), cp = Pick(cpu, "Power", "Package"), gt = Pick(gpu, "Temperature", "GPU Core", "GPU"), hs = Pick(gpu, "Temperature", "Hot Spot"), mt = Pick(gpu, "Temperature", "GPU Memory"),
            gp = Pick(gpu, "Power", "Package", "Board", "GPU"), gl = Pick(gpu, "Load", "GPU Core", "D3D 3D"), gc = Pick(gpu, "Clock", "GPU Core"), mc = Pick(gpu, "Clock", "GPU Memory"), vu = Pick(gpu, "SmallData", "GPU Memory Used", "Dedicated Memory Used"), ml = Pick(mem, "Load", "Memory"), gf = Pick(gpu, "Fan", "Fan");
        CpuModel m = cpuView == null ? null : cpuView.Model; TakeCores(s.Cores); firm.Sense(V(ct), m); if (session != null) { double part; List<string> l = RanWhere(GameCounts(), out part); if (session.Places.Count == 0 || session.Places[0].StartsWith(Missing) || !l[0].StartsWith(Missing)) session.Places = l; }
        if (gpus.Count > 0 && (gpuView.Sections == null || gpuView.Sections.Count != gpus.Count || !gpuView.Sections.Select(x => x.Id).SequenceEqual(gpus.Select(x => x.Id))))
        {
            bool multi = gpus.Count > 1;
            gpuView.Sections = gpus.Select(g => BuildGpuSection(g, multi)).ToList();
        }
        if (gpuView.Sections != null)
        {
            foreach (GpuSection sec in gpuView.Sections)
            {
                Hw match = gpus.FirstOrDefault(g => g.Id == sec.Id);
                foreach (GpuPlot p in sec.Items) p.Refresh(match);
            }
        }
        if (gpuView.Live) gpuView.Update();
        if (game == null && mc != null) { memClock.Enqueue(new KeyValuePair<DateTime, double>(DateTime.Now, mc.Value.Value)); while (memClock.Peek().Key < DateTime.Now.AddMinutes(-3)) memClock.Dequeue(); }

        if (TestMode == 0) { LastInput li = new LastInput { Size = 8 }; GetLastInputInfo(ref li); BlackBox.Add(V(ct), V(cp), V(gt), V(hs), V(gp), V(mc), (int)(unchecked((uint)Environment.TickCount - li.Time) / 60000), game == null ? null : game.Name); }
        FrameStats f = s.Frames != null && game != null && s.Frames.Pid == game.Pid ? s.Frames : null;
        bool held = f != null && Rtss.Holds(game.Exe, f.Fps); if (session != null && f != null && f.Fps.HasValue) { session.Looks++; if (held) { session.HeldLooks++; session.HeldSay = Rtss.Say(Rtss.For(game.Exe)); } } if (held) f.Input = f.Lag = null;
        playMode = f == null ? "" : f.Mode;
        if (session != null)
        {
            Session q = session; if (f != null && f.SFrames > 0) q.Last = f; if (GameFinder.WindowOf(q.Game.Pid) == IntPtr.Zero) awayAt = DateTime.UtcNow; Reading vt = Pick(gpu, "SmallData", "GPU Memory Total", "Dedicated Memory Total"); if (vt != null && vt.Value.HasValue) q.Rec.Video = vt.Value.Value; if (f != null) { q.Rec.Take(f.RecFirst, f.Rec); q.Rec.Hit(f.Longs, (DateTime.UtcNow - awayAt).TotalSeconds < 6); } q.Rec.Name = q.Game.Name;
            q.Rec.Sense(s.Updated, V(ct), V(cp), m == null ? null : (double?)m.Use, V(gt), V(hs), V(mt), V(gp), V(gl), V(gc), V(vu), V(ml), Fastest(m)); bool over = overlay != null && overlay.Visible && !Elsewhere(game); CountPath(f, over); CaptureTick(); if (over) q.Overlay = true;
            Put(q, "CPU temp", ct); Put(q, "CPU power", cp); if (m != null) { q.Add("CPU usage", "Load", m.Use); if (Fastest(m).HasValue) { q.Add("CPU clock", "Clock", Fastest(m).Value); q.Clocks++; q.TopClock = Math.Max(q.TopClock, Fastest(m).Value); q.CpuUse += m.Use; } if (m.Clusters.Count > 1) foreach (Cluster k in m.Clusters) q.Add(k.Name + " usage", "Load", k.Use); }
            Put(q, "GPU temp", gt); Put(q, "GPU hot spot", hs); Put(q, "GPU memory temp", mt); Put(q, "GPU power", gp); Put(q, "GPU usage", gl); Put(q, "GPU core clock", gc); Put(q, "GPU memory clock", mc); Put(q, "VRAM used", vu); Put(q, "RAM used", ml);
        }

        LiveCard[] want = { Card("GPU Power", gp, 0), Card("Core Clock", gc, 1), Card("Video Memory", vu, 2), Card("Pump and Fans", BoardFan(s), 3) }; live.Cards.Clear(); live.Cards.AddRange(want.Where(c => c != null));
        double use = m == null ? 0 : m.Use; live.Head = game == null ? "" : game.Name; live.CpuT = T(ct); live.GpuT = T(gt); live.HotT = T(hs); live.MemT = T(mt); live.GpuUse = T(gl); live.GpuClock = T(gc); live.CpuId = Id(ct); live.GpuId = Id(gt); live.HotId = Id(hs);
        live.Cpu = new[] { ct == null ? "-" : ct.Value.Value.ToString("0") + "°", cpu == null ? "" : Short(cpu.Name), (cp == null ? "" : cp.Value.Value.ToString("0") + " W, ") + use.ToString("0") + "% busy" };
        live.Gpu = new[] { gt == null ? "-" : gt.Value.Value.ToString("0") + "°", gpu == null ? "" : Short(gpu.Name), (gp == null ? "" : gp.Value.Value.ToString("0") + " W") + (gl == null ? "" : ", " + gl.Value.Value.ToString("0") + "% busy") + (hs == null ? "" : ", hot spot " + hs.Value.Value.ToString("0") + "°") };
        bool play = f != null && f.Fps.HasValue; live.MidId = play ? "fps" : "use"; live.MidType = play ? "Fps" : "Load";
        live.Middle = play ? new[] { f.Fps.Value.ToString("0"), "frames per second", f.Input.HasValue ? f.Input.Value.ToString("0.0") + " ms to screen" : f.Lag.HasValue ? f.Lag.Value.ToString("0.0") + " ms frame to screen" : "" } : new[] { use.ToString("0") + "%", "processor use", game == null ? "No game running" : f != null && f.Blocked ? "Radeon is blocking the FPS" : "Waiting for frames" }; RadeonLook(f != null && f.Blocked);
        if (styles[Skin.Style].Live) styles[Skin.Style].Update();

        if (overlayPos > 0)
        {
            List<Overlay.Line> l = new List<Overlay.Line>();
            bool have = f != null && f.Fps.HasValue; string none = "-"; if (Capturing && session != null) l.Add(Say("\u25CF Capturing", Recording.Span(session.Rec.Now - captureFrom), 2));
            if (Shows(0)) l.Add(Say("FPS", have ? f.Fps.Value.ToString("0") : none)); if (Shows(1)) l.Add(Say("1% low", have && f.Low.HasValue ? f.Low.Value.ToString("0") : none)); if (Shows(2)) l.Add(Say("Frame time", have ? f.Ms.Value.ToString("0.0") + " ms" : none));
            if (Shows(3)) l.Add(held ? Say("Response time", "not with RTSS") : have && f.Input.HasValue ? Say("Input to screen", f.Input.Value.ToString("0.0") + " ms") : Say("Frame to screen", have && f.Lag.HasValue ? f.Lag.Value.ToString("0.0") + " ms" : none));
            if (Shows(4)) l.Add(Say("Limited by", have && f.Limit.Length > 0 ? f.Limit : none));
            string c3 = Three(Shows(6) ? ct : null, Shows(7) ? cp : null, Shows(8) && m != null ? (double?)m.Use : null), g3 = Three(Shows(10) ? gt : null, Shows(11) ? gp : null, Shows(12) && gl != null ? gl.Value : null);
            if (c3.Length > 0) l.Add(Say("CPU", c3, ct == null || !Shows(6) ? 0 : Hub.Heat(cpu, ct)));
            if (Shows(9) && m != null && m.Clusters.Count > 1 && m.Clusters.Count < 4) l.Add(Say(string.Join(" / ", m.Clusters.Select(k => k.Name)), string.Join(" / ", m.Clusters.Select(k => k.Use.ToString("0") + "%"))));
            if (g3.Length > 0) l.Add(Say("GPU", g3, gt == null || !Shows(10) ? 0 : Hub.Heat(gpu, gt)));
            if (Shows(13) && hs != null) l.Add(Say("Hot spot", hs.Value.Value.ToString("0") + " °C", Hub.Heat(gpu, hs))); if (Shows(14) && mt != null) l.Add(Say("GPU memory", mt.Value.Value.ToString("0") + " °C", Hub.Heat(gpu, mt)));
            if (Shows(15) && gc != null) l.Add(Say("GPU clock", gc.Value.Value.ToString("0") + " MHz")); if (Shows(16) && vu != null) l.Add(Say("VRAM", (vu.Value.Value / 1024).ToString("0.0") + " GB"));
            Reading ru = Pick(mem, "Data", "Memory Used"), bf = Shows(18) ? BoardFan(s) : null;
            if (Shows(17) && (ru != null || ml != null)) l.Add(Say("RAM", ru != null ? ru.Value.Value.ToString("0.0") + " GB" : ml.Value.Value.ToString("0") + "%")); if (bf != null) l.Add(Say(bf.Label, bf.Value.Value.ToString("0") + " RPM")); if (Shows(19)) l.Add(Say("Time", DateTime.Now.ToString("t")));
            if (Shows(20)) foreach (Hw h in s.Hardware.Where(x => x.Type == "Battery")) { Reading r = h.Readings[0]; l.Add(Say(h.Brief, r.Value.HasValue ? r.Value.Value.ToString("0") + "%" + (h.Charging ? " \u26A1" : "") : none, Low(h, r) ? 1 : 0)); }
            if (l.Count == 0 && !Shows(5)) l.Add(Say("Nothing chosen", ""));
            if (overlay == null)
            {
                overlay = new Overlay { Zoom = Setting("OverlayZoom", 100), Compact = overlayCompact }; overlay.Resized += delegate { Remember("OverlayZoom", overlay.Zoom); if (overlayPos == 6) { overlayAt = overlay.Location; Remember("OverlayX", overlayAt.X); Remember("OverlayY", overlayAt.Y); } if (DateTime.Now.AddSeconds(-5) < previewUntil) previewUntil = DateTime.Now.AddSeconds(20); };
                overlay.Dropped += delegate(Point p) { overlayAt = p; Remember("OverlayX", p.X); Remember("OverlayY", p.Y); overlayBox.SelectedIndex = 6; };
            }
            overlay.Feed(f); overlay.Set(l, Shows(5));
        }
        Heat(s, ct, gt);
    }
    static void AddPlot(List<GpuPlot> list, string title, params Reading[] r)
    {
        HashSet<string> seen = new HashSet<string>();
        Reading[] kept = r.Where(x => x != null && seen.Add(x.Id)).ToArray();
        if (kept.Length > 0) list.Add(new GpuPlot { Title = title, Type = kept[0].Type, Ids = kept.Select(x => x.Id).ToArray(), Names = kept.Select(x => x.Label.Replace("GPU ", "")).ToArray(), Now = new double?[kept.Length] });
    }
    static GpuSection BuildGpuSection(Hw g, bool multi)
    {
        bool igpu = Checkup.Built(g.Name);
        GpuSection sec = new GpuSection { Id = g.Id, Name = g.Name, Tag = multi ? (igpu ? "Integrated" : "Discrete") : "" };
        AddPlot(sec.Items, "Usage", igpu ? Pick(g, "Load", "D3D 3D", "GPU Core") : Pick(g, "Load", "GPU Core", "D3D 3D"));
        AddPlot(sec.Items, "Power", Pick(g, "Power", "Package", "Board", "GPU Core", "GPU"));
        AddPlot(sec.Items, "Temperature", Pick(g, "Temperature", "GPU Core", "GPU VR SoC", "GPU"), Pick(g, "Temperature", "Hot Spot"), Pick(g, "Temperature", "GPU Memory"));
        AddPlot(sec.Items, "Fan", Pick(g, "Fan", "Fan"));
        AddPlot(sec.Items, "Core Clock", Pick(g, "Clock", "GPU Core"));
        AddPlot(sec.Items, "Memory Clock", Pick(g, "Clock", "GPU Memory", "GPU SoC"));
        AddPlot(sec.Items, "VRAM Used", Pick(g, "SmallData", "GPU Memory Used", "Dedicated Memory Used", "D3D Dedicated Memory Used"));
        AddPlot(sec.Items, "Voltage", Pick(g, "Voltage", "GPU Core", "GPU"));
        return sec;
    }
    static double? V(Reading r) { return r == null ? null : r.Value; }
    static double T(Reading r) { return r == null || !r.Value.HasValue ? double.NaN : r.Value.Value; }
    static string Id(Reading r) { return r == null ? null : r.Id; }
    static string Short(string n) { foreach (string x in new[] { "AMD ", "NVIDIA ", "Intel ", "GeForce ", "Radeon ", "(R)", "(TM)", "Core " }) n = n.Replace(x, ""); return n.Trim(); }
    static readonly Color[] CardTints = { Color.FromArgb(255, 180, 92), Color.FromArgb(255, 217, 160), Color.FromArgb(181, 139, 255), Color.FromArgb(143, 208, 255) };
    static LiveCard Card(string title, Reading r, int tint) { return r == null ? null : new LiveCard { Title = title == "Pump and Fans" ? r.Label : title, Id = r.Id, Type = r.Type, Now = r.Value, Tint = CardTints[tint], Note = r.Max.HasValue ? "Highest " + Hub.Format(r.Type, r.Max) : "" }; }
    static Reading BoardFan(Snap s)
    {
        List<Reading> f = s.Hardware.Where(h => h.Type == "SuperIO" || h.Type == "EmbeddedController").SelectMany(h => h.Readings).Where(r => r.Type == "Fan" && r.Value > 0).ToList(); if (f.Count == 0) f = s.Hardware.Where(h => h.Type.StartsWith("Gpu")).SelectMany(h => h.Readings).Where(r => r.Type == "Fan" && r.Value.HasValue).ToList();
        return f.FirstOrDefault(r => r.Label.IndexOf("pump", StringComparison.OrdinalIgnoreCase) >= 0) ?? f.FirstOrDefault();
    }
    static void Put(Session q, string name, Reading r) { if (r != null) q.Add(name, r.Type, r.Value); }
    static Overlay.Line Say(string n, string v, int heat = 0) { return new Overlay.Line { Name = n, Value = v, Heat = heat }; }
    static string Three(Reading t, Reading p, double? use) { return string.Join("   ", new[] { t == null ? null : t.Value.Value.ToString("0") + "°", p == null ? null : p.Value.Value.ToString("0") + " W", use.HasValue ? use.Value.ToString("0") + "%" : null }.Where(x => x != null)); }

    // true when the overlay sits on a screen the game isn't on
    bool Elsewhere(Game g)
    {
        if (g == null) return false; if (overlayPos == 5) return Screen.AllScreens.Length > 1; if (overlayPos != 6 || overlay == null) return false;
        return !Screen.FromHandle(g.Window).Bounds.IntersectsWith(new Rectangle(overlayAt, overlay.Size)) && Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(new Rectangle(overlayAt, overlay.Size)));
    }

    void SetOverlayCompact(bool on)
    {
        overlayCompact = on; if (TestMode == 0) Remember("OverlayCompact", on ? 1 : 0);
        if (overlay != null) overlay.Compact = on;
        if (overlayPos > 0) previewUntil = DateTime.Now.AddSeconds(10);
        OverlayTick(); Ticks();
    }

    public ContextMenuStrip ShowItems()
    {
        dataMenu.Items.Clear(); dataMenu.BackColor = Skin.Panel;
        ToolStripMenuItem barItem = new ToolStripMenuItem { BackColor = Skin.Panel, Tag = "compact" };
        barItem.Click += delegate { SetOverlayCompact(!overlayCompact); };
        dataMenu.Items.Add(barItem);
        dataMenu.Items.Add(new ToolStripSeparator());
        for (int i = 0; i < ItemText.Length; i++)
        {
            int n = i; if (i == 6 || i == 10 || i == 17) dataMenu.Items.Add(new ToolStripSeparator()); ToolStripMenuItem m = new ToolStripMenuItem { BackColor = Skin.Panel, Tag = n };
            m.Click += delegate { SetItems(items ^ 1 << n); }; dataMenu.Items.Add(m);
        }
        dataMenu.Items.Add(new ToolStripSeparator()); ToolStripMenuItem back = new ToolStripMenuItem("      Back to the Standard Set") { BackColor = Skin.Panel, ForeColor = Skin.Text }; back.Click += delegate { SetItems(ItemDefault); }; dataMenu.Items.Add(back);
        Ticks(); dataMenu.Show(dataButton, 0, dataButton.Height); return dataMenu;
    }
    void Ticks()
    {
        foreach (ToolStripMenuItem m in dataMenu.Items.OfType<ToolStripMenuItem>())
        {
            if (m.Tag is string && (string)m.Tag == "compact") { m.Text = (overlayCompact ? "\u2713  " : "      ") + "Compact Horizontal Bar"; m.ForeColor = overlayCompact ? Skin.Accent : Skin.Text; continue; }
            if (m.Tag is int) { int n = (int)m.Tag; bool on = Shows(n); m.Text = (on ? "\u2713  " : "      ") + ItemText[n]; m.ForeColor = on ? Skin.Accent : Skin.Text; m.AccessibleName = ItemText[n] + (on ? ", shown" : ", hidden"); }
        }
    }
    public void TestCompactOverlay(string file)
    {
        bool was = overlayCompact; int wasPos = overlayPos;
        overlayCompact = true; if (overlayPos == 0) overlayBox.SelectedIndex = 1; previewUntil = DateTime.Now.AddSeconds(20);
        if (overlay != null) overlay.Compact = true;
        if (snap != null) OnSnap(snap); OverlayTick();
        if (overlay != null) { overlay.Refresh(); Application.DoEvents(); using (Bitmap b = new Bitmap(overlay.Width, overlay.Height)) { overlay.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".compact.png"); } }
        overlayCompact = was; if (overlay != null) overlay.Compact = was; if (wasPos == 0) overlayBox.SelectedIndex = 0; OverlayTick();
    }
    void SetItems(int v) { items = v; if (TestMode == 0) Remember("OverlayItems", v); Ticks(); if (overlayPos > 0) previewUntil = DateTime.Now.AddSeconds(20); if (snap != null) OnSnap(snap); OverlayTick(); }

    // test mode: treats this window as the game, so real frames are measured without one
    public void SelfTest(int pid) { game = new Game { Pid = pid > 0 ? pid : Process.GetCurrentProcess().Id, Name = "Self test", Window = Handle }; wantPid = game.Pid; overlayPos = 2; items = 0xFFFFF; SetView(6); }

    // On the game screen the overlay can make Windows blend it with every frame, measured here as 6 ms more response time.
    readonly Label overlayNote = new Label(); string noteText = "", playMode = "";
    public void TestPreview() { preview.PerformClick(); }   // test mode
    bool OnGameScreen()
    {
        if (overlayPos == 0 || overlayOff) return false; if (Screen.AllScreens.Length == 1 || overlayPos < 5) return true; if (overlayPos == 5) return false;
        Screen g = game != null && game.Window != IntPtr.Zero ? Screen.FromHandle(game.Window) : Screen.PrimaryScreen; return g.Bounds.IntersectsWith(new Rectangle(overlayAt, overlay == null ? new Size(Skin.S(236), Skin.S(100)) : overlay.Size));
    }
    void ShowNote()
    {
        bool fine = playMode.Length > 0 && !playMode.StartsWith("Composed");   // measured right now: no blending on this PC
        string t = !OnGameScreen() || fine ? "" : Screen.AllScreens.Length > 1 ? "The overlay is on your game screen, which can add a few milliseconds of delay. Overlay - Other Screen avoids it." : "The overlay can add a few milliseconds of delay on some PCs. " + HotKey.Name(overlayKey) + " hides it while you play.";
        if (t == noteText) return; noteText = t; overlayNote.Text = t; overlayNote.ForeColor = Skin.ForHeat(1); overlayNote.Visible = t.Length > 0;
    }

    void OverlayTick()
    {
        ShowNote(); if (overlay == null) return; Game g = game; bool look = overlayPos > 0 && DateTime.Now < previewUntil, on = look || overlay.Dragging;
        if (!on && overlayPos > 0 && !overlayOff && g != null) { IntPtr w = GameFinder.WindowOf(g.Pid); if (w != IntPtr.Zero) g.Window = w; on = Elsewhere(g) || w != IntPtr.Zero; }
        if (on) { if (!overlay.Visible) overlay.Show(); if (!overlay.Dragging) overlay.Guide = look; overlay.Movable = look || overlay.Dragging || Elsewhere(g); overlay.Place(g == null ? IntPtr.Zero : g.Window, overlayPos, overlayAt); } else if (overlay.Visible) overlay.Hide();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); SetKeys(); Sight.Hook(Handle); }
    protected override void OnHandleDestroyed(EventArgs e) { HotKey.Clear(Handle, 1); HotKey.Clear(Handle, 2); HotKey.Clear(Handle, 3); base.OnHandleDestroyed(e); }
    // Radeon Software's own recording can fill up and keep every program from counting frames. Never cleared without a click.
    readonly Button radeonFix = new Button(); bool radeonOn, radeonTold;
    void RadeonInit() { radeonFix.Text = "Fix FPS Blocked by Radeon"; radeonFix.AutoSize = true; radeonFix.Visible = false; Flat(radeonFix); radeonFix.Click += delegate { RadeonClear(); }; }
    void RadeonLook(bool on)
    {
        if (on != radeonOn) { radeonOn = on; radeonFix.Enabled = true; radeonFix.Visible = on && view == 6; }
        if (on && !radeonTold && TestMode == 0) { radeonTold = true; tray.ShowBalloonTip(8000, "Radeon is blocking the FPS", "Radeon Software's own recording is full, so no program can count frames. Open the Live page and click Fix FPS Blocked by Radeon.", ToolTipIcon.Info); }
        if (!on) radeonTold = false;
    }
    void RadeonClear()
    {
        radeonFix.Enabled = false; string exe = System.IO.Path.Combine(Environment.SystemDirectory, "logman.exe"), ask = "stop RSXTraceSession -ets";
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            bool ok = false; try { using (Process p = Process.Start(new ProcessStartInfo(exe, ask) { UseShellExecute = false, CreateNoWindow = true })) ok = p.WaitForExit(10000) && p.ExitCode == 0; } catch { }
            if (!ok) try { using (Process p = Process.Start(new ProcessStartInfo(exe, ask) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })) p.WaitForExit(10000); } catch { }
            try { BeginInvoke((MethodInvoker)delegate { radeonFix.Enabled = true; }); } catch { }
        });
    }

    protected override void WndProc(ref Message m) { Sight.Power(m); if (m.Msg == 0x312) { if (m.WParam == (IntPtr)3) SoundSwitch(); else if (m.WParam == (IntPtr)2) ToggleCapture(); else { overlayOff = !overlayOff; OverlayTick(); } } base.WndProc(ref m); }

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
            if (Ignored(h, r)) continue; if (r.Type == "Temperature") { if (For(r.Id, Hub.Heat(h, r) == 2, 10)) Tell(r.Id, "Running hot", h.Name + ": " + r.Label + " is at " + Hub.Format(r.Type, r.Value) + "."); }
            else if (h.Type == "Battery") LowLook(h, r);
            else if (r.Type == "Fan" && h.Type == "SuperIO" && r.Value.HasValue)
            {
                if (For(r.Id + " up", r.Value > 300, 10)) spun.Add(r.Id); bool pump = r.Label.IndexOf("pump", StringComparison.OrdinalIgnoreCase) >= 0;
                if (For(r.Id, spun.Contains(r.Id) && r.Value < 1 && (pump || warm), 8)) Tell(r.Id, r.Label + " has stopped", r.Label + " was spinning and now reads 0 RPM.");
            }
        }
    }

    // wireless batteries: told once, until it charges or is 5 above the level again. A device that is off says nothing
    int lowAt = Setting("BatteryAlert", 20); readonly Dictionary<string, bool> lowTold = new Dictionary<string, bool>();
    bool lowTest; public void TestLow(int at) { lowAt = at; lowTest = true; }   // test mode
    bool Low(Hw h, Reading r) { return !h.Charging && r.Value.HasValue && r.Value <= (lowAt == 0 ? 10 : lowAt); }
    void LowLook(Hw h, Reading r)
    {
        if (lowAt == 0 || !r.Value.HasValue || TestMode != 0 && !lowTest) return; bool was; if (!lowTold.TryGetValue(r.Id, out was)) lowTold[r.Id] = was = Setting("LowTold" + r.Id, 0) == 1;
        if (was && (h.Charging || r.Value > lowAt + 5)) { lowTold[r.Id] = false; Remember("LowTold" + r.Id, 0); }
        else if (!was && alerts.Checked && Low(h, r)) { lowTold[r.Id] = true; Remember("LowTold" + r.Id, 1); tray.ShowBalloonTip(10000, "Low battery", h.Name + " is at " + Hub.Format(r.Type, r.Value) + ".", ToolTipIcon.Warning); }
    }
    void LowMenu()
    {
        Option("Low Battery Alert - " + (lowAt == 0 ? "Off" : lowAt + " %"), false, alerts.Checked, delegate { }); ToolStripMenuItem m = (ToolStripMenuItem)optionMenu.Items[optionMenu.Items.Count - 1];
        foreach (int x in new[] { 0, 10, 15, 20, 25, 30, 40 })
        {
            int n = x; bool on = n == lowAt; string t = n == 0 ? "Off" : n + " %"; ToolStripMenuItem i = new ToolStripMenuItem((on ? "\u2713  " : "      ") + t) { ForeColor = on ? Skin.Accent : Skin.Text, BackColor = Skin.Panel, Checked = on, AccessibleName = t + (on ? ", on" : "") };
            i.Click += delegate { lowAt = n; Remember("BatteryAlert", n); }; m.DropDownItems.Add(i);
        }
        m.DropDown.Renderer = optionMenu.Renderer; m.DropDown.BackColor = Skin.Panel; ((ToolStripDropDownMenu)m.DropDown).ShowImageMargin = false;
    }

    void Idle()
    {
        LastInput i = new LastInput { Size = 8 }; GetLastInputInfo(ref i); bool away = unchecked((uint)Environment.TickCount - i.Time) > 180000 && game == null;
        HashSet<string> busy = new HashSet<string>();
        foreach (Proc p in procs.Where(x => x.Cpu >= 0.9)) { string k = "busy" + p.Pid; busy.Add(k); if (For(k, away, 120)) Tell(k, "Busy while idle", p.Name + " has been using " + p.Cpu.ToString("0.0") + " CPU threads while you were away. It may be stuck."); }
        foreach (string k in since.Keys.Where(x => x.StartsWith("busy") && !busy.Contains(x)).ToList()) since.Remove(k);
    }
}
