// RevoScope - Core Walls: opens an app inside a Windows job that only has the chosen cores. Everything the app opens is held there too and can't leave.
// A second copy of RevoScope limits itself, opens the app and exits. No running program is opened or changed, so games started from a walled launcher are never touched.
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
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

class Wall { public string Name { get; set; } public string Exe { get; set; } public string Args { get; set; } public string Mask { get; set; } public string Place { get; set; } public bool Shortcut { get; set; } public bool Startup { get; set; } public string Off { get; set; } public ulong Bits() { ulong m; return ulong.TryParse(Mask, System.Globalization.NumberStyles.HexNumber, null, out m) ? m & Pins.Full : 0; } }   // Args: used when Windows starts. Off: the app's own startup entry that was turned off

static class Walls
{
    [StructLayout(LayoutKind.Sequential)] struct Limits { public long A, B; public uint Flags; public UIntPtr C, D; public uint E; public UIntPtr Affinity; public uint F, G; }
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int cls, ref Limits l, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run"; public static string Home = Path.GetDirectoryName(Session.Folder), Desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), RunName = "RevoScope Wall - ";
    static string FileName { get { return Path.Combine(Home, "Walls.json"); } }

    public static List<Wall> All() { try { List<Wall> l = File.Exists(FileName) ? new JavaScriptSerializer().Deserialize<List<Wall>>(File.ReadAllText(FileName)) : null; if (l != null) { l.RemoveAll(w => w == null || string.IsNullOrEmpty(w.Name) || Clean(w.Name) != w.Name || string.IsNullOrEmpty(w.Exe) || w.Bits() == 0); return l; } } catch (Exception) { } return new List<Wall>(); }
    static void Save(List<Wall> l) { Directory.CreateDirectory(Home); File.WriteAllText(FileName + ".new", new JavaScriptSerializer().Serialize(l), Encoding.UTF8); if (File.Exists(FileName)) File.Replace(FileName + ".new", FileName, null); else File.Move(FileName + ".new", FileName); }
    public static Wall For(string name) { return All().FirstOrDefault(w => w.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); }
    public static string Clean(string s) { char[] no = Path.GetInvalidFileNameChars(); s = new string((s ?? "").Where(c => !no.Contains(c)).ToArray()).Trim(' ', '.'); return s.Length > 60 ? s.Substring(0, 60).Trim() : s; }
    public static string Link(Wall w) { return Path.Combine(Desk, w.Name + " (" + Clean(w.Place) + ").lnk"); }
    static string Line(Wall w) { return "--wall \"" + w.Name + "\""; }

