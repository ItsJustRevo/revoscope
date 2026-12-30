// RevoScope - lists for the phone: startup apps, installed apps, services, drivers. Read only, and read again only when the phone asks.
// Every line is [name, below it, on the right, level, details, groups]. Level: 0 good, 1 worth a look, 2 bad, 3 muted, 5 plain. Groups: bits the phone can filter by.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

partial class Form1
{
    class PhoneList { public object[] Rows; public string Note = ""; public int At; public bool Busy; }
    volatile List<Boot> phoneBoots = new List<Boot>(); volatile string phoneCrashes = ""; readonly Dictionary<string, PhoneList> phoneLists = new Dictionary<string, PhoneList>();

    static string Lines(params string[] l) { return string.Join("\n", l.Where(s => !string.IsNullOrEmpty(s))); }
    static string Dots(params string[] l) { return string.Join(", ", l.Where(s => !string.IsNullOrEmpty(s))); }
    static bool FromMs(string maker) { return (maker ?? "").IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0; }

    // look runs in the background, rows in the window's own thread
    Dictionary<string, object> PhoneLoad<T>(string name, int secs, Func<List<T>> look, Func<List<T>, IEnumerable<object[]>> rows)
    {
        PhoneList p; if (!phoneLists.TryGetValue(name, out p)) phoneLists[name] = p = new PhoneList();
        if (!p.Busy && (p.Rows == null || unchecked(Environment.TickCount - p.At) > secs * 1000))
        {
            p.Busy = true; new Thread(delegate()
            {
                List<T> l = null; string bad = ""; try { l = look(); } catch (Exception e) { bad = e.Message; }
                try { BeginInvoke((Action)delegate { p.Busy = false; p.At = Environment.TickCount; p.Note = bad; try { p.Rows = l == null ? new object[0] : rows(l).ToArray(); } catch (Exception e) { p.Rows = new object[0]; p.Note = e.Message; } }); } catch (InvalidOperationException) { }
            }) { IsBackground = true, Name = "phone " + name }.Start();
        }
        return new Dictionary<string, object> { { "wait", p.Busy || p.Rows == null }, { "note", p.Note }, { "rows", p.Busy || p.Rows == null ? new object[0] : p.Rows } };
    }

    volatile int phoneConnsAt, phoneHealthAt; static bool PhoneSees(int at) { return at != 0 && unchecked(Environment.TickCount - at) < 8000; }

    static object[] ReportRow(string file)   // a saved session or capture. The table becomes plain lines, because a phone is too narrow for columns
    {
        string[] raw = File.ReadAllLines(file); string s = Path.GetFileNameWithoutExtension(file), part = "", fps = "", low = "", stut = ""; List<string> o = new List<string>();
        foreach (string x in raw.Skip(1))
        {
            if (x.Length > 0 && x[0] != ' ') { part = x; o.Add(part.StartsWith("HARDWARE") ? "HARDWARE" : x); continue; } string[] w = Regex.Split(x.Trim(), " {2,}");
            if (part.StartsWith("HARDWARE") && w.Length == 3) o.Add(w[0] + ": " + w[1] + ", up to " + w[2]); else if (part.StartsWith("PERFORMANCE") && w.Length >= 2) { o.Add(w[0] + ": " + w[1]); if (w[0] == "Average FPS") fps = w[1]; else if (w[0] == "1% low FPS") low = w[1]; else if (w[0] == "Stutters") stut = w[1]; } else o.Add(string.Join("  ", w));
        }
        string all = string.Join("\n", o).Trim(); if (all.Length > 6000) all = all.Substring(0, 6000) + "\n..."; bool cut = Nth(s) > 0;
        return new object[] { raw.Length == 0 ? s : raw[0], Dots(When(s) + (cut ? ", capture " + Nth(s) : ""), low == "" ? "" : "1% low " + low, stut == "" ? "" : stut + " stutters"), fps == "" ? "" : fps + " FPS", 5, all, cut ? 2 : 1 };
    }

