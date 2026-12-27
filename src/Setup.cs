// RevoScope setup: one file that installs, upgrades and uninstalls.
// Switches: /update (from the app: installs, keeps the driver choice and opens the app again)  /quiet  /nodriver  /noshortcut  /uninstall  /removedriver
// Exit codes: 0 done, 3010 done but reboot needed, 1602 cancelled, 1603 failed.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyVersion("1.31.0.0")]
[assembly: AssemblyTitle("RevoScope Setup")]
[assembly: AssemblyProduct("RevoScope")]

static class Core
{
    public const string Version = "1.31.0", Svc = "PCSensorHub", App = "RevoScope", OldApp = "PC Sensor Hub";   // the name before 1.15. The service, registry and pipe ids keep the old name so upgrades and the Claude connector go on working.
    const string Arp = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PCSensorHub", Own = @"SOFTWARE\PCSensorHub";
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RevoScope"), OldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PCSensorHub");
    static readonly string SvcExe = Path.Combine(Dir, "RevoScope.Service.exe"), OldWindow = Path.Combine(OldDir, OldApp + ".exe");
    static string Exe { get { return Path.Combine(Dir, App + ".exe"); } }
    static string Lnk(Environment.SpecialFolder f, string name = App) { return Path.Combine(Environment.GetFolderPath(f), name + ".lnk"); }
    static RegistryKey Hklm() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }

    public static Version Driver()
    {
        using (RegistryKey r = Hklm()) using (RegistryKey k = r.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
        {
            if (k == null) return null;
            Version v; return System.Version.TryParse(Convert.ToString(k.GetValue("DisplayVersion")), out v) ? v : new Version(0, 0);
        }
    }
    public static bool DriverIsOurs() { using (RegistryKey r = Hklm()) using (RegistryKey k = r.OpenSubKey(Own)) return k != null && Convert.ToInt32(k.GetValue("InstalledPawnIO", 0)) == 1; }

    static int Run(string exe, string args, int ms)
    {
        using (Process p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true }))
        {
            if (!p.WaitForExit(ms)) throw new Exception(Path.GetFileName(exe) + " did not finish in time.");
            return p.ExitCode;
        }
    }
    static void Sc(string args) { int c = Run(Path.Combine(Environment.SystemDirectory, "sc.exe"), args, 30000); if (c != 0) throw new Exception("sc " + args + " failed with code " + c); }

    // True when our service exists. Throws when another product owns the name.
    static bool ServiceExists()
    {
        using (RegistryKey r = Hklm()) using (RegistryKey k = r.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Svc))
        {
            if (k == null) return false;
            string path = Convert.ToString(k.GetValue("ImagePath"));
            if (path.IndexOf(SvcExe, StringComparison.OrdinalIgnoreCase) < 0 && path.IndexOf(OldDir + "\\", StringComparison.OrdinalIgnoreCase) < 0)
                throw new Exception("A different service named " + Svc + " already exists. Nothing was changed.");
            return true;
        }
    }
    static void StopAll()
    {
        if (ServiceExists()) using (ServiceController s = new ServiceController(Svc))
            if (s.Status != ServiceControllerStatus.Stopped) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30)); }
        foreach (Process p in Process.GetProcessesByName(App).Concat(Process.GetProcessesByName(OldApp))) try { string at = p.MainModule.FileName; if (string.Equals(at, Exe, StringComparison.OrdinalIgnoreCase) || string.Equals(at, OldWindow, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } } catch { }
        Thread.Sleep(700);
    }

    public static int Install(bool driver, bool shortcut, Action<string> say)
    {
        if (!Environment.Is64BitOperatingSystem) throw new Exception("64-bit Windows is required.");
        int result = 0;
        say("Stopping any older version..."); StopAll();
        say("Copying files..."); Directory.CreateDirectory(Dir);
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")) using (ZipArchive z = new ZipArchive(s))
            foreach (ZipArchiveEntry e in z.Entries)
            {
                if (e.Name.Length == 0) continue;
                string f = Path.Combine(Dir, e.FullName.Replace('/', '\\')); Directory.CreateDirectory(Path.GetDirectoryName(f)); e.ExtractToFile(f, true);
            }
        string self = Assembly.GetExecutingAssembly().Location, copy = Path.Combine(Dir, "Setup.exe");
        if (!string.Equals(self, copy, StringComparison.OrdinalIgnoreCase)) File.Copy(self, copy, true);

        Version have = Driver();
        if (driver && (have == null || have < new Version(2, 2)))
        {
            say("Installing the PawnIO driver...");
            int c = Run(Path.Combine(Dir, "PawnIO_setup.exe"), "-install -silent", 120000);
            if (c == 3010) result = 3010; else if (c != 0) throw new Exception("The PawnIO driver setup failed with code " + c + ".");
            if (have == null) using (RegistryKey r = Hklm()) using (RegistryKey k = r.CreateSubKey(Own)) k.SetValue("InstalledPawnIO", 1);
        }

        say("Setting up the service...");
        if (!ServiceExists()) Sc("create " + Svc + " binPath= \"\\\"" + SvcExe + "\\\"\" start= auto DisplayName= \"" + App + "\"");
        else Sc("config " + Svc + " binPath= \"\\\"" + SvcExe + "\\\"\" start= auto DisplayName= \"" + App + "\"");
        Sc("description " + Svc + " \"Reads hardware sensors for RevoScope. Read-only.\"");
        Sc("failure " + Svc + " reset= 86400 actions= restart/5000/restart/30000//0");
        Sc("start " + Svc);

        shortcut |= File.Exists(Lnk(Environment.SpecialFolder.CommonDesktopDirectory, OldApp)); Shortcut(Lnk(Environment.SpecialFolder.CommonPrograms));
        if (shortcut) Shortcut(Lnk(Environment.SpecialFolder.CommonDesktopDirectory));
        using (RegistryKey r = Hklm()) using (RegistryKey k = r.CreateSubKey(Arp))
        {
            k.SetValue("DisplayName", App); k.SetValue("DisplayVersion", Version); k.SetValue("Publisher", App); k.SetValue("DisplayIcon", Exe); k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", "\"" + copy + "\" /uninstall"); k.SetValue("QuietUninstallString", "\"" + copy + "\" /uninstall /quiet");
            k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            k.SetValue("EstimatedSize", (int)(Directory.GetFiles(Dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) / 1024));
        }
        if (Directory.Exists(OldDir)) { say("Removing the old name..."); Renamed(); }
        say("Done."); return result;
    }

    // Cleans up after a version that was still called PC Sensor Hub. Nothing here may stop an install that already works.
    static void Renamed()
    {
        foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.CommonDesktopDirectory }) try { File.Delete(Lnk(f, OldApp)); } catch { }
        foreach (string user in Registry.Users.GetSubKeyNames()) try   // "Start with Windows" has to point at the new file
        {
            using (RegistryKey k = Registry.Users.OpenSubKey(user + @"\Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                string v = k == null ? null : k.GetValue("PCSensorHub") as string; int i = v == null ? -1 : v.IndexOf(OldWindow, StringComparison.OrdinalIgnoreCase);
                if (i >= 0) k.SetValue("PCSensorHub", v.Substring(0, i) + Exe + v.Substring(i + OldWindow.Length));
            }
        }
        catch { }
        for (int i = 0; i < 10 && Directory.Exists(OldDir); i++) try { Directory.Delete(OldDir, true); } catch { Thread.Sleep(500); }
    }

    static void Shortcut(string path)
    {
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic l = sh.CreateShortcut(path); l.TargetPath = Exe; l.WorkingDirectory = Dir; l.Description = "Temperatures, fans, power and clocks"; l.Save();
    }

    public static void Launch() { try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + Exe + "\"")); } catch { } }   // via Explorer so it isn't elevated

    public static void Uninstall(bool removeDriver)
    {
        bool svc = ServiceExists(); StopAll(); if (File.Exists(Exe)) try { Run(Exe, "--walls-off", 60000); } catch { }   // apps behind a wall start by themselves again
        if (svc) Sc("delete " + Svc);
        if (removeDriver && Driver() != null && File.Exists(Path.Combine(Dir, "PawnIO_setup.exe"))) Run(Path.Combine(Dir, "PawnIO_setup.exe"), "-uninstall -silent", 120000);
        foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.CommonDesktopDirectory }) File.Delete(Lnk(f));
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null) k.DeleteValue("PCSensorHub", false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\PCSensorHub", false);
        using (RegistryKey r = Hklm()) { r.DeleteSubKeyTree(Arp, false); r.DeleteSubKeyTree(Own, false); }
        if (!Directory.Exists(Dir)) return;
        string self = Assembly.GetExecutingAssembly().Location;
        foreach (string f in Directory.GetFiles(Dir, "*", SearchOption.AllDirectories)) if (!string.Equals(f, self, StringComparison.OrdinalIgnoreCase)) try { File.Delete(f); } catch { }
        // this file may be running from the folder, so the folder goes a moment after we exit
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"" + Dir + "\"")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory });
    }
}

