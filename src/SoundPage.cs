// RevoScope - Sound page: which device plays and which one listens, their volume and quality, the volume of each program,
// and a hotkey that switches between two outputs. Nothing you say is recorded or kept.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// a volume slider with the live level inside its track
class Slide : Control
{
    float at, level; bool drag, dim; public event EventHandler Moved;
    public Slide() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); TabStop = true; Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.Slider; }
    public bool Dragging { get { return drag; } }
    public float At { get { return at; } set { value = Math.Max(0, Math.Min(1, value)); if (Math.Abs(value - at) < 0.0005f) return; at = value; AccessibleDescription = Math.Round(at * 100) + " %"; Invalidate(); } }
    public bool Dim { set { if (dim != value) { dim = value; Invalidate(); } } }
    public void Feed(float v) { v = v <= 0 ? 0 : (float)Math.Max(0, Math.Min(1, (20 * Math.Log10(v) + 60) / 60)); float n = Math.Max(v, level - 0.05f); if (Math.Abs(n - level) > 0.004f) { level = n; Invalidate(); } }   // from -60 dB to full, and it falls back slowly
    void Go(float v) { float was = at; At = v; if (at != was && Moved != null) Moved(this, EventArgs.Empty); }
    int Pad { get { return Skin.S(9); } }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); if (e.Button == MouseButtons.Left) { drag = true; Go((e.X - Pad) / (float)(Width - 2 * Pad)); } }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (drag) Go((e.X - Pad) / (float)(Width - 2 * Pad)); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; Invalidate(); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Go(at - 0.02f); if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Go(at + 0.02f); if (e.KeyCode == Keys.Home) Go(0); if (e.KeyCode == Keys.End) Go(1); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); } protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.Clear(Parent == null ? Skin.Panel : Parent.BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; float h = Skin.S(6), y = (Height - h) / 2f, w = Width - 2 * Pad, x = Pad + w * at; Color c = dim ? Skin.Muted : Skin.Accent;
        using (SolidBrush b = new SolidBrush(Skin.Line)) Bar(g, b, Pad, y, w, h); using (SolidBrush b = new SolidBrush(Color.FromArgb(120, c))) Bar(g, b, Pad, y, w * at, h); if (!dim) using (SolidBrush b = new SolidBrush(c)) Bar(g, b, Pad, y, w * at * level, h);
        float r = Skin.S(drag ? 8 : 7); using (SolidBrush b = new SolidBrush(Enabled ? Skin.Text : Skin.Muted)) g.FillEllipse(b, x - r, Height / 2f - r, 2 * r, 2 * r); if (Focused && ShowFocusCues) using (Pen p = new Pen(Skin.Accent, 1.5f)) g.DrawEllipse(p, x - r - 2, Height / 2f - r - 2, 2 * r + 4, 2 * r + 4);
    }
    static void Bar(Graphics g, Brush b, float x, float y, float w, float h) { if (w < 1) return; if (w <= h) { g.FillEllipse(b, x, y, w, h); return; } using (GraphicsPath p = new GraphicsPath()) { p.AddArc(x, y, h, h, 90, 180); p.AddArc(x + w - h, y, h, h, 270, 180); p.CloseFigure(); g.FillPath(b, p); } }
}

// a rounded panel with a title and a word in front of each line
class SoundCard : Panel
{
    public string Title = "", Note = ""; public bool Bad; public readonly List<KeyValuePair<int, string>> Lines = new List<KeyValuePair<int, string>>(); static readonly Font Big = new Font("Segoe UI Semibold", 12.5f), Words = new Font("Segoe UI", 9.5f);
    public SoundCard() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); BackColor = Skin.Panel; }
    public void Say(string t, bool bad) { if (t == Note && bad == Bad) return; Note = t; Bad = bad; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.Clear(Skin.Back); g.SmoothingMode = SmoothingMode.AntiAlias; using (GraphicsPath p = Button.Shape(new RectangleF(0, 0, Width - 1, Height - 1))) using (SolidBrush b = new SolidBrush(BackColor)) g.FillPath(b, p); const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, Title, Big, new Point(Skin.S(16), Skin.S(12)), Skin.Text, F); foreach (KeyValuePair<int, string> l in Lines) TextRenderer.DrawText(g, l.Value, Words, new Rectangle(Skin.S(16), l.Key, Skin.S(96), Skin.S(30)), Skin.Muted, F | TextFormatFlags.VerticalCenter);
        if (Note != "") TextRenderer.DrawText(g, Note, Words, new Rectangle(Skin.S(16), Height - Skin.S(48), Width - Skin.S(32), Skin.S(42)), Bad ? Skin.Warm : Skin.Muted, F | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
    }
}