    Dictionary<string, object> PhoneListOf(string name)
    {
        if (name == "undo" || name == "tweaks" || name == "clean" || name == "power") return PhoneActs(name);
        if (name == "health")
        {
            bool first = !PhoneSees(phoneHealthAt) && !(showing && view == 8); phoneHealthAt = Environment.TickCount | 1; string[] words = { "Good", "Fair", "Poor", "", "Checking" };
            return new Dictionary<string, object> { { "wait", first }, { "note", "" }, { "about", health.Title + (health.Sub == "" ? "" : "\n" + health.Sub) }, { "rows", health.Checks.Select(x => new object[] { x.Name, Lines(x.Value, x.Say), words[x.Level], x.Level < 3 ? x.Level : 3, Lines(x.Value, x.Say), 0 }).ToArray() } };
        }
        if (name == "conns")
        {
            phoneConnsAt = Environment.TickCount | 1; Dictionary<int, string> who = new Dictionary<int, string>(); foreach (Proc p in procs) who[p.Pid] = p.Name;
            return PhoneLoad(name, 3, () => Conns.Sample(), l => l.Where(x => x.Listening || x.State != 12 && x.State != 11 && !IPAddress.IsLoopback(x.Remote)).Select(x => new { Out = !x.Listening, R = ToRow(x, who) }).GroupBy(x => x.R.Key).Select(q => { ConnRow r = q.First().R; r.N = q.Count(); r.Since = q.Min(x => x.R.Since); return new { q.First().Out, R = r }; })
                .OrderBy(x => x.R.Program, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.R.Address).Take(400).Select(x => new object[] { x.R.Program + (x.R.N > 1 ? " (" + x.R.N + ")" : ""), Dots(x.R.To, "port " + x.R.Port), x.R.Status, x.R.Status == "Connected" ? 0 : 3, Lines("To: " + x.R.To, "Address: " + x.R.Address, "Port: " + x.R.Port, "Status: " + x.R.Status, x.R.Since == DateTime.MinValue ? "" : "Open for: " + Span(x.R.Since)), x.Out ? 1 : 2 }));
        }
        if (name == "crashes")
        {
            int days = CrashDays; string sum = ""; Dictionary<string, object> o = PhoneLoad(name, 30, () => { List<Crash> l = CrashLog.Sample(days); sum = CrashLog.Summary(l, days); phoneCrashes = sum; return l; }, l => l.Select(x => new object[] { x.What + (x.N > 1 ? " (" + x.N + ")" : ""), Dots(x.Name, x.At.ToString("g")), x.Kind == 4 ? "App" : x.Kind == 1 ? "PC" : x.Kind == 2 ? "Graphics" : "Hardware", x.Kind == 1 ? 2 : x.Kind == 4 ? 3 : 1,
                Lines(x.At.ToString("f") + (x.N > 1 ? ", the latest of " + x.N + " that day" : ""), x.Name, x.Text.Replace("\r\n", "\n"), x.Then == "" ? "" : "Just before: " + BlackBox.Say(x.Then, true)), x.Kind == 4 ? 2 : 1 })); o["about"] = phoneCrashes.Replace("\r\n", "\n"); return o;
        }
        if (name == "storage")
        {
            List<Hw> live = snap == null ? new List<Hw>() : snap.Hardware.Where(h => h.Type == "Storage").ToList();
            return PhoneLoad(name, 15, () => new List<StorageSnap> { StorageInfo.Collect(live) }, l =>
            {
                List<object[]> rows = new List<object[]>();
                if (l.Count == 0) return rows;
                StorageSnap s = l[0];
                foreach (DriveItem d in s.Drives)
                {
                    string iface = (d.Bus + " " + d.Media).Trim();
                    string sub = Dots(iface, StorageInfo.FmtBytes(d.SizeBytes), d.LifePct.HasValue ? "Life " + Math.Round(d.LifePct.Value) + "%" : "", d.TempC.HasValue ? Math.Round(d.TempC.Value) + "\u00B0C" : "");
                    int lvl = d.Health == "Healthy" ? 0 : d.Health == "Warning" ? 1 : 2;
                    string parts = d.Parts.Count > 0 ? string.Join(", ", d.Parts.Select(p => p.Label + " (" + StorageInfo.FmtBytes(p.SizeBytes) + ")").ToArray()) : "";
                    rows.Add(new object[] { "Disk " + d.Index + ": " + d.Name, sub, d.Health, lvl,
                        Lines("Health: " + d.Health, "Capacity: " + StorageInfo.FmtBytes(d.SizeBytes), iface != "" ? "Interface: " + iface : "", "Partition style: " + d.PartitionStyle, "Firmware: " + d.Firmware,
                            d.LifePct.HasValue ? "Life remaining: " + Math.Round(d.LifePct.Value) + "%" : "",
                            d.TempC.HasValue ? "Temperature: " + Math.Round(d.TempC.Value) + "\u00B0C" : "",
                            d.PowerOnHours.HasValue ? "Power-on time: " + d.PowerOnHours.Value.ToString("N0") + " h" : "",
                            d.PowerOnCount.HasValue ? "Power-on count: " + d.PowerOnCount.Value.ToString("N0") : "",
                            d.WrittenGb.HasValue ? "Data written: " + StorageInfo.FmtDataGb(d.WrittenGb.Value) : "",
                            d.ReadGb.HasValue ? "Data read: " + StorageInfo.FmtDataGb(d.ReadGb.Value) : "",
                            d.SparePct.HasValue ? "Available spare: " + Math.Round(d.SparePct.Value) + "%" : "",
                            parts != "" ? "Partitions: " + parts : ""), 1 });
                }
                foreach (VolItem v in s.Volumes)
                {
                    long used = Math.Max(0, v.TotalBytes - v.FreeBytes);
                    double pct = v.TotalBytes > 0 ? used * 100.0 / v.TotalBytes : 0;
                    int lvl = pct >= 90 ? 2 : pct >= 80 ? 1 : 0;
                    string title = v.Letter + ":\\" + (v.Label != "" ? " " + v.Label : "");
                    rows.Add(new object[] { title, Dots(v.Format, StorageInfo.FmtBytes(used) + " used of " + StorageInfo.FmtBytes(v.TotalBytes), StorageInfo.FmtBytes(v.FreeBytes) + " free"), Math.Round(pct) + "%", lvl,
                        Lines("Volume: " + title, v.Format != "" ? "File system: " + v.Format : "", "Used: " + StorageInfo.FmtBytes(used) + " (" + pct.ToString("0.#") + "%)", "Free: " + StorageInfo.FmtBytes(v.FreeBytes), "Total: " + StorageInfo.FmtBytes(v.TotalBytes)), 2 });
                }
                return rows;
            });
        }
        if (name == "reports") return PhoneLoad(name, 10, () => new DirectoryInfo(Session.Folder).Exists ? new DirectoryInfo(Session.Folder).GetFiles("*.txt").OrderByDescending(f => f.Name).Take(120).Select(f => { try { return ReportRow(f.FullName); } catch (IOException) { return null; } }).Where(r => r != null).ToList() : new List<object[]>(), l => l);
        StringComparer c = StringComparer.OrdinalIgnoreCase; List<Proc> now = procs.ToList();
        if (name == "boots") return PhoneLoad(name, 10, () => { List<Boot> x = Boots.Sample(now); phoneBoots = x; return x; }, l => l.OrderBy(b => b.Name, c).Select(b => new object[] { b.Name, Dots(b.Maker, b.Missing ? "file missing" : b.Running ? "running now" : ""), b.On ? "Enabled" : "Disabled", b.Missing ? 1 : b.On ? 0 : 3,
            Lines("Starts from: " + b.Source, "Entry: " + b.Entry, string.IsNullOrEmpty(b.File) ? "" : "File: " + b.File, b.Missing ? "The file is missing, so nothing starts." : b.Running ? "It's running now." : "It isn't running now.", b.Fixed ? "Controlled by a Windows policy." : ""), b.On ? 1 : 2, b.Key, b.Fixed ? "" : b.On ? "boot-off" : "boot-on", b.On ? "Turn Off" : "Turn On" }));
        if (name == "svcs") return PhoneLoad(name, 10, () => Svcs.Sample(), l => l.OrderBy(s => s.Title, c).Select(s => new object[] { s.Title, s.Maker ?? "", s.Status, s.State == 4 ? 0 : s.State == 1 ? 3 : 1,
            Lines(s.About, "Startup: " + s.Startup, "Service name: " + s.Name, s.Pid > 0 ? "Process: " + s.Pid : "", string.IsNullOrEmpty(s.File) ? "" : "File: " + s.File), (s.State != 1 ? 1 : 0) | (FromMs(s.Maker) ? 0 : 2) }));
        if (name == "apps") return PhoneLoad(name, 120, () => Softs.Sample(), l => l.OrderBy(s => s.Name, c).Select(s => { Up u = UpOf(s); return new object[] { s.Name, Dots(s.Maker, s.Size > 0 ? Cleaner.Big(s.Size) : "", u != null ? "update to " + u.New : ""), s.Version ?? "", u != null ? 1 : 5,
            Lines("Version: " + s.Version, u != null ? "Update available: " + u.New : "", s.Size > 0 ? "Size: " + Cleaner.Big(s.Size) : "", s.On > DateTime.MinValue ? "Installed: " + s.On.ToShortDateString() : "", "Kind: " + s.Kind, string.IsNullOrEmpty(s.Folder) ? "" : "Folder: " + s.Folder), s.Package == null ? 1 : 2 }; }));
        return PhoneLoad(name, 600, () => Drivers.Sample(), l => l.Select(d => new object[] { d.Name, d.State > 0 && d.Note != "" ? d.Note : Dots(d.Kind, d.Maker), d.Date.Year > 2009 ? d.Date.ToShortDateString() : "", d.State == 2 ? 2 : d.State == 1 ? 1 : 5,
            Lines("Kind: " + d.Kind, "Driver from: " + d.Maker, d.Version == "" ? "" : "Version: " + d.Version, d.Date.Year > 2009 ? "Date: " + d.Date.ToShortDateString() : "", d.Note), (d.Main || d.State > 0 ? 1 : 0) | (FromMs(d.Maker) ? 0 : 2) }));
    }
}
