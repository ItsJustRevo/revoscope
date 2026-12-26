// RevoScope - Windows repair tools: system files, Windows Update and the network.
// The window never runs with administrator rights. A second copy of RevoScope does the work: it only knows the jobs listed here,
// accepts no commands of its own, and sends what the tools print back through a private pipe.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;

class Job { public string Id, Name, About, Time, Warn; public bool CanStop, Restart; }

static class Toolbox
{
    public static readonly Job[] Jobs = {
        new Job { Id = "full", Name = "Full Windows Repair", About = "Repairs Windows' own store of files (DISM), then checks every system file against it (SFC). Start here", Time = "15 to 40 min", CanStop = true },
        new Job { Id = "sfc", Name = "SFC Scan", About = "Checks Windows' system files and replaces damaged ones", Time = "5 to 15 min", CanStop = true },
        new Job { Id = "check", Name = "DISM Check Health", About = "Quick look at whether Windows has already noticed damage", Time = "Seconds", CanStop = true },
        new Job { Id = "scan", Name = "DISM Scan Health", About = "Searches the whole store for damage. Changes nothing", Time = "5 to 10 min", CanStop = true },
        new Job { Id = "restore", Name = "DISM Restore Health", About = "Repairs damage, downloading good files from Windows Update", Time = "10 to 30 min", CanStop = true },
        new Job { Id = "disk", Name = "Check Drive C", About = "Looks for file system errors while Windows keeps running", Time = "1 to 10 min", CanStop = true },
        new Job { Id = "update", Name = "Reset Windows Update", About = "For updates that fail or hang. Starts Windows Update over with fresh folders", Time = "1 min", Warn = "The update history shown in Settings starts over, and waiting updates download again. Installed updates stay. The old folders are kept as a backup." },
        new Job { Id = "renew", Name = "Refresh Connection", About = "Clears saved site addresses and asks the router for a new address", Time = "Seconds", Warn = "You're offline for a few seconds. Don't run it in the middle of a match or call." },
        new Job { Id = "adapter", Name = "Restart Network Adapter", About = "Turns your network adapter off and on again", Time = "10 seconds", Warn = "You're offline for a few seconds. Don't run it if you're using this PC from somewhere else." },
        new Job { Id = "network", Name = "Reset Network Settings", About = "For when nothing else works. Resets Winsock and TCP/IP to how Windows ships", Time = "Seconds, then restart", Restart = true, Warn = "A fixed IP address or DNS server you set yourself is lost, and VPN apps may need reinstalling. Your current settings are shown first so you can save them. Needs a restart." },
        new Job { Id = "point", Name = "Create Restore Point", About = "A snapshot of Windows' settings and drivers to go back to. Make one before bigger changes", Time = "1 min" } };

    static NamedPipeClientStream pipe; static readonly object gate = new object(); static volatile bool stop; static Process child;
    static void Out(string s) { byte[] b = Encoding.UTF8.GetBytes(s); lock (gate) try { if (pipe != null && pipe.IsConnected) pipe.Write(b, 0, b.Length); } catch (IOException) { } catch (InvalidOperationException) { } }   // a closed window doesn't interrupt a repair
    static void Say(string s) { Out(s + "\r\n"); }

