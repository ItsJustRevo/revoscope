// RevoScope - more changes a phone can make: undo, tweaks, power plans, the part of the cleanup that needs no permission, and lock, sleep, restart, shut down.
// Whatever needs administrator rights is listed, but has to be done on the PC. The phone link has checked the fingerprint signature before anything here runs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

partial class Form1
{
    [DllImport("user32.dll", SetLastError = true)] static extern bool LockWorkStation();
    const string OnPc = "This one needs Windows' permission, so do it in RevoScope on the PC.";

    static bool PhoneCanUndo(Change c) { return Can(c) && (c.Kind == "Tweak" && c.Id != "hags" || c.Kind == "Power Plan" || c.Kind == "Startup App" && !(c.Id ?? "").StartsWith("M|") || c.Kind == "Cool and Quiet" || c.Kind == "App Graphics"); }

    // the same lines as in PhoneLists.cs, and three more: what the change is aimed at, which change, and the words on its button
    Dictionary<string, object> PhoneActs(string name)
    {
        if (name == "clean") return PhoneLoad(name, 30, () => { Spot[] l = Cleaner.Spots(); foreach (Spot s in l) if (!s.Admin) Cleaner.Measure(s); return l.OrderBy(s => s.Admin).ToList(); }, l => l.Select(s => new object[] { s.Name, s.About, s.Admin ? "On the PC" : Cleaner.Big(s.Size), s.Admin ? 3 : 5,
            Lines(s.About + ".", s.Admin ? OnPc : s.Files.ToString("#,0") + " files, " + Cleaner.Big(s.Size) + ". Files in use are skipped. What's cleaned up can't be brought back."), 0, s.Id, s.Admin || s.Size <= 0 ? "" : "clean", "Clean Up" }));
        List<object[]> r = new List<object[]>();
        if (name == "undo")
        {
            Changes.Load(); DateTime t; foreach (Change c in Changes.All.Take(300)) { bool can = PhoneCanUndo(c); r.Add(new object[] { c.Name, Dots(c.What, DateTime.TryParse(c.When, out t) ? t.ToString("g") : c.When), c.Undone ? "Undone" : can ? "Can undo" : c.Old == null ? "Not possible" : "On the PC", can ? 0 : 3,
                Lines("Kind: " + c.Kind, "Change: " + c.What, c.Undone ? "It's already undone." : can ? "Undo puts it back to how it was before." : c.Old == null ? "This can't be undone." : "Undo this one in RevoScope on the PC."), can ? 1 : 2, c.Key, can ? "undo" : "", "Undo" }); }
        }
        else if (name == "tweaks")
        {
            foreach (Tweak w in Tweaks.Sample())
            {
                string status = w.Status ?? (w.ReadOnly ? (w.On == null ? "Unknown" : w.On.Value ? "Enabled" : "Disabled") : (w.On == null ? "Default" : w.On.Value ? "On" : "Off"));
                int lvl = w.On == true ? 0 : (w.Status == "Recommended" || (w.ReadOnly && w.On == false) ? 1 : 3);
                string note = w.ReadOnly ? "Change this setting in your motherboard BIOS." : w.Admin ? OnPc : "";
                string act = w.Admin || w.ReadOnly ? "" : w.On == true ? "tweak-off" : "tweak-on";
                int grp = w.Id == "igpu" && w.On != true ? 5 : 1;
                r.Add(new object[] { w.Name, w.About, status, lvl, Lines(w.About + ".", "Takes effect: " + w.When.ToLowerInvariant(), w.On == null && !w.ReadOnly ? "Never changed on this PC, so Windows decides." : "", note), grp, w.Id, act, w.On == true ? "Turn Off" : "Turn On" });
            }
            List<GpuInfo> gpus = AppGpu.Adapters();
            foreach (AppGpuEntry e in AppGpu.List())
            {
                string gpuText = AppGpu.GpuLabel(e, gpus);
                string shortGpu = e.Missing ? "Missing" : e.GpuPref == 2 ? "High perf" : e.GpuPref == 1 ? "Power save" : e.GpuPref == 1073741824 ? "Specific GPU" : "Default";
                string winText = e.Windowed == null ? "Global" : e.Windowed.Value ? "On" : "Off";
                string hdrText = e.AutoHdr == null ? "Global" : e.AutoHdr.Value ? "On" : "Off";
                r.Add(new object[] { e.Name, Dots(gpuText, e.Missing ? "file missing" : ""), shortGpu, e.Missing ? 1 : 5,
                    Lines("GPU: " + gpuText, "Optimizations for windowed games: " + winText, "Auto HDR: " + hdrText, "App: " + e.Key, e.Missing ? "The file is missing." : "", "Edit or remove per-app graphics rules in RevoScope on the PC."), 4, e.Key, "", "" });
            }
            Guid now = Plans.Active(); foreach (KeyValuePair<Guid, string> p in Plans.All()) r.Add(new object[] { p.Value, "Power plan", p.Key == now ? "In use" : "", p.Key == now ? 0 : 3, p.Key == now ? "Windows uses this power plan now." : "Switches Windows to this power plan right away.", 2, p.Key.ToString(), p.Key == now ? "" : "plan", "Use" });
        }
        else   // power
        {
            string open = (game != null ? "\n" + game.Name + " is running and would close." : "") + "\nPrograms with unsaved work can hold this up until someone answers them on the PC. The phone can't turn the PC on again.";
            r.Add(new object[] { "Lock", "Shows the sign-in screen. Everything keeps running", "", 5, "Shows the sign-in screen. Everything keeps running, and this app stays connected.", 0, "lock", "power", "Lock" });
            r.Add(new object[] { "Sleep", "Low power. Your programs stay open", "", 5, "The PC goes to sleep with your programs open. This app can't reach it or wake it until someone uses the PC.", 0, "sleep", "power", "Sleep" });
            r.Add(new object[] { "Restart", "Closes everything and starts Windows again", "", 5, "Closes everything and starts Windows again. Save your work first." + open.Replace(" The phone can't turn the PC on again.", " After it, someone has to sign in on the PC before the pages that need RevoScope work again."), 0, "restart", "power", "Restart" });
            r.Add(new object[] { "Shut Down", "Closes everything and turns the PC off", "", 5, "Closes everything and turns the PC off. Save your work first." + open, 0, "off", "power", "Shut Down" });
        }
        return new Dictionary<string, object> { { "wait", false }, { "note", "" }, { "rows", r.ToArray() } };
    }

