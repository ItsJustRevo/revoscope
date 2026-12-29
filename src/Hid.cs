// RevoScope - finds USB input devices and talks to them. Shared by the battery reader in the service and the Mouse page in the app.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

static class Hid
{
    [StructLayout(LayoutKind.Sequential)] struct Face { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevsW(ref Guid g, IntPtr e, IntPtr w, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int n, ref Face f);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr s, ref Face f, IntPtr d, int size, out int need, IntPtr x);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint a, uint s, IntPtr p, uint c, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool WriteFile(SafeFileHandle h, byte[] b, int n, out int w, IntPtr o);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, [Out] ushort[] c);

    [DllImport("hid.dll")] public static extern bool HidD_FlushQueue(SafeFileHandle h);
    [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle h, byte[] b, int n);
    public static SafeFileHandle OpenAsync(string path) { return CreateFileW(path, 0xC0000000u, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero); }
    public static string Product(string path) { using (SafeFileHandle h = Open(path, false)) { byte[] b = new byte[252]; if (h.IsInvalid || !HidD_GetProductString(h, b, b.Length)) return null; string t = Encoding.Unicode.GetString(b); int z = t.IndexOf('\0'); t = (z < 0 ? t : t.Substring(0, z)).Trim(); return t.Length == 0 ? null : t; } }
    // shared with everyone, so the maker's app keeps working
    public static SafeFileHandle Open(string path, bool write) { return CreateFileW(path, write ? 0xC0000000u : 0u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); }
    // usage, usage page, then the sizes of the input, output and feature reports
    public static ushort[] Caps(SafeFileHandle h) { ushort[] c = new ushort[64]; IntPtr p; if (HidD_GetPreparsedData(h, out p)) { HidP_GetCaps(p, c); HidD_FreePreparsedData(p); } return c; }

    public static List<string> Paths()
    {
        List<string> l = new List<string>(); Guid g; HidD_GetHidGuid(out g); IntPtr s = SetupDiGetClassDevsW(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); if (s == new IntPtr(-1)) return l;   // the ones that are here now
        try
        {
            Face f = new Face(); f.Size = Marshal.SizeOf(typeof(Face));
            for (int n = 0; SetupDiEnumDeviceInterfaces(s, IntPtr.Zero, ref g, n, ref f); n++)
            {
                int need; SetupDiGetDeviceInterfaceDetailW(s, ref f, IntPtr.Zero, 0, out need, IntPtr.Zero); if (need < 6) continue; IntPtr d = Marshal.AllocHGlobal(need);
                try { Marshal.WriteInt32(d, IntPtr.Size == 8 ? 8 : 6); if (SetupDiGetDeviceInterfaceDetailW(s, ref f, d, need, out need, IntPtr.Zero)) l.Add(Marshal.PtrToStringUni(new IntPtr(d.ToInt64() + 4))); } finally { Marshal.FreeHGlobal(d); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(s); }
        return l;
    }
}
