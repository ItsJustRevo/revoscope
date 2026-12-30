// RevoScope - Phone Access page: turns the phone link on, shows the QR code a phone scans, and lists the paired phones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// a small QR code maker: bytes, error correction level M, versions 1 to 10 (213 bytes)
static class Qr
{
    static readonly int[] Ecc = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 }, Blocks = { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };
    static int Raw(int v) { int r = (16 * v + 128) * v + 64; if (v >= 2) { int a = v / 7 + 2; r -= (25 * a - 10) * a - 55; if (v >= 7) r -= 36; } return r / 8; }
    static int Mul(int x, int y) { int z = 0; for (int i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >> 7) * 0x11D); z ^= ((y >> i) & 1) * x; } return z & 255; }

    public static bool[,] Make(string text)
    {
        byte[] d = Encoding.UTF8.GetBytes(text); int v = 1; while (v <= 10 && Raw(v) - Ecc[v] * Blocks[v] < d.Length + (v < 10 ? 2 : 3)) v++; if (v > 10) throw new ArgumentException("Too long for a QR code.");
        int room = Raw(v) - Ecc[v] * Blocks[v]; List<bool> bits = new List<bool>(); Action<int, int> put = (x, n) => { for (int i = n - 1; i >= 0; i--) bits.Add(((x >> i) & 1) != 0); };
        put(4, 4); put(d.Length, v < 10 ? 8 : 16); foreach (byte b in d) put(b, 8); put(0, Math.Min(4, room * 8 - bits.Count)); put(0, (8 - bits.Count % 8) % 8);
        for (int pad = 0xEC; bits.Count < room * 8; pad ^= 0xEC ^ 0x11) put(pad, 8);
        byte[] data = new byte[room]; for (int i = 0; i < bits.Count; i++) if (bits[i]) data[i >> 3] |= (byte)(128 >> (i & 7));
        return Draw(v, Mix(v, data));
    }
    static byte[] Mix(int v, byte[] data)   // error correction for every block, then the blocks woven together
    {
        int nb = Blocks[v], el = Ecc[v], raw = Raw(v), shorts = nb - raw % nb, len = raw / nb - el; int[] g = new int[el]; g[el - 1] = 1; int root = 1;
        for (int i = 0; i < el; i++) { for (int j = 0; j < el; j++) { g[j] = Mul(g[j], root); if (j + 1 < el) g[j] ^= g[j + 1]; } root = Mul(root, 2); }
        List<byte[]> ds = new List<byte[]>(), es = new List<byte[]>(); int at = 0;
        for (int i = 0; i < nb; i++)
        {
            byte[] b = new byte[len + (i < shorts ? 0 : 1)]; Array.Copy(data, at, b, 0, b.Length); at += b.Length; int[] r = new int[el];
            foreach (byte x in b) { int f = x ^ r[0]; for (int j = 0; j < el - 1; j++) r[j] = r[j + 1]; r[el - 1] = 0; for (int j = 0; j < el; j++) r[j] ^= Mul(g[j], f); }
            ds.Add(b); es.Add(r.Select(x => (byte)x).ToArray());
        }
        List<byte> o = new List<byte>(); for (int i = 0; i <= len; i++) foreach (byte[] b in ds) if (i < b.Length) o.Add(b[i]); for (int i = 0; i < el; i++) foreach (byte[] b in es) o.Add(b[i]); return o.ToArray();
    }
    static bool[,] Draw(int v, byte[] code)
    {
        int n = v * 4 + 17; bool[,] m = new bool[n, n], fix = new bool[n, n]; Action<int, int, bool> set = (x, y, on) => { if (x >= 0 && y >= 0 && x < n && y < n) { m[x, y] = on; fix[x, y] = true; } };
        for (int i = 0; i < n; i++) { set(6, i, i % 2 == 0); set(i, 6, i % 2 == 0); }
        foreach (Point p in new[] { new Point(3, 3), new Point(n - 4, 3), new Point(3, n - 4) }) for (int dy = -4; dy <= 4; dy++) for (int dx = -4; dx <= 4; dx++) { int far = Math.Max(Math.Abs(dx), Math.Abs(dy)); set(p.X + dx, p.Y + dy, far != 2 && far != 4); }
        if (v > 1)
        {
            int c = v / 7 + 2, step = (v * 4 + c * 2 + 1) / (c * 2 - 2) * 2; int[] a = new int[c]; a[0] = 6; for (int i = c - 1, q = n - 7; i > 0; i--, q -= step) a[i] = q;
            for (int i = 0; i < c; i++) for (int j = 0; j < c; j++) if (!(i == 0 && j == 0 || i == 0 && j == c - 1 || i == c - 1 && j == 0)) for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++) set(a[i] + dx, a[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }
        if (v >= 7) { int r = v; for (int i = 0; i < 12; i++) r = (r << 1) ^ ((r >> 11) * 0x1F25); int b = v << 12 | r; for (int i = 0; i < 18; i++) { bool on = ((b >> i) & 1) != 0; int x = n - 11 + i % 3, y = i / 3; set(x, y, on); set(y, x, on); } }
        Format(n, 0, set); int k = 0;
        for (int right = n - 1; right >= 1; right -= 2) { if (right == 6) right = 5; for (int up = 0; up < n; up++) for (int j = 0; j < 2; j++) { int x = right - j, y = ((right + 1) & 2) == 0 ? n - 1 - up : up; if (!fix[x, y] && k < code.Length * 8) { m[x, y] = ((code[k >> 3] >> (7 - (k & 7))) & 1) != 0; k++; } } }
        int best = 0, low = int.MaxValue; for (int t = 0; t < 8; t++) { Mask(m, fix, n, t); Format(n, t, set); int s = Score(m, n); if (s < low) { low = s; best = t; } Mask(m, fix, n, t); }
        Mask(m, fix, n, best); Format(n, best, set); return m;
    }
    static void Format(int n, int mask, Action<int, int, bool> set)
    {
        int r = mask; for (int i = 0; i < 10; i++) r = (r << 1) ^ ((r >> 9) * 0x537); int b = (mask << 10 | r) ^ 0x5412; Func<int, bool> bit = i => ((b >> i) & 1) != 0;   // level M is 00
        for (int i = 0; i <= 5; i++) set(8, i, bit(i)); set(8, 7, bit(6)); set(8, 8, bit(7)); set(7, 8, bit(8)); for (int i = 9; i < 15; i++) set(14 - i, 8, bit(i));
        for (int i = 0; i < 8; i++) set(n - 1 - i, 8, bit(i)); for (int i = 8; i < 15; i++) set(8, n - 15 + i, bit(i)); set(8, n - 8, true);
    }
    static void Mask(bool[,] m, bool[,] fix, int n, int t)
    {
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            if (fix[x, y]) continue; bool f;
            switch (t) { case 0: f = (x + y) % 2 == 0; break; case 1: f = y % 2 == 0; break; case 2: f = x % 3 == 0; break; case 3: f = (x + y) % 3 == 0; break; case 4: f = (x / 3 + y / 2) % 2 == 0; break; case 5: f = x * y % 2 + x * y % 3 == 0; break; case 6: f = (x * y % 2 + x * y % 3) % 2 == 0; break; default: f = ((x + y) % 2 + x * y % 3) % 2 == 0; break; }
            if (f) m[x, y] = !m[x, y];
        }
    }
    static int Score(bool[,] m, int n)   // long runs, solid squares and an uneven balance are harder to scan
    {
        int s = 0, dark = 0; for (int way = 0; way < 2; way++) for (int a = 0; a < n; a++) { int run = 1; for (int b = 1; b <= n; b++) { if (b < n && (way == 0 ? m[b, a] == m[b - 1, a] : m[a, b] == m[a, b - 1])) run++; else { if (run >= 5) s += run - 2; run = 1; } } }
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { if (m[x, y]) dark++; if (x + 1 < n && y + 1 < n && m[x, y] == m[x + 1, y] && m[x, y] == m[x, y + 1] && m[x, y] == m[x + 1, y + 1]) s += 3; }
        return s + Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
    }
}

