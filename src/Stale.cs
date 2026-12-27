// RevoScope - entries that point to something that's gone: startup entries, scheduled tasks, shortcuts, apps whose uninstaller is missing,
// driver versions nothing uses anymore, and devices that are no longer connected (Ghosts.cs). Something counts as gone only when its drive is there and its folder can be looked into.
// The copy with administrator rights gets no paths. It makes this same list itself and removes only what it finds stale again.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

class Dead { public string Id, Kind, Name, Points, Key, Sub, Value; public bool On = true, Admin, Machine, Wide; public long Size; public string[] Ids; }

static class Stale
{
    static readonly string Home = Path.GetDirectoryName(Session.Folder); const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Un = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
    static string Hash(string s) { using (SHA1 h = SHA1.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s)), 0, 6).Replace("-", "").ToLowerInvariant(); }
    public static bool Gone(string p)
    {
        try
        {
            if (string.IsNullOrEmpty(p)) return false; p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')).TrimEnd('\\'); if (p.Length < 4 || p[1] != ':' || p[2] != '\\' || p.IndexOf("\\Program Files\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0 || p.IndexOf("\\Sysnative\\", StringComparison.OrdinalIgnoreCase) >= 0 || p.Contains("%")) return false; string root = p.Substring(0, 3);
            if (new DriveInfo(root).DriveType != DriveType.Fixed || !Directory.Exists(root) || File.Exists(p) || Directory.Exists(p) || File.Exists(p + ".exe")) return false; int s = p.IndexOf("\\System32\\", StringComparison.OrdinalIgnoreCase); if (s > 0 && File.Exists(p.Substring(0, s) + "\\SysWOW64\\" + p.Substring(s + 10))) return false;
            string up = Path.GetDirectoryName(p); while (!Directory.Exists(up)) up = Path.GetDirectoryName(up); Directory.EnumerateFileSystemEntries(up).Any(); return true;   // a folder it isn't allowed to look into throws, and then it's not called gone
        }
        catch (Exception) { return false; }
    }

    public static List<Dead> Find()
    {
        List<Dead> l = new List<Dead>(); Action<Dead> add = delegate(Dead d) { d.Id = Hash(d.Key); if (!l.Any(x => x.Id == d.Id)) l.Add(d); };
        try { foreach (Boot b in Boots.Sample(new List<Proc>())) if ((b.List == "Run" || b.List == "Run32") && Gone(b.File)) add(new Dead { Key = "run|" + b.Key, Kind = "Startup entry", Name = b.Name, Points = b.File, Machine = b.Machine, Admin = b.Machine, Wide = b.List == "Run32", Sub = Run, Value = b.Entry }); } catch (Exception) { }
        try { Tasks_(l, add); } catch (Exception) { }
        foreach (string s in Leftovers.AllLinks()) { string t = Boots.Target(s); if (t != s && Gone(t)) add(new Dead { Key = "link|" + s, Kind = "Shortcut", Name = Path.GetFileNameWithoutExtension(s), Points = t, Sub = s }); }
        try { foreach (Soft s in Softs.Desktop()) { if (s.Code != "") continue; string f, a; Tasks.Split(s.Remove, out f, out a); if (!Gone(f) || s.Folder != "" && !Gone(s.Folder)) continue; string[] k = s.Key.Split(new[] { '|' }, 3); add(new Dead { Key = "app|" + s.Key, Kind = "App entry", Name = s.Name, Points = f, Machine = k[0] == "LocalMachine", Admin = k[0] == "LocalMachine", Wide = k[1] == "Registry32", Sub = Un + k[2] }); } } catch (Exception) { }
        try { Drivers_(add); } catch (Exception) { }
        try { foreach (Ghost g in Ghosts.Find(false)) add(new Dead { Key = "device|" + g.Box + "|" + string.Join("|", g.Ids), Kind = g.Here ? "Old device entries" : "Disconnected device", Name = g.Name, Points = Ghosts.Say(g), On = false, Admin = true, Machine = true, Ids = g.Ids.ToArray() }); } catch (Exception) { } return l;   // the key holds every entry, so nothing is removed if the device changed since the list was shown
    }
    static void Tasks_(List<Dead> l, Action<Dead> add)
    {
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); s.Connect(); Stack<dynamic> todo = new Stack<dynamic>(); todo.Push(s.GetFolder("\\"));
        while (todo.Count > 0)
        {
            dynamic f = todo.Pop(); foreach (dynamic x in f.GetFolders(0)) if (!((string)x.Path).StartsWith("\\Microsoft", StringComparison.OrdinalIgnoreCase)) todo.Push(x);
            foreach (dynamic t in f.GetTasks(1)) try { string first = null; bool all = true; foreach (dynamic a in t.Definition.Actions) { string p = (int)a.Type == 0 ? (string)a.Path : null; if (!Gone(p)) { all = false; break; } first = first ?? p; } if (all && first != null) add(new Dead { Key = "task|" + (string)t.Path + "|" + first, Kind = "Scheduled task", Name = (string)t.Name, Points = first, Admin = true, Machine = true, Sub = (string)t.Path }); } catch (Exception) { }
        }
    }
    class Pack { public string Oem, Name, Maker, Dir; public Guid Class; public DateTime Date; public bool Used; public string Version; }
    static void Drivers_(Action<Dead> add)
    {
        List<Pack> all = new List<Pack>(); HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (RegistryKey c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class")) foreach (string g in c.GetSubKeyNames()) try { using (RegistryKey k = c.OpenSubKey(g)) foreach (string n in k.GetSubKeyNames()) try { using (RegistryKey d = k.OpenSubKey(n)) { string i = d.GetValue("InfPath") as string; if (i != null) used.Add(i); } } catch (System.Security.SecurityException) { } } catch (System.Security.SecurityException) { } if (used.Count < 5) return;
        using (RegistryKey i = Registry.LocalMachine.OpenSubKey(@"SYSTEM\DriverDatabase\DriverInfFiles")) using (RegistryKey q = Registry.LocalMachine.OpenSubKey(@"SYSTEM\DriverDatabase\DriverPackages"))
        {
            if (i == null || q == null) return; foreach (string oem in i.GetSubKeyNames().Where(x => x.StartsWith("oem", StringComparison.OrdinalIgnoreCase))) using (RegistryKey k = i.OpenSubKey(oem)) { string[] dirs = k.GetValue("") as string[]; if (dirs == null || dirs.Length != 1) continue; using (RegistryKey p = q.OpenSubKey(dirs[0])) { byte[] v = p == null ? null : p.GetValue("Version") as byte[]; if (v == null || v.Length < 40) continue; all.Add(new Pack { Oem = oem, Dir = dirs[0], Name = (p.GetValue("InfName") as string ?? "").ToLowerInvariant(), Maker = p.GetValue("Provider") as string ?? "", Class = new Guid(v.Skip(8).Take(16).ToArray()), Date = DateTime.FromFileTimeUtc(BitConverter.ToInt64(v, 24)), Version = BitConverter.ToUInt16(v, 38) + "." + BitConverter.ToUInt16(v, 36) + "." + BitConverter.ToUInt16(v, 34) + "." + BitConverter.ToUInt16(v, 32), Used = used.Contains(oem) }); } }
        }
        Guid ext = new Guid("e2f84ce7-8efa-411c-aa69-97454ca4cb57"), print = new Guid("4d36e979-e325-11ce-bfc1-08002be10318"); string store = Path.Combine(Environment.SystemDirectory, @"DriverStore\FileRepository");
        foreach (Pack p in all) if (!p.Used && p.Name != "" && p.Class != ext && p.Class != print) { Pack now = all.FirstOrDefault(x => x.Used && x.Name == p.Name && x.Maker == p.Maker && x.Class == p.Class && x.Date > p.Date && new Version(x.Version) > new Version(p.Version)); if (now == null) continue; long size = 0; try { size = new DirectoryInfo(Path.Combine(store, p.Dir)).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch (Exception) { } add(new Dead { Key = "driver|" + p.Oem + "|" + p.Dir, Kind = "Old driver", Name = p.Maker + " " + p.Name + " " + p.Version, Points = "Replaced by " + now.Version + " from " + now.Date.ToShortDateString(), On = false, Admin = true, Machine = true, Sub = p.Oem, Size = size }); }
    }

    // ---- removing. Everything is saved first, and without a saved copy nothing is removed
    static int Go(string exe, string args, bool admin) { ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args); if (admin) { i.UseShellExecute = true; i.Verb = "runas"; i.WindowStyle = ProcessWindowStyle.Hidden; } else { i.UseShellExecute = false; i.CreateNoWindow = true; } using (Process p = Process.Start(i)) { p.WaitForExit(); return p.ExitCode; } }
    static string Quote(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }
    static string Line(string name, object v, RegistryValueKind k) { return Quote(name) + "=" + (k == RegistryValueKind.String && ((string)v).IndexOfAny(new[] { '\r', '\n' }) < 0 ? Quote((string)v) : "hex(" + (k == RegistryValueKind.ExpandString ? "2" : "1") + "):" + BitConverter.ToString(Encoding.Unicode.GetBytes((string)v + "\0")).Replace("-", ",").ToLowerInvariant()); }
    static string Fresh(string kind, Dead d) { string f = Path.Combine(Home, kind, DateTime.Now.ToString("yyyy-MM-dd HHmmss") + " " + d.Id); Directory.CreateDirectory(f); return f; }
    static string Drop(Dead d)   // returns how to put it back
    {
        string side = d.Machine ? "HKLM\\" : "HKCU\\", file = "1" + (d.Machine ? " all users" : " you") + (d.Wide ? " 32" : "") + ".reg";
        if (d.Kind == "Startup entry") using (RegistryKey h = RegistryKey.OpenBaseKey(d.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, d.Wide ? RegistryView.Registry32 : RegistryView.Registry64)) using (RegistryKey k = h.OpenSubKey(d.Sub, true)) { object v = k.GetValue(d.Value, null, RegistryValueOptions.DoNotExpandEnvironmentNames); if (!(v is string)) return null; string f = Fresh("Removed keys", d); File.WriteAllText(Path.Combine(f, file), "Windows Registry Editor Version 5.00\r\n\r\n[" + (d.Machine ? "HKEY_LOCAL_MACHINE\\" : "HKEY_CURRENT_USER\\") + d.Sub + "]\r\n" + Line(d.Value, v, k.GetValueKind(d.Value)) + "\r\n", Encoding.Unicode); k.DeleteValue(d.Value); return "reg|" + f; }
        if (d.Kind == "App entry") { if (d.Sub.Contains("\"") || d.Sub.Length <= Un.Length) return null; string f = Fresh("Removed keys", d), p = Path.Combine(f, file), view = d.Wide ? " /reg:32" : " /reg:64"; if (Go("reg.exe", "export \"" + side + d.Sub + "\" \"" + p + "\" /y" + view, false) != 0 || !File.Exists(p)) return null; return Go("reg.exe", "delete \"" + side + d.Sub + "\" /f" + view, false) == 0 ? "reg|" + f : null; }
        if (d.Kind == "Scheduled task") { dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); s.Connect(); int cut = d.Sub.LastIndexOf('\\'); dynamic dir = s.GetFolder(cut == 0 ? "\\" : d.Sub.Substring(0, cut)); string f = Fresh("Removed tasks", d); File.WriteAllText(Path.Combine(f, "task.xml"), (string)dir.GetTask(d.Sub.Substring(cut + 1)).Xml, Encoding.Unicode); dir.DeleteTask(d.Sub.Substring(cut + 1), 0); return "task|" + f + "|" + d.Sub; }
        if (d.Ids != null) { int n = Ghosts.Drop(d.Ids); return n == 0 ? null : "device|" + n + "|" + d.Ids.Length; }   // the only kind without a saved copy. Windows makes it again when the device is plugged in
        if (d.Kind == "Old driver") { string f = Fresh("Removed drivers", d); if (Go("pnputil.exe", "/export-driver " + d.Sub + " \"" + f + "\"", false) != 0 || !Directory.EnumerateFiles(f, "*.inf", SearchOption.AllDirectories).Any()) return null; int rc = Go("pnputil.exe", "/delete-driver " + d.Sub, false); if (rc == 0 || rc == 3010) return "driver|" + f; Directory.Delete(f, true); return null; }   // without /force, so Windows refuses if a device still uses it
        return null;
    }
    public static int Remove(string[] ids, bool elevated, Action<string> say) { foreach (Dead d in Find()) if (ids.Contains(d.Id) && d.Admin == elevated && d.Kind != "Shortcut") { string old = null; try { old = Drop(d); } catch (Exception) { } say(d.Id + "\t" + (old ?? "")); } return 0; }
    public static int PutBack(string old)
    {
        string[] p = old.Split(new[] { '|' }, 3); if (p.Length < 2 || !Directory.Exists(p[1])) return 2; if (!Path.GetFullPath(p[1]).StartsWith(Home + "\\", StringComparison.OrdinalIgnoreCase)) return 87;
        if (p[0] == "reg") return Leftovers.PutBack(p[1]); if (p[0] == "task" && p.Length == 3 && !p[2].Contains("\"")) return Go("schtasks.exe", "/create /tn \"" + p[2] + "\" /xml \"" + Path.Combine(p[1], "task.xml") + "\"", true); if (p[0] == "driver") { int rc = Go("pnputil.exe", "/add-driver \"" + p[1] + "\\*.inf\" /subdirs", true); return rc == 3010 || rc == 259 ? 0 : rc; } return 87;
    }
    public static void Prune() { try { string f = Path.Combine(Home, "Removed drivers"); if (Directory.Exists(f)) foreach (string d in Directory.GetDirectories(f)) if (Directory.GetCreationTime(d) < DateTime.Now.AddDays(-30)) Directory.Delete(d, true); } catch (Exception) { } }   // driver copies can be big, so they're kept for 30 days
}

