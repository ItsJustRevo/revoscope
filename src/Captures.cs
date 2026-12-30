// RevoScope - captures on the Games page: hotkeys, starting and stopping, the report list, deleting and comparing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

static class HotKey   // stored as modifiers << 16 | key. Modifiers: 1 Alt, 2 Ctrl, 4 Shift
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    public const int Capture = 0x60078, Overlay = 0x60079;   // Ctrl+Shift+F9 and Ctrl+Shift+F10
    public static bool Set(IntPtr h, int id, int v) { UnregisterHotKey(h, id); return v == 0 || RegisterHotKey(h, id, (uint)(v >> 16) | 0x4000, (uint)(v & 0xFFFF)); }
    public static void Clear(IntPtr h, int id) { UnregisterHotKey(h, id); }
    public static string Name(int v)
    {
        if (v == 0) return "None"; Keys k = (Keys)(v & 0xFFFF); string n = k >= Keys.D0 && k <= Keys.D9 ? ((char)k).ToString() : k >= Keys.NumPad0 && k <= Keys.NumPad9 ? "Num " + (k - Keys.NumPad0) : k == Keys.Prior ? "Page Up" : k == Keys.Next ? "Page Down" : k == Keys.Scroll ? "Scroll Lock" : k.ToString().Replace("Oem", "");
        int m = v >> 16; return ((m & 2) != 0 ? "Ctrl+" : "") + ((m & 1) != 0 ? "Alt+" : "") + ((m & 4) != 0 ? "Shift+" : "") + n;
    }
    // a bare letter or number would stop working in every game
    public static bool Fine(int v) { Keys k = (Keys)(v & 0xFFFF); return ((v >> 16) & 3) != 0 || (k >= Keys.F1 && k <= Keys.F24) || (k >= Keys.NumPad0 && k <= Keys.Divide) || k == Keys.Pause || k == Keys.Scroll || k == Keys.Insert || k == Keys.Home || k == Keys.End || k == Keys.Prior || k == Keys.Next; }
}

