// RevoScope - Mouse page: DPI, the steps of the DPI button and the polling rate of tested mice, and Windows' pointer settings for every mouse.
// No macros on purpose: anti-cheat could take them for cheating.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

partial class Form1
{
    readonly Panel mousePanel = new Panel(); readonly SoundCard mouseCard = new SoundCard { Title = "Mouse" }, mouseWin = new SoundCard { Title = "Windows Pointer" }; readonly System.Windows.Forms.Timer mouseTick = new System.Windows.Forms.Timer { Interval = 5000 }, mouseWait = new System.Windows.Forms.Timer { Interval = 350 };
    readonly Label mouseName = new Label(), mouseSpeedNo = new Label(); readonly Slide mouseDpi = new Slide(), mouseSpeed = new Slide(); readonly TextBox mouseDpiBox = new TextBox(); readonly TextBox[] mouseSteps = Enumerable.Range(0, Mouse2.MostStages).Select(i => new TextBox()).ToArray(); readonly Button mouseSave = new Button(), mousePrecision = new Button(), mouseDevCopy = new Button(); readonly Pick mouseRate = new Pick(), mouseLines = new Pick();
    Mouse2 mouseNow; MouseState mouseState; bool mouseFill, mouseBusy, mouseEdit; int mouseWant; int[] mouseRatesNow = Mouse2.Rates;