    // ---- the copy with administrator rights
    public static int Run(string id, string name)
    {
        try
        {
            pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification); pipe.Connect(10000); byte[] one = new byte[1]; Job job = Jobs.FirstOrDefault(j => j.Id == id);
            if (job != null && job.CanStop) pipe.BeginRead(one, 0, 1, delegate(IAsyncResult r) { try { if (pipe.EndRead(r) == 1 && one[0] == 1) { stop = true; Process c = child; if (c != null) c.Kill(); } } catch (Exception) { } }, null);
            int rc = id.StartsWith("clean:") ? Cleaner.Clean(id.Substring(6).Split(','), true, Say) : id.StartsWith("stale:") ? Stale.Remove(id.Substring(6).Split(','), true, Say) : job == null ? 87 : Do(id); try { pipe.WaitForPipeDrain(); } catch (Exception) { } pipe.Dispose(); return stop ? 1223 : rc;
        }
        catch (Exception e) { Say(e.Message); Win32Exception w = e as Win32Exception; return w != null ? w.NativeErrorCode : 1; }
    }
    static int Do(string id)
    {
        int a, b;
        switch (id)
        {
            case "full": Say("Step 1 of 2: repairing Windows' store of files"); a = Dism("/RestoreHealth"); if (stop) return a; Say(""); Say("Step 2 of 2: checking system files"); b = Exec("sfc.exe", "/scannow", Encoding.Unicode); return a != 0 ? a : b;
            case "sfc": return Exec("sfc.exe", "/scannow", Encoding.Unicode);
            case "check": return Dism("/CheckHealth"); case "scan": return Dism("/ScanHealth"); case "restore": return Dism("/RestoreHealth");
            case "disk": return Exec("chkdsk.exe", Path.GetPathRoot(Environment.SystemDirectory).Substring(0, 2) + " /scan", null);
            case "update": return Update();
            case "renew": Exec("ipconfig.exe", "/flushdns", null); Exec("netsh.exe", "interface ip delete arpcache", null); Exec("ipconfig.exe", "/release", null); a = Exec("ipconfig.exe", "/renew", null); Say(a == 0 ? "Your connection is refreshed." : "Windows reported a problem. That's normal when an adapter isn't plugged in."); return 0;
            case "adapter": return Exec(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -NonInteractive -Command \"$ProgressPreference='SilentlyContinue'; $a=@(Get-NetAdapter -Physical | Where-Object Status -eq 'Up'); if(!$a){'No connected adapter was found.'; exit 1}; foreach($n in $a){'Restarting '+$n.InterfaceDescription; $n | Restart-NetAdapter -Confirm:$false}; Start-Sleep 4; Get-NetAdapter -Physical | ForEach-Object { $_.InterfaceDescription+': '+$_.Status }\"", null);
            case "network": Say("Your settings before the reset:"); Exec("ipconfig.exe", "/all", null); a = Exec("netsh.exe", "winsock reset", null); Exec("netsh.exe", "int ip reset", null); Exec("ipconfig.exe", "/flushdns", null); return a;
            case "point": return Exec(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -NonInteractive -Command \"$ProgressPreference='SilentlyContinue'; try { $b=(Get-ComputerRestorePoint | Measure-Object SequenceNumber -Maximum).Maximum; Checkpoint-Computer -Description 'RevoScope' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop -WarningAction SilentlyContinue; $a=(Get-ComputerRestorePoint | Measure-Object SequenceNumber -Maximum).Maximum; if($a -eq $b){'Windows makes at most one restore point a day this way, and there already is one from the last 24 hours. You can go back to that one.'}else{'The restore point is ready. Windows System Restore on the Undo Changes page takes you back to it.'} } catch { 'No restore point was made: '+$_.Exception.Message; 'System Protection is probably off. Search Start for Create a restore point to turn it on for drive C.'; exit 1 }\"", null);
            default: return 87;
        }
    }
    static int Dism(string what) { return Exec("Dism.exe", "/Online /Cleanup-Image " + what, null); }
    static int Exec(string file, string args, Encoding e)
    {
        if (stop) return 1223; Encoding use = e ?? Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); Say("> " + Path.GetFileName(file) + (file.Contains("powershell") ? "" : " " + args));
        ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, file), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = use, StandardErrorEncoding = use };
        using (Process p = Process.Start(i))
        {
            child = p; if (stop) try { p.Kill(); } catch (Exception) { } Thread t = new Thread(delegate() { Pump(p.StandardError); }) { IsBackground = true }; t.Start(); Pump(p.StandardOutput); t.Join(3000); p.WaitForExit(); child = null; Say(""); return p.ExitCode;
        }
    }
    static void Pump(StreamReader r) { char[] c = new char[2048]; int n; while ((n = r.Read(c, 0, c.Length)) > 0) Out(new string(c, 0, n).Replace("\0", "")); }

    static int Update()
    {
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows); string[] names = { "UsoSvc", "wuauserv", "BITS", "DoSvc", "CryptSvc" }; List<string> back = new List<string>(); int bad = 0;
        try
        {
            foreach (string n in names) try { using (ServiceController s = new ServiceController(n)) { if (s.Status == ServiceControllerStatus.Stopped) continue; back.Add(n); Say("Stopping " + s.DisplayName); s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30)); } } catch (Exception e) { Say("  " + (e.InnerException ?? e).Message); }
            foreach (string d in new[] { win + @"\SoftwareDistribution", Environment.SystemDirectory + @"\catroot2" }) if (!Aside(d)) bad++;
        }
        finally { back.Reverse(); if (!back.Contains("CryptSvc")) back.Insert(0, "CryptSvc"); foreach (string n in back) try { using (ServiceController s = new ServiceController(n)) { if (s.Status == ServiceControllerStatus.Running) continue; Say("Starting " + s.DisplayName); s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30)); } } catch (Exception e) { Say("  " + (e.InnerException ?? e).Message); } }
        try { Exec("UsoClient.exe", "StartScan", null); } catch (Win32Exception) { }
        Say(bad == 0 ? "Windows Update starts fresh. Open Settings, Windows Update and check for updates." : "Some folders were in use and couldn't be reset. Restart your PC and run this again."); return bad == 0 ? 0 : 32;
    }
    static bool Aside(string dir)   // renames a folder instead of deleting it
    {
        if (!Directory.Exists(dir)) return true; string old = dir + ".revoscope"; int left;
        for (int i = 0; i < 5; i++) try { if (Directory.Exists(old)) { Cleaner.Wipe(old, DateTime.MaxValue, out left); Directory.Delete(old, true); } Directory.Move(dir, old); Say("Moved " + dir + " to " + Path.GetFileName(old)); return true; } catch (IOException) { Thread.Sleep(1500); foreach (string n in new[] { "wuauserv", "CryptSvc" }) try { using (ServiceController s = new ServiceController(n)) if (s.Status == ServiceControllerStatus.Running) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10)); } } catch (Exception) { } } catch (UnauthorizedAccessException) { Thread.Sleep(1500); }
        Say("Couldn't move " + dir + ", it's in use"); return false;
    }

    // ---- the window's side: starts the copy, passes on its text and returns its result
    public static int Start(string id, Action<string> text, ref NamedPipeServerStream live, bool admin)
    {
        string name = "RevoScope-" + Guid.NewGuid().ToString("N");
        using (NamedPipeServerStream s = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            IAsyncResult w = s.BeginWaitForConnection(null, null); ProcessStartInfo i = new ProcessStartInfo(Application.ExecutablePath, "--tool " + id + " " + name) { UseShellExecute = true }; if (admin) i.Verb = "runas";
            using (Process p = Process.Start(i))
            {
                while (!w.AsyncWaitHandle.WaitOne(200)) if (p.HasExited) return p.ExitCode; s.EndWaitForConnection(w); live = s; Decoder d = Encoding.UTF8.GetDecoder(); byte[] b = new byte[4096]; char[] c = new char[4096]; int n;
                try { while ((n = s.EndRead(s.BeginRead(b, 0, b.Length, null, null))) > 0) { int m = d.GetChars(b, 0, n, c, 0); text(new string(c, 0, m)); } } catch (IOException) { } live = null; p.WaitForExit(); return p.ExitCode;
            }
        }
    }
}

