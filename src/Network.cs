// PC Sensor Hub - Network and Home network pages: live traffic, speed test and connection checks.
// The internet is only contacted while Home network is open (pings and one DNS lookup) or when a speed test is started.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Web.Script.Serialization;
using System.Windows.Media;
using DC = System.Drawing.Color;

static class Net
{
    [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint dest, out int index);

    // the adapter Windows would use to reach the internet, or the first connected one
    public static NetworkInterface Primary()
    {
        int best; if (GetBestInterface(0x01010101, out best) != 0) best = -1; NetworkInterface spare = null;
        foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            try { if (n.GetIPProperties().GetIPv4Properties().Index == best) return n; } catch (NetworkInformationException) { }
            if (spare == null && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel) spare = n;
        }
        return spare;
    }
    public static bool Wireless(NetworkInterface n) { return n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211; }
    public static string Kind(NetworkInterface n) { return Wireless(n) ? "Wi-Fi" : n.NetworkInterfaceType.ToString().Contains("Ethernet") ? "Ethernet" : "Network"; }
    public static string Bits(double mbps) { return double.IsNaN(mbps) ? "-" : mbps >= 1000 ? (mbps / 1000).ToString(mbps >= 10000 ? "0.0" : "0.00") + " Gbps" : mbps.ToString(mbps >= 100 ? "0" : mbps >= 10 ? "0.0" : "0.00") + " Mbps"; }
    public static string Link(double bits) { return bits >= 1e9 ? (bits / 1e9).ToString("0.#") + " Gbps" : (bits / 1e6).ToString("0") + " Mbps"; }
    public static string Bytes(double b) { return b >= 1e12 ? (b / 1e12).ToString("0.00") + " TB" : b >= 1e9 ? (b / 1e9).ToString("0.00") + " GB" : b >= 1e6 ? (b / 1e6).ToString("0.0") + " MB" : (b / 1e3).ToString("0") + " KB"; }
    public static double Ceil(double v) { if (v <= 1) return 1; double p = Math.Pow(10, Math.Floor(Math.Log10(v))); foreach (double k in new[] { 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 }) if (k * p >= v) return k * p; return v; }
    public static string Ms(double v) { return double.IsNaN(v) ? "-" : v < 10 ? v.ToString("0.0") + " ms" : v.ToString("0") + " ms"; }
    public static double Jitter(IList<double> p) { if (p.Count < 2) return double.NaN; double s = 0; for (int i = 1; i < p.Count; i++) s += Math.Abs(p[i] - p[i - 1]); return s / (p.Count - 1); }
    public static double Middle(IEnumerable<double> p) { double[] a = p.OrderBy(x => x).ToArray(); return a.Length == 0 ? double.NaN : a[a.Length / 2]; }
}

class NetSample { public string Name = "", Kind = ""; public string Id; public double Link; public long Rx, Tx; public double At; }

class NetModel
{
    public readonly Hist H = new Hist(); public NetSample Now; public double Down, Up, PeakDown, PeakUp; public long Got, Sent;
    NetworkInterface nic; DateTime looked;
    public NetSample Read()   // background thread
    {
        if (nic == null || (DateTime.Now - looked).TotalSeconds > 5) { nic = Net.Primary(); looked = DateTime.Now; }
        if (nic == null) return null;
        IPInterfaceStatistics s = nic.GetIPStatistics();
        return new NetSample { Name = nic.Description, Kind = Net.Kind(nic), Id = nic.Id, Link = nic.Speed, Rx = s.BytesReceived, Tx = s.BytesSent, At = Clock.Now };
    }
    public void Apply(NetSample s)   // window thread
    {
        NetSample p = Now; Now = s; if (s == null) { Down = Up = 0; return; }
        if (p == null || p.Id != s.Id || s.Rx < p.Rx || s.Tx < p.Tx || s.At <= p.At) return;
        double k = 8 / (s.At - p.At) / 1000; Down = (s.Rx - p.Rx) * k; Up = (s.Tx - p.Tx) * k; Got += s.Rx - p.Rx; Sent += s.Tx - p.Tx;
        PeakDown = Math.Max(PeakDown, Down); PeakUp = Math.Max(PeakUp, Up); H.Begin((long)s.At); H.Set("down", Down); H.Set("up", Up); H.End();
    }
}