partial class Form1
{
    // one side of the page: the outputs or the microphones
    class SoundSide
    {
        public bool Input; public SoundCard Card = new SoundCard(); public Pick Main = new Pick(), Calls = new Pick(), Quality = new Pick(); public Slide Volume = new Slide(); public Label Number = new Label(); public Button Mute = new Button(), Extra = new Button(); public Pick Other;
        public List<SoundDevice> All = new List<SoundDevice>(); public List<SoundFormat> Formats = new List<SoundFormat>(); public SoundDevice Now; public string Sig = ""; public SoundListen Ear;
    }
    class SoundRow { public string Name; public List<SoundProgram> Parts; public Label Title = new Label(), Number = new Label(); public Slide Volume = new Slide(); public Button Mute = new Button(); }

    readonly Panel soundPanel = new Panel(), soundList = new Panel(); readonly SoundCard soundCard = new SoundCard(); readonly System.Windows.Forms.Timer soundTick = new System.Windows.Forms.Timer { Interval = 50 }; SoundSide soundOut, soundIn; readonly List<SoundRow> soundRows = new List<SoundRow>();
    bool soundFill, soundWait; int soundBeat, soundKey; string soundProgs = "";
    static string SoundSaved(string n) { try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCSensorHub", n, null) as string; } catch (Exception) { return null; } }
    static void SoundSave(string n, string v) { if (TestMode == 0) try { Registry.SetValue(@"HKEY_CURRENT_USER\Software\PCSensorHub", n, v ?? ""); } catch (Exception) { } }

    void BuildSound()
    {
        soundKey = Setting("KeySound", 0); soundPanel.Dock = DockStyle.Fill; soundPanel.Visible = false; soundPanel.BackColor = Skin.Back; soundPanel.AccessibleName = "Sound"; soundOut = SoundMake(false); soundIn = SoundMake(true);
        soundCard.Title = "Programs"; soundList.BackColor = Skin.Panel; soundList.AutoScroll = true; soundList.HandleCreated += delegate { SetWindowTheme(soundList.Handle, "DarkMode_Explorer", null); }; soundCard.Controls.Add(soundList); soundPanel.Controls.Add(soundCard); soundPanel.Resize += delegate { SoundLayout(); };
        soundTick.Tick += delegate { if (view != 24) { soundTick.Stop(); SoundQuiet(); return; } if (!drawn) { SoundQuiet(); return; } SoundLevels(); if (++soundBeat % 20 == 0) { SoundFill(soundOut, false); SoundFill(soundIn, false); SoundPrograms(); } };
    }
    SoundSide SoundMake(bool input)
    {
        SoundSide s = new SoundSide { Input = input }; s.Card.Title = input ? "Microphone" : "Output"; string who = input ? "Microphone" : "Output"; int w = Skin.S(100);
        Drop(s.Main, who + " device", new[] { "-" }, w); Drop(s.Calls, who + " device for calls", new[] { "-" }, w); Drop(s.Quality, who + " quality", new[] { "-" }, w); s.Volume.AccessibleName = who + " volume"; Flat(s.Mute); s.Mute.Text = "Mute"; Flat(s.Extra); s.Number.ForeColor = Skin.Text; s.Number.BackColor = Skin.Panel; s.Number.TextAlign = ContentAlignment.MiddleRight;
        List<Control> c = new List<Control> { s.Main, s.Calls, s.Volume, s.Number, s.Mute, s.Quality, s.Extra }; string[] words = { "Device", "For calls", "Volume", "Quality", input ? "Try it" : "Hotkey" }; for (int i = 0; i < 5; i++) s.Card.Lines.Add(new KeyValuePair<int, string>(SoundY(i), words[i]));
        s.Main.SelectedIndexChanged += delegate { if (!soundFill) SoundUse(s, s.Main.SelectedIndex, false); }; s.Calls.SelectedIndexChanged += delegate { if (!soundFill) SoundUse(s, s.Calls.SelectedIndex, true); };
        s.Volume.Moved += delegate { if (!soundFill && s.Now != null) SoundTry(s, delegate { s.Now.Volume = s.Volume.At; }); s.Number.Text = Math.Round(s.Volume.At * 100) + " %"; }; s.Mute.Click += delegate { if (s.Now != null) { SoundTry(s, delegate { s.Now.Mute = !s.Now.Mute; }); SoundFill(s, false); } };
        s.Quality.SelectedIndexChanged += delegate { if (soundFill || s.Now == null) return; SoundFormat f = s.Formats[s.Quality.SelectedIndex], was = Sound.Format(s.Now); if (SoundTry(s, delegate { Sound.SetFormat(s.Now, f); })) SoundNote("format|" + s.Now.Id, s.Now.Name, was + " to " + f, Convert.ToBase64String(was.Raw)); string note = s.Card.Note; bool bad = s.Card.Bad; SoundFill(s, true); if (bad) s.Card.Say(note, true); };
        if (input) { s.Extra.Text = "Test Microphone"; s.Extra.Click += delegate { if (s.Ear != null) SoundQuiet(); else SoundTry(s, delegate { s.Ear = new SoundListen(s.Now); }); SoundHear(); }; }
        else
        {
            s.Other = new Pick(); Drop(s.Other, "Second output for the hotkey", new[] { "-" }, w); c.Add(s.Other); s.Extra.AccessibleName = "Hotkey that switches the output"; s.Extra.Text = HotKey.Name(soundKey);
            s.Other.SelectedIndexChanged += delegate { if (!soundFill) SoundSave("SoundOther", s.All[s.Other.SelectedIndex].Id); }; s.Extra.Click += delegate { soundWait = true; HotKey.Clear(Handle, 3); s.Extra.Text = "Press the new keys..."; s.Card.Say("Esc keeps the old one. Delete turns the hotkey off.", false); };
        }
        s.Card.Controls.AddRange(c.ToArray()); foreach (Pick p in c.OfType<Pick>()) { p.AutoSize = false; p.TextAlign = ContentAlignment.MiddleLeft; } soundPanel.Controls.Add(s.Card); return s;
    }
    static int SoundY(int line) { return Skin.S(48 + line * 40); }
    void SoundLayout()
    {
        int gap = Skin.S(12), left = Skin.S(8), w = (soundPanel.Width - left - 2 * gap) / 2, h = Skin.S(304), x = Skin.S(112), row = Skin.S(30); if (w < Skin.S(260)) return;
        foreach (SoundSide s in new[] { soundOut, soundIn })
        {
            s.Card.SetBounds(s.Input ? left + w + gap : left, Skin.S(4), w, h); int r = w - x - Skin.S(16); s.Main.SetBounds(x, SoundY(0), r, row); s.Calls.SetBounds(x, SoundY(1), r, row); int m = Skin.S(74), n = Skin.S(48); s.Volume.SetBounds(x - Skin.S(9), SoundY(2), r - m - n - Skin.S(6) + Skin.S(9), row); s.Number.SetBounds(x + r - m - n - Skin.S(8), SoundY(2), n, row); s.Mute.SetBounds(x + r - m, SoundY(2), m, row);
            s.Quality.SetBounds(x, SoundY(3), r, row); if (s.Input) s.Extra.SetBounds(x, SoundY(4), Math.Min(r, Skin.S(170)), row); else { int k = Math.Min(Skin.S(170), r / 2); s.Extra.SetBounds(x, SoundY(4), k, row); s.Other.SetBounds(x + k + Skin.S(8), SoundY(4), r - k - Skin.S(8), row); }
        }
        int top = h + Skin.S(4) + gap; soundCard.SetBounds(left, top, 2 * w + gap, Math.Max(Skin.S(90), soundPanel.Height - top - gap)); soundList.SetBounds(Skin.S(8), Skin.S(44), soundCard.Width - Skin.S(16), soundCard.Height - Skin.S(52)); SoundRowsLayout();
    }
    void SoundRowsLayout()
    {
        int w = soundList.ClientSize.Width, y = soundList.AutoScrollPosition.Y, name = Math.Min(Skin.S(230), w / 3); foreach (SoundRow r in soundRows) { r.Title.SetBounds(Skin.S(8), y, name, Skin.S(34)); r.Mute.SetBounds(w - Skin.S(84), y + Skin.S(2), Skin.S(74), Skin.S(30)); r.Number.SetBounds(w - Skin.S(142), y, Skin.S(48), Skin.S(34)); r.Volume.SetBounds(name + Skin.S(12), y, w - name - Skin.S(160), Skin.S(34)); y += Skin.S(38); }
    }

    void SoundView(int v) { bool on = v == 24; soundPanel.Visible = on; if (!on) { if (soundWait) SoundKeyDone("", false); SoundQuiet(); return; } SoundLayout(); SoundFill(soundOut, true); SoundFill(soundIn, true); SoundPrograms(); soundTick.Start(); }
    void SoundQuiet() { if (soundIn.Ear != null) { soundIn.Ear.Dispose(); soundIn.Ear = null; SoundHear(); } }   // the microphone is let go as soon as nobody looks
    void SoundHear() { bool on = soundIn.Ear != null; soundIn.Extra.Text = on ? "Stop" : "Test Microphone"; if (on) soundIn.Card.Say("Talk, and the bar in the volume slider moves. Nothing is recorded or kept.", false); else if (!soundIn.Card.Bad) soundIn.Card.Say("", false); }
    bool SoundTry(SoundSide s, Action a) { try { if (s.Now == null) return false; a(); if (s.Card.Bad) s.Card.Say("", false); return true; } catch (Exception e) { s.Card.Say(e is COMException ? "Windows didn't allow that. " + e.Message : e.Message, true); return false; } }
    void SoundNote(string id, string name, string what, string old) { if (TestMode == 0) Note("Sound", id, name, what, old); }

    void SoundUse(SoundSide s, int i, bool calls)
    {
        if (i < 0 || i >= s.All.Count) return; string was = Sound.Default(s.Input, calls), old = s.All.Where(x => x.Id == was).Select(x => x.Name).FirstOrDefault() ?? "None"; SoundDevice d = s.All[i];
        if (SoundTry(s, delegate { Sound.SetDefault(d.Id, calls); })) SoundNote("default|" + (calls ? "calls" : "main"), (s.Input ? "Microphone" : "Sound output") + (calls ? " for calls" : ""), old + " to " + d.Name, was); SoundFill(s, true);
    }
    void SoundFill(SoundSide s, bool all)   // also follows what is changed in Windows, and devices that come and go
    {
        if (s.Volume.Dragging) return; soundFill = true;
        try
        {
            string a = Sound.Default(s.Input, false), b = Sound.Default(s.Input, true); List<SoundDevice> l = Sound.List(s.Input); string sig = a + b + string.Join("|", l.Select(x => x.Id));
            if (all || sig != s.Sig)
            {
                if (sig != s.Sig && s.Ear != null) SoundQuiet(); s.Sig = sig; s.All = l; s.Now = l.FirstOrDefault(x => x.Id == a); string[] names = l.Count == 0 ? new[] { s.Input ? "No microphone" : "No output" } : l.Select(x => x.Name).ToArray();
                SoundPut(s.Main, names, l.FindIndex(x => x.Id == a)); SoundPut(s.Calls, names, l.FindIndex(x => x.Id == b)); foreach (Control c in new Control[] { s.Main, s.Calls, s.Volume, s.Mute, s.Quality, s.Extra }) c.Enabled = l.Count > 0; bool guess = false;
                if (s.Now != null) { SoundFormat f = Sound.Format(s.Now); s.Formats = Sound.Formats(s.Now); guess = Sound.Guessed; SoundPut(s.Quality, s.Formats.Select(x => x.ToString()).ToArray(), s.Formats.FindIndex(x => x.ToString() == f.ToString())); }
                if (s.Other != null && l.Count > 0) { string o = SoundSaved("SoundOther"); int n = l.FindIndex(x => x.Id == o); if (n < 0) n = l.FindIndex(x => x.Id != a); SoundPut(s.Other, names, Math.Max(0, n)); s.Other.Enabled = l.Count > 1; }
                if (s.Ear == null && !soundWait) s.Card.Say(guess ? "Exclusive mode is off, so this device can't say which qualities it has. If one doesn't work, the old one comes back." : "", false);
            }
            if (s.Now != null) { s.Volume.At = s.Now.Volume; s.Number.Text = Math.Round(s.Volume.At * 100) + " %"; bool m = s.Now.Mute; s.Volume.Dim = m; SoundMuted(s.Mute, m); }
        }
        catch (Exception e) { s.Card.Say("Windows' sound service didn't answer. " + e.Message, true); } finally { soundFill = false; }
    }
    static void SoundPut(Pick p, string[] items, int at) { p.Fill(items); if (at >= 0) p.SelectedIndex = at; else p.Text = "None  \u25BE"; p.Repaint(); }
    static void SoundMuted(Button b, bool m) { b.Text = m ? "Muted" : "Mute"; b.ForeColor = m ? Skin.Warm : Skin.Text; }
    void SoundLevels()
    {
        try { if (soundOut.Now != null) soundOut.Volume.Feed(soundOut.Now.Level); if (soundIn.Now != null) soundIn.Volume.Feed(soundIn.Now.Level); } catch (Exception) { } foreach (SoundRow r in soundRows) try { r.Volume.Feed(r.Parts.Max(p => p.Level)); } catch (Exception) { }
    }

    // ---- the volume of each program
    void SoundPrograms()
    {
        if (soundOut.Now == null || soundRows.Any(r => r.Volume.Dragging)) return; List<SoundProgram> l; try { l = SoundProgram.List(soundOut.Now); } catch (Exception) { return; }
        List<IGrouping<string, SoundProgram>> g = l.GroupBy(p => p.Name).OrderBy(p => p.Key == "System Sounds" ? 0 : 1).ThenBy(p => p.Key).ToList(); string sig = string.Join("|", g.Select(x => x.Key));
        if (sig != soundProgs || soundRows.Count != g.Count)
        {
            soundProgs = sig; soundList.SuspendLayout(); foreach (SoundRow r in soundRows) foreach (Control c in new Control[] { r.Title, r.Number, r.Volume, r.Mute }) { soundList.Controls.Remove(c); c.Dispose(); } soundRows.Clear();
            foreach (IGrouping<string, SoundProgram> x in g)
            {
                SoundRow r = new SoundRow { Name = x.Key }; r.Title.Text = x.Key; r.Title.AutoEllipsis = true; r.Title.ForeColor = Skin.Text; r.Title.TextAlign = ContentAlignment.MiddleLeft; r.Number.ForeColor = Skin.Text; r.Number.TextAlign = ContentAlignment.MiddleRight; r.Volume.AccessibleName = x.Key + " volume"; Flat(r.Mute); r.Mute.AccessibleName = "Mute " + x.Key;
                r.Volume.Moved += delegate { if (soundFill) return; foreach (SoundProgram p in r.Parts) try { p.Volume = r.Volume.At; } catch (Exception) { } r.Number.Text = Math.Round(r.Volume.At * 100) + " %"; }; r.Mute.Click += delegate { bool m = true; try { m = !r.Parts[0].Mute; } catch (Exception) { } foreach (SoundProgram p in r.Parts) try { p.Mute = m; } catch (Exception) { } SoundPrograms(); };
                soundRows.Add(r); soundList.Controls.AddRange(new Control[] { r.Title, r.Number, r.Volume, r.Mute });
            }
            soundList.ResumeLayout(); SoundRowsLayout(); soundCard.Say(g.Count == 0 ? "No program has used this output yet." : "", false);
        }
        soundFill = true; try { foreach (SoundRow r in soundRows) { r.Parts = g.First(x => x.Key == r.Name).ToList(); r.Volume.At = r.Parts[0].Volume; r.Number.Text = Math.Round(r.Volume.At * 100) + " %"; bool m = r.Parts[0].Mute; r.Volume.Dim = m; SoundMuted(r.Mute, m); } } catch (Exception) { } finally { soundFill = false; }
    }

    // ---- the hotkey
    bool SoundPressed(Keys k)
    {
        Keys key = k & Keys.KeyCode; if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin) return true; if (k == Keys.Escape) { SoundKeyDone("Nothing changed.", false); return true; }
        int v = k == Keys.Delete ? 0 : ((k & Keys.Alt) != 0 ? 1 : 0) << 16 | ((k & Keys.Control) != 0 ? 2 : 0) << 16 | ((k & Keys.Shift) != 0 ? 4 : 0) << 16 | (int)key;
        if (v != 0 && !HotKey.Fine(v)) { soundOut.Card.Say("Add Ctrl or Alt, or use a function key. A plain key would stop working in your games.", true); return true; } if (v != 0 && (v == captureKey || v == overlayKey)) { soundOut.Card.Say("That's already used for " + (v == captureKey ? "captures." : "the overlay."), true); return true; }
        bool free = HotKey.Set(Handle, 9, v); HotKey.Clear(Handle, 9); if (!free) { soundOut.Card.Say(HotKey.Name(v) + " is taken by Windows or another program. Try a different one.", true); return true; }
        soundKey = v; if (TestMode == 0) Remember("KeySound", v); SoundKeyDone(v == 0 ? "The hotkey is off." : "Press " + HotKey.Name(v) + " to switch between this output and the one next to the hotkey, also in a game.", false); return true;
    }
    void SoundKeyDone(string say, bool bad) { soundWait = false; soundOut.Extra.Text = HotKey.Name(soundKey); soundOut.Card.Say(say, bad); SetKeys(); }
    void SoundSwitch()   // to the second output, and back to the one that was used before it
    {
        try
        {
            List<SoundDevice> l = Sound.List(false); string now = Sound.Default(false, false), calls = Sound.Default(false, true), other = SoundSaved("SoundOther"), back = SoundSaved("SoundBack"); SoundDevice to = l.FirstOrDefault(x => x.Id == other && x.Id != now); if (to != null) SoundSave("SoundBack", now); else to = l.FirstOrDefault(x => x.Id == back && x.Id != now) ?? l.FirstOrDefault(x => x.Id != now); if (to == null) return;
            Sound.SetDefault(to.Id, false); if (calls == now) Sound.SetDefault(to.Id, true); tray.ShowBalloonTip(2000, "Sound output", to.Name, ToolTipIcon.None); if (view == 24) SoundFill(soundOut, true);
        }
        catch (Exception e) { tray.ShowBalloonTip(4000, "The output wasn't switched", e.Message, ToolTipIcon.Warning); }
    }

