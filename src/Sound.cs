// RevoScope - sound devices: list, default device, volume, mute, level and sample format. The page is in SoundPage.cs.
// Everything is Windows' official sound interface, except IPolicyConfig (default device and format), which Microsoft doesn't document.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

class SoundFormat
{
    public int Rate, Bits, Channels; public byte[] Raw;
    public override string ToString() { return Bits + " bit, " + (Rate / 1000.0).ToString("0.###") + " kHz"; }
}

class SoundDevice
{
    public string Id, Name; public bool Input; internal Sound.IMMDevice Dev; Sound.IAudioEndpointVolume vol; Sound.IAudioMeterInformation meter;
    static Guid none = Guid.Empty;
    Sound.IAudioEndpointVolume Vol { get { return vol ?? (vol = (Sound.IAudioEndpointVolume)Sound.Open(Dev, typeof(Sound.IAudioEndpointVolume))); } }
    public float Volume { get { float v; Sound.Ok(Vol.GetMasterVolumeLevelScalar(out v)); return v; } set { Sound.Ok(Vol.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(1, value)), ref none)); } }
    public bool Mute { get { bool m; Sound.Ok(Vol.GetMute(out m)); return m; } set { Vol.SetMute(value, ref none); } }
    public float Level { get { if (meter == null) meter = (Sound.IAudioMeterInformation)Sound.Open(Dev, typeof(Sound.IAudioMeterInformation)); float v; return meter.GetPeakValue(out v) == 0 ? v : 0; } }
    public override string ToString() { return Name; }
}

// Windows only measures a microphone while something listens to it. This listens, and throws the sound away
class SoundListen : IDisposable
{
    Sound.IAudioClient c;
    public SoundListen(SoundDevice d) { IntPtr f = IntPtr.Zero; Guid g = Guid.Empty; c = (Sound.IAudioClient)Sound.Open(d.Dev, typeof(Sound.IAudioClient)); try { Sound.Ok(c.GetMixFormat(out f)); Sound.Ok(c.Initialize(0, 0, 10000000, 0, f, ref g)); Sound.Ok(c.Start()); } finally { if (f != IntPtr.Zero) Marshal.FreeCoTaskMem(f); } }
    public void Dispose() { if (c != null) { c.Stop(); Marshal.ReleaseComObject(c); c = null; } }
}

static class Sound
{
    public static void Ok(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    internal static object Open(IMMDevice d, Type t) { object o; Guid g = t.GUID; Ok(d.Activate(ref g, 23, IntPtr.Zero, out o)); return o; }

    public static List<SoundDevice> List(bool input)
    {
        IMMDeviceEnumerator e = (IMMDeviceEnumerator)new MMDeviceEnumerator(); IMMDeviceCollection c; Ok(e.EnumAudioEndpoints(input ? 1 : 0, 1, out c)); uint n; Ok(c.GetCount(out n)); List<SoundDevice> l = new List<SoundDevice>();
        for (uint i = 0; i < n; i++) { IMMDevice d; if (c.Item(i, out d) < 0) continue; string id; Ok(d.GetId(out id)); l.Add(new SoundDevice { Id = id, Input = input, Dev = d, Name = NameOf(d) }); } return l.OrderBy(x => x.Name).ToList();
    }
    static string NameOf(IMMDevice d) { IPropertyStore s; if (d.OpenPropertyStore(0, out s) < 0) return "Unknown"; Key k = new Key { G = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), N = 14 }; Variant v; if (s.GetValue(ref k, out v) < 0) return "Unknown"; string t = v.Type == 31 ? Marshal.PtrToStringUni(v.P) : "Unknown"; PropVariantClear(ref v); return System.Text.RegularExpressions.Regex.Replace(t ?? "Unknown", @"\(\d+- ", "("); }   // Windows counts how often a device was plugged into another port: "8- "

    // role 0 and 1 are the normal default, 2 is the one for calls
    public static string Default(bool input, bool calls) { IMMDevice d; string id; IMMDeviceEnumerator e = (IMMDeviceEnumerator)new MMDeviceEnumerator(); return e.GetDefaultAudioEndpoint(input ? 1 : 0, calls ? 2 : 1, out d) < 0 || d.GetId(out id) < 0 ? null : id; }
    public static void SetDefault(string id, bool calls) { IPolicyConfig p = (IPolicyConfig)new PolicyConfig(); if (calls) Ok(p.SetDefaultEndpoint(id, 2)); else { Ok(p.SetDefaultEndpoint(id, 0)); Ok(p.SetDefaultEndpoint(id, 1)); } }

