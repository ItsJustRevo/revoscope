// RevoScope - monitors: resolution, refresh rate, orientation, scale, HDR, main monitor, color profiles, brightness and the monitor's driver. The page is in MonitorPage.cs.
// A new picture mode is only tried at first and Windows doesn't save it, so a restart brings the old one back even if RevoScope is gone.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

class PictureMode { public int W, H, Hz; }

class MonitorDriver { public string Name, Maker, Date, Profile; public bool Generic, HasProfile; }

class Monitor2
{
    public string Gdi, Path, Name; public int W, H, Hz, Turn, X, Y; public bool Main { get { return X == 0 && Y == 0; } }   // Turn: 0 normal, 1 = 90, 2 = 180, 3 = 270 degrees
    public int LuidLow, LuidHigh, Source, Target; public bool HdrCan, HdrOn; public int Bits; public MonitorDriver Driver;
    public bool Same(PictureMode m) { return m.W == W && m.H == H; }
}

static class Monitors
{
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out int paths, out int modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref int paths, [Out] byte[] p, ref int modes, [Out] byte[] m, IntPtr topology);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(int paths, byte[] p, int modes, byte[] m, uint flags);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] b);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo([In, Out] byte[] b);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsExW(string dev, int n, [In, Out] byte[] mode, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string dev, byte[] mode, IntPtr h, uint flags, IntPtr p);
    const uint Active = 2; const int PathSize = 72, ModeSize = 64;

    static int I(byte[] b, int at) { return BitConverter.ToInt32(b, at); }
    static void Put(byte[] b, int at, int v) { BitConverter.GetBytes(v).CopyTo(b, at); }
    static string Words(byte[] b, int at, int chars) { string t = Encoding.Unicode.GetString(b, at, chars * 2); int z = t.IndexOf('\0'); return z < 0 ? t : t.Substring(0, z); }
    static byte[] Ask(int type, int size, int low, int high, int id) { byte[] b = new byte[size]; Put(b, 0, type); Put(b, 4, size); Put(b, 8, low); Put(b, 12, high); Put(b, 16, id); return b; }

    static void Config(out byte[] paths, out int np, out byte[] modes, out int nm)
    {
        for (int n = 0; ; n++)   // a monitor can come or go between the two calls
        {
            int rc = GetDisplayConfigBufferSizes(Active, out np, out nm); if (rc != 0) throw new Win32Exception(rc); paths = new byte[np * PathSize]; modes = new byte[nm * ModeSize];
            rc = QueryDisplayConfig(Active, ref np, paths, ref nm, modes, IntPtr.Zero); if (rc == 0) return; if (rc != 122 || n > 4) throw new Win32Exception(rc);
        }
    }

    public static List<Monitor2> List()
    {
        byte[] p, m; int np, nm; Config(out p, out np, out m, out nm); List<Monitor2> l = new List<Monitor2>();
        for (int i = 0; i < np; i++)
        {
            int o = i * PathSize; Monitor2 x = new Monitor2 { LuidLow = I(p, o), LuidHigh = I(p, o + 4), Source = I(p, o + 8), Target = I(p, o + 28) };
            byte[] s = Ask(1, 84, x.LuidLow, x.LuidHigh, x.Source), t = Ask(2, 420, I(p, o + 20), I(p, o + 24), x.Target); if (DisplayConfigGetDeviceInfo(s) != 0 || DisplayConfigGetDeviceInfo(t) != 0) continue;
            x.Gdi = Words(s, 20, 32); x.Name = Words(t, 36, 64).Trim(); x.Path = Words(t, 164, 128); if (l.Any(y => y.Gdi == x.Gdi)) continue;   // a duplicated picture counts once
            byte[] d = Mode(x.Gdi, -1); if (d == null) continue; x.X = I(d, 76); x.Y = I(d, 80); x.Turn = I(d, 84); x.W = I(d, 172); x.H = I(d, 176); x.Hz = I(d, 184); x.Driver = DriverOf(x.Path);
            if (x.Name == "") x.Name = x.Driver != null && !x.Driver.Generic ? x.Driver.Name : "Monitor " + (i + 1); ReadHdr(x); l.Add(x);
        }
        foreach (IGrouping<string, Monitor2> g in l.GroupBy(x => x.Name).Where(g => g.Count() > 1).ToList()) { int n = 0; foreach (Monitor2 x in g) x.Name += " (" + ++n + ")"; }
        return l.OrderByDescending(x => x.Main).ThenBy(x => x.X).ToList();
    }

    // ---- picture mode. The bytes are Windows' DEVMODE
    static byte[] Mode(string gdi, int n) { byte[] b = new byte[220]; BitConverter.GetBytes((ushort)220).CopyTo(b, 68); return EnumDisplaySettingsExW(gdi, n, b, 0) ? b : null; }
    public static List<PictureMode> Modes(Monitor2 x)
    {
        List<PictureMode> l = new List<PictureMode>(); byte[] b; for (int n = 0; (b = Mode(x.Gdi, n)) != null; n++) if (I(b, 168) == 32 && I(b, 184) > 1) l.Add(new PictureMode { W = I(b, 172), H = I(b, 176), Hz = I(b, 184) });
        return l.GroupBy(m => m.W + "x" + m.H + "@" + m.Hz).Select(g => g.First()).OrderByDescending(m => (long)m.W * m.H).ThenByDescending(m => m.W).ThenByDescending(m => m.Hz).ToList();
    }
    public static bool Try(Monitor2 x, int w, int h, int hz, int turn)
    {
        byte[] b = Mode(x.Gdi, -1); if (b == null) throw new InvalidOperationException("This monitor isn't connected anymore."); if (((turn ^ I(b, 84)) & 1) != 0) { int t = w; w = h; h = t; }   // on its side: width and height trade places
        Put(b, 72, 0x80 | 0x80000 | 0x100000 | 0x400000); Put(b, 84, turn); Put(b, 172, w); Put(b, 176, h); Put(b, 184, hz);
        Say(ChangeDisplaySettingsExW(x.Gdi, b, IntPtr.Zero, 2, IntPtr.Zero)); Say(ChangeDisplaySettingsExW(x.Gdi, b, IntPtr.Zero, 0, IntPtr.Zero)); return true;
    }
    static void Say(int rc) { if (rc != 0) throw new InvalidOperationException(rc == -2 ? "The monitor or the graphics card doesn't offer that." : rc == 1 ? "Windows wants a restart for that, so nothing was changed." : "Windows didn't take that (" + rc + ")."); }

    // the whole arrangement, to go back to exactly how it was
    public class Kept { public byte[] P, M; public int Np, Nm; }
    public static Kept Keep() { Kept k = new Kept(); Config(out k.P, out k.Np, out k.M, out k.Nm); return k; }
    public static void Back(Kept k) { int rc = SetDisplayConfig(k.Np, k.P, k.Nm, k.M, 0x80 | 0x20 | 0x200 | 0x400); if (rc != 0) throw new Win32Exception(rc); }
    public static void SaveNow() { Back(Keep()); }   // what is shown now becomes what Windows remembers

    public static void MakeMain(Monitor2 x)
    {
        List<Monitor2> all = List(); Monitor2 to = all.FirstOrDefault(y => y.Path == x.Path); if (to == null) throw new InvalidOperationException("This monitor isn't connected anymore."); if (to.Main) return;
        foreach (Monitor2 y in all.OrderByDescending(y => y == to)) { byte[] b = Mode(y.Gdi, -1); Put(b, 72, 0x20); Put(b, 76, y.X - to.X); Put(b, 80, y.Y - to.Y); Say(ChangeDisplaySettingsExW(y.Gdi, b, IntPtr.Zero, 0x10000001u | (y == to ? 0x10u : 0), IntPtr.Zero)); }
        Say(ChangeDisplaySettingsExW(null, null, IntPtr.Zero, 0, IntPtr.Zero));
    }

    public static void Arrange(List<KeyValuePair<string, Point>> coords)
    {
        List<Monitor2> all = List(); if (all.Count == 0) return;
        Dictionary<string, Point> map = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        foreach (Monitor2 m in all) map[m.Path] = new Point(m.X, m.Y);
        foreach (KeyValuePair<string, Point> kv in coords) if (map.ContainsKey(kv.Key)) map[kv.Key] = kv.Value;
        Monitor2 main = all.FirstOrDefault(m => m.Main) ?? all[0];
        Point shift = map[main.Path];
        foreach (Monitor2 y in all.OrderByDescending(y => y == main))
        {
            Point pt = map[y.Path];
            byte[] b = Mode(y.Gdi, -1); if (b == null) continue;
            Put(b, 72, 0x20); Put(b, 76, pt.X - shift.X); Put(b, 80, pt.Y - shift.Y);
            Say(ChangeDisplaySettingsExW(y.Gdi, b, IntPtr.Zero, 0x10000001u | (y == main ? 0x10u : 0u), IntPtr.Zero));
        }
        Say(ChangeDisplaySettingsExW(null, null, IntPtr.Zero, 0, IntPtr.Zero));
    }

    // ---- scale. Windows has no public call for it, this is the one its own Settings app uses
    static readonly int[] Steps = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };
    public static int[] Scales(Monitor2 x, out int now, out int best)   // null when Windows doesn't answer
    {
        now = best = -1; byte[] b = Ask(-3, 32, x.LuidLow, x.LuidHigh, x.Source); if (DisplayConfigGetDeviceInfo(b) != 0) return null; int min = I(b, 20), cur = Math.Max(min, Math.Min(I(b, 24), I(b, 28))), max = I(b, 28); best = -min; now = best + cur; int count = best + max + 1;
        return min > 0 || count < 1 || count > Steps.Length || now < 0 || now >= count ? null : Steps.Take(count).ToArray();
    }
    public static void SetScale(Monitor2 x, int step) { int now, best; if (Scales(x, out now, out best) == null) throw new InvalidOperationException("Windows didn't say which scales there are."); byte[] b = Ask(-4, 24, x.LuidLow, x.LuidHigh, x.Source); Put(b, 20, step - best); int rc = DisplayConfigSetDeviceInfo(b); if (rc != 0) throw new Win32Exception(rc); }

    // ---- HDR. Windows 11 24H2 has a new question for it, older ones only know the first
    static void ReadHdr(Monitor2 x)
    {
        byte[] b = Ask(15, 36, x.LuidLow, x.LuidHigh, x.Target); if (DisplayConfigGetDeviceInfo(b) == 0) { int v = I(b, 20); x.HdrCan = (v & 16) != 0; x.HdrOn = I(b, 32) == 2; x.Bits = I(b, 28); return; }
        b = Ask(9, 32, x.LuidLow, x.LuidHigh, x.Target); if (DisplayConfigGetDeviceInfo(b) == 0) { int v = I(b, 20); x.HdrCan = (v & 1) != 0 && (v & 8) == 0; x.HdrOn = (v & 2) != 0 && (v & 4) == 0; x.Bits = I(b, 28); }
    }
    public static void SetHdr(Monitor2 x, bool on)
    {
        byte[] b = Ask(16, 24, x.LuidLow, x.LuidHigh, x.Target); Put(b, 20, on ? 1 : 0); int rc = DisplayConfigSetDeviceInfo(b); if (rc != 0) { b = Ask(10, 24, x.LuidLow, x.LuidHigh, x.Target); Put(b, 20, on ? 1 : 0); rc = DisplayConfigSetDeviceInfo(b); } if (rc != 0) throw new Win32Exception(rc);
    }

    // ---- the driver: a small file from the maker with the monitor's name and color profile
    static MonitorDriver DriverOf(string path)   // \\?\DISPLAY#AUS32F4#7&29938077&2&UID260#{...}
    {
        try
        {
            string[] p = path.Split('#'); if (p.Length < 3) return null;
            using (RegistryKey dev = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" + p[1] + "\\" + p[2])) using (RegistryKey k = dev == null ? null : Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + dev.GetValue("Driver")))
            {
                if (k == null) return null; MonitorDriver d = new MonitorDriver { Name = k.GetValue("DriverDesc") as string ?? "Unknown", Maker = k.GetValue("ProviderName") as string ?? "" }; DateTime t; string date = k.GetValue("DriverDate") as string;
                d.Date = DateTime.TryParseExact(date, "M-d-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ? t.ToString("d MMM yyyy") : ""; d.Generic = d.Maker == "" || d.Maker.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);
                object icm = k.GetValue("ICMProfile"); string[] many = icm as string[]; string one = many != null ? many.FirstOrDefault() : icm as string; if (icm is byte[]) one = Encoding.Unicode.GetString((byte[])icm).Split('\0')[0]; d.Profile = string.IsNullOrEmpty(one) ? null : one; d.HasProfile = d.Profile != null && File.Exists(Path.Combine(ColorFolder, d.Profile)); return d;
            }
        }
        catch (Exception) { return null; }
    }

    // ---- color profiles: Windows keeps one for the normal picture and one for HDR
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] static extern int ColorProfileGetDisplayDefault(int scope, long luid, int source, int type, int sub, out IntPtr name);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] static extern int ColorProfileGetDisplayUserScope(long luid, int source, out int scope);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] static extern int ColorProfileAddDisplayAssociation(int scope, string name, long luid, int source, bool main, bool hdr);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] static extern int ColorProfileSetDisplayDefaultAssociation(int scope, string name, int type, int sub, long luid, int source);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    static string ColorFolder { get { return Path.Combine(Environment.SystemDirectory, @"spool\drivers\color"); } }
    static long Luid(Monitor2 x) { return ((long)x.LuidHigh << 32) | (uint)x.LuidLow; }
    static int Scope(Monitor2 x) { int s; return ColorProfileGetDisplayUserScope(Luid(x), x.Source, out s) == 0 ? s : 0; }

    public class ColorProfile { public string File; public bool Hdr; }
    public static List<ColorProfile> ColorProfiles()   // the ones made for monitors. An HDR one carries Windows' own MHC2 part
    {
        List<ColorProfile> l = new List<ColorProfile>(); string[] files; try { files = Directory.GetFiles(ColorFolder); } catch (Exception) { return l; }
        foreach (string f in files.Where(f => f.EndsWith(".icc", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".icm", StringComparison.OrdinalIgnoreCase)))
            try
            {
                using (FileStream s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] b = new byte[132 + 12 * 100]; int n = s.Read(b, 0, b.Length); if (n < 132 || Encoding.ASCII.GetString(b, 12, 4) != "mntr") continue; int tags = Math.Min(100, b[131] | b[130] << 8); bool hdr = false;
                    for (int i = 0; i < tags && 132 + 12 * i + 4 <= n; i++) if (Encoding.ASCII.GetString(b, 132 + 12 * i, 4) == "MHC2") hdr = true; l.Add(new ColorProfile { File = Path.GetFileName(f), Hdr = hdr });
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        return l.OrderBy(p => p.File, StringComparer.OrdinalIgnoreCase).ToList();
    }
    public static string ColorNow(Monitor2 x, bool hdr)   // null: none chosen
    {
        IntPtr p; try { if (ColorProfileGetDisplayDefault(Scope(x), Luid(x), x.Source, 0, hdr ? 8 : 7, out p) != 0 || p == IntPtr.Zero) return null; } catch (EntryPointNotFoundException) { return null; }
        string s = Marshal.PtrToStringUni(p); LocalFree(p); return string.IsNullOrEmpty(s) ? null : Path.GetFileName(s);
    }
    public static bool OwnColors(Monitor2 x) { try { return Scope(x) == 1; } catch (EntryPointNotFoundException) { return false; } }   // Windows' "Use my settings for this device"
    public static void SetColor(Monitor2 x, string file, bool hdr)
    {
        int s = Scope(x), rc = ColorProfileAddDisplayAssociation(s, file, Luid(x), x.Source, true, hdr); if (rc != 0) Marshal.ThrowExceptionForHR(rc);
        rc = ColorProfileSetDisplayDefaultAssociation(s, file, 0, hdr ? 8 : 7, Luid(x), x.Source); if (rc != 0) Marshal.ThrowExceptionForHR(rc); string now = ColorNow(x, hdr); if (!string.Equals(now, file, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Windows kept " + (now ?? "no profile") + ".");
    }

    // ---- brightness and contrast over the monitor cable (DDC/CI). Slow, so never on the window's own thread
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Physical { public IntPtr H; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Info { public int Size, L, T, R, B, Wl, Wt, Wr, Wb, Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }
    delegate bool Each(IntPtr m, IntPtr dc, IntPtr r, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Each e, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr m, ref Info i);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr m, out int n);
    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr m, int n, [Out] Physical[] p);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(int n, Physical[] p);
    [DllImport("dxva2.dll")] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out int now, out int max);
    [DllImport("dxva2.dll")] static extern bool SetVCPFeature(IntPtr h, byte code, int v);
    public const byte Brightness = 0x10, Contrast = 0x12;

    static T With<T>(string gdi, Func<IntPtr, T> f, T none)
    {
        IntPtr found = IntPtr.Zero; Each e = delegate(IntPtr m, IntPtr dc, IntPtr r, IntPtr p) { Info i = new Info(); i.Size = Marshal.SizeOf(typeof(Info)); if (GetMonitorInfoW(m, ref i) && i.Name == gdi) found = m; return true; }; EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, e, IntPtr.Zero); GC.KeepAlive(e);
        int n; if (found == IntPtr.Zero || !GetNumberOfPhysicalMonitorsFromHMONITOR(found, out n) || n < 1) return none; Physical[] a = new Physical[n]; if (!GetPhysicalMonitorsFromHMONITOR(found, n, a)) return none; try { return f(a[0].H); } finally { DestroyPhysicalMonitors(n, a); }
    }
    public static double Read(string gdi, byte code)   // 0 to 1, or -1 when the monitor doesn't answer
    {
        return With(gdi, h => { for (int i = 0; i < 3; i++) { int now, max; if (GetVCPFeatureAndVCPFeatureReply(h, code, IntPtr.Zero, out now, out max) && max > 0) return Math.Min(1, now / (double)max); System.Threading.Thread.Sleep(60); } return -1.0; }, -1.0);
    }
    public static bool Write(string gdi, byte code, double v)
    {
        return With(gdi, h => { int now, max; for (int i = 0; i < 3; i++) { if (GetVCPFeatureAndVCPFeatureReply(h, code, IntPtr.Zero, out now, out max) && max > 0 && SetVCPFeature(h, code, (int)Math.Round(v * max))) return true; System.Threading.Thread.Sleep(60); } return false; }, false);
    }
}