    // ---- the phone. The link has checked that it may change the sound
    Dictionary<string, object> PhoneSound(string what, string[] p)
    {
        string said = ""; bool input = p[0] == "in"; int n = int.Parse(p[1]); string id = p[2];
        try
        {
            if (what == "device" || what == "calls")
            {
                bool calls = what == "calls"; SoundDevice d = Sound.List(input).FirstOrDefault(x => x.Id == id); if (d == null) said = "That device isn't connected anymore."; else
                { string was = Sound.Default(input, calls), other = Sound.Default(input, true); Sound.SetDefault(id, calls); if (!calls && other == was) Sound.SetDefault(id, true); SoundNote("default|" + (calls ? "calls" : "main"), (input ? "Microphone" : "Sound output") + (calls ? " for calls" : ""), "To " + d.Name + ", from the phone", was); }   // calls move along, unless they had a device of their own
            }
            else if (what == "volume" || what == "mute") { string now = Sound.Default(input, false); SoundDevice d = Sound.List(input).FirstOrDefault(x => x.Id == now); if (d != null && n >= 0) { if (what == "volume") d.Volume = n / 100f; else d.Mute = n > 0; } }
            else if (what != "state" && n >= 0) { string now = Sound.Default(false, false); SoundDevice d = Sound.List(false).FirstOrDefault(x => x.Id == now); if (d != null) foreach (SoundProgram s in SoundProgram.List(d).Where(x => x.Name == id)) { if (what == "program-volume") s.Volume = n / 100f; else s.Mute = n > 0; } }
        }
        catch (Exception e) { said = "Windows didn't allow that. " + e.Message; }
        Dictionary<string, object> o = new Dictionary<string, object> { { "said", said } }; object[] programs = new object[0];
        foreach (bool mic in new[] { false, true }) try
        {
            string main = Sound.Default(mic, false); List<SoundDevice> l = Sound.List(mic); SoundDevice d = l.FirstOrDefault(x => x.Id == main);
            o[mic ? "in" : "out"] = new Dictionary<string, object> { { "devices", l.Select(x => new object[] { x.Id, x.Name }).ToArray() }, { "main", main ?? "" }, { "calls", Sound.Default(mic, true) ?? "" }, { "volume", d == null ? 0 : (int)Math.Round(d.Volume * 100) }, { "mute", d != null && d.Mute } };
            if (!mic && d != null) programs = SoundProgram.List(d).GroupBy(x => x.Name).OrderBy(g => g.Key == "System Sounds" ? 0 : 1).ThenBy(g => g.Key).Take(40).Select(g => (object)new object[] { g.Key, (int)Math.Round(g.First().Volume * 100), g.First().Mute }).ToArray();
        }
        catch (Exception) { }
        o["programs"] = programs; return o;
    }

