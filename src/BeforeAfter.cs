// RevoScope - did a change really help? Compares runs from before with runs from after, and calls a difference real
// only when it's bigger than what the runs differ among themselves (Welch's t-test, 95 %).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class TestRun { public string File { get; set; } public string Game { get; set; } public bool After { get; set; } public double Seconds { get; set; } public double[] V { get; set; } }   // V: the figures in Trial.What, NaN stored as -1
class Trial
{
    public string Name { get; set; } public string Made { get; set; } public List<TestRun> Runs { get; set; } public Trial() { Runs = new List<TestRun>(); }
    public static readonly string[] What = { "Average FPS", "1% low FPS", "Input to screen", "GPU power", "GPU hot spot", "CPU power", "CPU temp", "On fast cores" }, Unit = { " FPS", " FPS", " ms", " W", "\u00B0", " W", "\u00B0", "%" }; static readonly int[] Sensor = { -1, -1, -1, 6, 4, 1, 0 };
    static double Keep(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? -1 : Math.Round(v, 3); }
    public static TestRun From(string file, Recording r, bool after) { Recording.Figures f = r.Work(0, r.Length); if (f == null) return null; string g = r.Name; int cut = g.IndexOf(" - capture "); if (cut > 0) g = g.Substring(0, cut); if (g.Length > 16 && g.StartsWith("20")) g = g.Substring(16); return new TestRun { File = file, Game = g, After = after, Seconds = Math.Round(r.Length / 1000), V = new[] { Keep(f.Fps), Keep(f.Low1), Keep(f.Input) }.Concat(Sensor.Skip(3).Select(s => Keep(r.Mean(s)))).Concat(new[] { Keep(r.Share) }).ToArray() }; }

    static readonly double[] T95 = { 12.71, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228 };
    static double Crit(double df) { int i = (int)Math.Floor(df) - 1; return i < 0 ? T95[0] : i < T95.Length ? T95[i] : df < 20 ? 2.18 : df < 40 ? 2.07 : 1.99; }
    public class Verdict { public double Before, After, Diff, Margin; public bool Real, Enough; public int NB, NA; }
    public static Verdict Judge(double[] b, double[] a)   // the spread is never taken as smaller than 0.5 %, two lucky runs can look identical
    {
        if (a.Length == 0 || b.Length == 0) return null; Verdict v = new Verdict { Before = b.Average(), After = a.Average(), NB = b.Length, NA = a.Length }; v.Diff = v.After - v.Before; if (a.Length < 2 || b.Length < 2) return v; v.Enough = true;
        double floor = Math.Pow(0.005 * v.Before, 2), vb = Math.Max(floor, b.Sum(x => (x - v.Before) * (x - v.Before)) / (b.Length - 1)) / b.Length, va = Math.Max(floor, a.Sum(x => (x - v.After) * (x - v.After)) / (a.Length - 1)) / a.Length, df = (vb + va) * (vb + va) / (vb * vb / (b.Length - 1) + va * va / (a.Length - 1));
        v.Margin = Crit(df) * Math.Sqrt(vb + va); v.Real = Math.Abs(v.Diff) > v.Margin; return v;
    }
    double[] Side(bool after, int i) { return Runs.Where(r => r.After == after && r.V != null && i < r.V.Length && r.V[i] >= 0).Select(r => r.V[i]).ToArray(); }
    static string Pc(double part, double whole) { return whole == 0 ? "" : (Math.Abs(part / whole) * 100).ToString("0.0") + "%"; }

