// RevoScope - choosing which cores an app may use.
// Normal moves use Windows' CPU sets: Windows keeps the app on those cores, and the app can still choose for itself. "Lock" uses the affinity Task Manager sets.
// Only apps you pick are touched, plus busy background apps if you turn on keeping the fast cores clear. Windows' own processes and anti-cheats are left alone, and a refusal is final.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

static class CoreNames
{
    static ulong Bits(IEnumerable<Thr> t) { return t.Aggregate(0UL, (a, x) => a | 1UL << x.Number); }
    public static ulong Of(Cluster k) { return Bits(k.C.SelectMany(c => c.T)); }
    public static ulong Seconds(CpuModel m) { return Bits(m.Cores.SelectMany(c => c.T.Skip(1))); }
    public static string Title(CpuModel m, Cluster k) { return k.Detail.Contains("V-Cache") ? "V-Cache Cores (" + k.Name + ")" : k.Name; }
    public static string Describe(CpuModel m, ulong mask)
    {
        ulong two = Seconds(m); if (mask == Pins.Full) return "All Cores"; if (two != 0 && mask == (Pins.Full & ~two)) return "All Cores, No SMT"; foreach (Cluster k in m.Clusters) { ulong c = Of(k); if (mask == c) return Title(m, k); if ((c & two) != 0 && mask == (c & ~two)) return Title(m, k) + ", No SMT"; }
        List<int> n = m.Cores.Where(c => c.T.Any(t => (mask >> t.Number & 1) != 0)).Select(c => c.Number).ToList(); List<string> r = new List<string>(); for (int i = 0; i < n.Count; ) { int j = i; while (j + 1 < n.Count && n[j + 1] == n[j] + 1) j++; r.Add(j == i ? n[i].ToString() : n[i] + "-" + n[j]); i = j + 1; } int threads = m.Threads.Count(t => (mask >> t.Number & 1) != 0); return (n.Count == 1 ? "Core " : "Cores ") + string.Join(", ", r) + " (" + threads + (threads == 1 ? " thread)" : " threads)");
    }
    public static bool Lasso() { Process[] l = Process.GetProcessesByName("ProcessGovernor"); foreach (Process p in l) p.Dispose(); return l.Length > 0; }
}

