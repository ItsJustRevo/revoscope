// RevoScope - ending and starting programs from the Processes page.
// A program is only ever opened for ending after you confirm it by name. Windows' own vital processes are refused.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Tasks
{
    // ending one of these crashes Windows, signs you out or takes the screen away
    static readonly HashSet<string> Vital = new HashSet<string>(new[] { "system", "registry", "secure system", "memory compression", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost", "logonui", "sihost", "ntoskrnl", "idle" });
    static readonly string[] Guards = { "easyanticheat", "beservice", "battleye", "vgc", "vgtray", "faceit", "anticheat", "randgrid" };

    public static string Plain(string n) { return n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n.Substring(0, n.Length - 4) : n; }
    public static bool IsGuard(string n) { n = n.ToLowerInvariant(); return Guards.Any(g => n.Contains(g)); }
    public static string Refuse(string name)   // why it can't be ended, or null
    {
        string n = Plain(name).ToLowerInvariant(); if (Vital.Contains(n)) return "Windows needs " + Plain(name) + " to run. Ending it could crash or lock up your PC, so RevoScope won't.";
        return n == "revoscope" ? "That's this app. Use Exit under Settings to close it." : n == "revoscope.service" ? "That's the service that reads your sensors. Without it RevoScope has nothing to show." : null;
    }
    public static string Warn(string name, int count, bool isGame)
    {
        string n = Plain(name).ToLowerInvariant(), many = count > 1 ? "This ends all " + count + " of its processes. " : "";
        if (n == "explorer") return "This restarts the taskbar and desktop. Open folder windows close.";
        if (Guards.Any(g => n.Contains(g))) return many + "This looks like part of an anti-cheat. Ending it can close your game or remove you from a match.";
        return many + (isGame ? "The game closes without saving." : "Anything not saved in it is lost.");
    }

    // ends the given processes if they still carry that name; returns the ones Windows didn't allow
    public static List<int> End(string name, IEnumerable<int> ids, out string error)
    {
        List<int> denied = new List<int>(); error = null;
        foreach (int id in ids)
            try { using (Process p = Process.GetProcessById(id)) if (string.Equals(p.ProcessName, Plain(name), StringComparison.OrdinalIgnoreCase)) p.Kill(); }
            catch (ArgumentException) { } catch (InvalidOperationException) { } catch (Win32Exception e) { if (e.NativeErrorCode == 5) denied.Add(id); else error = e.Message; }
        return denied;
    }
    public static List<int> Alive(string name, IEnumerable<int> ids)
    {
        return ids.Where(id => { try { using (Process p = Process.GetProcessById(id)) return string.Equals(p.ProcessName, Plain(name), StringComparison.OrdinalIgnoreCase); } catch { return false; } }).ToList();
    }
    public static void EndAsAdmin(IEnumerable<int> ids)   // Windows asks for permission first
    {
        using (Process p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/F " + string.Join(" ", ids.Select(i => "/PID " + i))) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })) if (p != null) p.WaitForExit(15000);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int QueryDosDevice(string drive, StringBuilder path, int n);
    public static string FileOf(int pid)   // turns \Device\HarddiskVolume3\... into C:\...
    {
        string p = Procs.PathOf(pid); if (string.IsNullOrEmpty(p)) return null;
        foreach (string d in Environment.GetLogicalDrives()) { StringBuilder s = new StringBuilder(260); if (QueryDosDevice(d.Substring(0, 2), s, 260) > 0 && p.StartsWith(s + "\\", StringComparison.OrdinalIgnoreCase)) return d.Substring(0, 2) + p.Substring(s.Length); }
        return null;
    }

    // splits what was typed into a program and its arguments; paths with spaces work without quotes
    public static void Split(string s, out string file, out string args)
    {
        s = Environment.ExpandEnvironmentVariables(s.Trim()); args = "";
        if (s.StartsWith("\"")) { int q = s.IndexOf('"', 1); file = q < 0 ? s.Trim('"') : s.Substring(1, q - 1); if (q > 0) args = s.Substring(q + 1).Trim(); return; }
        if (File.Exists(s) || Directory.Exists(s)) { file = s; return; }
        for (int i = s.LastIndexOf(' '); i > 0; i = s.LastIndexOf(' ', i - 1)) { string a = s.Substring(0, i); if (File.Exists(a) || File.Exists(a + ".exe")) { file = a; args = s.Substring(i + 1).Trim(); return; } }
        int cut = s.IndexOf(' '); file = cut < 0 ? s : s.Substring(0, cut); if (cut > 0) args = s.Substring(cut + 1).Trim();
    }
}

// a small dark dialog; Yes is the action, Cancel is the default
class AskDialog : Form
{
    public AskDialog(string title, string head, string text, string yes)
    {
        Text = title; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f); ClientSize = new Size(Skin.S(440), Skin.S(176));
        Label h = new Label { Text = head, UseMnemonic = false, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 13f), Bounds = new Rectangle(Skin.S(18), Skin.S(16), Skin.S(404), Skin.S(28)) }, t = new Label { Text = text, UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(20), Skin.S(50), Skin.S(402), Skin.S(64)) };
        Button go = new Button { Text = yes, DialogResult = DialogResult.Yes }, no = new Button { Text = yes == null ? "OK" : "Cancel", DialogResult = DialogResult.Cancel }; no.SetBounds(Skin.S(326), Skin.S(128), Skin.S(96), Skin.S(32)); go.SetBounds(Skin.S(202), Skin.S(128), Skin.S(116), Skin.S(32)); go.Visible = yes != null;
        foreach (Button b in new[] { go, no }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; } go.FlatAppearance.BorderColor = Skin.Hot; go.ForeColor = Skin.Hot;
        Controls.AddRange(new Control[] { h, t, no, go }); CancelButton = AcceptButton = no;
    }
}

class NewTaskDialog : Form
{
    readonly TextBox line = new TextBox(); readonly CheckBox admin = new CheckBox(); readonly Label state = new Label();
    public NewTaskDialog()
    {
        Text = "New Task"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f); ClientSize = new Size(Skin.S(500), Skin.S(196));
        Label h = new Label { Text = "Type a program, folder, document or website to open.", ForeColor = Skin.Muted, AutoSize = true, Location = new Point(Skin.S(18), Skin.S(18)) };
        line.SetBounds(Skin.S(20), Skin.S(46), Skin.S(360), Skin.S(26)); line.BackColor = Skin.Panel; line.ForeColor = Skin.Text; line.BorderStyle = BorderStyle.FixedSingle; line.AccessibleName = "Program to open"; line.AutoCompleteMode = AutoCompleteMode.SuggestAppend; line.AutoCompleteSource = AutoCompleteSource.AllSystemSources;
        Button find = new Button { Text = "Browse" }, go = new Button { Text = "Open" }, no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel }; find.SetBounds(Skin.S(390), Skin.S(44), Skin.S(92), Skin.S(30)); go.SetBounds(Skin.S(278), Skin.S(148), Skin.S(98), Skin.S(32)); no.SetBounds(Skin.S(384), Skin.S(148), Skin.S(98), Skin.S(32));
        admin.Text = "Run as Administrator"; admin.AutoSize = true; admin.Location = new Point(Skin.S(20), Skin.S(84)); state.SetBounds(Skin.S(20), Skin.S(114), Skin.S(462), Skin.S(24)); state.ForeColor = Skin.Hot; state.AutoEllipsis = true; state.UseMnemonic = false;
        foreach (Button b in new[] { find, go, no }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; } go.BackColor = Skin.Accent; go.ForeColor = Skin.Back; go.FlatAppearance.BorderColor = Skin.Accent;
        find.Click += delegate { using (OpenFileDialog d = new OpenFileDialog { Filter = "Programs|*.exe;*.bat;*.cmd;*.msc;*.lnk|All files|*.*", Title = "New Task" }) if (d.ShowDialog(this) == DialogResult.OK) line.Text = "\"" + d.FileName + "\""; }; go.Click += delegate { Go(); };
        AcceptButton = go; CancelButton = no; Controls.AddRange(new Control[] { h, line, find, admin, state, go, no });
    }
    void Go()
    {
        if (line.Text.Trim().Length == 0) { state.Text = "Type something to open first."; line.Focus(); return; } string file, args; Tasks.Split(line.Text, out file, out args);
        try { ProcessStartInfo i = new ProcessStartInfo(file, args) { UseShellExecute = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }; if (admin.Checked) i.Verb = "runas"; using (Process.Start(i)) { } DialogResult = DialogResult.OK; }
        catch (Win32Exception e) { state.Text = e.NativeErrorCode == 1223 ? "Windows wasn't given permission, so nothing was opened." : e.NativeErrorCode == 2 ? "Windows can't find \"" + file + "\"." : e.Message; } catch (Exception e) { state.Text = e.Message; }
    }
}

