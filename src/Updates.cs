// RevoScope - version number and updates: asks GitHub for a newer release, checks the download's SHA-256 and hands over to its setup file.
// Nothing is ever installed without a click, and never while a game runs.
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class Release { public Version V; public string Url, Sha, Notes, Page; public long Size; }

static class Updates
{
    const string Feed = "https://api.github.com/repos/ItsJustRevo/revoscope/releases?per_page=50", Files = "https://github.com/ItsJustRevo/revoscope/releases/download/";
    public const string Pages = "https://github.com/ItsJustRevo/revoscope/releases";
    static readonly string Folder = Path.Combine(Path.GetTempPath(), "RevoScope update");
    public static readonly bool Trial = false;   // a version for testers, tagged vX.Y.Z-test. release.ps1 checks this
    public static readonly Version Mine = Three(Assembly.GetExecutingAssembly().GetName().Version);
    static Version Three(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

    static HttpWebRequest Ask(string url)
    {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "RevoScope/" + Mine; r.Timeout = r.ReadWriteTimeout = 20000; return r;
    }

    // the newest release that has a setup file with a published SHA-256, or null when this version is the newest
    public static Release Newer()
    {
        string s; using (WebResponse a = Ask(Feed).GetResponse()) using (StreamReader r = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) s = r.ReadToEnd();
        Release best = null;
        foreach (IDictionary<string, object> o in ((IEnumerable)new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.DeserializeObject(s)).OfType<IDictionary<string, object>>())
        {
            Match m = Regex.Match(Convert.ToString(o["tag_name"]), @"^v(\d+)\.(\d+)\.(\d+)$"); if (!m.Success || Convert.ToBoolean(o["draft"])) continue;
            Version v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)); if (v <= Mine || best != null && v <= best.V) continue;
            foreach (IDictionary<string, object> f in ((IEnumerable)o["assets"]).OfType<IDictionary<string, object>>())
            {
                object d; string url = Convert.ToString(f["browser_download_url"]), sha = f.TryGetValue("digest", out d) ? Convert.ToString(d) : ""; if (Convert.ToString(f["name"]) != "RevoScope-Setup-" + v + ".exe" || !url.StartsWith(Files, StringComparison.Ordinal) || !Regex.IsMatch(sha, "^sha256:[0-9a-f]{64}$")) continue;
                best = new Release { V = v, Url = url, Sha = sha.Substring(7), Size = Convert.ToInt64(f["size"]), Notes = Convert.ToString(o["body"]), Page = Convert.ToString(o["html_url"]) };
            }
        }
        return best;
    }

    public static string Download(Release n, Action<int> done, Func<bool> stop)
    {
        Tidy(); Directory.CreateDirectory(Folder); string file = Path.Combine(Folder, "RevoScope-Setup-" + n.V + ".exe"); byte[] b = new byte[81920]; long got = 0; string sha;
        using (WebResponse a = Ask(n.Url).GetResponse()) using (Stream i = a.GetResponseStream()) using (FileStream o = File.Create(file)) using (SHA256 h = SHA256.Create())
        {
            int k; while ((k = i.Read(b, 0, b.Length)) > 0) { if (stop()) throw new OperationCanceledException(); got += k; if (got > n.Size) break; o.Write(b, 0, k); h.TransformBlock(b, 0, k, null, 0); done((int)(got * 100 / Math.Max(1, n.Size))); }
            h.TransformFinalBlock(b, 0, 0); sha = BitConverter.ToString(h.Hash).Replace("-", "").ToLowerInvariant();
        }
        if (got != n.Size || sha != n.Sha) { Tidy(); throw new IOException("The downloaded file doesn't match the one on GitHub, so it wasn't used. Try again later."); }
        return file;
    }
    public static void Tidy() { try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); } catch { } }

    // release notes as plain text, up to the install part
    public static string Plain(string s)
    {
        s = (s ?? "").Replace("\r", ""); int cut = s.IndexOf("\n## Install", StringComparison.OrdinalIgnoreCase); if (cut < 0) cut = s.IndexOf("\n## SHA", StringComparison.OrdinalIgnoreCase); if (cut > 0) s = s.Substring(0, cut);
        s = Regex.Replace(s, @"(?m)^#+\s*", ""); s = Regex.Replace(s, @"\[([^\]]+)\]\([^)]+\)", "$1"); s = s.Replace("**", "").Replace("`", ""); s = Regex.Replace(s, @"(?m)^- ", "\u2022 "); return Regex.Replace(s, "\n{3,}", "\n\n").Trim().Replace("\n", "\r\n");
    }
}

