// RevoScope - which apps and services use each core: names for the CPU page, the Processes page and the game reports.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

class CoreUse { public long Seq; public string Error; public List<double[]> Use = new List<double[]>(); public int GamePid; public long[] Counts; public int[] Silent = new int[0]; }   // Use: thread, process, percent of that thread
class Who { public string Name; public double Use; }

partial class Form1
{
    CoreUse coreUse; volatile bool coreOn = true; Dictionary<int, string> pidNames = new Dictionary<int, string>(); Dictionary<int, List<string>> pidSvcs = new Dictionary<int, List<string>>(); Dictionary<int, double[]> pidCores = new Dictionary<int, double[]>(); int[] threadCore, coreCluster; int svcTurn;
    CpuModel Chip { get { return cpuView == null ? null : cpuView.Model; } }
    int WantCores(bool live, int pid) { return coreOn && Chip != null && (pid != 0 || live && (view == 1 || view == 4 || coreForm != null)) ? 1 : 0; }

    string AppName(int pid)
    {
        string n; List<string> s; if (pid == -1) return "Ended programs"; if (!pidNames.TryGetValue(pid, out n)) return pid == 4 ? "System" : "Process " + pid; if (n.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase)) return pidSvcs.TryGetValue(pid, out s) && s.Count > 0 ? s[0] + (s.Count > 1 ? " +" + (s.Count - 1) : "") : "Service Host"; return Tasks.Plain(n);
    }
    void NameCores(List<Proc> p, List<Svc> s) { pidNames = p.GroupBy(x => x.Pid).ToDictionary(g => g.Key, g => g.First().Name); if (s != null) pidSvcs = s.Where(x => x.Pid > 0).GroupBy(x => x.Pid).ToDictionary(g => g.Key, g => g.Select(x => x.Title).OrderBy(x => x).ToList()); }

    static List<Who> Merge(IEnumerable<Who> l) { return l.GroupBy(w => w.Name).Select(g => new Who { Name = g.Key, Use = g.Sum(w => w.Use) }).OrderByDescending(w => w.Use).ToList(); }
    void TakeCores(CoreUse u)
    {
        CpuModel m = Chip; if (m == null) return; if (threadCore == null) { threadCore = Enumerable.Repeat(-1, m.Threads.Max(t => t.Number) + 1).ToArray(); coreCluster = new int[m.Cores.Count]; foreach (CoreInfo c in m.Cores) foreach (Thr t in c.T) threadCore[t.Number] = c.Number; for (int i = 0; i < m.Clusters.Count; i++) foreach (CoreInfo c in m.Clusters[i].C) coreCluster[c.Number] = i; }
        if (u == null || !coreOn) { if (coreUse != null) { coreUse = null; pidCores = new Dictionary<int, double[]>(); foreach (Thr t in m.Threads) t.Top = null; foreach (CoreInfo c in m.Cores) c.Top = null; } return; } if (coreUse != null && u.Seq == coreUse.Seq) return; coreUse = u;
        ILookup<int, double[]> by = u.Use.ToLookup(x => (int)x[0]); foreach (CoreInfo c in m.Cores) { foreach (Thr t in c.T) t.Top = Merge(by[t.Number].Select(x => new Who { Name = AppName((int)x[1]), Use = x[2] })); c.Top = Merge(c.T.SelectMany(t => t.Top).Select(w => new Who { Name = w.Name, Use = w.Use / c.T.Count })); }
        Dictionary<int, double[]> d = new Dictionary<int, double[]>(); foreach (double[] x in u.Use) { int th = (int)x[0], core = th < threadCore.Length ? threadCore[th] : -1; if (core < 0) continue; double[] a; if (!d.TryGetValue((int)x[1], out a)) d[(int)x[1]] = a = new double[m.Cores.Count]; a[core] += x[2]; } pidCores = d; ShowCore();
    }

    string RunsOn(IEnumerable<int> pids)   // "CCD 0", "CCD 0, 92%", or on a chip with one group of cores the busiest core
    {
        CpuModel m = Chip; if (m == null || pidCores.Count == 0) return ""; double[] sum = new double[m.Cores.Count]; bool any = false; foreach (int p in pids) { double[] a; if (pidCores.TryGetValue(p, out a)) { any = true; for (int i = 0; i < a.Length; i++) sum[i] += a[i]; } } double all = sum.Sum(); if (!any || all < 0.3) return "";
        if (m.Clusters.Count > 1) { double[] c = new double[m.Clusters.Count]; for (int i = 0; i < sum.Length; i++) c[coreCluster[i]] += sum[i]; int b = Array.IndexOf(c, c.Max()); double part = c[b] / all; return m.Clusters[b].Name + (part > 0.995 ? "" : ", " + (part * 100).ToString("0") + "%"); }
        int top = Array.IndexOf(sum, sum.Max()); double share = sum[top] / all; return share < 0.3 && sum.Length > 3 ? "All over" : "Core " + top + (share > 0.995 ? "" : ", " + (share * 100).ToString("0") + "%");
    }

    // ---- where a game ran, for the reports
    static double? Fastest(CpuModel m) { double c = m == null ? 0 : m.Cores.Max(x => x.Clock); return c > 0 ? c : (double?)null; }
    static int FastGroup(CpuModel m) { if (m == null || m.Clusters.Count < 2) return -1; int v = m.Clusters.FindIndex(k => k.Detail.Contains("V-Cache")); return v >= 0 ? v : m.Clusters.FindIndex(k => k.Name == "P-cores"); }
    static string FastName(CpuModel m) { int f = FastGroup(m); return f < 0 ? null : m.Clusters[f].Name == "P-cores" ? "On P-cores" : "On V-Cache cores"; }
    const string Missing = "  Not measured: ";
    List<string> RanWhere(long[] n, out double share)   // what a report says about it. It never leaves the part out without saying why
    {
        List<string> l = Ran(Chip, n, out share); int[] s = coreUse == null ? new int[0] : coreUse.Silent; if (l.Count == 0) { l.Add(Missing + (Chip == null ? "Windows doesn't describe this CPU." : !coreOn ? "Show Which Apps Use Each Core is off in Settings." : coreUse != null && coreUse.Error != null ? coreUse.Error + "." : "Windows sent too little data about this game.")); return l; }
        if (s.Length > 0) { share = double.NaN; l.Add("  Incomplete: Windows sent no data for thread" + (s.Length == 1 ? " " : "s ") + string.Join(", ", s) + "."); } return l;
    }
    static List<string> Ran(CpuModel m, long[] n, out double share)
    {
        List<string> l = new List<string>(); share = double.NaN; if (m == null || n == null) return l; Func<Thr, long> of = t => t.Number < n.Length ? n[t.Number] : 0; double all = m.Threads.Sum(t => (double)of(t)); if (all < 2000) return l; Func<double, string> pc = v => (100 * v / all).ToString("0") + " %"; int fast = FastGroup(m);
        if (m.Clusters.Count > 1) for (int i = 0; i < m.Clusters.Count; i++) { double part = m.Clusters[i].C.SelectMany(c => c.T).Sum(t => (double)of(t)); if (i == fast) share = 100 * part / all; l.Add(("  " + (i == fast ? FastName(m) + (m.Clusters[i].Name == "P-cores" ? "" : " (" + m.Clusters[i].Name + ")") : "On " + m.Clusters[i].Name)).PadRight(30) + pc(part)); }
        if (m.Cores.Any(c => c.T.Count > 1)) l.Add("  On second threads (SMT)".PadRight(30) + pc(m.Cores.Sum(c => c.T.Skip(1).Sum(t => (double)of(t))))); l.Add("  Busiest cores".PadRight(30) + string.Join(", ", m.Cores.OrderByDescending(c => c.T.Sum(of)).Take(4).Select(c => c.Number + " (" + pc(c.T.Sum(of)) + ")"))); return l;
    }
    static long[] Since(long[] now, long[] then) { return now == null || then == null || now.Length != then.Length ? null : now.Select((v, i) => Math.Max(0, v - then[i])).ToArray(); }
    long[] GameCounts() { return coreUse != null && game != null && coreUse.GamePid == game.Pid ? coreUse.Counts : null; }
    static double ShareIn(string file) { try { System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(file), @"^  On (?:V-Cache cores|P-cores).*?\s(\d+) %", System.Text.RegularExpressions.RegexOptions.Multiline); return m.Success ? double.Parse(m.Groups[1].Value) : double.NaN; } catch (Exception) { return double.NaN; } }

    // ---- everything on one core, opened by clicking its card
    Form coreForm; Grid coreGrid; Label coreHead, coreSub; CoreInfo coreShown; string coreRow;
    void OpenCore(CoreInfo c)
    {
        coreShown = c; if (coreForm != null) { coreForm.Close(); } Form d = new Form { Text = "Core " + c.Number, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, BackColor = Skin.Back, ForeColor = Skin.Text, Font = new Font("Segoe UI", 9.5f), ClientSize = new Size(Skin.S(520), Skin.S(430)), KeyPreview = true };
        coreHead = new Label { UseMnemonic = false, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 13f), Bounds = new Rectangle(Skin.S(18), Skin.S(12), Skin.S(484), Skin.S(28)) }; coreSub = new Label { UseMnemonic = false, ForeColor = Skin.Muted, Bounds = new Rectangle(Skin.S(20), Skin.S(42), Skin.S(484), Skin.S(22)) };
        Grid g = new Grid(); ContextMenuStrip m = new ContextMenuStrip(); List<string> cols = new List<string> { "App or Service", "Core" }; List<int> wide = new List<int> { 52, 16 }; if (c.T.Count > 1) foreach (Thr t in c.T) { cols.Add("Thread " + t.Number); wide.Add(16); } Sheet(g, "Apps on this core", cols.ToArray(), wide.ToArray(), delegate(int i) { }, delegate(string k) { coreRow = k; }, m); for (int i = 1; i < cols.Count; i++) g.Columns[i].DefaultCellStyle.Alignment = g.Columns[i].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        m.Items.Add("Show in Processes", null, delegate { string n = coreRow; if (n == null) return; int pid = pidNames.Keys.FirstOrDefault(p => AppName(p) == n); if (pid == 0) return; string exe = pidNames[pid]; find.Text = Tasks.Plain(exe); SetView(4); Choose(exe); }); m.Items.Add("Move to Cores", null, delegate { string n = coreRow; int pid = n == null ? 0 : pidNames.Keys.FirstOrDefault(p => AppName(p) == n); if (pid != 0) MovePicked(pidNames[pid]); }); Dress(m); g.Dock = DockStyle.None; g.Visible = true; g.Bounds = new Rectangle(Skin.S(10), Skin.S(72), Skin.S(500), Skin.S(346));
        d.Controls.AddRange(new Control[] { coreHead, coreSub, g }); d.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) d.Close(); }; d.FormClosed += delegate { if (coreForm == d) { coreForm = null; coreGrid = null; } m.Dispose(); d.Dispose(); }; coreForm = d; coreGrid = g; coreRow = null; ShowCore(); d.Location = new Point(Left + (Width - d.Width) / 2, Top + (Height - d.Height) / 2); d.StartPosition = FormStartPosition.Manual; d.Show(this);
    }
    void ShowCore()
    {
        if (coreForm == null || coreGrid == null || coreShown == null) return; CoreInfo c = coreShown; Cluster k = Chip.Clusters.First(x => x.C.Contains(c)); coreHead.Text = "Core " + c.Number + (Chip.Clusters.Count > 1 ? " on " + k.Name : "") + (c.Clock > 0 ? ", " + (c.Clock / 1000).ToString("0.00") + " GHz" : ""); List<Who> l = (c.Top ?? new List<Who>()).Where(w => w.Use >= 0.1).ToList();
        coreSub.Text = !coreOn ? "Turned off under Settings, Show Which Apps Use Each Core." : coreUse == null ? "Waiting for the first readings..." : coreUse.Error != null ? coreUse.Error : l.Count == 0 ? "Nothing used this core in the last 5 seconds." : "Share of this core's time over the last 5 seconds";
        Func<Thr, string, string> of = (t, n) => { Who w = t.Top == null ? null : t.Top.FirstOrDefault(x => x.Name == n); return w == null ? "" : w.Use.ToString("0.0") + "%"; }; Fill(coreGrid, l.Select(w => w.Name).ToList(), l.Select(w => new[] { w.Name, w.Use.ToString("0.0") + "%" }.Concat(c.T.Count > 1 ? c.T.Select(t => of(t, w.Name)) : new string[0]).ToArray()).ToList(), l.Select(w => w.Use < 1).ToList(), l.Select(w => w.Name).ToArray(), -1, coreRow);
    }
    public void TestCore(string file) { CpuModel m = Chip; OpenCore(m.Cores.OrderByDescending(c => c.Top == null ? 0 : c.Top.Sum(w => w.Use)).First()); Application.DoEvents(); using (Bitmap b = new Bitmap(coreForm.Width, coreForm.Height)) { coreForm.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file); } }
}
