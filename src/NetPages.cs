// RevoScope - puts the Network, Home network and Score pages into the window.
using System;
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
    readonly NetModel net = new NetModel(); readonly SpeedTest speed = new SpeedTest(); readonly Health health = new Health(); readonly Bench bench = new Bench(); NetView netView; HealthView healthView; ScoreView scoreView; ElementHost netHost, healthHost, scoreHost;
    readonly Button runSpeed = new Button(), runScore = new Button(), copyScore = new Button(), runWei = new Button(), toSpeed = new Button(); readonly Pick siteBox = new Pick();

    ElementHost Page(string name, Plots child) { return new ElementHost { Dock = DockStyle.Fill, Visible = false, BackColor = Skin.Back, AccessibleName = name, Child = child }; }

    void BuildNet()
    {
        netView = new NetView { M = net, Test = speed }; healthView = new HealthView { D = health }; scoreView = new ScoreView { B = bench };
        if (TestMode == 0) { netView.Past = SpeedResult.Load(); scoreView.Past = ScoreResult.Load(); }
        netHost = Page("Network traffic and speed test", netView); healthHost = Page("Home network health", healthView); scoreHost = Page("Performance score", scoreView);
        runSpeed.Text = "Run Speed Test"; runScore.Text = "Run Test"; copyScore.Text = "Copy Result"; toSpeed.Text = "Go to speed test"; foreach (Button b in new[] { runSpeed, runScore, copyScore, toSpeed }) { b.AutoSize = true; b.Visible = false; Flat(b); }
        Drop(siteBox, "Speed test site", new[] { "Site - Cloudflare", "Site - LibreSpeed", "Site - speedtest.net (Browser)", "Site - fast.com (Browser)" }, Skin.S(190)); siteBox.Visible = false; siteBox.SelectedIndex = Math.Max(0, Math.Min(3, Setting("SpeedSite", 0))); netView.Site = siteBox.SelectedIndex; SiteText();
        siteBox.SelectedIndexChanged += delegate { netView.Site = siteBox.SelectedIndex; if (TestMode == 0) Remember("SpeedSite", netView.Site); if (!speed.Running) { netView.Note = ""; speed.Error = ""; } SiteText(); netView.Update(); };
        runSpeed.Click += delegate { RunSpeed(); }; runScore.Click += delegate { RunScore(); }; toSpeed.Click += delegate { SetView(7); };
        runWei.Text = "Run Windows Test"; runWei.AutoSize = true; runWei.Visible = false; Flat(runWei); runWei.Click += delegate { RunWei(); }; scoreView.Win = Wei.Load();
        copyScore.Click += delegate { if (bench.Result != null) try { Clipboard.SetText(bench.Result.Text(scoreView.Pc)); copyScore.Text = "Copied"; } catch (ExternalException) { copyScore.Text = "Try Again"; } };
        new Thread(NetLoop) { IsBackground = true }.Start(); new Thread(HealthLoop) { IsBackground = true }.Start();
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 150 }; t.Tick += delegate { if (speed.Running && netView.Live) netView.Update(); if (bench.Running && scoreView.Live) scoreView.Update(); }; t.Start();
    }

    void SiteText() { runSpeed.Text = speed.Running ? "Stop" : netView.Site == 2 ? "Open speedtest.net" : netView.Site == 3 ? "Open fast.com" : "Run Speed Test"; }
    public void UseSite(int n) { siteBox.SelectedIndex = n; }
    void NetView2(int v)
    {
        netHost.Visible = v == 7; healthHost.Visible = v == 8; scoreHost.Visible = v == 9; runSpeed.Visible = siteBox.Visible = v == 7; runScore.Visible = copyScore.Visible = runWei.Visible = v == 9; copyScore.ForeColor = bench.Result != null ? Skin.Text : Skin.Muted; if (v == 7) spanBox.Visible = true;
        if (!speed.Running) netView.Note = ""; if (!bench.Running) scoreView.Note = "";
    }
    void NetLive() { netView.Live = showing && view == 7; healthView.Live = showing && view == 8; scoreView.Live = showing && view == 9; }

    public void RunSpeed()
    {
        if (speed.Running) { speed.Stop(); return; }
        string no = game != null ? "Close " + game.Name + " first, because a speed test would make it lag." : bench.Running ? "Wait until the performance test is done." : net.Now == null ? "You're not connected to a network." : netView.Site == 0 ? SpeedTest.Wait : ""; netView.Note = no; if (no.Length > 0) { netView.Update(); return; }
        if (netView.Site > 1) { try { Process.Start(netView.Site == 2 ? "https://www.speedtest.net/" : "https://fast.com/"); } catch { netView.Note = "Your browser couldn't be opened."; netView.Update(); } return; }
        speed.Site = netView.Site;
        speed.Start(net.Now.Kind + " " + Net.Link(net.Now.Link), r => { try { BeginInvoke((Action)delegate { SpeedDone(r); }); } catch { } }); SiteText(); netView.Update();
    }
    void SpeedDone(SpeedResult r) { SiteText(); if (r != null) { netView.Past.Add(r); if (TestMode == 0) try { r.Save(); } catch (Exception e) { netView.Note = "The result couldn't be saved: " + e.Message; } } netView.Update(); }

    bool weiBusy;
    public void RunWei()   // Windows' own test needs admin rights, so Windows asks first
    {
        if (weiBusy) return; string no = game != null ? "Close " + game.Name + " first, because it would slow the test down." : bench.Running || speed.Running ? "Wait until the other test is done." : ""; scoreView.WeiNote = no; if (no.Length > 0) { scoreView.Update(); return; }
        weiBusy = true; runWei.Text = "Testing..."; scoreView.WeiNote = "Waiting for permission on the PC."; scoreView.Update();
        Thread t = new Thread(delegate()   // Windows' question can stay open for minutes, so it can't hold up the window
        {
            string w = "\"" + Path.Combine(Environment.SystemDirectory, "winsat.exe") + "\" ", said = ""; Process p = null;
            try { p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c \"" + w + "cpuformal & " + w + "dwmformal & " + w + "diskformal & " + w + "mem\"") { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }); }
            catch (Exception) { }
            if (p == null) said = "Windows' test wasn't started.";
            else { try { BeginInvoke((Action)delegate { scoreView.WeiNote = "Windows is testing your PC. This takes about 90 seconds."; scoreView.Update(); }); } catch (InvalidOperationException) { return; } if (!p.WaitForExit(300000)) said = "Windows' test is taking too long. Try again after a restart."; }
            Wei r = null; if (p != null) try { r = Wei.Load(); } catch (Exception) { }
            try { BeginInvoke((Action)delegate { weiBusy = false; runWei.Text = "Run Windows Test"; if (p != null) { scoreView.Win = r; if (said == "" && r == null) said = "Windows' test didn't give any scores on this PC."; } scoreView.WeiNote = said; scoreView.Update(); }); } catch (InvalidOperationException) { }
        }) { IsBackground = true, Name = "winsat" }; t.SetApartmentState(ApartmentState.STA); t.Start();
    }

    // test mode: notes frame rate and memory every 30 seconds, to catch anything that slows down over time
    public void Soak(string file)
    {
        int frames = 0; double secs = 0; System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 30000 }; File.WriteAllText(file, "");
        t.Tick += delegate { Plots q = styles[Skin.Style]; using (Process p = Process.GetCurrentProcess()) File.AppendAllText(file, ((q.Frames - frames) / Math.Max(1, q.Seconds - secs)).ToString("0.0") + " fps, slow frames so far " + q.Slow + ", cpu " + p.TotalProcessorTime.TotalSeconds.ToString("0.0") + " s, private " + p.PrivateMemorySize64 / 1048576 + " MB\r\n"); frames = q.Frames; secs = q.Seconds; }; t.Start();
    }

    public void RunScore()
    {
        if (bench.Running) { bench.Stop(); return; } if (weiBusy) { scoreView.Note = "Wait until Windows' test is done."; scoreView.Update(); return; }
        string no = game != null ? "Close " + game.Name + " first, because it would slow the test down." : speed.Running ? "Wait until the speed test is done." : ""; scoreView.Note = no; if (no.Length > 0) { scoreView.Update(); return; }
        if (snap != null) scoreView.Pc = string.Join(", ", snap.Hardware.Where(h => h.Type == "Cpu" || h.Type.StartsWith("Gpu")).Take(2).Select(h => Short(h.Name)));
        runScore.Text = "Stop After This Step"; copyScore.ForeColor = Skin.Muted; copyScore.Text = "Copy Result"; bench.Start(r => { try { BeginInvoke((Action)delegate { ScoreDone(r); }); } catch { } }); scoreView.Update();
    }
    void ScoreDone(ScoreResult r)
    {
        runScore.Text = "Run Test"; copyScore.ForeColor = bench.Result != null ? Skin.Text : Skin.Muted;
        if (r != null) { if (TestMode != 0) File.WriteAllText(Path.Combine(Path.GetTempPath(), "pcsh-score.txt"), r.Text(scoreView.Pc)); else if (!double.IsNaN(r.Total)) try { r.Save(); scoreView.Past = ScoreResult.Load(); } catch (Exception e) { scoreView.Note = "The result couldn't be saved: " + e.Message; } } scoreView.Update();
    }

    void NetLoop()
    {
        while (!IsHandleCreated && !closing) Thread.Sleep(50);
        while (!closing)
        {
            NetSample s = null; try { s = net.Read(); } catch { }
            try { BeginInvoke((Action)delegate { net.Apply(s); if (netView.Live && !speed.Running) netView.Update(); }); } catch { return; }
            for (int left = 2000; left > 0 && !closing; left -= 100) { Thread.Sleep(100); if (showing && view == 7 && left <= 1600) break; }
        }
    }
    void HealthLoop()   // sends nothing unless the page is open, here or on a phone
    {
        while (!closing)
        {
            if ((!showing || view != 8) && !PhoneSees(phoneHealthAt)) { Thread.Sleep(200); continue; }
            Stopwatch w = Stopwatch.StartNew(); bool ok = true; try { health.Read(); } catch { ok = false; }
            if (closing) return; try { BeginInvoke((Action)delegate { if (ok) health.Apply(net, netView.Past.LastOrDefault()); if (healthView.Live) healthView.Update(); }); } catch { return; }
            Thread.Sleep(Math.Max(100, 1000 - (int)w.ElapsedMilliseconds));
        }
    }
}
