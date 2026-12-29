// RevoScope - Unlock PC: setting it up on the Phone Access page. The Windows password is typed here, checked, and locked for the phone's key right away.
// It's never written anywhere in a readable form, and it never goes to the phone.
using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class UnlockPart   // the sign-in part of src\Unlock. Windows only loads it while these two keys are there
{
    const string Id = "{7C1B5C0E-5D0B-4B0E-9C53-2E8A6F41D7B9}", List = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\" + Id, Class = @"SOFTWARE\Classes\CLSID\" + Id;
    public static readonly string Dll = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "RevoScope.Unlock.dll");
    public static bool Here { get { return File.Exists(Dll); } }
    static RegistryKey Hklm() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }
    public static bool On { get { using (RegistryKey r = Hklm()) using (RegistryKey k = r.OpenSubKey(List)) return k != null; } }
    public static int Set(bool on)   // needs administrator rights: RevoScope.exe --unlock on|off. Off also works in Safe Mode
    {
        try
        {
            using (RegistryKey r = Hklm())
            {
                if (!on) { r.DeleteSubKeyTree(List, false); r.DeleteSubKeyTree(Class, false); return 0; }
                if (!PhoneStatus.Installed || !Here) return 2;   // never from a folder that other programs can write to
                using (RegistryKey k = r.CreateSubKey(Class + @"\InprocServer32")) { k.SetValue("", Dll); k.SetValue("ThreadingModel", "Apartment"); }
                using (RegistryKey k = r.CreateSubKey(List)) k.SetValue("", "RevoScope Unlock PC"); return 0;
            }
        }
        catch (UnauthorizedAccessException) { return 5; } catch (System.Security.SecurityException) { return 5; }
    }
    public static string Switch(bool on)   // null when it worked. Windows asks for permission
    {
        try { int rc = Svcs.AsAdmin("--unlock " + (on ? "on" : "off")); return rc == 0 ? null : new Win32Exception(rc).Message; } catch (Win32Exception e) { return e.NativeErrorCode == 1223 ? "Windows wasn't given permission." : e.Message; }
    }
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LogonUserW(string user, string domain, string password, int type, int provider, out IntPtr token);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    public static int Check(string domain, string user, string password) { IntPtr t; if (!LogonUserW(user, domain, password, 3, 0, out t)) return Marshal.GetLastWin32Error(); CloseHandle(t); return 0; }
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetUserGetInfo(string server, string user, int level, out IntPtr info);
    [DllImport("netapi32.dll")] static extern int NetApiBufferFree(IntPtr p);
    public static bool Microsoft(string user) { IntPtr p; try { if (NetUserGetInfo(null, user, 24, out p) != 0) return false; } catch (EntryPointNotFoundException) { return false; } try { return p != IntPtr.Zero && Marshal.ReadInt32(p) != 0; } finally { NetApiBufferFree(p); } }   // whether this Windows account is a Microsoft account
    public static int ServicePid() { try { using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher("SELECT ProcessId FROM Win32_Service WHERE Name='RevoScopeLink'")) foreach (System.Management.ManagementObject o in s.Get()) return Convert.ToInt32(o["ProcessId"]); } catch (System.Management.ManagementException) { } return 0; }
}