    static int SoundUndo(Change c)
    {
        string[] p = c.Id.Split(new[] { '|' }, 2); if (p[0] == "default") { if (!Sound.List(false).Concat(Sound.List(true)).Any(x => x.Id == c.Old)) throw new Exception("The device it was before isn't connected."); Sound.SetDefault(c.Old, p[1] == "calls"); return 0; }
        SoundDevice d = Sound.List(false).Concat(Sound.List(true)).FirstOrDefault(x => x.Id == p[1]); if (d == null) throw new Exception("The device isn't connected."); Sound.SetFormat(d, Sound.Read(Convert.FromBase64String(c.Old))); return 0;
    }
}

// a program that plays sound on one output
class SoundProgram
{
    ISimpleAudioVolume vol; Sound.IAudioMeterInformation meter; public string Name; static Guid none = Guid.Empty; static readonly Dictionary<uint, string> names = new Dictionary<uint, string>();
    public float Volume { get { float v; Sound.Ok(vol.GetMasterVolume(out v)); return v; } set { Sound.Ok(vol.SetMasterVolume(value, ref none)); } }
    public bool Mute { get { bool m; Sound.Ok(vol.GetMute(out m)); return m; } set { Sound.Ok(vol.SetMute(value, ref none)); } }
    public float Level { get { float v; return meter.GetPeakValue(out v) == 0 ? v : 0; } }

