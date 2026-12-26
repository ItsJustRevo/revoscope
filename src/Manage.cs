// RevoScope - Windows services and the apps that start with Windows.
// Looking needs no special rights. A change that does is made by a second, short-lived copy of RevoScope that Windows asks you about first.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

class Svc { public string Name, Title, About, Maker, File, Startup; public int State, Pid, Start; public bool CanStop; public string Status { get { return State == 4 ? "Running" : State == 1 ? "Stopped" : State == 2 || State == 5 ? "Starting" : State == 3 ? "Stopping" : "Paused"; } } }

static class Svcs
{
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenSCManager(string pc, string db, int access);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr h);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool EnumServicesStatusExW(IntPtr h, int level, int type, int state, IntPtr buf, int size, out int need, out int count, ref int resume, string group);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string s, StringBuilder o, int n, IntPtr z);
    public static string Words(string s) { if (string.IsNullOrEmpty(s) || s[0] != '@') return s ?? ""; StringBuilder b = new StringBuilder(2048); return SHLoadIndirectString(s, b, b.Capacity, IntPtr.Zero) == 0 ? b.ToString() : ""; }

    static readonly Dictionary<string, string[]> about = new Dictionary<string, string[]>(); static readonly Dictionary<string, FileVersionInfo> files = new Dictionary<string, FileVersionInfo>(StringComparer.OrdinalIgnoreCase);
    public static FileVersionInfo Info(string file) { FileVersionInfo v; if (string.IsNullOrEmpty(file)) return null; lock (files) { if (files.TryGetValue(file, out v)) return v; } try { v = File.Exists(file) ? FileVersionInfo.GetVersionInfo(file) : null; } catch { v = null; } lock (files) files[file] = v; return v; }
    public static string Maker(string file) { FileVersionInfo v = Info(file); return v == null || string.IsNullOrWhiteSpace(v.CompanyName) ? "" : v.CompanyName.Trim(); }
    static string FileOf(string image)
    {
        if (string.IsNullOrEmpty(image)) return ""; string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), f, a; if (image.StartsWith("\\??\\")) image = image.Substring(4); if (image.StartsWith("\\SystemRoot", StringComparison.OrdinalIgnoreCase)) image = win + image.Substring(11); else if (image.StartsWith("system32", StringComparison.OrdinalIgnoreCase)) image = win + "\\" + image;
        Tasks.Split(image, out f, out a); return f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || File.Exists(f) ? f : f + ".exe";
    }
    public static List<Svc> Sample()
    {
        List<Svc> all = new List<Svc>(); IntPtr h = OpenSCManager(null, null, 4), b = IntPtr.Zero; if (h == IntPtr.Zero) return all;
        try
        {
            int need, n, resume = 0; EnumServicesStatusExW(h, 0, 0x30, 3, IntPtr.Zero, 0, out need, out n, ref resume, null); int size = need + 16384; b = Marshal.AllocHGlobal(size); resume = 0;
            if (!EnumServicesStatusExW(h, 0, 0x30, 3, b, size, out need, out n, ref resume, null)) return all;
            using (RegistryKey root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                for (int i = 0; i < n; i++)
                {
                    IntPtr p = new IntPtr(b.ToInt64() + i * 56L); Svc s = new Svc { Name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)), Title = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, 8)), State = Marshal.ReadInt32(p, 20), CanStop = (Marshal.ReadInt32(p, 24) & 1) != 0, Pid = Marshal.ReadInt32(p, 44), Startup = "" };
                    using (RegistryKey k = root.OpenSubKey(s.Name))
                        if (k != null)
                        {
                            s.Start = Convert.ToInt32(k.GetValue("Start", 0)); bool late = Convert.ToInt32(k.GetValue("DelayedAutostart", 0)) == 1; s.Startup = s.Start == 2 ? late ? "Automatic (Delayed)" : "Automatic" : s.Start == 3 ? "Manual" : s.Start == 4 ? "Disabled" : "";
                            string[] t; if (!about.TryGetValue(s.Name, out t)) { string f = FileOf(k.GetValue("ImagePath") as string); about[s.Name] = t = new[] { Words(k.GetValue("Description") as string), f, Maker(f) }; } s.About = t[0]; s.File = t[1]; s.Maker = t[2];
                        }
                    all.Add(s);
                }
        }
        finally { Marshal.FreeHGlobal(b); CloseServiceHandle(h); }
        return all;
    }

    // stopping these takes Windows down, signs you out or leaves the PC unprotected
    static readonly HashSet<string> Vital = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RpcSs", "DcomLaunch", "RpcEptMapper", "LSM", "SamSs", "BrokerInfrastructure", "SystemEventsBroker", "Power", "PlugPlay", "gpsvc", "ProfSvc", "UserManager", "CoreMessagingRegistrar", "StateRepository", "Schedule", "EventLog", "CryptSvc", "TrustedInstaller", "Winmgmt", "KeyIso", "VaultSvc", "AppXSvc", "camsvc", "TextInputManagementService" };
    static readonly HashSet<string> Shield = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "WinDefend", "WdNisSvc", "MDCoreSvc", "Sense", "mpssvc", "BFE", "wscsvc", "SecurityHealthService", "webthreatdefsvc" };
    public static string Refuse(string name) { return Vital.Contains(name) ? "Windows needs this service. Stopping or disabling it could crash your PC or stop it from starting." : Shield.Contains(name) ? "It protects your PC. Windows Security is the place to change it." : null; }

    // ---- the copy with administrator rights: does one thing and answers with Windows' error number (0 = done)
    public static int Change(string verb, string name)
    {
        try
        {
            TimeSpan wait = TimeSpan.FromSeconds(30); if (verb != "start" && verb != "manual" && verb != "auto" && verb != "delayed" && Refuse(name) != null && verb != "restart") return 5; if (verb == "restart" && Refuse(name) != null) return 5;
            using (ServiceController s = new ServiceController(name))
            {
                ServiceControllerStatus now = s.Status;
                if (verb == "stop" || verb == "restart")
                {
                    List<string> also = s.DependentServices.Where(d => d.Status == ServiceControllerStatus.Running).Select(d => d.ServiceName).ToList(); if (now != ServiceControllerStatus.Stopped) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, wait); }
                    if (verb == "restart") { s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, wait); foreach (string d in also) try { using (ServiceController x = new ServiceController(d)) { x.Refresh(); if (x.Status == ServiceControllerStatus.Stopped) x.Start(); } } catch (InvalidOperationException) { } }
                }
                else if (verb == "start") { if (now != ServiceControllerStatus.Running) { s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, wait); } }
                else
                {
                    string type = verb == "auto" ? "auto" : verb == "delayed" ? "delayed-auto" : verb == "manual" ? "demand" : verb == "disabled" ? "disabled" : null; if (type == null) return 87;
                    using (Process p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), "config \"" + s.ServiceName + "\" start= " + type) { UseShellExecute = false, CreateNoWindow = true })) { p.WaitForExit(); return p.ExitCode; }
                }
            }
            return 0;
        }
        catch (System.ServiceProcess.TimeoutException) { return 1053; }
        catch (Exception e) { Win32Exception w = e as Win32Exception ?? e.InnerException as Win32Exception; return w != null ? w.NativeErrorCode : 1; }
    }
    public static int AsAdmin(string args) { using (Process p = Process.Start(new ProcessStartInfo(Application.ExecutablePath, args) { UseShellExecute = true, Verb = "runas" })) { p.WaitForExit(); return p.ExitCode; } }
}

