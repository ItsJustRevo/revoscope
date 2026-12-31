// RevoScope - phone link: lets paired phones on the home network read the sensors. A program of its own with few rights,
// so the sensor service never faces the network. Off until it's turned on in RevoScope.
//
// Phones: TLS on TCP 48612, one JSON line each way. The phone checks the certificate against the fingerprint in the QR code.
//   {"op":"pair","code":"..","name":".."}  {"op":"hello","id":"..","key":".."}  {"op":"read","since":0}
//   {"op":"test","do":"state|start|stop","test":"checkup|score|stability|speed|winsat|capture","secs":60}   answered by the RevoScope window over the pipe RevoScopeTests
//   {"op":"alerts","cpu":90,"gpu":85,"battery":20,"tests":true,"run":""}   answered when something happens, or after 50 seconds. 0 turns a limit off. run is the test the phone last heard of, so a PC that went down in between is noticed
//   {"op":"page","name":"procs|cores|specs|boots|apps|svcs|drivers|conns|health|crashes|reports|undo|tweaks|clean|power"}   answered by the RevoScope window
//   {"op":"sound","do":"state|device|calls|volume|mute|program-volume|program-mute","side":"out|in","id":"..","value":58}   answered by the RevoScope window with the sound as it is now.
//      Everything but state needs changes to be allowed for this phone. No signature, because all it can do is change the sound, and a volume has to follow the finger
//   {"op":"display","do":"state|brightness|contrast|hdr|hz|keep|back","id":"..","value":60}  {"op":"mouse","do":"state|dpi|rate|steps","id":"800,1600","value":1600}   the same rules as sound. A new hz goes back after 15 seconds without keep
//   {"op":"history","id":"/amdcpu/0/temperature/2","mins":60}   from the last 6 hours, kept here while phone access is on
//   {"op":"nonce"}  {"op":"enroll","key":".."}  {"op":"change","do":"end|boot-on|boot-off|undo|tweak-on|tweak-off|plan|clean|power","id":"..","sig":".."}
//      Changes need all of this: allowed for this phone in RevoScope, and a signature over the nonce, the change and its target, by a key that the
//      phone only unlocks with a fingerprint. The phone hands over that key's public half once, right after it was allowed. Turning changes off forgets it.
//   {"op":"unlock"}   answers off, setup (RevoScope waits for this phone's lock key), waiting (key is here, password isn't) or on, whether the lock screen is up, and the wrapped key
//   {"op":"unlock-key","key":"..","sig":".."}  signed like a change. Only taken while Set Up is open for this phone in RevoScope
//   {"op":"unlock-go","k":".."}   the unwrapped key. The password is opened, checked, handed to Windows, and locked again with a new key
//   hello, read and alerts can carry the phone's own battery: "level":71,"plugged":true. RevoScope shows it at the top of its window
// Finding the PC again: UDP 48612, "RevoScope? <first 16 of the fingerprint>" is answered with "RevoScope! <port>".
// The RevoScope window: pipe RevoScopeLink, one line each way: status, on, off, pair, cancel, remove <id>, allow <id>, deny <id>, forget, unlock-setup <id>, unlock-set <id> <locked sign-in>, unlock-off <id>
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

[assembly: AssemblyVersion("1.47.2.0")]
[assembly: AssemblyTitle("RevoScope phone link")]
[assembly: AssemblyProduct("RevoScope")]

class Phone { public string Id { get; set; } public string Name { get; set; } public string Hash { get; set; } public long Added { get; set; } public long Seen { get; set; } public bool Changes { get; set; } public string Signer { get; set; } public string Lock { get; set; } public string Unlock { get; set; } }
class LinkState { public bool On { get; set; } public List<Phone> Phones { get; set; } public LinkState() { Phones = new List<Phone>(); } }

static class Safe
{
    public static byte[] Random(int n) { byte[] b = new byte[n]; using (RNGCryptoServiceProvider r = new RNGCryptoServiceProvider()) r.GetBytes(b); return b; }
    public static string Text(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    public static string Hash(string s) { return Text(Hash(Encoding.UTF8.GetBytes(s))); }
    public static byte[] Hash(byte[] b) { using (SHA256 h = SHA256.Create()) return h.ComputeHash(b); }
    public static bool Same(string a, string b)   // takes equally long wherever they differ
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i]; return d == 0;
    }
    public static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }
}

// checks what a phone signed: ECDSA on the P-256 curve, the way Android writes keys and signatures
static class Signer
{
    static readonly byte[] Head = { 0x30, 0x59, 0x30, 0x13, 0x06, 0x07, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x02, 0x01, 0x06, 0x08, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x03, 0x01, 0x07, 0x03, 0x42, 0x00, 0x04 };
    public static byte[] Read(string key) { try { byte[] b = Convert.FromBase64String(key ?? ""); return b.Length == 91 && b.Take(27).SequenceEqual(Head) ? b.Skip(27).ToArray() : null; } catch (FormatException) { return null; } }
    static bool Part(byte[] d, ref int at, byte[] to, int start)   // one number of a DER signature, as 32 bytes
    {
        if (at + 2 > d.Length || d[at] != 2) return false; int n = d[at + 1]; at += 2; if (n < 1 || n > 33 || at + n > d.Length) return false; int skip = n == 33 ? 1 : 0; if (skip == 1 && d[at] != 0) return false; Array.Copy(d, at + skip, to, start + 32 - (n - skip), n - skip); at += n; return true;
    }
    public static bool Good(string key, string what, string sig)
    {
        byte[] q = Read(key), d; try { d = Convert.FromBase64String(sig ?? ""); } catch (FormatException) { return false; } if (q == null || d.Length < 8 || d.Length > 72 || d[0] != 0x30 || d[1] != d.Length - 2) return false;
        byte[] rs = new byte[64]; int at = 2; if (!Part(d, ref at, rs, 0) || !Part(d, ref at, rs, 32) || at != d.Length) return false;
        try { using (ECDsa e = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = q.Take(32).ToArray(), Y = q.Skip(32).ToArray() } })) return e.VerifyData(Encoding.UTF8.GetBytes(what), rs, HashAlgorithmName.SHA256); } catch (CryptographicException) { return false; }
    }
}

