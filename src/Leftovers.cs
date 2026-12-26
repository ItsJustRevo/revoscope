// RevoScope - what an app left behind after you uninstalled it. Not a registry cleaner: it looks only for that one app,
// only by its exact name or install folder, never at anything another installed app uses. Folders go to the Recycle Bin and keys are saved first.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

class Left { public string Path, Kind, Why; public bool On, Reg, Wide; public long Size; }   // Wide: the 32-bit view of the registry

static class Leftovers
{
    static readonly HashSet<string> Common = new HashSet<string> { "microsoft", "windows", "common", "commonfiles", "google", "adobe", "intel", "nvidia", "amd", "apple", "oracle", "steam", "games", "game", "launcher", "update", "updater", "setup", "driver", "drivers", "software", "tools", "system", "temp", "packages", "programs", "classes", "policies", "wow6432node", "registeredapplications", "clients", "startmenuinternet", "data", "client", "service", "services", "runtime", "java", "python", "nodejs", "documents", "desktop", "downloads", "users", "default", "public" };
    public static string Norm(string s) { return new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); }
    public static string Short(string s) { s = Regex.Replace(s ?? "", @"[\(\[][^\)\]]*[\)\]]", " "); s = Regex.Replace(s, @"\s+(version\s+|v)?\d+\.\d[\d.]*.*$", "", RegexOptions.IgnoreCase); return Regex.Replace(s, @"\s+(x64|x86|64-bit|32-bit)\s*$", "", RegexOptions.IgnoreCase).Trim(); }
    static string Firm(string s) { return Norm(Regex.Replace(s ?? "", @"[,\s]+(inc|llc|ltd|limited|corporation|corp|co|gmbh|ab|sa|srl|bv|as|oy|pty|studios?|software|entertainment)\b\.?", " ", RegexOptions.IgnoreCase)); }
    static string Dir(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }
    static bool Inside(string child, string parent) { return (child.TrimEnd('\\') + "\\").StartsWith(parent.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }

    // never a drive, a Windows folder, a shared folder, a link, or anything that holds another installed app
    static bool Safe(string d, List<Soft> still) { try { return Directory.Exists(d) && (File.GetAttributes(d) & (FileAttributes.ReparsePoint | FileAttributes.System)) == 0 && Place(d, still); } catch (Exception) { return false; } }
    static bool Place(string d, List<Soft> still)
    {
        try
        {
            d = Path.GetFullPath(d).TrimEnd('\\'); if (d.StartsWith("\\\\") || d.Split('\\').Length < 3) return false; string win = Dir(Environment.SpecialFolder.Windows); if (Inside(d, win)) return false;
            foreach (Environment.SpecialFolder f in Enum.GetValues(typeof(Environment.SpecialFolder))) { string s = Dir(f); if (s != "" && Inside(s, d)) return false; } string home = Dir(Environment.SpecialFolder.UserProfile), local = Dir(Environment.SpecialFolder.LocalApplicationData);
            foreach (string s in new[] { home, home + "\\Downloads", home + "\\Saved Games", home + "\\AppData", home + "\\AppData\\LocalLow", local + "\\Programs", local + "\\Packages", local + "\\Temp", Application.StartupPath, Dir(Environment.SpecialFolder.ProgramFiles) + "\\RevoScope", Path.GetDirectoryName(Session.Folder) }) if (Inside(s, d)) return false; if (Path.GetFileName(d).Equals("common", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (Soft o in still) { if (!string.IsNullOrEmpty(o.Folder) && Inside(o.Folder, d)) return false; string f, a; if (!string.IsNullOrEmpty(o.Remove)) { Tasks.Split(o.Remove, out f, out a); if (f.Contains("\\") && Inside(f, d)) return false; } } return true;
        }
        catch (Exception) { return false; }
    }
    static long SizeOf(string d) { long n = 0; int k = 0; try { foreach (FileInfo f in new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories)) { n += f.Length; if (++k > 200000) break; } } catch (Exception) { } return n; }

    static readonly Environment.SpecialFolder[] Menus = { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory };
    public static Dictionary<string, string> Working() { Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (Environment.SpecialFolder f in Menus) foreach (string s in Links(Dir(f))) { string t = Boots.Target(s); if (t != s && File.Exists(t)) r[s] = t; } return r; }
    public static IEnumerable<string> AllLinks() { return Menus.SelectMany(f => Links(Dir(f))).Distinct(StringComparer.OrdinalIgnoreCase); }
    static bool HasPrograms(string d) { try { return Directory.EnumerateFiles(d, "*.exe", SearchOption.AllDirectories).Any(f => Path.GetFileName(f).IndexOf("unins", StringComparison.OrdinalIgnoreCase) < 0); } catch (Exception) { return true; } }

    public static List<Left> Find(Soft gone, List<Soft> still)
    {
        List<Left> l = new List<Left>(); string mk = Firm(gone.Maker); HashSet<string> names = new HashSet<string>(new[] { Norm(gone.Name), Norm(Short(gone.Name)) }.Where(n => n.Length >= 4 && !Common.Contains(n) && n != mk));
        foreach (Soft o in still) { names.Remove(Norm(o.Name)); names.Remove(Norm(Short(o.Name))); }   // another version or part of it is still installed
        Action<string, string, string, bool> add = delegate(string p, string kind, string why, bool on) { p = p.TrimEnd('\\'); if (Safe(p, still) && !l.Any(x => !x.Reg && Inside(p, x.Path))) l.Add(new Left { Path = p, Kind = kind, Why = why, On = on, Size = SizeOf(p) }); }; string home = "";
        if (!string.IsNullOrEmpty(gone.Folder)) { try { home = Path.GetFullPath(gone.Folder).TrimEnd('\\'); } catch (Exception) { } if (home != "") add(home, "Program folder", "Where it was installed", names.Contains(Norm(Path.GetFileName(home)))); }
        string pf = Dir(Environment.SpecialFolder.ProgramFiles), pf86 = Dir(Environment.SpecialFolder.ProgramFilesX86), local = Dir(Environment.SpecialFolder.LocalApplicationData), roam = Dir(Environment.SpecialFolder.ApplicationData), low = Path.Combine(Path.GetDirectoryName(local), "LocalLow"), data = Dir(Environment.SpecialFolder.CommonApplicationData); const string saves = "May hold settings or saved games";
        foreach (string[] w in new[] { new[] { pf, "Program folder", "Has the app's name", "1" }, new[] { pf86, "Program folder", "Has the app's name", "1" }, new[] { local + "\\Programs", "Program folder", "Has the app's name", "1" }, new[] { data, "App data", saves, "" }, new[] { local, "App data", saves, "" }, new[] { roam, "App data", saves, "" }, new[] { low, "App data", saves, "" } })
            foreach (string d in Dirs(w[0])) { string n = Norm(Path.GetFileName(d)); if (names.Contains(n)) add(d, w[1], w[2], w[3] != ""); else if (mk.Length >= 3 && Firm(Path.GetFileName(d)) == mk && !Same(d, Environment.SpecialFolder.Windows)) foreach (string s in Dirs(d)) if (names.Contains(Norm(Path.GetFileName(s)))) add(s, w[1], w[2], w[3] != ""); }
        if (home != "" && Place(home, still)) foreach (Environment.SpecialFolder f in Menus) foreach (string s in Links(Dir(f))) { string t = Boots.Target(s); if (t != s && Inside(t, home) && !File.Exists(t)) l.Add(new Left { Path = s, Kind = "Shortcut", Why = "Points to a program that's gone", On = true }); }
        // shortcuts that stopped working during the uninstall, and the program folder they pointed into
        if (gone.Links != null) foreach (KeyValuePair<string, string> k in gone.Links) if (File.Exists(k.Key) && !File.Exists(k.Value))
        {
            if (!l.Any(x => x.Path.Equals(k.Key, StringComparison.OrdinalIgnoreCase))) l.Add(new Left { Path = k.Key, Kind = "Shortcut", Why = "Stopped working with this uninstall", On = true });
            foreach (string b in new[] { pf, pf86, local + "\\Programs" }) if (Inside(k.Value, b)) { string t = Path.Combine(b, k.Value.Substring(b.TrimEnd('\\').Length + 1).Split('\\')[0]); add(t, "Program folder", HasPrograms(t) ? "Was in here. Still has programs" : "Its programs were in here", !HasPrograms(t)); }
        }
        // the company's own folders and keys, only when nothing else from that company is installed
        bool alone = mk.Length >= 4 && !Common.Contains(mk) && !still.Any(o => Firm(o.Maker) == mk);
        if (alone) foreach (string b in new[] { pf, pf86, local + "\\Programs", data, local, roam, low }) foreach (string d in Dirs(b)) if (Firm(Path.GetFileName(d)) == mk) { bool prog = b == pf || b == pf86 || b.EndsWith("\\Programs"), has = prog && HasPrograms(d); add(d, prog ? "Company folder" : "Company data", !prog ? "Its other apps may have used it" : has ? "Still has programs in it" : "No other app from them is installed", prog && !has); }
        foreach (Environment.SpecialFolder f in Menus) foreach (string s in Links(Dir(f))) { string t = Boots.Target(s); if (t != s && !File.Exists(t) && !Directory.Exists(t) && l.Any(x => !x.Reg && x.Kind != "Shortcut" && Inside(t, x.Path)) && !l.Any(x => x.Path.Equals(s, StringComparison.OrdinalIgnoreCase))) l.Add(new Left { Path = s, Kind = "Shortcut", Why = "Points to a program that's gone", On = true }); }
        foreach (bool machine in new[] { false, true }) foreach (bool wide in machine ? new[] { false, true } : new[] { false })
            using (RegistryKey h = RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, wide ? RegistryView.Registry32 : RegistryView.Registry64)) using (RegistryKey k = h.OpenSubKey("Software"))
            {
                if (k == null) continue; string root = (machine ? "HKLM" : "HKCU") + "\\Software\\"; Action<string> key = delegate(string p) { if (KeyOk(root + p)) l.Add(new Left { Path = root + p, Kind = "Registry key", Why = machine ? "Set up by its installer" : "Your settings for it", On = machine, Reg = true, Wide = wide }); };
                foreach (string n in k.GetSubKeyNames()) { if (names.Contains(Norm(n))) key(n); else if (alone && Firm(n) == mk && KeyOk(root + n)) l.Add(new Left { Path = root + n, Kind = "Company key", Why = "Its other apps may have used it", Reg = true, Wide = wide }); else if (mk.Length >= 3 && Firm(n) == mk) try { using (RegistryKey m = k.OpenSubKey(n)) foreach (string s in m.GetSubKeyNames()) if (names.Contains(Norm(s))) key(n + "\\" + s); } catch (System.Security.SecurityException) { } }
            }
        return l;
    }
    static bool Same(string d, Environment.SpecialFolder f) { return d.Equals(Dir(f), StringComparison.OrdinalIgnoreCase); }
    static string[] Dirs(string d) { try { return Directory.Exists(d) ? Directory.GetDirectories(d) : new string[0]; } catch (Exception) { return new string[0]; } }
    static string[] Links(string d) { try { return Directory.GetFiles(d, "*.lnk", SearchOption.AllDirectories); } catch (Exception) { return new string[0]; } }
    static bool KeyOk(string p) { string[] s = p.Split('\\'); return s.Length >= 3 && s.Length <= 4 && (s[0] == "HKLM" || s[0] == "HKCU") && s[1] == "Software" && !p.Contains("\"") && !Common.Contains(Norm(s[s.Length - 1])) && s[2] != "Microsoft" && s[2] != "Classes" && s[2] != "Policies" && s[2] != "WOW6432Node" && Norm(s[s.Length - 1]).Length >= 4; }

    // ---- removing: Windows' own tools do it, and they ask for permission themselves
    [StructLayout(LayoutKind.Sequential)] struct FileOp { public IntPtr Wnd; public uint Func; public IntPtr From, To; public ushort Flags; public int Aborted; public IntPtr Map, Title; }
    [DllImport("shell32.dll")] static extern int SHFileOperationW(ref FileOp op);
    public static int Recycle(IntPtr owner, IEnumerable<string> paths) { FileOp o = new FileOp { Wnd = owner, Func = 3, From = Marshal.StringToHGlobalUni(string.Join("\0", paths) + "\0\0"), Flags = 0x40 | 0x10 | 0x4000 }; try { int rc = SHFileOperationW(ref o); return rc != 0 ? rc : o.Aborted != 0 ? 1223 : 0; } finally { Marshal.FreeHGlobal(o.From); } }
    static int Reg(string args, bool admin) { ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"), args); if (admin) { i.UseShellExecute = true; i.Verb = "runas"; i.WindowStyle = ProcessWindowStyle.Hidden; } else { i.UseShellExecute = false; i.CreateNoWindow = true; } using (Process p = Process.Start(i)) { p.WaitForExit(); return p.ExitCode; } }
    public static bool DropKey(Left k, string folder, int n)   // saved first; without a copy nothing is deleted
    {
        if (!KeyOk(k.Path)) return false; string side = k.Wide ? " /reg:32" : " /reg:64", f = Path.Combine(folder, n + (k.Path.StartsWith("HKLM") ? " all users" : " you") + (k.Wide ? " 32" : "") + ".reg"); Directory.CreateDirectory(folder); if (Reg("export \"" + k.Path + "\" \"" + f + "\" /y" + side, false) != 0 || !File.Exists(f) || new FileInfo(f).Length < 40) return false; return Reg("delete \"" + k.Path + "\" /f" + side, k.Path.StartsWith("HKLM")) == 0;
    }
    public static int PutBack(string folder)
    {
        if (!Directory.Exists(folder)) return 2; string home = Path.Combine(Path.GetDirectoryName(Session.Folder), "Removed keys"); if (!Inside(folder, home)) return 87; int bad = 0; foreach (string f in Directory.GetFiles(folder, "*.reg")) if (Reg("import \"" + f + "\"" + (f.EndsWith(" 32.reg") ? " /reg:32" : " /reg:64"), f.Contains(" all users")) != 0) bad = 1; return bad;
    }
}

partial class Form1
{
    static void PaintTick(DataGridViewRowPostPaintEventArgs e, bool on)
    {
        int z = Skin.S(13), x = e.RowBounds.Left + Skin.S(11), y = e.RowBounds.Top + (e.RowBounds.Height - z) / 2; e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using (Pen p = new Pen(on ? Skin.Accent : Skin.Muted, Skin.S(1))) e.Graphics.DrawRectangle(p, x, y, z, z);
        if (on) using (Pen p = new Pen(Skin.Accent, Skin.S(2))) e.Graphics.DrawLines(p, new[] { new Point(x + z / 4, y + z / 2), new Point(x + z * 9 / 20, y + z * 7 / 10), new Point(x + z * 4 / 5, y + z * 3 / 10) });
    }
    // many uninstallers hand over to a second program and end at once, so this waits until Windows' list no longer has the app
    void WatchGone(Soft s)
    {
        new Thread(delegate()
        {
            for (int i = 0; i < 200 && Softs.Exists(s.Key); i++) { if (closing) return; Thread.Sleep(3000); } if (Softs.Exists(s.Key)) return; Thread.Sleep(4000); List<Soft> still; List<Left> l = new List<Left>(); try { still = Softs.Sample(); if (still.Any(x => x.Key == s.Key)) return; l = Leftovers.Find(s, still); } catch (Exception) { }
            try { BeginInvoke((Action)delegate { Note("Uninstall", s.Key, s.Name, "Uninstalled", null); Changes.All[0].More = s.Maker + "|" + s.Folder; Changes.Save(); softBusy = false; LoadSofts(); ShowLeft(s, l); }); } catch { }
        }) { IsBackground = true }.Start();
    }
    void LookAgain(Change c)
    {
        string[] m = (c.More ?? "|").Split(new[] { '|' }, 2); Soft s = new Soft { Key = c.Id, Name = c.Name, Maker = m[0], Folder = m.Length > 1 ? m[1] : "" }; if (Softs.Exists(s.Key)) { Message("Leftovers", s.Name + " is installed", "RevoScope looks for leftovers only after an app is uninstalled."); return; } undoNote.Text = "Looking...";
        new Thread(delegate() { List<Left> l = new List<Left>(); try { l = Leftovers.Find(s, Softs.Sample()); } catch (Exception) { } try { BeginInvoke((Action)delegate { undoNote.Text = ""; ShowLeft(s, l); }); } catch { } }) { IsBackground = true }.Start();
    }
    void ShowLeft(Soft s, List<Left> l)
    {
        if (l.Count == 0) { if (showing) Message("Leftovers", s.Name + " left nothing behind", "RevoScope looked for its folders, shortcuts and registry keys and found none it can be sure about."); return; }
        if (!showing) tray.ShowBalloonTip(8000, s.Name, "It left " + l.Count + " things behind. Open RevoScope to look at them.", ToolTipIcon.Info); using (Form d = LeftDialog(s, l)) d.ShowDialog(this);
    }
    Form LeftDialog(Soft s, List<Left> l)
    {
        Form d = new Form { Text = "Leftovers", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, BackColor = Skin.Back, ForeColor = Skin.Text, Font = new Font("Segoe UI", 9.5f), ClientSize = new Size(Skin.S(820), Skin.S(420)) };
        Label h = new Label { Text = s.Name + " left " + l.Count + (l.Count == 1 ? " thing" : " things") + " behind", UseMnemonic = false, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 13f), Bounds = new Rectangle(Skin.S(18), Skin.S(14), Skin.S(780), Skin.S(28)) }, t = new Label { Text = "Folders go to the Recycle Bin, and registry keys are saved first so you can undo it. Things that may hold saves or settings aren't ticked.", UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(20), Skin.S(46), Skin.S(780), Skin.S(40)) };
        Grid g = new Grid(); ContextMenuStrip m = new ContextMenuStrip(); d.Disposed += delegate { m.Dispose(); }; Action fill = null; Action<string> flip = delegate(string k) { int i; if (int.TryParse(k, out i) && i < l.Count) { l[i].On = !l[i].On; fill(); } }; string at = null;
        Sheet(g, "Leftovers", new[] { "Remove", "Where", "Why", "Size" }, new[] { 17, 48, 26, 9 }, delegate(int i) { }, delegate(string k) { at = k; fill(); }, m); g.Dock = DockStyle.None; g.Visible = true; g.Bounds = new Rectangle(Skin.S(10), Skin.S(94), Skin.S(800), Skin.S(266)); g.Columns[0].DefaultCellStyle.Padding = new Padding(Skin.S(30), 0, 0, 0); g.RowPostPaint += delegate(object o, DataGridViewRowPostPaintEventArgs e) { if (e.RowIndex < l.Count) PaintTick(e, l[e.RowIndex].On); }; g.CellMouseClick += delegate(object o, DataGridViewCellMouseEventArgs e) { if (e.RowIndex >= 0 && e.Button == MouseButtons.Left) flip(e.RowIndex.ToString()); }; g.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Space) { flip(at); e.Handled = true; } };
        m.Items.Add("Copy Location", null, delegate { int i; if (int.TryParse(at, out i)) CopyText(l[i].Path); }); m.Items.Add("Open Folder", null, delegate { int i; if (int.TryParse(at, out i) && !l[i].Reg) try { Process.Start("explorer.exe", "/select,\"" + l[i].Path + "\""); } catch (Exception) { } }); Dress(m);
        Button go = new Button { Text = "Remove Selected" }, no = new Button { Text = "Keep Everything", DialogResult = DialogResult.Cancel }; no.SetBounds(Skin.S(662), Skin.S(372), Skin.S(140), Skin.S(32)); go.SetBounds(Skin.S(512), Skin.S(372), Skin.S(140), Skin.S(32)); foreach (Button b in new[] { go, no }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; } go.ForeColor = Skin.Hot; go.FlatAppearance.BorderColor = Skin.Hot;
        fill = delegate { Fill(g, l.Select((x, i) => i.ToString()).ToList(), l.Select(x => new[] { x.Kind, x.Path + (x.Wide ? "  (32-bit)" : ""), x.Why, x.Size > 0 ? Cleaner.Big(x.Size) : "" }).ToList(), l.Select(x => !x.On).ToList(), l.Select(x => (x.On ? "Selected" : "Not selected") + "\n" + x.Path).ToArray(), -1, at); go.Enabled = l.Any(x => x.On); g.Invalidate(); };
        go.Click += delegate { Left[] pick = l.Where(x => x.On).ToArray(); d.DialogResult = DialogResult.OK; BeginInvoke((Action)delegate { DropLeft(s, pick); }); }; d.CancelButton = no; d.Controls.AddRange(new Control[] { h, t, g, go, no }); d.Shown += delegate { fill(); }; return d;
    }
    void DropLeft(Soft s, Left[] pick)
    {
        string[] files = pick.Where(x => !x.Reg).Select(x => x.Path).ToArray(); Left[] keys = pick.Where(x => x.Reg).ToArray(); int gone = 0; if (files.Length > 0) { Leftovers.Recycle(Handle, files); gone = files.Count(f => !Directory.Exists(f) && !File.Exists(f)); } string folder = Path.Combine(Path.GetDirectoryName(Session.Folder), "Removed keys", DateTime.Now.ToString("yyyy-MM-dd HHmmss") + " " + Leftovers.Norm(s.Name)); int dropped = 0;
        for (int i = 0; i < keys.Length; i++) try { if (Leftovers.DropKey(keys[i], folder, i + 1)) dropped++; } catch (Win32Exception) { } catch (IOException) { }
        if (gone + dropped > 0) Note("Leftovers", s.Key, s.Name, gone + dropped + " leftovers removed", dropped > 0 ? folder : null); int miss = pick.Length - gone - dropped; if (miss > 0) Message("Leftovers", miss + (miss == 1 ? " thing is still there" : " things are still there"), "It's in use, or Windows wasn't given permission. Restart your PC if you want to remove it by hand.");
    }
    public void TestLeft(string file)
    {
        List<Left> l = new List<Left> { new Left { Path = @"C:\Program Files\Example App", Kind = "Program folder", Why = "Where it was installed", On = true, Size = 48000000 }, new Left { Path = @"C:\Users\You\AppData\Roaming\Example App", Kind = "App data", Why = "May hold settings or saved games", Size = 2100000 }, new Left { Path = @"HKLM\Software\Example\Example App", Kind = "Registry key", Why = "Set up by its installer", On = true, Reg = true } }; using (Form d = LeftDialog(new Soft { Name = "Example App" }, l)) { d.Show(this); Application.DoEvents(); using (Bitmap b = new Bitmap(d.Width, d.Height)) { d.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file); } }
    }
}