class SpeedResult
{
    public DateTime When; public double Down, Up, Ping, Jitter, DownPing, UpPing, MB; public string Server = "", Link = "";
    public double Added { get { return Math.Max(0, Math.Max(DownPing, UpPing) - Ping); } }
    public string Grade { get { double a = Added; return double.IsNaN(a) ? "-" : a < 5 ? "A+" : a < 30 ? "A" : a < 60 ? "B" : a < 200 ? "C" : a < 400 ? "D" : "F"; } }
    static string N(double d) { return d.ToString("0.##", CultureInfo.InvariantCulture); }
    public string Csv { get { return string.Join(",", When.ToString("yyyy-MM-dd HH:mm:ss"), N(Down), N(Up), N(Ping), N(Jitter), N(DownPing), N(UpPing), N(MB), Server, Link); } }
    const string Header = "Time,Download Mbps,Upload Mbps,Ping ms,Jitter ms,Ping while downloading ms,Ping while uploading ms,Data used MB,Server,Link";
    public static string File { get { return Path.Combine(Path.GetDirectoryName(Session.Folder), "Speed tests.csv"); } }
    public void Save() { Directory.CreateDirectory(Path.GetDirectoryName(File)); System.IO.File.AppendAllText(File, (System.IO.File.Exists(File) ? "" : Header + "\r\n") + Csv + "\r\n"); }
    public static List<SpeedResult> Load()
    {
        List<SpeedResult> r = new List<SpeedResult>();
        try
        {
            if (!System.IO.File.Exists(File)) return r;
            foreach (string l in System.IO.File.ReadAllLines(File).Skip(1))
            {
                string[] c = l.Split(','); DateTime t; if (c.Length < 10 || !DateTime.TryParse(c[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                double[] d = c.Skip(1).Take(7).Select(x => { double v; return double.TryParse(x, NumberStyles.Any, CultureInfo.InvariantCulture, out v) ? v : double.NaN; }).ToArray();
                r.Add(new SpeedResult { When = t, Down = d[0], Up = d[1], Ping = d[2], Jitter = d[3], DownPing = d[4], UpPing = d[5], MB = d[6], Server = c[8], Link = c[9] });
            }
        }
        catch (IOException) { }
        return r;
    }
}

// Speed test against Cloudflare's public endpoints or the nearest public LibreSpeed server. Several connections at once, eight seconds each way, first moments left out.
class SpeedTest
{
    public static string Host = "speed.cloudflare.com", Root = "https://speed.cloudflare.com"; public static int Port = 443; const int Lines = 10;   // tests point these at a local server
    public static readonly string[] Sites = { "Cloudflare", "LibreSpeed" }; public int Site; string host, root, getPath, putPath;
    static DateTime again = DateTime.MinValue; public static string Wait { get { return DateTime.Now < again ? "Cloudflare limits testing to a few gigabytes an hour. Test again after " + again.ToString("h:mm tt") + ", or pick another site." : ""; } }
    public volatile bool Running; public volatile string Phase = "", Error = ""; public double Live; public SpeedResult Result;
    public readonly List<Point> DownLine = new List<Point>(), UpLine = new List<Point>();   // seconds, Mbps. Lock before use.
    volatile bool stop, phaseOver, cut; long bytes, total; int refused, failed, whole; string why = "";
    readonly List<HttpWebRequest> open = new List<HttpWebRequest>();

    public void Stop() { stop = true; }
    public void Start(string link, Action<SpeedResult> done)
    {
        if (Running) return; Running = true; stop = cut = false; Error = ""; Result = null; total = 0; Live = 0; Phase = "Finding the nearest server"; lock (DownLine) { DownLine.Clear(); UpLine.Clear(); }
        new Thread(delegate()
        {
            SpeedResult r = null;
            try { r = Run(link); } catch (Exception e) { Error = stop ? "" : refused >= 3 ? e.Message : "The speed test didn't work: " + (e.InnerException ?? e).Message; r = null; }
            if (stop) { Error = "Stopped."; r = null; } Result = r; Live = 0; Phase = ""; Running = false; done(r);
        }) { IsBackground = true }.Start();
    }

    HttpWebRequest Ask(string path, string group)
    {
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(root + path); r.UserAgent = "PC Sensor Hub"; r.Timeout = r.ReadWriteTimeout = 10000; r.ConnectionGroupName = group; r.ServicePoint.ConnectionLimit = 64; r.ServicePoint.Expect100Continue = false; r.ServicePoint.UseNagleAlgorithm = false; return r;
    }

    SpeedResult Run(string link)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; SpeedResult r = new SpeedResult { When = DateTime.Now, Link = link };
        if (Site == 1) Nearest(r); else
        {
            host = Host; root = Root; getPath = "/__down?bytes=50000000"; putPath = "/__up";
        using (WebResponse w = Ask("/cdn-cgi/trace", "info").GetResponse()) using (StreamReader s = new StreamReader(w.GetResponseStream()))
            foreach (string l in s.ReadToEnd().Split('\n')) if (l.StartsWith("colo=")) r.Server = "Cloudflare " + l.Substring(5).Trim();
        }
        IPAddress ip = Dns.GetHostAddresses(host).OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).First();
        Phase = "Measuring ping"; List<double> idle = new List<double>(); Probe(ip); for (int i = 0; i < 15 && !stop; i++) { double p = Probe(ip); if (!double.IsNaN(p)) idle.Add(p); Thread.Sleep(80); }
        r.Ping = Net.Middle(idle); r.Jitter = Net.Jitter(idle); if (stop) return null;
        Phase = "Testing download"; r.Down = Load(ip, false, DownLine, out r.DownPing); if (stop) return null; Thread.Sleep(400);
        Phase = "Testing upload"; r.Up = Load(ip, true, UpLine, out r.UpPing); r.MB = total / 1e6; if (cut) r.Server += " (cut short by the server)"; return r;
    }

    // asks LibreSpeed for its public servers and picks the one that answers fastest
    void Nearest(SpeedResult r)
    {
        root = "https://librespeed.org"; object[] list; using (WebResponse w = Ask("/backend-servers/servers.php", "list").GetResponse()) using (StreamReader s = new StreamReader(w.GetResponseStream())) list = new JavaScriptSerializer().Deserialize<object[]>(s.ReadToEnd());
        var found = list.OfType<Dictionary<string, object>>().Select(d => { string b = Convert.ToString(d["server"]); if (b.StartsWith("//")) b = "https:" + b; Uri a; return new { Name = Convert.ToString(d["name"]).Replace(",", ""), Url = b.TrimEnd('/'), Get = "/" + Convert.ToString(d["dlURL"]).TrimStart('/'), Put = "/" + Convert.ToString(d["ulURL"]).TrimStart('/'), Ok = b.StartsWith("https://") && Uri.TryCreate(b, UriKind.Absolute, out a) }; }).Where(x => x.Ok).ToArray();
        double[] ms = new double[found.Length]; Thread[] t = new Thread[found.Length];
        for (int i = 0; i < found.Length; i++) { int k = i; ms[k] = double.NaN; t[k] = new Thread(delegate() { try { IPAddress a = Dns.GetHostAddresses(new Uri(found[k].Url).Host).First(x => x.AddressFamily == AddressFamily.InterNetwork); double one = Probe(a), two = Probe(a); ms[k] = double.IsNaN(two) ? one : Math.Min(one, two); } catch { } }) { IsBackground = true }; t[k].Start(); }
        foreach (Thread x in t) x.Join(3000);
        foreach (int i in Enumerable.Range(0, found.Length).Where(k => !double.IsNaN(ms[k])).OrderBy(k => ms[k]).Take(5))
        {
            if (stop) return; root = found[i].Url; host = new Uri(root).Host;
            try { using (Ask(found[i].Put, "hello").GetResponse()) { } getPath = found[i].Get + (found[i].Get.Contains("?") ? "&" : "?") + "ckSize=100"; putPath = found[i].Put; r.Server = "LibreSpeed " + found[i].Name; return; } catch (WebException) { }
        }
        throw new Exception("none of the LibreSpeed servers answered.");
    }

    // time to open a connection: one trip there and back, without any server work
    static double Probe(IPAddress ip)
    {
        using (Socket s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
        {
            Stopwatch t = Stopwatch.StartNew(); IAsyncResult a = s.BeginConnect(ip, Port, null, null);
            if (!a.AsyncWaitHandle.WaitOne(2000)) return double.NaN; double ms = t.Elapsed.TotalMilliseconds; try { s.EndConnect(a); return ms; } catch (SocketException) { return double.NaN; }
        }
    }

    double Load(IPAddress ip, bool up, List<Point> line, out double ping)
    {
        phaseOver = false; bytes = 0; refused = failed = whole = 0; why = ""; string mark = Guid.NewGuid().ToString("N"); List<double> pings = new List<double>(); Thread[] t = new Thread[Lines];
        for (int i = 0; i < Lines; i++) { string g = mark + i; t[i] = new Thread(delegate() { if (up) Send(g); else Get(g); }) { IsBackground = true }; t[i].Start(); }
        Thread pinger = new Thread(delegate() { Thread.Sleep(700); while (!phaseOver) { double p = Probe(ip); if (!phaseOver && !double.IsNaN(p)) lock (pings) pings.Add(p); Thread.Sleep(150); } }) { IsBackground = true }; pinger.Start();
        Stopwatch w = Stopwatch.StartNew(); List<double> at = new List<double> { 0 }; List<long> got = new List<long> { 0 }; double speed = 0;
        while (!stop && w.Elapsed.TotalSeconds < 8)
        {
            Thread.Sleep(100); double now = w.Elapsed.TotalSeconds; long n = Interlocked.Read(ref bytes); at.Add(now); got.Add(n);
            Live = Rate(at, got, 0.5); lock (DownLine) line.Add(new Point(now, Live));
            if (refused > 0 && now > 1.5) { cut = true; break; }   // told to stop: keep the speed measured before that
            if (refused >= 3) { phaseOver = true; Drop(); throw new Exception(Wait.Length > 0 ? Wait : Sites[Site] + " is refusing tests from this connection right now. Try again later, or pick another site."); }
            if (now > 4 && failed >= Lines && n == 0) { phaseOver = true; Drop(); throw new Exception(why); }
            speed = Rate(at, got, Math.Max(0.5, now - 1.5));
            if (Site == 0 && now > 3 && n > 900000000) break;   // stay inside Cloudflare's hourly allowance on very fast lines
        }
        phaseOver = true; total += Interlocked.Read(ref bytes); Drop(); foreach (Thread x in t) x.Join(1500); if (up && whole == 0 && failed > 0) { cut = true; ping = speed = double.NaN; return speed; }   // nothing got through, so there is nothing to report
        lock (pings) ping = Net.Middle(pings); return speed;
    }
    static double Rate(List<double> at, List<long> got, double span) { int e = at.Count - 1, i = e; while (i > 0 && at[e] - at[i] < span) i--; return at[e] > at[i] ? (got[e] - got[i]) * 8 / 1e6 / (at[e] - at[i]) : 0; }

    void Drop() { HttpWebRequest[] a; lock (open) { a = open.ToArray(); open.Clear(); } foreach (HttpWebRequest r in a) try { r.Abort(); } catch { } }
    void Failed(Exception e) { if (phaseOver) return; WebException w = e as WebException; HttpWebResponse h = w == null ? null : w.Response as HttpWebResponse; if (h != null && ((int)h.StatusCode == 429 || (int)h.StatusCode == 401 || (int)h.StatusCode == 403)) { int secs; if (Site == 0 && int.TryParse(h.Headers["Retry-After"], out secs) && secs < 86400) again = DateTime.Now.AddSeconds(secs + 30); Interlocked.Increment(ref refused); } Interlocked.Increment(ref failed); why = e.Message; Thread.Sleep(250); }

    void Get(string group)
    {
        byte[] b = new byte[262144];
        while (!phaseOver && !stop)
        {
            HttpWebRequest r = Ask(getPath, group); lock (open) open.Add(r);
            try { using (WebResponse w = r.GetResponse()) using (Stream s = w.GetResponseStream()) { int n; while (!phaseOver && (n = s.Read(b, 0, b.Length)) > 0) Interlocked.Add(ref bytes, n); if (phaseOver) r.Abort(); } } catch (Exception e) { Failed(e); }
            lock (open) open.Remove(r);
        }
    }
    void Send(string group)
    {
        byte[] b = new byte[131072]; new Random(group.GetHashCode()).NextBytes(b); const int size = 160 * 131072;
        while (!phaseOver && !stop)
        {
            HttpWebRequest r = Ask(putPath, group); r.Method = "POST"; r.ContentType = "application/octet-stream"; r.AllowWriteStreamBuffering = false; r.ContentLength = size; lock (open) open.Add(r);
            try { using (Stream s = r.GetRequestStream()) for (int i = 0; i < size && !phaseOver; i += b.Length) { s.Write(b, 0, b.Length); Interlocked.Add(ref bytes, b.Length); } using (r.GetResponse()) { } Interlocked.Increment(ref whole); } catch (Exception e) { Failed(e); }
            lock (open) open.Remove(r);
        }
    }
}

class NetView : Plots
{
    public NetModel M; public SpeedTest Test; public List<SpeedResult> Past = new List<SpeedResult>(); public string Note = ""; public int Site;
    public static readonly DC DownTint = DC.FromArgb(86, 196, 200), UpTint = DC.FromArgb(178, 144, 246);
    public NetView() { DelayMs = 1100; }
    public int Span { set { SpanMs = value; } }

    protected override void Draw(Size s)
    {
        double m = 12, w = s.Width - 2 * m, gap = 10, half = Math.Floor((w - gap) / 2), test = Math.Max(210, Math.Min(270, s.Height * 0.46)), top = s.Height - test - m; if (w < 300) return;
        using (DrawingContext d = Layer())
        {
            d.DrawRectangle(Back, null, new Rect(s)); bool on = M.Now != null;
            Write(d, on ? M.Now.Name : "Not connected to a network", m, 4, w, 15, Text, true);
            if (on) Write(d, M.Now.Kind + ", linked at " + Net.Link(M.Now.Link) + ".  Since you opened the app: " + Net.Bytes(M.Got) + " received, " + Net.Bytes(M.Sent) + " sent", m, 25, w, 12, Muted);
        }
        double gh = top - 50 - 22 - 10; if (gh > 40) { Traffic("Download", "down", M.Down, M.PeakDown, DownTint, new Rect(m, 72, half, gh)); Traffic("Upload", "up", M.Up, M.PeakUp, UpTint, new Rect(m + half + gap, 72, half, gh)); }
        SpeedPanel(new Rect(m, top, w, test));
    }

    void Traffic(string title, string id, double now, double peak, DC tint, Rect r)
    {
        List<Point> p = M.H.Points(id, Clock.Now - DelayMs - SpanMs, SpanMs / r.Width * 1.5); double hi = Net.Ceil(p.Count == 0 ? 1 : p.Max(x => x.Y) * 1.05); Frame(r, 2, true); Curve(r, p, 0, hi, tint, 1.7, 50);
        using (DrawingContext d = Layer()) { double u = Write(d, title, r.X, r.Y - 21, 90, 12.5, Muted); Write(d, "highest " + Net.Bits(peak), r.X + u + 12, r.Y - 21, 180, 12.5, Muted); Write(d, Net.Bits(now), r.X, r.Y - 21, r.Width, 12.5, Fill(tint, 255), true, true); Write(d, Net.Bits(hi), r.X + 5, r.Y + 2, 90, 10.5, Muted); }
    }

    static void Big(DrawingContext d, string title, string value, double x, double y, double w, Brush b) { Write(d, title, x, y, w, 12, Muted); Write(d, value, x, y + 16, w, 25, b, true); }

    void SpeedPanel(Rect r)
    {
        SpeedResult q = Test.Result ?? (Past.Count > 0 && Test.Error.Length == 0 ? Past[Past.Count - 1] : null); bool run = Test.Running; double x = r.X + 16, col = Math.Floor(r.Width * 0.5);
        using (DrawingContext d = Layer())
        {
            d.DrawRoundedRectangle(Panel, null, r, 6, 6);
            Write(d, "Speed Test", x, r.Y + 12, 120, 14, Text, true); string sub = run ? Test.Phase + "..." : Note.Length > 0 ? Note : Test.Error.Length > 0 ? Test.Error : q == null ? "Not run yet" : q.When.ToString("d MMM, h:mm tt") + ", " + q.Server + ", used " + Net.Bytes(q.MB * 1e6);
            Write(d, sub, x + 90, r.Y + 14, r.Width - 120, 12, run ? Fill(Skin.Accent, 255) : Test.Error.Length > 0 || Note.Length > 0 ? Fill(Skin.Warm, 255) : Muted);
            if (run)
            {
                double dn, up; lock (Test.DownLine) { dn = Test.DownLine.Count == 0 ? 0 : Test.DownLine[Test.DownLine.Count - 1].Y; up = Test.UpLine.Count == 0 ? 0 : Test.UpLine[Test.UpLine.Count - 1].Y; }
                Big(d, "Download", dn > 0 ? Net.Bits(dn) : "-", x, r.Y + 44, 180, Fill(DownTint, 255)); Big(d, "Upload", up > 0 ? Net.Bits(up) : "-", x + 190, r.Y + 44, 180, Fill(UpTint, 255));
            }
            else if (q != null && Test.Error.Length == 0)
            {
                Big(d, "Download", Net.Bits(q.Down), x, r.Y + 44, 180, Fill(DownTint, 255)); Big(d, "Upload", Net.Bits(q.Up), x + 190, r.Y + 44, 180, Fill(UpTint, 255));
                double y = r.Y + 100, c = 125; Small(d, "Ping", Net.Ms(q.Ping), x, y); Small(d, "Jitter", Net.Ms(q.Jitter), x + c * 0.75, y); Small(d, "Ping, Downloading", Net.Ms(q.DownPing), x + c * 1.5, y); Small(d, "Ping, Uploading", Net.Ms(q.UpPing), x + c * 2.6, y);
                string g = q.Grade; Write(d, "Under load: " + g, x, y + 46, 130, 13, g[0] == 'A' ? Fill(HealthView.Good, 255) : g == "B" ? Text : Fill(g == "C" ? Skin.Warm : Skin.Hot, 255), true);
                Write(d, g[0] == 'A' ? "Games stay smooth while someone downloads." : g == "B" ? "Ping rises a little while the line is busy." : g == "-" ? "Not enough pings came back to tell." : "Ping rises " + q.Added.ToString("0") + " ms while the line is busy. Look for SQM in the router.", x + 120, y + 47, col - 140, 12, Muted);
            }
            else if (Test.Error.Length == 0) { Write(d, Site > 1 ? "This one opens in your browser. Its results aren't saved here." : "Press Run Speed Test above. It takes about 20 seconds.", x, r.Y + 46, col, 13, Text); }
            Write(d, (Site == 0 ? "Runs through Cloudflare, which sees your IP address." : Site == 1 ? "Runs on the nearest public LibreSpeed server. Whoever hosts it sees your IP address." : "Opens the website in your browser.") + (Site == 0 ? " Uses up to about 2 GB of data." : Site == 1 ? " Uses about 2 GB of data per 1 Gbps of speed." : ""), x, r.Bottom - 26, r.Width - 32, 11.5, Muted);
        }
        Rect g2 = new Rect(r.X + col + 10, r.Y + 44, r.Width - col - 26, r.Height - 84); if (g2.Width < 160 || g2.Height < 50) return;
        Point[] a, b; lock (Test.DownLine) { a = Test.DownLine.ToArray(); b = Test.UpLine.ToArray(); }
        if (run || a.Length > 0) Lines(g2, a, b); else if (Past.Count > 0) History(g2);
    }
    static void Small(DrawingContext d, string t, string v, double x, double y) { Write(d, t, x, y, 135, 11.5, Muted); Write(d, v, x, y + 16, 135, 14, Text, true); }

    void Lines(Rect r, Point[] a, Point[] b)   // both halves of the test on one scale
    {
        double hi = Net.Ceil(a.Concat(b).Select(p => p.Y).DefaultIfEmpty(1).Max() * 1.05), secs = Math.Max(5, a.Concat(b).Select(p => p.X).DefaultIfEmpty(0).Max()); Frame(r, 2, false);
        using (DrawingContext d = Layer())
        {
            Trace(d, r, a, hi, secs, DownTint); Trace(d, r, b, hi, secs, UpTint); Write(d, Net.Bits(hi), r.X + 4, r.Y + 2, 90, 10.5, Muted);
            Write(d, "Upload", r.X, r.Y + 2, r.Width - 6, 11.5, Fill(UpTint, 255), true, true); Write(d, "Download", r.X, r.Y + 2, r.Width - 62, 11.5, Fill(DownTint, 255), true, true);
        }
    }
    static void Trace(DrawingContext d, Rect r, Point[] p, double hi, double secs, DC tint)
    {
        if (p.Length < 2) return; StreamGeometry g = new StreamGeometry(); Point[] q = p.Select(k => new Point(r.X + k.X / secs * r.Width, r.Bottom - Math.Min(1, k.Y / hi) * r.Height)).ToArray();
        using (StreamGeometryContext c = g.Open()) { c.BeginFigure(q[0], false, false); c.PolyLineTo(q.Skip(1).ToArray(), true, true); } g.Freeze(); d.DrawGeometry(null, new Pen(Fill(tint, 255), 2), g);
    }
    void History(Rect r)
    {
        using (DrawingContext d = Layer())
        {
            Write(d, "Earlier Tests", r.X, r.Y - 4, 200, 12, Muted); int n = (int)((r.Height - 16) / 22);
            foreach (var p in Past.AsEnumerable().Reverse().Take(n).Select((q, i) => new { q, y = r.Y + 16 + i * 22 }))
            { Write(d, p.q.When.ToString("d MMM, h:mm tt"), r.X, p.y, 130, 12.5, Muted); Write(d, Net.Bits(p.q.Down) + " down", r.X + 135, p.y, 125, 12.5, Text); Write(d, Net.Bits(p.q.Up) + " up", r.X + 262, p.y, 115, 12.5, Text); Write(d, Net.Ms(p.q.Ping), r.X + 380, p.y, r.Width - 380, 12.5, Text); }
        }
    }
}

class Check { public string Name, Value = "", Say = ""; public int Level = 3; }   // 0 good, 1 fair, 2 poor, 3 for information, 4 still checking

// Watches the router and the internet with small pings while the Home network page is open.
class Health
{
    public readonly Hist H = new Hist(); public List<Check> Checks = new List<Check>(); public string Title = "Checking your network...", Sub = ""; public int Level = 4;
    readonly List<double> near = new List<double>(), far = new List<double>(), dns = new List<double>(); int count; IPAddress gate, resolver; string nicId; long badBefore = -1, bad, dropped; DateTime looked, asked; NetworkInterface nic; bool v6; double signal = double.NaN; double nowNear = double.NaN, nowFar = double.NaN, at;

    public void Read()   // background thread, about once a second
    {
        if (nic == null || (DateTime.Now - looked).TotalSeconds > 5)
        {
            nic = Net.Primary(); looked = DateTime.Now; if (nic == null) return;
            if (nicId != nic.Id) { nicId = nic.Id; near.Clear(); far.Clear(); dns.Clear(); count = 0; badBefore = -1; }
            IPInterfaceProperties p = nic.GetIPProperties(); gate = p.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any)); resolver = p.DnsAddresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            v6 = p.UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal && !a.Address.IsIPv6SiteLocal && (a.Address.GetAddressBytes()[0] & 0xE0) == 0x20);
            signal = Net.Wireless(nic) ? Wifi.Signal(new Guid(nic.Id)) : double.NaN;
        }
        IPInterfaceStatistics s = nic.GetIPStatistics(); bad = s.IncomingPacketsWithErrors + s.OutgoingPacketsWithErrors; dropped = s.IncomingPacketsDiscarded + s.OutgoingPacketsDiscarded; if (badBefore < 0) badBefore = bad;
        nowNear = gate == null ? double.NaN : Ask(gate); nowFar = Ask(IPAddress.Parse("1.1.1.1")); at = Clock.Now; count++;
        lock (near) { near.Add(nowNear); far.Add(nowFar); if (near.Count > 120) { near.RemoveAt(0); far.RemoveAt(0); } }
        if (resolver != null && (DateTime.Now - asked).TotalSeconds > 4) { asked = DateTime.Now; double t = Lookup(resolver); dns.Add(t); if (dns.Count > 20) dns.RemoveAt(0); }
    }
    static double Ask(IPAddress a) { try { using (Ping p = new Ping()) { Stopwatch w = Stopwatch.StartNew(); PingReply r = p.Send(a, 900); double ms = w.Elapsed.TotalMilliseconds; return r.Status != IPStatus.Success ? double.NaN : r.RoundtripTime > 0 ? Math.Min(ms, r.RoundtripTime + 1) : Math.Min(ms, 1); } } catch (PingException) { return double.NaN; } }

    static double Lookup(IPAddress server)   // one small question to the DNS server in use
    {
        List<byte> q = new List<byte> { 0x4A, 0x11, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 }; foreach (string p in "www.microsoft.com".Split('.')) { q.Add((byte)p.Length); q.AddRange(Encoding.ASCII.GetBytes(p)); } q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
        try { using (UdpClient u = new UdpClient()) { u.Client.ReceiveTimeout = 1500; u.Connect(server, 53); Stopwatch w = Stopwatch.StartNew(); u.Send(q.ToArray(), q.Count); IPEndPoint from = null; u.Receive(ref from); return w.Elapsed.TotalMilliseconds; } } catch (SocketException) { return double.NaN; }
    }

    static string Loss(List<double> p) { int n = p.Count(double.IsNaN); return n == 0 ? "none lost" : (100.0 * n / p.Count).ToString("0.#") + "% lost"; }
    static Check Ping(string name, List<double> p, double good, double fair, string ok, string slow, string poor)
    {
        List<double> g = p.Where(x => !double.IsNaN(x)).ToList(); Check c = new Check { Name = name }; double lost = p.Count == 0 ? 0 : 100.0 * (p.Count - g.Count) / p.Count;
        if (p.Count < 5) { c.Level = 4; c.Say = "Checking..."; return c; } if (g.Count == 0) { c.Level = 2; c.Value = "No answer"; c.Say = poor; return c; }
        double mid = Net.Middle(g), j = Net.Jitter(g); c.Value = Net.Ms(mid) + ", varies " + Net.Ms(j) + ", " + Loss(p);
        c.Level = lost > 3 || mid > fair ? 2 : lost > 0.9 || mid > good || j > good ? 1 : 0; c.Say = lost > 0.9 ? "Some packets get lost, which shows up as lag spikes and choppy calls." : c.Level == 0 ? ok : slow; return c;
    }

    public void Apply(NetModel net, SpeedResult last)   // window thread
    {
        if (nic == null) { Title = "Not connected"; Sub = "Plug in a cable or join a Wi-Fi network."; Level = 2; Checks = new List<Check>(); return; }
        H.Begin((long)at); if (!double.IsNaN(nowNear)) H.Set("near", nowNear); if (!double.IsNaN(nowFar)) H.Set("far", nowFar); H.End();
        List<double> a, b; lock (near) { a = near.ToList(); b = far.ToList(); } List<Check> l = new List<Check>(); bool wifi = Net.Wireless(nic);
        Check r = Ping("Your Router", a, 5, 25, "Quick and steady.", wifi ? "Slow for a home router. Try moving closer or using 5 GHz." : "Slow for a cabled router. It may be busy.", "The router isn't answering.");
        if (r.Level == 2 && r.Value == "No answer" && b.Any(x => !double.IsNaN(x))) { r.Level = 3; r.Say = "This router ignores pings. That's fine, because the internet still works."; } l.Add(r);
        l.Add(Ping("Internet", b, 40, 100, "Quick and steady. Good for games and calls.", "Usable, but fast games may feel it.", "No answer from the internet. Restart the modem first, then the router."));
        List<double> dn = dns.ToList(), dg = dn.Where(x => !double.IsNaN(x)).ToList(); double dm = Net.Middle(dg);
        l.Add(new Check { Name = "Website Lookups (DNS)", Value = dg.Count == 0 ? "" : Net.Ms(dm), Level = resolver == null ? 3 : dn.Count == 0 ? 4 : dg.Count == 0 ? 2 : dm > 150 || dg.Count < dn.Count - 1 ? 2 : dm > 60 ? 1 : 0, Say = resolver == null ? "Couldn't be measured on this connection." : dn.Count == 0 ? "Checking..." : dg.Count == 0 ? "The DNS server isn't answering, so websites may not open." : dm > 60 ? "Slow lookups make pages start slowly. Another DNS server may help." : "Pages can start loading right away." });
        double link = nic.Speed; l.Add(new Check { Name = wifi ? "Wi-Fi Speed" : "Cable Link", Value = Net.Link(link) + (wifi && !double.IsNaN(signal) ? ", signal " + signal.ToString("0") + "%" : ""), Level = wifi ? (double.IsNaN(signal) ? link < 100e6 ? 1 : 0 : signal < 40 ? 2 : signal < 65 ? 1 : 0) : link < 100e6 ? 2 : link < 1e9 ? 1 : 0, Say = wifi ? !double.IsNaN(signal) && signal < 65 ? "Weak signal. Move closer or use a cable." : "Good connection to the router." : link < 1e9 ? "Below 1 Gbps. Often a damaged cable or an old port." : "A healthy speed for a home cable and port." });
        long fresh = bad - badBefore; l.Add(new Check { Name = "Damaged Packets", Value = bad.ToString("#,0") + (dropped > 0 ? ", " + dropped.ToString("#,0") + " dropped" : ""), Level = fresh > 0 ? 2 : bad > 0 ? 1 : 0, Say = fresh > 0 ? "New errors right now. Suspect the cable, port or network driver." : bad > 0 ? "Some since Windows started, but none right now." : "None since Windows started." });
        l.Add(new Check { Name = "Under Load", Value = last == null ? "Not tested" : last.Grade + ", adds " + Net.Ms(last.Added), Level = last == null || double.IsNaN(last.Added) ? 3 : last.Added < 30 ? 0 : last.Added < 60 ? 1 : 2, Say = last == null ? "Run a speed test on the Network Speed page to check this." : last.Added < 30 ? "Your ping holds up while the line is busy." : "Your ping rises while the line is busy. Look for SQM in the router." });
        l.Add(new Check { Name = "IPv6", Value = v6 ? "On" : "Off", Level = 3, Say = v6 ? "Your provider gives you IPv6 addresses." : "Not a problem. Everything still works over IPv4." }); Checks = l;
        int worst = l.Where(c => c.Level < 3).Select(c => c.Level).DefaultIfEmpty(0).Max(); bool wait = l.Any(c => c.Level == 4); Level = wait ? 4 : worst; string[] names = l.Where(c => c.Level == 1 || c.Level == 2).Select(c => c.Name).ToArray();
        Title = wait ? "Checking your network..." : worst == 0 ? "Your network looks healthy" : worst == 1 ? "Mostly fine, with something to look at" : "Your network has a problem"; Sub = names.Length == 0 ? "Checked " + Math.Min(count, 120) + " times. Keep this page open while you play or call to catch short dropouts." : "Look at: " + string.Join(", ", names);
    }
}

