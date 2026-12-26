// RevoScope - installed apps and disk cleanup.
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

class Soft { public string Key, Name, Maker, Version, Remove, Quiet, Folder, Code, Package; public long Size; public DateTime On; public string Kind; public Dictionary<string, string> Links; }   // Links: shortcuts that worked before it was uninstalled

static class Softs
{
    static string Text(RegistryKey k, string n) { return (k.GetValue(n) as string ?? "").Trim(); }
    static void Read(List<Soft> all, RegistryHive hive, RegistryView side, string kind)
    {
        using (RegistryKey h = RegistryKey.OpenBaseKey(hive, side)) using (RegistryKey u = h.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
        {
            if (u == null) return; foreach (string n in u.GetSubKeyNames()) using (RegistryKey k = u.OpenSubKey(n))
            {
                if (k == null) continue; string name = Text(k, "DisplayName"), run = Text(k, "UninstallString"); if (name == "" || run == "" || k.GetValue("SystemComponent") is int && (int)k.GetValue("SystemComponent") == 1 || Text(k, "ParentKeyName") != "") continue;
                bool msi = k.GetValue("WindowsInstaller") is int && (int)k.GetValue("WindowsInstaller") == 1 && Regex.IsMatch(n, @"^\{[0-9A-Fa-f-]{36}\}$"); DateTime on; if (!DateTime.TryParseExact(Text(k, "InstallDate"), "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out on)) on = DateTime.MinValue; object size = k.GetValue("EstimatedSize");
                all.Add(new Soft { Key = hive + "|" + side + "|" + n, Name = name, Maker = Text(k, "Publisher"), Version = Text(k, "DisplayVersion"), Remove = msi ? "msiexec.exe /X" + n : run, Quiet = msi ? "msiexec.exe /X" + n + " /qn /norestart" : Text(k, "QuietUninstallString"), Code = msi ? n : "", Folder = Text(k, "InstallLocation").Trim('"'), Size = size is int ? (uint)(int)size * 1024L : 0, On = on, Kind = kind });
            }
        }
    }
    static string PowerShell(string script, out int code)
    {
        ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " + script))) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        using (Process p = Process.Start(i)) { string s = p.StandardOutput.ReadToEnd(); p.WaitForExit(); code = p.ExitCode; return s; }
    }
    public static bool Exists(string key)
    {
        string[] p = key.Split(new[] { '|' }, 3); if (p[0] == "S") return false; try { using (RegistryKey h = RegistryKey.OpenBaseKey((RegistryHive)Enum.Parse(typeof(RegistryHive), p[0]), (RegistryView)Enum.Parse(typeof(RegistryView), p[1]))) using (RegistryKey k = h.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + p[2])) return k != null; } catch (Exception) { return true; }
    }
    public static List<Soft> Desktop() { List<Soft> all = new List<Soft>(); Read(all, RegistryHive.LocalMachine, RegistryView.Registry64, "Desktop"); Read(all, RegistryHive.LocalMachine, RegistryView.Registry32, "Desktop"); Read(all, RegistryHive.CurrentUser, RegistryView.Registry64, "Desktop"); return all; }
    public static List<Soft> Sample()
    {
        List<Soft> all = Desktop();
        try
        {
            int rc; string s = PowerShell("Get-AppxPackage | ? { !$_.IsFramework -and !$_.NonRemovable -and !$_.IsResourcePackage -and $_.SignatureKind -ne 'System' } | % { $_.PackageFullName + \"`t\" + $_.Name + \"`t\" + $_.Version + \"`t\" + $_.InstallLocation }", out rc);
            foreach (string l in s.Split('\n')) { string[] f = l.Trim('\r').Split('\t'); if (f.Length < 4 || !Regex.IsMatch(f[0], @"^[\w.\-~]+$")) continue; string[] n = Boots.StoreName(f[0], f[1]); all.Add(new Soft { Key = "S|" + f[0], Name = n[0], Maker = n[1], Version = f[2], Folder = f[3], Package = f[0], Quiet = "", Remove = "", Code = "", Kind = "Store" }); }
        }
        catch (Exception) { }
        return all.GroupBy(x => x.Name + "|" + x.Version + "|" + x.Remove + x.Package).Select(g => g.First()).ToList();
    }
    public static string RemoveStore(string package) { int rc; PowerShell("try { Remove-AppxPackage -Package '" + package + "' -ErrorAction Stop } catch { exit 1 }", out rc); return rc == 0 ? null : "Windows couldn't remove it. Close the app and try again, or remove it under Settings, Apps."; }
}

class Spot { public string Id, Name, About; public bool Admin, On; public long Size = -1; public int Files; public string[] Paths = new string[0]; public double Days; public bool Tops; }   // Tops: only files that match, not folders

static class Cleaner
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref Bin b); [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr h, string root, int flags);
    [StructLayout(LayoutKind.Sequential)] struct Bin { public int Size; public long Bytes, Items; }
    static string Dir(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }

    // fixed places only: nothing here ever points at documents, downloads or game saves
    public static Spot[] Spots()
    {
        string local = Dir(Environment.SpecialFolder.LocalApplicationData), low = Path.Combine(Path.GetDirectoryName(local), "LocalLow"), win = Dir(Environment.SpecialFolder.Windows), data = Dir(Environment.SpecialFolder.CommonApplicationData); List<string> shaders = new List<string> { local + @"\D3DSCache", local + @"\NVIDIA\DXCache", local + @"\NVIDIA\GLCache", low + @"\NVIDIA\PerDriverVersion\DXCache", low + @"\Intel\ShaderCache" };
        try { foreach (string r in new[] { local + @"\AMD", low + @"\AMD" }) if (Directory.Exists(r)) shaders.AddRange(Directory.GetDirectories(r).Where(d => d.EndsWith("Cache", StringComparison.OrdinalIgnoreCase))); } catch (Exception) { }
        return new[] {
            new Spot { Id = "temp", Name = "Your Temporary Files", About = "Left behind by apps. Files from the last day are kept", On = true, Days = 1, Paths = new[] { local + @"\Temp" } },
            new Spot { Id = "wintemp", Name = "Windows Temporary Files", About = "Left behind by Windows and installers. Files from the last day are kept", On = true, Admin = true, Days = 1, Paths = new[] { win + @"\Temp" } },
            new Spot { Id = "updates", Name = "Windows Update Downloads", About = "Installers for updates. Windows downloads again what it still needs", On = true, Admin = true, Paths = new[] { win + @"\SoftwareDistribution\Download" } },
            new Spot { Id = "reports", Name = "Error Reports", About = "Reports about crashed apps, kept for Microsoft", On = true, Admin = true, Paths = new[] { data + @"\Microsoft\Windows\WER\ReportArchive", data + @"\Microsoft\Windows\WER\ReportQueue" } },
            new Spot { Id = "thumbs", Name = "Thumbnails", About = "Small previews of pictures and videos. Windows makes them again", On = true, Tops = true, Paths = new[] { local + @"\Microsoft\Windows\Explorer" } },
            new Spot { Id = "shaders", Name = "Shader Cache", About = "Speeds up games. Games stutter for a while after clearing it, so do it only to fix graphics glitches", Paths = shaders.ToArray() },
            new Spot { Id = "dumps", Name = "Crash Dumps", About = "Needed to find out why the PC or an app crashed. Keep them while you're looking into a crash", Admin = true, Paths = new[] { win + @"\Minidump", win + @"\LiveKernelReports", win + @"\MEMORY.DMP", local + @"\CrashDumps" } },
            new Spot { Id = "bin", Name = "Recycle Bin", About = "Everything you deleted, on every drive. This can't be undone" },
            new Spot { Id = "store", Name = "Old Windows Update Versions", About = "Replaced versions of Windows files (DISM). Takes 5 to 20 minutes, size not known beforehand", Admin = true } };
    }
    static bool Link(string p) { try { return (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0; } catch { return true; } }
    static IEnumerable<FileInfo> Walk(string root, bool tops, List<string> dirs)   // never follows links out of the folder
    {
        if (File.Exists(root)) { yield return new FileInfo(root); yield break; } if (!Directory.Exists(root) || Link(root)) yield break; Stack<string> todo = new Stack<string>(); todo.Push(root);
        while (todo.Count > 0)
        {
            string d = todo.Pop(); FileInfo[] f = new FileInfo[0]; string[] s = new string[0]; try { DirectoryInfo i = new DirectoryInfo(d); f = tops ? i.GetFiles("thumbcache_*.db") : i.GetFiles(); if (!tops) s = Directory.GetDirectories(d); } catch (Exception) { }
            foreach (FileInfo x in f) yield return x; foreach (string x in s) if (!Link(x)) { if (dirs != null) dirs.Add(x); todo.Push(x); }
        }
    }
    static bool Old(FileInfo f, DateTime before) { try { return (f.LastWriteTime > f.CreationTime ? f.LastWriteTime : f.CreationTime) < before; } catch { return false; } }
    public static void Measure(Spot s)
    {
        if (s.Id == "store") { s.Size = -2; return; } if (s.Id == "bin") { Bin b = new Bin { Size = Marshal.SizeOf(typeof(Bin)) }; int rc = SHQueryRecycleBinW(null, ref b); s.Size = rc == 0 ? b.Bytes : 0; s.Files = (int)Math.Min(int.MaxValue, b.Items); return; }
        long sum = 0; int n = 0; DateTime cut = s.Days > 0 ? DateTime.Now.AddDays(-s.Days) : DateTime.MaxValue; foreach (string p in s.Paths) foreach (FileInfo f in Walk(p, s.Tops, null)) try { if (Old(f, cut)) { sum += f.Length; n++; } } catch (Exception) { } s.Size = sum; s.Files = n;
    }
    public static long Wipe(string root, DateTime before, out int left) { return Wipe(root, before, false, out left); }
    static long Wipe(string root, DateTime before, bool tops, out int left)
    {
        long freed = 0; left = 0; List<string> dirs = new List<string>();
        foreach (FileInfo f in Walk(root, tops, dirs)) try { if (!Old(f, before)) continue; long n = f.Length; if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes = FileAttributes.Normal; f.Delete(); freed += n; } catch (Exception) { left++; }
        for (int i = dirs.Count - 1; i >= 0; i--) try { if (Directory.GetCreationTime(dirs[i]) < before && !Directory.EnumerateFileSystemEntries(dirs[i]).Any()) Directory.Delete(dirs[i], false); } catch (Exception) { }
        return freed;
    }
    // elevated: only the places that need rights; otherwise only the ones that don't
    public static int Clean(string[] ids, bool elevated, Action<string> say)
    {
        int rc = 0; foreach (Spot s in Spots().Where(x => ids.Contains(x.Id) && x.Admin == elevated))
        {
            if (s.Id == "bin") { Measure(s); int r = s.Files == 0 ? 0 : SHEmptyRecycleBinW(IntPtr.Zero, null, 7); say(s.Name + "\t" + (r == 0 ? s.Size : 0) + "\t" + (r == 0 ? 0 : 1)); continue; }
            if (s.Id == "store") { string d = Path.GetPathRoot(Environment.SystemDirectory); long was = new DriveInfo(d).AvailableFreeSpace; using (Process p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "Dism.exe"), "/Online /Cleanup-Image /StartComponentCleanup /Quiet") { UseShellExecute = false, CreateNoWindow = true })) { p.WaitForExit(); if (p.ExitCode != 0 && p.ExitCode != 3010) rc = p.ExitCode; } say(s.Name + "\t" + Math.Max(0, new DriveInfo(d).AvailableFreeSpace - was) + "\t0"); continue; }
            long sum = 0; int left = 0; DateTime cut = s.Days > 0 ? DateTime.Now.AddDays(-s.Days) : DateTime.MaxValue; foreach (string p in s.Paths) { int l; sum += Wipe(p, cut, s.Tops, out l); left += l; } say(s.Name + "\t" + sum + "\t" + left);
        }
        return rc;
    }
    public static string Big(long b) { return b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0") + " GB" : b >= 1 << 20 ? (b / 1048576.0).ToString("0") + " MB" : b > 0 ? Math.Max(1, b / 1024) + " KB" : "0 MB"; }
}