class UpdateDialog : Form
{
    readonly Release next; readonly Func<bool> playing; readonly Label state = new Label(); readonly Button go = new Button(), later = new Button(); volatile bool stop; bool busy;
    public UpdateDialog(Release n, Func<bool> game)
    {
        next = n; playing = game; Text = "RevoScope Update"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f); ClientSize = new Size(Skin.S(560), Skin.S(430));
        Label title = new Label { Text = "RevoScope " + n.V + " Is Available", Font = new Font("Segoe UI Semibold", 15f), Location = new Point(Skin.S(18), Skin.S(14)), AutoSize = true }, have = new Label { Text = "You have " + Updates.Mine + ". Your settings and saved sessions stay.", ForeColor = Skin.Muted, Location = new Point(Skin.S(20), Skin.S(48)), AutoSize = true };
        TextBox notes = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Skin.Panel, ForeColor = Skin.Text, Text = Updates.Plain(n.Notes), Dock = DockStyle.Fill, AccessibleName = "What's new", TabStop = false }; notes.HandleCreated += delegate { SetWindowTheme(notes.Handle, "DarkMode_Explorer", null); }; Panel box = new Panel { BackColor = Skin.Panel, Padding = new Padding(Skin.S(12), Skin.S(10), 0, Skin.S(10)), Bounds = new Rectangle(Skin.S(20), Skin.S(80), Skin.S(520), Skin.S(264)) }; box.Controls.Add(notes);
        state.SetBounds(Skin.S(20), Skin.S(352), Skin.S(520), Skin.S(22)); state.ForeColor = Skin.Muted; state.Text = "RevoScope closes for a moment and opens again by itself.";
        LinkLabel page = new LinkLabel { Text = "Release Page", LinkColor = Skin.Accent, ActiveLinkColor = Skin.Text, AutoSize = true, Location = new Point(Skin.S(20), Skin.S(392)) }; page.LinkClicked += delegate { try { Process.Start(n.Page.StartsWith(Updates.Pages, StringComparison.Ordinal) ? n.Page : Updates.Pages); } catch { } };
        go.Text = "Update Now"; go.SetBounds(Skin.S(312), Skin.S(384), Skin.S(122), Skin.S(32)); later.Text = "Later"; later.SetBounds(Skin.S(442), Skin.S(384), Skin.S(98), Skin.S(32));
        foreach (Button b in new[] { go, later }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; } go.BackColor = Skin.Accent; go.ForeColor = Skin.Back; go.FlatAppearance.BorderColor = Skin.Accent;
        go.Click += delegate { Start(); }; later.Click += delegate { stop = true; if (!busy) Close(); }; CancelButton = later; Controls.AddRange(new Control[] { title, have, box, state, page, go, later }); FormClosing += delegate { stop = true; };
    }
    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);
    void Say(string s, bool bad) { state.Text = s; state.ForeColor = bad ? Skin.Hot : Skin.Muted; }
    void Start()
    {
        if (busy) return; if (playing()) { Say("Quit your game first, so its session report isn't lost.", true); return; }
        busy = true; stop = false; go.Enabled = false; later.Text = "Cancel"; Say("Downloading...", false); int shown = -1;
        new Thread(delegate()
        {
            string file = null, bad = null;
            try { file = Updates.Download(next, p => { if (p != shown) { shown = p; Post(delegate { Say("Downloading... " + p + "%", false); }); } }, () => stop); } catch (OperationCanceledException) { bad = ""; } catch (Exception e) { bad = e is WebException ? "The download didn't work. Check your internet connection and try again." : e.Message; }
            Post(delegate { Finish(file, bad); });
        }) { IsBackground = true }.Start();
    }
    void Post(Action a) { try { BeginInvoke(a); } catch { } }
    void Finish(string file, string bad)
    {
        busy = false; go.Enabled = true; later.Text = "Later"; if (bad != null) { Say(bad.Length == 0 ? "Cancelled. Nothing was changed." : bad, bad.Length > 0); return; }
        if (playing()) { Say("Quit your game first, so its session report isn't lost.", true); return; }
        try { Say("Installing...", false); go.Enabled = later.Enabled = false; Process.Start(new ProcessStartInfo(file, "/update") { UseShellExecute = true, Verb = "runas" }); }   // setup closes this window, installs and opens the new version
        catch (Win32Exception e) { go.Enabled = later.Enabled = true; Say(e.NativeErrorCode == 1223 ? "Windows wasn't given permission, so nothing was changed." : e.Message, true); }
    }
}

