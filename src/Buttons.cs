// RevoScope - every button of the app. This class carries the same name as the one of Windows, so all windows use it without a change.
// They are rounded, the main button of a page stands out, and those that delete or end something are red.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

class Button : System.Windows.Forms.Button
{
    public int Role;   // 1 the main button of a page, 2 deletes or ends something
    bool over, down;

    protected override void OnMouseEnter(EventArgs e) { over = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { over = down = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { down = e.Button == MouseButtons.Left; base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); Invalidate(); }
    public void Press() { if (Enabled) OnClick(EventArgs.Empty); }   // also while the button is hidden, for the More menu

    public static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    static bool Same(Color a, Color b) { return a.ToArgb() == b.ToArgb(); }

    // rounded corners, also for selections and the number strip
    public static GraphicsPath Shape(RectangleF r)
    {
        GraphicsPath p = new GraphicsPath(); float most = Math.Min(r.Width, r.Height) / 2;
        float d = 2 * Math.Min(Skin.S(8), most); if (d < 1) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (FlatStyle != FlatStyle.Flat) { base.OnPaint(e); return; }
        Graphics g = e.Graphics; Color ground = Skin.Back; for (Control c = Parent; c != null; c = c.Parent) if (c.BackColor.A == 255) { ground = c.BackColor; break; }
        g.Clear(ground); Color edge = FlatAppearance.BorderColor, fill, text = ForeColor; bool rim = FlatAppearance.BorderSize > 0 && !Same(edge, Skin.Line);
        if (Role == 1) { fill = Same(edge, Skin.Hot) ? Skin.Hot : Skin.Accent; text = Skin.Back; rim = false; }
        else if (Role == 2) { fill = Mix(Skin.Panel, Skin.Hot, 0.16); if (!Same(text, Skin.Muted)) text = Mix(Skin.Hot, Color.White, 0.35); }
        else fill = Same(BackColor, Skin.Panel) || Same(BackColor, ground) ? Mix(Skin.Panel, Skin.Line, 0.55) : BackColor;
        if (!Enabled) { fill = Mix(ground, Skin.Panel, 0.7); text = Mix(ground, Skin.Muted, 0.7); rim = false; }
        else if (down) fill = Mix(fill, Color.Black, 0.14);
        else if (over) fill = Mix(fill, Color.White, 0.09);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = Shape(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f)))
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
            if (rim) using (Pen q = new Pen(edge, Skin.S(1) * 1.4f)) g.DrawPath(q, p);
            if (Focused && ShowFocusCues) using (Pen q = new Pen(Role == 1 ? Skin.Text : Skin.Accent, Skin.S(1) * 1.4f)) g.DrawPath(q, p);
        }
        g.SmoothingMode = SmoothingMode.Default;
        string s = Text ?? ""; TextFormatFlags f = (UseMnemonic ? TextFormatFlags.HidePrefix : TextFormatFlags.NoPrefix) | TextFormatFlags.NoPadding; Rectangle r = new Rectangle(Padding.Left, Padding.Top, Width - Padding.Horizontal, Height - Padding.Vertical);
        bool left = TextAlign == ContentAlignment.MiddleLeft || TextAlign == ContentAlignment.TopLeft || TextAlign == ContentAlignment.BottomLeft, right = TextAlign == ContentAlignment.MiddleRight; if (left) { r.X += Skin.S(4); r.Width -= Skin.S(4); }
        f |= left ? TextFormatFlags.Left : right ? TextFormatFlags.Right : TextFormatFlags.HorizontalCenter;
        if (s.IndexOf('\n') >= 0) { Size m = TextRenderer.MeasureText(g, s, Font, r.Size, f); r.Y += Math.Max(0, (r.Height - m.Height) / 2); } else f |= TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, s, Font, r, text, f);
    }
}

partial class Form1
{
    readonly Pick groundBox = new Pick(); readonly Button moreButton = new Button(); readonly ContextMenuStrip moreMenu = new ContextMenuStrip();

    void BuildLooks()   // the Background menu, More, and which buttons stand out
    {
        Drop(groundBox, "Background of the whole app", new[] { "Original", "Inside the Chip", "Instrument Cluster", "Event Horizon", "Night City", "Reactor", "Retro Terminal" }.Select(s => "Background - " + s).ToArray(), Skin.S(215)); groundBox.SelectedIndex = Math.Max(0, Math.Min(6, Skin.Ground)); GroundMenu();
        groundBox.SelectedIndexChanged += delegate { if (groundBox.SelectedIndex == Skin.Ground) return; Skin.Ground = groundBox.SelectedIndex; if (TestMode == 0) Remember("Background", Skin.Ground); SetLook(Skin.Style, Skin.Scheme); };
        moreButton.Text = "More  \u25BE"; moreButton.AutoSize = true; moreButton.Visible = false; moreButton.AccessibleName = "More: hotkeys, overlay data, preview and the reports folder"; Flat(moreButton);
        moreMenu.ShowImageMargin = false; moreMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColors());
        moreButton.Click += delegate
        {
            moreMenu.Items.Clear(); moreMenu.BackColor = Skin.Panel;
            foreach (Button b in new[] { keysButton, dataButton, preview, folder }) { Button to = b; ToolStripItem i = moreMenu.Items.Add(b.Text.Replace("  \u25BE", ""), null, delegate { BeginInvoke((MethodInvoker)delegate { to.Press(); }); }); i.ForeColor = Skin.Text; i.BackColor = Skin.Panel; }
            moreMenu.Show(moreButton, 0, moreButton.Height);
        };
        foreach (Button b in new[] { captureButton, checkRun, firmRun, cleanRun, runJob }) b.Role = 1;
        foreach (Button b in new[] { delReport, softRemove, endTask, phoneDrop }) b.Role = 2;
    }
    void GroundMenu() { for (int i = 1; i <= 6; i++) groundBox.Offer(i, !Skin.Alike(i)); }   // only what makes a visible difference
    void MoreView(int v) { bool on = v == 5; moreButton.Visible = on; if (v == 5) keysButton.Visible = dataButton.Visible = preview.Visible = folder.Visible = !on; if (v == 5) GlanceView(); }
}