    // the shortcut and the startup entry follow what the wall says
    public static void Put(Wall w)
    {
        List<Wall> l = All(); Wall was = l.FirstOrDefault(x => x.Name.Equals(w.Name, StringComparison.OrdinalIgnoreCase)); if (was != null) { Clear(was); l.Remove(was); } l.Add(w); Save(l);
        if (w.Shortcut) { dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); dynamic k = sh.CreateShortcut(Link(w)); k.TargetPath = Application.ExecutablePath; k.Arguments = Line(w); k.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath); k.IconLocation = w.Exe + ",0"; k.Description = "Opens " + w.Name + " behind its core wall"; k.Save(); }
        if (w.Startup) using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue(RunName + w.Name, "\"" + Application.ExecutablePath + "\" " + Line(w) + " --start");
    }
    static void Clear(Wall w) { try { File.Delete(Link(w)); } catch (IOException) { } catch (UnauthorizedAccessException) { } using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue(RunName + w.Name, false); }
    public static void Drop(string name) { List<Wall> l = All(); Wall w = l.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (w == null) return; Clear(w); Own(w, true); l.Remove(w); Save(l); }
    public static void DropAll() { foreach (Wall w in All()) try { Drop(w.Name); } catch (Exception) { } }   // when RevoScope is uninstalled
    static string Nap { get { return Path.Combine(Home, "Walls at rest"); } }
    public static void Rest() { List<Wall> l = All(); foreach (Wall w in l) try { Clear(w); Own(w, true); } catch (Exception) { } if (l.Count > 0) File.WriteAllText(Nap, ""); }   // RevoScope is uninstalled, but the walls are kept for the next time
    public static void Wake() { try { if (!File.Exists(Nap)) return; File.Delete(Nap); } catch (Exception) { return; } foreach (Wall w in All()) try { if (w.Off != null) Own(w, false); Put(w); } catch (Exception) { } }
    public static bool Own(Wall w, bool on)   // the app's own startup entry: Windows would open the app outside the wall
    {
        string[] p = (w.Off ?? "").Split(new[] { '|' }, 3); if (p.Length < 3) return true; bool all = p[0] == "M"; int rc; try { rc = all ? Svcs.AsAdmin("--startup " + p[1] + " " + (on ? "on" : "off") + " \"" + p[2] + "\"") : Boots.Set(false, p[1], p[2], on); } catch (Win32Exception) { rc = 5; } return rc == 0;
    }

    static List<int> Live(string exe) { string t = Pins.Tail(exe); List<int> l = new List<int>(); foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))) using (p) if (Pins.Tail(Procs.PathOf(p.Id) ?? "") == t) l.Add(p.Id); return l; }
    public static int State(Wall w) { int s = 0; foreach (int id in Live(w.Exe)) { ulong m; bool k; if (Pins.Get(id, out m, out k)) { if (k && m == w.Bits()) return 2; s = 1; } } return s; }   // 0 closed, 1 open outside the wall, 2 behind it
    static bool Playing(string exe)
    {
        if (Path.GetFileName(exe).Equals("steam.exe", StringComparison.OrdinalIgnoreCase)) { object o = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "RunningAppID", 0); if (o is int && (int)o != 0) return true; } foreach (Process p in Process.GetProcesses()) using (p) if (p.Id > 4 && Pins.IsGame(Procs.PathOf(p.Id))) return true; return false;
    }
    static void Hold(ulong mask) { IntPtr j = CreateJobObject(IntPtr.Zero, null); if (j == IntPtr.Zero) throw new Win32Exception(); Limits l = new Limits { Flags = 0x10, Affinity = (UIntPtr)mask }; if (!SetInformationJobObject(j, 2, ref l, Marshal.SizeOf(typeof(Limits))) || !AssignProcessToJobObject(j, GetCurrentProcess())) throw new Win32Exception(); }   // 0x10: limit the cores
    static bool Say(string head, string text, string yes) { using (AskDialog d = new AskDialog("Core Walls", head, text, yes)) { d.StartPosition = FormStartPosition.CenterScreen; d.TopMost = true; d.ShowInTaskbar = true; return d.ShowDialog() == DialogResult.Yes; } }

    public static int Open(string name, bool start)   // runs in its own copy of RevoScope, because the limit can't be taken off again
    {
        Wall w = For(name); if (w == null) { if (!start) Say("This wall is gone", "Build it again in RevoScope: Processes, then Core Walls.", null); return 2; } if (!File.Exists(w.Exe)) { if (!start) Say(w.Name + " isn't there anymore", "It may have moved or been uninstalled. Change the wall in RevoScope: Processes, then Core Walls.", null); return 2; }
        List<int> live = Live(w.Exe); if (live.Count > 0 && start) return 0;
        if (live.Count > 0 && State(w) != 2)
        {
            if (Playing(w.Exe)) { Say("A game is still running", "Close it first, then open this again. " + w.Name + " has to restart to get behind its wall.", null); return 1; } if (!Say("Restart " + w.Name + "?", "It's open outside its wall, so it has to close and open again.", "Restart")) return 1;
            if (Path.GetFileName(w.Exe).Equals("steam.exe", StringComparison.OrdinalIgnoreCase)) using (Process.Start(new ProcessStartInfo(w.Exe, "-shutdown") { UseShellExecute = false })) { } else foreach (int id in live) try { using (Process p = Process.GetProcessById(id)) p.CloseMainWindow(); } catch (ArgumentException) { } catch (InvalidOperationException) { }
            for (int i = 0; i < 90 && Live(w.Exe).Count > 0; i++) Thread.Sleep(500); if (Live(w.Exe).Count > 0) { Say(w.Name + " didn't close", "Exit it yourself, for example from its icon by the clock, then open this again.", null); return 1; } Thread.Sleep(2000);
        }
        try { Hold(w.Bits()); using (Process.Start(new ProcessStartInfo(w.Exe, start ? w.Args ?? "" : "") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(w.Exe) })) { } return 0; }
        catch (Win32Exception e) { Say(w.Name + " didn't open", e.NativeErrorCode == 740 ? "It needs administrator rights, and a wall can't hold apps that do." : e.Message, null); return e.NativeErrorCode; }
    }

    public static List<KeyValuePair<string, string>> Launchers()   // the ones on this PC
    {
        string a = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), b = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), s = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamExe", null) as string; List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>();
        Action<string, string[]> add = delegate(string n, string[] f) { string x = f.FirstOrDefault(y => !string.IsNullOrEmpty(y) && File.Exists(y)); if (x != null) l.Add(new KeyValuePair<string, string>(n, Path.GetFullPath(x))); };
        add("Steam", new[] { s, a + @"\Steam\steam.exe" }); add("Epic Games Launcher", new[] { a + @"\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe", b + @"\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe" }); add("Battle.net", new[] { a + @"\Battle.net\Battle.net.exe" }); add("Ubisoft Connect", new[] { a + @"\Ubisoft\Ubisoft Game Launcher\UbisoftConnect.exe" }); add("GOG Galaxy", new[] { a + @"\GOG Galaxy\GalaxyClient.exe" }); add("EA App", new[] { b + @"\Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe" }); return l;
    }
}