class MoveDialog : Form
{
    readonly CpuModel m; readonly Dictionary<int, CheckBox> box = new Dictionary<int, CheckBox>(); readonly CheckBox single = new CheckBox(), keep = new CheckBox(), hard = new CheckBox(); readonly Button go = new Button(); readonly Label pickText = new Label(); bool filling, outside, firm, chosen, before;   // firm: the lock is ticked for you when it's needed, until you change it yourself
    public ulong Mask { get { return box.Where(b => b.Value.Checked).Aggregate(0UL, (a, b) => a | 1UL << b.Key); } }
    public bool Locked { get { return hard.Checked; } }
    public bool Keep { get { return keep.Checked; } }
    public MoveDialog(CpuModel model, string name, ulong now, bool locked, string sub, string note, bool wall = false, bool first = true, bool second = false, bool isGame = false)
    {
        m = model; firm = !wall && !isGame && Pins.Mixed; before = locked; if (firm) note = (note == null ? "" : note + "\n") + "On this CPU, Windows can ignore a move to only P-cores or only E-cores, so the lock is ticked for you. Don't lock a game launcher to the E-cores, because its games would be locked there too."; Text = wall ? "Core Walls" : "Move to Cores"; outside = wall; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f); int w = Skin.S(560), x0 = Skin.S(20), y = Skin.S(14); ulong two = CoreNames.Seconds(m); ToolTip tips = new ToolTip(); Disposed += delegate { tips.Dispose(); };
        Controls.Add(new Label { Text = wall ? "Wall Around " + name : "Move " + name, UseMnemonic = false, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 13f), Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), Skin.S(28)) }); y += Skin.S(30); Controls.Add(new Label { Text = sub, UseMnemonic = false, AutoEllipsis = true, ForeColor = Skin.Muted, Bounds = new Rectangle(x0, y, w - Skin.S(40), Skin.S(22)) }); y += Skin.S(30);
        FlowLayoutPanel f = new FlowLayoutPanel { Location = new Point(x0 - Skin.S(3), y), MaximumSize = new Size(w - Skin.S(34), 0), AutoSize = true, WrapContents = true }; Preset(f, "All Cores", Pins.Full); if (m.Clusters.Count > 1) foreach (Cluster k in m.Clusters) Preset(f, CoreNames.Title(m, k), CoreNames.Of(k)); Controls.Add(f); f.PerformLayout(); y += f.GetPreferredSize(new Size(w - Skin.S(34), 0)).Height + Skin.S(6);
        single.Text = "One Thread per Core (No SMT)"; Tick(single, x0, y, two != 0 && (now & two) == 0); single.Visible = two != 0; if (two != 0) y += Skin.S(32); single.CheckedChanged += delegate { if (filling) return; ulong n = Mask; foreach (CoreInfo c in m.Cores) if (c.T.Count > 1) n = single.Checked ? n & ~Rest(c) : (n >> c.T[0].Number & 1) != 0 ? n | Rest(c) : n; Tickets(n); };
        int cell = Skin.S(43), across = 12; foreach (Cluster k in m.Clusters)
        {
            Controls.Add(new Label { Text = m.Clusters.Count > 1 ? CoreNames.Title(m, k) : "Cores", UseMnemonic = false, ForeColor = Skin.Muted, AutoSize = true, Location = new Point(x0 - Skin.S(2), y) }); y += Skin.S(22); int most = k.C.Max(c => c.T.Count);
            for (int i = 0; i < k.C.Count; i++) { CoreInfo c = k.C[i]; if (i > 0 && i % across == 0) y += Skin.S(24) * most + Skin.S(8); for (int j = 0; j < c.T.Count; j++) { Thr t = c.T[j]; CheckBox b = new CheckBox { Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, Text = t.Number.ToString(), TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(x0 + i % across * cell, y + j * Skin.S(24), cell - Skin.S(4), Skin.S(25)), AccessibleName = "Core " + c.Number + ", thread " + t.Number }; b.FlatAppearance.BorderColor = Skin.Line; b.CheckedChanged += delegate { Paint2(b); if (!filling) Say(); }; box[t.Number] = b; Paint2(b); tips.SetToolTip(b, "Core " + c.Number + (j > 0 ? ", second thread" : "")); Controls.Add(b); } } y += Skin.S(24) * most + Skin.S(10);
        }
        pickText.SetBounds(x0 - Skin.S(2), y, w - Skin.S(40), Skin.S(22)); pickText.UseMnemonic = false; pickText.AutoEllipsis = true; Controls.Add(pickText); y += Skin.S(30);
        keep.Text = wall ? "Put a Shortcut on the Desktop" : "Remember for This App"; Tick(keep, x0, y, first); y += Skin.S(28); hard.Text = wall ? "Open It Behind the Wall When Windows Starts" : "Lock to These Cores (strict, apps it starts are locked too)"; Tick(hard, x0, y, wall ? second : locked); hard.Click += delegate { chosen = true; }; y += Skin.S(32);
        if (note != null) { Label l = new Label { Text = note, UseMnemonic = false, ForeColor = Skin.Warm, Location = new Point(x0 - Skin.S(2), y), MaximumSize = new Size(w - Skin.S(40), 0), AutoSize = true }; Controls.Add(l); y += l.GetPreferredSize(new Size(w - Skin.S(40), 0)).Height + Skin.S(10); }
        Button no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel }; go.Text = wall ? "Save" : "Move"; go.DialogResult = DialogResult.Yes; no.SetBounds(w - Skin.S(116), y, Skin.S(98), Skin.S(32)); go.SetBounds(w - Skin.S(222), y, Skin.S(98), Skin.S(32)); foreach (Button b in new[] { go, no }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; Controls.Add(b); } go.FlatAppearance.BorderColor = Skin.Accent; CancelButton = no; ClientSize = new Size(w, y + Skin.S(48)); Tickets(now);
    }
    static ulong Rest(CoreInfo c) { return c.T.Skip(1).Aggregate(0UL, (a, t) => a | 1UL << t.Number); }
    void Tick(CheckBox c, int x, int y, bool on) { c.AutoSize = true; c.Location = new Point(x, y); c.Checked = on; c.ForeColor = Skin.Text; Controls.Add(c); }
    void Preset(FlowLayoutPanel f, string text, ulong mask) { Button b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Skin.Panel, ForeColor = Skin.Text, UseMnemonic = false }; b.FlatAppearance.BorderColor = Skin.Line; b.Click += delegate { Tickets(single.Checked ? mask & ~CoreNames.Seconds(m) : mask); }; f.Controls.Add(b); }
    static void Paint2(CheckBox b) { b.BackColor = b.Checked ? Skin.Accent : Skin.Panel; b.ForeColor = b.Checked ? Skin.Back : Skin.Muted; b.FlatAppearance.CheckedBackColor = Skin.Accent; }
    void Tickets(ulong n) { filling = true; foreach (KeyValuePair<int, CheckBox> b in box) b.Value.Checked = (n >> b.Key & 1) != 0; filling = false; Say(); }
    void Say() { ulong n = Mask; go.Enabled = n != 0 && !(outside && n == Pins.Full); pickText.Text = n == 0 ? "Pick at least one thread." : outside && n == Pins.Full ? "Leave some cores out, or there's no wall." : (outside ? "Held on: " : "Goes to: ") + CoreNames.Describe(m, n); pickText.ForeColor = n == 0 ? Skin.Warm : Skin.Accent; if (!outside) { hard.Enabled = n != Pins.Full; if (n == Pins.Full) hard.Checked = false; else if (firm && !chosen) hard.Checked = before || Pins.OneKind(n); } }
}

