// RevoScope - newer versions of installed apps, through Windows' own package manager (winget). Asks only when you click.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

class Up { public string Id, Name, Have, New; }

static class Winget
{
    static string Exe { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"); } }
    public static bool There { get { return File.Exists(Exe); } }
    static int Go(string args, out string text)
    {
        ProcessStartInfo i = new ProcessStartInfo(Exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        using (Process p = Process.Start(i)) { StringBuilder bad = new StringBuilder(); p.ErrorDataReceived += delegate(object o, DataReceivedEventArgs e) { if (e.Data != null) bad.AppendLine(e.Data); }; p.BeginErrorReadLine(); text = p.StandardOutput.ReadToEnd(); p.WaitForExit(); text += bad; return p.ExitCode; }
    }
    // the table is read from the right, because names have spaces and the headings change with the language
    static readonly Regex Row = new Regex(@"^(?<name>\S.*?)\s+(?<id>[\w+\-]+(\.[\w+\-]+)+|[0-9A-Z]{12,14})\s+(?<have>([<>] )?\S+)\s+(?<new>[vV]?\d\S*)(\s+(?<src>winget|msstore))?\s*$");
    public static List<Up> Read(string text)
    {
        List<Up> l = new List<Up>(); bool table = false;
        foreach (string raw in text.Split('\n')) { string s = raw.TrimEnd('\r', ' '); int r = s.LastIndexOf('\r'); if (r >= 0) s = s.Substring(r + 1); if (Regex.IsMatch(s, @"^-{20,}$")) { table = true; continue; } if (!table) continue; Match m = Row.Match(s); if (!m.Success || !m.Groups["id"].Value.Contains(".") && m.Groups["src"].Value != "msstore") continue; string id = m.Groups["id"].Value; if (!l.Any(x => x.Id == id)) l.Add(new Up { Id = id, Name = m.Groups["name"].Value.Trim(), Have = m.Groups["have"].Value.TrimStart('<', '>', ' '), New = m.Groups["new"].Value }); }
        return l;
    }
    public static List<Up> Find(out string bad) { string t; int rc = Go("upgrade --include-unknown --accept-source-agreements --disable-interactivity", out t); List<Up> l = Read(t); bad = rc == 0 || l.Count > 0 || rc == unchecked((int)0x8A15002B) ? null : "winget ended with code 0x" + rc.ToString("X8") + "."; return l; }
    public static string Update(string id)   // null when it worked
    {
        if (!Regex.IsMatch(id, @"^[\w+\-.]+$")) return "Unknown app"; string t; int rc = Go("upgrade --id " + id + " --exact --silent --include-unknown --accept-source-agreements --accept-package-agreements --disable-interactivity", out t);
        switch (unchecked((uint)rc)) { case 0: case 0x8A150109: case 0x8A15010B: return null; case 0x8A15002B: return "no newer version fits this PC"; case 0x8A150102: return "another installer is running"; case 0x8A150101: case 0x8A150103: case 0x8A150111: return "the app is open. Close it and try again"; case 0x8A15010C: case 0x800704C7: return "it was cancelled"; case 0x8A15010D: return "another version is already installed"; case 0x8A150011: return "the download didn't match its fingerprint, so it was refused"; case 0x8A150008: return "the download failed"; default: return "code 0x" + rc.ToString("X8"); }
    }
}

partial class Form1
{
    readonly Button upOne = new Button(), upAll = new Button(); List<Up> ups; bool upBusy; string upText;
    void BuildUps() { upOne.Text = "Update"; upAll.Text = "Check for Updates"; foreach (Button b in new[] { upOne, upAll }) { b.AutoSize = true; Flat(b); b.Visible = false; } upOne.Click += delegate { Soft s = PickedSoft(); Up u = s == null ? null : UpOf(s); if (u != null) RunUps(new[] { u }); else Message("Installed Apps", ups == null ? "Check for updates first" : "No update for this one", ups == null ? "Then pick an app that has a newer version." : "Pick an app that shows a version under Newer."); }; upAll.Click += delegate { if (ups != null && ups.Count > 0) RunUps(ups.ToArray()); else CheckUps(); }; }
    Up UpOf(Soft s) { if (ups == null) return null; if (s.Key.StartsWith("W|")) return ups.FirstOrDefault(u => "W|" + u.Id == s.Key); return ups.FirstOrDefault(u => u.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase) && u.Have == s.Version) ?? ups.FirstOrDefault(u => u.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase) && softs.Count(x => x.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase)) == 1); }
    IEnumerable<Soft> Extra() { return ups == null ? new Soft[0] : ups.Where(u => !softs.Any(s => UpOf(s) == u)).Select(u => new Soft { Key = "W|" + u.Id, Name = u.Name, Maker = u.Id.Split('.')[0], Version = u.Have, Remove = "", Quiet = "", Code = "", Folder = "", Kind = "Other" }).ToArray(); }
    public void TestUps() { CheckUps(); }
    void CheckUps()
    {
        if (upBusy) return; if (!Winget.There) { Message("Installed Apps", "winget isn't on this PC", "It comes with App Installer from the Microsoft Store. Install that and try again."); return; } upBusy = true; upText = "Asking winget..."; ShowSofts();
        new Thread(delegate() { string bad = null; List<Up> l = null; try { l = Winget.Find(out bad); } catch (Exception e) { bad = e.Message; } try { BeginInvoke((Action)delegate { upBusy = false; ups = bad == null ? l : null; upText = bad != null ? "winget didn't answer" : l.Count == 0 ? "Everything is up to date" : l.Count + (l.Count == 1 ? " update" : " updates"); if (view == 13) { if (l != null && l.Count > 0 && softBox.SelectedIndex != 3) softBox.SelectedIndex = 3; ShowSofts(); } if (bad != null && showing) Message("Installed Apps", "winget didn't answer", bad); }); } catch { } }) { IsBackground = true }.Start();
    }
    void RunUps(Up[] l)
    {
        if (upBusy || removing) return; if (game != null) { Message("Installed Apps", "A game is running", "Updates slow the PC down and may close programs. Close the game first."); return; }
        using (AskDialog d = new AskDialog("Installed Apps", l.Length == 1 ? "Update " + l[0].Name + "?" : "Update " + l.Length + " apps?", "Downloads from each maker through winget and accepts their license terms for you. Save your work first, because an app that's open may be closed. Windows may ask for permission.", l.Length == 1 ? "Update" : "Update All")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        upBusy = true; ShowSofts(); new Thread(delegate()
        {
            List<string> bad = new List<string>(); int ok = 0; for (int i = 0; i < l.Length; i++) { Up u = l[i]; string at = l.Length == 1 ? "Updating " + u.Name : "Updating " + (i + 1) + " of " + l.Length + ": " + u.Name; try { BeginInvoke((Action)delegate { upText = at; if (view == 13) ShowSofts(); }); } catch { return; } string e; try { e = Winget.Update(u.Id); } catch (Exception x) { e = x.Message; } if (e == null) { ok++; try { BeginInvoke((Action)delegate { Note("App Update", u.Id, u.Name, u.Have + " to " + u.New, null); }); } catch { return; } } else bad.Add(u.Name + ": " + e); }
            try { BeginInvoke((Action)delegate { upBusy = false; softBusy = false; LoadSofts(); CheckUps(); if (!showing) tray.ShowBalloonTip(6000, "App updates", ok + " of " + l.Length + " updated.", ToolTipIcon.Info); else if (bad.Count > 0) Message("Installed Apps", bad.Count + (bad.Count == 1 ? " app wasn't updated" : " apps weren't updated"), string.Join("\r\n", bad.Take(3)) + (bad.Count > 3 ? "\r\nand " + (bad.Count - 3) + " more" : "")); }); } catch { }
        }) { IsBackground = true }.Start();
    }
}