    public string Report()
    {
        int nb = Runs.Count(r => !r.After), na = Runs.Count(r => r.After); StringBuilder s = new StringBuilder(); Verdict[] v = What.Select((title, i) => Judge(Side(false, i), Side(true, i))).ToArray();
        if (nb == 0) return "Start with how it is now.\r\n\r\n1. Click Record Before, then play and capture the same stretch three times. The capture hotkey starts and stops a run.\r\n2. Make your change. Change only one thing.\r\n3. Click Record After and capture the same stretch three times again.\r\n\r\nA built-in benchmark or the same walk through a map works best. Online matches differ a lot, so they need more runs.";
        if (na == 0) return nb + (nb == 1 ? " run" : " runs") + " before the change. " + (nb < 3 ? "Record " + (3 - nb) + " more, then make your change." : "Now make your change, click Record After and capture the same stretch three times.");
        if (v[0] == null) return "These runs have no frame data."; Verdict f = v[0], l = v[1];
        if (!f.Enough) s.AppendLine("TOO EARLY TO TELL").AppendLine("One run can't show how much runs differ on their own. Record at least 3 on each side.");
        else if (f.Real && l != null && l.Real && Math.Sign(f.Diff) != Math.Sign(l.Diff)) s.AppendLine("MIXED").AppendLine("The average went " + (f.Diff > 0 ? "up" : "down") + " but the 1% lows went " + (l.Diff > 0 ? "up" : "down") + ". The lows are what you feel as stutter.");
        else if (f.Real || l != null && l.Real) { Verdict m = f.Real ? f : l; s.AppendLine(m.Diff > 0 ? "IT HELPED" : "IT MADE THINGS WORSE").AppendLine((f.Real ? "Average FPS" : "The 1% low") + " went " + (m.Diff > 0 ? "up" : "down") + " by " + Pc(m.Diff, m.Before) + ", which is more than your runs differ on their own." + (Math.Abs(m.Diff / m.Before) < 0.03 ? " It's real, but too small to notice while playing." : "")); }
        else s.AppendLine("NO DIFFERENCE FOUND").AppendLine("Average FPS changed by " + Pc(f.Diff, f.Before) + ", which is within how much your runs differ anyway. This test would only notice a change of about " + Pc(f.Margin, f.Before) + " or more. More runs make it sharper.");
        s.AppendLine().AppendLine("".PadRight(20) + "Before".PadRight(14) + "After".PadRight(14) + "Change".PadRight(18) + "Real?");
        for (int i = 0; i < What.Length; i++) { Verdict x = v[i]; if (x == null) continue; string n = i < 3 ? "0.0" : "0"; s.AppendLine(What[i].PadRight(20) + (x.Before.ToString(n) + Unit[i]).PadRight(14) + (x.After.ToString(n) + Unit[i]).PadRight(14) + ((x.Diff >= 0 ? "+" : "-") + Math.Abs(x.Diff).ToString(n) + "  (" + Pc(x.Diff, x.Before) + ")").PadRight(18) + (!x.Enough ? "Can't tell yet" : x.Real ? "Yes" : "No, could be noise")); }
        List<string> w = new List<string>(); if (nb < 3 || na < 3) w.Add("Three or more runs on each side make this much more reliable."); if (Runs.Select(r => r.Game).Distinct().Count() > 1) w.Add("The runs come from different games, so they can't be compared."); double min = Runs.Min(r => r.Seconds), max = Runs.Max(r => r.Seconds); if (min > 0 && max > min * 1.5) w.Add("The runs differ in length (" + min + " to " + max + " seconds). Capture the same stretch each time."); if (min < 20) w.Add("Runs under 20 seconds vary a lot. 60 seconds is better.");
        if (w.Count > 0) { s.AppendLine().AppendLine("KEEP IN MIND"); foreach (string x in w) s.AppendLine("  " + x); } return s.ToString();
    }
}

