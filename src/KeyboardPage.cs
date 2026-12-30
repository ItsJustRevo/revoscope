// RevoScope - Keyboard page: polling rate, Fn-lock and lighting for Logitech HID++ 2.0 and Razer keyboards,
// plus Windows' own repeat delay and speed for every keyboard.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

partial class Form1
{
    readonly Panel kbdPanel = new Panel();
    readonly SoundCard kbdCard = new SoundCard { Title = "Keyboard" }, kbdWinCard = new SoundCard { Title = "Windows Keyboard" };
    readonly System.Windows.Forms.Timer kbdTick = new System.Windows.Forms.Timer { Interval = 5000 };
    readonly Label kbdName = new Label(), kbdLightNum = new Label(), kbdDelayNum = new Label(), kbdSpeedNum = new Label();
    readonly Pick kbdRate = new Pick();
    readonly Button kbdFn = new Button(), kbdLightBtn = new Button(), kbdDevCopy = new Button();
    readonly Slide kbdLight = new Slide(), kbdDelay = new Slide(), kbdSpeed = new Slide();
    readonly TextBox kbdTest = new TextBox();
    Keyboard2 kbdNow; KeyboardState kbdState; bool kbdFill, kbdBusy; int[] kbdRatesNow = new int[0];

    static string DelayText(int d) { return d <= 0 ? "250 ms" : d == 1 ? "500 ms" : d == 2 ? "750 ms" : "1000 ms"; }

    void BuildKeyboard()
    {
        kbdPanel.Dock = DockStyle.Fill; kbdPanel.Visible = false; kbdPanel.BackColor = Skin.Back; kbdPanel.AccessibleName = "Keyboard";
        Drop(kbdRate, "Keyboard polling rate", new[] { "-" }, Skin.S(100)); kbdRate.AutoSize = false; kbdRate.TextAlign = ContentAlignment.MiddleLeft;
        Flat(kbdFn); Flat(kbdLightBtn); Flat(kbdDevCopy);
        kbdFn.Text = "Off"; kbdLightBtn.Text = "On"; kbdDevCopy.Text = "Copy Device Info";
        kbdLight.AccessibleName = "Keyboard brightness"; kbdDelay.AccessibleName = "Repeat delay"; kbdSpeed.AccessibleName = "Repeat speed";
        foreach (Label l in new[] { kbdName, kbdLightNum, kbdDelayNum, kbdSpeedNum }) { l.ForeColor = Skin.Text; l.BackColor = Skin.Panel; l.UseMnemonic = false; }
        kbdName.TextAlign = ContentAlignment.MiddleLeft; kbdLightNum.TextAlign = kbdDelayNum.TextAlign = kbdSpeedNum.TextAlign = ContentAlignment.MiddleRight;
        kbdTest.BackColor = Skin.Back; kbdTest.ForeColor = Skin.Text; kbdTest.BorderStyle = BorderStyle.FixedSingle; kbdTest.AccessibleName = "Type here to test repeat speed";
        kbdTest.Text = "Hold a key here to test..."; kbdTest.ForeColor = Skin.Muted;
        kbdTest.GotFocus += delegate { if (kbdTest.ForeColor == Skin.Muted) { kbdTest.Text = ""; kbdTest.ForeColor = Skin.Text; } };
        kbdTest.LostFocus += delegate { if (kbdTest.Text == "") { kbdTest.Text = "Hold a key here to test..."; kbdTest.ForeColor = Skin.Muted; } };

        string[] a = { "Device", "Polling rate", "Fn-key lock", "Lighting" };
        string[] w = { "Repeat delay", "Repeat speed", "Test typing", "Support" };
        for (int i = 0; i < 4; i++) kbdCard.Lines.Add(new KeyValuePair<int, string>(SoundY(i), a[i]));
        for (int i = 0; i < 4; i++) kbdWinCard.Lines.Add(new KeyValuePair<int, string>(SoundY(i), w[i]));

        kbdCard.Controls.AddRange(new Control[] { kbdName, kbdRate, kbdFn, kbdLight, kbdLightNum, kbdLightBtn });
        kbdWinCard.Controls.AddRange(new Control[] { kbdDelay, kbdDelayNum, kbdSpeed, kbdSpeedNum, kbdTest, kbdDevCopy });
        kbdPanel.Controls.Add(kbdCard); kbdPanel.Controls.Add(kbdWinCard);
        kbdPanel.Resize += delegate { KbdLayout(); };

        kbdDevCopy.Click += delegate { CopyDeviceInfo(kbdDevCopy, msg => kbdWinCard.Say(msg, false)); };
        kbdRate.SelectedIndexChanged += delegate
        {
            if (kbdFill || kbdNow == null || kbdState == null || kbdRate.SelectedIndex < 0 || kbdRate.SelectedIndex >= kbdRatesNow.Length) return;
            Keyboard2 k = kbdNow; int to = kbdRatesNow[kbdRate.SelectedIndex], was = kbdState.Hz;
            KbdDo(() => k.SetRate(to), "rate|" + k.Name, k.Name + " polling rate", (was == 0 ? "Unknown" : was + " Hz") + " to " + to + " Hz", was == 0 ? null : was.ToString());
        };
        kbdFn.Click += delegate
        {
            if (kbdFill || kbdNow == null || !kbdNow.CanFnLock) return;
            Keyboard2 k = kbdNow; bool was = kbdState != null && kbdState.FnLock == true, to = !was;
            KbdDo(() => k.SetFnLock(to), "fn|" + k.Name, k.Name + " Fn-key lock", (was ? "On" : "Off") + " to " + (to ? "On" : "Off"), was ? "1" : "0");
        };
        kbdLight.Moved += delegate { if (kbdFill) return; int v = (int)Math.Round(kbdLight.At * 100); kbdLightNum.Text = v == 0 ? "Off" : v + " %"; };
        kbdLight.Done += delegate
        {
            if (kbdFill || kbdNow == null || !kbdNow.CanBrightness || kbdNow.BrightnessToggleOnly) return;
            Keyboard2 k = kbdNow; int was = kbdState == null ? -1 : kbdState.Brightness, to = (int)Math.Round(kbdLight.At * 100);
            KbdDo(() => k.SetBrightness(to), "light|" + k.Name, k.Name + " lighting", (was < 0 ? "Unknown" : was + "%") + " to " + to + "%", was < 0 ? null : was.ToString());
        };
        kbdLightBtn.Click += delegate
        {
            if (kbdFill || kbdNow == null || !kbdNow.CanBrightness || !kbdNow.BrightnessToggleOnly) return;
            Keyboard2 k = kbdNow; int was = kbdState == null ? 100 : kbdState.Brightness, to = was > 0 ? 0 : 100;
            KbdDo(() => k.SetBrightness(to), "light|" + k.Name, k.Name + " lighting", (was > 0 ? "On" : "Off") + " to " + (to > 0 ? "On" : "Off"), was > 0 ? "100" : "0");
        };
        kbdDelay.Moved += delegate { if (kbdFill) return; int to = (int)Math.Round(kbdDelay.At * 3); kbdDelayNum.Text = DelayText(to); };
        kbdDelay.Done += delegate { if (kbdFill) return; int was = KeyboardWin.Delay, to = (int)Math.Round(kbdDelay.At * 3); if (to == was) return; KeyboardWin.Delay = to; if (TestMode == 0) Note("Keyboard", "delay|windows", "Repeat delay", DelayText(was) + " to " + DelayText(to), was.ToString()); KbdWindows(); };
        kbdSpeed.Moved += delegate { if (kbdFill) return; int to = (int)Math.Round(kbdSpeed.At * 31); kbdSpeedNum.Text = to + " / 31"; };
        kbdSpeed.Done += delegate { if (kbdFill) return; int was = KeyboardWin.Speed, to = (int)Math.Round(kbdSpeed.At * 31); if (to == was) return; KeyboardWin.Speed = to; if (TestMode == 0) Note("Keyboard", "speed|windows", "Repeat speed", was + " to " + to, was.ToString()); KbdWindows(); };
        kbdTick.Tick += delegate { if (view != 28) { kbdTick.Stop(); return; } if (drawn) { KbdWindows(); KbdLook(); } };
    }