class QrView : Control
{
    bool[,] code; string text = "";
    public QrView() { DoubleBuffered = true; ResizeRedraw = true; AccessibleRole = AccessibleRole.Graphic; AccessibleName = "QR code to scan with the phone"; }
    public string Code { get { return text; } set { if (text == value) return; text = value; code = value == "" ? null : Qr.Make(value); Invalidate(); } }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor); if (code == null) return; int n = code.GetLength(0), one = Math.Min(Width, Height) / (n + 8); if (one < 1) return;
        int all = one * (n + 8), left = (Width - all) / 2, top = (Height - all) / 2; e.Graphics.FillRectangle(Brushes.White, left, top, all, all);
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (code[x, y]) e.Graphics.FillRectangle(Brushes.Black, left + (x + 4) * one, top + (y + 4) * one, one, one);
    }
}

class PhoneRow { public string Id, Name; public DateTime Added, Seen; public bool Live, Changes, Charging; public string Unlock, Lock; public double? Level; }   // Level and Charging: the phone's own battery, from app 1.43 on
class PhoneStatus
{
    public bool On, Open; public string Error, Address, Link; public int Left, Server; public List<PhoneRow> Phones = new List<PhoneRow>();
    // a test copy talks to a test link, never to the installed one
    public static readonly bool Installed = AppDomain.CurrentDomain.BaseDirectory.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase); static readonly string Pipe = Installed ? "RevoScopeLink" : "RevoScopeLinkTest";
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle p, out int pid);
    static DateTime Time(object o) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(Convert.ToDouble(o)).ToLocalTime(); }

    public static PhoneStatus Ask(string what)   // null when the link isn't running
    {
        try
        {
            using (NamedPipeClientStream p = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut)) using (MemoryStream m = new MemoryStream())
            {
                p.Connect(1000); int pid; if (!GetNamedPipeServerProcessId(p.SafePipeHandle, out pid)) pid = 0; byte[] b = Encoding.UTF8.GetBytes(what + "\n"); p.Write(b, 0, b.Length); b = new byte[8192]; int n; while ((n = p.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, n); if (b[n - 1] == 10) break; }
                Dictionary<string, object> o = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(m.ToArray()));
                PhoneStatus s = new PhoneStatus { On = (bool)o["on"], Open = (bool)o["open"], Error = (string)o["error"], Address = (string)o["address"], Link = (string)o["link"], Left = (int)o["left"], Server = pid };
                foreach (Dictionary<string, object> q in (IEnumerable)o["phones"]) s.Phones.Add(new PhoneRow { Id = (string)q["id"], Name = (string)q["name"], Added = Time(q["added"]), Seen = Time(q["seen"]), Live = (bool)q["live"], Level = q.ContainsKey("level") && q["level"] is int ? (double?)(int)q["level"] : null, Charging = q.ContainsKey("plugged") && q["plugged"] is bool && (bool)q["plugged"], Changes = q.ContainsKey("changes") && (bool)q["changes"], Unlock = q.ContainsKey("unlock") ? q["unlock"] as string : null, Lock = q.ContainsKey("lock") ? q["lock"] as string : null });
                return s;
            }
        }
        catch (Exception) { return null; }
    }
    public static bool PublicNet()   // Windows treats the connected network as a public one, so its firewall keeps phones out
    {
        try
        {
            dynamic l = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))); bool any = false, good = false;
            foreach (dynamic n in l.GetNetworks(1)) { any = true; if ((int)n.GetCategory() != 0) good = true; } return any && !good;
        }
        catch (Exception) { return false; }
    }
}