partial class Form1
{
    readonly Grid softGrid = new Grid(), cleanGrid = new Grid(); readonly Pick softBox = new Pick(); readonly Button softRemove = new Button(), softFolder = new Button(), cleanRun = new Button(), cleanScan = new Button(), cleanMore = new Button(); readonly Label softNote = new Label(), cleanNote = new Label(); readonly ContextMenuStrip softMenu = new ContextMenuStrip(), cleanMenu = new ContextMenuStrip();
    List<Soft> softs = new List<Soft>(); int softSort = 0; string softPicked, cleanPicked, cleanText; bool softBusy, removing; volatile bool cleaning; Spot[] spots = new Spot[0];

    void BuildSoftware()
    {
        Sheet(softGrid, "Installed apps", new[] { "App", "Publisher", "Version", "Newer", "Size", "Installed", "Kind" }, new[] { 34, 22, 15, 12, 8, 10, 8 }, delegate(int i) { softSort = i; ShowSofts(); }, delegate(string k) { softPicked = k; ShowSofts(); }, softMenu);
        Sheet(cleanGrid, "Disk cleanup", new[] { "Clean Up", "What It Is", "Size" }, new[] { 26, 62, 12 }, delegate(int i) { }, delegate(string k) { cleanPicked = k; ShowSpots(); }, cleanMenu); cleanGrid.CellMouseClick += delegate(object o, DataGridViewCellMouseEventArgs e) { if (e.RowIndex >= 0 && e.Button == MouseButtons.Left) Tick(cleanGrid.Rows[e.RowIndex].Tag as string); }; cleanGrid.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Space) { Tick(cleanPicked); e.Handled = true; } };
        cleanGrid.RowPostPaint += delegate(object o, DataGridViewRowPostPaintEventArgs e) { Spot s = e.RowIndex < spots.Length ? spots[e.RowIndex] : null; if (s == null) return; PaintTick(e, s.On); };
        softRemove.Text = "Uninstall"; softFolder.Text = "Open Folder"; cleanRun.Text = "Clean Selected"; cleanScan.Text = "Scan Again"; cleanMore.Text = "Windows Storage"; foreach (Button b in new[] { softRemove, softFolder, cleanRun, cleanScan, cleanMore }) { b.AutoSize = true; Flat(b); b.Visible = false; }
        Drop(softBox, "Which apps to show", new[] { "Show - Everything", "Show - Desktop Apps", "Show - Store Apps", "Show - Updates" }, Skin.S(180)); softBox.Visible = false; softBox.SelectedIndex = 0; softBox.SelectedIndexChanged += delegate { ShowSofts(); }; foreach (Label l in new[] { softNote, cleanNote }) { l.AutoSize = true; l.Visible = false; l.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0); }
        softRemove.Click += delegate { RemoveSoft(); }; softFolder.Click += delegate { SoftFolder(); }; cleanRun.Click += delegate { CleanNow(); }; cleanScan.Click += delegate { cleanText = null; ScanSpots(); }; cleanMore.Click += delegate { try { Process.Start("ms-settings:storagesense"); } catch (Exception) { } };
        softMenu.Items.Add("Uninstall", null, delegate { RemoveSoft(); }); softMenu.Items.Add("Open Folder", null, delegate { SoftFolder(); }); softMenu.Items.Add("Copy Silent Uninstall Command", null, delegate { Soft s = PickedSoft(); if (s != null) CopyText(s.Package != null ? "Remove-AppxPackage -Package " + s.Package : s.Quiet); }); softMenu.Items.Add("Copy Uninstall Command", null, delegate { Soft s = PickedSoft(); if (s != null) CopyText(s.Remove); }); softMenu.Items.Add("Copy Product Code", null, delegate { Soft s = PickedSoft(); if (s != null) CopyText(s.Code); });
        Dress(softMenu); softMenu.Opening += delegate { Soft s = PickedSoft(); softMenu.Items[2].Visible = s != null && (s.Package != null || s.Quiet != ""); softMenu.Items[3].Visible = s != null && s.Remove != ""; softMenu.Items[4].Visible = s != null && s.Code != ""; }; softMenu.Items.Add("Check for Updates", null, delegate { CheckUps(); }); cleanMenu.Items.Add("Select or Clear", null, delegate { Tick(cleanPicked); }); Dress(cleanMenu);
    }
    static void CopyText(string s) { if (!string.IsNullOrEmpty(s)) try { Clipboard.SetText(s); } catch (ExternalException) { } }
    void SoftView(int v)
    {
        softGrid.Visible = v == 13; cleanGrid.Visible = v == 14; repairPanel.Visible = v == 15; softBox.Visible = upOne.Visible = upAll.Visible = softRemove.Visible = softFolder.Visible = softNote.Visible = v == 13; cleanRun.Visible = cleanScan.Visible = cleanMore.Visible = cleanNote.Visible = v == 14; runJob.Visible = stopJob.Visible = copyJob.Visible = jobNote.Visible = v == 15;
        if (v == 13) { ShowSofts(); LoadSofts(); } if (v == 14) { cleanGrid.Columns[0].DefaultCellStyle.Padding = new Padding(Skin.S(30), 0, 0, 0); ShowSpots(); if (!cleaning) ScanSpots(); } if (v == 15) ShowJobs();
    }

    // ---- installed apps
    Soft PickedSoft() { return softs.FirstOrDefault(s => s.Key == softPicked) ?? Extra().FirstOrDefault(s => s.Key == softPicked); }
    void LoadSofts() { if (softBusy) return; softBusy = true; new Thread(delegate() { List<Soft> l = null; try { l = Softs.Sample(); } catch (Exception) { } try { BeginInvoke((Action)delegate { softBusy = false; if (l != null) softs = l; if (view == 13) ShowSofts(); }); } catch { } }) { IsBackground = true }.Start(); }
    void ShowSofts()
    {
        StringComparer c = StringComparer.OrdinalIgnoreCase; IEnumerable<Soft> q = softs.Concat(Extra()); int m = softBox.SelectedIndex; if (m == 3) q = q.Where(s => UpOf(s) != null); else if (m > 0) q = q.Where(s => (s.Package != null) == (m == 2)); string want = view == 13 ? find.Text.Trim() : ""; if (want != "") q = q.Where(s => (s.Name + "\n" + s.Maker + "\n" + s.Code + "\n" + s.Package).IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
        List<Soft> l = (softSort == 1 ? q.OrderBy(s => s.Maker == "").ThenBy(s => s.Maker, c).ThenBy(s => s.Name, c) : softSort == 2 ? q.OrderBy(s => s.Version, c) : softSort == 3 ? q.OrderBy(s => UpOf(s) == null).ThenBy(s => s.Name, c) : softSort == 4 ? q.OrderByDescending(s => s.Size).ThenBy(s => s.Name, c) : softSort == 5 ? q.OrderByDescending(s => s.On).ThenBy(s => s.Name, c) : softSort == 6 ? q.OrderBy(s => s.Kind, c).ThenBy(s => s.Name, c) : q.OrderBy(s => s.Name, c)).ToList();
        Fill(softGrid, l.Select(s => s.Key).ToList(), l.Select(s => new[] { s.Name, s.Maker, s.Version, UpOf(s) == null ? "" : UpOf(s).New, s.Size > 0 ? Cleaner.Big(s.Size) : "", s.On > DateTime.MinValue ? s.On.ToShortDateString() : "", s.Kind }).ToList(), l.Select(s => false).ToList(), l.Select(s => (s.Package ?? s.Remove) + (s.Folder == "" ? "" : "\n" + s.Folder)).ToArray(), softSort, softPicked);
        for (int i = 0; i < l.Count; i++) softGrid.Rows[i].Cells[3].Style.ForeColor = Skin.Accent; Soft p = PickedSoft(); upOne.ForeColor = p != null && UpOf(p) != null && !upBusy ? Skin.Text : Skin.Muted; upAll.ForeColor = upBusy ? Skin.Muted : Skin.Text; upAll.Text = ups != null && ups.Count > 0 ? "Update All (" + ups.Count + ")" : "Check for Updates"; softRemove.ForeColor = p != null && p.Kind != "Other" && !removing ? Skin.Text : Skin.Muted; softFolder.ForeColor = p != null && p.Folder != "" ? Skin.Text : Skin.Muted; softNote.ForeColor = Skin.Muted; softNote.Text = removing ? "Uninstalling..." : softs.Count == 0 ? "Reading..." : upText != null && (upBusy || m == 3 || ups != null && ups.Count == 0) ? upText : l.Count + (l.Count == 1 ? " app" : " apps");
    }
    void SoftFolder() { Soft s = PickedSoft(); if (s == null) return; if (s.Folder == "" || !Directory.Exists(s.Folder)) { Message("Installed Apps", "No folder to show", "This app doesn't say where it's installed."); return; } try { Process.Start("explorer.exe", "\"" + s.Folder.TrimEnd('\\') + "\""); } catch { } }
    void RemoveSoft()
    {
        Soft s = PickedSoft(); if (removing || upBusy) return; if (s != null && s.Kind == "Other") { Message("Installed Apps", "Uninstall it in Windows", "Windows doesn't list this one with the other apps. winget can still update it."); return; } if (s == null) { Message("Installed Apps", "Pick an app first", "Click an app in the list, then Uninstall."); return; }
        using (AskDialog d = new AskDialog("Installed Apps", "Uninstall " + s.Name + "?", s.Package != null ? "The app and its saved data are removed from your account right away." : "This opens the app's own uninstaller, which may ask you more questions. Afterwards RevoScope looks for what it left behind.", "Uninstall")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        removing = true; ShowSofts();
        new Thread(delegate()
        {
            string bad = null; bool ran = false; try { if (s.Package != null) bad = Softs.RemoveStore(s.Package); else { s.Links = Leftovers.Working(); string f, a; Tasks.Split(s.Remove, out f, out a); using (Process p = Process.Start(new ProcessStartInfo(f, a) { UseShellExecute = true })) { ran = true; if (p != null) p.WaitForExit(); } Thread.Sleep(1500); } } catch (Win32Exception e) { if (e.NativeErrorCode != 1223) bad = e.NativeErrorCode == 2 ? "Its uninstaller is missing. Reinstalling the app usually brings it back." : e.Message; } catch (Exception e) { bad = e.Message; }
            try { BeginInvoke((Action)delegate { removing = false; softBusy = false; LoadSofts(); if (view == 13) ShowSofts(); if (bad == null && s.Package != null) Note("Uninstall", s.Key, s.Name, "Uninstalled", null); else if (bad == null && ran) WatchGone(s); if (bad != null) Message("Installed Apps", s.Name + " wasn't removed", bad); }); } catch { }
        }) { IsBackground = true }.Start();
    }

    // ---- disk cleanup
    void Tick(string id) { Spot s = spots.FirstOrDefault(x => x.Id == id); if (s == null || cleaning) return; s.On = !s.On; cleanText = null; ShowSpots(); }
    void ShowSpots()
    {
        Fill(cleanGrid, spots.Select(s => s.Id).ToList(), spots.Select(s => new[] { s.Name, s.About, s.Size == -1 ? "Measuring..." : s.Size == -2 ? "Unknown" : Cleaner.Big(s.Size) }).ToList(), spots.Select(s => !s.On).ToList(), spots.Select(s => (s.On ? "Selected" : "Not selected") + "\n" + Wrap(s.About) + (s.Paths.Length > 0 ? "\n\n" + string.Join("\n", s.Paths) : "")).ToArray(), -1, cleanPicked);
        cleanRun.ForeColor = cleaning || !spots.Any(s => s.On) ? Skin.Muted : Skin.Text; cleanScan.ForeColor = cleaning ? Skin.Muted : Skin.Text; cleanNote.ForeColor = Skin.Muted; cleanNote.Text = cleaning ? "Cleaning..." : cleanText ?? Cleaner.Big(spots.Where(s => s.On && s.Size > 0).Sum(s => s.Size)) + " selected";
    }
    void ScanSpots()
    {
        Dictionary<string, bool> on = spots.ToDictionary(s => s.Id, s => s.On); Spot[] l = Cleaner.Spots(); foreach (Spot s in l) if (on.ContainsKey(s.Id)) s.On = on[s.Id]; spots = l; ShowSpots();
        new Thread(delegate() { foreach (Spot s in l) { try { Cleaner.Measure(s); } catch (Exception) { s.Size = 0; } try { BeginInvoke((Action)delegate { if (view == 14 && spots == l) ShowSpots(); }); } catch { return; } } }) { IsBackground = true }.Start();
    }
    void CleanNow()
    {
        if (cleaning) return; if (running != null) { Message("Disk Cleanup", "A repair is running", "Wait for " + running.Name + " to finish first."); return; } Spot[] pick = spots.Where(s => s.On).ToArray(); if (pick.Length == 0) { Message("Disk Cleanup", "Nothing selected", "Click the things you want to clean up first."); return; }
        List<string> risk = new List<string>(); if (pick.Any(s => s.Id == "bin")) risk.Add("everything in the Recycle Bin"); if (pick.Any(s => s.Id == "dumps")) risk.Add("your crash dumps"); if (pick.Any(s => s.Id == "shaders")) risk.Add("the shader cache"); string text = "Deletes " + (pick.Length == 1 ? "1 item" : pick.Length + " items") + " for good" + (risk.Count > 0 ? ", including " + string.Join(" and ", risk) : "") + ". Files in use are skipped." + (pick.Any(s => s.Admin) ? " Windows asks for permission for some." : "");
        using (AskDialog d = new AskDialog("Disk Cleanup", "Clean up " + Cleaner.Big(pick.Where(s => s.Size > 0).Sum(s => s.Size)) + "?", text, "Clean Up")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        cleaning = true; ShowSpots(); string[] mine = pick.Where(s => !s.Admin).Select(s => s.Id).ToArray(), theirs = pick.Where(s => s.Admin).Select(s => s.Id).ToArray();
        new Thread(delegate()
        {
            long sum = 0; int left = 0; string note = ""; StringBuilder rest = new StringBuilder(); Action<string> say = delegate(string l) { string[] f = l.Trim().Split('\t'); long n; int k; if (f.Length == 3 && long.TryParse(f[1], out n) && int.TryParse(f[2], out k)) { sum += n; left += k; } };
            try { if (mine.Length > 0) Cleaner.Clean(mine, false, say); if (theirs.Length > 0) { NamedPipeServerStreamHolder h = new NamedPipeServerStreamHolder(); int rc = Toolbox.Start("clean:" + string.Join(",", theirs), delegate(string s) { rest.Append(s); }, ref h.Pipe, true); foreach (string l in rest.ToString().Split('\n')) say(l); if (rc != 0) note = ", but part of it didn't finish"; } }
            catch (Win32Exception e) { note = e.NativeErrorCode == 1223 ? ". Windows' own files were skipped without permission" : ". " + e.Message; } catch (Exception e) { note = ". " + e.Message; }
            try { BeginInvoke((Action)delegate { cleaning = false; if (sum > 0) Note("Cleanup", "clean", "Disk Cleanup", "Freed " + Cleaner.Big(sum), null); cleanText = "Freed " + Cleaner.Big(sum) + (left > 0 ? ", " + left + " files in use were skipped" : "") + note; ScanSpots(); }); } catch { }
        }) { IsBackground = true }.Start();
    }
    class NamedPipeServerStreamHolder { public System.IO.Pipes.NamedPipeServerStream Pipe; }
}