class SetupForm : Form
{
    public int Code = 1602;
    public SetupForm()
    {
        float s; using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f;
        Func<int, int> S = v => (int)(v * s);
        Text = "RevoScope Setup"; Font = new Font("Segoe UI", 9.5f); Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(S(500), S(372));
        BackColor = Color.White;
        Label title = new Label { Text = "RevoScope " + Core.Version, Font = new Font("Segoe UI Semibold", 15f), Location = new Point(S(20), S(16)), AutoSize = true };
        Label intro = new Label { Text = "Shows your PC's temperatures, fans, power, clocks and voltages. It changes Windows only when you click something. A small service runs in the background and starts with Windows.", Location = new Point(S(22), S(56)), Size = new Size(S(456), S(62)) };
        Version have = Core.Driver(); bool ok = have != null && have >= new Version(2, 2);
        CheckBox drv = new CheckBox { Text = ok ? "PawnIO driver (already installed)" : "Install the PawnIO driver (recommended)", Checked = true, Enabled = !ok, Location = new Point(S(24), S(126)), AutoSize = true };
        Label why = new Label { Text = "CPU temps and motherboard fans can't be read without it.\r\n\r\nAnti-cheat: FACEIT blocks this driver, so untick it if you play on FACEIT. Other anti-cheats have not published a position on it.", ForeColor = Color.FromArgb(80, 80, 80), Location = new Point(S(42), S(150)), Size = new Size(S(436), S(96)) };
        CheckBox desk = new CheckBox { Text = "Add a desktop shortcut", Checked = true, Location = new Point(S(24), S(252)), AutoSize = true };
        Label state = new Label { Location = new Point(S(22), S(288)), Size = new Size(S(456), S(24)) };
        Button go = new Button { Text = "Install", Size = new Size(S(100), S(32)), Location = new Point(S(270), S(324)) }, no = new Button { Text = "Cancel", Size = new Size(S(100), S(32)), Location = new Point(S(378), S(324)) };
        AcceptButton = go; CancelButton = no; no.Click += delegate { Close(); };
        bool busy = false; FormClosing += delegate(object o, FormClosingEventArgs e) { if (busy) e.Cancel = true; };
        go.Click += delegate
        {
            busy = true; go.Enabled = no.Enabled = drv.Enabled = desk.Enabled = false; bool d = drv.Checked, k = desk.Checked;
            Thread t = new Thread(delegate()
            {
                string err = null; int c = 1603;
                try { c = Core.Install(d, k, m => BeginInvoke((Action)delegate { state.Text = m; })); } catch (Exception x) { err = x.Message; }
                BeginInvoke((Action)delegate
                {
                    busy = false; Code = c;
                    if (err != null) { MessageBox.Show(this, "Setup didn't finish.\n\n" + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); go.Enabled = no.Enabled = desk.Enabled = true; state.Text = ""; return; }
                    if (c == 3010) MessageBox.Show(this, "Installed. Restart Windows to finish setting up the driver.", Text);
                    Core.Launch(); Close();
                });
            });
            t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start();
        };
        Controls.AddRange(new Control[] { title, intro, drv, why, desk, state, go, no });
    }
}

