// RevoScope - the drivers and BIOS this PC uses, how old they are and whether something is wrong with them.
// It installs nothing: Windows Update can be asked for newer drivers, and the maker's own page is one click away.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

class Drv { public string Key, Name, Kind, Maker, Version = "", Note = "", Hw = "", Inf = ""; public DateTime Date; public int State, Rank; public bool Main; }   // State: 0 fine, 1 worth a look, 2 problem

static class Drivers
{
    static readonly string[] Kinds = { "BIOS", "Graphics", "Chipset", "Network", "Bluetooth", "Sound", "Storage", "USB", "Input", "Monitor", "Component", "Other" };
    static string KindOf(string c) { switch ((c ?? "").ToUpperInvariant()) { case "DISPLAY": return "Graphics"; case "NET": return "Network"; case "BLUETOOTH": return "Bluetooth"; case "MEDIA": case "AUDIOENDPOINT": case "AUDIOPROCESSINGOBJECT": return "Sound"; case "HDC": case "SCSIADAPTER": case "DISKDRIVE": return "Storage"; case "SYSTEM": case "PROCESSOR": case "SECURITYDEVICES": return "Chipset"; case "USB": return "USB"; case "HIDCLASS": case "MOUSE": case "KEYBOARD": return "Input"; case "MONITOR": return "Monitor"; case "SOFTWARECOMPONENT": case "EXTENSION": return "Component"; default: return "Other"; } }
    static string S(ManagementBaseObject o, string n) { object v = o[n]; return v == null ? "" : v.ToString().Trim(); }
    static DateTime Day(string s) { DateTime d; return s.Length >= 8 && DateTime.TryParseExact(s.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : DateTime.MinValue; }
    static IEnumerable<ManagementBaseObject> Ask(string q) { using (ManagementObjectSearcher s = new ManagementObjectSearcher(q)) using (ManagementObjectCollection c = s.Get()) foreach (ManagementBaseObject o in c) using (o) yield return o; }
    static string Age(DateTime d) { int m = (int)((DateTime.Now - d).TotalDays / 30.4); return m >= 24 ? m / 12 + " years old" : m + " months old"; }
    static string Wrong(int c) { switch (c) { case 1: case 18: case 28: return "No driver installed"; case 10: return "Can't start (code 10)"; case 14: return "Needs a restart"; case 22: return "Turned off"; case 31: case 39: return "Driver won't load (code " + c + ")"; case 43: return "Stopped after reporting a problem (code 43)"; case 48: case 52: return "Windows blocked the driver (code " + c + ")"; default: return "Not working (code " + c + ")"; } }

    // the version numbers people know: Adrenalin 26.12.1, GeForce 566.14
    static string Known(string maker, string version)
    {
        if (maker.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) { string n = version.Replace(".", ""); if (n.Length >= 5) { n = n.Substring(n.Length - 5); return n.Substring(0, 3) + "." + n.Substring(3); } }
        try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}")) if (k != null) foreach (string n in k.GetSubKeyNames().Where(x => x.Length == 4)) using (RegistryKey d = k.OpenSubKey(n)) if (d != null && version == d.GetValue("DriverVersion") as string) return d.GetValue("RadeonSoftwareVersion") as string; } catch (Exception) { } return null;
    }