partial class Form1
{
    readonly Button endTask = new Button(), newTask = new Button(); readonly ContextMenuStrip procMenu = new ContextMenuStrip(); readonly AutoResetEvent procNudge = new AutoResetEvent(false); string picked;   // the chosen program by name, because rows change places

    void BuildTasks()
    {
        endTask.Text = "End Task"; newTask.Text = "New Task"; foreach (Button b in new[] { endTask, newTask }) { b.AutoSize = true; Flat(b); b.Visible = false; } endTask.Click += delegate { EndPicked(); }; newTask.Click += delegate { using (NewTaskDialog d = new NewTaskDialog()) if (d.ShowDialog(this) == DialogResult.OK) procNudge.Set(); };
        procGrid.MultiSelect = false; procGrid.CellMouseDown += delegate(object o, DataGridViewCellMouseEventArgs e) { if (e.RowIndex < 0) return; Choose(procGrid.Rows[e.RowIndex].Tag as string); if (e.Button == MouseButtons.Right) procMenu.Show(Cursor.Position); };
        procGrid.KeyUp += delegate(object o, KeyEventArgs e) { if ((e.KeyCode == Keys.Up || e.KeyCode == Keys.Down || e.KeyCode == Keys.PageUp || e.KeyCode == Keys.PageDown || e.KeyCode == Keys.Home || e.KeyCode == Keys.End) && procGrid.CurrentCell != null) Choose(procGrid.Rows[procGrid.CurrentCell.RowIndex].Tag as string); };
        procGrid.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Delete) { EndPicked(); e.Handled = true; } };
        procMenu.ShowImageMargin = false; procMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColors()); procMenu.Items.Add("End Task", null, delegate { EndPicked(); }); procMenu.Items.Add("Open File Location", null, delegate { ShowFile(); }); procMenu.Opening += delegate { procMenu.BackColor = Skin.Panel; foreach (ToolStripItem i in procMenu.Items) { i.BackColor = Skin.Panel; i.ForeColor = Skin.Text; } };
    }
    public void Choose(string name) { picked = name; Mark(); }
    void Mark()   // keeps the marker on the chosen program without moving the list
    {
        int at = -1; if (picked != null) for (int i = 0; i < procGrid.RowCount; i++) if ((string)procGrid.Rows[i].Tag == picked) { at = i; break; }
        if (at < 0) { if (picked != null && !procs.Any(p => p.Name == picked)) picked = null; procGrid.ClearSelection(); } else { if (procGrid.Rows[at].Displayed && (procGrid.CurrentCell == null || procGrid.CurrentCell.RowIndex != at)) procGrid.CurrentCell = procGrid.Rows[at].Cells[0]; if (!procGrid.Rows[at].Selected) { procGrid.ClearSelection(); procGrid.Rows[at].Selected = true; } }
        endTask.ForeColor = at < 0 ? Skin.Muted : Skin.Text;
    }
    void Tell(string head, string text) { using (AskDialog d = new AskDialog("End Task", head, text, null)) d.ShowDialog(this); }
    void EndPicked()
    {
        string name = picked; if (name == null) { Tell("Pick a program first", "Click a program in the list, then End Task."); return; } string shown = Tasks.Plain(name), no = Tasks.Refuse(name); if (no != null) { Tell(shown + " can't be ended", no); return; }
        int[] ids = procs.Where(p => p.Name == name).Select(p => p.Pid).ToArray(); if (ids.Length == 0) return; bool isGame = game != null && ids.Contains(game.Pid);
        using (AskDialog d = new AskDialog("End Task", (shown == "explorer" ? "Restart " : "End ") + shown + "?", Tasks.Warn(name, ids.Length, isGame), shown == "explorer" ? "Restart" : "End Task")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        new Thread(delegate()
        {
            string error; List<int> denied = Tasks.End(name, ids, out error); Thread.Sleep(700); procNudge.Set(); denied = Tasks.Alive(name, denied); bool shell = shown.Equals("explorer", StringComparison.OrdinalIgnoreCase); if (shell) { Thread.Sleep(1500); if (Process.GetProcessesByName("explorer").Length == 0) try { Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")); } catch { } }
            if (denied.Count > 0 || error != null) try { BeginInvoke((Action)delegate { Denied(name, denied, error); }); } catch { }
        }) { IsBackground = true }.Start();
    }
    void Denied(string name, List<int> ids, string error)
    {
        string shown = Tasks.Plain(name); if (ids.Count == 0) { Tell(shown + " didn't end", error); return; }
        using (AskDialog d = new AskDialog("End Task", shown + " needs administrator rights", "It runs with higher rights than RevoScope. Windows can end it if you give permission.", "End as Admin")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        new Thread(delegate()
        {
            string bad = null; try { Tasks.EndAsAdmin(ids); } catch (Win32Exception e) { bad = e.NativeErrorCode == 1223 ? "Windows wasn't given permission, so nothing was ended." : e.Message; } Thread.Sleep(700); procNudge.Set(); if (bad == null && Tasks.Alive(name, ids).Count > 0) bad = "Windows protects it, so it can't be ended, even with administrator rights.";
            if (bad != null) try { BeginInvoke((Action)delegate { Tell(shown + " is still running", bad); }); } catch { }
        }) { IsBackground = true }.Start();
    }
    void ShowFile()
    {
        Proc p = procs.FirstOrDefault(x => x.Name == picked); string f = p == null ? null : Tasks.FileOf(p.Pid); if (f == null || !File.Exists(f)) { Tell("No file to show", "Windows doesn't say where this one is."); return; } try { Process.Start("explorer.exe", "/select,\"" + f + "\""); } catch { }
    }
    public void TestTasks(string file)   // test mode: pictures of the dialogs
    {
        int n = 0; foreach (Form f in new Form[] { new AskDialog("End Task", "End Discord?", Tasks.Warn("Discord.exe", 6, false), "End Task"), new AskDialog("End Task", "lsass can't be ended", Tasks.Refuse("lsass.exe"), null), new NewTaskDialog() }) using (f) { f.Show(this); using (Bitmap b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".task" + n++ + ".png"); } }
        StringBuilder o = new StringBuilder(); foreach (string s in new[] { "notepad", "notepad C:\\a b.txt", "\"C:\\Program Files\\x y.exe\" -a", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\Internet Explorer\\iexplore.exe -k x", "%windir%", "https://github.com" }) { string a, b; Tasks.Split(s, out a, out b); o.AppendLine(s + "  =>  [" + a + "] [" + b + "]"); } foreach (Proc p in procs.Where(x => x.Name == "explorer.exe" || x.Name == "RevoScope.exe").Take(2)) o.AppendLine(p.Name + ": " + Tasks.FileOf(p.Pid)); File.WriteAllText(file + ".tasks.txt", o.ToString());
    }
}