// shows a console's text, including lines that redraw themselves
class Paper
{
    readonly StringBuilder done = new StringBuilder(), line = new StringBuilder(); bool back; public bool Changed;
    public void Clear() { lock (this) { done.Clear(); line.Clear(); back = false; Changed = true; } }
    public void Add(string s) { lock (this) { foreach (char c in s) { if (c == '\n') { done.Append(line).Append("\r\n"); line.Clear(); back = false; } else if (c == '\r') back = true; else if (c == '\b') { if (line.Length > 0) line.Length--; } else { if (back) { line.Clear(); back = false; } line.Append(c); } } if (done.Length > 400000) done.Remove(0, 100000); Changed = true; } }
    public override string ToString() { lock (this) { Changed = false; return done.ToString() + line; } }
}

partial class Form1
{
    readonly Panel repairPanel = new Panel(); readonly Grid jobGrid = new Grid(); readonly TextBox paper = new TextBox(); readonly Paper sheet = new Paper(); readonly Button runJob = new Button(), stopJob = new Button(), copyJob = new Button(); readonly Label jobNote = new Label(); readonly ContextMenuStrip jobMenu = new ContextMenuStrip();
    string jobPicked = "full", jobText = "Pick a repair, then Run. Windows asks for permission first."; NamedPipeServerStream jobPipe; volatile Job running; DateTime jobStart;