partial class Form1
{
    readonly Button moveCores = new Button(), coreRules = new Button(); const string NoMove = "RevoScope can't do this on a CPU with more than 64 threads or one that Windows doesn't describe.";
    void BuildMove()
    {
        WallButton(); LimitButton(); ProfileButton(); MendProfile(); moveCores.Text = "Move to Cores"; coreRules.Text = "Core Rules"; foreach (Button b in new[] { moveCores, coreRules }) { b.AutoSize = true; Flat(b); b.Visible = false; } moveCores.Click += delegate { MovePicked(picked); }; coreRules.Click += delegate { OpenRules(); }; procMenu.Items.Insert(1, new ToolStripMenuItem("Move to Cores", null, delegate { MovePicked(picked); }));
    }
    ulong Others() { int f = FastGroup(Chip); return f < 0 ? 0 : Pins.Full & ~CoreNames.Of(Chip.Clusters[f]); }
    static string Hold(ulong mask, bool locked) { return mask.ToString("X") + "," + (locked ? "1" : "0"); }
    static bool Unhold(string s, out ulong mask, out bool locked) { string[] a = (s ?? "").Split(','); locked = a.Length == 2 && a[1] == "1"; mask = 0; return a.Length == 2 && ulong.TryParse(a[0], System.Globalization.NumberStyles.HexNumber, null, out mask) && mask != 0; }
    int[] PidsOf(string exe) { return procs.Where(p => p.Name.Equals(exe, StringComparison.OrdinalIgnoreCase)).Select(p => p.Pid).ToArray(); }
    static string LassoNote { get { return CoreNames.Lasso() ? "Process Lasso is running. If it has a rule for the same app, the two can undo each other. Use one of them per app." : null; } }
    void SavePlan(CorePlan p, string failed, Action finished) { Admin("Core Rules", "--plan " + Pins.Pack(p), failed, delegate { finished(); ShowRules(); }); }   // kept for the service, which works for apps with administrator rights too
    static CorePlan With(CorePlan p, string exe, ulong mask, bool locked, bool on) { p = p.Copy(); p.Rules.RemoveAll(r => r.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)); if (on) p.Rules.Add(new CoreRule { Exe = exe, Mask = mask, Lock = locked }); return p; }
    void MoveNow(string title, string exe, ulong mask, bool locked, Action finished)   // moves the running copies; asks Windows for permission only when it has to
    {
        string shown = Tasks.Plain(exe); List<int> denied = new List<int>(); int bad = 0; foreach (int id in PidsOf(exe)) { int rc = Pins.Set(id, exe, mask, locked); if (rc == 5) denied.Add(id); else if (rc != 0) bad = rc; }
        if (bad != 0) { Message(title, shown + " wasn't moved", new System.ComponentModel.Win32Exception(bad).Message); return; } if (denied.Count == 0) { finished(); return; } int[] all = denied.ToArray(); if (game != null && all.Contains(game.Pid) || Pins.IsGame(Procs.PathOf(all[0]))) { Message(title, shown + " doesn't allow it", "The game or its anti-cheat blocks other apps from changing it. RevoScope won't try to get around that."); return; }
        Admin(title, "--cores " + mask.ToString("X") + (locked ? " 1 \"" : " 0 \"") + exe + "\" " + string.Join(",", all), shown + " wasn't moved", finished);
    }

    void MovePicked(string name)
    {
        const string title = "Move to Cores"; if (changing) return; if (name == null) { Message(title, "Pick a program first", "Click a program in the list, then Move to Cores."); return; } string shown = Tasks.Plain(name), no = !Pins.Able || Chip == null ? NoMove : Pins.Refuse(name); if (no != null) { Message(title, shown + " can't be moved", no); return; }
        CorePlan plan = CorePlan.Read(); int[] ids = PidsOf(name); CoreRule r = plan.For(name); if (ids.Length == 0 && r == null) { Message(title, shown + " isn't running", "Start it, then try again."); return; } ulong was = r != null ? r.Mask : Pins.Full, m; bool wasLocked = r != null && r.Lock, l; foreach (int id in ids) if (Pins.Get(id, out m, out l)) { was = m; wasLocked = l; break; }
        bool isGame = game != null && ids.Contains(game.Pid) || ids.Length > 0 && Pins.IsGame(Procs.PathOf(ids[0])); string on = RunsOn(ids), sub = "Now allowed: " + CoreNames.Describe(Chip, was) + (wasLocked ? ", locked" : "") + (on == "" ? "" : ". Last ran on: " + on); ulong mask; bool locked, keep;
        using (MoveDialog d = new MoveDialog(Chip, shown, r != null ? r.Mask : was, r != null ? r.Lock : wasLocked, sub, LassoNote, isGame: isGame)) { if (d.ShowDialog(this) != DialogResult.Yes) return; mask = d.Mask; locked = d.Locked; keep = d.Keep; }
        if (isGame) using (AskDialog d = new AskDialog(title, "Move a game?", "RevoScope opens the game for a moment to do this, like Task Manager does. No anti-cheat maker has approved RevoScope, so it's at your own risk. If the game blocks it, RevoScope stops there.", "Move It")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        if (mask == Pins.Full && !locked && !plan.Groups) keep = false;   // all cores is only worth remembering as an exception to a group rule
        string old = (r == null ? "-" : Hold(r.Mask, r.Lock)) + "|" + Hold(was, wasLocked), what = CoreNames.Describe(Chip, was) + " to " + CoreNames.Describe(Chip, mask) + (locked ? ", locked" : "") + (keep ? ", remembered" : ""); Action noted = delegate { Note("Cores", name, shown, what, old); procNudge.Set(); ShowRules(); };
        if (keep) SavePlan(With(plan, name, mask, locked, true), shown + " wasn't moved", noted); else MoveNow(title, name, mask, locked, delegate { if (r == null) noted(); else SavePlan(With(plan, name, 0, false, false), "The old rule for " + shown + " is still there", noted); });
    }
    void UndoCores(Change c, string failed, Action finished)
    {
        CorePlan now = CorePlan.Read(); if (c.Id == "*plan") { CorePlan b = CorePlan.From((c.Old ?? "").Split('\n')); now.Games = b.Games; now.Apps = b.Apps; now.When = b.When; now.Skip = b.Skip; SavePlan(now, failed, finished); return; }
        string[] p = (c.Old ?? "").Split('|'); ulong mask, rule; bool locked, ruleLock; if (p.Length != 2 || !Unhold(p[1], out mask, out locked)) { Message("Undo Changes", failed, "The saved entry is damaged."); return; } bool had = Unhold(p[0], out rule, out ruleLock); CoreRule r = now.For(c.Id); bool same = had ? r != null && r.Mask == rule && r.Lock == ruleLock : r == null;
        MoveNow("Undo Changes", c.Id, mask, locked, delegate { if (same) finished(); else SavePlan(With(now, c.Id, rule, ruleLock, had), failed, finished); });
    }

    // ---- Core Rules
    Form ruleForm; Grid ruleGrid; Label ruleNote; string rulePicked;
    public void OpenRules()
    {
        if (ruleForm != null) { ruleForm.Activate(); return; } if (Chip == null || !Pins.Able) { Message("Core Rules", "Not available on this PC", NoMove); return; }
        CorePlan plan = CorePlan.Read(); int w = Skin.S(620), y = Skin.S(14), x0 = Skin.S(20), fast = FastGroup(Chip); Form d = new Form { Text = "Core Rules", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Skin.Back, ForeColor = Skin.Text, Font = new Font("Segoe UI", 9.5f), KeyPreview = true };
        Action sync = null; if (fast >= 0)
        {
            string g = CoreNames.Title(Chip, Chip.Clusters[fast]), o = CoreNames.Describe(Chip, Others()); Action<string, int, int, int> say = delegate(string s, int x, int top, int high) { d.Controls.Add(new Label { Text = s, UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(x, top, w - x - Skin.S(18), high) }); };
            CheckBox games = new CheckBox { Text = "Games Use the " + g, AutoSize = true, Location = new Point(x0, y), Checked = plan.Games != 0, Font = new Font("Segoe UI Semibold", 10.5f) }; d.Controls.Add(games); y += Skin.S(28); say("Every game in your Steam, Epic, EA, Xbox, Ubisoft, GOG and Riot folders, and Minecraft.", Skin.S(38), y, Skin.S(22)); y += Skin.S(32);
            d.Controls.Add(new Label { Text = "Background Apps Use " + o, UseMnemonic = false, AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Location = new Point(x0 - Skin.S(2), y + Skin.S(4)) }); Pick when = new Pick(); Flat(when); Drop(when, "When background apps use the other cores", new[] { "Never", "While I Play", "Always" }, Skin.S(150)); when.SelectedIndex = plan.When; when.Location = new Point(w - Skin.S(170), y); when.Visible = true; d.Controls.Add(when); y += Skin.S(34); say("Everything else you installed. Windows itself and anti-cheats are never touched.", x0 - Skin.S(2), y, Skin.S(22)); y += Skin.S(32);
            d.Controls.Add(new Label { Text = "Never Touch", AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Location = new Point(x0 - Skin.S(2), y) }); y += Skin.S(26); TextBox skip = new TextBox { Text = string.Join(", ", CorePlan.Stored() == null ? new List<string> { "call of duty" } : plan.Skip), BackColor = Skin.Panel, ForeColor = Skin.Text, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Never touch these names or folders", Bounds = new Rectangle(x0, y, w - Skin.S(136), Skin.S(26)) }; d.Controls.Add(skip);
            Button save = new Button { Text = "Save", Bounds = new Rectangle(w - Skin.S(110), y - Skin.S(3), Skin.S(92), Skin.S(32)) }; Flat(save); d.Controls.Add(save); y += Skin.S(30); say("Parts of a program or folder name, separated by commas. RevoScope never opens these.", x0 - Skin.S(2), y, Skin.S(22)); y += Skin.S(34);
            Action look = delegate { save.FlatAppearance.BorderColor = Skin.Accent; }; skip.TextChanged += delegate { look(); }; bool setting = false; Action show = delegate { CorePlan p = CorePlan.Read(); setting = true; games.Checked = p.Games != 0; when.SelectedIndex = p.When; setting = false; }; sync = show;   // what is really saved
            Action store = delegate
            {
                if (changing || TestMode != 0) { show(); return; } bool wantGames = games.Checked; int wantWhen = when.SelectedIndex; CorePlan p = CorePlan.Read(); string old = string.Join("\n", p.Lines()); if (wantGames && p.Games == 0) using (AskDialog a = new AskDialog("Core Rules", "Place every game?", "RevoScope opens each game for a moment when it starts, like Process Lasso does. No anti-cheat maker has approved RevoScope, so it's at your own risk. Games under Never Touch are left alone.", "Place Games")) if (a.ShowDialog(this) != DialogResult.Yes) { show(); return; }
                p.Games = wantGames ? CoreNames.Of(Chip.Clusters[fast]) : 0; p.When = wantWhen; p.Apps = p.When > 0 ? Others() : 0; p.Skip = skip.Text.Split(',').Select(s => s.Trim().ToLowerInvariant().Replace("\n", "")).Where(s => s.Length > 1).Distinct().ToList(); string now = string.Join("\n", p.Lines()); if (now == old && CorePlan.Stored() != null) { save.FlatAppearance.BorderColor = Skin.Line; return; }
                SavePlan(p, "The rules weren't saved", delegate { save.FlatAppearance.BorderColor = Skin.Line; show(); Note("Cores", "*plan", "Core Rules", "Games: " + (p.Games != 0 ? g : "left alone") + ". Background apps: " + new[] { "left alone", o + " while playing", o }[p.When], old); });
            }; save.Click += delegate { store(); }; games.CheckedChanged += delegate { if (!setting) store(); }; when.SelectedIndexChanged += delegate { if (!setting) store(); };
        }
        d.Controls.Add(new Label { Text = "Rules for Single Apps", AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Location = new Point(Skin.S(18), y) }); y += Skin.S(26); Grid grid2 = new Grid(); ContextMenuStrip menu2 = new ContextMenuStrip(); Sheet(grid2, "Rules for single apps", new[] { "App", "Cores", "Status" }, new[] { 28, 39, 33 }, delegate(int i) { }, delegate(string k) { rulePicked = k; }, menu2); menu2.Items.Add("Change", null, delegate { if (rulePicked != null) MovePicked(rulePicked); }); menu2.Items.Add("Remove", null, delegate { DropRule(); }); Dress(menu2); grid2.Dock = DockStyle.None; grid2.Visible = true; grid2.Bounds = new Rectangle(Skin.S(10), y, w - Skin.S(20), Skin.S(164)); d.Controls.Add(grid2); y += Skin.S(170);
        ruleNote = new Label { UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(18), y, w - Skin.S(36), Skin.S(42)) }; d.Controls.Add(ruleNote); y += Skin.S(48); Button change = new Button { Text = "Change" }, drop = new Button { Text = "Remove" }, close = new Button { Text = "Close" }; int bx = w - Skin.S(18); foreach (Button b in new[] { close, drop, change }) { bx -= Skin.S(98); b.SetBounds(bx + Skin.S(6), y, Skin.S(92), Skin.S(32)); Flat(b); d.Controls.Add(b); }
        change.Click += delegate { if (rulePicked == null) Message("Core Rules", "Pick an app first", "Click an app in the list, then Change."); else MovePicked(rulePicked); }; drop.Click += delegate { DropRule(); }; close.Click += delegate { d.Close(); }; d.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) d.Close(); }; System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 2000 }; t.Tick += delegate { ShowRules(); if (!changing && sync != null) sync(); }; t.Start();
        d.FormClosed += delegate { t.Dispose(); ruleForm = null; ruleGrid = null; menu2.Dispose(); d.Dispose(); }; d.ClientSize = new Size(w, y + Skin.S(48)); d.StartPosition = FormStartPosition.Manual; d.Location = new Point(Left + (Width - d.Width) / 2, Math.Max(0, Top + (Height - d.Height) / 2)); ruleForm = d; ruleGrid = grid2; rulePicked = null; ShowRules(); d.Show(this);
    }
    string StateOf(CoreRule r) { int[] ids = PidsOf(r.Exe); if (ids.Length == 0) return "Not running"; int good = 0; foreach (int id in ids) { ulong m; bool l; if (Pins.Get(id, out m, out l) && m == r.Mask && l == r.Lock) good++; } if (good == 0) { astray.Remove(r.Exe); return "Not applied"; } if (good < ids.Length) return "In use for " + good + " of " + ids.Length;
        double part = Inside(ids, r.Mask), off = Stray(r.Exe, part); return off > 0 ? "Not held, " + (off * 100).ToString("0") + "% elsewhere" : double.IsNaN(part) ? "In use, idle now" : part < Held ? "Checking" : "In use";
    }

    // A normal move is a wish that Windows can ignore, and on chips with P-cores and E-cores it sometimes does. So the status looks at where the work really ran.
    const double Held = 0.9; class Miss { public long Seq; public int Times; public double Off; } readonly Dictionary<string, Miss> astray = new Dictionary<string, Miss>(StringComparer.OrdinalIgnoreCase);
    double Inside(ICollection<int> ids, ulong mask)   // the part of their work of the last 5 seconds that ran on these threads, or NaN if they did next to nothing
    {
        CoreUse u = coreUse; if (u == null) return double.NaN; double all = 0, there = 0; foreach (double[] x in u.Use) if (ids.Contains((int)x[1])) { all += x[2]; if ((mask >> (int)x[0] & 1) != 0) there += x[2]; } return all < 0.5 ? double.NaN : there / all;
    }
    double Stray(string key, double part)   // how much ran elsewhere, once that has been so for three readings in a row. Right after a move the last 5 seconds still hold work from before it
    {
        if (part >= Held) { astray.Remove(key); return 0; } Miss m; if (!astray.TryGetValue(key, out m)) astray[key] = m = new Miss(); if (double.IsNaN(part)) return m.Times >= 3 ? m.Off : 0; if (coreUse.Seq != m.Seq) { m.Seq = coreUse.Seq; m.Times++; m.Off = 1 - part; } return m.Times >= 3 ? m.Off : 0;
    }
    void ShowRules()
    {
        if (ruleGrid == null) return; CorePlan plan = CorePlan.Read(); List<CoreRule> l = plan.Rules.OrderBy(r => r.Exe, StringComparer.OrdinalIgnoreCase).ToList(); if (rulePicked != null && !l.Any(r => r.Exe == rulePicked)) rulePicked = null; Fill(ruleGrid, l.Select(r => r.Exe).ToList(), l.Select(r => new[] { Tasks.Plain(r.Exe), CoreNames.Describe(Chip, r.Mask) + (r.Lock ? ", locked" : ""), StateOf(r) }).ToList(), l.Select(r => false).ToList(), l.Select(r => r.Exe).ToArray(), -1, rulePicked);
        int games = 0, apps = 0; HashSet<int> gameIds = new HashSet<int>(), appIds = new HashSet<int>(); if (plan.Groups) foreach (Proc p in procs) { CoreRule r = plan.Target(p.Name, Procs.PathOf(p.Pid), game != null); if (r == null || r.Exe != null) continue; ulong m; bool k; if (Pins.Get(p.Pid, out m, out k) && m == r.Mask) { if (r.Mask == plan.Games) { games++; gameIds.Add(p.Pid); } else { apps++; appIds.Add(p.Pid); } } }
        double offGames = gameIds.Count == 0 ? 0 : Stray("*games", Inside(gameIds, plan.Games)), offApps = appIds.Count == 0 ? 0 : Stray("*apps", Inside(appIds, plan.Apps)); CoreRule loose = l.FirstOrDefault(r => { Miss x; return !r.Lock && astray.TryGetValue(r.Exe, out x) && x.Times >= 3; });
        string warn = loose != null ? "Windows isn't keeping " + Tasks.Plain(loose.Exe) + " there. Pick it, click Change and tick Lock to These Cores." : offGames > 0 || offApps > 0 ? "Windows runs " + (Math.Max(offGames, offApps) * 100).ToString("0") + "% of the " + (offGames >= offApps ? "games'" : "background apps'") + " work on other cores, so this rule isn't holding well on this CPU." : null; ruleNote.ForeColor = warn != null ? Skin.Warm : Skin.Muted; if (warn != null) { ruleNote.Text = warn; return; }
        ruleNote.Text = (plan.Any && snap == null ? "The RevoScope service isn't running, so nothing is being placed. " : plan.Groups ? "In place now: " + games + (games == 1 ? " game process and " : " game processes and ") + apps + " background processes. " : l.Count == 0 ? "To add an app, pick it on the Processes page, then Move to Cores. " : "") + (CoreNames.Lasso() ? "Process Lasso is running too. You only need one of them." : "");
    }
    void DropRule()
    {
        if (changing) return; if (rulePicked == null) { Message("Core Rules", "Pick an app first", "Click an app in the list, then Remove."); return; } string exe = rulePicked, shown = Tasks.Plain(exe); CorePlan plan = CorePlan.Read(); CoreRule r = plan.For(exe); if (r == null) return; using (AskDialog d = new AskDialog("Core Rules", "Forget " + shown + "?", plan.Groups ? "The rules for games and background apps apply to it again." : "It can use all cores again.", "Remove")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        SavePlan(With(plan, exe, 0, false, false), "The rule wasn't removed", delegate { Note("Cores", exe, shown, "Removed its rule: " + CoreNames.Describe(Chip, r.Mask) + (r.Lock ? ", locked" : ""), Hold(r.Mask, r.Lock) + "|" + Hold(r.Mask, r.Lock)); });
    }
    public void TestFirm(string file)   // the move window as an Intel chip with P-cores and E-cores would show it
    {
        List<string> o = new List<string>(); ulong half = CoreNames.Of(Chip.Clusters[0]), rest = Pins.Full & ~half; Action<string, bool, bool, bool> run = delegate(string what, bool mixed, bool game, bool lockedBefore)
        {
            Pins.Mixed = mixed; Pins.Quick = half; using (MoveDialog d = new MoveDialog(Chip, "Discord", Pins.Full, lockedBefore, "Now allowed: All Cores", null, isGame: game))
            {
                d.Show(this); Application.DoEvents(); Func<string, Button> find1 = s => d.Controls.OfType<FlowLayoutPanel>().First().Controls.OfType<Button>().First(b => b.Text == s); CheckBox hard = d.Controls.OfType<CheckBox>().First(c => c.Text.StartsWith("Lock to")), one = d.Controls.OfType<CheckBox>().First(c => c.AccessibleName != null && c.AccessibleName.EndsWith("thread 0"));
                string s1 = "all " + d.Locked; find1(CoreNames.Title(Chip, Chip.Clusters[1])).PerformClick(); s1 += ", slow " + d.Locked + (d.Mask == rest ? "" : " WRONG MASK"); if (what == "intel") { Application.DoEvents(); using (Bitmap b = new Bitmap(d.Width, d.Height)) { d.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".firm.png"); } }
                one.Checked = true; s1 += ", both kinds " + d.Locked; find1("All Cores").PerformClick(); s1 += ", all again " + d.Locked; find1(CoreNames.Title(Chip, Chip.Clusters[0])).PerformClick(); s1 += ", fast " + d.Locked; System.Reflection.MethodInfo click = typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); click.Invoke(hard, new object[] { EventArgs.Empty }); s1 += ", after a click " + d.Locked; find1(CoreNames.Title(Chip, Chip.Clusters[1])).PerformClick(); s1 += ", slow again " + d.Locked; o.Add(what + ": " + s1);
            }
        };
        run("intel", true, false, false); run("intel game", true, true, false); run("other", false, false, false); run("other locked before", false, false, true); System.IO.File.WriteAllLines(file + ".firm.txt", o);
    }
    public void TestSave(string file)   // clicks through the two settings for real. The script around it puts the rules and the change list back
    {
        List<string> o = new List<string>(); string answer = ""; TestMode = 0; OpenRules(); CheckBox games = ruleForm.Controls.OfType<CheckBox>().First(); Pick when = ruleForm.Controls.OfType<Pick>().First(); int asked = 0;
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 300 }; t.Tick += delegate { AskDialog a = Application.OpenForms.OfType<AskDialog>().FirstOrDefault(); if (a == null) return; asked++; Button b = a.Controls.OfType<Button>().First(x => x.Text == answer); b.PerformClick(); }; t.Start();
        Action<string, Action> step = delegate(string what, Action go) { go(); DateTime end = DateTime.Now.AddSeconds(5); while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(20); } CorePlan p = CorePlan.Read(); o.Add(what + ": saved games " + p.Games.ToString("X") + ", apps " + p.Apps.ToString("X") + ", when " + p.When + " | shown " + games.Checked + ", " + when.SelectedIndex + " | asked " + asked + ", rules " + p.Rules.Count + ", skip " + p.Skip.Count); };
        step("start", delegate { }); step("background never", delegate { when.SelectedIndex = 0; }); step("games off", delegate { games.Checked = false; }); answer = "Cancel"; step("games on, cancelled", delegate { games.Checked = true; }); answer = "Place Games"; step("games on, confirmed", delegate { games.Checked = true; }); step("background always", delegate { when.SelectedIndex = 2; }); t.Dispose(); ruleForm.Close(); TestMode = 1; System.IO.File.WriteAllLines(file + ".save.txt", o);
    }
    public void TestStates(string file) { Application.DoEvents(); using (Bitmap b = new Bitmap(ruleForm.Width, ruleForm.Height)) { ruleForm.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + ".states.png"); } System.IO.File.WriteAllLines(file + ".states.txt", ruleGrid.Rows.Cast<DataGridViewRow>().Select(r => string.Join(" | ", r.Cells.Cast<DataGridViewCell>().Select(c => (c.Value ?? "").ToString()))).Concat(new[] { "note: " + ruleNote.Text })); ruleForm.Close(); }
    public void TestMove(string file)   // test mode: pictures of both windows, nothing is moved
    {
        Action<Form, string> shot = (f, n) => { Application.DoEvents(); using (Bitmap b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file + n); } }; using (MoveDialog d = new MoveDialog(Chip, "Discord", FastGroup(Chip) < 0 ? Pins.Full : Others(), false, "Now allowed: All Cores. Last ran on: CCD 0, 92%", LassoNote)) { d.Show(this); shot(d, ".move.png"); } OpenRules(); shot(ruleForm, ".rules.png"); ruleForm.Close();
    }
}
