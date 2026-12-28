// RevoScope - which programs are talking to the internet, from Windows' own connection table.
// Nothing is captured or inspected: only who is connected to where. Names come from your DNS and are looked up only while the page is open.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

class Conn
{
    public bool Udp, Listening; public int Pid, State, LocalPort, Port; public IPAddress Local, Remote; public DateTime Since;
    static readonly string[] States = { "", "Closed", "Waiting", "Connecting", "Connecting", "Connected", "Closing", "Closing", "Closing", "Closing", "Closing", "Closing", "Closed" };
    public string Status { get { return Listening ? "Waiting" : State > 0 && State < States.Length ? States[State] : "Closing"; } }
}

static class Conns
{
    [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(IntPtr t, ref int size, bool sort, int family, int cls, int zero);
    [DllImport("iphlpapi.dll")] static extern int GetExtendedUdpTable(IntPtr t, ref int size, bool sort, int family, int cls, int zero);
    static int Port(IntPtr p, int at) { return Marshal.ReadByte(p, at) << 8 | Marshal.ReadByte(p, at + 1); }
    static IPAddress Ip(IntPtr p, int at, bool six) { byte[] b = new byte[six ? 16 : 4]; Marshal.Copy(new IntPtr(p.ToInt64() + at), b, 0, b.Length); IPAddress a = new IPAddress(b); return six && a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a; }
    static void Table(bool udp, bool six, Action<IntPtr> row, int step, int start)
    {
        int size = 65536, rc = 122; IntPtr b = IntPtr.Zero;
        try
        {
            for (int i = 0; i < 6 && rc == 122; i++) { size += 8192; Marshal.FreeHGlobal(b); b = Marshal.AllocHGlobal(size); rc = udp ? GetExtendedUdpTable(b, ref size, false, six ? 23 : 2, 1, 0) : GetExtendedTcpTable(b, ref size, false, six ? 23 : 2, 8, 0); }
            if (rc == 0) for (int i = 0, n = Marshal.ReadInt32(b); i < n; i++) row(new IntPtr(b.ToInt64() + start + (long)i * step));
        }
        finally { Marshal.FreeHGlobal(b); }
    }
    static DateTime When(long t) { try { return t > 0 ? DateTime.FromFileTime(t) : DateTime.MinValue; } catch { return DateTime.MinValue; } }
    public static List<Conn> Sample()
    {
        List<Conn> all = new List<Conn>();
        Table(false, false, delegate(IntPtr p) { int s = Marshal.ReadInt32(p); all.Add(new Conn { State = s, Listening = s == 2, Local = Ip(p, 4, false), LocalPort = Port(p, 8), Remote = Ip(p, 12, false), Port = Port(p, 16), Pid = Marshal.ReadInt32(p, 20), Since = When(Marshal.ReadInt64(p, 24)) }); }, 160, 8);
        Table(false, true, delegate(IntPtr p) { int s = Marshal.ReadInt32(p, 48); all.Add(new Conn { State = s, Listening = s == 2, Local = Ip(p, 0, true), LocalPort = Port(p, 20), Remote = Ip(p, 24, true), Port = Port(p, 44), Pid = Marshal.ReadInt32(p, 52), Since = When(Marshal.ReadInt64(p, 56)) }); }, 192, 8);
        Table(true, false, delegate(IntPtr p) { all.Add(new Conn { Udp = true, Listening = true, Local = Ip(p, 0, false), LocalPort = Port(p, 4), Pid = Marshal.ReadInt32(p, 8) }); }, 12, 4);
        Table(true, true, delegate(IntPtr p) { all.Add(new Conn { Udp = true, Listening = true, Local = Ip(p, 0, true), LocalPort = Port(p, 20), Pid = Marshal.ReadInt32(p, 24) }); }, 28, 4);
        return all;
    }

    public static bool Home(IPAddress a)   // an address inside your own network
    {
        byte[] b = a.GetAddressBytes(); if (b.Length == 16) return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || (b[0] & 0xFE) == 0xFC;
        return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] < 32 || b[0] == 169 && b[1] == 254;
    }
    public static string Service(int port)
    {
        switch (port) { case 443: return "HTTPS"; case 80: return "HTTP"; case 53: return "DNS"; case 853: return "Secure DNS"; case 22: return "SSH"; case 21: return "FTP"; case 445: return "File Sharing"; case 3389: return "Remote Desktop"; case 993: case 143: return "Mail"; case 587: case 465: case 25: return "Mail"; case 5228: return "Google Push"; case 5222: case 5223: return "Chat"; case 8883: case 1883: return "Smart Home"; case 8009: return "Chromecast"; case 135: return "Windows RPC"; case 1900: return "Device Discovery"; case 5353: return "Device Discovery"; case 5355: return "Name Lookup"; default: return port >= 27015 && port <= 27050 ? "Steam" : null; }
    }

