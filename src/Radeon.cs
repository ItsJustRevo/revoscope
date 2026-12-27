// RevoScope - the FPS limit in AMD's own driver (Frame Rate Target Control), through AMD's public ADLX interface.
// It works outside the game and needs no administrator rights, but adds far more delay than RTSS, so it's offered for saving heat and power.
using System;
using System.Runtime.InteropServices;

class Radeon
{
    const string Dll = "amdadlx64.dll";
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADLXQueryFullVersion(out ulong v);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADLXInitialize(ulong v, out IntPtr sys);
    delegate uint Count(IntPtr t); delegate int Out(IntPtr t, out IntPtr p); delegate int At(IntPtr t, uint i, out IntPtr p); delegate int Get(IntPtr t, IntPtr gpu, out IntPtr p); delegate int GetFlag(IntPtr t, out byte b); delegate int GetInt(IntPtr t, out int v); delegate int SetFlag(IntPtr t, byte b); delegate int SetInt(IntPtr t, int v); struct Span { public int Min, Max, Step; public Span(int a, int b, int c) { Min = a; Max = b; Step = c; } } delegate int GetSpan(IntPtr t, out Span r);
    static T Fn<T>(IntPtr o, int i) where T : class { return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), i * IntPtr.Size), typeof(T)) as T; }
    static void Good(int rc) { if (rc > 2) throw new InvalidOperationException("AMD's driver answered with error " + rc + "."); }   // 0 to 2 all mean it worked

    static Radeon one; static bool tried; IntPtr limit; public int Min = 30, Max = 1000;
    public static Radeon Card   // null without a Radeon card or its driver software
    {
        get { if (tried) return one; tried = true; try { Radeon r = new Radeon(); if (r.limit != IntPtr.Zero) one = r; } catch (Exception) { } return one; }
    }
    Radeon()
    {
        ulong v; IntPtr sys, gpus, set; Good(ADLXQueryFullVersion(out v)); Good(ADLXInitialize(v, out sys)); Good(Fn<Out>(sys, 1)(sys, out gpus)); Good(Fn<Out>(sys, 7)(sys, out set)); uint n = Fn<Count>(gpus, 3)(gpus);
        for (uint i = 0; i < n; i++)   // the real card, not the graphics inside the processor
        {
            IntPtr g, f; int type; byte can; Good(Fn<At>(gpus, 11)(gpus, i, out g)); Good(Fn<GetInt>(g, 5)(g, out type)); if (type != 2) continue; Good(Fn<Get>(set, 9)(set, g, out f)); if (Fn<GetFlag>(f, 3)(f, out can) > 2 || can == 0) continue;
            Span s; if (Fn<GetSpan>(f, 5)(f, out s) <= 2 && s.Max > s.Min) { Min = s.Min; Max = s.Max; } limit = f; return;
        }
    }
    public bool On { get { byte b; Good(Fn<GetFlag>(limit, 4)(limit, out b)); return b != 0; } }
    public int Fps { get { int v; Good(Fn<GetInt>(limit, 6)(limit, out v)); return v; } }
    public string Hold { get { return (On ? "1" : "0") + "|" + Fps; } }
    public void Set(bool on, int fps)   // the driver only takes a new number while the limit is on
    {
        fps = Math.Max(Min, Math.Min(Max, fps)); if (Fps != fps) { if (!On) Good(Fn<SetFlag>(limit, 7)(limit, 1)); Good(Fn<SetInt>(limit, 8)(limit, fps)); } if (On != on) Good(Fn<SetFlag>(limit, 7)(limit, on ? (byte)1 : (byte)0));
    }
    public void Put(string held) { string[] p = held.Split('|'); int n; if (p.Length == 2 && int.TryParse(p[1], out n)) Set(p[0] == "1", n); }
}