    public static List<SoundProgram> List(SoundDevice d)
    {
        List<SoundProgram> l = new List<SoundProgram>(); IAudioSessionManager2 m = (IAudioSessionManager2)Sound.Open(d.Dev, typeof(IAudioSessionManager2)); IAudioSessionEnumerator e; Sound.Ok(m.GetSessionEnumerator(out e)); int n; Sound.Ok(e.GetCount(out n));
        for (int i = 0; i < n; i++)
        {
            object o; if (e.GetSession(i, out o) < 0) continue; IAudioSessionControl2 c = (IAudioSessionControl2)o; int state; uint pid; if (c.GetState(out state) < 0 || state == 2 || c.GetProcessId(out pid) < 0) continue; string name = c.IsSystemSoundsSession() == 0 || pid == 0 ? "System Sounds" : NameOf(pid); if (name == null) continue;
            l.Add(new SoundProgram { Name = name, vol = (ISimpleAudioVolume)o, meter = (Sound.IAudioMeterInformation)o });
        }
        return l;
    }
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, uint pid); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h); [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, int f, StringBuilder b, ref int n);
    static string NameOf(uint pid)   // from the program's file. Only its path is asked for, which games allow
    {
        string t; if (names.TryGetValue(pid, out t)) return t; IntPtr h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return null; string path = null; try { int n = 1000; StringBuilder b = new StringBuilder(n); if (QueryFullProcessImageNameW(h, 0, b, ref n)) path = b.ToString(); } finally { CloseHandle(h); } if (path == null) return null;
        try { t = (FileVersionInfo.GetVersionInfo(path).FileDescription ?? "").Trim(); } catch (Exception) { } if (string.IsNullOrEmpty(t) || t.Length > 60) t = Path.GetFileNameWithoutExtension(path); if (names.Count > 300) names.Clear(); names[pid] = t; return t;
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAudioSessionManager2 { [PreserveSig] int GetAudioSessionControl(IntPtr g, int f, IntPtr o); [PreserveSig] int GetSimpleAudioVolume(IntPtr g, int f, IntPtr o); [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAudioSessionEnumerator { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2 { [PreserveSig] int GetState(out int s); [PreserveSig] int GetDisplayName(IntPtr p); [PreserveSig] int SetDisplayName(IntPtr p, IntPtr g); [PreserveSig] int GetIconPath(IntPtr p); [PreserveSig] int SetIconPath(IntPtr p, IntPtr g); [PreserveSig] int GetGroupingParam(IntPtr p); [PreserveSig] int SetGroupingParam(IntPtr p, IntPtr g); [PreserveSig] int RegisterAudioSessionNotification(IntPtr p); [PreserveSig] int UnregisterAudioSessionNotification(IntPtr p); [PreserveSig] int GetSessionIdentifier(IntPtr p); [PreserveSig] int GetSessionInstanceIdentifier(IntPtr p); [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int IsSystemSoundsSession(); }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISimpleAudioVolume { [PreserveSig] int SetMasterVolume(float v, ref Guid g); [PreserveSig] int GetMasterVolume(out float v); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid g); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }
}
