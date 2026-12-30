// RevoScope - keeps an eye on the mouse settings chosen here: sets a game profile's own ones after the game started, the normal ones after it closed,
// and notices when another app, such as Razer Synapse with its own profiles, changes them. What happens then is the person's choice.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// mouse settings to keep. 0 or null: not our business
class MouseHold
{
    public int Dpi, Hz; public List<int> Steps, Numbers, Seen;   // Seen: the button's steps when this was set, to tell the DPI button from another app
    public static MouseHold Of(MouseState s) { return new MouseHold { Dpi = s.Dpi, Hz = s.Hz, Steps = s.Stages.Count == 0 ? null : s.Stages.ToList(), Numbers = s.Numbers.ToList(), Seen = s.Stages.ToList() }; }
    public static List<int> List(string t)   // null: not a list of steps
    {
        List<int> l = new List<int>(); foreach (string w in (t ?? "").Split(new[] { ',', ' ', '/', ';' }, StringSplitOptions.RemoveEmptyEntries)) { int v; if (!int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out v)) return null; l.Add(v); } return l;
    }
    public string Text { get { return Dpi + ";" + Hz + ";" + (Steps == null ? "" : string.Join(",", Steps)) + ";" + (Numbers == null ? "" : string.Join(",", Numbers)); } }
    public static MouseHold Read(string t) { string[] p = (t ?? "").Split(';'); int d, h; if (p.Length != 4 || !int.TryParse(p[0], out d) || !int.TryParse(p[1], out h)) return null; List<int> s = List(p[2]), n = List(p[3]); return new MouseHold { Dpi = d, Hz = h, Steps = s == null || s.Count == 0 ? null : s, Numbers = n, Seen = s }; }
    static bool Same(List<int> a, List<int> b) { return a != null && b != null && a.SequenceEqual(b); }
    public string Off(MouseState s)   // what is different, or nothing
    {
        List<string> l = new List<string>(); bool button = s.Stages.Count > 1 && s.Stages.Contains(s.Dpi) && Same(s.Stages, Steps ?? Seen);   // the DPI button only moves between the steps
        if (Dpi > 0 && s.Dpi != Dpi && !button) l.Add(s.Dpi + " DPI instead of " + Dpi); if (Hz > 0 && s.Hz > 0 && s.Hz != Hz) l.Add(s.Hz + " Hz instead of " + Hz); if (Steps != null && !Same(s.Stages, Steps)) l.Add("DPI button " + (s.Stages.Count == 0 ? "unknown" : string.Join(", ", s.Stages)) + " instead of " + string.Join(", ", Steps)); return string.Join(". ", l);
    }
    public bool Apply(Mouse2 m)   // the DPI last, because new steps bring their own
    {
        MouseState s = m.Read(); if (s == null) return false; bool ok = true;
        if (Steps != null && m.CanStages && !Same(s.Stages, Steps)) ok &= m.SetStages(Steps, Numbers != null && Numbers.Count == Steps.Count ? Numbers : Enumerable.Range(1, Steps.Count).ToList(), Math.Max(0, Steps.IndexOf(Dpi))); if (Hz > 0 && m.SupportedRates.Contains(Hz) && s.Hz != Hz) ok &= m.SetRate(Hz); if (Dpi > 0) { s = m.Read(); if (s == null) return false; if (s.Dpi != Dpi) ok &= m.SetDpi(Dpi); } return ok;
    }
    public static void PutBack(string t) { MouseHold h = Read(t); if (h == null) return; try { Mouse2 m = Mouse2.Find().FirstOrDefault(); if (m != null) h.Apply(m); } catch (Exception) { } }
}

partial class Form1
{
    readonly object mouseOwn = new object(); MouseHold mouseHome, mouseHeld; Profile guardProfile; Mouse2 guardMouse; Thread guardThread; volatile bool guardStop; int guardWas, guardSwitch, guardNext, guardStage, guardPuts, guardLook, guardPref; bool guardSlept, mouseTip; string guardSig = "", guardGame = ""; volatile string guardOver = "";
    public static string MouseHomeText; int guardTestPid; readonly List<string> guardSaid = new List<string>();   // the last two are for test mode
    static readonly string[] GuardWays = { "Tell Me", "Put Mine Back and Tell Me", "Put Mine Back Quietly", "Do Nothing" };
    readonly SoundCard guardCard = new SoundCard { Title = "When Another App Changes the Mouse" }; readonly Pick guardPick = new Pick(); readonly Button guardMine = new Button(), guardTheirs = new Button();
    static int Q(int ms) { return TestMode == 0 ? ms : ms / 4; }   // tests don't wait as long