    void KbdLayout()
    {
        int gap = Skin.S(12), left = Skin.S(8), w = (kbdPanel.Width - left - 2 * gap) / 2, x = Skin.S(112), row = Skin.S(30), h = Skin.S(48 + 4 * 40 + 52);
        if (w < Skin.S(260)) return; int r = w - x - Skin.S(16), n = Skin.S(64);
        kbdCard.SetBounds(left, Skin.S(4), w, h); kbdWinCard.SetBounds(left + w + gap, Skin.S(4), w, h);
        kbdName.SetBounds(x, SoundY(0), r, row);
        kbdRate.SetBounds(x, SoundY(1), Math.Min(r, Skin.S(160)), row);
        kbdFn.SetBounds(x, SoundY(2), Skin.S(90), row);
        kbdLight.SetBounds(x - Skin.S(9), SoundY(3), r - n + Skin.S(9), row);
        kbdLightNum.SetBounds(x + r - n, SoundY(3), n, row);
        kbdLightBtn.SetBounds(x, SoundY(3), Skin.S(90), row);
        kbdDelay.SetBounds(x - Skin.S(9), SoundY(0), r - n + Skin.S(9), row); kbdDelayNum.SetBounds(x + r - n, SoundY(0), n, row);
        kbdSpeed.SetBounds(x - Skin.S(9), SoundY(1), r - n + Skin.S(9), row); kbdSpeedNum.SetBounds(x + r - n, SoundY(1), n, row);
        kbdTest.SetBounds(x, SoundY(2) + Skin.S(2), r, row);
        kbdDevCopy.SetBounds(x, SoundY(3), Math.Min(r, Skin.S(160)), row);
    }

    void KeyboardView(int v)
    {
        bool on = v == 28; kbdPanel.Visible = on;
        if (!on) { kbdTick.Stop(); return; }
        kbdCard.Say("", false); KbdLayout(); KbdWindows(); KbdLook(); kbdTick.Start();
    }