partial class Form1
{
    readonly Grid deadGrid = new Grid(); readonly Button deadRun = new Button(), deadScan = new Button(); readonly Label deadNote = new Label(); readonly ContextMenuStrip deadMenu = new ContextMenuStrip(); List<Dead> dead; string deadPicked, deadText; bool deadBusy;
    void BuildStale()
    {
        Sheet(deadGrid, "Stale entries", new[] { "Remove", "Name", "Details", "Size" }, new[] { 17, 28, 47, 8 }, delegate(int i) { }, delegate(string k) { deadPicked = k; ShowDead(); }, deadMenu); deadMenu.Items.Add("Copy Details", null, delegate { Dead d = dead == null ? null : dead.FirstOrDefault(x => x.Id == deadPicked); if (d != null) CopyText(d.Ids != null ? string.Join("\r\n", d.Ids) : d.Points); }); Dress(deadMenu);
        deadGrid.RowPostPaint += delegate(object o, DataGridViewRowPostPaintEventArgs e) { if (dead != null && e.RowIndex < dead.Count) PaintTick(e, dead[e.RowIndex].On); }; deadGrid.CellMouseClick += delegate(object o, DataGridViewCellMouseEventArgs e) { if (e.RowIndex >= 0 && e.Button == MouseButtons.Left) TickDead(deadGrid.Rows[e.RowIndex].Tag as string); }; deadGrid.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Space) { TickDead(deadPicked); e.Handled = true; } };
        deadRun.Text = "Remove Selected"; deadScan.Text = "Scan Again"; foreach (Button b in new[] { deadRun, deadScan }) { b.AutoSize = true; Flat(b); b.Visible = false; } deadNote.AutoSize = true; deadNote.Visible = false; deadNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0); deadRun.Click += delegate { DropDead(); }; deadScan.Click += delegate { deadText = null; ScanDead(); };
    }
    void DeadView(int v) { deadGrid.Visible = deadRun.Visible = deadScan.Visible = deadNote.Visible = v == 20; if (v != 20) return; deadGrid.Columns[0].DefaultCellStyle.Padding = new Padding(Skin.S(30), 0, 0, 0); ShowDead(); ScanDead(); }
    void TickDead(string id) { Dead d = dead == null ? null : dead.FirstOrDefault(x => x.Id == id); if (d == null || deadBusy) return; d.On = !d.On; ShowDead(); }
    void ScanDead()
    {
        if (deadBusy) return; deadBusy = true; ShowDead(); new Thread(delegate() { if (TestMode == 0) Stale.Prune(); List<Dead> l = null; try { l = Stale.Find(); } catch (Exception) { } try { BeginInvoke((Action)delegate { deadBusy = false; if (l != null) { if (dead != null) foreach (Dead d in l) { Dead was = dead.FirstOrDefault(x => x.Id == d.Id); if (was != null) d.On = was.On; } dead = l; } if (view == 20) ShowDead(); }); } catch { } }) { IsBackground = true }.Start();
    }
    void ShowDead()
    {
        List<Dead> l = dead ?? new List<Dead>(); Fill(deadGrid, l.Select(d => d.Id).ToList(), l.Select(d => new[] { d.Kind, d.Name, d.Points, d.Size > 0 ? Cleaner.Big(d.Size) : "" }).ToList(), l.Select(d => !d.On).ToList(), l.Select(d => (d.On ? "Selected" : "Not selected") + "\n" + d.Points).ToArray(), -1, deadPicked); deadGrid.Invalidate();
        deadRun.ForeColor = deadBusy || !l.Any(d => d.On) ? Skin.Muted : Skin.Text; deadScan.ForeColor = deadBusy ? Skin.Muted : Skin.Text; deadNote.ForeColor = Skin.Muted; deadNote.Text = deadBusy ? dead == null ? "Looking..." : "Working..." : deadText ?? (l.Count == 0 ? "Nothing stale found" : l.Count(d => d.On) + " of " + l.Count + " selected");
    }
    void DropDead()
    {
        if (deadBusy || dead == null) return; Dead[] pick = dead.Where(d => d.On).ToArray(); if (pick.Length == 0) { Message("Stale Entries", "Nothing selected", "Click the things you want to remove first."); return; } bool drv = pick.Any(d => d.Kind == "Old driver");
        using (AskDialog a = new AskDialog("Stale Entries", "Remove " + pick.Length + (pick.Length == 1 ? " entry?" : " entries?"), (pick.All(d => d.Ids != null) ? "" : "Each one is saved first, so you can undo it under Undo Changes. Shortcuts go to the Recycle Bin.") + (!pick.Any(d => d.Ids != null) ? "" : (pick.All(d => d.Ids != null) ? "" : " ") + "Devices can't be undone. Windows sets one up again when you plug it in, but its volume, display or network settings may start over.") + (drv ? " Copies of old drivers are kept for 30 days." : "") + (pick.Any(d => d.Admin) ? " Windows asks for permission." : ""), "Remove")) if (a.ShowDialog(this) != DialogResult.Yes) return;
        deadBusy = true; ShowDead(); int done = 0; string[] links = pick.Where(d => d.Kind == "Shortcut").Select(d => d.Sub).ToArray(); if (links.Length > 0) { Leftovers.Recycle(Handle, links); foreach (Dead d in pick.Where(x => x.Kind == "Shortcut" && !File.Exists(x.Sub))) { done++; Note("Stale Entry", d.Id, d.Name, "Shortcut removed", null); } } string mine = string.Join(",", pick.Where(d => !d.Admin && d.Kind != "Shortcut").Select(d => d.Id)), theirs = string.Join(",", pick.Where(d => d.Admin).Select(d => d.Id));
        new Thread(delegate()
        {
            StringBuilder got = new StringBuilder(); string note = ""; Action<string> say = delegate(string s) { got.Append(s + "\n"); };
            try { if (mine != "") Stale.Remove(mine.Split(','), false, say); if (theirs != "") { NamedPipeServerStreamHolder h = new NamedPipeServerStreamHolder(); Toolbox.Start("stale:" + theirs, delegate(string s) { got.Append(s); }, ref h.Pipe, true); } } catch (Win32Exception e) { note = e.NativeErrorCode == 1223 ? ". The rest needs permission" : ". " + e.Message; } catch (Exception e) { note = ". " + e.Message; }
            try { BeginInvoke((Action)delegate { foreach (string line in got.ToString().Split('\n')) { string[] f = line.Trim('\r', ' ').Split('\t'); if (f.Length < 2 || f[1] == "") continue; Dead d = pick.FirstOrDefault(x => x.Id == f[0]); if (d == null) continue; done++; string[] n = f[1].Split('|'); if (d.Ids != null) Note("Stale Entry", d.Id, d.Name, n[1] == n[2] ? n[1] + (n[1] == "1" ? " device entry removed" : " device entries removed") : n[1] + " of " + n[2] + " device entries removed", null); else Note("Stale Entry", d.Id, d.Name, d.Kind + " removed", f[1]); } deadBusy = false; deadText = "Removed " + done + " of " + pick.Length + (note != "" ? note : done < pick.Length ? ". The rest is in use, protected or changed since the scan" : ""); ScanDead(); }); } catch { }
        }) { IsBackground = true }.Start();
    }
}
