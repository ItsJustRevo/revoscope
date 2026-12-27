// RevoScope - Why Did It Stutter? Turns what the service saw during a long frame into one plain sentence.
// It names a cause only when it covers a good part of the lost time. Otherwise it says that nothing stood out.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

class Hitch
{
    public double T, Ms, Usual, Cpu, Gpu; public bool Away, Seen; public string Raw = "";   // T: ms since the first frame. Away: the game wasn't in front around then
    public string Kind = "", Title = "", Say = "";
    IDictionary<string, object> d;

    public Hitch(string raw, double t, bool away)
    {
        Raw = raw; T = t; Away = away; d = new JavaScriptSerializer().DeserializeObject(raw) as IDictionary<string, object> ?? new Dictionary<string, object>();
        Ms = V("ms"); Usual = V("usual"); Cpu = V("cpu"); Gpu = V("gpu"); object o; Seen = d.TryGetValue("seen", out o) && o is bool && (bool)o;
    }
    double V(string k) { object o; return d.TryGetValue(k, out o) && o != null && !(o is bool) ? Convert.ToDouble(o, CultureInfo.InvariantCulture) : double.NaN; }
    List<object[]> L(string k) { object o; return d.TryGetValue(k, out o) && o is IEnumerable ? ((IEnumerable)o).Cast<object>().Select(x => ((IEnumerable)x).Cast<object>().ToArray()).ToList() : new List<object[]>(); }
    static double D(object o) { return Convert.ToDouble(o, CultureInfo.InvariantCulture); }
    static string M(double ms) { return ms.ToString(ms < 10 ? "0.0" : "0") + " ms"; }

    static readonly string[] Apps = { "msmpeng.exe|Windows Defender", "mpdefendercoreservice.exe|Windows Defender", "tiworker.exe|Windows Update", "trustedinstaller.exe|Windows Update", "searchindexer.exe|Windows Search", "searchprotocolhost.exe|Windows Search", "dwm.exe|the Windows desktop", "system|Windows itself", "audiodg.exe|Windows audio", "csrss.exe|Windows itself", "revoscope.exe|RevoScope", "revoscope.service.exe|RevoScope", "presentmon.exe|RevoScope (PresentMon)" };
    static readonly string[] Drivers = { "nvlddmkm.sys|NVIDIA graphics", "amdkmdag.sys|AMD graphics", "igdkmd|Intel graphics", "dxgkrnl.sys|Windows graphics", "dxgmms|Windows graphics", "ndis.sys|network", "tcpip.sys|network", "storport.sys|storage", "stornvme.sys|storage", "storahci.sys|storage", "hdaudbus.sys|audio", "portcls.sys|audio", "usbxhci.sys|USB", "usbport.sys|USB", "wdf01000.sys|a device", "acpi.sys|power management", "ntoskrnl.exe|Windows itself", "hal.dll|Windows itself" };
    static string Known(string[] l, string n) { string s = n.ToLowerInvariant(), hit = l.FirstOrDefault(x => s.StartsWith(x.Substring(0, x.IndexOf('|')))); return hit == null ? null : hit.Substring(hit.IndexOf('|') + 1); }
    static string App(string n) { string k = Known(Apps, n); return k == null ? (n == "?" ? "A program that has closed since" : n) : k + (k.StartsWith("RevoScope") || n == "System" ? "" : " (" + n + ")"); }
    static string Big(string s) { return s.Length == 0 ? s : char.ToUpper(s[0]) + s.Substring(1); }
    void Set(string kind, string title, string say) { Kind = kind; Title = title; Say = say; }

    public void Judge(Recording r)
    {
        double lost = Math.Max(1, Ms - (Usual > 0 ? Usual : 0)); if (Away) { Set("away", "Another window", "You were in or coming back from another window."); return; }
        if (V("gone") > 0) { Set("gap", "Gap in the measurement", "Windows lost some of the frame data here, so this may not be a real stutter."); return; }
        bool gpu = Gpu >= Ms * 0.75; string also = r == null ? "" : r.Around(T, gpu);
        if (Seen)
        {
            object[] x = L("drv").Where(o => (string)o[0] != "?" || D(o[1]) > lost * 0.5).OrderByDescending(o => D(o[1])).FirstOrDefault();
            if (x != null && D(x[1]) >= Math.Max(3, lost * 0.35)) { string n = (string)x[0], k = Known(Drivers, n); Set("driver", n == "?" ? "Slow driver" : Big(k ?? n) + (k == null || k == "Windows itself" ? "" : " driver"), "A driver kept a processor busy for " + M(D(x[1])) + (n == "?" ? "." : ": " + n + (k == null ? "." : " (" + k + ").")) + also); return; }
            x = L("cut").FirstOrDefault(); if (x != null && D(x[1]) >= Math.Max(3, lost * 0.35)) { string n = App((string)x[0]); Set("app", Known(Apps, (string)x[0]) ?? (string)x[0], Big(n) + " took a processor away from the game for " + M(D(x[1])) + "." + also); return; }
            List<object> rd = d.ContainsKey("read") ? ((IEnumerable)d["read"]).Cast<object>().ToList() : null;
            if (rd != null && rd.Count > 5 && !gpu && D(rd[1]) >= Math.Max(4, lost * 0.4) && 100 * D(rd[1]) / Ms >= Math.Min(90, D(rd[2]) * 1.5)) { Set("drive", "Loading from the drive", "The game was reading from the drive for " + M(D(rd[1])) + " (" + D(rd[0]).ToString(D(rd[0]) < 10 ? "0.0" : "0") + " MB)." + also); return; }
            double busy = V("busy"), mine = V("mine"), was = V("was"); x = L("run").FirstOrDefault(); int cpus = Environment.ProcessorCount;
            if (!gpu && busy >= 92) { bool other = x != null && D(x[1]) / Ms > mine; Set("full", "Every core was busy", "Every core was busy. " + (other ? Big(App((string)x[0])) + " used the most." : "The game itself used most of it, which is common while it builds shaders.") + also); return; }
            if (gpu) { Set("gpu", "Graphics card", "The graphics card needed " + M(Gpu) + " for one frame." + also); return; }
            double top = V("top"); if (mine >= 0.7) { bool burst = mine > was * 1.5 + 1; Set(burst ? "burst" : "game", burst ? "Burst of work in the game" : "The game itself", burst ? "The game suddenly worked on " + mine.ToString("0.0") + " threads at once instead of " + was.ToString("0.0") + ". That's typical when it builds shaders or loads a new area." + also : (top >= 0.85 ? "One part of the game was busy the whole time, so the frame had to wait for it." : "The game held this frame up itself.") + " No other program, driver or drive got in the way." + also); return; }
            Set("wait", "Nothing stood out", "The game was waiting, and nothing on this PC explains it. It can be the game itself or its server." + also); return;
        }
        if (gpu) Set("gpu", "Graphics card", "The graphics card needed " + M(Gpu) + " for one frame." + also); else Set("none", "Not checked", "There was no app data for this moment." + also);
    }