partial class Form1
{
    readonly Button testButton = new Button(); List<Trial> trials; int trialAt; int taking;   // taking: 0 not recording for a test, 1 before, 2 after
    static string TrialFile { get { return Path.Combine(Path.GetDirectoryName(Session.Folder), "Tests.json"); } }
    void LoadTrials() { if (trials != null) return; trials = new List<Trial>(); try { if (File.Exists(TrialFile)) trials = new JavaScriptSerializer { MaxJsonLength = 20000000 }.Deserialize<List<Trial>>(File.ReadAllText(TrialFile)) ?? trials; trials.RemoveAll(t => t == null || t.Name == null || t.Runs == null); } catch (Exception) { try { File.Copy(TrialFile, TrialFile + ".damaged", true); } catch (Exception) { } } }
    void SaveTrials() { if (TestMode != 0) return; try { Directory.CreateDirectory(Path.GetDirectoryName(TrialFile)); File.WriteAllText(TrialFile + ".new", new JavaScriptSerializer { MaxJsonLength = 20000000 }.Serialize(trials), Encoding.UTF8); if (File.Exists(TrialFile)) File.Replace(TrialFile + ".new", TrialFile, null); else File.Move(TrialFile + ".new", TrialFile); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    Trial Now { get { return trials != null && trialAt >= 0 && trialAt < trials.Count ? trials[trialAt] : null; } }
    void BuildTrials()
    {
        testButton.Text = "Test a Change"; testButton.AutoSize = true; Flat(testButton); testButton.Visible = false; testButton.Click += delegate { using (Form d = TrialDialog()) d.ShowDialog(this); };
        ContextMenuStrip m = new ContextMenuStrip(); m.Items.Add("Add to a Test as Before", null, delegate { AddPicked(false); }); m.Items.Add("Add to a Test as After", null, delegate { AddPicked(true); }); Dress(m); list.MouseUp += delegate(object o, MouseEventArgs e) { if (e.Button != MouseButtons.Right) return; int i = list.IndexFromPoint(e.Location); if (i < 0) return; if (!list.GetSelected(i)) { list.ClearSelected(); list.SelectedIndex = i; } m.Show(Cursor.Position); };
    }
    bool NewTrial(IWin32Window owner)
    {
        using (Form d = new Form { Text = "New Test", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, BackColor = Skin.Back, ForeColor = Skin.Text, Font = new Font("Segoe UI", 9.5f), ClientSize = new Size(Skin.S(420), Skin.S(136)) })
        {
            TextBox t = new TextBox { BackColor = Skin.Panel, ForeColor = Skin.Text, BorderStyle = BorderStyle.FixedSingle, MaxLength = 60, AccessibleName = "What are you changing" }; t.SetBounds(Skin.S(20), Skin.S(44), Skin.S(380), Skin.S(26)); Button go = new Button { Text = "Create", DialogResult = DialogResult.OK }, no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel }; go.SetBounds(Skin.S(202), Skin.S(88), Skin.S(94), Skin.S(32)); no.SetBounds(Skin.S(306), Skin.S(88), Skin.S(94), Skin.S(32)); foreach (Button b in new[] { go, no }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; }
            d.Controls.AddRange(new Control[] { new Label { Text = "What are you changing? For example: Game Mode on", ForeColor = Skin.Muted, AutoSize = true, Location = new Point(Skin.S(18), Skin.S(16)) }, t, go, no }); d.AcceptButton = go; d.CancelButton = no; if (d.ShowDialog(owner) != DialogResult.OK) return false; trials.Insert(0, new Trial { Name = t.Text.Trim() == "" ? "My test" : t.Text.Trim(), Made = DateTime.Now.ToString("s") }); trialAt = 0; taking = 0; SaveTrials(); return true;
        }
    }
    void AddPicked(bool after)
    {
        LoadTrials(); if (Now == null && !NewTrial(this)) return; int n = 0; foreach (string s in list.SelectedItems.Cast<string>().ToArray()) { if (Nth(s) == 0) continue; Recording r = Recording.Load(Path.Combine(Session.Folder, s)); if (r == null) continue; r.Share = ShareIn(Path.Combine(Session.Folder, s + ".txt")); if (AddRun(s, r, after)) n++; }
        if (n == 0) { Message("Test a Change", "Nothing added", "Pick captures, not full sessions. Captures that are already in the test aren't added twice."); return; } using (Form d = TrialDialog()) d.ShowDialog(this);
    }
    bool AddRun(string file, Recording r, bool after) { if (Now == null || Now.Runs.Any(x => x.File == file)) return false; TestRun t = Trial.From(file, r, after); if (t == null) return false; Now.Runs.Add(t); SaveTrials(); if (trialShow != null) trialShow(); return true; }
    Action trialShow;
    void TrialCapture(string file, Recording r) { if (taking != 0 && Now != null) AddRun(file, r, taking == 2); }   // called for every capture made with the hotkey

    Form TrialDialog()
    {
        LoadTrials(); Form d = new Form { Text = "Test a Change", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, BackColor = Skin.Back, ForeColor = Skin.Text, Font = new Font("Segoe UI", 9.5f), ClientSize = new Size(Skin.S(860), Skin.S(610)) };
        Pick which = new Pick(); Button add = new Button { Text = "New Test" }, drop = new Button { Text = "Delete Test" }, before = new Button { Text = "Record Before" }, after = new Button { Text = "Record After" }, cut = new Button { Text = "Remove Run" }, copy = new Button { Text = "Copy Result" }, done = new Button { Text = "Close", DialogResult = DialogResult.Cancel }; Label state = new Label { UseMnemonic = false, AutoEllipsis = true }; Grid g = new Grid(); ContextMenuStrip m = new ContextMenuStrip(); TextBox t = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Skin.Panel, ForeColor = Skin.Text, Font = new Font("Consolas", 10f), AccessibleName = "Result" }; string at = null; bool filling2 = false; Action show = null;
        Drop(which, "Which test", new[] { "" }, Skin.S(300)); which.AutoSize = false; which.SetBounds(Skin.S(18), Skin.S(16), Skin.S(420), Skin.S(32)); add.SetBounds(Skin.S(448), Skin.S(16), Skin.S(110), Skin.S(32)); drop.SetBounds(Skin.S(566), Skin.S(16), Skin.S(110), Skin.S(32)); before.SetBounds(Skin.S(18), Skin.S(58), Skin.S(130), Skin.S(32)); after.SetBounds(Skin.S(156), Skin.S(58), Skin.S(130), Skin.S(32)); state.SetBounds(Skin.S(300), Skin.S(65), Skin.S(540), Skin.S(22));
        foreach (Button b in new[] { add, drop, before, after, cut, copy, done }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; }
        Sheet(g, "Runs", new[] { "Side", "Capture", "Length", "Average FPS", "1% Low", "Input to Screen" }, new[] { 10, 40, 10, 14, 11, 15 }, delegate(int i) { }, delegate(string k) { at = k; show(); }, m); m.Items.Add("Remove Run", null, delegate { cut.PerformClick(); }); Dress(m); g.Dock = DockStyle.None; g.Visible = true; g.SetBounds(Skin.S(10), Skin.S(100), Skin.S(840), Skin.S(206)); t.SetBounds(Skin.S(18), Skin.S(318), Skin.S(824), Skin.S(236)); t.HandleCreated += delegate { SetWindowTheme(t.Handle, "DarkMode_Explorer", null); }; cut.SetBounds(Skin.S(18), Skin.S(566), Skin.S(120), Skin.S(32)); copy.SetBounds(Skin.S(146), Skin.S(566), Skin.S(120), Skin.S(32)); done.SetBounds(Skin.S(742), Skin.S(566), Skin.S(100), Skin.S(32));
        Func<double, string, string> f = (v, u) => v < 0 ? "-" : v.ToString("0.0") + u;
        show = delegate
        {
            Trial n = Now; List<TestRun> l = n == null ? new List<TestRun>() : n.Runs.OrderBy(r => r.After).ToList(); Fill(g, l.Select(r => r.File).ToList(), l.Select(r => new[] { r.After ? "After" : "Before", (Nth(r.File) > 0 ? When(Root(r.File)) + "  Capture " + Nth(r.File) : r.File) + "  " + r.Game, Recording.Span(r.Seconds * 1000), f(r.V[0], ""), f(r.V[1], ""), f(r.V[2], " ms") }).ToList(), l.Select(r => false).ToList(), l.Select(r => r.File).ToArray(), -1, at); for (int i = 0; i < l.Count; i++) g.Rows[i].Cells[0].Style.ForeColor = l[i].After ? Skin.Accent : Skin.Text;
            filling2 = true; which.Fill(trials.Count == 0 ? new[] { "No tests yet" } : trials.Select(x => x.Name + "  (" + x.Runs.Count(r => !r.After) + " before, " + x.Runs.Count(r => r.After) + " after)").ToArray()); which.SelectedIndex = Math.Max(0, Math.Min(trialAt, Math.Max(0, trials.Count - 1))); filling2 = false;
            before.FlatAppearance.BorderColor = taking == 1 ? Skin.Hot : Skin.Line; after.FlatAppearance.BorderColor = taking == 2 ? Skin.Hot : Skin.Line; before.Text = taking == 1 ? "Stop Recording" : "Record Before"; after.Text = taking == 2 ? "Stop Recording" : "Record After"; foreach (Button b in new[] { before, after, drop, copy }) b.ForeColor = n == null ? Skin.Muted : Skin.Text; cut.ForeColor = l.Any(r => r.File == at) ? Skin.Text : Skin.Muted;
            state.ForeColor = taking == 0 ? Skin.Muted : Skin.Hot; state.Text = n == null ? "" : taking == 0 ? "Not recording for this test" : "Each capture now counts as " + (taking == 1 ? "Before" : "After") + ". " + (captureKey == 0 ? "Set a capture hotkey first" : HotKey.Name(captureKey) + " starts and stops one") + ". You can close this window"; string s = n == null ? "Tweaks often promise more than they deliver. This shows whether one really changed anything in your game.\r\n\r\nClick New Test to start." : n.Report(); if (t.Text != s) t.Text = s;
        };
        which.SelectedIndexChanged += delegate { if (filling2) return; int i = which.SelectedIndex; d.BeginInvoke((Action)delegate { if (i != trialAt) taking = 0; trialAt = i; show(); }); }; add.Click += delegate { if (NewTrial(d)) show(); }; drop.Click += delegate { Trial n = Now; if (n == null) return; using (AskDialog a = new AskDialog("Test a Change", "Delete " + n.Name + "?", "The captures themselves stay on the Gaming page.", "Delete")) if (a.ShowDialog(d) != DialogResult.Yes) return; trials.Remove(n); trialAt = 0; taking = 0; SaveTrials(); show(); };
        before.Click += delegate { if (Now == null) return; taking = taking == 1 ? 0 : 1; show(); }; after.Click += delegate { if (Now == null) return; taking = taking == 2 ? 0 : 2; show(); }; cut.Click += delegate { if (Now == null) return; if (Now.Runs.RemoveAll(r => r.File == at) > 0) { SaveTrials(); show(); } }; copy.Click += delegate { if (Now != null) CopyText(Now.Name + "\r\n\r\n" + Now.Report()); };
        d.CancelButton = done; d.Controls.AddRange(new Control[] { which, add, drop, before, after, state, g, t, cut, copy, done }); trialShow = show; d.Shown += delegate { show(); }; d.Disposed += delegate { trialShow = null; m.Dispose(); }; return d;
    }
    public void TestTrials(string file)   // test mode: a made-up test
    {
        trials = new List<Trial> { new Trial { Name = "Game Mode on", Made = "" } }; double[][] v = { new double[] { 214, 151, 14.8, 341, 78, 96, 74 }, new double[] { 216, 149, 14.7, 340, 78, 97, 74 }, new double[] { 213, 152, 14.9, 342, 79, 95, 73 }, new double[] { 223, 160, 14.1, 343, 78, 97, 74 }, new double[] { 225, 162, 14.0, 344, 79, 98, 74 }, new double[] { 222, 159, 14.2, 342, 79, 96, 75 } };
        for (int i = 0; i < 6; i++) trials[0].Runs.Add(new TestRun { File = "2026-12-26 1200 Example Game - capture " + (i + 1), Game = "Example Game", After = i > 2, Seconds = 60 + i % 2, V = v[i] }); using (Form d = TrialDialog()) { d.Show(this); Application.DoEvents(); using (Bitmap b = new Bitmap(d.Width, d.Height)) { d.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file); } }
    }
}