static class Wifi
{
    [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int ver, IntPtr r, out int got, out IntPtr h);
    [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr h, IntPtr r);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);
    [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr h, ref Guid nic, int op, IntPtr r, out int size, out IntPtr data, IntPtr type);
    public static double Signal(Guid nic)   // percent, or NaN when Windows won't say
    {
        IntPtr h = IntPtr.Zero, d; int v, n;
        try { if (WlanOpenHandle(2, IntPtr.Zero, out v, out h) != 0) return double.NaN; if (WlanQueryInterface(h, ref nic, 7, IntPtr.Zero, out n, out d, IntPtr.Zero) != 0) return double.NaN; double q = n >= 580 ? Marshal.ReadInt32(d, 576) : double.NaN; WlanFreeMemory(d); return q; }
        catch (DllNotFoundException) { return double.NaN; } finally { if (h != IntPtr.Zero) WlanCloseHandle(h, IntPtr.Zero); }
    }
}

class HealthView : Plots
{
    public Health D; public static readonly DC Good = DC.FromArgb(126, 214, 140); static readonly string[] Words = { "Good", "Fair", "Poor", "Info", "Checking" };
    public HealthView() { DelayMs = 2300; }
    static DC Tint(int l) { return l == 0 ? Good : l == 1 ? Skin.Warm : l == 2 ? Skin.Hot : Skin.Muted; }

