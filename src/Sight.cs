// RevoScope - can anybody see the window? While it is fully covered, on another desktop, behind the lock screen or the screen is off, nothing is drawn. Readings go on.
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class Sight
{
    [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint which);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr h, out Box b);
    [DllImport("user32.dll")] static extern IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid what, int flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Box b, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr to, IntPtr a, IntPtr b, int mode);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

    static readonly Guid ScreenGuid = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
    static bool off, locked, hooked, seen = true; static int turn;

    public static void Hook(IntPtr window)   // Windows tells when the screen goes off and when the PC is locked
    {
        Guid screen = ScreenGuid; RegisterPowerSettingNotification(window, ref screen, 0); if (hooked) return; hooked = true;
        SystemEvents.SessionSwitch += delegate(object o, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionLock) locked = true; else if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect || e.Reason == SessionSwitchReason.SessionLogon) locked = false; };
    }
    public static void Power(Message m)
    {
        if (m.Msg == 0x218 && m.WParam == (IntPtr)0x8013 && m.LParam != IntPtr.Zero)
        {
            Guid g = (Guid)Marshal.PtrToStructure(m.LParam, typeof(Guid));
            if (g == ScreenGuid) off = Marshal.ReadInt32(m.LParam, 20) == 0;
        }
    }

    // asked ten times a second. Looks twice a second while the window is seen, and every time while it isn't, so it is back at once
    public static bool Seen(IntPtr window)
    {
        if (GetForegroundWindow() == window) { locked = false; return seen = !off; } if (off || locked) return seen = false;
        if (seen && ++turn % 5 != 0) return true; return seen = !Covered(window);
    }
    static bool Cloaked(IntPtr h) { int v; return DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0; }   // on another desktop, or a Store app that isn't really there
    static bool Covered(IntPtr window)
    {
        Box me; if (Cloaked(window)) return true; if (DwmGetWindowAttribute(window, 9, out me, 16) != 0 || me.R <= me.L || me.B <= me.T) return false;
        IntPtr left = CreateRectRgn(me.L, me.T, me.R, me.B); if (left == IntPtr.Zero) return false;
        try
        {
            int n = 0; for (IntPtr h = GetWindow(window, 3); h != IntPtr.Zero && n < 500; h = GetWindow(h, 3), n++)
            {
                Box b, cut; if (!IsWindowVisible(h) || IsIconic(h) || (GetWindowLong(h, -20) & (0x80000 | 0x20 | 0x200000)) != 0 || GetWindowRgnBox(h, out cut) != 0 || Cloaked(h)) continue;   // windows that can be seen through never count
                if (DwmGetWindowAttribute(h, 9, out b, 16) != 0 || b.R <= me.L || b.L >= me.R || b.B <= me.T || b.T >= me.B) continue;
                IntPtr r = CreateRectRgn(b.L, b.T, b.R, b.B); if (r == IntPtr.Zero) return false; int rest = CombineRgn(left, left, r, 4); DeleteObject(r); if (rest == 1) return true;   // 4: take away, 1: nothing left
            }
            return false;
        }
        finally { DeleteObject(left); }
    }
}