    void KbdWindows()
    {
        if (kbdDelay.Dragging || kbdSpeed.Dragging) return;
        kbdFill = true;
        try
        {
            int d = KeyboardWin.Delay, s = KeyboardWin.Speed;
            kbdDelay.At = d / 3f; kbdDelayNum.Text = DelayText(d);
            kbdSpeed.At = s / 31f; kbdSpeedNum.Text = s + " / 31";
            kbdWinCard.Say("Applies immediately to every keyboard in Windows.", false);
        }
        finally { kbdFill = false; }
    }

    void KbdLook()
    {
        if (kbdBusy || kbdLight.Dragging) return;
        kbdBusy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            Keyboard2 k = null; KeyboardState s = null;
            try { k = Keyboard2.Find().FirstOrDefault(); if (k != null) s = k.Read(); } catch (Exception) { }
            Later2(delegate { kbdBusy = false; KbdShow(k, s); });
        });
    }

    void KbdShow(Keyboard2 k, KeyboardState s)
    {
        if (kbdLight.Dragging) return;
        kbdFill = true;
        try
        {
            bool on = k != null && s != null; kbdNow = k; kbdState = s;
            kbdName.Text = k == null ? "No supported keyboard found" : k.Name + (k.Wired ? ", on its cable" : ", wireless");
            if (k != null && k.SupportedRates.Length > 0 && !kbdRatesNow.SequenceEqual(k.SupportedRates)) { kbdRatesNow = k.SupportedRates; kbdRate.Fill(kbdRatesNow.Select(x => x + " Hz").ToArray()); }
            kbdRate.Enabled = on && k.SupportedRates.Length > 0;
            if (!on) { kbdRate.Text = "-"; kbdFn.Enabled = false; kbdLight.Visible = kbdLightNum.Visible = false; kbdLightBtn.Visible = true; kbdLightBtn.Enabled = false; kbdCard.Say(k == null ? "Hardware controls work with Logitech (HID++ 2.0) and Razer keyboards. The settings on the right work with every keyboard." : "It doesn't answer. Wake it up and try again.", false); return; }
            int r = Array.IndexOf(kbdRatesNow, s.Hz);
            if (k.SupportedRates.Length == 0) kbdRate.Text = "Not supported"; else if (r >= 0) kbdRate.SelectedIndex = r; else kbdRate.Text = "Unknown  \u25BE";
            kbdFn.Enabled = k.CanFnLock;
            if (k.CanFnLock) { bool fnOn = s.FnLock == true; kbdFn.Text = fnOn ? "On" : "Off"; kbdFn.ForeColor = fnOn ? Skin.Accent : Skin.Text; } else { kbdFn.Text = "N/A"; kbdFn.ForeColor = Skin.Muted; }
            bool toggle = k.BrightnessToggleOnly;
            kbdLight.Visible = kbdLightNum.Visible = k.CanBrightness && !toggle;
            kbdLightBtn.Visible = k.CanBrightness && toggle;
            if (k.CanBrightness)
            {
                if (toggle) { bool lOn = s.Brightness != 0; kbdLightBtn.Text = lOn ? "On" : "Off"; kbdLightBtn.ForeColor = lOn ? Skin.Accent : Skin.Text; kbdLightBtn.Enabled = true; }
                else { int bv = s.Brightness < 0 ? 0 : s.Brightness; kbdLight.At = bv / 100f; kbdLightNum.Text = s.Brightness < 0 ? "-" : (bv == 0 ? "Off" : bv + " %"); kbdLight.Enabled = true; }
            }
            kbdCard.Say(k.Brand == "Logitech" ? "Logitech G HUB can override these settings if it is running." : "Razer Synapse can override these settings if it is running.", false);
        }
        finally { kbdFill = false; }
    }

    void KbdDo(Func<bool> f, string id, string name, string what, string old)
    {
        if (kbdBusy) return; kbdBusy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool ok = false; try { ok = f(); } catch (Exception) { }
            Later2(delegate { kbdBusy = false; if (ok && old != null && TestMode == 0) Note("Keyboard", id, name, what, old); if (!ok) kbdCard.Say("The keyboard didn't take that change.", true); KbdLook(); });
        });
    }

    int KeyboardUndo(Change c)
    {
        string[] p = c.Id.Split(new[] { '|' }, 2); int v;
        if (!int.TryParse(c.Old, out v)) throw new Exception("Saved value wasn't valid.");
        if (p[0] == "delay") { KeyboardWin.Delay = v; return 0; }
        if (p[0] == "speed") { KeyboardWin.Speed = v; return 0; }
        Keyboard2 k = Keyboard2.Find().FirstOrDefault(x => x.Name == p[1]);
        if (k == null) throw new Exception("That keyboard isn't connected.");
        if (p[0] == "rate") return k.SetRate(v) ? 0 : 1;
        if (p[0] == "fn") return k.SetFnLock(v != 0) ? 0 : 1;
        if (p[0] == "light") return k.SetBrightness(v) ? 0 : 1;
        return 87;
    }
}