    static string Tip(string k, List<Hitch> l)
    {
        switch (k)
        {
            case "app": return "Close that program before you play, or keep it off the game's cores with Core Rules.";
            case "driver": return "Look for a newer version of that driver. If it's new already, the version before it may do better.";
            case "drive": return "Put the game on an SSD, and don't download or copy files while you play.";
            case "gpu": return l.Any(h => h.Say.Contains("Video memory")) ? "Lower the texture quality, because the video memory was full." : "An FPS limit or slightly lower settings leave the graphics card some room.";
            case "full": return "Close programs in the background before you play.";
            case "burst": return "New games and new graphics drivers build shaders at first. This usually fades after a few matches.";
            case "none": return "Turn on Show Which Apps Use Each Core in the menu, so the next session can be checked.";
            default: return null;
        }
    }

    // the section in session and capture reports. all: how many stutters were counted, -1 when it isn't known
    public static string Report(Recording r, long all)
    {
        List<Hitch> l = r.Hitches; if (l.Count == 0) return ""; foreach (Hitch h in l) h.Judge(r); StringBuilder b = new StringBuilder("WHY IT STUTTERED\r\n");
        // a pause of 0.4 seconds or more is a loading screen, a start or an exit, and so is what stutters right around it
        List<double> pauses = l.Where(h => h.Ms >= 400).Select(h => h.T).ToList(); List<Hitch> play = l.Where(h => !h.Away && !pauses.Any(p => Math.Abs(p - h.T) < 8000)).OrderBy(h => h.T).ToList(); int rest = l.Count - play.Count; long miss = Math.Max(0, all - l.Count);
        b.AppendLine("  " + (l.Count + miss) + " in all: " + play.Count + " while playing" + (rest > 0 ? ", " + rest + " while starting, loading, quitting or switching windows" : "") + (miss > 0 ? ", " + miss + " not checked" : "") + "."); if (play.Count == 0) return b.ToString();
        b.AppendLine(); b.AppendLine("  WHILE PLAYING"); foreach (var g in play.GroupBy(h => h.Kind == "app" || h.Kind == "driver" ? h.Kind + h.Title : h.Kind).OrderByDescending(g => g.Count())) b.AppendLine("  " + (g.Count() + "x").PadRight(6) + Big(g.First().Title) + ", up to " + M(g.Max(h => h.Ms)));

        List<List<Hitch>> runs = new List<List<Hitch>>(); foreach (Hitch h in play) { if (runs.Count == 0 || h.T - runs[runs.Count - 1].Last().T > 3000) runs.Add(new List<Hitch>()); runs[runs.Count - 1].Add(h); } List<List<Hitch>> bursts = runs.Where(x => x.Count >= 15).ToList();
        if (bursts.Count > 0)
        {
            b.AppendLine(); b.AppendLine("  ROUGH PATCHES. The times match the graph above."); foreach (List<Hitch> x in bursts.OrderByDescending(x => x.Count).Take(8).OrderBy(x => x[0].T)) b.AppendLine("  " + Recording.Span(x[0].T).PadRight(8) + x.Count + " stutters in " + Math.Max(1, (x.Last().T - x[0].T) / 1000).ToString("0") + " seconds, about " + M(x.Average(h => h.Ms)) + " each. Mostly: " + x.GroupBy(h => h.Title).OrderByDescending(g => g.Count()).First().Key + ".");
        }
        const int most = 10; List<Hitch> single = play.Except(bursts.SelectMany(x => x)).ToList(), worst = single.OrderByDescending(h => h.Ms).Take(most).OrderBy(h => h.T).ToList();
        if (worst.Count > 0) { b.AppendLine(); b.AppendLine("  " + (bursts.Count > 0 ? "OTHER STUTTERS" : "ONE BY ONE") + (single.Count > most ? ", the " + most + " longest" : "") + (bursts.Count > 0 ? "" : ". The times match the graph above.")); foreach (Hitch h in worst) b.AppendLine("  " + Recording.Span(h.T).PadRight(8) + M(h.Ms).PadRight(9) + h.Say); }
        List<string> tips = play.GroupBy(h => h.Kind).OrderByDescending(g => g.Count()).Select(g => Tip(g.Key, g.ToList())).Where(t => t != null).Take(3).ToList(); if (tips.Count > 0) { b.AppendLine(); b.AppendLine("  WHAT CAN HELP"); foreach (string t in tips) b.AppendLine("  " + t); }
        return b.ToString();
    }
}