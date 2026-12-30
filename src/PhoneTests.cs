// RevoScope - tests started from a paired phone. The tests run in this window, so the phone link asks here over a pipe of its own.
// One line each way: state | start checkup | start score | start speed | start winsat | start capture | start stability 60 (360, 1200) | stop | stop capture. The answer is always the state of all tests.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

partial class Form1
{
    DateTime phoneCheckAt; bool phoneWei;

    void BuildPhoneTests() { new Thread(PhoneDoor) { IsBackground = true, Name = "phone tests" }.Start(); }

    static PipeSecurity PhoneDoorRules()   // this person and the phone link's own account, nobody over the network
    {
        PipeSecurity s = new PipeSecurity(); s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        s.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier("S-1-5-80-1435438698-503679172-4044784843-1118876067-3681186388"), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));   // NT SERVICE\RevoScopeLink
        return s;
    }
    void PhoneDoor()
    {
        while (true)
        {
            try
            {
                using (NamedPipeServerStream p = new NamedPipeServerStream(PhoneStatus.Installed ? "RevoScopeTests" : "RevoScopeTestsTest", PipeDirection.InOut, 2, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 256, 65536, PhoneDoorRules()))
                {
                    p.WaitForConnection(); byte[] b = new byte[4096]; IAsyncResult r = p.BeginRead(b, 0, b.Length, null, null); if (!r.AsyncWaitHandle.WaitOne(2000)) continue; string ask = Encoding.ASCII.GetString(b, 0, p.EndRead(r)).Trim(), say = null;
                    if (ask.StartsWith("display ") || ask.StartsWith("mouse ") || ask.StartsWith("keyboard ")) { say = PhoneGear(ask); if (say == null) continue; } else { r = BeginInvoke((Action)delegate { say = PhoneAsk(ask); }); if (!r.AsyncWaitHandle.WaitOne(5000) || say == null) continue; }
                    b = Encoding.UTF8.GetBytes(say + "\n"); r = p.BeginWrite(b, 0, b.Length, null, null); if (!r.AsyncWaitHandle.WaitOne(3000)) continue; p.EndWrite(r); r = p.BeginRead(new byte[1], 0, 1, null, null); r.AsyncWaitHandle.WaitOne(2000);
                }
            }
            catch (InvalidOperationException) { if (closing || IsDisposed) return; Thread.Sleep(1000); }
            catch (Exception) { Thread.Sleep(1000); }
        }
    }

    string PhoneAsk(string ask)
    {
        string said = ""; string[] w = ask.Split(' '); if (w[0] == "change" && w.Length == 3) { bool ok = false; try { said = PhoneChange(w[1], Encoding.UTF8.GetString(Convert.FromBase64String(w[2])), out ok); } catch (Exception e) { said = e.Message; } return new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "done", ok }, { "said", said } }); }
        if (w[0] == "sound" && w.Length == 3) return new JavaScriptSerializer().Serialize(PhoneSound(w[1], Encoding.UTF8.GetString(Convert.FromBase64String(w[2])).Split(new[] { '\n' }, 3)));
        if (w[0] == "page" && w.Length == 2) return new JavaScriptSerializer { MaxJsonLength = 1 << 20 }.Serialize(PhonePage(w[1]));
        if (ask == "stop capture") { if (Capturing) StopCapture(); }
        else if (ask == "start capture") { if (Capturing) { } else if (session == null || session.Rec.Count == 0) said = session == null ? "Start a game on the PC first." : "The game's frames aren't being measured yet. Try again in a few seconds."; else ToggleCapture(); }
        else if (w[0] == "session" && w.Length == 3)
        {
            int val;
            if (int.TryParse(w[2], out val))
            {
                if (w[1] == "auto" && (val == 0 || val == 1)) SetAutoSession(val == 1);
                else if (w[1] == "min" && SessionMins.Contains(val)) SetSessionMin(val);
                else if (w[1] == "keep" && SessionKeeps.Contains(val)) SetSessionKeep(val);
                else if (w[1] == "notify" && (val == 0 || val == 1)) SetSessionNotify(val == 1);
            }
        }
        else if (w[0] == "stop") { if (speed.Running) speed.Stop(); if (firm.Running) firm.Stop("Stopped from the phone."); if (bench.Running) bench.Stop(); }
        else if (w[0] == "start" && w.Length > 1)
        {
            int secs = 0; said = PhoneBlock(w[1]);
            if (said == "" && w[1] == "checkup") { phoneCheckAt = DateTime.Now; RunChecks(); }
            else if (said == "" && w[1] == "score") { RunScore(); if (bench.Running) PhoneTold("Performance Score"); else said = scoreView.Note; }
            else if (said == "" && w[1] == "speed")
            {
                int site = netView.Site; if (site > 1) netView.Site = 0; RunSpeed(); netView.Site = site; SiteText(); if (speed.Running) PhoneTold("Speed Test"); else said = netView.Note;   // the sites that open a browser don't work from a phone
            }
            else if (said == "" && w[1] == "winsat") { RunWei(); if (!weiBusy) said = scoreView.WeiNote; }
            else if (said == "" && w[1] == "stability" && w.Length == 3 && int.TryParse(w[2], out secs) && FirmSecs.Contains(secs)) { GoFirm(secs, -1); PhoneTold("Stability Test"); }
            else if (said == "") said = "RevoScope doesn't know that test.";
        }
        return new JavaScriptSerializer { MaxJsonLength = 1 << 20 }.Serialize(PhoneState(said));
    }
    void PhoneTold(string test) { try { tray.ShowBalloonTip(8000, test + " started from your phone", "Open RevoScope to follow it or stop it.", ToolTipIcon.Info); } catch (Exception) { } }
    string PhoneBlock(string test)   // why this test can't start now
    {
        if (firm.Running || bench.Running || checkBusy || weiBusy || speed.Running) return "Another test is running on the PC. Wait until it's done.";
        if (test == "checkup") return ""; if (game != null) return "Close " + game.Name + " on the PC first.";
        if (running != null) return "A repair is running on the PC. Wait until it's done."; return test == "stability" && Chip == null ? "Windows doesn't describe this CPU." : "";
    }

    // ---- changes. The phone link has already checked that this phone may make them. The same limits as in this window, and nothing that needs administrator rights except behind Windows' own question
    static string PhoneRefuse(string name) { string n = Tasks.Plain(name).ToLowerInvariant(); return n == "explorer" ? "Ending it closes the taskbar and desktop. Do that on the PC." : n.StartsWith("revoscope") ? "That's RevoScope itself." : Tasks.Refuse(name); }
    string PhoneChange(string what, string id, out bool ok)
    {
        ok = false; string more = PhoneAct(what, id, ref ok); if (more != null) return more;
        if (what == "end")
        {
            string name = Tasks.Plain(id), no = PhoneRefuse(id), error; if (no != null) return no; List<int> ids = procs.Where(p => p.Name == id).Select(p => p.Pid).ToList(); if (ids.Count == 0) return name + " isn't running anymore.";
            List<int> denied = Tasks.End(id, ids, out error); procNudge.Set(); if (error != null) return error; if (denied.Count == ids.Count) return "Windows needs administrator rights to end " + name + ". You can do that on the PC, under Processes.";
            ok = true; PhoneDid(name + " was ended"); return denied.Count > 0 ? "Some parts of " + name + " are still running, because they need administrator rights." : "";
        }
        Boot b = phoneBoots.FirstOrDefault(x => x.Key == id); bool on = what == "boot-on"; if (b == null) return "That entry isn't there anymore. Open the list again."; if (b.Fixed) return "A Windows policy controls this one."; if (b.On == on) { ok = true; return ""; } if (changing) return "RevoScope is busy with another change on the PC.";
        string old = b.On ? "on" : "off", key = (b.Machine ? "M|" : "U|") + b.List + "|" + b.Entry; Action note = delegate { if (TestMode == 0) Note("Startup App", key, b.Name, on ? "Disabled to Enabled" : "Enabled to Disabled", old); phoneLists.Remove("boots"); PhoneDid(b.Name + (on ? " starts with Windows again" : " no longer starts with Windows")); };
        if (b.Machine) { Admin("Startup Apps", "--startup " + b.List + " " + (on ? "on" : "off") + " \"" + b.Entry + "\"", b.Name + " wasn't changed", note); return "This one is for everyone who uses the PC, so Windows asks for permission there. Approve it on the PC, then open this list again."; }
        int rc = Boots.Set(false, b.List, b.Entry, on); if (rc != 0) return new System.ComponentModel.Win32Exception(rc).Message; b.On = on; note(); procNudge.Set(); ok = true; return "";
    }
    void PhoneDid(string what) { try { tray.ShowBalloonTip(8000, what, "Changed from your phone.", ToolTipIcon.Info); } catch (Exception) { } }

    // ---- pages. They only show what the app already knows
    volatile int phoneProcsAt; bool phoneSpecs; bool PhoneWantsGpu { get { return phoneProcsAt != 0 && unchecked(Environment.TickCount - phoneProcsAt) < 8000; } }
    Dictionary<string, object> PhonePage(string name)
    {
        Dictionary<string, object> o = new Dictionary<string, object>();
        if (name != "procs" && name != "cores" && name != "specs") return PhoneListOf(name);
        if (name == "procs")
        {
            bool gpu = PhoneWantsGpu || view == 4 && showing; phoneProcsAt = Environment.TickCount | 1; double threads = Environment.ProcessorCount;
            o["gpu"] = gpu; o["list"] = procs.GroupBy(p => p.Name).Select(g => new { Key = g.Key, Name = g.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g.Key.Substring(0, g.Key.Length - 4) : g.Key, N = g.Count(), Cpu = g.Sum(p => p.Cpu) / threads * 100, Gpu = gpu ? g.Sum(p => gpuUse.ContainsKey(p.Pid) ? gpuUse[p.Pid] : 0) : 0, Mem = g.Sum(p => p.Mem) / 1048576.0 })
                .OrderByDescending(p => p.Cpu).ThenByDescending(p => p.Mem).Take(400).Select(p => new object[] { p.Name, p.N, Math.Round(p.Cpu, 1), Math.Round(p.Gpu, 1), Math.Round(p.Mem), p.Key, PhoneRefuse(p.Key) ?? "", Tasks.Warn(p.Key, p.N, game != null && string.Equals(Tasks.Plain(game.Exe), Tasks.Plain(p.Key), StringComparison.OrdinalIgnoreCase)) }).ToArray();
        }
        else if (name == "cores" && Chip != null)
        {
            CpuModel m = Chip; o["name"] = cpuView.CpuName ?? ""; o["use"] = Math.Round(m.Use, 1);
            o["groups"] = m.Clusters.Select(k => new Dictionary<string, object> { { "name", k.Name }, { "detail", k.Detail }, { "temp", k.Temp }, { "cores", k.C.OrderBy(c => c.Number).Select(c => new object[] { c.Number, Math.Round(c.Use, 1), Math.Round(c.Clock) }).ToArray() } }).ToArray();
        }
        else if (name == "specs")
        {
            if (specs == null && !phoneSpecs) { phoneSpecs = true; Thread t = new Thread(delegate() { List<SpecSection> l = null; try { l = Specs.Collect(); } catch (Exception) { } try { BeginInvoke((Action)delegate { phoneSpecs = false; if (l != null && specs == null) FillSpecs(l); }); } catch (InvalidOperationException) { } }) { IsBackground = true, Name = "phone specs" }; t.SetApartmentState(ApartmentState.MTA); t.Start(); }
            o["wait"] = specs == null; o["sections"] = specs == null ? new object[0] : specs.Select(s => (object)new Dictionary<string, object> { { "title", s.Title }, { "lines", s.Lines } }).ToArray();
        }
        return o;
    }

    static object[] Row(string name, string verdict, string detail, int level) { return new object[] { name, verdict, detail, level }; }   // level: 0 good, 1 worth a look, 2 bad, 3 nothing yet, 4 busy
    Dictionary<string, object> PhoneState(string said)
    {
        string run = firm.Running ? "stability" : bench.Running ? "score" : speed.Running ? "speed" : weiBusy ? "winsat" : checkBusy ? "checkup" : "", note = "", when = ""; double part = -1; SteadyRun r = firm.Now; ScoreResult sc = bench.Current; List<object[]> rows = new List<object[]>(); List<object> tests = new List<object>();
        Action<string, string> add = (id, sum) => { tests.Add(new Dictionary<string, object> { { "id", id }, { "summary", sum.Replace("\r\n", "\n") }, { "when", when }, { "rows", rows.ToArray() } }); rows = new List<object[]>(); when = ""; };

        if (checks != null) { if (phoneCheckAt.Year > 1) when = phoneCheckAt.ToString("g"); rows.AddRange(checks.OrderBy(c => c.State == 2 ? 0 : c.State == 1 ? 1 : 2).Select(c => Row(c.Name, c.Verdict, c.State == 0 || c.State == 4 ? "" : c.Found + (c.Todo == "" ? "" : "\n" + c.Todo), c.State == 0 ? 0 : c.State > 2 ? 3 : c.State))); }
        if (run == "checkup") note = checkNote.Text; add("checkup", checks == null || checkBusy ? "" : Checkup.Summary(checks));

        if (r != null)
        {
            if (!firm.Running) when = new DateTime(r.At, DateTimeKind.Utc).ToLocalTime().ToString("g"); foreach (CoreTest c in r.Cores) rows.Add(Row("Core " + c.Number, firm.Running || c.State != 0 ? Steady.Verdict(c) : "Not Tested", c.Why != "" ? c.Why : c.State == 0 ? "" : string.Join(", ", new[] { c.Clock > 0 ? (c.Clock / 1000).ToString("0.00") + " GHz" : "", c.Temp > 0 ? c.Temp.ToString("0") + " \u00B0C" : "" }.Where(x => x != "")), c.State == 2 ? 0 : c.State == 3 ? 2 : c.State == 1 ? 4 : 3));
            if (firm.Running) { CoreTest c = r.Cores.FirstOrDefault(x => x.State == 1); double left = firm.Left * r.Secs + (c == null ? 0 : r.Secs - c.Secs), all = (double)r.Secs * r.Cores.Count; part = Math.Max(0, Math.Min(1, 1 - left / all)); left /= 60; note = (c == null ? "Starting" : "Testing Core " + c.Number) + ", about " + (left < 1 ? "a minute" : left < 90 ? Math.Ceiling(left) + " minutes" : (left / 60).ToString("0.#") + " hours") + " left"; }
        }
        add("stability", r == null ? "" : Steady.Summary(r, firm.Running, Amd));

        if (sc != null)
        {
            if (!bench.Running) when = sc.When.ToString("g"); foreach (ScorePart p in sc.Parts) rows.Add(Row(p.Name, double.IsNaN(p.Points) ? bench.Running ? "Waiting" : "-" : p.Points.ToString("0"), p.Raw, double.IsNaN(p.Points) ? 3 : 0));
            if (bench.Running) { note = bench.Phase; part = sc.Parts.Count(p => p.Raw != "") / (double)Math.Max(1, sc.Parts.Count); }
        }
        add("score", sc == null || bench.Running || double.IsNaN(sc.Total) ? "" : "Score: " + sc.Total.ToString("0"));
        if (scoreView.Win == null && !phoneWei) { phoneWei = true; ThreadPool.QueueUserWorkItem(delegate { Wei x = null; try { x = Wei.Load(); } catch (Exception) { } if (x != null) try { BeginInvoke((Action)delegate { if (scoreView.Win == null) scoreView.Win = x; }); } catch (InvalidOperationException) { } }); }
        Wei win = scoreView.Win; if (run == "winsat") note = scoreView.WeiNote; string[] parts = { "Processor", "Memory", "Graphics", "Gaming Graphics", "Primary Hard Disk" };
        if (win != null) { if (win.When.Year > 2000) when = win.When.ToString("g"); for (int i = 0; i < 5; i++) { double v = win.All[i]; if (!double.IsNaN(v) && !(i == 3 && win.Fixed)) rows.Add(Row(parts[i], v.ToString("0.0"), "", 0)); } }
        add("winsat", run == "winsat" ? "" : scoreView.WeiNote != "" ? scoreView.WeiNote : win == null || double.IsNaN(win.Lowest) ? "" : "Score: " + win.Lowest.ToString("0.0") + ". The lowest part counts.");
        List<SpeedResult> past = netView.Past.ToList(); past.Reverse(); if (run == "speed") note = speed.Phase; SpeedResult done = past.FirstOrDefault(); add("speed", run == "speed" || done == null ? "" : "Download " + done.Down.ToString("0") + " Mbps, upload " + done.Up.ToString("0") + " Mbps, ping " + done.Ping.ToString("0") + " ms");
        Func<double, object> num = v => double.IsNaN(v) || double.IsInfinity(v) ? null : (object)Math.Round(v, 1);
        Dictionary<string, object> net2 = new Dictionary<string, object> { { "live", num(speed.Live) }, { "error", run == "speed" ? "" : speed.Error }, { "past", past.Take(15).Select(x => new Dictionary<string, object> { { "when", x.When.ToString("g") }, { "down", num(x.Down) }, { "up", num(x.Up) }, { "ping", num(x.Ping) }, { "added", num(x.Added) }, { "grade", x.Grade }, { "mb", num(x.MB) }, { "server", x.Server } }).ToArray() } };
        Dictionary<string, object> cap = new Dictionary<string, object> { { "on", Capturing }, { "can", session != null && session.Rec.Count > 0 }, { "secs", Capturing && session != null ? Math.Max(0, (int)((session.Rec.Now - captureFrom) / 1000)) : 0 }, { "auto", Setting("AutoSession", 1) == 1 }, { "min", Setting("SessionMinMins", 2) }, { "keep", Setting("SessionKeep", 0) }, { "notify", Setting("SessionNotify", 1) == 1 } };
        return new Dictionary<string, object> { { "speed", net2 }, { "capture", cap }, { "run", run }, { "note", note }, { "part", part }, { "said", said }, { "game", game == null ? "" : game.Name }, { "cores", Chip == null ? 0 : Chip.Cores.Count }, { "tests", tests } };
    }
}