partial class Form1
{
    readonly Label versionLabel = new Label(); readonly Button updateButton = new Button(); readonly System.Windows.Forms.Timer updateTimer = new System.Windows.Forms.Timer(); ToolStripMenuItem updateItem; Release newer; bool looking, updateTip;

    void BuildUpdates(ContextMenuStrip menu)
    {
        bool copy = !Application.StartupPath.Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RevoScope"), StringComparison.OrdinalIgnoreCase); versionLabel.Text = "RevoScope " + Updates.Mine + (copy ? " TEST" : ""); versionLabel.Dock = DockStyle.Right; versionLabel.AutoSize = false; versionLabel.Width = Skin.S(copy ? 220 : 150); versionLabel.TextAlign = ContentAlignment.MiddleRight; versionLabel.Padding = new Padding(0, 0, Skin.S(14), 0); versionLabel.ForeColor = copy ? Skin.Hot : Skin.Muted; status.Controls.Add(versionLabel);
        updateItem = new ToolStripMenuItem("") { Visible = false }; updateItem.Click += delegate { Reveal(); ShowUpdate(); }; menu.Items.Insert(1, updateItem);
        tray.BalloonTipClicked += delegate { if (updateTip) { updateTip = false; Reveal(); ShowUpdate(); } }; tray.BalloonTipClosed += delegate { updateTip = false; };
        updateTimer.Interval = 15000; updateTimer.Tick += delegate { updateTimer.Interval = 6 * 3600 * 1000; if (Setting("CheckUpdates", 1) == 1) LookForUpdate(false); }; if (TestMode == 0) { updateTimer.Start(); Updates.Tidy(); }
    }
    void LookForUpdate(bool asked)
    {
        if (looking) return; looking = true;
        new Thread(delegate()
        {
            Release n = null; string bad = null; try { n = Updates.Newer(); } catch (Exception e) { bad = e.Message; }
            try
            {
                BeginInvoke((Action)delegate
                {
                    looking = false; if (bad == null) SetNewer(n); if (asked) { if (bad != null) MessageBox.Show(this, "GitHub couldn't be reached, so RevoScope can't tell if there is a newer version.\n\n" + bad, "RevoScope", MessageBoxButtons.OK, MessageBoxIcon.Warning); else if (n == null) MessageBox.Show(this, "You have the newest version, " + Updates.Mine + ".", "RevoScope", MessageBoxButtons.OK, MessageBoxIcon.Information); else ShowUpdate(); return; }
                    int code = n == null ? 0 : n.V.Major * 1000000 + n.V.Minor * 1000 + n.V.Build; if (n != null && !Visible && game == null && Setting("UpdateTold", 0) != code) { Remember("UpdateTold", code); updateTip = true; tray.ShowBalloonTip(8000, "RevoScope " + n.V + " is available", "Click here to see what's new and update.", ToolTipIcon.Info); }   // once for each version, never during a game
                });
            }
            catch { }
        }) { IsBackground = true }.Start();
    }
    void SetNewer(Release n)
    {
        newer = n; updateItem.Visible = updateButton.Visible = n != null; if (n != null) { updateItem.Text = "Update to " + n.V + "..."; updateButton.Text = "Update to " + n.V; } header.PerformLayout();
    }
    void ShowUpdate() { if (upBusy && ups != null || running != null || cleaning || deadBusy && view == 20 && dead != null) { Message("Update", "Something is still running", "Wait for the repair or cleanup to finish, then update."); return; } if (newer != null) using (UpdateDialog d = new UpdateDialog(newer, () => game != null)) d.ShowDialog(this); }
    public void TestUpdate() { SetNewer(new Release { V = new Version(9, 9, 9), Notes = "**Beta.** Example notes.\n\n## What's new\n\n- One `thing`\n- Another thing\n\n## Install or update\n\nx", Page = "", Url = "", Sha = "" }); }   // test mode
    public Form TestDialog() { UpdateDialog d = new UpdateDialog(newer, () => false); d.Show(this); return d; }
}
