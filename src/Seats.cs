using System;
using System.Collections.Generic;
using System.Linq;

namespace Pouch;

/// <summary>A taskbar, and the pocket that sits in it.</summary>
sealed class Seat
{
    /// <summary>The taskbar of another screen. Zero for the main one, which is looked for again whenever it goes.</summary>
    public readonly IntPtr Bar;
    public readonly ChipView Face;
    /// <summary>Null while the user wants none.</summary>
    public TaskbarChip Chip { get; private set; }
    /// <summary>Unknown at first, then whether there is room for it.</summary>
    public bool? Fits;
    /// <summary>The height of the taskbar in pixels, and its DPI.</summary>
    public int High = 48, Dpi = 96;

    public Seat(IntPtr bar) { Bar = bar; Face = new ChipView((p, rest) => Chip?.SetImage(p, rest), (all, rest) => Chip?.Play(all, rest)); }

    public Home Home { get { var c = Chip?.ScreenRect ?? default; var at = c.Width > 0 ? c.Centre : new Native.POINT(0, 0); return new(c, Native.MonitorAt(at), Native.ScaleAt(at), High, this); } }

    public TaskbarChip Sit() => Chip = new TaskbarChip(only: Bar);
    public void Rise() { Face.Hover(false); Face.SetOut(false); Face.SetOpen(false); Chip?.Dispose(); Chip = null; Fits = null; }
}

/// <summary>The taskbars of the other screens. Windows makes and takes them away as screens come and go, or as its settings say.</summary>
static class Taskbars
{
    public const string Second = "Shell_SecondaryTrayWnd";

    public static List<IntPtr> Others() { var all = new List<IntPtr>(); for (var h = IntPtr.Zero; (h = Native.FindWindowExW(IntPtr.Zero, h, Second, null)) != IntPtr.Zero;) all.Add(h); return all; }

    /// <summary>The screen of such a taskbar, never the main one. While it hides, only its edge is still there: the rest may lie over the screen below.</summary>
    public static Native.MONITORINFO ScreenOf(IntPtr bar) { Native.GetWindowRect(bar, out var r); var x = r.Centre.X; var m = Native.MonitorAt(new(x, r.Top)); return (m.Flags & 1) == 0 ? m : Native.MonitorAt(new(x, r.Bottom - 1)); }
}

/// <summary>The pockets, one per taskbar.</summary>
sealed partial class Core
{
    /// <summary>The main one first. That one is always there, even when it has no pocket.</summary>
    readonly List<Seat> seats = new() { new Seat(IntPtr.Zero) };
    public Seat Main => seats[0];
    public IReadOnlyList<Seat> Seats => seats;

    void Sit(Seat s)
    {
        var chip = s.Sit(); void Ui(Action a) => ui.BeginInvoke(new Action(() => { if (s.Chip == chip) a(); }));
        chip.HostChanged += (h, d) => Ui(() => { s.High = h; s.Dpi = d; Pictures.MiniSize = 190 * seats.Max(x => x.Dpi) / 96; s.Face.SetHost(h, d); UpdateLoad(); });
        chip.Fits += ok => Ui(() => { s.Fits = ok; ShowTray(); }); chip.Room += px => Ui(() => s.Face.SetRoom(px)); chip.BarsChanged += () => ui.BeginInvoke(new Action(FollowBars));
        chip.Mouse += (m, _, _) => Ui(() => OnChipMouse(s, m)); chip.Pressed += at => Ui(() => OnChipPressed(s, at));
        chip.DragOver += on => Ui(() => s.Face.SetDropping(on)); chip.FilesDropped += f => Ui(() => TakeIn(f));
        chip.DragStarted += f => Ui(() => { dwell.Stop(); dragged = s; chipWasOpen |= IsAt(s) && panel.IsOpen && panel.HasFocus; panel.Dismiss(); LeaveFloats(); s.Face.SetOut(true); MarkUsed(f); NoteDrag(f); });
        chip.DragEnded += (f, ok) => Ui(() => { Let(s); s.Face.Hover(false); s.Face.SetOut(false); if (ok) NoteDrag(f); });
        if (Paused) s.Face.SetPaused(true); s.Face.SetItem(Store.Latest); UpdateLoad();
    }

    void Unsit(Seat s) { if (over == s) { dwell.Stop(); Unready(); near.Start(); } Let(s); s.Rise(); }
    /// <summary>Neither the pointer nor a drag is on this one any more.</summary>
    void Let(Seat s) { if (over == s) over = null; if (dragged == s) dragged = null; }

    /// <summary>A pocket for each taskbar there is now, and none for those that are gone.</summary>
    void FollowBars()
    {
        if (quitting) return; var bars = Settings.ShowChip ? Taskbars.Others() : new(); var gone = seats.Skip(1).Where(s => !bars.Contains(s.Bar)).ToList(); var news = bars.Where(b => seats.All(s => s.Bar != b)).Select(b => new Seat(b)).ToList();
        foreach (var s in gone) { seats.Remove(s); Unsit(s); s.Face.SetItem(null); } seats.AddRange(news); foreach (var s in news) Sit(s);
        // The cards of that screen find their pocket, or lose it.
        if (floats.Count > 0 && gone.Count + news.Count > 0) Shift();
    }

    void Recheck() { foreach (var s in seats) s.Chip?.Recheck(); FollowBars(); }

    /// <summary>The place of the main pocket.</summary>
    public Home Home => Main.Home;

    /// <summary>The place that answers for a point on screen: the pocket of that screen, or the screen alone when it has none.</summary>
    Home On(Native.POINT p)
    {
        var screen = Native.MonitorFromPoint(p, 2);
        foreach (var s in seats) { var h = s.Home; if ((h.HasChip || s == Main) && Native.MonitorFromPoint(h.HasChip ? h.Chip.Centre : new(0, 0), 2) == screen) return h; }
        return new(default, Native.MonitorAt(p), Native.ScaleAt(p));
    }

    /// <summary>The same place as it is now: its pocket may have moved, or be gone.</summary>
    public Home Now(Home h) => h.Seat is not { } s ? h : seats.Contains(s) && s.Home is { HasChip: true } now ? now : On(h.Screen.Monitor.Centre);

    /// <summary>Where the hand is.</summary>
    Home Hand() => FloatWindow.Pointer() is { } p ? On(p) : Home;
    /// <summary>Tests have no window in front.</summary>
    internal static Func<IntPtr> Front = Native.GetForegroundWindow;
    /// <summary>Where the user is looking: at the window in front. The desktop lies behind all screens, there only the hand tells.</summary>
    Home Eyes() => Front() is var h && h != IntPtr.Zero && Native.ClassOf(h) is not ("Progman" or "WorkerW") && Native.GetWindowRect(h, out var r) ? On(r.Centre) : Hand();
    /// <summary>The pocket on the screen where the hand is, or the main one.</summary>
    Seat Nearby() => Hand().Seat ?? Main;
    /// <summary>The one that speaks: the user has just been in the panel above it, or it is the nearest.</summary>
    Seat Speaker() => (panel.IsOpen || DateTime.UtcNow - panel.ClosedAt < TimeSpan.FromSeconds(4)) && Now(panel.At) is { HasChip: true } h ? h.Seat ?? Nearby() : Nearby();
    /// <summary>The panel stands above this one, or did the last time.</summary>
    bool IsAt(Seat s) => panel.At.Seat == s;
}