class KeysDialog : Form
{
    readonly Button[] keys = { new Button(), new Button() }; readonly Label note = new Label(); readonly int[] now; int waiting = -1; public Action<int, int> Changed;
    static readonly string[] What = { "Start or Stop a Capture", "Hide or Show the Overlay" };
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
    public KeysDialog(int capture, int overlay, Pick limit, CheckBox sound, CheckBox autoSess, Pick minSess, Pick keepSess, CheckBox notifySess)
    {
        now = new[] { capture, overlay }; Text = "Hotkeys & Captures"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f); ClientSize = new Size(Skin.S(470), Skin.S(418)); KeyPreview = true;
        for (int i = 0; i < 2; i++)
        {
            int n = i; Controls.Add(new Label { Text = What[i], Location = new Point(Skin.S(18), Skin.S(24 + i * 42)), AutoSize = true }); Button b = keys[i]; b.Location = new Point(Skin.S(230), Skin.S(17 + i * 42)); b.Size = new Size(Skin.S(220), Skin.S(32)); b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.AccessibleName = What[i]; b.Text = HotKey.Name(now[i]); b.Click += delegate { Wait(n); }; Controls.Add(b);
        }
        Controls.Add(new Label { Text = "Stop a Capture Automatically After", Location = new Point(Skin.S(18), Skin.S(112)), AutoSize = true }); limit.Location = new Point(Skin.S(230), Skin.S(104)); Controls.Add(limit); sound.Location = new Point(Skin.S(20), Skin.S(148)); Controls.Add(sound);
        Controls.Add(new Panel { Location = new Point(Skin.S(18), Skin.S(180)), Size = new Size(Skin.S(434), 1), BackColor = Skin.Line });
        Controls.Add(new Label { Text = "Full Game Sessions", Location = new Point(Skin.S(18), Skin.S(190)), AutoSize = true, ForeColor = Skin.Muted });
        autoSess.Location = new Point(Skin.S(20), Skin.S(214)); Controls.Add(autoSess);
        Controls.Add(new Label { Text = "Save a Full Session After", Location = new Point(Skin.S(18), Skin.S(250)), AutoSize = true }); minSess.Location = new Point(Skin.S(230), Skin.S(242)); Controls.Add(minSess);
        Controls.Add(new Label { Text = "Keep Full Game Sessions", Location = new Point(Skin.S(18), Skin.S(290)), AutoSize = true }); keepSess.Location = new Point(Skin.S(230), Skin.S(282)); Controls.Add(keepSess);
        notifySess.Location = new Point(Skin.S(20), Skin.S(322)); Controls.Add(notifySess);
        note.Location = new Point(Skin.S(18), Skin.S(350)); note.Size = new Size(Skin.S(434), Skin.S(28)); note.ForeColor = Skin.Muted; note.Text = "Click a key to change it. The key you pick won't reach your games."; Controls.Add(note);
        Button done = new Button { Text = "Done", Location = new Point(Skin.S(360), Skin.S(378)), Size = new Size(Skin.S(90), Skin.S(30)), FlatStyle = FlatStyle.Flat, BackColor = Skin.Panel }; done.FlatAppearance.BorderColor = Skin.Accent; done.Click += delegate { Close(); }; Controls.Add(done);
        FormClosing += delegate { Controls.Remove(limit); Controls.Remove(sound); Controls.Remove(autoSess); Controls.Remove(minSess); Controls.Remove(keepSess); Controls.Remove(notifySess); };   // reused the next time
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4); }
    public string Try(int n, Keys k) { Wait(n); Message m = new Message(); ProcessCmdKey(ref m, k); return note.Text; }   // test mode
    void Tell(string s, bool bad) { note.Text = s; note.ForeColor = bad ? Skin.Warm : Skin.Muted; }
    void Wait(int n) { Rest(); waiting = n; keys[n].Text = "Press the new keys..."; keys[n].FlatAppearance.BorderColor = Skin.Accent; Tell("Esc keeps the old one. Delete turns the hotkey off.", false); }
    void Rest() { for (int i = 0; i < 2; i++) { keys[i].Text = HotKey.Name(now[i]); keys[i].FlatAppearance.BorderColor = Skin.Line; } waiting = -1; }
    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        if (waiting < 0) { if (k == Keys.Escape) { Close(); return true; } return base.ProcessCmdKey(ref m, k); }
        Keys key = k & Keys.KeyCode; if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin) return true; int n = waiting;
        if (k == Keys.Escape) { Rest(); Tell("Nothing changed.", false); return true; }
        int v = k == Keys.Delete ? 0 : ((k & Keys.Alt) != 0 ? 1 : 0) << 16 | ((k & Keys.Control) != 0 ? 2 : 0) << 16 | ((k & Keys.Shift) != 0 ? 4 : 0) << 16 | (int)key;
        if (v != 0 && !HotKey.Fine(v)) { Tell("Add Ctrl or Alt, or use a function key. A plain key would stop working in your games.", true); return true; }
        if (v != 0 && v == now[1 - n]) { Tell("That's already used for the other one.", true); return true; }
        bool free = HotKey.Set(Handle, 9, v); HotKey.Clear(Handle, 9); if (!free) { Tell(HotKey.Name(v) + " is taken by Windows or another program. Try a different one.", true); return true; }
        now[n] = v; Rest(); Tell(v == 0 ? "Turned off." : "Saved.", false); if (Changed != null) Changed(n, v); return true;
    }
}