    public static SoundFormat Format(SoundDevice d) { IntPtr f; Ok(((IPolicyConfig)new PolicyConfig()).GetDeviceFormat(d.Id, false, out f)); try { return Read(f); } finally { Marshal.FreeCoTaskMem(f); } }
    static SoundFormat Read(IntPtr f) { byte[] b = new byte[18 + Marshal.ReadInt16(f, 16)]; Marshal.Copy(f, b, 0, b.Length); return Read(b); }
    public static SoundFormat Read(byte[] b) { int extra = b.Length - 18, bits = BitConverter.ToInt16(b, 14); if (extra >= 22 && BitConverter.ToInt16(b, 18) > 0) bits = BitConverter.ToInt16(b, 18); return new SoundFormat { Channels = BitConverter.ToInt16(b, 2), Rate = BitConverter.ToInt32(b, 4), Bits = bits, Raw = b }; }
    static byte[] Make(int channels, int mask, int rate, int bits, int box)
    {
        byte[] b = new byte[40]; Action<int, int, int> put = (at, v, n) => Array.Copy(BitConverter.GetBytes(v), 0, b, at, n); int block = channels * box / 8;
        put(0, 0xFFFE, 2); put(2, channels, 2); put(4, rate, 4); put(8, rate * block, 4); put(12, block, 2); put(14, box, 2); put(16, 22, 2); put(18, bits, 2); put(20, mask, 4); new Guid("00000001-0000-0010-8000-00aa00389b71").ToByteArray().CopyTo(b, 24); return b;
    }
    // the formats the device itself says it can do, like the list in Windows
    public static bool Guessed;   // exclusive mode is off, so the device can't be asked and the list holds the usual formats
    public static List<SoundFormat> Formats(SoundDevice d)
    {
        SoundFormat now = Format(d); int mask = now.Raw.Length >= 40 ? BitConverter.ToInt32(now.Raw, 20) : now.Channels == 1 ? 4 : 3; IAudioClient c = (IAudioClient)Open(d.Dev, typeof(IAudioClient)); List<SoundFormat> l = new List<SoundFormat>(); Guessed = false;
        foreach (int bits in new[] { 16, 24, 32 }) foreach (int rate in new[] { 44100, 48000, 88200, 96000, 176400, 192000 }) foreach (int box in bits == 24 ? new[] { 24, 32 } : new[] { bits })
        {
            if (l.Any(x => x.Bits == bits && x.Rate == rate)) continue; byte[] b = Make(now.Channels, mask, rate, bits, box); GCHandle h = GCHandle.Alloc(b, GCHandleType.Pinned);
            try { int hr = c.IsFormatSupported(1, h.AddrOfPinnedObject(), IntPtr.Zero); bool off = hr == unchecked((int)0x8889000E); Guessed |= off; if (hr == 0 || off && bits < 32 && rate % 44100 * (rate - 48000) * (rate - 96000) == 0 && rate <= 96000 && rate != 88200) l.Add(new SoundFormat { Rate = rate, Bits = bits, Channels = now.Channels, Raw = b }); } finally { h.Free(); }
        }
        if (!l.Any(x => x.Bits == now.Bits && x.Rate == now.Rate)) l.Insert(0, now); return l;
    }
    // writes a format, then checks that Windows can still play or record with it. If not, the old one comes back
    public static void SetFormat(SoundDevice d, SoundFormat f)
    {
        SoundFormat old = Format(d); try { Write(d, f); System.Threading.Thread.Sleep(300); using (new SoundListen(d)) { } } catch (Exception) { try { Write(d, old); } catch (Exception) { } throw new Exception("this device can't do " + f + "."); }
    }
    static void Write(SoundDevice d, SoundFormat f)
    {
        IPolicyConfig p = (IPolicyConfig)new PolicyConfig(); byte[] mix = Make(f.Channels, f.Raw.Length >= 40 ? BitConverter.ToInt32(f.Raw, 20) : 3, f.Rate, 32, 32); new Guid("00000003-0000-0010-8000-00aa00389b71").ToByteArray().CopyTo(mix, 24);   // Windows itself always mixes in 32 bit float
        GCHandle a = GCHandle.Alloc(f.Raw, GCHandleType.Pinned), b = GCHandle.Alloc(mix, GCHandleType.Pinned); try { Ok(p.SetDeviceFormat(d.Id, a.AddrOfPinnedObject(), b.AddrOfPinnedObject())); } finally { a.Free(); b.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Key { public Guid G; public int N; }
    [StructLayout(LayoutKind.Sequential)] internal struct Variant { public short Type, A, B, C; public IntPtr P, Q; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Variant v);
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfig { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection c); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IMMDeviceCollection { [PreserveSig] int GetCount(out uint n); [PreserveSig] int Item(uint i, out IMMDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IMMDevice { [PreserveSig] int Activate(ref Guid g, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore s); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); [PreserveSig] int GetState(out int s); }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IPropertyStore { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out Key k); [PreserveSig] int GetValue(ref Key k, out Variant v); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr p); [PreserveSig] int UnregisterControlChangeNotify(IntPtr p); [PreserveSig] int GetChannelCount(out int n); [PreserveSig] int SetMasterVolumeLevel(float v, ref Guid g); [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid g); [PreserveSig] int GetMasterVolumeLevel(out float v); [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
        [PreserveSig] int SetChannelVolumeLevel(int c, float v, ref Guid g); [PreserveSig] int SetChannelVolumeLevelScalar(int c, float v, ref Guid g); [PreserveSig] int GetChannelVolumeLevel(int c, out float v); [PreserveSig] int GetChannelVolumeLevelScalar(int c, out float v); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid g); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float v); }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient { [PreserveSig] int Initialize(int share, int flags, long time, long period, IntPtr f, ref Guid g); [PreserveSig] int GetBufferSize(out int n); [PreserveSig] int GetStreamLatency(out long t); [PreserveSig] int GetCurrentPadding(out int n); [PreserveSig] int IsFormatSupported(int share, IntPtr f, IntPtr near); [PreserveSig] int GetMixFormat(out IntPtr f); [PreserveSig] int GetDevicePeriod(out long a, out long b); [PreserveSig] int Start(); [PreserveSig] int Stop(); }
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr f); [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool original, out IntPtr f); [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id); [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr f, IntPtr mix);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool original, out long a, out long b); [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr p); [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr m); [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr m);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr k, IntPtr v); [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr k, IntPtr v); [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