    void BuildGuard()
    {
        mouseHome = MouseHold.Read(SoundSaved("MouseHome")); if (TestMode != 0) mouseHome = null; MouseHomeText = mouseHome == null ? null : mouseHome.Text; guardPref = Math.Max(0, Math.Min(3, Setting("MouseGuard", 0))); Drop(guardPick, "When another app changes the mouse", GuardWays, Skin.S(100)); guardPick.AutoSize = false; guardPick.TextAlign = ContentAlignment.MiddleLeft; guardPick.SelectedIndex = guardPref;
        guardPick.SelectedIndexChanged += delegate { guardPref = guardPick.SelectedIndex; if (TestMode == 0) Remember("MouseGuard", guardPref); GuardReset(); GuardShow(); }; Flat(guardMine); Flat(guardTheirs); guardMine.Text = "Put Mine Back"; guardTheirs.Text = "Keep It This Way"; guardMine.Click += delegate { GuardAnswer(true); }; guardTheirs.Click += delegate { GuardAnswer(false); };
        guardCard.Lines.Add(new KeyValuePair<int, string>(SoundY(0), "Then")); guardCard.Controls.AddRange(new Control[] { guardPick, guardMine, guardTheirs }); mousePanel.Controls.Add(guardCard); tray.BalloonTipClicked += delegate { if (mouseTip) { mouseTip = false; Reveal(); SetView(26); } }; tray.BalloonTipClosed += delegate { mouseTip = false; }; GuardShow(); if (TestMode == 0) GuardRun();
    }
    void GuardRun() { guardSwitch = guardLook = Environment.TickCount; guardThread = new Thread(delegate() { while (!guardStop && !closing) { Thread.Sleep(Q(1000)); try { GuardStep(); } catch (Exception) { } } }) { IsBackground = true, Name = "mouse guard", Priority = ThreadPriority.BelowNormal }; guardThread.Start(); }
    void GuardLayout(int left, int top, int w) { guardCard.SetBounds(left, top, w, Skin.S(144)); int x = Skin.S(112), row = Skin.S(30), a = Math.Min(Skin.S(250), w / 3); guardPick.SetBounds(x, SoundY(0), a, row); guardMine.SetBounds(x + a + Skin.S(10), SoundY(0), Skin.S(130), row); guardTheirs.SetBounds(x + a + Skin.S(148), SoundY(0), Skin.S(150), row); }
    void GuardShow()
    {
        string over = guardOver; guardMine.Visible = guardTheirs.Visible = over != ""; MouseHold h = mouseHeld ?? mouseHome; Profile p = guardProfile;
        guardCard.Say(over != "" ? "Right now: " + over + ". " + GuardWho() : h == null ? "Change something above and RevoScope remembers it as yours. Then it notices when another app changes it." : p != null ? p.Name + "'s profile is on. Your normal settings come back when the game closes." : "Yours: " + h.Dpi + " DPI, " + h.Hz + " Hz" + (h.Steps == null ? "" : ", DPI button " + string.Join(", ", h.Steps)) + ". A game can have its own in Game Profiles, on the Gaming page.", over != "");
    }
    string GuardWho() { bool razer = false, logi = false, steel = false, asus = false; try { foreach (Process p in Process.GetProcesses()) using (p) { string n = p.ProcessName; if (n == "RazerAppEngine") razer = true; else if (n == "lghub_agent") logi = true; else if (n.StartsWith("SteelSeries")) steel = true; else if (n.StartsWith("ArmouryCrate")) asus = true; } } catch (Exception) { } return razer ? "Most likely Razer Synapse, which has profiles of its own." : logi ? "Most likely Logitech G HUB, which has profiles of its own." : steel ? "Most likely SteelSeries GG, which has profiles of its own." : asus ? "Most likely ASUS Armoury Crate, which has profiles of its own." : "Most likely another mouse app."; }
    void GuardTell(string head, string text) { lock (guardSaid) guardSaid.Add(head + ": " + text); Later2(delegate { if (TestMode == 0) try { mouseTip = true; tray.ShowBalloonTip(10000, head, text, ToolTipIcon.Warning); } catch (Exception) { } if (view == 26) { GuardShow(); MouseLook(); } }); }
    void GuardReset() { guardSig = ""; guardOver = ""; guardPuts = 0; }