    protected override void Draw(Size s)
    {
        double m = 12, w = s.Width - 2 * m, gap = 10, half = Math.Floor((w - gap) / 2), gh = Math.Max(60, Math.Min(150, s.Height * 0.24)); if (w < 300) return;
        using (DrawingContext d = Layer())
        {
            d.DrawRectangle(Back, null, new Rect(s)); d.DrawEllipse(Fill(Tint(D.Level), 255), null, new Point(m + 10, 21), 8, 8); d.DrawEllipse(null, new Pen(Fill(Tint(D.Level), 90), 3), new Point(m + 10, 21), 12, 12);
            Write(d, D.Title, m + 32, 6, w - 32, 20, Text, true); Write(d, D.Sub, m + 32, 33, w - 32, 12.5, Muted);
        }
        Pings("Ping to Your Router", "near", NetView.DownTint, new Rect(m, 84, half, gh)); Pings("Ping to the Internet", "far", NetView.UpTint, new Rect(m + half + gap, 84, half, gh)); if (D.Checks.Count == 0) return;
        double y = 84 + gh + 14, h = Math.Floor(Math.Min(52, (s.Height - y - 8) / D.Checks.Count)); if (h < 20) return;
        using (DrawingContext d = Layer()) foreach (Check c in D.Checks)
        {
            Brush t = Fill(Tint(c.Level), 255); double mid = y + (h - 5) / 2; d.DrawRoundedRectangle(Panel, null, new Rect(m, y, w, h - 5), 5, 5); d.DrawRoundedRectangle(t, null, new Rect(m, y, 4, h - 5), 2, 2);
            Write(d, c.Name, m + 18, mid - 9, 170, 13.5, Text, true); Write(d, c.Value, m + 190, mid - 9, 270, 13, Text); Write(d, c.Say, m + 466, mid - 9, w - 466 - 80, 12.5, Muted); Write(d, Words[c.Level], m + w - 82, mid - 9, 70, 13, t, true, true); y += h;
        }
    }
    void Pings(string title, string id, DC tint, Rect r)
    {
        List<Point> p = D.H.Points(id, Clock.Now - DelayMs - SpanMs, 0); double hi = Net.Ceil(Math.Max(p.Count == 0 ? 1 : p.Max(x => x.Y) * 1.25, id == "near" ? 4 : 20)); Frame(r, 2, true); Curve(r, p, 0, hi, tint, 1.8, 45);
        using (DrawingContext d = Layer()) { Write(d, title, r.X, r.Y - 21, 200, 12.5, Muted); Write(d, p.Count == 0 ? "-" : Net.Ms(p[p.Count - 1].Y), r.X, r.Y - 21, r.Width, 12.5, Fill(tint, 255), true, true); Write(d, Net.Ms(hi), r.X + 5, r.Y + 2, 90, 10.5, Muted); }
    }
}