class Store
{
    readonly string file, pfx; readonly object gate = new object(); LinkState s = new LinkState();
    public X509Certificate2 Cert; public string Finger;

    public Store(string dir)
    {
        Directory.CreateDirectory(dir); file = Path.Combine(dir, "link.json"); pfx = Path.Combine(dir, "link.key");
        try { if (File.Exists(file)) s = new JavaScriptSerializer().Deserialize<LinkState>(File.ReadAllText(file)) ?? new LinkState(); } catch (Exception) { s = new LinkState(); }
        if (s.Phones == null) s.Phones = new List<Phone>();
        LoadCert();
    }
    void LoadCert()
    {
        byte[] b = null; try { if (File.Exists(pfx)) b = ProtectedData.Unprotect(File.ReadAllBytes(pfx), null, DataProtectionScope.CurrentUser); } catch (CryptographicException) { }
        if (b == null)
        {
            using (RSA k = new RSACng(2048))
            {
                CertificateRequest q = new CertificateRequest("CN=RevoScope phone link", k, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using (X509Certificate2 c = q.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddYears(20))) b = c.Export(X509ContentType.Pfx, "");
            }
            File.WriteAllBytes(pfx, ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser));
            if (s.Phones.Count > 0) { s.Phones.Clear(); Save(); }   // they trust the old certificate only
        }
        Cert = new X509Certificate2(b, "", X509KeyStorageFlags.UserKeySet); Finger = Safe.Text(Safe.Hash(Cert.RawData));
    }
    void Save()
    {
        string t = file + ".new"; File.WriteAllText(t, new JavaScriptSerializer().Serialize(s));
        if (File.Exists(file)) File.Replace(t, file, null); else File.Move(t, file);
    }
    public bool On { get { lock (gate) return s.On; } set { lock (gate) { s.On = value; Save(); } } }
    public string Add(string name, out string id)   // only a hash of the key stays here
    {
        string key = Safe.Text(Safe.Random(32)); id = Safe.Text(Safe.Random(9));
        lock (gate) { s.Phones.Add(new Phone { Id = id, Name = name, Hash = Safe.Hash(key), Added = Safe.Now(), Seen = Safe.Now() }); Save(); }
        return key;
    }
    public bool Check(string id, string key)
    {
        string h = Safe.Hash(key ?? ""); lock (gate) { Phone p = s.Phones.FirstOrDefault(x => x.Id == id); if (p == null || !Safe.Same(p.Hash, h)) return false; p.Seen = Safe.Now(); Save(); return true; }
    }
    public bool Any { get { lock (gate) return s.Phones.Count > 0; } }
    public bool Has(string id) { lock (gate) return s.Phones.Any(p => p.Id == id); }
    public void Touch(string id) { lock (gate) { Phone p = s.Phones.FirstOrDefault(x => x.Id == id); if (p != null) p.Seen = Safe.Now(); } }
    public void Allow(string id, bool on) { lock (gate) { Phone p = s.Phones.FirstOrDefault(x => x.Id == id); if (p == null || p.Changes == on) return; p.Changes = on; p.Signer = p.Lock = p.Unlock = null; Save(); } }
    public Phone Get(string id) { return Phones().FirstOrDefault(p => p.Id == id); }
    public bool Enroll(string id, string key) { if (Signer.Read(key) == null) return false; lock (gate) { Phone p = s.Phones.FirstOrDefault(x => x.Id == id); if (p == null || !p.Changes || !string.IsNullOrEmpty(p.Signer)) return false; p.Signer = key; Save(); return true; } }
    public bool SetLock(string id, string key) { lock (gate) { Phone p = s.Phones.FirstOrDefault(x => x.Id == id); if (p == null || key != null && (!p.Changes || !Vault.Fits(key))) return false; p.Lock = key; p.Unlock = null; Save(); return true; } }
    public bool SetUnlock(string id, string was, string now) { lock (gate) { Phone p = s.Phones.FirstOrDefault(x => x.Id == id); if (p == null || !p.Changes || p.Lock == null || p.Unlock != was || now != null && !Vault.Whole(now)) return false; p.Unlock = now; Save(); return true; } }
    public bool Remove(string id) { lock (gate) { bool any = s.Phones.RemoveAll(p => p.Id == id) > 0; if (any) Save(); return any; } }
    public List<Phone> Phones() { lock (gate) return s.Phones.Select(p => new Phone { Id = p.Id, Name = p.Name, Added = p.Added, Seen = p.Seen, Changes = p.Changes, Signer = p.Signer, Lock = p.Lock, Unlock = p.Unlock }).ToList(); }
    public void Forget() { lock (gate) { s = new LinkState(); foreach (string f in new[] { file, pfx }) try { File.Delete(f); } catch (IOException) { } Cert.Dispose(); LoadCert(); } }
}