partial class Form1
{
    class Cut { public long[] Counts; public string Path, Exe; public bool Over; public Recording From; public double A, B; public DateTime Asked = DateTime.Now; public string Base; }
    readonly Button captureButton = new Button(), keysButton = new Button(), saveCut = new Button(), zoomCut = new Button(), openCsv = new Button(), delReport = new Button(); readonly Pick limitBox = new Pick(), sessionMinBox = new Pick(), sessionKeepBox = new Pick(); readonly CheckBox soundBox = new CheckBox(), autoSessionBox = new CheckBox(), sessionNotifyBox = new CheckBox();
    readonly CaptureView cutView = new CaptureView(); readonly List<Cut> cuts = new List<Cut>(); double captureFrom = double.NaN; int captureKey, overlayKey; readonly HashSet<string> taken = new HashSet<string>(); bool filling, sessionSync; readonly ContextMenuStrip listMenu = new ContextMenuStrip();
    static readonly int[] Limits = { 0, 30, 60, 120, 300, 600 }, SessionMins = { 1, 2, 5, 10 }, SessionKeeps = { 0, 10, 25, 50 }; const string Tail = " - capture ";

    void BuildCaptures(Panel pad)
    {
        captureKey = Setting("KeyCapture", HotKey.Capture); overlayKey = Setting("KeyOverlay", HotKey.Overlay);
        captureButton.Text = "Start Capture"; keysButton.Text = "Hotkeys & Captures"; keysButton.UseMnemonic = false; saveCut.Text = "Save Selection as Capture"; zoomCut.Text = "Zoom to Selection"; shareCard.Text = "Share Card"; openCsv.Text = "Open in Excel"; delReport.Text = "Delete"; foreach (Button b in new[] { captureButton, keysButton, saveCut, zoomCut, shareCard, openCsv, delReport }) { b.AutoSize = true; Flat(b); }
        captureButton.Click += delegate { ToggleCapture(); }; keysButton.Click += delegate { EditKeys(); }; shareCard.Click += delegate { ShareCurrentCard(); };
        Drop(limitBox, "Stop a capture by itself after", new[] { "Never", "30 Seconds", "1 Minute", "2 Minutes", "5 Minutes", "10 Minutes" }, Skin.S(220)); limitBox.SelectedIndex = Math.Max(0, Array.IndexOf(Limits, Setting("CaptureLimit", 0))); limitBox.SelectedIndexChanged += delegate { if (TestMode == 0) Remember("CaptureLimit", Limits[limitBox.SelectedIndex]); };
        soundBox.Text = "Play a Sound When a Capture Starts and Stops"; soundBox.AutoSize = true; soundBox.Checked = Setting("CaptureSound", 1) == 1; soundBox.CheckedChanged += delegate { if (TestMode == 0) Remember("CaptureSound", soundBox.Checked ? 1 : 0); };
        autoSessionBox.Text = "Auto-Save Full Game Sessions"; autoSessionBox.AutoSize = true; autoSessionBox.Checked = Setting("AutoSession", 1) == 1; autoSessionBox.CheckedChanged += delegate { if (!sessionSync) SetAutoSession(autoSessionBox.Checked); };
        Drop(sessionMinBox, "Save a full game session after", new[] { "1 Minute", "2 Minutes", "5 Minutes", "10 Minutes" }, Skin.S(220)); sessionMinBox.SelectedIndex = Math.Max(0, Array.IndexOf(SessionMins, Setting("SessionMinMins", 2))); sessionMinBox.SelectedIndexChanged += delegate { if (!sessionSync && sessionMinBox.SelectedIndex >= 0) SetSessionMin(SessionMins[sessionMinBox.SelectedIndex]); };
        Drop(sessionKeepBox, "Keep full game sessions", new[] { "Keep All", "Last 10", "Last 25", "Last 50" }, Skin.S(220)); sessionKeepBox.SelectedIndex = Math.Max(0, Array.IndexOf(SessionKeeps, Setting("SessionKeep", 0))); sessionKeepBox.SelectedIndexChanged += delegate { if (!sessionSync && sessionKeepBox.SelectedIndex >= 0) SetSessionKeep(SessionKeeps[sessionKeepBox.SelectedIndex]); };
        sessionNotifyBox.Text = "Notify When a Game Session Is Saved"; sessionNotifyBox.AutoSize = true; sessionNotifyBox.Checked = Setting("SessionNotify", 1) == 1; sessionNotifyBox.CheckedChanged += delegate { if (!sessionSync) SetSessionNotify(sessionNotifyBox.Checked); };
        SyncSessionControls();
        FlowLayoutPanel row = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Skin.S(40), WrapContents = false }; row.Controls.AddRange(new Control[] { saveCut, zoomCut, shareCard, delReport, openCsv }); ElementHost host = new ElementHost { Dock = DockStyle.Top, Height = Skin.S(280), BackColor = Skin.Back, AccessibleName = "Frame rate and frame times of the selected report", Child = cutView }; cutHost = host;
        pad.Controls.Add(host); pad.Controls.Add(row); BuildGlance(pad); cutView.Picked += delegate { CutButtons(); }; saveCut.Click += delegate { string s = list.SelectedItem as string; if (cutView.Has && s != null) Write(new Cut { From = cutView.R, A = cutView.A, B = cutView.B, Base = Root(s) }, true); };
        zoomCut.Click += delegate { cutView.Zoom(); CutButtons(); }; delReport.Click += delegate { DeleteReports(); }; list.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Delete) DeleteReports(); };
        openCsv.Click += delegate { string f = Path.Combine(Session.Folder, list.SelectedItem + ".csv"); try { Process.Start(f); } catch { try { Process.Start("notepad.exe", "\"" + f + "\""); } catch { } } };
        list.SelectionMode = SelectionMode.MultiExtended; list.DrawMode = DrawMode.OwnerDrawFixed; list.ItemHeight = Skin.S(26);
        listMenu.ShowImageMargin = false; listMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColors()); list.ContextMenuStrip = listMenu;
        list.MouseDown += delegate(object o, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            int idx = list.IndexFromPoint(e.Location);
            if (idx >= 0 && !list.GetSelected(idx)) { list.ClearSelected(); list.SelectedIndex = idx; }
        };
        listMenu.Opening += delegate
        {
            listMenu.Items.Clear(); listMenu.BackColor = Skin.Panel;
            int n = list.SelectedItems.Count; string s = list.SelectedItem as string;
            Action<string, Color, EventHandler> addItem = (text, color, handler) => { ToolStripItem it = listMenu.Items.Add(text, null, handler); it.ForeColor = color; it.BackColor = Skin.Panel; };
            Color hot = Button.Mix(Skin.Hot, Color.White, 0.35);
            if (n == 1 && s != null)
            {
                addItem("Share Report Card...", Skin.Accent, delegate { ShareCurrentCard(); });
                addItem("View Trends", Skin.Text, delegate { OpenTrends(GameOf(s)); });
                addItem("Copy Report", Skin.Text, delegate { try { if (report.Text.Length > 0) Clipboard.SetText(report.Text); } catch { } });
                if (File.Exists(Path.Combine(Session.Folder, s + ".csv"))) addItem("Open in Excel", Skin.Text, delegate { openCsv.PerformClick(); });
                addItem("Show in Folder", Skin.Text, delegate { try { string p = Path.Combine(Session.Folder, s + ".txt"); if (File.Exists(p)) Process.Start("explorer.exe", "/select,\"" + p + "\""); else Process.Start(Session.Folder); } catch { } });
                listMenu.Items.Add(new ToolStripSeparator());
                addItem("Delete", hot, delegate { DeleteReports(); });
            }
            else if (n >= 2)
            {
                if (s != null) addItem("View Trends", Skin.Text, delegate { OpenTrends(GameOf(s)); });
                addItem("Copy Comparison", Skin.Text, delegate { try { if (report.Text.Length > 0) Clipboard.SetText(report.Text); } catch { } });
                addItem("Open Folder", Skin.Text, delegate { try { Directory.CreateDirectory(Session.Folder); Process.Start(Session.Folder); } catch { } });
                listMenu.Items.Add(new ToolStripSeparator());
                addItem("Delete " + n, hot, delegate { DeleteReports(); });
            }
            else
            {
                addItem("Open Folder", Skin.Text, delegate { try { Directory.CreateDirectory(Session.Folder); Process.Start(Session.Folder); } catch { } });
            }
        };
        list.DrawItem += delegate(object o, DrawItemEventArgs e)
        {
            if (e.Index < 0) return; string s = (string)list.Items[e.Index]; bool on = (e.State & DrawItemState.Selected) != 0; int at = s.IndexOf(Tail); using (SolidBrush b = new SolidBrush(on ? Skin.Pick : Skin.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
            string t = at > 0 ? "Capture " + s.Substring(at + Tail.Length) : When(s) + (s.Length > 16 ? "   " + s.Substring(16) : ""); int x = Skin.S(at > 0 ? 28 : 8); TextRenderer.DrawText(e.Graphics, t, list.Font, new Rectangle(e.Bounds.X + x, e.Bounds.Y, e.Bounds.Width - x, e.Bounds.Height), on ? Skin.Text : at > 0 ? Skin.Accent : Skin.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
    }
    ElementHost cutHost;
    static string When(string s) { DateTime t; return s.Length > 15 && DateTime.TryParseExact(s.Substring(0, 15), "yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t) ? t.ToString("MMM d, h:mm tt") : s; }
    static string Root(string s) { int i = s.IndexOf(Tail); return i > 0 ? s.Substring(0, i) : s; }
    static int Nth(string s) { int i = s.IndexOf(Tail), n; return i > 0 && int.TryParse(s.Substring(i + Tail.Length), out n) ? n : 0; }
    static string GameOf(string s) { string r = Root(s); return r.Length > 16 ? r.Substring(16).Trim() : r; }
    void CutButtons() { string s = list.SelectedItem as string; int n = list.SelectedItems.Count; saveCut.ForeColor = n == 1 && cutView.Has ? Skin.Text : Skin.Muted; zoomCut.ForeColor = cutView.Zoomed || cutView.Has ? Skin.Text : Skin.Muted; zoomCut.Text = cutView.Zoomed ? "Show All" : "Zoom to Selection"; shareCard.ForeColor = n == 1 ? Skin.Text : Skin.Muted; openCsv.Visible = n == 1 && File.Exists(Path.Combine(Session.Folder, s + ".csv")); delReport.ForeColor = n > 0 ? Skin.Text : Skin.Muted; delReport.Text = n > 1 ? "Delete " + n : "Delete"; GlanceView(); }

    void ShowReport()
    {
        if (filling) return; string[] s = list.SelectedItems.Cast<string>().ToArray();
        if (s.Length > 1)   // two or more: side by side
        {
            List<KeyValuePair<string, Recording>> all = new List<KeyValuePair<string, Recording>>(); foreach (string x in s.Take(5)) { Recording r = Recording.Load(Path.Combine(Session.Folder, x)); if (r != null) all.Add(new KeyValuePair<string, Recording>(Nth(x) > 0 ? "Capture " + Nth(x) : "Full, " + When(x), r)); }
            cutView.Show(all.Count == 0 ? null : all[0].Value); report.Text = all.Count < 2 ? "Pick at least two reports that have a graph to compare them." : Recording.Compare(all) + (all.Count < s.Length ? "\r\n  Some of the picked reports have no frame data and were left out." : "") + "\r\n  The graph shows the first one."; CutButtons(); return;
        }
        if (s.Length == 1) { string p = Path.Combine(Session.Folder, s[0]); try { report.Text = File.ReadAllText(p + ".txt"); } catch (IOException) { report.Text = ""; } report.Select(0, 0); cutView.Show(Recording.Load(p)); } else cutView.Show(null); CutButtons();
    }

    void DeleteReports()
    {
        string[] s = list.SelectedItems.Cast<string>().ToArray(); if (s.Length == 0) return;
        if (MessageBox.Show(this, (s.Length == 1 ? "Move this report to the Recycle Bin?\r\n\r\n" + s[0] : "Move these " + s.Length + " reports to the Recycle Bin?\r\n\r\n" + string.Join("\r\n", s.Take(8)) + (s.Length > 8 ? "\r\n..." : "")), "Delete", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return; Remove(s);
    }
    void Remove(string[] s)
    {
        bool ok = Bin.Send(s.SelectMany(x => new[] { ".txt", ".csv", ".frames" }.Select(e => Path.Combine(Session.Folder, x + e)))); int at = list.SelectedIndex; list.ClearSelected(); ShowSessions(null); if (list.Items.Count > 0) { list.ClearSelected(); list.SelectedIndex = Math.Min(Math.Max(0, at), list.Items.Count - 1); } if (!ok) report.Text = "Some files couldn't be deleted. They may be open in another program.";
    }

    void SyncSessionControls() { bool on = autoSessionBox.Checked; sessionMinBox.Enabled = sessionKeepBox.Enabled = sessionNotifyBox.Enabled = on; }
    void SetAutoSession(bool on)
    {
        sessionSync = true; try { autoSessionBox.Checked = on; SyncSessionControls(); } finally { sessionSync = false; }
        if (TestMode == 0) Remember("AutoSession", on ? 1 : 0);
        if (list.Items.Count == 0 && view == 5) ShowSessions(null);
    }
    void SetSessionMin(int mins)
    {
        int i = Array.IndexOf(SessionMins, mins); if (i < 0) return;
        sessionSync = true; try { sessionMinBox.SelectedIndex = i; } finally { sessionSync = false; }
        if (TestMode == 0) Remember("SessionMinMins", mins);
        if (list.Items.Count == 0 && view == 5) ShowSessions(null);
    }
    void SetSessionKeep(int keep)
    {
        int i = Array.IndexOf(SessionKeeps, keep); if (i < 0) return;
        sessionSync = true; try { sessionKeepBox.SelectedIndex = i; } finally { sessionSync = false; }
        if (TestMode == 0) Remember("SessionKeep", keep);
    }
    void SetSessionNotify(bool on)
    {
        sessionSync = true; try { sessionNotifyBox.Checked = on; } finally { sessionSync = false; }
        if (TestMode == 0) Remember("SessionNotify", on ? 1 : 0);
    }
    void PruneSessions()
    {
        if (TestMode != 0) return;
        int keep = Setting("SessionKeep", 0); if (keep <= 0 || !Directory.Exists(Session.Folder)) return;
        string[] drop = Directory.GetFiles(Session.Folder, "*.txt").Select(Path.GetFileNameWithoutExtension).Where(x => Nth(x) == 0).OrderByDescending(x => Root(x)).Skip(keep).ToArray();
        if (drop.Length == 0) return;
        Bin.Send(drop.SelectMany(x => new[] { ".txt", ".csv", ".frames" }.Select(e => Path.Combine(Session.Folder, x + e))));
    }

    // ---- hotkeys
    void SetKeys() { if (TestMode != 0) return; HotKey.Set(Handle, 1, overlayKey); HotKey.Set(Handle, 3, soundKey); if (!HotKey.Set(Handle, 2, captureKey) && !keyTold) { keyTold = true; tray.ShowBalloonTip(8000, "Capture hotkey not available", HotKey.Name(captureKey) + " is used by another program. Pick a different one under Gaming, Hotkeys & Captures.", ToolTipIcon.Warning); } }
    bool keyTold;
    void EditKeys()
    {
        HotKey.Clear(Handle, 1); HotKey.Clear(Handle, 2); HotKey.Clear(Handle, 3);
        using (KeysDialog d = new KeysDialog(captureKey, overlayKey, limitBox, soundBox, autoSessionBox, sessionMinBox, sessionKeepBox, sessionNotifyBox)) { d.Changed = (n, v) => { if (n == 0) { captureKey = v; Remember("KeyCapture", v); } else { overlayKey = v; Remember("KeyOverlay", v); } }; d.ShowDialog(this); } keyTold = false; SetKeys(); if (list.Items.Count == 0) ShowSessions(null);
    }

    // ---- capturing
    static void Tone(bool up)   // two short notes, rising or falling
    {
        const int rate = 22050, len = rate / 11; MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m); w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + len * 4); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(len * 4);
        for (int i = 0; i < len * 2; i++) { double f = i < len == up ? 660 : 990, e = Math.Sin(Math.PI * (i % len) / len); w.Write((short)(Math.Sin(i * f * 2 * Math.PI / rate) * e * 5200)); } m.Position = 0; new System.Media.SoundPlayer(m).Play();
    }
    long[] captureCounts;
    bool Capturing { get { return !double.IsNaN(captureFrom); } }
    void ToggleCapture()
    {
        if (Capturing) { StopCapture(); return; }
        if (session == null || session.Rec.Count == 0) { tray.ShowBalloonTip(5000, "Nothing to capture", session == null ? "Start a game first. RevoScope hasn't found one yet." : "The game's frames aren't being measured yet. Try again in a few seconds.", ToolTipIcon.Info); return; }
        captureFrom = session.Rec.Now; long[] had = GameCounts(); captureCounts = had == null ? null : (long[])had.Clone(); paths.Clear(); pathOver = 0; captureButton.Text = "Stop Capture"; captureButton.FlatAppearance.BorderColor = Skin.Hot; if (soundBox.Checked && TestMode == 0) Tone(true);
    }
    void StopCapture()
    {
        if (!Capturing) return; if (session != null) cuts.Add(new Cut { Exe = session.Game.Exe, Counts = Since(GameCounts(), captureCounts), From = session.Rec, A = captureFrom, B = session.Rec.Now, Base = session.FileName, Path = paths.Count == 0 ? "" : paths.OrderByDescending(p => p.Value).First().Key, Over = pathOver * 2 > paths.Values.Sum() }); captureFrom = double.NaN; captureButton.Text = "Start Capture"; captureButton.FlatAppearance.BorderColor = Skin.Line; if (soundBox.Checked && TestMode == 0) Tone(false);
    }
    readonly Dictionary<string, int> paths = new Dictionary<string, int>(); int pathOver;   // display path and overlay place during the running capture
    void CountPath(FrameStats f, bool over) { if (!Capturing || f == null || string.IsNullOrEmpty(f.Mode)) return; int n; paths.TryGetValue(f.Mode, out n); paths[f.Mode] = n + 1; if (over) pathOver++; }
    void CaptureTick()   // with every new set of readings
    {
        int limit = Limits[limitBox.SelectedIndex]; if (Capturing && limit > 0 && session != null && session.Rec.Now - captureFrom >= limit * 1000) { double b = captureFrom + limit * 1000; StopCapture(); cuts[cuts.Count - 1].B = b; }
        FlushCuts(false);
    }
    void FlushCuts(bool all) { foreach (Cut c in cuts.Where(x => all || x.From.Length >= x.B || (DateTime.Now - x.Asked).TotalSeconds > 6).ToList()) { cuts.Remove(c); Write(c, false); } }   // the last frames arrive a moment after the key press

    void Write(Cut c, bool byHand)
    {
        Recording r = c.From.Slice(c.A, c.B); r.Route = c.Path ?? ""; r.Overlay = c.Over; Unlag(r, c); if (c.Exe != null) r.Places = RanWhere(c.Counts, out r.Share); if (r.Count < 60) { tray.ShowBalloonTip(5000, "Capture too short", "It has almost no frames, so it wasn't saved.", ToolTipIcon.Info); return; }
        int n = 1; while (taken.Contains(c.Base + Tail + n) || File.Exists(Path.Combine(Session.Folder, c.Base + Tail + n + ".txt"))) n++; string name = c.Base + Tail + n; taken.Add(name); if (!byHand) c.From.Marks.Add(new[] { c.A, c.B }); if (Nth(r.Name) > 0 || r.Name.StartsWith("20")) r.Name = Root(r.Name).Length > 16 ? Root(r.Name).Substring(16) : r.Name;
        Action save = delegate { Directory.CreateDirectory(Session.Folder); string p = Path.Combine(Session.Folder, name); r.SaveCsv(p + ".csv"); File.WriteAllText(p + ".txt", r.Text("Capture " + n), Encoding.UTF8); };
        Action<string> after = bad =>
        {
            if (bad != null) { tray.ShowBalloonTip(8000, "The capture couldn't be saved", bad, ToolTipIcon.Warning); return; } if (view == 5) ShowSessions(byHand ? name : null); if (!byHand) TrialCapture(name, r); Recording.Figures f = r.Work(0, r.Length); lastCapture = name; if (!byHand && TestMode == 0 && game == null) tray.ShowBalloonTip(6000, "Capture " + n + " saved", f.Fps.ToString("0") + " FPS average, 1% low " + (double.IsNaN(f.Low1) ? "-" : f.Low1.ToString("0")), ToolTipIcon.Info);
        };
        if (closing || byHand) { try { save(); after(null); } catch (Exception e) { if (!closing) after(e.Message); } return; }
        ThreadPool.QueueUserWorkItem(delegate { string bad = null; try { save(); } catch (Exception e) { bad = e.Message; } try { BeginInvoke((Action)delegate { after(bad); }); } catch { } });   // away from the window, so nothing hitches while you play
    }
    string lastCapture;

    // test mode: captures from a stand-in game, with the same message a real hotkey sends
    public void CaptureTest(int pid)
    {
        Session.Folder = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "..", "obj", "shots", "sessions"); SelfTest(pid); Game g = game; session = new Session { Game = g }; Action<int, Action> later = (ms, a) => { System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = ms }; t.Tick += delegate { t.Stop(); a(); }; t.Start(); };
        Action press = delegate { SendMessage(Handle, 0x312, (IntPtr)2, null); }; later(8000, press); later(14000, press); later(17000, press); later(21000, press); later(26000, delegate { EndGame(); SaveSession(); SetView(5); }); later(29000, delegate { list.ClearSelected(); for (int i = 0; i < list.Items.Count; i++) if (Nth((string)list.Items[i]) == 0) list.SelectedIndex = i; }); later(31000, delegate { cutView.Select(9000, 13000); });
        later(32000, delegate
        {
            StringBuilder o = new StringBuilder(); saveCut.PerformClick(); o.AppendLine("after saving a selection: " + string.Join(" | ", list.Items.Cast<string>()) + "; selected " + list.SelectedItem); list.ClearSelected(); for (int i = 1; i < list.Items.Count; i++) list.SetSelected(i, true); o.AppendLine(report.Text);
            Remove(new[] { (string)list.Items[2] }); o.AppendLine("after deleting capture 2: " + string.Join(" | ", list.Items.Cast<string>()) + "; files " + Directory.GetFiles(Session.Folder).Length);
            KeysDialog d = new KeysDialog(captureKey, overlayKey, limitBox, soundBox, autoSessionBox, sessionMinBox, sessionKeepBox, sessionNotifyBox); d.Changed = (n, v) => o.AppendLine("changed " + n + " to " + HotKey.Name(v)); d.Show(); foreach (Keys k in new[] { Keys.G, Keys.F10 | Keys.Control | Keys.Shift, Keys.Tab | Keys.Alt, Keys.F8, Keys.Delete, Keys.K | Keys.Control | Keys.Alt }) o.AppendLine(k + ": " + d.Try(0, k));
            using (Bitmap b = new Bitmap(d.Width, d.Height)) { d.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(Path.Combine(Session.Folder, "keys.png")); } d.Close(); File.WriteAllText(Path.Combine(Session.Folder, "test.log"), o.ToString());
        });
    }
}