class Boot { public string Key, Name, Maker, File, Command, Source, Entry, List; public bool On, Fixed, Machine, Running, Missing; public string Folder; }   // List: Run, Run32, StartupFolder or Store

static class Boots
{
    const string Cur = @"Software\Microsoft\Windows\CurrentVersion\", Approved = Cur + @"Explorer\StartupApproved\", Store = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData", Repo = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
    static RegistryKey Hive(bool machine) { return RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64); }
    static bool IsOn(bool machine, string list, string entry) { using (RegistryKey h = Hive(machine)) using (RegistryKey k = h.OpenSubKey(Approved + list)) { byte[] b = k == null ? null : k.GetValue(entry) as byte[]; return b == null || b.Length == 0 || (b[0] & 1) == 0; } }

    static Boot Make(bool machine, string list, string entry, string command, string file)
    {
        FileVersionInfo v = Svcs.Info(file); string name = null; if (v != null) { name = (v.ProductName ?? "").Trim(); if (name == "" || name.IndexOf("Operating System", StringComparison.OrdinalIgnoreCase) >= 0) name = (v.FileDescription ?? "").Trim(); }
        if (name != null && (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.Equals("Update", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Squirrel", StringComparison.OrdinalIgnoreCase))) name = entry; if (list == "StartupFolder") name = Path.GetFileNameWithoutExtension(entry); if (string.IsNullOrEmpty(name)) name = entry; if (entry.StartsWith(Walls.RunName)) name = entry.Substring(Walls.RunName.Length) + " (Core Wall)";
        return new Boot { Key = (machine ? "M|" : "U|") + list + "|" + entry, Name = name, Entry = entry, List = list, Machine = machine, Command = command, File = file, Maker = Svcs.Maker(file), On = IsOn(machine, list, entry), Missing = !File.Exists(file), Source = list == "StartupFolder" ? "Startup Folder" : machine ? "All Users" : "Your Account" };
    }
    static void Runs(List<Boot> all, bool machine, string list, string path)
    {
        using (RegistryKey h = Hive(machine)) using (RegistryKey k = h.OpenSubKey(path)) if (k != null) foreach (string n in k.GetValueNames()) { string c = k.GetValue(n) as string, f, a; if (string.IsNullOrWhiteSpace(c) || n == "") continue; Tasks.Split(c, out f, out a); if (!File.Exists(f) && File.Exists(f + ".exe")) f += ".exe"; all.Add(Make(machine, list, n, c, f)); }
    }
    public static string Target(string link) { if (!link.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return link; try { Type t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t), l = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { link }); string f = l.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, l, null) as string; Marshal.ReleaseComObject(l); Marshal.ReleaseComObject(sh); return string.IsNullOrEmpty(f) ? link : f; } catch { return link; } }
    static void Links(List<Boot> all, bool machine, Environment.SpecialFolder where)
    {
        string d = Environment.GetFolderPath(where); if (d == "" || !Directory.Exists(d)) return; foreach (string f in Directory.GetFiles(d)) if (!Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) all.Add(Make(machine, "StartupFolder", Path.GetFileName(f), f, Target(f)));
    }
    public static string[] StoreName(string full, string plain)   // the name and publisher the Store shows, or a readable guess
    {
        string[] r = { "", "" };
        try
        {
            using (RegistryKey h = Hive(false)) using (RegistryKey p = h.OpenSubKey(Repo + "\\" + full))
                if (p != null)
                {
                    r[0] = Res(p.GetValue("DisplayName") as string, full, plain);
                    string dir = p.GetValue("PackageRootFolder") as string, xml = dir == null ? null : Path.Combine(dir, "AppxManifest.xml"); if (xml != null && File.Exists(xml)) { string t = File.ReadAllText(xml); System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(t, "<PublisherDisplayName>([^<]*)<"); if (m.Success) r[1] = Res(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), full, plain); if (r[0] == "") { m = System.Text.RegularExpressions.Regex.Match(t, "<DisplayName>([^<]*)<"); if (m.Success) r[0] = Res(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), full, plain); } }
                }
        }
        catch (Exception) { }
        if (r[0] == "") { r[0] = plain.Substring(plain.IndexOf('.') + 1); if (r[0] == "") r[0] = plain; } return r;
    }
    static string Res(string s, string full, string plain)
    {
        if (string.IsNullOrEmpty(s)) return ""; if (s[0] == '@') s = Svcs.Words(s); if (!s.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return s.Trim(); string k = s.Substring(12);
        string[] tries = k.StartsWith("//") ? new[] { s } : k.StartsWith("/") ? new[] { "ms-resource://" + plain + k } : new[] { "ms-resource://" + plain + "/Resources/" + k, "ms-resource://" + plain + "/" + k }; foreach (string t in tries) { string w = Svcs.Words("@{" + full + "?" + t + "}"); if (w != "" && !w.StartsWith("ms-resource")) return w.Trim(); } return "";
    }
    static void Stores(List<Boot> all)
    {
        using (RegistryKey h = Hive(false)) using (RegistryKey k = h.OpenSubKey(Store)) using (RegistryKey repo = h.OpenSubKey(Repo))
        {
            if (k == null || repo == null) return; string[] packs = repo.GetSubKeyNames();
            foreach (string fam in k.GetSubKeyNames()) using (RegistryKey f = k.OpenSubKey(fam)) foreach (string task in f.GetSubKeyNames()) using (RegistryKey t = f.OpenSubKey(task))
            {
                object s = t.GetValue("State"); int cut = fam.LastIndexOf('_'); if (!(s is int) || cut < 0 || t.GetValue("UserEnabledStartupOnce") == null) continue; string full = packs.LastOrDefault(x => x.StartsWith(fam.Substring(0, cut) + "_", StringComparison.OrdinalIgnoreCase) && x.EndsWith("_" + fam.Substring(cut + 1), StringComparison.OrdinalIgnoreCase)); if (full == null) continue;   // left over from a removed app
                using (RegistryKey p = repo.OpenSubKey(full)) { string name = StoreName(full, fam.Substring(0, cut))[0], dir = p.GetValue("PackageRootFolder") as string ?? ""; int v = (int)s; all.Add(new Boot { Key = "S|" + fam + "|" + task, Name = name, Entry = fam + "\\" + task, List = "Store", Command = full, File = "", Folder = dir, Maker = fam.StartsWith("Microsoft") ? "Microsoft Corporation" : "", On = v == 2 || v == 4, Fixed = v == 3 || v == 4, Source = "Store App" }); }
            }
        }
    }
    public static List<Boot> Sample(List<Proc> procs)
    {
        List<Boot> all = new List<Boot>(); Runs(all, false, "Run", Cur + "Run"); Runs(all, true, "Run", Cur + "Run"); Runs(all, true, "Run32", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"); Links(all, false, Environment.SpecialFolder.Startup); Links(all, true, Environment.SpecialFolder.CommonStartup); try { Stores(all); } catch (Exception) { }
        List<string> live = procs.Select(p => Procs.PathOf(p.Pid)).Where(p => !string.IsNullOrEmpty(p)).ToList(); string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (Boot b in all)
        {
            string dir = b.Folder; if (string.IsNullOrEmpty(dir)) { if (b.File.Length < 4 || b.Missing) continue; string file = b.File.Substring(2); b.Running = live.Any(p => p.EndsWith(file, StringComparison.OrdinalIgnoreCase)); if (b.Running || b.File.StartsWith(win, StringComparison.OrdinalIgnoreCase)) continue; dir = Path.GetDirectoryName(b.File); }
            if (dir.Length > 6) { string part = dir.Substring(2).TrimEnd('\\') + "\\"; b.Running = live.Any(p => p.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0); }   // many are started by a small launcher next to the real program
        }
        return all;
    }

    // writes the same switch Task Manager does; the app's own entry stays as it is
    public static int Set(bool machine, string list, string entry, bool on)
    {
        try
        {
            if (list == "Store") { using (RegistryKey h = Hive(false)) using (RegistryKey k = h.OpenSubKey(Store + "\\" + entry, true)) { if (k == null) return 2; k.SetValue("State", on ? 2 : 1, RegistryValueKind.DWord); if (on) k.SetValue("UserEnabledStartupOnce", 1, RegistryValueKind.DWord); else k.SetValue("LastDisabledTime", (int)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds, RegistryValueKind.DWord); return 0; } }
            if (list != "Run" && list != "Run32" && list != "StartupFolder") return 87; byte[] b = new byte[12]; b[0] = (byte)(on ? 2 : 3); if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
            using (RegistryKey h = Hive(machine)) using (RegistryKey k = h.CreateSubKey(Approved + list)) k.SetValue(entry, b, RegistryValueKind.Binary); return 0;
        }
        catch (UnauthorizedAccessException) { return 5; } catch (System.Security.SecurityException) { return 5; } catch (IOException) { return 1; }
    }
}

partial class Form1
{
    readonly Grid svcGrid = new Grid(), bootGrid = new Grid(); readonly Pick svcBox = new Pick(); readonly Button svcStart = new Button(), svcStop = new Button(), svcRestart = new Button(), svcType = new Button(), bootSwitch = new Button(), bootFile = new Button();
    readonly ContextMenuStrip svcMenu = new ContextMenuStrip(), typeMenu = new ContextMenuStrip(), bootMenu = new ContextMenuStrip(); readonly Label bootNote = new Label(); List<Svc> svcs = new List<Svc>(); List<Boot> boots = new List<Boot>(); int svcSort = 0, bootSort = 2; string svcPicked, bootPicked; bool changing;

    void Sheet(Grid g, string name, string[] cols, int[] wide, Action<int> sort, Action<string> pick, ContextMenuStrip menu)
    {
        Table(g, name); g.ShowCellToolTips = true; for (int i = 0; i < cols.Length; i++) g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = cols[i], SortMode = DataGridViewColumnSortMode.Programmatic, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = wide[i] });
        g.ColumnHeaderMouseClick += delegate(object o, DataGridViewCellMouseEventArgs e) { sort(e.ColumnIndex); }; g.CellMouseDown += delegate(object o, DataGridViewCellMouseEventArgs e) { if (e.RowIndex < 0) return; pick(g.Rows[e.RowIndex].Tag as string); if (e.Button == MouseButtons.Right) menu.Show(Cursor.Position); };
        g.KeyUp += delegate(object o, KeyEventArgs e) { if (g.CurrentCell != null && !e.Control && e.KeyCode != Keys.ControlKey && e.KeyCode != Keys.Enter) pick(g.Rows[g.CurrentCell.RowIndex].Tag as string); };
    }
    static void Fill(Grid g, List<string> keys, List<string[]> rows, List<bool> dim, string[] tips, int sort, string picked)
    {
        if (g.RowCount != rows.Count) g.RowCount = rows.Count; int at = -1;
        for (int i = 0; i < rows.Count; i++) { DataGridViewRow r = g.Rows[i]; r.Tag = keys[i]; if (keys[i] == picked) at = i; for (int k = 0; k < rows[i].Length; k++) { if (!Equals(r.Cells[k].Value, rows[i][k])) r.Cells[k].Value = rows[i][k]; r.Cells[k].Style.ForeColor = dim[i] ? Skin.Muted : Skin.Text; } if (r.Cells[0].ToolTipText != tips[i]) r.Cells[0].ToolTipText = r.Cells[1].ToolTipText = tips[i]; }
        for (int i = 0; i < g.ColumnCount; i++) g.Columns[i].HeaderCell.Style.ForeColor = i == sort ? Skin.Accent : Skin.Muted;
        if (at < 0) { g.ClearSelection(); return; } if (g.Rows[at].Displayed && (g.CurrentCell == null || g.CurrentCell.RowIndex != at)) g.CurrentCell = g.Rows[at].Cells[0]; if (!g.Rows[at].Selected) { g.ClearSelection(); g.Rows[at].Selected = true; }
    }
    static void Dress(ContextMenuStrip m) { m.ShowImageMargin = false; m.Renderer = new ToolStripProfessionalRenderer(new MenuColors()); m.Opening += delegate { m.BackColor = Skin.Panel; foreach (ToolStripItem i in m.Items) { i.BackColor = Skin.Panel; i.ForeColor = Skin.Text; } }; }
    static string Wrap(string s) { if (string.IsNullOrEmpty(s)) return ""; StringBuilder b = new StringBuilder(); int n = 0; foreach (string w in s.Split(' ')) { if (n + w.Length > 80) { b.Append("\n"); n = 0; } b.Append(w + " "); n += w.Length + 1; } return b.ToString().TrimEnd(); }

    void BuildManage()
    {
        Sheet(svcGrid, "Windows services", new[] { "Service", "What It Does", "Status", "Startup", "Publisher" }, new[] { 27, 40, 9, 15, 17 }, delegate(int i) { svcSort = i; ShowSvcs(); }, delegate(string k) { svcPicked = k; ShowSvcs(); }, svcMenu);
        Sheet(bootGrid, "Startup apps", new[] { "App", "Publisher", "At Startup", "Right Now", "Set Up For" }, new[] { 32, 26, 14, 14, 14 }, delegate(int i) { bootSort = i; ShowBoots(); }, delegate(string k) { bootPicked = k; ShowBoots(); }, bootMenu);
        svcStart.Text = "Start"; svcStop.Text = "Stop"; svcRestart.Text = "Restart"; svcType.Text = "Startup Type"; bootSwitch.Text = "Disable"; bootFile.Text = "Open File Location"; foreach (Button b in new[] { svcStart, svcStop, svcRestart, svcType, bootSwitch, bootFile }) { b.AutoSize = true; Flat(b); b.Visible = false; }
        Drop(svcBox, "Which services to show", new[] { "Show - Everything", "Show - Running", "Show - Not Microsoft" }, Skin.S(180)); svcBox.Visible = false; svcBox.SelectedIndex = 0; svcBox.SelectedIndexChanged += delegate { ShowSvcs(); };
        svcStart.Click += delegate { ChangeSvc("start"); }; svcStop.Click += delegate { ChangeSvc("stop"); }; svcRestart.Click += delegate { ChangeSvc("restart"); }; svcType.Click += delegate { typeMenu.Show(svcType, new Point(0, svcType.Height)); }; bootSwitch.Click += delegate { SwitchBoot(); }; bootFile.Click += delegate { BootFile(); };
        svcMenu.Items.Add("Start", null, delegate { ChangeSvc("start"); }); svcMenu.Items.Add("Stop", null, delegate { ChangeSvc("stop"); }); svcMenu.Items.Add("Restart", null, delegate { ChangeSvc("restart"); }); svcMenu.Items.Add("Open File Location", null, delegate { Svc s = svcs.FirstOrDefault(x => x.Name == svcPicked); if (s != null) Reveal(s.File); });
        typeMenu.Items.Add("Automatic", null, delegate { ChangeSvc("auto"); }); typeMenu.Items.Add("Automatic (Delayed)", null, delegate { ChangeSvc("delayed"); }); typeMenu.Items.Add("Manual", null, delegate { ChangeSvc("manual"); }); typeMenu.Items.Add("Disabled", null, delegate { ChangeSvc("disabled"); });
        bootMenu.Items.Add("Enable or Disable", null, delegate { SwitchBoot(); }); bootMenu.Items.Add("Open File Location", null, delegate { BootFile(); }); Dress(svcMenu); Dress(typeMenu); Dress(bootMenu); bootMenu.Opening += delegate { bootMenu.Items[0].Text = bootSwitch.Text; };
        bootNote.AutoSize = true; bootNote.Visible = false; bootNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0);
    }
    void ManageView(int v)
    {
        svcGrid.Visible = v == 11; bootGrid.Visible = v == 12; svcBox.Visible = svcStart.Visible = svcStop.Visible = svcRestart.Visible = svcType.Visible = v == 11; bootSwitch.Visible = bootFile.Visible = bootNote.Visible = v == 12; if (v == 11) ShowSvcs(); if (v == 12) ShowBoots(); if (v > 10) procNudge.Set();
    }
    void Message(string title, string head, string text) { using (AskDialog d = new AskDialog(title, head, text, null)) d.ShowDialog(this); }
    void Reveal(string f) { if (string.IsNullOrEmpty(f) || !File.Exists(f)) { Message("Open File Location", "No file to show", "The file isn't there, or Windows doesn't say where it is."); return; } try { Process.Start("explorer.exe", "/select,\"" + f + "\""); } catch { } }

    // ---- services
    void ShowSvcs()
    {
        StringComparer c = StringComparer.OrdinalIgnoreCase; IEnumerable<Svc> q = svcs; int mode = svcBox.SelectedIndex; if (mode == 1) q = q.Where(s => s.State != 1); else if (mode == 2) q = q.Where(s => (s.Maker ?? "").IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) < 0);
        string want = view == 11 ? find.Text.Trim() : ""; if (want != "") q = q.Where(s => (s.Title + "\n" + s.Name + "\n" + s.About + "\n" + s.Maker).IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
        List<Svc> l = (svcSort == 1 ? q.OrderBy(s => string.IsNullOrEmpty(s.About)).ThenBy(s => s.About, c) : svcSort == 2 ? q.OrderBy(s => s.Status, c).ThenBy(s => s.Title, c) : svcSort == 3 ? q.OrderBy(s => s.Startup, c).ThenBy(s => s.Title, c) : svcSort == 4 ? q.OrderBy(s => string.IsNullOrEmpty(s.Maker)).ThenBy(s => s.Maker, c).ThenBy(s => s.Title, c) : q.OrderBy(s => s.Title, c)).ToList();
        Fill(svcGrid, l.Select(s => s.Name).ToList(), l.Select(s => new[] { s.Title, s.About, s.Status, s.Startup, s.Maker }).ToList(), l.Select(s => s.State == 1).ToList(), l.Select(s => Wrap(s.About) + (string.IsNullOrEmpty(s.About) ? "" : "\n\n") + s.Name + (s.Pid > 0 ? ", process " + s.Pid : "") + "\n" + s.File).ToArray(), svcSort, svcPicked);
        Svc p = svcs.FirstOrDefault(s => s.Name == svcPicked); svcStart.ForeColor = p != null && p.State == 1 && p.Start != 4 ? Skin.Text : Skin.Muted; svcStop.ForeColor = svcRestart.ForeColor = p != null && p.State == 4 && p.CanStop ? Skin.Text : Skin.Muted; svcType.ForeColor = p != null ? Skin.Text : Skin.Muted; if (changing) svcStart.ForeColor = svcStop.ForeColor = svcRestart.ForeColor = svcType.ForeColor = Skin.Muted;
    }
    void ChangeSvc(string verb)
    {
        if (changing) return; Svc s = svcs.FirstOrDefault(x => x.Name == svcPicked); if (s == null) { Message("Services", "Pick a service first", "Click a service in the list, then choose what to do with it."); return; }
        bool stops = verb == "stop" || verb == "restart", off = verb == "disabled"; string no = stops || off ? Svcs.Refuse(s.Name) : null; if (no != null) { Message("Services", s.Title + " stays on", no); return; }
        if (verb == "start" && s.State != 1 || stops && s.State == 1) { Message("Services", s.Title + (s.State == 1 ? " isn't running" : " is already running"), s.State == 1 ? "There's nothing to stop. Use Start to run it." : "Use Restart to start it fresh."); return; } if (verb == "start" && s.Start == 4) { Message("Services", s.Title + " is disabled", "Set its Startup Type to Manual or Automatic first, then start it."); return; } if (stops && !s.CanStop) { Message("Services", s.Title + " can't be stopped", "Windows says this service doesn't accept being stopped."); return; }
        if (stops || off)
        {
            string text = off ? "It won't start again, even when an app needs it, until you change this back." : verb == "stop" ? "Apps that rely on it may stop working until it runs again." : "It's off for a moment while it restarts."; if (s.Name == "PCSensorHub") text = off ? "RevoScope won't have any readings after the next restart." : "RevoScope loses its readings until this service runs again."; if (Tasks.IsGuard(s.Name)) text = "This looks like part of an anti-cheat. Changing it can close your game or keep it from starting.";
            if (stops) try { using (ServiceController k = new ServiceController(s.Name)) { string[] d = k.DependentServices.Where(x => x.Status == ServiceControllerStatus.Running).Select(x => x.DisplayName).ToArray(); if (d.Length > 0) text += (verb == "stop" ? " Also stops: " : " Also restarts: ") + string.Join(", ", d.Take(3)) + (d.Length > 3 ? " and " + (d.Length - 3) + " more." : "."); } } catch (InvalidOperationException) { }
            using (AskDialog a = new AskDialog("Services", (off ? "Disable " : verb == "stop" ? "Stop " : "Restart ") + s.Title + "?", text, off ? "Disable" : verb == "stop" ? "Stop" : "Restart")) if (a.ShowDialog(this) != DialogResult.Yes) return;
        }
        string title = s.Title, startup = s.Startup, old = Verb(s); Admin("Services", "--service " + verb + " \"" + s.Name + "\"", title + (verb == "start" ? " didn't start" : verb == "stop" ? " didn't stop" : verb == "restart" ? " didn't restart" : " wasn't changed"), delegate { NoteSvc(s, verb, startup, old); });
    }
    void Admin(string title, string args, string failed, Action done)   // Windows asks for permission, the change happens off the window's thread
    {
        changing = true; if (view == 11) ShowSvcs();
        new Thread(delegate()
        {
            string bad = null; try { int rc = Svcs.AsAdmin(args); if (rc != 0) bad = rc == 5 ? "Windows protects it, so it can't be changed, even with administrator rights." : rc == 1053 ? "It didn't answer within 30 seconds. It may still finish, so check its status in a moment." : new Win32Exception(rc).Message; } catch (Win32Exception e) { bad = e.NativeErrorCode == 1223 ? "Windows wasn't given permission, so nothing was changed." : e.Message; } catch (Exception e) { bad = e.Message; }
            try { BeginInvoke((Action)delegate { changing = false; procNudge.Set(); if (view == 16) LoadTweaks(); if (bad == null && done != null) done(); if (view == 18) ShowUndo(); if (view == 11) ShowSvcs(); if (bad != null) Message(title, failed, bad); }); } catch { }
        }) { IsBackground = true }.Start();
    }

    // ---- startup apps
    void ShowBoots()
    {
        StringComparer c = StringComparer.OrdinalIgnoreCase; IEnumerable<Boot> q = boots; string want = view == 12 ? find.Text.Trim() : ""; if (want != "") q = q.Where(b => (b.Name + "\n" + b.Entry + "\n" + b.Maker).IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
        List<Boot> l = (bootSort == 1 ? q.OrderBy(b => b.Maker == "").ThenBy(b => b.Maker, c) : bootSort == 2 ? q.OrderBy(b => !b.On).ThenBy(b => b.Name, c) : bootSort == 3 ? q.OrderBy(b => !b.Running).ThenBy(b => b.Name, c) : bootSort == 4 ? q.OrderBy(b => b.Source, c).ThenBy(b => b.Name, c) : q.OrderBy(b => b.Name, c)).ToList();
        Fill(bootGrid, l.Select(b => b.Key).ToList(), l.Select(b => new[] { b.Name, b.Maker, b.On ? "Enabled" : "Disabled", b.Missing ? "File Missing" : b.Running ? "Running" : "Not Running", b.Source }).ToList(), l.Select(b => !b.On).ToList(), l.Select(b => b.Entry + "\n" + b.Command).ToArray(), bootSort, bootPicked);
        Boot p = boots.FirstOrDefault(b => b.Key == bootPicked); bootSwitch.Text = p != null && !p.On ? "Enable" : "Disable"; bootSwitch.ForeColor = p == null || p.Fixed ? Skin.Muted : Skin.Text; bootFile.ForeColor = p == null ? Skin.Muted : Skin.Text; int on = boots.Count(b => b.On); bootNote.ForeColor = Skin.Muted; bootNote.Text = boots.Count == 0 ? "Reading..." : on + " of " + boots.Count + " start with Windows";
    }
    void SwitchBoot()
    {
        if (changing) return; Boot b = boots.FirstOrDefault(x => x.Key == bootPicked); if (b == null) { Message("Startup Apps", "Pick an app first", "Click an app in the list, then Enable or Disable."); return; } if (b.Fixed) { Message("Startup Apps", b.Name + " can't be changed", "Your organization or a Windows policy controls this one."); return; }
        bool was = b.On; string id = (b.Machine ? "M|" : "U|") + b.List + "|" + b.Entry; Action note = delegate { Note("Startup App", id, b.Name, was ? "Enabled to Disabled" : "Disabled to Enabled", was ? "on" : "off"); }; if (b.Machine) { Admin("Startup Apps", "--startup " + b.List + " " + (b.On ? "off" : "on") + " \"" + b.Entry + "\"", b.Name + " wasn't changed", note); return; }
        int rc = Boots.Set(false, b.List, b.Entry, !b.On); if (rc == 0) { note(); b.On = !b.On; ShowBoots(); procNudge.Set(); } else Message("Startup Apps", b.Name + " wasn't changed", new Win32Exception(rc).Message);
    }
    void BootFile() { Boot b = boots.FirstOrDefault(x => x.Key == bootPicked); if (b == null) return; if (b.List == "Store" && Directory.Exists(b.Folder)) { try { Process.Start("explorer.exe", "\"" + b.Folder + "\""); } catch { } } else Reveal(b.File); }
    public void TestPick() { if (view == 11) { svcPicked = "Spooler"; ShowSvcs(); } else if (boots.Count > 0) { bootPicked = boots[0].Key; ShowBoots(); } }
}