class UnlockDialog : Form
{
    readonly PhoneRow phone; readonly string domain, user; readonly TextBox word = new TextBox(); readonly Label head = new Label(), text = new Label(), state = new Label(); readonly Button go = new Button(), no = new Button(); byte[] plain; volatile bool closing; public bool Done;
    public UnlockDialog(PhoneRow p)
    {
        phone = p; string[] me = WindowsIdentity.GetCurrent().Name.Split(new[] { '\\' }, 2); domain = me.Length == 2 ? me[0] : "."; user = me[me.Length - 1];
        Text = "Unlock PC"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; BackColor = Skin.Back; ForeColor = Skin.Text; Font = new Font("Segoe UI", 9.5f); ClientSize = new Size(Skin.S(480), Skin.S(292));
        head.UseMnemonic = text.UseMnemonic = state.UseMnemonic = false; head.AutoEllipsis = true; head.Font = new Font("Segoe UI Semibold", 13f); head.SetBounds(Skin.S(18), Skin.S(16), Skin.S(444), Skin.S(28)); text.ForeColor = Skin.Muted; text.SetBounds(Skin.S(20), Skin.S(50), Skin.S(442), Skin.S(114));
        word.UseSystemPasswordChar = true; word.MaxLength = 256; word.BackColor = Skin.Panel; word.ForeColor = Skin.Text; word.BorderStyle = BorderStyle.FixedSingle; word.AccessibleName = "Windows password"; word.SetBounds(Skin.S(20), Skin.S(170), Skin.S(440), Skin.S(26)); word.TextChanged += delegate { go.Enabled = word.TextLength > 0; };
        state.ForeColor = Skin.Hot; state.SetBounds(Skin.S(20), Skin.S(202), Skin.S(442), Skin.S(38)); no.Text = "Cancel"; go.Text = "Next"; go.Enabled = false; no.SetBounds(Skin.S(366), Skin.S(244), Skin.S(96), Skin.S(32)); go.SetBounds(Skin.S(242), Skin.S(244), Skin.S(116), Skin.S(32)); no.DialogResult = DialogResult.Cancel;
        foreach (Button b in new[] { go, no }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Skin.Line; b.BackColor = Skin.Panel; b.ForeColor = Skin.Text; } go.FlatAppearance.BorderColor = Skin.Hot; go.ForeColor = Skin.Hot; go.Click += delegate { Next(); };
        head.Text = "Unlock this PC with " + phone.Name + "?"; text.Text = "Type the Windows password of " + user + ". Not your PIN: only the password works here.\r\n\r\nIt's stored encrypted, and only this phone can open it, with your fingerprint or its PIN, whichever you choose there. Your PIN and password keep working as always.";
        Controls.AddRange(new Control[] { head, text, word, state, go, no }); AcceptButton = go; CancelButton = no; FormClosed += delegate { closing = true; if (plain != null) Array.Clear(plain, 0, plain.Length); if (!Done) ThreadPool.QueueUserWorkItem(delegate { PhoneStatus.Ask("unlock-off " + phone.Id); }); };
    }
    void Refused()   // Windows can refuse a Microsoft password that Microsoft's website takes. A reset helped (29 Dec 2026)
    {
        head.Text = "Windows didn't accept this password"; text.ForeColor = Skin.Text; state.Text = ""; text.Text = "The PIN doesn't work here. If you're sure the password is right, reset it on Microsoft's website, sign in to Windows once with the new one, then try again here. A reset changes it everywhere you use this Microsoft account.\r\n\r\nDon't keep guessing, because Microsoft blocks sign-ins after too many wrong tries.";
    }
    void Next()
    {
        int rc = UnlockPart.Check(domain, user, word.Text); if (rc != 0) { if (rc == 1326 && UnlockPart.Microsoft(user)) Refused(); else state.Text = rc == 1326 ? "That's not the password. The PIN doesn't work here." : new Win32Exception(rc).Message; word.SelectAll(); word.Focus(); return; }
        plain = Vault.Plain(domain, user, word.Text); word.Clear(); word.Visible = go.Visible = false; AcceptButton = null; text.ForeColor = Skin.Muted; head.Text = "Now use your phone"; text.Text = "Open RevoScope on " + phone.Name + ", tap Unlock PC, then Set Up, and choose fingerprint or PIN."; state.ForeColor = Skin.Muted; state.Text = "Waiting for the phone..."; no.Focus();
        new Thread(Wait) { IsBackground = true, Name = "unlock setup" }.Start();
    }
    void Say(Action a) { try { if (!closing) BeginInvoke(a); } catch (InvalidOperationException) { } }
    void Wait()
    {
        string bad = null; int pid = UnlockPart.ServicePid(); PhoneStatus s = PhoneStatus.Ask("unlock-setup " + phone.Id); DateTime end = DateTime.UtcNow.AddSeconds(178);
        while (!closing)
        {
            if (s != null && PhoneStatus.Installed && (pid == 0 || s.Server != pid)) { bad = "Another program is answering for RevoScope's phone link, so nothing was stored."; break; }
            PhoneRow p = s == null ? null : s.Phones.FirstOrDefault(x => x.Id == phone.Id); if (s != null && p == null) { bad = "This phone isn't paired any more."; break; }
            if (p != null && p.Unlock == "waiting" && p.Lock != null)
            {
                string locked; try { locked = Vault.Seal(p.Lock, plain); } catch (System.Security.Cryptography.CryptographicException e) { bad = e.Message; break; } Array.Clear(plain, 0, plain.Length);
                s = PhoneStatus.Ask("unlock-set " + phone.Id + " " + locked); p = s == null ? null : s.Phones.FirstOrDefault(x => x.Id == phone.Id); if (p == null || p.Unlock != "on") { bad = "The phone link didn't store it. Try again."; break; }
                if (!PhoneStatus.Installed || UnlockPart.On) break; Say(delegate { state.Text = "Windows asks for permission to add it to the lock screen..."; }); bad = UnlockPart.Switch(true); break;
            }
            if (DateTime.UtcNow > end) { bad = "The phone didn't answer in time. Try again."; break; } Thread.Sleep(1000); s = PhoneStatus.Ask("status");
        }
        Say(delegate { no.Text = "Close"; state.Text = ""; Done = bad == null; if (Done) { head.Text = "Unlock PC is on"; text.Text = "On the lock screen, open RevoScope on your phone and tap Unlock PC. Lock the PC with Windows + L to try it.\r\n\r\n" + (UnlockPart.Microsoft(user) ? "If you change or reset your Microsoft password, set this up again." : "To change your Windows password, press Ctrl + Alt + Del and choose Change a password. Don't reset it: a reset signs you out of your apps. After either one, set this up again."); } else { head.Text = "Unlock PC isn't set up"; text.Text = bad; } });
    }
}

partial class Form1
{
    readonly Button phoneUnlock = new Button();
    bool CanUnlock(PhoneRow p) { return p != null && p.Changes && p.Unlock != null && UnlockPart.Here && (PhoneStatus.Installed || TestMode > 0); }
    void ShowUnlock(PhoneRow p) { phoneUnlock.Visible = CanUnlock(p); if (phoneUnlock.Visible) phoneUnlock.Text = p.Unlock == "on" || p.Unlock == "waiting" ? "Turn Off Unlock PC" : "Set Up Unlock PC"; }
    void UnlockPhone()
    {
        PhoneRow p = phones == null ? null : phones.Phones.FirstOrDefault(x => x.Id == phonePicked); if (!CanUnlock(p)) return;
        if (p.Unlock != "on" && p.Unlock != "waiting") { using (UnlockDialog d = new UnlockDialog(p)) d.ShowDialog(this); AskPhones("status"); return; }
        using (AskDialog d = new AskDialog("Phone Access", "Turn off Unlock PC for " + p.Name + "?", "The stored password is deleted. You sign in with your PIN or password as always.", "Turn Off")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        bool last = !phones.Phones.Any(x => x.Id != p.Id && (x.Unlock == "on" || x.Unlock == "waiting")); AskPhones("unlock-off " + p.Id);
        if (last && PhoneStatus.Installed && UnlockPart.On) new Thread(delegate() { UnlockPart.Switch(false); }) { IsBackground = true, Name = "unlock off" }.Start();
    }
}