    // ---- names, a few lookups at a time and each address once
    static readonly Dictionary<string, string> names = new Dictionary<string, string>(); static int busy;
    public static string NameOf(IPAddress a, bool lookUp)   // null while unknown, "" when it has no name
    {
        string k = a.ToString(), n; lock (names) { if (names.TryGetValue(k, out n)) return n; if (!lookUp || busy >= 6) return null; names[k] = null; busy++; }
        ThreadPool.QueueUserWorkItem(delegate { string found = ""; try { found = Dns.GetHostEntry(a).HostName; if (found == k) found = ""; } catch (Exception) { } lock (names) { names[k] = found; busy--; } });
        return null;
    }
}

partial class Form1
{
    readonly Grid connGrid = new Grid(); readonly Pick connBox = new Pick(); readonly Label connNote = new Label(); readonly ContextMenuStrip connMenu = new ContextMenuStrip(); List<Conn> conns = new List<Conn>(); int connSort = 0; string connPicked;
    class ConnRow { public string Key, Program, To, Address, Port, Status, Open; public int N, Num, Pid; public DateTime Since; }

    void BuildConns()
    {
        Table(connGrid, "Network connections"); string[] cols = { "Program", "Connected To", "Address", "Port", "Status", "Open For" }; int[] wide = { 20, 34, 22, 23, 10, 10 };
        for (int i = 0; i < cols.Length; i++) { DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn { HeaderText = cols[i], SortMode = DataGridViewColumnSortMode.Programmatic, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = wide[i] }; if (i == 5) c.DefaultCellStyle.Alignment = c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight; connGrid.Columns.Add(c); }
        connGrid.ShowCellToolTips = true; connGrid.ColumnHeaderMouseClick += delegate(object o, DataGridViewCellMouseEventArgs e) { connSort = e.ColumnIndex; ShowConns(); };
        connGrid.CellMouseDown += delegate(object o, DataGridViewCellMouseEventArgs e) { if (e.RowIndex < 0) return; ConnRow r = connGrid.Rows[e.RowIndex].Tag as ConnRow; connPicked = r == null ? null : r.Key; MarkConn(); if (e.Button == MouseButtons.Right) connMenu.Show(Cursor.Position); };
        connGrid.KeyUp += delegate(object o, KeyEventArgs e) { if (connGrid.CurrentCell == null || e.Control || e.KeyCode == Keys.ControlKey) return; ConnRow r = connGrid.Rows[connGrid.CurrentCell.RowIndex].Tag as ConnRow; if (r != null) { connPicked = r.Key; MarkConn(); } };
        Drop(connBox, "Which connections to show", new[] { "Show - Connected", "Show - Listening", "Show - Everything" }, Skin.S(170)); connBox.Visible = false; connBox.SelectedIndex = 0; connBox.SelectedIndexChanged += delegate { ShowConns(); };
        connNote.AutoSize = true; connNote.ForeColor = Skin.Muted; connNote.Visible = false; connNote.UseMnemonic = false; connNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0);
        connMenu.ShowImageMargin = false; connMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColors()); connMenu.Items.Add("Copy Address", null, delegate { ConnRow r = PickedConn(); if (r != null) try { Clipboard.SetText(r.Address); } catch (ExternalException) { } });
        connMenu.Items.Add("Show in Processes", null, delegate { ConnRow r = PickedConn(); Proc p = r == null ? null : procs.FirstOrDefault(x => x.Pid == r.Pid); if (p == null) return; string name = p.Name; find.Text = Tasks.Plain(name); SetView(4); Choose(name); });
        connMenu.Opening += delegate { connMenu.BackColor = Skin.Panel; foreach (ToolStripItem i in connMenu.Items) { i.BackColor = Skin.Panel; i.ForeColor = Skin.Text; } };
    }
    ConnRow PickedConn() { foreach (DataGridViewRow r in connGrid.Rows) { ConnRow c = r.Tag as ConnRow; if (c != null && c.Key == connPicked) return c; } return null; }

    static string Span(DateTime since)
    {
        if (since == DateTime.MinValue) return ""; TimeSpan t = DateTime.Now - since; if (t.TotalSeconds < 0) return "0 s";
        return t.TotalDays >= 1 ? (int)t.TotalDays + " d " + t.Hours + " h" : t.TotalHours >= 1 ? t.Hours + " h " + t.Minutes + " min" : t.TotalMinutes >= 1 ? t.Minutes + " min" : t.Seconds + " s";
    }
    ConnRow ToRow(Conn c, Dictionary<int, string> who)
    {
        string name; if (!who.TryGetValue(c.Pid, out name)) name = c.Pid == 0 ? "Closed program" : "Process " + c.Pid; int port = c.Listening ? c.LocalPort : c.Port; string s = Conns.Service(port); ConnRow r = new ConnRow { Program = Tasks.Plain(name), Pid = c.Pid, Num = port, Status = c.Status, Since = c.Since, N = 1, Port = port + (c.Udp ? " UDP" : "") + (s == null ? "" : "  " + s) };
        if (c.Listening) { bool only = IPAddress.IsLoopback(c.Local); r.To = only ? "Only this PC can connect" : "Your network, if the firewall allows it"; r.Address = c.Local.Equals(IPAddress.Any) || c.Local.Equals(IPAddress.IPv6Any) ? "All" : c.Local.ToString(); }
        else { bool self = IPAddress.IsLoopback(c.Remote), home = Conns.Home(c.Remote); string n = self || home ? null : Conns.NameOf(c.Remote, showing && view == 10 || PhoneSees(phoneConnsAt)); r.To = self ? "This PC" : home ? "Your network" : n == null ? "Looking up..." : n == "" ? "No name" : n; r.Address = c.Remote.ToString(); }
        r.Key = r.Program + "|" + r.Address + "|" + r.Port + "|" + r.Status; return r;
    }
    void ShowConns()
    {
        Dictionary<int, string> who = new Dictionary<int, string>(); foreach (Proc p in procs) who[p.Pid] = p.Name; int mode = connBox.SelectedIndex;
        List<Conn> live = conns.Where(c => !c.Listening && c.State != 12 && c.State != 11 && !IPAddress.IsLoopback(c.Remote)).ToList();
        IEnumerable<ConnRow> rows = (mode == 0 ? live : mode == 1 ? conns.Where(c => c.Listening) : conns).Select(c => ToRow(c, who)).GroupBy(r => r.Key).Select(g => { ConnRow r = g.First(); r.N = g.Count(); r.Since = g.Min(x => x.Since); r.Open = Span(r.Since); return r; });
        string want = view == 10 ? find.Text.Trim() : ""; if (want.Length > 0) rows = rows.Where(r => (r.Program + "\n" + r.To + "\n" + r.Address + "\n" + r.Port).IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
        StringComparer x0 = StringComparer.OrdinalIgnoreCase; List<ConnRow> top = (connSort == 1 ? rows.OrderBy(r => r.To, x0).ThenBy(r => r.Program, x0) : connSort == 2 ? rows.OrderBy(r => r.Address, x0) : connSort == 3 ? rows.OrderBy(r => r.Num).ThenBy(r => r.Program, x0) : connSort == 4 ? rows.OrderBy(r => r.Status, x0).ThenBy(r => r.Program, x0) : connSort == 5 ? rows.OrderBy(r => r.Since == DateTime.MinValue).ThenByDescending(r => r.Since) : rows.OrderBy(r => r.Program, x0).ThenBy(r => r.Address, x0)).Take(300).ToList();
        if (connGrid.RowCount != top.Count) connGrid.RowCount = top.Count;
        for (int i = 0; i < top.Count; i++)
        {
            ConnRow r = top[i]; connGrid.Rows[i].Tag = r; DataGridViewCellCollection c = connGrid.Rows[i].Cells; string[] t = { r.Program + (r.N > 1 ? " (" + r.N + ")" : ""), r.To, r.Address, r.Port, r.Status, r.Open }; for (int k = 0; k < t.Length; k++) if (!Equals(c[k].Value, t[k])) c[k].Value = t[k];
            c[1].Style.ForeColor = r.To == "Looking up..." || r.To == "No name" ? Skin.Muted : Skin.Text;
        }
        for (int i = 0; i < connGrid.ColumnCount; i++) connGrid.Columns[i].HeaderCell.Style.ForeColor = i == connSort ? Skin.Accent : Skin.Muted;
        int programs = live.Select(c => who.ContainsKey(c.Pid) ? who[c.Pid] : "").Distinct().Count(), places = live.Select(c => c.Remote.ToString()).Distinct().Count(); connNote.ForeColor = Skin.Muted; connNote.Text = conns.Count == 0 ? "Reading..." : live.Count + (live.Count == 1 ? " connection, " : " connections, ") + programs + (programs == 1 ? " program, " : " programs, ") + places + (places == 1 ? " address" : " addresses"); MarkConn();
    }
    void MarkConn()
    {
        int at = -1; if (connPicked != null) for (int i = 0; i < connGrid.RowCount; i++) { ConnRow r = connGrid.Rows[i].Tag as ConnRow; if (r != null && r.Key == connPicked) { at = i; break; } }
        if (at < 0) { connGrid.ClearSelection(); return; } if (connGrid.Rows[at].Displayed && (connGrid.CurrentCell == null || connGrid.CurrentCell.RowIndex != at)) connGrid.CurrentCell = connGrid.Rows[at].Cells[0]; if (!connGrid.Rows[at].Selected) { connGrid.ClearSelection(); connGrid.Rows[at].Selected = true; }
    }
    public void TestConns(int mode) { connBox.SelectedIndex = mode; }
}
