// RevoScope - the phone's Display and Mouse pages. The link has checked that this phone may change things.
// Runs on the phone's own thread, because monitors and mice take their time. A new refresh rate goes back by itself after 15 seconds unless the phone says keep, and the PC counts, not the phone.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

partial class Form1
{
    public static bool TestGame; bool Gaming { get { return game != null || TestGame; } }   // TestGame: test mode only
    class GearLevel { public double Bright, Contrast; public int At; }
    readonly object gear = new object(); readonly Dictionary<string, GearLevel> gearLevels = new Dictionary<string, GearLevel>(); readonly Dictionary<string, int[]> gearRates = new Dictionary<string, int[]>();
    Monitors.Kept gearKept; string gearPath, gearName, gearFrom, gearOld; int gearTo; DateTime gearEnds; Timer gearTimer; Mouse2 gearMouse; MouseState gearState; int gearMouseAt; bool gearApp;
    Keyboard2 gearKbd; KeyboardState gearKbdState; int gearKbdAt;

    string PhoneGear(string ask)
    {
        string[] w = ask.Split(' '); if (w.Length != 3) return null; string[] p = Encoding.UTF8.GetString(Convert.FromBase64String(w[2])).Split(new[] { '\n' }, 2); int n = int.Parse(p[0]);
        lock (gear) { Dictionary<string, object> o; try { o = w[0] == "display" ? PhoneDisplay(w[1], n, p[1]) : w[0] == "keyboard" ? PhoneKeyboard(w[1], n, p[1]) : PhoneMouse(w[1], n, p[1]); } catch (Exception e) { o = w[0] == "display" ? PhoneDisplay("state", -1, "") : w[0] == "keyboard" ? PhoneKeyboard("state", -1, "") : PhoneMouse("state", -1, ""); o["said"] = e.Message; } return new JavaScriptSerializer().Serialize(o); }
    }

    // ---- monitors
    Dictionary<string, object> PhoneDisplay(string what, int n, string id)
    {
        string said = ""; Monitor2 x = what == "state" || what == "keep" || what == "back" ? null : Monitors.List().FirstOrDefault(y => y.Path == id);
        if (what == "keep") { if (gearKept == null) said = "The time was up, so the old refresh rate is back."; else { Monitors.SaveNow(); string a = gearPath, b = gearName, c = gearFrom, d = gearOld; int hz = gearTo; Later2(delegate { MonNote("mode|" + a, b + " picture", c + " to " + HzWord(hz) + ", from the phone", d); }); GearForget(); } }
        else if (what == "back") GearBack();
        else if (what != "state" && x == null) said = "That monitor isn't connected anymore.";
        else if (what == "brightness" || what == "contrast") { bool light = what == "brightness"; if (n < 0 || n > 100) said = "That isn't a level."; else if (!Monitors.Write(x.Gdi, light ? Monitors.Brightness : Monitors.Contrast, n / 100.0)) said = "The monitor didn't take that. Some lock it in HDR or in certain picture modes."; else { GearLevel l = GearRead(x); if (light) l.Bright = n / 100.0; else l.Contrast = n / 100.0; } }
        else if ((what == "hdr" || what == "hz") && Gaming) said = "A game is running, so this waits until it's closed. It could minimize or crash the game.";
        else if ((what == "hdr" || what == "hz") && monAsking) said = "The PC is waiting for an answer about a new picture. Answer that first.";
        else if (what == "hdr")
        {
            bool on = n == 1; if (gearKept != null) said = "Keep the new refresh rate first, or go back."; else if (!x.HdrCan) said = "This monitor has no HDR."; else if (x.HdrOn != on) { Monitors.SetHdr(x, on); for (int i = 0; i < 12 && Monitors.List().Any(y => y.Path == id && y.HdrOn != on); i++) Thread.Sleep(200); Later2(delegate { MonNote("hdr|" + id, x.Name + " HDR", (on ? "Off to On" : "On to Off") + ", from the phone", on ? "0" : "1"); }); }
        }
        else if (what == "hz")
        {
            if (gearKept != null && gearPath != id) said = "Keep the change on " + gearName + " first, or go back."; else if (!GearRates(x).Contains(n)) said = "This monitor doesn't offer that."; else if (x.Hz != n)
            {
                Monitors.Kept k = gearKept ?? Monitors.Keep(); bool first = gearKept == null; try { Monitors.Try(x, x.W, x.H, n, x.Turn); } catch (Exception) { if (first) Monitors.Back(k); throw; }
                if (first) { gearKept = k; gearPath = id; gearName = x.Name; gearFrom = HzWord(x.Hz); gearOld = x.W + "," + x.H + "," + x.Hz + "," + x.Turn; } gearTo = n; gearEnds = DateTime.UtcNow.AddSeconds(KeepDialog.Seconds); if (gearTimer != null) gearTimer.Dispose(); gearTimer = new Timer(delegate { lock (gear) if (gearKept != null && DateTime.UtcNow >= gearEnds.AddMilliseconds(-200)) GearBack(); }, null, KeepDialog.Seconds * 1000, Timeout.Infinite);
            }
        }
        List<object> l2 = new List<object>(); foreach (Monitor2 m in Monitors.List()) { GearLevel v = GearRead(m); l2.Add(new Dictionary<string, object> { { "id", m.Path }, { "name", m.Name }, { "main", m.Main }, { "w", m.W }, { "h", m.H }, { "hz", m.Hz }, { "rates", GearRates(m) }, { "hdr", m.HdrOn }, { "hdrcan", m.HdrCan }, { "bright", v.Bright < 0 ? -1 : (int)Math.Round(v.Bright * 100) }, { "contrast", v.Contrast < 0 ? -1 : (int)Math.Round(v.Contrast * 100) } }); }
        return new Dictionary<string, object> { { "said", said }, { "monitors", l2 }, { "left", gearKept == null ? 0 : Math.Max(1, (int)Math.Ceiling((gearEnds - DateTime.UtcNow).TotalSeconds)) }, { "waits", gearKept == null ? "" : gearName + " runs at " + HzWord(gearTo) + " now, before it was " + gearFrom + "." } };
    }
    int[] GearRates(Monitor2 m) { string k = m.Path + m.W + "x" + m.H + "t" + m.Turn; int[] r; if (!gearRates.TryGetValue(k, out r)) gearRates[k] = r = Monitors.Modes(m).Where(m.Same).Select(y => y.Hz).Distinct().ToArray(); return r; }
    GearLevel GearRead(Monitor2 m)   // over the cable, so not every time the phone asks
    {
        GearLevel v; int now = Environment.TickCount; if (gearLevels.TryGetValue(m.Path, out v) && unchecked(now - v.At) < (v.Bright < 0 && v.Contrast < 0 ? 60000 : 10000)) return v; gearLevels[m.Path] = v = new GearLevel { Bright = Monitors.Read(m.Gdi, Monitors.Brightness), Contrast = Monitors.Read(m.Gdi, Monitors.Contrast), At = Environment.TickCount }; return v;
    }
    void GearForget() { gearKept = null; if (gearTimer != null) { gearTimer.Dispose(); gearTimer = null; } }
    void GearBack() { lock (gear) { Monitors.Kept k = gearKept; if (k == null) return; GearForget(); try { Monitors.Back(k); } catch (Exception) { } } }   // also when RevoScope closes