    // ---- what counts as yours. Call these inside lock (mouseOwn)
    void GuardHome(MouseState s) { mouseHome = MouseHold.Of(s); MouseHomeText = mouseHome.Text; SoundSave("MouseHome", MouseHomeText); }
    void GuardMine(Mouse2 m)   // the person changed something here or on the phone. During a game with a profile it only counts until the game closes
    {
        MouseState s = m.Read(); if (s == null) return; if (guardProfile != null) { mouseHeld = MouseHold.Of(s); guardStage = 0; } else GuardHome(s); GuardReset(); Later2(delegate { if (view == 26) GuardShow(); });
    }
    void GuardAnswer(bool mine)
    {
        ThreadPool.QueueUserWorkItem(delegate { bool ok = false; lock (mouseOwn) try { Mouse2 m = Mouse2.Find().FirstOrDefault(); MouseState s = m == null ? null : m.Read(); if (s != null) { if (!mine) { if (guardProfile != null) mouseHeld = MouseHold.Of(s); else GuardHome(s); ok = true; } else { MouseHold h = mouseHeld ?? mouseHome; ok = h != null && h.Apply(m); } if (ok) GuardReset(); } } catch (Exception) { } Later2(delegate { GuardShow(); if (!ok) guardCard.Say("The mouse didn't answer. Move it to wake it up and try again.", true); MouseLook(); }); });
    }