    void BuildMouse()
    {
        mousePanel.Dock = DockStyle.Fill; mousePanel.Visible = false; mousePanel.BackColor = Skin.Back; mousePanel.AccessibleName = "Mouse"; Drop(mouseRate, "Polling rate", Mouse2.Rates.Select(r => r + " Hz").ToArray(), Skin.S(100)); Drop(mouseLines, "Lines per wheel step", Enumerable.Range(1, 10).Select(i => i == 1 ? "1 line" : i + " lines").ToArray(), Skin.S(100));
        foreach (Pick p in new[] { mouseRate, mouseLines }) { p.AutoSize = false; p.TextAlign = ContentAlignment.MiddleLeft; } Flat(mouseSave); Flat(mousePrecision); Flat(mouseDevCopy); mouseSave.Text = "Save Steps"; mouseDevCopy.Text = "Copy Device Info"; mouseDevCopy.AccessibleName = "Copy USB and wireless device info for support"; mousePrecision.AccessibleName = "Enhance pointer precision"; mouseDpi.AccessibleName = "DPI"; mouseSpeed.AccessibleName = "Pointer speed";
        foreach (Label n in new[] { mouseName, mouseSpeedNo }) { n.ForeColor = Skin.Text; n.BackColor = Skin.Panel; n.UseMnemonic = false; } mouseName.TextAlign = ContentAlignment.MiddleLeft; mouseSpeedNo.TextAlign = ContentAlignment.MiddleRight;
        foreach (TextBox b in mouseSteps.Concat(new[] { mouseDpiBox })) { b.BackColor = Skin.Back; b.ForeColor = Skin.Text; b.BorderStyle = BorderStyle.FixedSingle; b.TextAlign = HorizontalAlignment.Center; b.MaxLength = 5; b.KeyPress += delegate(object o, KeyPressEventArgs e) { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; }; } mouseDpiBox.AccessibleName = "DPI as a number"; for (int i = 0; i < mouseSteps.Length; i++) { mouseSteps[i].AccessibleName = "DPI step " + (i + 1); mouseSteps[i].TextChanged += delegate { if (!mouseFill) mouseEdit = true; }; }
        string[] a = { "Device", "DPI", "DPI button", "Polling rate" }, w = { "Speed", "Precision", "Wheel", "Support" }; for (int i = 0; i < 4; i++) mouseCard.Lines.Add(new KeyValuePair<int, string>(SoundY(i), a[i])); for (int i = 0; i < 4; i++) mouseWin.Lines.Add(new KeyValuePair<int, string>(SoundY(i), w[i]));
        mouseCard.Controls.AddRange(new Control[] { mouseName, mouseDpi, mouseDpiBox }); mouseCard.Controls.AddRange(mouseSteps); mouseCard.Controls.AddRange(new Control[] { mouseSave, mouseRate }); mouseWin.Controls.AddRange(new Control[] { mouseSpeed, mouseSpeedNo, mousePrecision, mouseLines, mouseDevCopy }); mousePanel.Controls.Add(mouseCard); mousePanel.Controls.Add(mouseWin); BuildGuard(); mousePanel.Resize += delegate { MouseLayout(); };
        mouseDevCopy.Click += delegate { CopyDeviceInfo(mouseDevCopy, msg => mouseWin.Say(msg, false)); };
        mouseDpi.Moved += delegate { if (mouseNow == null) return; mouseWant = MouseDpiAt(mouseDpi.At); mouseDpiBox.Text = mouseWant.ToString(); mouseWait.Stop(); mouseWait.Start(); };
        mouseWait.Tick += delegate { if (mouseDpi.Dragging || mouseBusy) return; mouseWait.Stop(); MouseSetDpi(mouseWant); }; mouseDpiBox.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode != Keys.Enter) return; e.SuppressKeyPress = true; int v; if (int.TryParse(mouseDpiBox.Text, out v)) MouseSetDpi(v); };
        mouseSave.Click += delegate { MouseSaveSteps(); };
        mouseRate.SelectedIndexChanged += delegate { if (mouseFill || mouseNow == null || mouseState == null || mouseRate.SelectedIndex < 0 || mouseRate.SelectedIndex >= mouseRatesNow.Length) return; Mouse2 m = mouseNow; int to = mouseRatesNow[mouseRate.SelectedIndex], was = mouseState.Hz; MouseDo(() => m.SetRate(to), "rate|" + m.Name, m.Name + " polling rate", (was == 0 ? "Unknown" : was + " Hz") + " to " + to + " Hz", was == 0 ? null : was.ToString()); };
        mouseSpeed.Moved += delegate { if (mouseFill) return; int was = Pointer2.Speed, to = 1 + (int)Math.Round(mouseSpeed.At * 19); if (to == was) return; Pointer2.Speed = to; mouseSpeedNo.Text = to + " / 20"; MouseNote("speed|windows", "Pointer speed", was, to, ""); };
        mousePrecision.Click += delegate { bool on = !Pointer2.Precision; Pointer2.Precision = on; if (TestMode == 0) Note("Mouse", "precision|windows", "Enhance pointer precision", on ? "Off to On" : "On to Off", on ? "0" : "1"); MouseWindows(); };
        mouseLines.SelectedIndexChanged += delegate { if (mouseFill) return; int was = Pointer2.Lines, to = mouseLines.SelectedIndex + 1; Pointer2.Lines = to; MouseNote("lines|windows", "Lines per wheel step", was, to, ""); };
        mouseTick.Tick += delegate { if (view != 26) { mouseTick.Stop(); return; } if (drawn) { MouseWindows(); MouseLook(); } };
    }
    int MouseDpiAt(float at) { int lo = mouseNow == null ? Mouse2.Lowest : mouseNow.Low; double v = lo * Math.Pow(mouseNow.Highest / (double)lo, at); int step = v < 3000 ? 50 : v < 10000 ? 100 : 500; return Math.Max(lo, Math.Min(mouseNow.Highest, (int)Math.Round(v / step) * step)); }   // finer steps where people play
    static float MouseAt(int dpi, int lo, int most) { return (float)(Math.Log(Math.Max(lo, dpi) / (double)lo) / Math.Log(most / (double)lo)); }
    void MouseLayout()
    {
        int gap = Skin.S(12), left = Skin.S(8), w = (mousePanel.Width - left - 2 * gap) / 2, x = Skin.S(112), row = Skin.S(30), h = Skin.S(48 + 4 * 40 + 52); if (w < Skin.S(260)) return; int r = w - x - Skin.S(16), n = Skin.S(64);
        mouseCard.SetBounds(left, Skin.S(4), w, h); mouseWin.SetBounds(left + w + gap, Skin.S(4), w, h); mouseName.SetBounds(x, SoundY(0), r, row); mouseDpi.SetBounds(x - Skin.S(9), SoundY(1), r - n, row); mouseDpiBox.SetBounds(x + r - n, SoundY(1) + Skin.S(2), n, row);
        int s = Math.Min(Skin.S(92), r / 3), b = (r - s - Skin.S(6)) / mouseSteps.Length; for (int i = 0; i < mouseSteps.Length; i++) mouseSteps[i].SetBounds(x + i * b, SoundY(2) + Skin.S(2), b - Skin.S(4), row); mouseSave.SetBounds(x + r - s, SoundY(2), s, row); mouseRate.SetBounds(x, SoundY(3), Math.Min(r, Skin.S(160)), row);
        mouseSpeed.SetBounds(x - Skin.S(9), SoundY(0), r - n + Skin.S(9), row); mouseSpeedNo.SetBounds(x + r - n, SoundY(0), n, row); mousePrecision.SetBounds(x, SoundY(1), Skin.S(90), row); mouseLines.SetBounds(x, SoundY(2), Math.Min(r, Skin.S(160)), row); mouseDevCopy.SetBounds(x, SoundY(3), Math.Min(r, Skin.S(160)), row); GuardLayout(left, Skin.S(4) + h + gap, 2 * w + gap);
    }
    void MouseView(int v) { bool on = v == 26; mousePanel.Visible = on; if (!on) { mouseTick.Stop(); return; } mouseEdit = false; mouseCard.Say("", false); MouseLayout(); MouseWindows(); GuardShow(); MouseLook(); mouseTick.Start(); }
    void MouseWindows()
    {
        if (mouseSpeed.Dragging) return; mouseFill = true; try { int v = Pointer2.Speed; mouseSpeed.At = (v - 1) / 19f; mouseSpeedNo.Text = v + " / 20"; bool on = Pointer2.Precision; mousePrecision.Text = on ? "On" : "Off"; mousePrecision.ForeColor = on ? Skin.Accent : Skin.Text; int l = Pointer2.Lines; if (l >= 1 && l <= 10) mouseLines.SelectedIndex = l - 1; else mouseLines.Text = l == 0 ? "Off  \u25BE" : (l < 0 ? "One page" : l + " lines") + "  \u25BE"; mouseWin.Say(on ? "Precision makes fast moves go further than slow ones. Most players turn it off." : v != 10 ? "10 is one to one. Anything else can skip or repeat pixels in programs that use Windows' pointer." : "", false); } finally { mouseFill = false; }
    }

    // ---- looking and changing, on another thread: a sleeping mouse answers late
    void MouseLook()
    {
        if (mouseBusy || mouseWait.Enabled || mouseDpi.Dragging) return; mouseBusy = true;
        ThreadPool.QueueUserWorkItem(delegate { Mouse2 m = null; MouseState s = null; try { m = Mouse2.Find().FirstOrDefault(); if (m != null) s = m.Read(); } catch (Exception) { } bool app = false; try { foreach (Process p in Process.GetProcesses()) using (p) if (p.ProcessName == "RazerAppEngine" || p.ProcessName.StartsWith("Razer Synapse") || p.ProcessName == "lghub_agent" || p.ProcessName.StartsWith("SteelSeries") || p.ProcessName.StartsWith("ArmouryCrate")) app = true; } catch (Exception) { } Later2(delegate { mouseBusy = false; MouseShow(m, s, app); }); });
    }
    void MouseShow(Mouse2 m, MouseState s, bool app)
    {
        if (mouseWait.Enabled || mouseDpi.Dragging) return; mouseFill = true;
        try
        {
            bool on = m != null && s != null; mouseNow = m; mouseState = s;
            mouseDpi.Enabled = mouseDpiBox.Enabled = on; mouseDpi.Dim = !on;
            foreach (Control c in new Control[] { mouseSave }.Concat(mouseSteps)) c.Enabled = on && m.CanStages;
            if (m != null && m.SupportedRates.Length > 0 && !mouseRatesNow.SequenceEqual(m.SupportedRates)) { mouseRatesNow = m.SupportedRates; mouseRate.Fill(mouseRatesNow.Select(x => x + " Hz").ToArray()); }
            mouseRate.Enabled = on && m.SupportedRates.Length > 0;
            mouseName.Text = m == null ? "No supported mouse found" : m.Name + (m.Wired ? ", on its cable" : ", wireless");
            if (!on) { mouseCard.Say(m == null ? "DPI and polling rate work with Razer, Logitech G, ASUS ROG and SteelSeries mice. The settings on the right work with every mouse." : "It doesn't answer. Move it to wake it up.", false); return; }
            mouseDpi.At = MouseAt(s.Dpi, m.Low, m.Highest); if (!mouseDpiBox.Focused) mouseDpiBox.Text = s.Dpi.ToString();
            int r = Array.IndexOf(mouseRatesNow, s.Hz); if (m.SupportedRates.Length == 0) mouseRate.Text = "Not supported"; else if (r >= 0) mouseRate.SelectedIndex = r; else mouseRate.Text = "Unknown  \u25BE";
            if (!mouseEdit) for (int i = 0; i < mouseSteps.Length; i++) mouseSteps[i].Text = m.CanStages && i < s.Stages.Count ? s.Stages[i].ToString() : "";
            if (!mouseCard.Bad && mouseCard.Note == "" && app) mouseCard.Say("Your mouse's own app (Synapse, G HUB, Armoury Crate or SteelSeries GG) has profiles of its own and replaces these settings when it switches, such as when a game starts or closes.", false);
        }
        finally { mouseFill = false; }
    }
    void MouseDo(Func<bool> f, string id, string name, string what, string old)
    {
        if (mouseBusy) { System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 150 }; t.Tick += delegate { if (mouseBusy) return; t.Dispose(); MouseDo(f, id, name, what, old); }; t.Start(); return; } mouseBusy = true;
        ThreadPool.QueueUserWorkItem(delegate { bool ok = false; lock (mouseOwn) try { ok = f(); if (ok && mouseNow != null) GuardMine(mouseNow); } catch (Exception) { } Later2(delegate { mouseBusy = false; if (ok && TestMode == 0) Note("Mouse", id, name, what, old); mouseCard.Say(ok ? name + ": " + what + "." : "The mouse didn't take that. Move it to wake it up and try again.", !ok); MouseLook(); }); });
    }
    void MouseSetDpi(int v)
    {
        if (mouseNow == null || mouseState == null) return; Mouse2 m = mouseNow; int was = mouseState.Dpi; if (v < m.Low || v > m.Highest) { mouseCard.Say("This mouse goes from " + m.Low + " to " + m.Highest + " DPI.", true); return; } if (v == was) return; MouseDo(() => m.SetDpi(v), "dpi|" + m.Name, m.Name + " DPI", was + " to " + v, was.ToString());
    }
    void MouseSaveSteps()
    {
        if (mouseNow == null || mouseState == null || !mouseNow.CanStages) return; Mouse2 m = mouseNow; List<int> l = new List<int>(); foreach (TextBox b in mouseSteps) { string t = b.Text.Trim(); if (t == "") continue; int v; if (!int.TryParse(t, out v) || v < m.Low || v > m.Highest) { mouseCard.Say("Each step has to be from " + m.Low + " to " + m.Highest + ". Leave a box empty for fewer steps.", true); return; } l.Add(v); }
        if (l.Count == 0) { mouseCard.Say("Type at least one step.", true); return; } int at = l.IndexOf(mouseState.Dpi); if (at < 0) at = 0; string old = mouseState.Stages.Count == 0 ? null : MouseWrite(mouseState.Stages, mouseState.Numbers, mouseState.Stage); string a = mouseState.Stages.Count == 0 ? "Unknown" : string.Join(", ", mouseState.Stages); mouseEdit = false; MouseDo(() => m.SetStages(l, Enumerable.Range(1, l.Count).ToList(), at), "steps|" + m.Name, m.Name + " DPI button", a + " to " + string.Join(", ", l), old);
    }
    static string MouseWrite(List<int> dpi, List<int> numbers, int at) { return string.Join(",", dpi) + ";" + string.Join(",", numbers) + ";" + Math.Max(0, at); }
    void MouseNote(string id, string name, int was, int to, string unit)   // one drag is one entry in Undo Changes
    {
        if (TestMode != 0) return; Changes.Load(); Change c = Changes.All.FirstOrDefault(); DateTime t; if (c != null && c.Id == id && !c.Undone && DateTime.TryParse(c.When, out t) && (DateTime.Now - t).TotalSeconds < 30) { c.What = c.Old + " to " + to + unit; Changes.Save(); } else Note("Mouse", id, name, was + " to " + to + unit, was.ToString());
    }
    int MouseUndo(Change c)
    {
        int cut = c.Id.IndexOf('|'); string what = c.Id.Substring(0, cut), name = c.Id.Substring(cut + 1); if (what == "speed") { Pointer2.Speed = int.Parse(c.Old); return 0; } if (what == "precision") { Pointer2.Precision = c.Old == "1"; return 0; } if (what == "lines") { Pointer2.Lines = int.Parse(c.Old); return 0; }
        Mouse2 m = Mouse2.Find().FirstOrDefault(x => x.Name == name); if (m == null) throw new InvalidOperationException("That mouse isn't connected."); bool ok = false; lock (mouseOwn) { if (what == "dpi") ok = m.SetDpi(int.Parse(c.Old)); else if (what == "rate") ok = m.SetRate(int.Parse(c.Old)); else if (what == "steps") { string[] p = c.Old.Split(';'); ok = m.SetStages(p[0].Split(',').Select(int.Parse).ToList(), p[1].Split(',').Select(int.Parse).ToList(), int.Parse(p[2])); } if (ok) GuardMine(m); }
        if (!ok) throw new InvalidOperationException("The mouse didn't answer. Move it to wake it up and try again."); return 0;
    }

    public void TestMouse(string file)   // test mode: uses the page, then the way back
    {
        List<string> o = new List<string>(); Action<string, bool> say = (t, ok) => o.Add((ok ? "pass  " : "FAIL  ") + t); if (mouseNow == null || mouseState == null) { System.IO.File.WriteAllText(file + ".try.txt", "FAIL  no mouse answered"); return; } Mouse2 m = mouseNow; MouseState was = mouseState; int speed = Pointer2.Speed; bool precise = Pointer2.Precision; int lines = Pointer2.Lines;
        try
        {
            MouseSetDpi(1650); TestWait(2500); say("DPI 1650, page shows " + mouseDpiBox.Text, m.Read().Dpi == 1650 && mouseDpiBox.Text == "1650"); say("undone", MouseUndo(new Change { Id = "dpi|" + m.Name, Old = was.Dpi.ToString() }) == 0 && m.Read().Dpi == was.Dpi); TestWait(5500); say("page follows, shows " + mouseDpiBox.Text, mouseDpiBox.Text == was.Dpi.ToString());
            MouseSetDpi(50); say("50 DPI refused: " + mouseCard.Note, mouseCard.Bad && m.Read().Dpi == was.Dpi); mouseRate.SelectedIndex = 1; TestWait(2500); say("500 Hz", m.Read().Hz == 500); say("rate undone", MouseUndo(new Change { Id = "rate|" + m.Name, Old = was.Hz.ToString() }) == 0 && m.Read().Hz == was.Hz);
            mouseSteps[0].Text = "800"; mouseSteps[1].Text = "1600"; mouseSteps[2].Text = "3200"; string old = MouseWrite(was.Stages, was.Numbers, was.Stage); MouseSaveSteps(); TestWait(3000); MouseState n = m.Read(); say("steps " + string.Join("/", n.Stages) + ", DPI " + n.Dpi, n.Stages.SequenceEqual(new[] { 800, 1600, 3200 })); say("steps undone", MouseUndo(new Change { Id = "steps|" + m.Name, Old = old }) == 0 && m.Read().Stages.SequenceEqual(was.Stages));
            mousePrecision.PerformClick(); say("precision switched", Pointer2.Precision != precise); MouseUndo(new Change { Id = "precision|windows", Old = precise ? "1" : "0" }); say("precision undone", Pointer2.Precision == precise); Pointer2.Speed = speed == 20 ? 19 : speed + 1; MouseUndo(new Change { Id = "speed|windows", Old = speed.ToString() }); say("speed undone", Pointer2.Speed == speed); mouseLines.SelectedIndex = lines == 5 ? 3 : 4; say("wheel lines changed", Pointer2.Lines != lines); MouseUndo(new Change { Id = "lines|windows", Old = lines.ToString() }); say("wheel lines undone", Pointer2.Lines == lines);
        }
        catch (Exception e) { o.Add("FAIL  " + e); } finally { m.SetRate(was.Hz); if (was.Stages.Count > 0) m.SetStages(was.Stages, was.Numbers, Math.Max(0, was.Stage)); m.SetDpi(was.Dpi); Pointer2.Speed = speed; Pointer2.Precision = precise; Pointer2.Lines = lines; MouseState e2 = m.Read(); o.Add("end: " + (e2 == null ? "no answer" : e2.Dpi + " DPI, " + e2.Hz + " Hz, steps " + string.Join("/", e2.Stages))); System.IO.File.WriteAllLines(file + ".try.txt", o); }
    }
}