// the latest readings, fetched from the sensor service at most three times a second however many phones ask.
// While the phone app is on screen it asks for two readings a second. The service takes the faster of that and the window's rate, so a phone can't slow the Dashboard down. Alerts and the history don't ask.
class Readings
{
    readonly object gate = new object(); string line; long updated; int at;
    public string Get(long since, bool screen = false)
    {
        lock (gate)
        {
            if (line == null || unchecked(Environment.TickCount - at) >= 300)
            {
                line = null;
                using (NamedPipeClientStream p = new NamedPipeClientStream(".", "PCSensorHub", PipeDirection.InOut, PipeOptions.Asynchronous))
                using (MemoryStream m = new MemoryStream())
                {
                    p.Connect(1500); byte[] b = new byte[65536]; bool whole = false;
                    while (!whole)
                    {
                        IAsyncResult r = p.BeginRead(b, 0, b.Length, null, null); if (!r.AsyncWaitHandle.WaitOne(3000)) throw new IOException("The sensor service didn't answer.");
                        int n = p.EndRead(r); if (n <= 0) break; m.Write(b, 0, n); whole = b[n - 1] == 10; if (m.Length > 8 << 20) throw new IOException("Too much data.");
                    }
                    if (!whole) throw new IOException("The answer was cut off."); if (screen) try { p.Write(Encoding.ASCII.GetBytes("phone"), 0, 5); } catch (IOException) { }
                    line = Encoding.UTF8.GetString(m.ToArray()).TrimEnd('\r', '\n'); at = Environment.TickCount;
                    Match u = Regex.Match(line.Substring(0, Math.Min(600, line.Length)), "\"updated_ms\":(\\d+)"); updated = u.Success ? long.Parse(u.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                }
            }
            Match game = updated != 0 && updated == since ? Regex.Match(line, "\"frames\":(\\{\"pid\":.*?),\"graph\":") : null;   // between two readings only the frames are new
            return updated != 0 && updated == since ? "{\"ok\":true,\"same\":true" + (game.Success ? ",\"frames\":" + game.Groups[1].Value + "}" : "") + "}" : "{\"ok\":true,\"data\":" + line + "}";
        }
    }
}

// the last 6 hours of every reading, one value every 10 seconds. Only in memory, about 3 MB
class Past
{
    public const int Step = 10, Cap = 2160; readonly Dictionary<string, float[]> tracks = new Dictionary<string, float[]>(); long last;
    static float[] Empty() { float[] a = new float[Cap]; for (int i = 0; i < Cap; i++) a[i] = float.NaN; return a; }
    public static long Slot() { return Safe.Now() / (Step * 1000); }
    public void Add(long slot, IEnumerable<KeyValuePair<string, double>> now)
    {
        lock (tracks)
        {
            if (slot <= last) return; if (last > 0) for (long s = Math.Max(last + 1, slot - Cap + 1); s <= slot; s++) foreach (float[] a in tracks.Values) a[s % Cap] = float.NaN; last = slot;   // a gap, such as sleep, stays a gap
            foreach (KeyValuePair<string, double> v in now) { float[] a; if (!tracks.TryGetValue(v.Key, out a)) { if (tracks.Count >= 1500) continue; tracks[v.Key] = a = Empty(); } a[slot % Cap] = (float)v.Value; }
        }
    }
    public void Clear() { lock (tracks) { tracks.Clear(); last = 0; } }
    public string Get(string id, int mins)
    {
        int n = Math.Min(Cap, mins * 60 / Step), one = Math.Max(1, n / 180); double low = double.NaN, high = double.NaN, sum = 0; int count = 0; List<object> p = new List<object>();
        lock (tracks)
        {
            float[] a; if (id != null && tracks.TryGetValue(id, out a)) for (long s = Slot() - n + 1, end = Slot(); s <= end; s += one)
            {
                double part = 0; int k = 0; for (long i = s; i < s + one && i <= end; i++) { float v = i > last || i <= last - Cap || i < 0 ? float.NaN : a[i % Cap]; if (float.IsNaN(v)) continue; part += v; k++; sum += v; count++; if (!(v >= low)) low = v; if (!(v <= high)) high = v; }
                p.Add(k == 0 ? null : (object)Math.Round(part / k, 2));
            }
        }
        return new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "ok", true }, { "id", id }, { "mins", mins }, { "points", p }, { "low", count == 0 ? null : (object)Math.Round(low, 2) }, { "high", count == 0 ? null : (object)Math.Round(high, 2) }, { "avg", count == 0 ? null : (object)Math.Round(sum / count, 2) } });
    }
}

class Link
{
    static readonly string[] Kinds = { "end", "boot-on", "boot-off", "undo", "tweak-on", "tweak-off", "plan", "clean", "power" };
    static readonly string[] Starts = { "checkup", "score", "speed", "winsat", "capture" };
    static readonly string[] Displays = { "state", "brightness", "contrast", "hdr", "hz", "keep", "back" }, Mice = { "state", "dpi", "rate", "steps" }, Keyboards = { "state", "rate", "fn", "light" };
    static readonly string[] Sounds = { "state", "device", "calls", "volume", "mute", "program-volume", "program-mute", "headset-sidetone", "headset-inactive", "headset-eq", "headset-noise", "mic-led", "mic-gain", "mic-mute", "mic-hpf" };
    static readonly string[] Pages = { "procs", "cores", "specs", "storage", "boots", "apps", "svcs", "drivers", "conns", "health", "crashes", "reports", "undo", "tweaks", "clean", "power" };
    public const int Port = 48612; const int MaxClients = 8, PairSecs = 180, MaxWrong = 5;
    readonly Store store; readonly Readings readings = new Readings(); readonly Past past = new Past(); readonly string pipe; readonly int port; readonly IPAddress bind;
    readonly object gate = new object(); readonly Dictionary<TcpClient, string> clients = new Dictionary<TcpClient, string>(); readonly Dictionary<string, KeyValuePair<int, bool>> cells = new Dictionary<string, KeyValuePair<int, bool>>();   // cells: the battery of each phone, and whether it charges. Only kept in memory
    TcpListener tcp; UdpClient udp; string trouble = "", code; DateTime codeEnds; int wrong; volatile bool stopping; NamedPipeServerStream waiting; readonly LockScreen screen; string setup; DateTime setupEnds, triesEnd; int tries; readonly object unlocking = new object();

    public Link(string dir, string pipeName, int p, IPAddress on) { store = new Store(dir); pipe = pipeName; port = p; bind = on; screen = new LockScreen(pipeName == "RevoScopeLink" ? "RevoScopeUnlock" : "RevoScopeUnlockTest"); }

    public void Start() { if (store.On) Open(); screen.Start(); new Thread(Accept) { IsBackground = true, Name = "window" }.Start(); new Thread(Remember) { IsBackground = true, Name = "history", Priority = ThreadPriority.BelowNormal }.Start(); }
    public void Stop() { stopping = true; screen.Stop(); NamedPipeServerStream w = waiting; if (w != null) try { w.Dispose(); } catch (Exception) { } Close(); }