    // ---- games
    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] static extern IntPtr GuardFront(); [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] static extern int GuardPid(IntPtr h, out int pid); bool guardTestFront = true;
    bool GuardInFront(int pid) { if (TestMode != 0) return guardTestFront; int f; GuardPid(GuardFront(), out f); if (f == pid) return true; try { using (Process p = Process.GetProcessById(f)) return guardProfile != null && (p.ProcessName + ".exe").Equals(guardProfile.Exe, StringComparison.OrdinalIgnoreCase); } catch (Exception) { return false; } }
    static MouseHold GuardWant(Profile p) { List<int> l = MouseHold.List(p.Steps); return new MouseHold { Dpi = p.Dpi, Hz = p.Rate, Steps = l == null || l.Count == 0 ? null : l }; }
    void GuardOn(Profile p) { lock (mouseOwn) { guardProfile = p; mouseHeld = null; guardStage = 1; guardNext = unchecked(Environment.TickCount + Q(6000)); GuardReset(); } }   // later than the game, so an app that also reacts to it comes first
    void GuardOff() { lock (mouseOwn) { if (guardProfile == null) return; guardProfile = null; mouseHeld = null; guardStage = 1; guardNext = unchecked(Environment.TickCount + Q(6000)); GuardReset(); } }

    void GuardStep()
    {
        lock (mouseOwn)
        {
            int now = Environment.TickCount; Game g = game; int pid = TestMode != 0 ? guardTestPid : g == null ? 0 : g.Pid;
            if (pid != guardWas) { guardWas = pid; guardSwitch = now; guardPuts = 0; if (pid == 0 && guardGame != "") { GuardTell("Your mouse was changed during the game", guardGame + ". " + GuardWho()); guardGame = ""; } }   // Windows hides notifications while a game fills the screen, so it is said again afterwards
            if (guardStage > 0) { if (unchecked(now - guardNext) < 0) return; GuardSettle(now, pid); return; }
            MouseHold hold = mouseHeld ?? (guardProfile == null ? mouseHome : null); if (hold == null || guardPref == 3 || unchecked(now - guardSwitch) < Q(8000) || unchecked(now - guardLook) < (pid != 0 && unchecked(now - guardSwitch) > Q(60000) ? Q(30000) : Q(10000))) return; guardLook = now;
            MouseState s = GuardRead(); if (s == null) { guardSlept = true; return; } if (guardMouse != null && guardMouse.WriteOnly) return; bool woke = guardSlept; guardSlept = false; string off = hold.Off(s); if (off == "") { if (guardOver != "") { GuardReset(); Later2(delegate { if (view == 26) GuardShow(); }); } return; }
            if (guardProfile != null && mouseHome != null && mouseHome.Off(s) == "" && !GuardInFront(pid)) { if (guardOver != "") GuardReset(); return; }   // switched away from the game: Synapse loads its normal profile then, and the normal settings are yours too
            if (woke && hold.Steps != null && s.Stages.SequenceEqual(hold.Steps) && s.Stages.Contains(s.Dpi)) { hold.Apply(guardMouse); return; }   // some mice wake up with a step of their button: nobody's fault, so it is just put back
            if (guardPref != 0 && guardPuts < 3) { guardPuts++; if (hold.Apply(guardMouse)) { if (guardPref == 1) GuardTell("Another app changed your mouse", off + ". RevoScope put yours back. " + GuardWho()); return; } }
            GuardFound(off + (guardPuts >= 3 ? ". It keeps happening, so RevoScope stopped putting yours back" : ""), s, pid);
        }
    }
    void GuardSettle(int now, int pid)   // stage 1 sets, 2 looks again and sets once more, 3 only looks
    {
        MouseHold want = guardProfile != null ? GuardWant(guardProfile) : mouseHome; if (want == null) { guardStage = 0; return; } MouseState s = GuardRead(); if (s == null) { guardNext = unchecked(now + Q(3000)); return; }   // asleep: as soon as it wakes
        if (guardProfile != null && mouseHome == null) { GuardHome(s); Profiles.NoteMouse(MouseHomeText); } string off = want.Off(s); if (off != "" && guardStage < 3) { want.Apply(guardMouse); s = GuardRead() ?? s; } if (guardProfile != null) { want.Seen = s.Stages.ToList(); mouseHeld = want; }
        if (guardStage < 3) { guardStage++; guardNext = unchecked(now + Q(6000)); Later2(delegate { if (view == 26) { GuardShow(); MouseLook(); } }); return; } guardStage = 0; guardLook = unchecked(now - Q(30000)); guardSwitch = unchecked(now - Q(8000));   // from here on the normal look decides
    }
    MouseState GuardRead() { MouseState s = guardMouse == null ? null : guardMouse.Read(); if (s == null) { guardMouse = Mouse2.Find().FirstOrDefault(); s = guardMouse == null ? null : guardMouse.Read(); } return s; }
    void GuardFound(string off, MouseState s, int pid) { string sig = s.Dpi + "|" + s.Hz + "|" + string.Join(",", s.Stages); guardOver = off; if (sig == guardSig) return; guardSig = sig; if (pid != 0) guardGame = off; GuardTell("Another app changed your mouse", off + ". " + GuardWho() + " Click here to choose which one counts."); }

    // test mode: a pretend game and a pretend Synapse that writes straight to the mouse
    public void TestGuard(string file)
    {
        List<string> o = new List<string>(); Action<string, bool> say = (t, ok) => o.Add((ok ? "pass  " : "FAIL  ") + t); Mouse2 m = Mouse2.Find().FirstOrDefault(); MouseState was = m == null ? null : m.Read(); if (was == null) { System.IO.File.WriteAllText(file + ".try.txt", "FAIL  no mouse answered"); return; }
        Func<int> told = () => { lock (guardSaid) return guardSaid.Count; }; Func<string> last = () => { lock (guardSaid) return guardSaid.LastOrDefault() ?? ""; }; Func<Func<MouseState, bool>, int, bool> until = (f, ms) => { Stopwatch w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { MouseState s = m.Read(); if (s != null && f(s)) return true; TestWait(150); } return false; };
        Action<int, int[]> synapse = (dpi, steps) => { m.SetStages(steps.ToList(), Enumerable.Range(1, steps.Length).ToList(), 0); m.SetDpi(dpi); }; Profile p = new Profile { Exe = "test.exe", Name = "Test Game", Dpi = 900, Rate = 500, Steps = "800, 900" };
        try
        {
            say("steps read from text", MouseHold.List("800, 1600/3200").Count == 3 && MouseHold.List("800, x") == null && MouseHold.Read(MouseHold.Of(was).Text).Off(was) == ""); lock (mouseOwn) GuardHome(was); guardPref = 0; GuardRun(); TestWait(4000); say("quiet while nothing happens", told() == 0);
            guardTestPid = 1; GuardOn(p); synapse(1200, new[] { 1200 }); say("profile set after the game started, over Synapse's", until(s => s.Dpi == 900 && s.Hz == 500 && s.Stages.SequenceEqual(new[] { 800, 900 }), 6000)); synapse(1200, new[] { 1200 }); say("a late Synapse is corrected once, without a word", until(s => s.Dpi == 900 && s.Stages.Count == 2, 5000) && told() == 0); TestWait(5000);
            m.SetDpi(800); TestWait(9000); say("the DPI button isn't mistaken for an app", told() == 0 && m.Read().Dpi == 800); synapse(1200, new[] { 1200 }); Stopwatch w2 = Stopwatch.StartNew(); while (told() == 0 && w2.ElapsedMilliseconds < 12000) TestWait(100); say("Tell Me: " + last(), told() == 1 && m.Read().Dpi == 1200); TestWait(9000); say("said only once", told() == 1); GuardShow(); say("page: " + guardCard.Note, guardMine.Visible || !Visible || view != 26); GuardAnswer(true); say("Put Mine Back", until(s => s.Dpi == 900 && s.Stages.Count == 2, 4000)); TestWait(500);
            int quietly = told(); guardTestFront = false; synapse(was.Dpi, was.Stages.ToArray()); m.SetRate(was.Hz); TestWait(9000); say("normal settings are fine while the game isn't in front", told() == quietly && m.Read().Dpi == was.Dpi && m.Read().Stages.SequenceEqual(was.Stages)); guardTestFront = true; w2.Restart(); while (told() == quietly && w2.ElapsedMilliseconds < 12000) TestWait(100); say("but not once it is in front again", told() == quietly + 1); GuardAnswer(true); TestWait(1500); lock (guardSaid) guardSaid.RemoveAt(guardSaid.Count - 1);
            guardPref = 1; for (int i = 0; i < 3; i++) { synapse(1200, new[] { 1200 }); say("put back by itself, " + (i + 1), until(s => s.Dpi == 900 && s.Stages.Count == 2, 12000)); } TestWait(1500); int n = told(); say("told each time: " + last(), n == 4); synapse(1200, new[] { 1200 }); w2.Restart(); while (told() == n && w2.ElapsedMilliseconds < 12000) TestWait(100); say("then it gives up: " + last(), last().Contains("stopped putting") && told() == n + 1 && m.Read().Dpi == 1200);
            n = told(); guardTestPid = 0; GuardOff(); say("normal settings after the game", until(s => MouseHold.Of(was).Off(s) == "", 6000)); TestWait(4500); say("told again after the game", told() == n + 1 && last().StartsWith("Your mouse was changed during")); n = told();
            guardPref = 0; GuardReset(); synapse(2000, new[] { 2000 }); w2.Restart(); while (told() == n && w2.ElapsedMilliseconds < 12000) TestWait(100); GuardAnswer(false); TestWait(1500); say("Keep It This Way", told() == n + 1 && mouseHome.Dpi == 2000 && guardOver == "" && m.Read().Dpi == 2000); n = told(); guardPref = 3; synapse(1300, new[] { 1300 }); TestWait(6000); say("Do Nothing", told() == n && m.Read().Dpi == 1300);
            synapse(1200, new[] { 1200 }); MouseHold.PutBack(MouseHold.Of(was).Text); say("back from the note after a crash", MouseHold.Of(was).Off(m.Read()) == "");
        }
        catch (Exception e) { o.Add("FAIL  " + e); } finally { guardStop = true; if (guardThread != null) guardThread.Join(3000); MouseHold h = MouseHold.Of(was); h.Apply(m); MouseState e2 = m.Read(); o.Add("end: " + (e2 == null ? "no answer" : e2.Dpi + " DPI, " + e2.Hz + " Hz, steps " + string.Join("/", e2.Stages))); System.IO.File.WriteAllLines(file + ".try.txt", o); guardOver = "1600 DPI instead of 900. DPI button 1600 instead of 800, 900"; GuardShow(); }
    }
}