    static string Why(int rc) { return new System.ComponentModel.Win32Exception(rc).Message; }
    // null when the change isn't one of these
    string PhoneAct(string what, string id, ref bool ok)
    {
        int rc; if (what == "undo")
        {
            Changes.Load(); Change c = Changes.All.FirstOrDefault(x => x.Key == id); if (c == null) return "That change isn't in the list anymore."; if (c.Undone) { ok = true; return "It was already undone."; } if (!PhoneCanUndo(c)) return "Undo this one in RevoScope on the PC."; string[] p = (c.Id ?? "").Split(new[] { '|' }, 3);
            if (c.Kind == "Tweak") rc = Tweaks.Restore(c.Id, c.Old); else if (c.Kind == "Power Plan") rc = Plans.Use(new Guid(c.Old)); else if (c.Kind == "Startup App") rc = p.Length < 3 ? 87 : Boots.Set(false, p[1], p[2], c.Old == "on"); else if (c.Kind == "App Graphics") rc = AppGpu.Restore(c.Id, c.Old); else { if (Radeon.Card == null) rc = 2; else { Radeon.Card.Put(c.Old); rc = 0; } }
            if (rc != 0) return Why(rc); c.Undone = true; Changes.Save(); if (view == 18) ShowUndo(); if (view == 16) LoadTweaks(); phoneLists.Remove("boots"); procNudge.Set(); ok = true; PhoneDid(c.Name + " was put back"); return "";
        }
        if (what == "tweak-on" || what == "tweak-off")
        {
            bool on = what == "tweak-on"; Tweak w = Tweaks.Sample().FirstOrDefault(x => x.Id == id); if (w == null) return "RevoScope doesn't know that setting."; if (w.ReadOnly) return "Change this setting in your motherboard BIOS."; if (w.Admin) return OnPc; if (w.On == on) { ok = true; return ""; } string raw = Tweaks.Raw(id); rc = Tweaks.Set(id, on); if (rc != 0) return Why(rc);
            Note("Tweak", id, w.Name, (w.On == null ? "Default" : w.On.Value ? "On" : "Off") + " to " + (on ? "On" : "Off"), raw); if (view == 16) LoadTweaks(); ok = true; PhoneDid(w.Name + " is " + (on ? "on" : "off")); return w.When == "Right away" ? "" : "Takes effect: " + w.When.ToLowerInvariant() + ".";
        }
        if (what == "plan")
        {
            Guid g, was = Plans.Active(); List<KeyValuePair<Guid, string>> all = Plans.All(); if (!Guid.TryParse(id, out g) || !all.Any(p => p.Key == g)) return "That power plan isn't there anymore."; if (g == was) { ok = true; return ""; } rc = Plans.Use(g); if (rc != 0) return Why(rc);
            Func<Guid, string> name = x => all.Where(p => p.Key == x).Select(p => p.Value).FirstOrDefault() ?? "Another plan"; if (view == 16) LoadTweaks(); if (was != Guid.Empty) Note("Power Plan", "plan", "Power Plan", name(was) + " to " + name(g), was.ToString()); ok = true; PhoneDid("Power plan: " + name(g)); return "";
        }
        if (what == "clean")
        {
            Spot s = Cleaner.Spots().FirstOrDefault(x => x.Id == id); if (s == null) return "RevoScope doesn't know that place."; if (s.Admin) return OnPc; if (cleaning) return "The PC is already cleaning up."; if (running != null) return "A repair is running on the PC. Wait until it's done."; if (id == "shaders" && game != null) return "Close " + game.Name + " first.";
            cleaning = true; new Thread(delegate()
            {
                long sum = 0; string bad = ""; try { Cleaner.Clean(new[] { id }, false, delegate(string l) { string[] f = l.Trim().Split('\t'); long n; if (f.Length == 3 && long.TryParse(f[1], out n)) sum += n; }); } catch (Exception e) { bad = e.Message; }
                try { BeginInvoke((Action)delegate { cleaning = false; phoneLists.Remove("clean"); if (bad == "") Note("Cleanup", id, s.Name, "Freed " + Cleaner.Big(sum), null); PhoneDid(bad == "" ? s.Name + ": freed " + Cleaner.Big(sum) : s.Name + " wasn't cleaned up: " + bad); if (view == 14) ShowSpots(); }); } catch (InvalidOperationException) { cleaning = false; }
            }) { IsBackground = true, Name = "phone cleanup" }.Start(); ok = true; return "The PC is cleaning up now and shows how much it freed. It's also listed under Undo Changes.";
        }
        if (what == "power")
        {
            if (id != "lock" && id != "sleep" && id != "restart" && id != "off") return "RevoScope doesn't know that.";
            if (id != "lock") { if (running != null) return "A repair is running on the PC. Wait until it's done."; if (cleaning) return "The PC is cleaning up. Try again in a moment."; if (firm.Running || bench.Running || weiBusy) return "A test is running on the PC. Stop it first."; }
            string file = Path.Combine(Environment.SystemDirectory, "shutdown.exe"); if (id != "lock") PhoneDid(id == "sleep" ? "Going to sleep" : id == "restart" ? "Restarting" : "Shutting down");
            new Thread(delegate()   // the answer goes out to the phone first
            {
                Thread.Sleep(id == "lock" ? 300 : 5000); try { if (id == "lock") LockWorkStation(); else if (id == "sleep") Application.SetSuspendState(PowerState.Suspend, false, false); else using (Process.Start(new ProcessStartInfo(file, (id == "restart" ? "/r" : "/s") + " /t 0") { UseShellExecute = false, CreateNoWindow = true })) { } } catch (Exception) { }   // without /f, so nothing is forced to close
            }) { IsBackground = true, Name = "phone power" }.Start(); ok = true; return id == "lock" ? "" : id == "sleep" ? "The PC goes to sleep in 5 seconds." : id == "restart" ? "The PC restarts in 5 seconds." : "The PC shuts down in 5 seconds.";
        }
        return null;
    }
}
