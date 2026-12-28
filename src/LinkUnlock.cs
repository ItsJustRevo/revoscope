// RevoScope - Unlock PC, the phone link's side: talks to the sign-in part on Windows' lock screen (src\Unlock) over the pipe RevoScopeUnlock.
// Only Windows itself can read that pipe. While the lock or sign-in screen is up, the sign-in part is connected to it.
using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;

class LockScreen
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool PeekNamedPipe(SafeHandle p, IntPtr b, int n, IntPtr read, IntPtr left, IntPtr message);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LogonUserW(IntPtr user, IntPtr domain, IntPtr password, int type, int provider, out IntPtr token);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    readonly string name; readonly object gate = new object(); NamedPipeServerStream now; volatile bool stopping, up; volatile string trouble = "";
    public LockScreen(string pipe) { name = pipe; }
    public bool Up { get { return up; } }
    public string Trouble { get { return trouble; } }
    public void Start() { new Thread(Run) { IsBackground = true, Name = "lock screen" }.Start(); }
    public void Stop() { stopping = true; lock (gate) if (now != null) { try { now.Dispose(); } catch (Exception) { } now = null; } up = false; }

    PipeSecurity Security()
    {
        PipeSecurity s = new PipeSecurity(); s.SetAccessRuleProtection(true, false);
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        s.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.Read | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return s;
    }
    void Run()
    {
        while (!stopping)
        {
            NamedPipeServerStream p = null;
            try
            {
                p = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 256, 4096, Security()); trouble = "";   // the only one with this name, or none at all
                lock (gate) { if (stopping) return; now = p; } p.WaitForConnection(); up = true;
                while (!stopping && PeekNamedPipe(p.SafePipeHandle, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)) Thread.Sleep(200);
            }
            catch (Exception e) { if (!stopping) { trouble = e is UnauthorizedAccessException || e is IOException && p == null ? "Another program has taken the lock screen's pipe." : ""; Thread.Sleep(500); } }
            finally { up = false; lock (gate) if (now == p) now = null; if (p != null) try { p.Dispose(); } catch (Exception) { } }
        }
    }
    // hands the sign-in to Windows: domain, user and password, each with its end. False when the lock screen just went away
    public bool Send(byte[] plain)
    {
        lock (gate)
        {
            if (!up || now == null) return false; byte[] b = BitConverter.GetBytes(plain.Length).Concat(plain).ToArray();
            try { IAsyncResult r = now.BeginWrite(b, 0, b.Length, null, null); if (!r.AsyncWaitHandle.WaitOne(3000)) return false; now.EndWrite(r); return true; } catch (Exception) { return false; } finally { Array.Clear(b, 0, b.Length); }
        }
    }
    // 0 = Windows takes it, otherwise Windows' error. Asked first, because a wrong password would leave a message on the lock screen that has to be clicked away
    public static int Check(byte[] plain)
    {
        IntPtr m = Marshal.AllocHGlobal(plain.Length + 2), token = IntPtr.Zero;
        try
        {
            Marshal.Copy(plain, 0, m, plain.Length); Marshal.WriteInt16(m, plain.Length, 0); int[] at = new int[3]; int k = 0;
            for (int i = 0; i + 1 < plain.Length && k < 2; i += 2) if (plain[i] == 0 && plain[i + 1] == 0) at[++k] = i + 2; if (k < 2 || at[2] >= plain.Length) return 87;
            bool local = at[1] == 2; return LogonUserW(IntPtr.Add(m, at[1]), local ? IntPtr.Zero : m, IntPtr.Add(m, at[2]), 3, 0, out token) ? 0 : Marshal.GetLastWin32Error();
        }
        finally { if (token != IntPtr.Zero) CloseHandle(token); for (int i = 0; i < plain.Length + 2; i++) Marshal.WriteByte(m, i, 0); Marshal.FreeHGlobal(m); }
    }
}