static class Program
{
    [STAThread]
    static int Main(string[] a)
    {
        Func<string, bool> has = n => a.Any(x => x.TrimStart('/', '-').Equals(n, StringComparison.OrdinalIgnoreCase));
        bool quiet = has("quiet"); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            if (has("uninstall"))
            {
                bool drv = has("removedriver");
                if (!quiet)
                {
                    if (MessageBox.Show("Remove RevoScope?", Core.App, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1602;
                    if (!drv && Core.DriverIsOurs()) drv = MessageBox.Show("Also remove the PawnIO driver?\n\nChoose No if another app, such as FanControl, uses it.", Core.App, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                }
                Core.Uninstall(drv);
                if (!quiet) MessageBox.Show(drv ? "RevoScope was removed. Restart Windows to unload the driver." : "RevoScope was removed.", Core.App);
                return 0;
            }
            if (has("update"))
            {
                int c; try { c = Core.Install(Core.Driver() != null, false, delegate { }); } catch (Exception e) { Core.Launch(); MessageBox.Show("The update didn't finish.\n\n" + e.Message, Core.App, MessageBoxButtons.OK, MessageBoxIcon.Error); return 1603; }   // no driver yet means it was declined, for example because of FACEIT
                Core.Launch(); if (c == 3010) MessageBox.Show("Updated. Restart Windows to finish updating the driver.", Core.App); return c;
            }
            if (quiet) return Core.Install(!has("nodriver"), !has("noshortcut"), delegate { });
            SetupForm f = new SetupForm(); Application.Run(f); return f.Code;
        }
        catch (Exception e)
        {
            if (quiet) try { File.WriteAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Temp\PCSensorHub-setup.log"), DateTime.Now + " " + e); } catch { }
            else MessageBox.Show(e.Message, Core.App, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1603;
        }
    }
}