    public static string Board = "";
    public static List<Drv> Sample()
    {
        List<Drv> l = new List<Drv>();
        try { foreach (ManagementBaseObject b in Ask("SELECT Manufacturer, Product FROM Win32_BaseBoard")) Board = System.Text.RegularExpressions.Regex.Replace(S(b, "Manufacturer"), @"(?i)[\s,]+(computer|technology|international|co|inc|ltd|corp|corporation)\b\.?", "").Trim('.', ',', ' ') + " " + S(b, "Product"); foreach (ManagementBaseObject b in Ask("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS")) { DateTime d = Day(S(b, "ReleaseDate")); l.Add(new Drv { Key = "bios", Name = Board, Kind = "BIOS", Maker = Board.Split(' ')[0], Version = S(b, "SMBIOSBIOSVersion"), Date = d, Main = true, Note = d > DateTime.MinValue && (DateTime.Now - d).TotalDays > 365 ? Age(d) : "" }); } } catch (ManagementException) { }
        Dictionary<string, int> bad = new Dictionary<string, int>(); Dictionary<string, string> names = new Dictionary<string, string>(); foreach (ManagementBaseObject o in Ask("SELECT DeviceID, Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0")) { int c = Convert.ToInt32(o["ConfigManagerErrorCode"]); if (c != 45) { bad[S(o, "DeviceID")] = c; names[S(o, "DeviceID")] = S(o, "Name"); } }
        foreach (ManagementBaseObject o in Ask("SELECT DeviceID, DeviceName, DeviceClass, DriverProviderName, DriverVersion, DriverDate, InfName, HardWareID FROM Win32_PnPSignedDriver"))
        {
            string id = S(o, "DeviceID"), name = S(o, "DeviceName"), maker = S(o, "DriverProviderName"), kind = KindOf(S(o, "DeviceClass")); int c; bool wrong = bad.TryGetValue(id, out c); bad.Remove(id); if (name == "" || maker == "" && !wrong) continue; bool ms = maker.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);
            Drv d = new Drv { Name = name, Kind = kind, Maker = maker, Version = S(o, "DriverVersion"), Date = Day(S(o, "DriverDate")), Inf = S(o, "InfName"), Hw = S(o, "HardWareID") }; if (d.Inf.EndsWith("kdnic.inf", StringComparison.OrdinalIgnoreCase)) continue; d.Key = name + "|" + d.Inf + "|" + (wrong ? id : ""); string nice = kind == "Graphics" ? Known(maker, d.Version) : null; if (!string.IsNullOrEmpty(nice)) d.Version = nice + "  (" + d.Version + ")";
            d.Main = wrong || kind == "Graphics" || !ms && (kind == "Network" || kind == "Bluetooth" || kind == "Sound" || kind == "Chipset" || kind == "Storage") || kind == "Storage" && name.IndexOf("Express", StringComparison.OrdinalIgnoreCase) >= 0; double age = d.Date.Year > 2009 ? (DateTime.Now - d.Date).TotalDays : 0;
            if (wrong) { d.Note = Wrong(c); d.State = c == 22 ? 1 : 2; } else if (ms) { d.Note = "Comes with Windows"; if (d.Date.Year < 2010) d.Date = DateTime.MinValue; } else if (kind == "Graphics" && age > 183) { d.Note = Age(d.Date) + ". New games often need a newer one"; d.State = 1; } else if (age > 1095) d.Note = Age(d.Date); l.Add(d);
        }
        foreach (KeyValuePair<string, int> b in bad) l.Add(new Drv { Key = "bad|" + b.Key, Name = names[b.Key] == "" ? "Unknown device" : names[b.Key], Kind = "Other", Maker = "", Note = Wrong(b.Value), State = b.Value == 22 ? 1 : 2, Main = true, Hw = b.Key });
        foreach (Drv d in l) d.Rank = d.State == 2 ? -1 : Array.IndexOf(Kinds, d.Kind); return l.GroupBy(d => d.Key).Select(g => g.First()).OrderBy(d => d.Rank).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Windows Update's own list of drivers it would offer. Looks only, downloads nothing
    public static string Newer(List<Drv> l, out int found)
    {
        found = 0; try
        {
            dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session")), r = session.CreateUpdateSearcher().Search("IsInstalled=0 and Type='Driver' and IsHidden=0"); int n = r.Updates.Count; found = n;
            for (int i = 0; i < n; i++) { dynamic u = r.Updates.Item(i); string id = (string)u.DriverHardwareID ?? "", title = (string)u.Title ?? ""; DateTime at = (DateTime)u.DriverVerDate; Drv d = id == "" ? null : l.FirstOrDefault(x => x.Hw.StartsWith(id, StringComparison.OrdinalIgnoreCase)); if (d == null) { d = new Drv { Key = "wu|" + title, Name = (string)u.DriverModel ?? title, Kind = "Other", Maker = (string)u.DriverProvider ?? "", Main = true }; l.Insert(0, d); } d.Main = true; d.State = Math.Max(1, d.State); d.Note = "Windows Update offers one from " + at.ToShortDateString(); } return null;
        }
        catch (Exception e) { return e.Message; }
    }
    public static string Page(Drv d)
    {
        string m = d == null || d.Maker == "" ? Board : d.Maker, all = (m + " " + (d == null ? "" : d.Name)).ToLowerInvariant(); if (d != null && d.Kind != "BIOS") { if (all.Contains("nvidia")) return "https://www.nvidia.com/en-us/drivers/"; if (all.Contains("advanced micro") || all.StartsWith("amd")) return "https://www.amd.com/en/support/download/drivers.html"; if (all.StartsWith("intel")) return "https://www.intel.com/content/www/us/en/download-center/home.html"; if (all.Contains("razer")) return "https://mysupport.razer.com/"; if (all.Contains("logi")) return "https://support.logi.com/"; if (all.Contains("pawnio")) return "https://pawnio.eu/"; }
        string b = Board.ToLowerInvariant(); return b.StartsWith("asus") ? "https://www.asus.com/support/" : b.StartsWith("micro-star") || b.StartsWith("msi") ? "https://www.msi.com/support" : b.StartsWith("gigabyte") ? "https://www.gigabyte.com/Support" : b.StartsWith("asrock") ? "https://www.asrock.com/support/index.asp" : b.StartsWith("dell") || b.StartsWith("alienware") ? "https://www.dell.com/support" : b.StartsWith("hp") || b.StartsWith("hewlett") ? "https://support.hp.com" : b.StartsWith("lenovo") ? "https://support.lenovo.com" : null;
    }
}