    void Open()
    {
        lock (gate)
        {
            if (tcp != null) return; trouble = "";
            try
            {
                TcpListener t = new TcpListener(bind, port); t.ExclusiveAddressUse = true; t.Start(8); tcp = t;
                new Thread(delegate() { Listen(t); }) { IsBackground = true, Name = "phones" }.Start();
                UdpClient u = new UdpClient(new IPEndPoint(bind, port)); udp = u;
                new Thread(delegate() { Answer(u); }) { IsBackground = true, Name = "finder" }.Start();
            }
            catch (SocketException e) { trouble = e.SocketErrorCode == SocketError.AddressAlreadyInUse || e.SocketErrorCode == SocketError.AccessDenied ? "Another program is using port " + port + "." : e.Message; Shut(); }
        }
    }
    void Shut() { if (tcp != null) try { tcp.Stop(); } catch (SocketException) { } tcp = null; if (udp != null) udp.Close(); udp = null; }
    void Close() { lock (gate) { Shut(); code = null; foreach (TcpClient c in clients.Keys.ToList()) c.Close(); } }

    // ---- the network
    static IEnumerable<KeyValuePair<NetworkInterface, UnicastIPAddressInformation>> Here()
    {
        foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel || n.NetworkInterfaceType == NetworkInterfaceType.Ppp || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (UnicastIPAddressInformation a in n.GetIPProperties().UnicastAddresses) if (a.Address.AddressFamily == AddressFamily.InterNetwork) yield return new KeyValuePair<NetworkInterface, UnicastIPAddressInformation>(n, a);
        }
    }
    public static bool InNet(IPAddress a, IPAddress b, IPAddress mask)
    {
        byte[] x = a.GetAddressBytes(), y = b.GetAddressBytes(), m = mask.GetAddressBytes(); if (x.Length != 4 || y.Length != 4 || m.All(z => z == 0)) return false;
        for (int i = 0; i < 4; i++) if ((x[i] & m[i]) != (y[i] & m[i])) return false; return true;
    }
    public static bool Private(IPAddress a) { byte[] b = a.GetAddressBytes(); return b.Length == 4 && (b[0] == 10 || b[0] == 127 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] < 32 || b[0] == 169 && b[1] == 254); }
    static bool Near(IPAddress a)   // on the same home network as this PC
    {
        if (IPAddress.IsLoopback(a)) return true; if (!Private(a)) return false;
        try { return Here().Any(h => InNet(a, h.Value.Address, h.Value.IPv4Mask)); } catch (NetworkInformationException) { return false; }
    }
    string Address()
    {
        if (IPAddress.IsLoopback(bind)) return bind.ToString();
        try
        {
            return Here().Where(h => Private(h.Value.Address)).OrderBy(h => h.Key.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) ? 0 : 1)
                .ThenBy(h => h.Key.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1).Select(h => h.Value.Address.ToString()).FirstOrDefault() ?? "";
        }
        catch (NetworkInformationException) { return ""; }
    }

    void Listen(TcpListener t)
    {
        while (true)
        {
            TcpClient c; try { c = t.AcceptTcpClient(); } catch (Exception) { if (stopping || tcp != t) return; Thread.Sleep(200); continue; }
            bool ok = false; try { ok = Near(((IPEndPoint)c.Client.RemoteEndPoint).Address); } catch (Exception) { }
            lock (gate) { if (ok && tcp == t && clients.Count < MaxClients) clients[c] = null; else ok = false; }
            if (!ok) { c.Close(); continue; }
            new Thread(delegate() { try { Serve(c); } catch (Exception) { } finally { lock (gate) { string who; if (clients.TryGetValue(c, out who)) { clients.Remove(c); if (who != null && !clients.Values.Contains(who)) cells.Remove(who); } } c.Close(); } }) { IsBackground = true, Name = "phone" }.Start();
        }
    }
    void Answer(UdpClient u)
    {
        while (true)
        {
            try { IPEndPoint from = new IPEndPoint(IPAddress.Any, 0); byte[] b = u.Receive(ref from); if (b.Length > 64 || Encoding.ASCII.GetString(b) != "RevoScope? " + store.Finger.Substring(0, 16) || !Near(from.Address)) continue; b = Encoding.ASCII.GetBytes("RevoScope! " + port); u.Send(b, b.Length, from); }
            catch (Exception) { if (stopping || udp != u) return; Thread.Sleep(50); }
        }
    }

    static string ReadLine(Stream s, byte[] one)
    {
        StringBuilder b = new StringBuilder(); while (true) { if (s.Read(one, 0, 1) <= 0) return null; if (one[0] == 10) return Encoding.UTF8.GetString(b.ToString().Select(c => (byte)c).ToArray()); if (b.Length >= 4096) return null; b.Append((char)one[0]); }
    }
    static void WriteLine(Stream s, string t) { byte[] b = Encoding.UTF8.GetBytes(t + "\n"); s.Write(b, 0, b.Length); s.Flush(); }
    static string Str(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) ? v as string : null; }

    void Cell(string id, Dictionary<string, object> q)
    {
        object v, p; if (!q.TryGetValue("level", out v) || !(v is int) || (int)v < 0 || (int)v > 100) return; lock (gate) cells[id] = new KeyValuePair<int, bool>((int)v, q.TryGetValue("plugged", out p) && p is bool && (bool)p);
    }
    void Serve(TcpClient c)
    {
        c.NoDelay = true; c.SendTimeout = 10000; c.ReceiveTimeout = 10000; string id = null; Heat cpu = new Heat(), gpu = new Heat(); string nonce = null; DateTime nonceEnds = DateTime.MinValue; byte[] one = new byte[1]; JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 8192, RecursionLimit = 4 };
        using (Timer late = new Timer(delegate { c.Close(); }, null, 15000, Timeout.Infinite))   // a stranger gets 15 seconds
        using (SslStream s = new SslStream(c.GetStream(), false))
        {
            s.AuthenticateAsServer(store.Cert, false, SslProtocols.Tls12, false);
            while (!stopping)
            {
                string line = ReadLine(s, one); if (line == null) return;
                Dictionary<string, object> q = null; try { q = js.DeserializeObject(line) as Dictionary<string, object>; } catch (Exception) { } if (q == null) return;
                string op = Str(q, "op");
                if (id == null)
                {
                    string key = null;
                    if (op == "pair") { key = Pair(Str(q, "code"), Str(q, "name"), out id); if (key == null) { WriteLine(s, "{\"ok\":false,\"error\":\"code\"}"); return; } }
                    else if (op == "hello") { string who = Str(q, "id"); if (!store.Check(who, Str(q, "key"))) { WriteLine(s, "{\"ok\":false,\"error\":\"unknown\"}"); return; } id = who; }
                    else return;
                    lock (gate) { if (!clients.ContainsKey(c)) return; clients[c] = id; } Cell(id, q); late.Change(Timeout.Infinite, Timeout.Infinite); c.ReceiveTimeout = 60000;
                    Dictionary<string, object> a = new Dictionary<string, object> { { "ok", true }, { "pc", Environment.MachineName }, { "version", Assembly.GetExecutingAssembly().GetName().Version.ToString(3) } }; if (key != null) { a["id"] = id; a["key"] = key; }
                    WriteLine(s, js.Serialize(a)); continue;
                }
                if (!store.Has(id)) return;   // removed in RevoScope a moment ago
                store.Touch(id); if (op == "read" || op == "alerts") Cell(id, q);
                if (op == "read") { object v; long since = 0; if (q.TryGetValue("since", out v) && (v is int || v is long)) since = Convert.ToInt64(v); string r; try { r = readings.Get(since, true); } catch (Exception) { r = "{\"ok\":false,\"error\":\"sensors\"}"; } WriteLine(s, r); }
                else if (op == "nonce") { Phone me = store.Get(id); nonce = me != null && me.Changes ? Safe.Text(Safe.Random(24)) : ""; nonceEnds = DateTime.UtcNow.AddSeconds(90); WriteLine(s, js.Serialize(new Dictionary<string, object> { { "ok", true }, { "changes", me != null && me.Changes }, { "key", me != null && !string.IsNullOrEmpty(me.Signer) }, { "nonce", nonce } })); }
                else if (op == "enroll") WriteLine(s, store.Enroll(id, Str(q, "key")) ? "{\"ok\":true}" : "{\"ok\":false,\"error\":\"enroll\"}");
                else if (op == "change")
                {
                    Phone me = store.Get(id); string what = Str(q, "do"), on = Str(q, "id") ?? "", given = nonce; nonce = null;   // every number works once
                    if (me == null || !me.Changes) WriteLine(s, "{\"ok\":false,\"error\":\"off\"}");
                    else if (!Kinds.Contains(what) || on == "" || on.Length > 600 || string.IsNullOrEmpty(given) || DateTime.UtcNow > nonceEnds || !Signer.Good(me.Signer, "RevoScope change\n" + given + "\n" + what + "\n" + on, Str(q, "sig"))) WriteLine(s, "{\"ok\":false,\"error\":\"signature\"}");
                    else WriteLine(s, Window("change " + what + " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(on)), 1500));
                }
                else if (op == "unlock") WriteLine(s, UnlockState(id));
                else if (op == "unlock-key")
                {
                    Phone me = store.Get(id); string k = Str(q, "key") ?? "", given = nonce; nonce = null; bool open; lock (gate) open = setup == id && DateTime.UtcNow < setupEnds;
                    if (me == null || !me.Changes || !open) WriteLine(s, "{\"ok\":false,\"error\":\"off\"}");
                    else if (string.IsNullOrEmpty(given) || DateTime.UtcNow > nonceEnds || !Signer.Good(me.Signer, "RevoScope change\n" + given + "\nunlock-key\n" + k, Str(q, "sig"))) WriteLine(s, "{\"ok\":false,\"error\":\"signature\"}");
                    else { bool ok = store.SetLock(id, k); if (ok) lock (gate) setup = null; WriteLine(s, ok ? "{\"ok\":true}" : "{\"ok\":false,\"error\":\"key\"}"); }
                }
                else if (op == "unlock-go") { string r = UnlockGo(id, Str(q, "k")); WriteLine(s, r == null ? "{\"ok\":true}" : "{\"ok\":false,\"error\":\"" + r + "\"}"); }
                else if (op == "page") { string n = Str(q, "name"); WriteLine(s, Pages.Contains(n) ? Window("page " + n, 1500) : "{\"ok\":false,\"error\":\"page\"}"); }
                else if (op == "sound")
                {
                    Phone me = store.Get(id); bool may = me != null && me.Changes; string what = Str(q, "do"), side = Str(q, "side") ?? "", on = Str(q, "id") ?? ""; object v; int n = q.TryGetValue("value", out v) && v is int ? (int)v : -1;
                    if (!Sounds.Contains(what) || on.Length > 400 || side != "" && side != "out" && side != "in" || n < -1 || n > (what == "headset-inactive" ? 360 : 100)) WriteLine(s, "{\"ok\":false,\"error\":\"sound\"}"); else if (what != "state" && !may) WriteLine(s, "{\"ok\":false,\"error\":\"off\"}");
                    else { string r = Window("sound " + what + " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(side + "\n" + n + "\n" + on)), what.StartsWith("headset-") || what.StartsWith("mic-") ? 3500 : 1500); WriteLine(s, r.StartsWith("{\"ok\":true") ? "{\"ok\":true,\"changes\":" + (may ? "true" : "false") + r.Substring(10) : r); }
                }
                else if (op == "display" || op == "mouse" || op == "keyboard")
                {
                    Phone me = store.Get(id); bool may = me != null && me.Changes; string what = Str(q, "do"), on = Str(q, "id") ?? ""; object v; int n = q.TryGetValue("value", out v) && v is int ? (int)v : -1;
                    string[] okOps = op == "display" ? Displays : op == "mouse" ? Mice : Keyboards;
                    int maxN = op == "display" || op == "keyboard" ? 2000 : 50000;
                    if (!okOps.Contains(what) || on.Length > 400 || n < -1 || n > maxN) WriteLine(s, "{\"ok\":false,\"error\":\"" + op + "\"}"); else if (what != "state" && !may) WriteLine(s, "{\"ok\":false,\"error\":\"off\"}");
                    else { string r = Window(op + " " + what + " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(n + "\n" + on)), op == "keyboard" ? 2000 : 1500); WriteLine(s, r.StartsWith("{\"ok\":true") ? "{\"ok\":true,\"changes\":" + (may ? "true" : "false") + r.Substring(10) : r); }
                }
                else if (op == "history") { object m; int mins = q.TryGetValue("mins", out m) && m is int ? (int)m : 60; WriteLine(s, past.Get(Str(q, "id"), Math.Max(1, Math.Min(360, mins)))); }
                else if (op == "alerts") WriteLine(s, Alerts(q, id, cpu, gpu));
                else if (op == "test")
                {
                    Phone me = store.Get(id); bool may = me != null && me.Changes; string what = Str(q, "do");
                    if (what == "session")
                    {
                        string key = Str(q, "key") ?? ""; object v; int n = q.TryGetValue("value", out v) && v is int ? (int)v : -1;
                        bool valid = ((key == "auto" || key == "notify") && (n == 0 || n == 1)) || (key == "min" && (n == 1 || n == 2 || n == 5 || n == 10)) || (key == "keep" && (n == 0 || n == 10 || n == 25 || n == 50));
                        if (!valid) WriteLine(s, "{\"ok\":false,\"error\":\"session\"}"); else if (!may) WriteLine(s, "{\"ok\":false,\"error\":\"off\"}");
                        else { string r = Window("session " + key + " " + n, 1500); WriteLine(s, r.StartsWith("{\"ok\":true") ? "{\"ok\":true,\"changes\":true" + r.Substring(10) : r); }
                    }
                    else
                    {
                        string r = Test(what, Str(q, "test"), q.ContainsKey("secs") ? q["secs"] as int? : null);
                        WriteLine(s, r.StartsWith("{\"ok\":true") ? "{\"ok\":true,\"changes\":" + (may ? "true" : "false") + r.Substring(10) : r);
                    }
                }
                else WriteLine(s, "{\"ok\":false,\"error\":\"op\"}");
            }
        }
    }
    void Remember()
    {
        while (!stopping)
        {
            Thread.Sleep(Past.Step * 1000 - (int)(Safe.Now() % (Past.Step * 1000)) + 50); if (!store.On || !store.Any) { past.Clear(); continue; }
            try
            {
                Dictionary<string, object> d = (Dictionary<string, object>)((Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 8 << 20 }.DeserializeObject(readings.Get(0)))["data"]; Dictionary<string, double> now = new Dictionary<string, double>(); object f, v;
                foreach (Dictionary<string, object> h in (object[])d["hardware"]) foreach (Dictionary<string, object> r in (object[])h["readings"]) if (r["value"] != null) now[(string)r["id"]] = Convert.ToDouble(r["value"], CultureInfo.InvariantCulture);
                if (d.TryGetValue("frames", out f) && f is Dictionary<string, object> && ((Dictionary<string, object>)f).TryGetValue("fps", out v) && v != null) now["fps"] = Convert.ToDouble(v, CultureInfo.InvariantCulture); past.Add(Past.Slot(), now);
            }
            catch (Exception) { }
        }
    }

    // ---- Unlock PC
    string Unlocking(Phone p) { lock (gate) if (setup == p.Id && DateTime.UtcNow < setupEnds) return "setup"; return !p.Changes || p.Lock == null ? "off" : p.Unlock == null ? "waiting" : "on"; }
    string UnlockState(string id)
    {
        Phone me = store.Get(id); string st = me == null ? "off" : Unlocking(me); Dictionary<string, object> a = new Dictionary<string, object> { { "ok", true }, { "unlock", st }, { "locked", screen.Up } }; if (st == "on") a["wrap"] = Vault.WrapOf(me.Unlock); return new JavaScriptSerializer().Serialize(a);
    }
    string UnlockGo(string id, string k)   // null when Windows got the sign-in, otherwise what went wrong
    {
        lock (unlocking)
        {
            Phone me = store.Get(id); if (me == null || Unlocking(me) != "on") return "off"; if (tries >= 5) { if (DateTime.UtcNow < triesEnd) return "wait"; tries = 0; }
            if (!screen.Up) return "notlocked"; byte[] key = Vault.Bytes(k), plain = Vault.Open(me.Unlock, key); Array.Clear(key, 0, key.Length); if (plain == null) { tries++; triesEnd = DateTime.UtcNow.AddMinutes(10); return "key"; }
            try
            {
                int bad = LockScreen.Check(plain); if (bad == 1326 || bad == 1330 || bad == 1907) { store.SetUnlock(id, me.Unlock, null); return "password"; }   // it was changed: asked once, then never again, so the account can't be locked out
                if (bad == 1909) return "account"; if (!screen.Send(plain)) return "notlocked"; tries = 0; store.SetUnlock(id, me.Unlock, Vault.Seal(me.Lock, plain)); return null;   // the key that just went over the network is worth nothing now
            }
            finally { Array.Clear(plain, 0, plain.Length); }
        }
    }

    // ---- alerts
    class Heat   // too hot for 10 seconds counts once, until it has been 5 degrees cooler for a minute
    {
        int hot, cool; bool told;
        public bool Look(double t, int limit)
        {
            if (limit == 0 || double.IsNaN(t)) { hot = 0; return false; } if (t >= limit) { cool = 0; if (++hot >= 3 && !told) return told = true; } else { hot = 0; if (t < limit - 5 && ++cool >= 12) told = false; } return false;
        }
    }
    static int Limit(Dictionary<string, object> q, string k) { object v; int n = q.TryGetValue(k, out v) && v is int ? (int)v : 0; return n >= 30 && n <= 120 ? n : 0; }
    static double Pick(Dictionary<string, object> h, string type, params string[] words)
    {
        List<Dictionary<string, object>> l = ((object[])h["readings"]).Cast<Dictionary<string, object>>().Where(r => (string)r["type"] == type && r["value"] != null).ToList();
        foreach (string w in words) { Dictionary<string, object> r = l.FirstOrDefault(x => ((string)x["label"]).Contains(w)); if (r != null) return Convert.ToDouble(r["value"], CultureInfo.InvariantCulture); } return double.NaN;
    }
    void Temps(out double cpu, out double gpu)
    {
        cpu = gpu = double.NaN;
        try
        {
            Dictionary<string, object> o = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 8 << 20 }.DeserializeObject(readings.Get(0)); List<Dictionary<string, object>> hw = ((object[])((Dictionary<string, object>)o["data"])["hardware"]).Cast<Dictionary<string, object>>().ToList();
            Dictionary<string, object> c = hw.FirstOrDefault(h => (string)h["type"] == "Cpu"), g = hw.Where(h => ((string)h["type"]).StartsWith("Gpu")).OrderByDescending(h => { double m = Pick(h, "SmallData", "GPU Memory Total"); return double.IsNaN(m) ? 0 : m; }).FirstOrDefault();
            if (c != null) cpu = Pick(c, "Temperature", "Tctl", "Package", "Core Max", "Core"); if (g != null) gpu = Pick(g, "Temperature", "GPU Core", "GPU");
        }
        catch (Exception) { }
    }
    // wireless batteries: each one counts once for each phone, until it charges or is 5 above the limit again
    readonly HashSet<string> lowTold = new HashSet<string>();
    static int LowLimit(Dictionary<string, object> q) { object v; int n = q.TryGetValue("battery", out v) && v is int ? (int)v : 0; return n >= 5 && n <= 100 ? n : 0; }
    void Batteries(string phone, int limit, List<object> events)
    {
        try
        {
            Dictionary<string, object> o = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 8 << 20 }.DeserializeObject(readings.Get(0));
            foreach (Dictionary<string, object> h in ((object[])((Dictionary<string, object>)o["data"])["hardware"]).Cast<Dictionary<string, object>>().Where(x => (string)x["type"] == "Battery"))
            {
                object c; bool charging = h.TryGetValue("charging", out c) && c is bool && (bool)c; double v = Pick(h, "Level", "Battery"); if (double.IsNaN(v)) continue; string key = phone + " " + h["id"];
                lock (lowTold) { if (charging || v > limit + 5) lowTold.Remove(key); else if (v <= limit && lowTold.Add(key)) events.Add(new Dictionary<string, object> { { "kind", "battery" }, { "name", h["name"] }, { "value", Math.Round(v) }, { "limit", limit } }); }
            }
        }
        catch (Exception) { }
    }
    string Alerts(Dictionary<string, object> q, string id, Heat cpu, Heat gpu)
    {
        int maxCpu = Limit(q, "cpu"), maxGpu = Limit(q, "gpu"), low = LowLimit(q); object v; bool tests = q.TryGetValue("tests", out v) && v is bool && (bool)v; string run = Str(q, "run") ?? ""; List<object> events = new List<object>(); JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 8 << 20 }; bool news = false;
        for (int i = 0; i < 10 && !news && !stopping && store.On && store.Has(id); i++)
        {
            if (low > 0 && i % 5 == 0) Batteries(id, low, events);
            if (maxCpu + maxGpu > 0)
            {
                double c, g; Temps(out c, out g); if (cpu.Look(c, maxCpu)) events.Add(new Dictionary<string, object> { { "kind", "cpu" }, { "value", Math.Round(c) }, { "limit", maxCpu } }); if (gpu.Look(g, maxGpu)) events.Add(new Dictionary<string, object> { { "kind", "gpu" }, { "value", Math.Round(g) }, { "limit", maxGpu } });
            }
            if (tests) try
            {
                Dictionary<string, object> a = (Dictionary<string, object>)js.DeserializeObject(Test("state", null, null, 20)); object d; Dictionary<string, object> s = a.TryGetValue("data", out d) ? d as Dictionary<string, object> : null; string now = s == null ? run : (string)s["run"];   // a closed window says nothing about the test
                if (now != run)
                {
                    Dictionary<string, object> was = ((object[])s["tests"]).Cast<Dictionary<string, object>>().FirstOrDefault(x => (string)x["id"] == run);
                    if (was != null && now == "" && run == "stability" && (string)was["when"] == "") now = run;   // RevoScope just started and hasn't loaded the last result yet
                    else { news = true; if (was != null && run != "checkup") events.Add(new Dictionary<string, object> { { "kind", "test" }, { "test", run }, { "summary", was["summary"] }, { "bad", ((object[])was["rows"]).Any(r => Convert.ToInt32(((object[])r)[3]) == 2) } }); run = now; }
                }
            }
            catch (Exception) { }
            if (events.Count > 0) news = true; if (!news) Thread.Sleep(5000);
        }
        return js.Serialize(new Dictionary<string, object> { { "ok", true }, { "run", run }, { "events", events } });
    }

    // only these exact requests go on to the window, never the phone's own words
    string Test(string what, string test, int? secs, int wait = 1500)
    {
        string ask = what == "stop" && test == "capture" ? "stop capture" : what == "state" || what == "stop" ? what : what != "start" ? null : Starts.Contains(test) ? "start " + test : test == "stability" && (secs == 60 || secs == 360 || secs == 1200) ? "start stability " + secs : null; return ask == null ? "{\"ok\":false,\"error\":\"test\"}" : Window(ask, wait);
    }
    string Window(string ask, int wait)
    {
        try
        {
            using (NamedPipeClientStream p = new NamedPipeClientStream(".", pipe == "RevoScopeLink" ? "RevoScopeTests" : "RevoScopeTestsTest", PipeDirection.InOut, PipeOptions.Asynchronous)) using (MemoryStream m = new MemoryStream())
            {
                p.Connect(wait); byte[] b = Encoding.ASCII.GetBytes(ask); p.Write(b, 0, b.Length); b = new byte[16384];
                while (true) { IAsyncResult r = p.BeginRead(b, 0, b.Length, null, null); if (!r.AsyncWaitHandle.WaitOne(7000)) throw new IOException(); int n = p.EndRead(r); if (n <= 0 || m.Length > 1 << 20) throw new IOException(); m.Write(b, 0, n); if (b[n - 1] == 10) break; }
                return "{\"ok\":true,\"data\":" + Encoding.UTF8.GetString(m.ToArray()).Trim() + "}";
            }
        }
        catch (Exception) { return "{\"ok\":false,\"error\":\"app\"}"; }   // RevoScope isn't open or in the tray
    }
    string Pair(string given, string name, out string id)
    {
        id = null;
        lock (gate)
        {
            if (code == null || DateTime.UtcNow > codeEnds) { code = null; return null; }
            if (!Safe.Same(code, given)) { if (++wrong >= MaxWrong) code = null; return null; }
            code = null; name = new string((name ?? "").Where(x => !char.IsControl(x)).Take(40).ToArray()).Trim(); return store.Add(name == "" ? "Phone" : name, out id);
        }
    }

    // ---- the RevoScope window
    static PipeSecurity Security()
    {
        PipeSecurity s = new PipeSecurity();
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        s.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return s;
    }
    void Accept()
    {
        while (!stopping)
        {
            NamedPipeServerStream p = null;
            try { p = new NamedPipeServerStream(pipe, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 8192, 65536, Security()); waiting = p; p.WaitForConnection(); waiting = null; NamedPipeServerStream q = p; ThreadPool.QueueUserWorkItem(delegate { Window(q); }); }
            catch (Exception) { if (p != null) p.Dispose(); if (!stopping) Thread.Sleep(500); }
        }
    }
    void Window(NamedPipeServerStream p)
    {
        try
        {
            byte[] b = new byte[8192]; IAsyncResult r; int n = 0;
            do { r = p.BeginRead(b, n, b.Length - n, null, null); if (!r.AsyncWaitHandle.WaitOne(3000)) return; int m = p.EndRead(r); if (m <= 0) return; n += m; } while (n < b.Length && Encoding.ASCII.GetString(b, 0, Math.Min(n, 11)) == "unlock-set " && b[n - 1] != 10);   // the long one ends with a new line
            string[] w = Encoding.UTF8.GetString(b, 0, n).Trim().Split(' '); Do(w[0], w.Length > 1 ? w[1] : "", w.Length > 2 ? w[2] : "");
            b = Encoding.UTF8.GetBytes(Status() + "\n"); r = p.BeginWrite(b, 0, b.Length, null, null); if (r.AsyncWaitHandle.WaitOne(3000)) { p.EndWrite(r); r = p.BeginRead(new byte[1], 0, 1, null, null); r.AsyncWaitHandle.WaitOne(3000); }   // the window hangs up first
        }
        catch (Exception) { }
        finally { try { p.Dispose(); } catch (Exception) { } }
    }
    void Do(string what, string arg, string more)
    {
        if (what == "on") { store.On = true; Open(); }
        else if (what == "off") { store.On = false; Close(); }
        else if (what == "pair") { if (!store.On) return; Open(); lock (gate) { code = Safe.Text(Safe.Random(16)); wrong = 0; codeEnds = DateTime.UtcNow.AddSeconds(PairSecs); } }
        else if (what == "cancel") lock (gate) code = null;
        else if (what == "remove") { store.Remove(arg); lock (gate) foreach (TcpClient c in clients.Where(x => x.Value == arg).Select(x => x.Key).ToList()) c.Close(); }
        else if (what == "allow" || what == "deny") store.Allow(arg, what == "allow");
        else if (what == "unlock-setup") { Phone p = store.Get(arg); if (p != null && p.Changes) lock (gate) { setup = arg; setupEnds = DateTime.UtcNow.AddSeconds(PairSecs); } }
        else if (what == "unlock-set") { Phone p = store.Get(arg); if (p != null) store.SetUnlock(arg, p.Unlock, more); }
        else if (what == "unlock-off") { lock (gate) if (setup == arg) setup = null; store.SetLock(arg, null); }
        else if (what == "forget") { Close(); store.Forget(); }
    }
    string Status()
    {
        string a = Address(), link = ""; int left = 0; HashSet<string> live; string bad; bool open; Dictionary<string, KeyValuePair<int, bool>> cell;
        lock (gate)
        {
            if (code != null && DateTime.UtcNow > codeEnds) code = null; open = tcp != null; bad = trouble; live = new HashSet<string>(clients.Values.Where(v => v != null)); cell = cells.Where(x => live.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value);
            if (code != null) { left = (int)(codeEnds - DateTime.UtcNow).TotalSeconds; link = "revoscope://pair?a=" + a + "&p=" + port + "&f=" + store.Finger + "&c=" + code; }
        }
        return new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "on", store.On }, { "open", open }, { "error", bad }, { "address", a }, { "port", port }, { "left", left }, { "link", link },
            { "phones", store.Phones().Select(p => new Dictionary<string, object> { { "id", p.Id }, { "name", p.Name }, { "added", p.Added }, { "seen", p.Seen }, { "live", live.Contains(p.Id) }, { "level", cell.ContainsKey(p.Id) ? (object)cell[p.Id].Key : null }, { "plugged", cell.ContainsKey(p.Id) && cell[p.Id].Value }, { "changes", p.Changes }, { "unlock", Unlocking(p) }, { "lock", p.Lock } }).ToArray() } });
    }
}

class LinkService : ServiceBase
{
    Link link;
    public LinkService() { ServiceName = "RevoScopeLink"; CanShutdown = true; }
    protected override void OnStart(string[] args)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); if (home == "") throw new Exception("The service account has no folder of its own.");
        link = new Link(Path.Combine(home, "RevoScope"), "RevoScopeLink", Link.Port, IPAddress.Any); link.Start();
    }
    protected override void OnStop() { link.Stop(); }
    protected override void OnShutdown() { OnStop(); }
}

static class LinkProgram
{
    static void Main(string[] args)
    {
        if (args.Length == 4 && args[0] == "--test")   // test mode: --test folder port seconds. Only this PC can connect
        {
            Link l = new Link(args[1], "RevoScopeLinkTest", int.Parse(args[2]), IPAddress.Loopback); l.Start(); Thread.Sleep(int.Parse(args[3]) * 1000); l.Stop(); return;
        }
        ServiceBase.Run(new LinkService());
    }
}
