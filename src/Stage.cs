using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Pouch;

/// <summary>How a window stands at one instant: its size, how much of it can be seen, its lean in degrees, and how far it is from its place, in pixels.</summary>
public readonly record struct Pose(double Size, double Seen, double Lean = 0, double X = 0, double Y = 0)
{
    /// <summary>In its place, whole.</summary>
    public static readonly Pose Rest = new(1, 1);
}

/// <summary>One number on its way from a value to another. "How" goes from 0 to 1, and starts fast and settles gently unless told otherwise.</summary>
public readonly record struct Way(double From, double To, double Ms, Func<double, double> How = null, double After = 0)
{
    public static double Settle(double t) => 1 - Math.Pow(1 - t, 4);
    public static double Leave(double t) => t * t * t;
    public static double Slow(double t) => 1 - Math.Pow(1 - t, 3);
    public static double Both(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(2 - 2 * t, 3) / 2;
    /// <summary>Goes a little too far, then comes back.</summary>
    public static Func<double, double> Past(double much) => t => 1 - (Math.Pow(1 - t, 3) - (1 - t) * much * Math.Sin(Math.PI * (1 - t)));
    public static Way Still(double at) => new(at, at, 0);

    public double At(double ms) => From == To || ms >= After + Ms ? To : ms <= After ? From : From + (To - From) * (How ?? Settle)((ms - After) / Ms);
    public double End => From == To ? 0 : After + Ms;
}

/// <summary>
/// Hands a window over to the part of Windows that puts pictures on the screen. That one grows it, fades it and carries it by itself, at every beat of the screen,
/// however busy this program is. Meanwhile the window itself is there and lives on, but is not shown: what moves is its picture.
/// </summary>
sealed class Stage
{
    readonly Popup real; RawWindow front; ITarget target; IVisual visual; IScale scale; IRotate turn; ITranslate slide; IEffects look; Native.RECT place;
    readonly DispatcherTimer end = new(); readonly Stopwatch clock = new(); Way size = Way.Still(1), seen = Way.Still(1), lean, x, y; Action done;

    /// <summary>The picture is on, and the window itself hidden.</summary>
    public bool On { get; private set; }
    /// <summary>Set to false by the film, which has a clock of its own, and by Windows when it refuses. Then WPF moves the windows, as well as it can.</summary>
    public static bool Works = true;
    /// <summary>For tests: what moves can be filmed, although what stands still cannot.</summary>
    internal static readonly bool Filmed = Environment.GetEnvironmentVariable("POUCH_FILMED") != null;
    static IDevice device; static int refused; IDevice mine; bool solid;

    public Stage(Popup real) { this.real = real; end.Tick += (_, _) => { end.Stop(); var next = done; done = null; next?.Invoke(); }; }

    /// <summary>Where it stands right now.</summary>
    public Pose Now { get { var t = clock.Elapsed.TotalMilliseconds; return new(size.At(t), seen.At(t), lean.At(t), x.At(t), y.At(t)); } }

    /// <summary>
    /// Sends its picture on its way and hides the window itself. "aroundX" and "aroundY" are the point it grows and turns around, in pixels from its corner.
    /// "then" is called once it has arrived, unless it was sent somewhere else meanwhile. False when Windows does not want to.
    /// </summary>
    public bool Go(double aroundX, double aroundY, Way size, Way seen, Way lean = default, Way x = default, Way y = default, bool ghost = true, Action then = null)
    {
        if (!Works || real.Handle == IntPtr.Zero) return false;
        try
        {
            Set(); scale.SetCenterX((float)aroundX); scale.SetCenterY((float)aroundY); turn.SetCenterX((float)aroundX); turn.SetCenterY((float)aroundY);
            if (Moves(size) is { } a) { scale.SetScaleXBy(a); scale.SetScaleYBy(a); } else { scale.SetScaleX((float)size.To); scale.SetScaleY((float)size.To); }
            if (Moves(seen) is { } b) look.SetOpacityBy(b); else look.SetOpacity((float)seen.To); if (Moves(lean) is { } c) turn.SetAngleBy(c); else turn.SetAngle((float)lean.To);
            if (Moves(x) is { } d) slide.SetOffsetXBy(d); else slide.SetOffsetX((float)x.To); if (Moves(y) is { } e) slide.SetOffsetYBy(e); else slide.SetOffsetY((float)y.To);
            (this.size, this.seen, this.lean, this.x, this.y) = (size, seen, lean, x, y); Native.SetFlag(front.Handle, Native.GWL_EXSTYLE, Native.WS_EX_TRANSPARENT, ghost); solid = !ghost;
            // As late as possible: from here to the end of this beat nothing keeps it from captures.
            if (!On && real.Private) { real.Keep(false); place = default; } Native.GetWindowRect(real.Handle, out var r); var moved = (r.Left, r.Top, r.Right, r.Bottom) != (place.Left, place.Top, place.Right, place.Bottom); if (moved) { place = r; Dress(); }
            device.Commit(); clock.Restart();
            if (!On || moved) Native.SetWindowPos(front.Handle, new IntPtr(-1), r.Left, r.Top, r.Width, r.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW); if (!On) { real.Cloak(true); On = true; }
            done = then; end.Stop(); end.Interval = TimeSpan.FromMilliseconds(new[] { size, seen, lean, x, y }.Max(w => w.End) + 24); end.Start(); return true;
        }
        // Whatever it is, the window must not stay behind: WPF takes over.
        catch (Exception e) { Refused(e); if (On) Back(); else real.Keep(true); return false; }
    }

    /// <summary>What moves the pictures may have been started again since the last time: once more with a new one, later, but not for ever.</summary>
    void Refused(Exception e) { Log.Write("stage", e); if (++refused > 2) Works = false; try { Drop(); } catch (Exception x) { Log.Write("stage", x); } device = null; }

    /// <summary>Has everything at hand, so that the first time is as quick as the next ones.</summary>
    public void Prepare() { if (Works) try { Set(); } catch (Exception e) { Refused(e); } }

    /// <summary>The window itself takes the place of its picture.</summary>
    public void Back()
    {
        end.Stop(); done = null; if (!On) return; On = false;
        // Both at the start of the same beat, so that neither a hole nor two of them is seen. Kept from captures again only then: its picture, if it were still there, would turn black.
        Native.DwmFlush(); real.Cloak(false, false); if (front != null) Native.ShowWindow(front.Handle, 0); real.Keep(true);
    }

    /// <summary>Nothing of it is left on the screen. The window itself stays hidden.</summary>
    public void Off() { end.Stop(); done = null; On = false; if (front != null) Native.ShowWindow(front.Handle, 0); }

    public void Close() { Off(); Drop(); }

    void Set()
    {
        if (device == null) { var id = typeof(IDevice).GUID; Marshal.ThrowExceptionForHR(DCompositionCreateDevice(IntPtr.Zero, ref id, out var made)); device = (IDevice)made; }
        // Another window met a new device first: what was made with the old one is of no use any more.
        if (front != null && mine != device) { var was = On; Off(); Drop(); if (was) real.Cloak(false); }
        if (front != null) return; const uint NoPicture = 0x00200000; mine = device;
        front = new RawWindow("Pouch.Stage", IntPtr.Zero, 0x80000000, NoPicture | Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, Hear); Native.SetLayeredWindowAttributes(front.Handle, 0, 255, 2); if (real.Private && !Filmed) Native.SetWindowDisplayAffinity(front.Handle, 0x11);
        device.CreateTargetForHwnd(front.Handle, true, out target); device.CreateVisual(out visual); device.CreateScaleTransform(out scale); device.CreateRotateTransform(out turn); device.CreateTranslateTransform(out slide); device.CreateEffectGroup(out look);
        device.CreateTransformGroup(new[] { (ITransform)scale, (ITransform)turn, (ITransform)slide }, 3, out var all); visual.SetTransform(all); visual.SetEffect((IEffect)look); target.SetRoot(visual); place = default;
    }

    /// <summary>What is pressed or turned on the picture is meant for the window: it takes its place at once, and hears of it.</summary>
    IntPtr? Hear(uint m, IntPtr w, IntPtr l) { if (!On || !solid || m is not (0x201 or 0x204 or 0x207 or 0x20A)) return null; Back(); real.Pressed(m, w, l); return IntPtr.Zero; }

    void Dress() { device.CreateSurfaceFromHwnd(real.Handle, out var picture); visual.SetContent(picture); }

    void Drop()
    {
        foreach (var o in new object[] { target, visual, scale, turn, slide, look }) if (o != null) Marshal.ReleaseComObject(o); target = null; visual = null; scale = null; turn = null; slide = null; look = null; front?.Destroy(); front = null; place = default;
    }

    /// <summary>The compositor only knows cubics: any curve is cut in as many of them as it takes.</summary>
    static IAnimation Moves(Way w)
    {
        if (w.From == w.To) return null; device.CreateAnimation(out var a); const int Parts = 10; double start = w.After / 1000, one = w.Ms / 1000 / Parts, near = one / 50; double At(double s) => w.At(s * 1000); if (start > 0) a.AddCubic(0, (float)w.From, 0, 0, 0);
        for (var n = 0; n < Parts; n++)
        {
            double t0 = start + n * one, t1 = t0 + one, from = At(t0), to = At(t1), d0 = (At(t0 + near) - from) / near, d1 = (to - At(t1 - near)) / near;
            a.AddCubic(t0, (float)from, (float)d0, (float)((3 * (to - from) / one - 2 * d0 - d1) / one), (float)((2 * (from - to) / one + d0 + d1) / (one * one)));
        }
        a.End(start + Parts * one, (float)w.To); return a;
    }

    // ---- DirectComposition, only what is used. The names of the rest keep its place in the list.

    [DllImport("dcomp")] static extern int DCompositionCreateDevice(IntPtr dxgi, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object device);

    [ComImport, Guid("C37EA93A-E7AA-450D-B16F-9746CB0407F3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        void Commit(); void WaitForCommitCompletion(); void GetFrameStatistics(); void CreateTargetForHwnd(IntPtr h, [MarshalAs(UnmanagedType.Bool)] bool topmost, out ITarget target); void CreateVisual(out IVisual visual);
        void CreateSurface(); void CreateVirtualSurface(); void CreateSurfaceFromHandle(); void CreateSurfaceFromHwnd(IntPtr h, [MarshalAs(UnmanagedType.IUnknown)] out object surface);
        void CreateTranslateTransform(out ITranslate t); void CreateScaleTransform(out IScale t); void CreateRotateTransform(out IRotate t); void CreateSkewTransform(); void CreateMatrixTransform();
        void CreateTransformGroup([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Interface, SizeParamIndex = 1)] ITransform[] some, uint count, out ITransform all);
        void CreateTranslateTransform3D(); void CreateScaleTransform3D(); void CreateRotateTransform3D(); void CreateMatrixTransform3D(); void CreateTransform3DGroup(); void CreateEffectGroup(out IEffects g); void CreateRectangleClip(); void CreateAnimation(out IAnimation a);
    }
    [ComImport, Guid("EACDD04C-117E-4E17-88F4-D1B12B0E3D89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ITarget { void SetRoot(IVisual v); }
    [ComImport, Guid("4D93059D-097B-4651-9A60-F0F25116E2F3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVisual
    {
        void SetOffsetXBy(IAnimation a); void SetOffsetX(float x); void SetOffsetYBy(IAnimation a); void SetOffsetY(float y); void SetTransform(ITransform t); void SetTransformMatrix(); void SetTransformParent(); void SetEffect(IEffect e);
        void SetBitmapInterpolationMode(int mode); void SetBorderMode(int mode); void SetClipBy(); void SetClip(); void SetContent([MarshalAs(UnmanagedType.IUnknown)] object content);
    }
    [ComImport, Guid("FD55FAA7-37E0-4C20-95D2-9BE45BC33F55"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ITransform { }
    [ComImport, Guid("EC81B08F-BFCB-4E8D-B193-A915587999E8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEffect { }
    [ComImport, Guid("71FDE914-40EF-45EF-BD51-68B037C339F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IScale { void SetScaleXBy(IAnimation a); void SetScaleX(float x); void SetScaleYBy(IAnimation a); void SetScaleY(float y); void SetCenterXBy(IAnimation a); void SetCenterX(float x); void SetCenterYBy(IAnimation a); void SetCenterY(float y); }
    [ComImport, Guid("641ED83C-AE96-46C5-90DC-32774CC5C6D5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRotate { void SetAngleBy(IAnimation a); void SetAngle(float degrees); void SetCenterXBy(IAnimation a); void SetCenterX(float x); void SetCenterYBy(IAnimation a); void SetCenterY(float y); }
    [ComImport, Guid("06791122-C6F0-417D-8323-269E987F5954"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITranslate { void SetOffsetXBy(IAnimation a); void SetOffsetX(float x); void SetOffsetYBy(IAnimation a); void SetOffsetY(float y); }
    [ComImport, Guid("A7929A74-E6B2-4BD6-8B95-4040119CA34D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEffects { void SetOpacityBy(IAnimation a); void SetOpacity(float o); }
    [ComImport, Guid("CBFD91D9-51B2-45E4-B3DE-D19CCFB863C5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAnimation { void Reset(); void SetAbsoluteBeginTime(long at); void AddCubic(double from, float constant, float linear, float square, float cube); void AddSinusoidal(); void AddRepeat(); void End(double at, float value); }
}