    // ---- the mouse
    Dictionary<string, object> PhoneMouse(string what, int n, string id)
    {
        lock (mouseOwn) { string said = ""; if (what != "state" || gearMouse == null || gearState == null || unchecked(Environment.TickCount - gearMouseAt) > 6000) GearMouseRead(); Mouse2 m = gearMouse; MouseState s = gearState;
        if (what != "state")
        {
            if (m == null) said = "No supported mouse is connected to the PC."; else if (s == null) said = "The mouse is asleep or off. Move it and try again.";
            else if (what == "dpi") { if (n < m.Low || n > m.Highest) said = "This mouse goes from " + m.Low + " to " + m.Highest + " DPI."; else if (n != s.Dpi) { if (m.SetDpi(n)) Later2(delegate { MouseNote("dpi|" + m.Name, m.Name + " DPI", s.Dpi, n, ""); }); else said = GearNo; } }
            else if (what == "rate") { if (!m.SupportedRates.Contains(n)) said = "This mouse doesn't offer that."; else if (n != s.Hz) { if (m.SetRate(n)) GearNote("rate|" + m.Name, m.Name + " polling rate", (s.Hz == 0 ? "Unknown" : s.Hz + " Hz") + " to " + n + " Hz", s.Hz == 0 ? null : s.Hz.ToString()); else said = GearNo; } }
            else if (!m.CanStages) said = "DPI button steps aren't edited here for this mouse.";
            else
            {
                List<int> l = new List<int>(); foreach (string t in id.Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries)) { int v; l.Add(int.TryParse(t, out v) ? v : -1); }
                if (l.Count < 1 || l.Count > Mouse2.MostStages || l.Any(v => v < m.Low || v > m.Highest)) said = "Type 1 to " + Mouse2.MostStages + " steps from " + m.Low + " to " + m.Highest + ", with commas between them.";
                else if (!l.SequenceEqual(s.Stages)) { if (m.SetStages(l, Enumerable.Range(1, l.Count).ToList(), Math.Max(0, l.IndexOf(s.Dpi)))) GearNote("steps|" + m.Name, m.Name + " DPI button", (s.Stages.Count == 0 ? "Unknown" : string.Join(", ", s.Stages)) + " to " + string.Join(", ", l), s.Stages.Count == 0 ? null : MouseWrite(s.Stages, s.Numbers, s.Stage)); else said = GearNo; }
            }
            if (m != null) { MouseState t = m.Read(); if (t != null) gearState = t; gearMouseAt = Environment.TickCount; if (said == "" && t != null) GuardMine(m); }
        }
        if (said == "" && guardOver != "") said = "Another app changed the mouse: " + guardOver + "."; m = gearMouse; s = gearState; return new Dictionary<string, object> { { "said", said }, { "name", m == null ? "" : m.Name }, { "wired", m != null && m.Wired }, { "app", gearApp }, { "awake", s != null }, { "dpi", s == null ? 0 : s.Dpi }, { "hz", s == null ? 0 : s.Hz }, { "low", m == null ? Mouse2.Lowest : m.Low }, { "high", m == null ? 0 : m.Highest }, { "rates", m == null ? Mouse2.Rates : m.SupportedRates }, { "canSteps", m != null && m.CanStages }, { "steps", s == null ? new int[0] : s.Stages.ToArray() } }; }
    }
    const string GearNo = "The mouse didn't take that. Move it to wake it up and try again.";
    void GearNote(string id, string name, string what, string old) { Later2(delegate { if (TestMode == 0) Note("Mouse", id, name, what + ", from the phone", old); }); }
    void GearMouseRead() { gearMouse = Mouse2.Find().FirstOrDefault(); gearState = gearMouse == null ? null : gearMouse.Read(); gearMouseAt = Environment.TickCount; gearApp = false; try { foreach (Process p in Process.GetProcesses()) using (p) { string n = p.ProcessName; if (n == "RazerAppEngine" || n == "lghub_agent" || n.StartsWith("SteelSeries") || n.StartsWith("ArmouryCrate")) { gearApp = true; break; } } } catch (Exception) { } }

    // ---- keyboard
    Dictionary<string, object> PhoneKeyboard(string what, int n, string id)
    {
        string said = "";
        if (what != "state" || gearKbd == null || gearKbdState == null || unchecked(Environment.TickCount - gearKbdAt) > 6000)
        {
            gearKbd = Keyboard2.Find().FirstOrDefault();
            gearKbdState = gearKbd == null ? null : gearKbd.Read();
            gearKbdAt = Environment.TickCount;
        }
        Keyboard2 k = gearKbd; KeyboardState s = gearKbdState;
        if (what != "state")
        {
            if (k == null) said = "No supported keyboard is connected to the PC.";
            else if (s == null) said = "The keyboard didn't answer. Wake it up and try again.";
            else if (what == "rate") { if (!k.SupportedRates.Contains(n)) said = "This keyboard doesn't offer that rate."; else if (!k.SetRate(n)) said = "The keyboard didn't take that change."; else Later2(delegate { if (TestMode == 0) Note("Keyboard", "rate|" + k.Name, k.Name + " polling rate", (s.Hz == 0 ? "Unknown" : s.Hz + " Hz") + " to " + n + " Hz, from the phone", s.Hz == 0 ? null : s.Hz.ToString()); }); }
            else if (what == "fn") { if (!k.CanFnLock) said = "Fn-lock isn't supported on this keyboard."; else { bool to = n > 0; if (!k.SetFnLock(to)) said = "The keyboard didn't take that change."; else if (s.FnLock.HasValue) Later2(delegate { if (TestMode == 0) Note("Keyboard", "fn|" + k.Name, k.Name + " Fn-key lock", (s.FnLock.Value ? "On" : "Off") + " to " + (to ? "On" : "Off") + ", from the phone", s.FnLock.Value ? "1" : "0"); }); } }
            else if (what == "light") { if (!k.CanBrightness) said = "Lighting isn't supported on this keyboard."; else { int to = Math.Max(0, Math.Min(100, n)); if (!k.SetBrightness(to)) said = "The keyboard didn't take that change."; else if (s.Brightness >= 0) Later2(delegate { if (TestMode == 0) Note("Keyboard", "light|" + k.Name, k.Name + " lighting", s.Brightness + "% to " + to + "%, from the phone", s.Brightness.ToString()); }); } }
            if (k != null) { KeyboardState t = k.Read(); if (t != null) gearKbdState = t; gearKbdAt = Environment.TickCount; }
        }
        k = gearKbd; s = gearKbdState;
        return new Dictionary<string, object>
        {
            { "said", said },
            { "name", k == null ? "" : k.Name },
            { "wired", k != null && k.Wired },
            { "awake", s != null },
            { "rates", k == null ? new int[0] : k.SupportedRates },
            { "hz", s == null ? 0 : s.Hz },
            { "canFn", k != null && k.CanFnLock },
            { "fn", s != null && s.FnLock == true },
            { "canLight", k != null && k.CanBrightness },
            { "lightToggle", k != null && k.BrightnessToggleOnly },
            { "light", s == null ? -1 : s.Brightness }
        };
    }
}