partial class Form1
{
    readonly Panel phonePanel = new Panel(); readonly Grid phoneGrid = new Grid(); readonly TextBox phoneText = new TextBox(); readonly QrView phoneCode = new QrView(); readonly Button phoneSwitch = new Button(), phonePair = new Button(), phoneDrop = new Button(), phoneAllow = new Button(), phoneGet = new Button(); readonly Label phoneNote = new Label(); readonly ContextMenuStrip phoneMenu = new ContextMenuStrip();
    readonly System.Windows.Forms.Timer phoneTick = new System.Windows.Forms.Timer { Interval = 1000 }; PhoneStatus phones; string phonePicked, phoneShown = null; bool phoneBusy, phonePublic, phoneAsked, phoneApp; int phoneCount = -1;

    void BuildPhone()
    {
        Sheet(phoneGrid, "Paired phones", new[] { "Phone", "Now", "Last Seen", "Paired", "Changes to This PC" }, new[] { 30, 16, 18, 16, 20 }, delegate(int i) { }, delegate(string k) { phonePicked = k; ShowPhones(); }, phoneMenu); phoneMenu.Items.Add("Remove Phone", null, delegate { DropPhone(); }); Dress(phoneMenu); phoneGrid.Visible = true;
        phoneText.Multiline = true; phoneText.ReadOnly = true; phoneText.ScrollBars = ScrollBars.Vertical; phoneText.BorderStyle = BorderStyle.None; phoneText.BackColor = Skin.Panel; phoneText.ForeColor = Skin.Text; phoneText.Dock = DockStyle.Fill; phoneText.AccessibleName = "About phone access"; phoneText.HandleCreated += delegate { SetWindowTheme(phoneText.Handle, "DarkMode_Explorer", null); };
        Panel edge = new Panel { Dock = DockStyle.Bottom, Height = Skin.S(130), BackColor = Skin.Panel, Padding = new Padding(Skin.S(12), Skin.S(10), Skin.S(4), Skin.S(8)) }; edge.Controls.Add(phoneText);
        phoneCode.Dock = DockStyle.Right; phoneCode.Width = Skin.S(330); phoneCode.BackColor = Skin.Back; phoneCode.Visible = false;
        phonePanel.Dock = DockStyle.Fill; phonePanel.Visible = false; phonePanel.BackColor = Skin.Back; phonePanel.Controls.Add(phoneGrid); phonePanel.Controls.Add(phoneCode); phonePanel.Controls.Add(edge);
        phoneSwitch.Text = "Turn On"; phonePair.Text = "Pair a Phone"; phoneDrop.Text = "Remove Phone"; phoneAllow.Text = "Allow Changes"; phoneAllow.Click += delegate { AllowPhone(); }; phoneGet.Text = "Get the App"; phoneGet.Click += delegate { phoneApp = !phoneApp; if (phoneApp && phones != null && phones.Left > 0) AskPhones("cancel"); ShowPhones(); }; foreach (Button b in new[] { phoneSwitch, phonePair, phoneGet, phoneAllow, phoneUnlock, phoneDrop }) { b.AutoSize = true; Flat(b); b.Visible = false; } phoneNote.AutoSize = true; phoneNote.Visible = false; phoneNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0); phoneNote.ForeColor = Skin.Muted;
        phoneSwitch.Click += delegate { if (phones != null) AskPhones(phones.On ? "off" : "on"); }; phonePair.Click += delegate { if (phones == null) return; phoneApp = false; AskPhones(phones.Left > 0 ? "cancel" : "pair"); }; phoneDrop.Click += delegate { DropPhone(); }; phoneUnlock.Click += delegate { UnlockPhone(); };
        phoneTick.Tick += delegate { if (view != 23) phoneTick.Stop(); else if (showing) AskPhones("status"); };
    }
    void PhoneView(int v)
    {
        bool on = v == 23; if (!on && phones != null && phones.Left > 0) AskPhones("cancel");   // the code goes when its page does
        phonePanel.Visible = phoneNote.Visible = on; phoneSwitch.Visible = phonePair.Visible = phoneGet.Visible = phoneAllow.Visible = phoneUnlock.Visible = phoneDrop.Visible = phoneApp = false; if (!on) return; phoneCount = -1; phoneShown = null; ShowPhones(); AskPhones("status"); phoneTick.Start();
    }
    void AllowPhone()
    {
        PhoneRow p = phones == null ? null : phones.Phones.FirstOrDefault(x => x.Id == phonePicked); if (p == null) return; if (p.Changes) { AskPhones("deny " + p.Id); return; }
        using (AskDialog d = new AskDialog("Phone Access", "Let " + p.Name + " change this PC?", "It can end programs, change startup apps, tweaks and power plans, clean up files, and restart or shut down the PC. Each time it needs a fingerprint on the phone, or the phone's PIN if you choose that there. You can stop this here at any time.", "Allow")) if (d.ShowDialog(this) == DialogResult.Yes) AskPhones("allow " + p.Id);
    }
    void DropPhone()
    {
        PhoneRow p = phones == null ? null : phones.Phones.FirstOrDefault(x => x.Id == phonePicked); if (p == null) return;
        using (AskDialog d = new AskDialog("Phone Access", "Remove " + p.Name + "?", "It's disconnected at once and has to be paired again to get back in.", "Remove")) if (d.ShowDialog(this) != DialogResult.Yes) return; AskPhones("remove " + p.Id);
    }
    public void TestPhoneApp() { phoneApp = true; ShowPhones(); }
    string phoneNext;
    internal void AskPhones(string what)
    {
        if (phoneBusy) { if (what != "status") phoneNext = what; return; } phoneBusy = true;
        new Thread(delegate() { PhoneStatus s = PhoneStatus.Ask(what); bool pub = s != null && s.On && PhoneStatus.PublicNet(); try { BeginInvoke((Action)delegate { phoneBusy = false; phoneAsked = true; phones = s; phonePublic = pub; ShowPhones(); Strip(); string q = phoneNext; phoneNext = null; if (q != null) AskPhones(q); }); } catch (InvalidOperationException) { } }) { IsBackground = true, Name = "phones" }.Start();
    }
    DateTime phoneAt;
    void LookPhones()   // for the top of the window on every other page. Not while nobody sees it or a game runs
    {
        if (view == 23 || phoneBusy || !drawn || Beat.Calm || (DateTime.UtcNow - phoneAt).TotalSeconds < (phones != null && phones.On && phones.Phones.Count > 0 ? 3 : 20)) return; phoneAt = DateTime.UtcNow; phoneBusy = true;
        new Thread(delegate() { PhoneStatus s = PhoneStatus.Ask("status"); try { BeginInvoke((Action)delegate { phoneBusy = false; phoneAsked = true; phones = s; ShowPhones(); Strip(); string q = phoneNext; phoneNext = null; if (q != null) AskPhones(q); }); } catch (InvalidOperationException) { } }) { IsBackground = true, Name = "phones" }.Start();
    }
    void Strip()   // the batteries at the top of the window, and the phone while it's connected
    {
        if (snap == null) return; List<BatteryStrip.One> l = snap.Hardware.Where(h => h.Type == "Battery").OrderByDescending(h => h.Readings[0].Value.HasValue).Select(h => new BatteryStrip.One { Name = h.Brief, Level = h.Readings[0].Value, Charging = h.Charging, Low = Low(h, h.Readings[0]) }).ToList();
        if (phones != null && phones.On) { List<PhoneRow> here = phones.Phones.Where(x => x.Live).Take(2).ToList(); l.AddRange(here.Select(x => new BatteryStrip.One { Phone = true, Name = here.Count > 1 ? x.Name : "Phone", Level = x.Level, Charging = x.Charging, Low = !x.Charging && x.Level <= (lowAt == 0 ? 10 : lowAt) })); }
        if (charge.Set(l)) header.PerformLayout();
    }
    static string PhoneTime(DateTime t) { double m = (DateTime.Now - t).TotalMinutes; return m < 1 ? "Just now" : m < 60 ? (int)m + " min ago" : t.Date == DateTime.Today ? "Today " + t.ToString("t") : t.ToString("d"); }
    void ShowPhones()
    {
        if (view != 23) return; PhoneStatus s = phones; List<PhoneRow> l = s == null ? new List<PhoneRow>() : s.Phones; bool pairing = s != null && s.Left > 0, grew = phoneCount >= 0 && l.Count > phoneCount; phoneCount = s == null ? -1 : l.Count;
        List<string[]> rows = l.Select(p => new[] { p.Name, p.Live ? (p.Level.HasValue ? "Connected (" + Math.Round(p.Level.Value) + "%" + (p.Charging ? ", charging" : "") + ")" : "Connected") : "Not connected", p.Live ? "Now" : PhoneTime(p.Seen), p.Added.ToString("d"), p.Changes ? "Allowed" : "Off" }).ToList(); string now = phonePicked + "|" + string.Join("|", rows.Select(r => string.Join(",", r)));
        if (now != phoneShown) { phoneShown = now; Fill(phoneGrid, l.Select(p => p.Id).ToList(), rows, l.Select(p => !p.Live).ToList(), l.Select(p => p.Name).ToArray(), -1, phonePicked); }
        phoneSwitch.Visible = s != null; phonePair.Visible = s != null && s.On && s.Open; PhoneRow me = l.FirstOrDefault(p => p.Id == phonePicked); phoneDrop.Visible = phoneAllow.Visible = me != null; ShowUnlock(me); if (me != null) phoneAllow.Text = me.Changes ? "Stop Changes" : "Allow Changes"; phoneSwitch.Text = s != null && s.On ? "Turn Off" : "Turn On"; phonePair.Text = pairing ? "Cancel" : "Pair a Phone";
        bool get = phoneApp && !pairing; phoneGet.Visible = phoneAsked; phoneGet.Text = get ? "Hide Code" : "Get the App";   // the page of this very version, so the app and RevoScope fit together
        phoneCode.Code = pairing ? s.Link : get ? "https://github.com/ItsJustRevo/revoscope/releases/tag/v" + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + (Updates.Trial ? "-test" : "") : ""; phoneCode.Visible = pairing || get;
        phoneNote.Text = s == null ? (phoneAsked ? "The phone link isn't running" : "") : !s.On ? "Phone access is off" : !s.Open ? s.Error : pairing ? "Waiting for the phone: " + s.Left / 60 + ":" + (s.Left % 60).ToString("00") : grew ? "Paired" : "On at " + s.Address;
        string t = get ? "Scan the code with your phone's camera. It opens the download page on GitHub. Under Assets, tap the file that starts with RevoScope-Phone, then open it. Android asks whether your browser may install apps.\r\n\r\nThe app is free, for Android 10 or newer." : s == null ? (phoneAsked ? "The phone link is part of RevoScope and runs in the background. Install RevoScope again to put it back." : "")
            : phonePublic ? "Windows treats this network as public, so its firewall keeps phones out. At home, open Settings > Network & internet, click your network, and pick Private network."
            : pairing ? "Scan the code with the RevoScope app on your phone. The phone has to be on the same home network. The code works once."
            : !s.On ? "See this PC's temperatures, speeds and FPS on your phone while you're at home, and start its tests from there. Turn it on, then pair your phone.\r\n\r\nOnly phones you pair can connect, only from your own network, and the connection is encrypted. Your PC's readings never go over the internet.\r\n\r\nThe phone app is a separate, free download for Android 10 or newer. Click Get the App."
            : l.Count == 0 ? "No app on your phone yet? Click Get the App and scan the code with your phone's camera. It needs Android 10 or newer.\r\n\r\nThen click Pair a Phone and scan that code with the app." : "Paired phones can see this PC's readings and start its tests while they're on your home network. Tests need RevoScope open or in the tray. Click a phone to remove it, or to let it change things on this PC.";
        if (phoneText.Text != t) phoneText.Text = t;
    }
}