    void BuildRepair()
    {
        Sheet(jobGrid, "Repairs", new[] { "Repair", "What It Does", "Takes" }, new[] { 24, 62, 14 }, delegate(int i) { }, delegate(string k) { jobPicked = k; ShowJobs(); }, jobMenu); jobMenu.Items.Add("Run", null, delegate { RunJob(); }); Dress(jobMenu); jobGrid.Visible = true; jobGrid.Dock = DockStyle.Top; jobGrid.Height = Skin.S(28) + Toolbox.Jobs.Length * Skin.S(25) + Skin.S(4); jobGrid.ScrollBars = ScrollBars.None; jobGrid.CellDoubleClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) RunJob(); };
        paper.Multiline = true; paper.ReadOnly = true; paper.ScrollBars = ScrollBars.Vertical; paper.WordWrap = true; paper.BorderStyle = BorderStyle.None; paper.BackColor = Skin.Panel; paper.ForeColor = Skin.Text; paper.Font = new Font("Consolas", 10f); paper.Dock = DockStyle.Fill; paper.AccessibleName = "Repair output"; paper.HandleCreated += delegate { SetWindowTheme(paper.Handle, "DarkMode_Explorer", null); };
        Panel edge = new Panel { Dock = DockStyle.Fill, BackColor = Skin.Panel, Padding = new Padding(Skin.S(12), Skin.S(10), Skin.S(4), Skin.S(8)) }; edge.Controls.Add(paper); repairPanel.Dock = DockStyle.Fill; repairPanel.Visible = false; repairPanel.BackColor = Skin.Back; repairPanel.Padding = new Padding(0, 0, Skin.S(8), 0); repairPanel.Controls.Add(edge); repairPanel.Controls.Add(jobGrid);
        runJob.Text = "Run"; stopJob.Text = "Stop"; copyJob.Text = "Copy Output"; foreach (Button b in new[] { runJob, stopJob, copyJob }) { b.AutoSize = true; Flat(b); b.Visible = false; } runJob.Click += delegate { RunJob(); }; stopJob.Click += delegate { StopJob(); }; copyJob.Click += delegate { string s = sheet.ToString(); sheet.Changed = true; if (s.Length > 0) try { Clipboard.SetText(s); } catch (System.Runtime.InteropServices.ExternalException) { } };
        jobNote.AutoSize = true; jobNote.Visible = false; jobNote.UseMnemonic = false; jobNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0);
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 200 }; t.Tick += delegate { if (!showing || view != 15) return; if (sheet.Changed) { paper.Text = sheet.ToString(); paper.SelectionStart = paper.TextLength; paper.ScrollToCaret(); } if (running != null) JobState(); }; t.Start();
    }
    void ShowJobs()
    {
        Fill(jobGrid, Toolbox.Jobs.Select(j => j.Id).ToList(), Toolbox.Jobs.Select(j => new[] { j.Name, j.About, j.Time }).ToList(), Toolbox.Jobs.Select(j => false).ToList(), Toolbox.Jobs.Select(j => Wrap(j.About)).ToArray(), -1, jobPicked); JobState();
    }
    void JobState() { Job r = running; runJob.ForeColor = r == null && !changing ? Skin.Text : Skin.Muted; stopJob.ForeColor = r != null && r.CanStop ? Skin.Hot : Skin.Muted; jobNote.ForeColor = Skin.Muted; jobNote.Text = r != null ? r.Name + ", running for " + ((int)(DateTime.Now - jobStart).TotalMinutes) + ":" + (DateTime.Now - jobStart).Seconds.ToString("00") : jobText; }
    void RunJob()
    {
        if (running != null) { Message("Repair", "One repair at a time", running.Name + " is still running."); return; } if (changing) return; Job j = Toolbox.Jobs.FirstOrDefault(x => x.Id == jobPicked); if (j == null) { Message("Repair", "Pick a repair first", "Click one in the list, then Run."); return; }
        if (game != null && j.Id != "check") { Message("Repair", "A game is running", "Repairs slow the PC down and some take you offline. Close the game first."); return; }
        if (j.Warn != null) using (AskDialog d = new AskDialog("Repair", j.Name + "?", j.Warn, "Run")) if (d.ShowDialog(this) != DialogResult.Yes) return; StartJob(j, true);
    }
    void StartJob(Job j, bool admin)
    {
        running = j; jobStart = DateTime.Now; sheet.Clear(); sheet.Add(j.Name + ", " + DateTime.Now.ToString("g") + "\r\n\r\n"); JobState();
        new Thread(delegate()
        {
            string end; bool ok = false; try { int rc = Toolbox.Start(j.Id, sheet.Add, ref jobPipe, admin); ok = rc == 0 || rc == 3010; end = rc == 0 ? j.Name + " finished." + (j.Restart ? " Restart your PC to complete it." : "") : rc == 1223 ? j.Name + " was stopped." : rc == 3010 ? j.Name + " finished. Restart your PC to complete it." : j.Name + " ended with code " + (rc < 0 || rc > 65535 ? "0x" + rc.ToString("X8") : rc.ToString()) + ". The details are below."; }
            catch (Win32Exception e) { end = e.NativeErrorCode == 1223 ? "Windows wasn't given permission, so nothing was changed." : e.Message; } catch (Exception e) { end = e.Message; }
            sheet.Add("\r\n" + end.Replace(" The details are below.", "") + "\r\n"); try { BeginInvoke((Action)delegate { running = null; jobText = end; if (ok && Array.IndexOf(new[] { "full", "sfc", "restore", "update", "network", "point" }, j.Id) >= 0) Note("Repair", j.Id, j.Name, j.Id == "point" ? "Created" : "Finished", null); JobState(); if (!showing || view != 15) tray.ShowBalloonTip(6000, "Repair", end, ToolTipIcon.Info); }); } catch { }
        }) { IsBackground = true }.Start();
    }
    void StopJob() { Job r = running; NamedPipeServerStream s = jobPipe; if (r == null) return; if (!r.CanStop) { Message("Repair", "Let it finish", "Stopping " + r.Name + " halfway could leave things half done. It doesn't take long."); return; } if (s != null) try { s.BeginWrite(new byte[] { 1 }, 0, 1, null, null); } catch (Exception) { } }
    public void TestRepair() { StartJob(Toolbox.Jobs.First(j => j.Id == "check"), false); }   // without rights, so DISM only explains that it needs them
}