partial class Form1
{
    readonly Button coreWalls = new Button(); Form wallForm; Grid wallGrid; string wallPicked;
    static Wall Thaw(string s) { try { return new JavaScriptSerializer().Deserialize<Wall>(s); } catch (Exception) { return null; } }
    static string Freeze(Wall w) { return w == null ? "-" : new JavaScriptSerializer().Serialize(w); }
    void WallButton() { coreWalls.Text = "Core Walls"; coreWalls.AutoSize = true; Flat(coreWalls); coreWalls.Visible = false; coreWalls.Click += delegate { OpenWalls(); }; }

    void OpenWalls()
    {
        if (wallForm != null) { wallForm.Activate(); return; } if (Chip == null || !Pins.Able) { Message("Core Walls", "Not available on this PC", NoMove); return; }
        int w = Skin.S(660), y = Skin.S(14); Form d = new Form { Text = "Core Walls", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Skin.Back, ForeColor = Skin.Text, Font = new Font("Segoe UI", 9.5f), KeyPreview = true };
        d.Controls.Add(new Label { Text = "A wall holds an app, and everything it opens, on the cores you pick. Unlike a rule, nothing inside can leave. Build one around a launcher like Steam and its games stay inside, without RevoScope ever touching a game.", UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), Skin.S(62)) }); y += Skin.S(68);
        Grid g = new Grid(); ContextMenuStrip m = new ContextMenuStrip(); Sheet(g, "Core walls", new[] { "App", "Cores", "Opens From", "Status" }, new[] { 24, 30, 22, 24 }, delegate(int i) { }, delegate(string k) { wallPicked = k; }, m); m.Items.Add("Open", null, delegate { OpenWall(); }); m.Items.Add("Change", null, delegate { Wall x = Walls.For(wallPicked ?? ""); if (x != null) BuildWall(x.Name, x.Exe); }); m.Items.Add("Remove", null, delegate { DropWall(); }); Dress(m); g.Dock = DockStyle.None; g.Visible = true; g.Bounds = new Rectangle(Skin.S(10), y, w - Skin.S(20), Skin.S(190)); d.Controls.Add(g); y += Skin.S(198);
        d.Controls.Add(new Label { Text = "Not for apps that need administrator rights. A game that a separate service opens, as some launchers and the Xbox app do, can end up outside the wall.", UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), Skin.S(42)) }); y += Skin.S(50);
        Button add = new Button { Text = "New Wall  \u25BE" }, open = new Button { Text = "Open" }, change = new Button { Text = "Change" }, drop = new Button { Text = "Remove" }, close = new Button { Text = "Close" }; add.SetBounds(Skin.S(18), y, Skin.S(112), Skin.S(32)); int bx = w - Skin.S(12); foreach (Button b in new[] { close, drop, change, open }) { bx -= Skin.S(98); b.SetBounds(bx, y, Skin.S(92), Skin.S(32)); } foreach (Button b in new[] { add, open, change, drop, close }) { Flat(b); d.Controls.Add(b); }
        ContextMenuStrip pick = new ContextMenuStrip(); foreach (KeyValuePair<string, string> l in Walls.Launchers()) { KeyValuePair<string, string> x = l; pick.Items.Add(x.Key, null, delegate { BuildWall(x.Key, x.Value); }); } if (pick.Items.Count > 0) pick.Items.Add(new ToolStripSeparator()); pick.Items.Add("Another App...", null, delegate { using (System.Windows.Forms.OpenFileDialog f = new System.Windows.Forms.OpenFileDialog { Filter = "Programs|*.exe;*.lnk", Title = "App to put behind a wall" }) if (f.ShowDialog(this) == DialogResult.OK) { string e = Boots.Target(f.FileName); BuildWall(Walls.Clean(Path.GetFileNameWithoutExtension(f.FileName)), e); } }); Dress(pick);
        add.Click += delegate { pick.Show(add, 0, add.Height); }; open.Click += delegate { OpenWall(); }; change.Click += delegate { Wall x = Walls.For(wallPicked ?? ""); if (x == null) Message("Core Walls", "Pick a wall first", "Click one in the list, then Change."); else BuildWall(x.Name, x.Exe); }; drop.Click += delegate { DropWall(); }; close.Click += delegate { d.Close(); }; d.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) d.Close(); };
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 2000 }; t.Tick += delegate { ShowWalls(); }; t.Start(); d.FormClosed += delegate { t.Dispose(); wallForm = null; wallGrid = null; m.Dispose(); pick.Dispose(); d.Dispose(); }; d.ClientSize = new Size(w, y + Skin.S(48)); d.StartPosition = FormStartPosition.Manual; d.Location = new Point(Left + (Width - d.Width) / 2, Math.Max(0, Top + (Height - d.Height) / 2)); wallForm = d; wallGrid = g; wallPicked = null; ShowWalls(); d.Show(this);
    }
    void ShowWalls()
    {
        if (wallGrid == null) return; List<Wall> l = Walls.All().OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase).ToList(); if (wallPicked == null && l.Count == 1) wallPicked = l[0].Name; if (!l.Any(w => w.Name == wallPicked)) wallPicked = null; string[] say = { "Closed", "Open outside the wall", "Behind the wall" };
        Fill(wallGrid, l.Select(w => w.Name).ToList(), l.Select(w => new[] { w.Name, CoreNames.Describe(Chip, w.Bits()), w.Shortcut && w.Startup ? "Shortcut, startup" : w.Shortcut ? "Shortcut" : w.Startup ? "Startup" : "Here only", say[Walls.State(w)] }).ToList(), l.Select(w => false).ToList(), l.Select(w => w.Exe).ToArray(), -1, wallPicked);
    }
    void BuildWall(string name, string exe)
    {
        const string title = "Core Walls"; name = Walls.Clean(name); if (name == "" || !File.Exists(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { Message(title, "That can't get a wall", "Pick an app's .exe file or a shortcut to one. Store apps don't work."); return; } string no = Pins.Refuse(Path.GetFileName(exe)); if (no != null) { Message(title, name + " can't get a wall", no); return; }
        Wall was = Walls.For(name), w; if (was == null && Pins.IsGame(exe) && !Pins.IsTool(exe)) { Message(title, "That's a game", "Build the wall around the launcher that opens it, like Steam. Then RevoScope never has to touch the game."); return; } int f = FastGroup(Chip); ulong start = was != null ? was.Bits() : f >= 0 ? CoreNames.Of(Chip.Clusters[f]) : Pins.Full;
        using (MoveDialog d = new MoveDialog(Chip, name, start, false, exe, "No anti-cheat maker has approved this, so it's at your own risk.", true, was == null || was.Shortcut, was != null && was.Startup)) { if (d.ShowDialog(this) != DialogResult.Yes) return; string place = CoreNames.Describe(Chip, d.Mask); Cluster k = Chip.Clusters.FirstOrDefault(c => CoreNames.Of(c) == d.Mask); w = new Wall { Name = name, Exe = exe, Mask = d.Mask.ToString("X"), Place = k != null && Chip.Clusters.Count > 1 ? k.Name : "Walled", Shortcut = d.Keep, Startup = d.Locked, Args = was == null ? "" : was.Args, Off = was == null ? null : was.Off }; }
        if (w.Startup && w.Off == null) { Boot b = Boots.Sample(new List<Proc>()).FirstOrDefault(x => x.On && x.List != "Store" && Pins.Tail(x.File ?? "") == Pins.Tail(exe)); if (b != null) { w.Off = b.Key; string file, args; Tasks.Split(b.Command, out file, out args); if (b.List != "StartupFolder") w.Args = args; if (!Walls.Own(w, false)) { w.Off = null; Message(title, name + " still starts by itself too", "Windows wasn't allowed to turn off its own startup entry. Turn it off on the Startup Apps page, or it opens outside the wall."); } } }
        else if (!w.Startup && w.Off != null) { Walls.Own(w, true); w.Off = null; }
        try { Walls.Put(w); } catch (Exception e) { Message(title, "The wall wasn't saved", e.Message); return; } Note("Wall", name, name, (was == null ? "Built a wall: " : "Changed its wall: ") + CoreNames.Describe(Chip, w.Bits()), Freeze(was)); wallPicked = name; ShowWalls();
    }
    void OpenWall() { Wall w = Walls.For(wallPicked ?? ""); if (w == null) { Message("Core Walls", "Pick a wall first", "Click one in the list, then Open."); return; } try { using (Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--wall \"" + w.Name + "\"") { UseShellExecute = false })) { } } catch (Win32Exception e) { Message("Core Walls", w.Name + " didn't open", e.Message); } }
    void DropWall()
    {
        Wall w = Walls.For(wallPicked ?? ""); if (w == null) { Message("Core Walls", "Pick a wall first", "Click one in the list, then Remove."); return; } using (AskDialog d = new AskDialog("Core Walls", "Take down the wall around " + w.Name + "?", "Its shortcut and startup entry go too." + (w.Off != null ? " Its own startup entry is turned back on." : "") + (Walls.State(w) == 2 ? " It stays behind the wall until you close it." : ""), "Remove")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        try { Walls.Drop(w.Name); } catch (Exception e) { Message("Core Walls", "The wall wasn't removed", e.Message); return; } Note("Wall", w.Name, w.Name, "Removed its wall: " + CoreNames.Describe(Chip, w.Bits()), Freeze(w)); ShowWalls();
    }
    int UndoWall(Change c) { Wall now = Walls.For(c.Id), old = c.Old == "-" ? null : Thaw(c.Old); if (c.Old != "-" && old == null) return 13; if (old == null) Walls.Drop(c.Id); else { if (now != null && now.Off != null && old.Off == null) Walls.Own(now, true); if (old.Off != null) Walls.Own(old, false); Walls.Put(old); } ShowWalls(); return 0; }
    public void TestWall(string file) { using (MoveDialog d = new MoveDialog(Chip, "Steam", FastGroup(Chip) < 0 ? Pins.Full : CoreNames.Of(Chip.Clusters[FastGroup(Chip)]), false, @"C:\Program Files (x86)\Steam\steam.exe", "No anti-cheat maker has approved this, so it's at your own risk.", true, true, true)) { d.Show(this); Application.DoEvents(); using (Bitmap b = new Bitmap(d.Width, d.Height)) { d.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".wall.png"); } } OpenWalls(); Application.DoEvents(); using (Bitmap b = new Bitmap(wallForm.Width, wallForm.Height)) { wallForm.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".walls.png"); } wallForm.Close(); }
}