partial class Form1
{
    readonly Grid drvGrid = new Grid(); readonly Pick drvBox = new Pick(); readonly Button drvCheck = new Button(), drvPage = new Button(), drvCopy = new Button(); readonly Label drvNote = new Label(); readonly ContextMenuStrip drvMenu = new ContextMenuStrip(); List<Drv> drvs; string drvPicked, drvText; bool drvBusy;
    void BuildDrivers()
    {
        Sheet(drvGrid, "Drivers", new[] { "Device", "Kind", "Driver From", "Version", "Date", "Note" }, new[] { 28, 9, 18, 17, 9, 25 }, delegate(int i) { }, delegate(string k) { drvPicked = k; ShowDrvs(); }, drvMenu); drvMenu.Items.Add("Open Maker's Page", null, delegate { DrvPage(); }); drvMenu.Items.Add("Copy Name and Version", null, delegate { Drv d = PickedDrv(); if (d != null) CopyText(d.Name + "\t" + d.Version + "\t" + (d.Date.Year > 2009 ? d.Date.ToShortDateString() : "")); }); Dress(drvMenu);
        Drop(drvBox, "Which drivers to show", new[] { "Show - Important", "Show - Not From Microsoft", "Show - Everything" }, Skin.S(200)); drvBox.Visible = false; drvBox.SelectedIndex = 0; drvBox.SelectedIndexChanged += delegate { ShowDrvs(); }; drvCheck.Text = "Check Windows Update"; drvPage.Text = "Open Maker's Page"; drvCopy.Text = "Copy List"; foreach (Button b in new[] { drvCheck, drvPage, drvCopy }) { b.AutoSize = true; Flat(b); b.Visible = false; } drvNote.AutoSize = true; drvNote.Visible = false; drvNote.UseMnemonic = false; drvNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0);
        drvCheck.Click += delegate { CheckDrvs(); }; drvPage.Click += delegate { DrvPage(); }; drvCopy.Click += delegate { if (drvs != null) CopyText(string.Join("\r\n", ShownDrvs().Select(d => string.Join("\t", new[] { d.Kind, d.Name, d.Maker, d.Version, d.Date.Year > 2009 ? d.Date.ToShortDateString() : "", d.Note })))); };
    }
    Drv PickedDrv() { return drvs == null ? null : drvs.FirstOrDefault(d => d.Key == drvPicked); }
    void DrvPage() { Drv d = PickedDrv(); if (d == null) { Message("Drivers", "Pick a device first", "Click a device in the list, then open its maker's page."); return; } string p = Drivers.Page(d); if (p == null) { Message("Drivers", "No page known", "Look for it on the website of whoever made your PC or motherboard: " + Drivers.Board + "."); return; } Settings(p); }
    void DrvView(int v) { drvGrid.Visible = drvBox.Visible = drvCheck.Visible = drvPage.Visible = drvCopy.Visible = drvNote.Visible = v == 19; if (v != 19) return; ShowDrvs(); if (drvs == null && !drvBusy) { drvBusy = true; new Thread(delegate() { List<Drv> l = null; string bad = null; try { l = Drivers.Sample(); } catch (Exception e) { bad = e.Message; } try { BeginInvoke((Action)delegate { drvBusy = false; drvs = l; drvText = bad; if (view == 19) ShowDrvs(); }); } catch { } }) { IsBackground = true }.Start(); } }
    void CheckDrvs()
    {
        if (drvBusy || drvs == null) return; drvBusy = true; drvText = "Asking Windows Update..."; ShowDrvs();
        new Thread(delegate() { int n = 0; string bad = null; List<Drv> l = null; try { l = Drivers.Sample(); bad = Drivers.Newer(l, out n); } catch (Exception e) { bad = e.Message; } try { BeginInvoke((Action)delegate { drvBusy = false; if (l != null) drvs = l; drvText = bad != null ? "Windows Update didn't answer" : n == 0 ? "Windows Update has no newer drivers" : "Windows Update offers " + n + (n == 1 ? " driver" : " drivers"); if (view == 19) ShowDrvs(); if (bad != null && showing) Message("Drivers", "Windows Update didn't answer", bad); else if (n > 0 && showing) using (AskDialog d = new AskDialog("Drivers", drvText, "You can install them under Optional updates in Windows' settings. If everything works fine, you don't have to. The maker's own version is often newer.", "Open")) if (d.ShowDialog(this) == DialogResult.Yes) Settings("ms-settings:windowsupdate-optionalupdates"); }); } catch { } }) { IsBackground = true }.Start();
    }
    List<Drv> ShownDrvs() { int m = drvBox.SelectedIndex; string want = view == 19 ? find.Text.Trim() : ""; return (drvs ?? new List<Drv>()).Where(d => (m == 0 ? d.Main : m == 1 ? !d.Maker.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) : true) && (want == "" || (d.Name + "\n" + d.Maker + "\n" + d.Kind + "\n" + d.Version + "\n" + d.Note).IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0)).ToList(); }
    void ShowDrvs()
    {
        List<Drv> l = ShownDrvs(); Fill(drvGrid, l.Select(d => d.Key).ToList(), l.Select(d => new[] { d.Name, d.Kind, d.Maker, d.Version, d.Date.Year > 2009 ? d.Date.ToShortDateString() : "", d.Note }).ToList(), l.Select(d => false).ToList(), l.Select(d => d.Name + (d.Inf == "" ? "" : "\n" + d.Inf) + (d.Hw == "" ? "" : "\n" + d.Hw)).ToArray(), -1, drvPicked);
        for (int i = 0; i < l.Count; i++) drvGrid.Rows[i].Cells[5].Style.ForeColor = l[i].State == 2 ? Skin.Hot : l[i].State == 1 ? Skin.Warm : Skin.Muted; int bad = (drvs ?? l).Count(d => d.State == 2); drvPage.ForeColor = PickedDrv() == null ? Skin.Muted : Skin.Text; drvCheck.ForeColor = drvBusy ? Skin.Muted : Skin.Text; drvNote.ForeColor = Skin.Muted; drvNote.Text = drvText ?? (drvs == null ? "Reading..." : bad == 0 ? "Every device works" : bad + (bad == 1 ? " device has a problem" : " devices have a problem"));
    }
}
