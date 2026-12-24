using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pouch;

/// <summary>What the chip hands over when it is dragged. "Names" is prepared ahead for files on a server.</summary>
sealed class DragLoad { public string[] Paths; public Pixels Image; public ShellNames Names; }

/// <summary>
/// The chip that lives inside the taskbar, next to the widgets of other programs. It has a place and keeps it: see Strip and Patience.
/// A window inside the taskbar shares its input queue with Explorer, so two rules keep the taskbar safe:
/// the "chip" thread only paints, moves and relays the mouse, and everything that may have to wait lives on the "watch" thread.
/// </summary>
sealed class TaskbarChip : IDisposable
{
    const string Bridge = "Windows.UI.Composition.DesktopWindowContentBridge";
    const uint EventCreate = 0x8000, EventHide = 0x8003, EventMoved = 0x800B, EventCloaked = 0x8017, EventUncloaked = 0x8018;

    // Everything below is raised on one of the two threads: only post to the UI from there.
    /// <summary>Mouse message with a position inside the chip.</summary>
    public event Action<uint, int, int> Mouse;
    /// <summary>Height of the taskbar in pixels and its DPI, at first and whenever they change.</summary>
    public event Action<int, int> HostChanged;
    /// <summary>False when there is no taskbar or no room left in it.</summary>
    public event Action<bool> Fits;
    /// <summary>How wide the chip may grow, in pixels, before it touches a neighbour.</summary>
    public event Action<int> Room;
    public event Action<bool> DragOver;
    public event Action<string[]> FilesDropped;
    /// <summary>The button went down, at that time of Environment.TickCount: a click or a drag is coming.</summary>
    public event Action<int> Pressed;
    public event Action<string[]> DragStarted;
    /// <summary>True when some program took the files.</summary>
    public event Action<string[], bool> DragEnded;
    /// <summary>The taskbar of another screen came, or the one we were given is gone.</summary>
    public event Action BarsChanged;

    /// <summary>Set by the UI: what goes along when the chip is dragged. Null when the pouch is empty.</summary>
    public volatile DragLoad Load;

    /// <summary>Set by the UI while a card or the panel is out: the chip stays where it is. It knows by itself about the pointer and the drags.</summary>
    public bool Busy { get => busy; set { if (busy == value) return; busy = value; wake.Set(); } }

    enum Way { AtOnce, Glide, Fade }
    sealed class Goal { public IntPtr Bar; public int Right; public bool Show; public Way Way; }

    readonly string barClass;
    readonly Func<IntPtr, Edges> look;
    /// <summary>The taskbar of another screen, when we were given one. The main one is looked for.</summary>
    readonly IntPtr only;
    readonly MessageThread paint;
    readonly Thread watch;
    readonly AutoResetEvent wake = new(false);
    readonly Native.WinEventProc onEvent;
    readonly object gate = new();
    RawWindow chip;
    DropIn dropIn;
    Goal goal;
    Pixels[] reel; long reelAt;
    volatile int rest = 1;
    volatile bool quit, buttonsMoved = true, busy, dragging, taking, animate = true;

    public TaskbarChip(string barClass = "Shell_TrayWnd", Func<IntPtr, Edges> look = null, IntPtr only = default)
    {
        this.barClass = barClass; this.look = look ?? AppButtons.Look; this.only = only; onEvent = OnEvent;
        paint = new MessageThread("chip");
        // UI Automation wants a thread without windows, in the multithreaded apartment.
        watch = new Thread(WatchLoop) { IsBackground = true, Name = "chip watch" };
        watch.SetApartmentState(ApartmentState.MTA); watch.Start();
    }

    /// <summary>
    /// Shows a new picture. The right edge stays where it is and the chip grows to the left, within the room it was given.
    /// "rest" is its width when it says nothing: the only one that decides where it stands.
    /// Every pixel that should react to the mouse needs an alpha of at least 1.
    /// </summary>
    public void SetImage(Pixels p, int rest) => Play(new[] { p }, rest);

    /// <summary>The same for a movement: shows these one after the other at the pace of ChipView, then stays on the last. Nothing the UI does meanwhile holds them up.</summary>
    public void Play(Pixels[] pictures, int rest)
    {
        lock (gate) { reel = pictures; reelAt = Now; } animate = Look.Animate;
        var resized = this.rest != rest; this.rest = rest;
        paint.Post(Roll); if (resized) wake.Set();
    }

    /// <summary>Call when Explorer restarted, a screen changed or the computer woke up.</summary>
    public void Recheck() { buttonsMoved = true; animate = Look.Animate; wake.Set(); }

    /// <summary>
    /// Where the chip is on screen, or where it would come out while the taskbar is hidden. Empty without a chip.
    /// While it glides, this is where it is going: what opens meanwhile stands at the right place.
    /// </summary>
    public Native.RECT ScreenRect
    {
        get
        {
            var h = chip?.Handle ?? IntPtr.Zero;
            if (h == IntPtr.Zero || !Native.IsShown(h) || !Native.GetWindowRect(h, out var r)) return default;
            Goal g; lock (gate) g = goal; if (g is { Show: true } && Native.GetAncestor(h, 1) == g.Bar && Native.GetWindowRect(g.Bar, out var b)) r = new(b.Left + g.Right - r.Width, r.Top, b.Left + g.Right, r.Bottom);
            // A hidden taskbar waits just outside of its screen, possibly over the next one.
            var on = Native.GetAncestor(h, 1); var m = (only != IntPtr.Zero ? Taskbars.ScreenOf(on) : Native.HomeOf(on)).Monitor;
            return new(r.Left, Math.Max(m.Top, Math.Min(r.Top, m.Bottom - 1)), r.Right, Math.Max(m.Top + 1, Math.Min(r.Bottom, m.Bottom)));
        }
    }

    public void Dispose() { quit = true; wake.Set(); paint.Post(() => { chip?.Destroy(); paint.Dispose(); }); }

    // ---- "chip" thread: no COM to Explorer, no SendMessage, no focus, no menu, no disk, no waiting

    void Apply()
    {
        Goal g; lock (gate) g = goal;
        if (g == null || quit) return;
        var h = chip?.Handle ?? IntPtr.Zero;
        if (h == IntPtr.Zero || !Native.IsWindow(h) || Native.GetAncestor(h, 1) != g.Bar)
        {
            chip?.Destroy(); chip = null;
            if (!g.Show) return;
            // WS_EX_NOPARENTNOTIFY (4) avoids a synchronous call into Explorer on every click.
            chip = new RawWindow("PouchChip", g.Bar, Native.WS_CHILD | Native.WS_CLIPSIBLINGS, Native.WS_EX_LAYERED | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | 4, OnMessage);
            h = chip.Handle; if (h == IntPtr.Zero) { chip = null; return; }
            dropIn = new DropIn(h, on => { taking = on; if (!on) wake.Set(); DragOver?.Invoke(on); }, f => FilesDropped?.Invoke(f));
            Native.RegisterDragDrop(h, dropIn); moving = tracking = taking = false;
        }
        if (!g.Show) { Halt(); tracking = false; Native.ShowWindow(h, 0); return; }
        if (g.Way == Way.AtOnce || !animate || !Native.IsWindowVisible(h)) { Halt(); from = to = shown = g.Right; alpha = 255; }
        // Asked again on its way: it goes on from where it is.
        else if (g.Right != to) { from = shown; to = g.Right; dim = alpha; fades = g.Way == Way.Fade; began = Now; Native.GetCursorPos(out resting); moving = true; Beat(); }
        Roll();
        // Just above the taskbar's own drawing, but never above the neighbours: some of them jump back on top when covered.
        var bridge = Native.FindWindowExW(g.Bar, IntPtr.Zero, Bridge, null); var after = IntPtr.Zero;
        var flags = Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW | Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOZORDER;
        if (bridge != IntPtr.Zero && !IsAbove(h, bridge)) { after = Native.GetWindow(bridge, 3); flags &= ~Native.SWP_NOZORDER; }
        Native.SetWindowPos(h, after, 0, 0, 0, 0, flags);
    }

    // The way to a new place. "shown" is where the right edge is now, inside the taskbar.
    int from, to, shown, dim, alpha = 255; long began; volatile bool moving, rolling; bool fades; int beating; Native.POINT resting = new(int.MinValue, 0);
    void Halt() => moving = false;

    /// <summary>Goes on at the pace of the screen for as long as something moves. Waiting for the screen is left to another thread: this one never waits.</summary>
    void Beat()
    {
        if (Interlocked.Exchange(ref beating, 1) == 1) return;
        System.Threading.Tasks.Task.Run(() =>
        {
            // Not disposed: a picture that took too long still speaks to it afterwards.
            var done = new AutoResetEvent(false); while (!quit && (moving || rolling)) { if (Native.DwmFlush() != 0) Thread.Sleep(15); paint.Post(() => { try { if (rolling) Roll(); if (moving) Advance(); } finally { done.Set(); } }); done.WaitOne(200); }
            Interlocked.Exchange(ref beating, 0); if (!quit && (moving || rolling)) Beat();
        });
    }

    void Advance()
    {
        const double Glide = 280, Out = 110, In = 160; var t = Now - began; var end = fades ? Out + In : Glide;
        if (t >= end) { Halt(); shown = to; alpha = 255; }
        else if (fades) { if (t < Out) alpha = (int)(dim * (1 - t / Out)); else { shown = to; alpha = (int)(255 * (t - Out) / In); } }
        else { var left = Math.Pow(1 - t / Glide, 3); shown = to + (int)Math.Round((from - to) * left); alpha = 255 - (int)((255 - dim) * left); }
        Paint();
    }

    /// <summary>One more picture of the movement, until the last.</summary>
    void Roll() { lock (gate) { rolling = chip != null && (Now - reelAt) * ChipView.Pace / 1000 < reel.Length - 1; if (!rolling) reel = new[] { reel[reel.Length - 1] }; } Paint(); if (rolling) Beat(); }

    static bool IsAbove(IntPtr a, IntPtr b) { for (var c = Native.GetWindow(a, 2); c != IntPtr.Zero; c = Native.GetWindow(c, 2)) if (c == b) return true; return false; }

    void Paint()
    {
        Pixels p; lock (gate) p = reel?[(int)Math.Min(reel.Length - 1, Math.Max(0, (Now - reelAt) * ChipView.Pace / 1000))];
        var h = chip?.Handle ?? IntPtr.Zero;
        if (p == null || h == IntPtr.Zero) return;
        var dc = Native.CreateCompatibleDC(IntPtr.Zero); var bmp = p.ToBitmap(dc); var old = Native.SelectObject(dc, bmp);
        var size = new Native.SIZE(p.W, p.H); var zero = new Native.POINT(); var blend = new Native.BLENDFUNCTION { Alpha = (byte)alpha, Format = 1 };
        // Position and size change in the same call, so the right edge never trembles. Inside a parent, the position is relative to it.
        var at = new Native.POINT(shown - p.W, 0);
        Native.UpdateLayeredWindow(h, IntPtr.Zero, ref at, ref size, dc, ref zero, 0, ref blend, 2);
        Native.SelectObject(dc, old); Native.DeleteObject(bmp); Native.DeleteDC(dc);
    }

    readonly IntPtr arrow = Native.LoadCursorW(IntPtr.Zero, new IntPtr(32512));
    volatile bool tracking; bool armed;
    Native.POINT down;

    IntPtr? OnMessage(uint m, IntPtr w, IntPtr l)
    {
        int x = (short)l.ToInt64(), y = (short)(l.ToInt64() >> 16);
        switch (m)
        {
            // By default Windows forwards these to the parent and waits for its answer. The parent is Explorer: never.
            case Native.WM_MOUSEACTIVATE: return new IntPtr(3);
            case Native.WM_SETCURSOR: Native.SetCursor(arrow); return new IntPtr(1);
            case 0x7B: case 0x20A: case 0x20E: case 0x319: return IntPtr.Zero; // context menu, wheels, media keys
            case 0x84: case 0x14: return new IntPtr(1); // hit test, erase
            case Native.WM_MOUSEMOVE:
                // It slid under a pointer that rests there: nobody came to it.
                if (!tracking && Native.GetCursorPos(out var now) && now.X == resting.X && now.Y == resting.Y) return IntPtr.Zero;
                if (!tracking) { var t = new Native.TRACKMOUSEEVENT { Size = Marshal.SizeOf<Native.TRACKMOUSEEVENT>(), Flags = 2, Hwnd = chip.Handle }; tracking = Native.TrackMouseEvent(ref t); }
                if (armed && Load != null && (Math.Abs(x - down.X) >= Native.GetSystemMetrics(68) || Math.Abs(y - down.Y) >= Native.GetSystemMetrics(69))) { armed = false; StartDrag(); return IntPtr.Zero; }
                Mouse?.Invoke(m, x, y); return IntPtr.Zero;
            case Native.WM_MOUSELEAVE: tracking = false; wake.Set(); Mouse?.Invoke(m, 0, 0); return IntPtr.Zero;
            case Native.WM_LBUTTONDOWN: down = new(x, y); armed = true; Native.SetCapture(chip.Handle); Pressed?.Invoke(Environment.TickCount); return IntPtr.Zero;
            // The click counts on release, so it can still turn into a drag.
            case Native.WM_LBUTTONUP: { var click = armed; armed = false; Native.ReleaseCapture(); if (click) Mouse?.Invoke(m, x, y); return IntPtr.Zero; }
            case Native.WM_CAPTURECHANGED: armed = false; return IntPtr.Zero;
            case Native.WM_RBUTTONUP: case Native.WM_MBUTTONUP: Mouse?.Invoke(m, x, y); return IntPtr.Zero;
            // Explorer may have taken the window with it. Asked later, Windows would not know it any more, and keep the chip in memory for good.
            case Native.WM_NCDESTROY: if (chip != null) Native.RevokeDragDrop(chip.Handle); tracking = armed = moving = false; wake.Set(); break;
        }
        return null;
    }

    void StartDrag()
    {
        var load = Load; if (load == null) return;
        var here = ScreenRect; var left = false; dragging = true; DragStarted?.Invoke(load.Paths); bool ok;
        try { ok = DragOut.Run(chip.Handle, load.Names ?? new ShellNames(load.Paths), load.Image, p => left |= !here.Contains(p)); } finally { tracking = dragging = false; wake.Set(); }
        DragEnded?.Invoke(load.Paths, ok);
        // Pressed and released without ever leaving the chip: the hand shook a little, it was a click.
        if (!ok && !left && !Native.KeyDown(0x1B)) Mouse?.Invoke(Native.WM_LBUTTONUP, 0, 0);
    }

    // ---- "watch" thread: owns no window, may wait for Explorer

    readonly List<IntPtr> hooks = new();
    readonly HashSet<uint> hooked = new();
    readonly HashSet<IntPtr> neighbours = new();
    readonly Patience patience = new();
    IntPtr bar;
    bool woken, told; bool? fits;
    long settleAt = long.MaxValue, measureAt; bool twice;
    Edges ends; int barHeight, barLeft, barWide, barDpi, room;

    static long Now => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000);

    void Hook(uint min, uint max, uint thread) => hooks.Add(Native.SetWinEventHook(min, max, IntPtr.Zero, onEvent, 0, thread, 0));

    void OnEvent(IntPtr hook, uint e, IntPtr h, int obj, int child, uint thread, uint time)
    {
        try { React(e, h, obj); } catch (Exception x) { Log.Write("window event", x); }
    }

    void React(uint e, IntPtr h, int obj)
    {
        if (obj != 0 || h == IntPtr.Zero || h == chip?.Handle) return;
        if (h == bar || neighbours.Contains(h) || bar != IntPtr.Zero && Native.GetAncestor(h, 1) == bar) { woken = true; return; }
        if (e == EventCreate && Native.ClassOf(h) is var born) { if (born == barClass) { woken = true; return; } if (only == IntPtr.Zero && born == Taskbars.Second) BarsChanged?.Invoke(); }
        // A program opened or closed: its button slides in or out of the taskbar, measure once that settles.
        if (e != EventMoved && Native.GetAncestor(h, 1) == Native.GetDesktopWindow()) { buttonsMoved = true; settleAt = Now + 700; }
    }

    void WatchLoop()
    {
        Hook(EventCreate, EventHide, 0); Hook(EventCloaked, EventUncloaked, 0); // rare events, cheap to hear from everyone
        var handles = new[] { wake.SafeWaitHandle.DangerousGetHandle() };
        while (!quit)
        {
            try { Step(); } catch (Exception e) { Log.Write("taskbar placement", e); }
            var soonest = Math.Min(settleAt, patience.Next);
            var end = Now + Math.Max(15, Math.Min(2000, soonest - Now)); woken = false;
            while (!quit && !woken && Now < end)
            {
                var r = Native.MsgWaitForMultipleObjectsEx(1, handles, (uint)Math.Max(1, end - Now), 0x4FF, 4);
                while (Native.PeekMessageW(out var m, IntPtr.Zero, 0, 0, 1)) Native.DispatchMessageW(ref m);
                if (r == 0) break;
            }
        }
        foreach (var h in hooks) Native.UnhookWinEvent(h);
    }

    void Step()
    {
        var found = FindBar();
        if (found != bar) { bar = found; patience.Afresh(); ends = default; buttonsMoved = true; settleAt = 0; }
        // Said again until somebody hears: it may be gone before we even begin, or before anybody listens.
        if (only != IntPtr.Zero && found == IntPtr.Zero) BarsChanged?.Invoke();
        // Heard from its first instant: one that has just been made has no size yet.
        var explorerThread = Native.GetWindowThreadProcessId(bar, out var explorer); if (bar != IntPtr.Zero && hooked.Add(explorerThread)) Hook(EventMoved, EventMoved, explorerThread);
        if (bar == IntPtr.Zero || !Native.GetWindowRect(bar, out var b) || b.Width <= b.Height)
        {
            // No taskbar, or a vertical one: there is no place for us.
            lock (gate) { if (goal is { Show: true }) { goal = new Goal { Bar = bar }; paint.Post(Apply); } }
            patience.Afresh(); Report(false); return;
        }

        var trayLeft = b.Right; var others = new List<(int L, int R)>(); neighbours.Clear();
        for (var c = Native.GetWindow(bar, 5); c != IntPtr.Zero; c = Native.GetWindow(c, 2))
        {
            var thread = Native.GetWindowThreadProcessId(c, out var pid);
            if (!Native.GetWindowRect(c, out var r)) continue;
            if (pid == explorer) { if (Native.IsShown(c) && r.Width > 0 && Native.ClassOf(c) == "TrayNotifyWnd") trayLeft = r.Left; continue; }
            if (pid == Native.Me) continue;
            neighbours.Add(c); if (hooked.Add(thread)) Hook(EventMoved, EventMoved, thread);
            if (Native.IsShown(c) && r.Width >= 8 && r.Width <= b.Width / 3) others.Add((r.Left, r.Right));
        }

        // On another screen, or at another scale, the taskbar draws its buttons at their new place a moment after its window changed: they are measured now, and once more then.
        var dpi = (int)Native.GetDpiForWindow(bar); var other = b.Width != barWide || b.Left != barLeft || dpi != barDpi; barWide = b.Width; barLeft = b.Left;
        if (other) patience.Afresh();
        if (other || buttonsMoved && (settleAt == long.MaxValue || Now >= settleAt) || Now >= measureAt)
        {
            buttonsMoved = other; settleAt = other ? Now + 1000 : long.MaxValue; measureAt = Now + 30_000; var was = ends;
            if (look(bar) is { Buttons: not null } now) ends = now; // unknown while the taskbar is hidden: keep the last value
            if (twice && (ends.Buttons != was.Buttons || only != IntPtr.Zero && ends.Clock != was.Clock)) patience.Afresh(); twice = other;
        }

        if (b.Height != barHeight || dpi != barDpi) { barHeight = b.Height; barDpi = dpi; told = false; }
        // The first look may be over before anybody listens.
        if (!told && HostChanged is { } tell) { told = true; tell(b.Height, dpi); }
        lock (gate) if (reel == null) return;

        // The other screens have no window for their clock, only a drawing. Not seen yet, it takes the room it usually does.
        var scale = dpi / 96.0; if (only != IntPtr.Zero) trayLeft = ends.Buttons == null ? b.Right - (int)(110 * scale) : ends.Clock is int c0 && c0 > b.Left && c0 < b.Right ? c0 : b.Right - (int)(8 * scale);

        // From here on, inside the taskbar: nothing changes when it moves as a whole.
        var strip = new Strip((ends.Buttons ?? b.Left + b.Width * 6 / 10) - b.Left, trayLeft - b.Left, rest, scale, others.Select(o => (o.L - b.Left, o.R - b.Left)), only == IntPtr.Zero ? 32 : 12);
        var before = patience.Right; var at = patience.Look(strip, Now, busy || tracking || dragging || taking); if (patience.Waiting) return;
        var free = at is int x ? strip.Room(x) : 0; if (free != room) { room = free; Room?.Invoke(free); }

        var g = new Goal { Bar = bar, Right = at ?? 0, Show = at != null, Way = patience.Jumped || at == null || before == null ? Way.AtOnce : strip.Crosses(before.Value, at.Value) ? Way.Fade : Way.Glide }; bool same;
        lock (gate) { same = goal != null && goal.Bar == g.Bar && goal.Right == g.Right && goal.Show == g.Show; if (!same) goal = g; }
        var h = chip?.Handle ?? IntPtr.Zero; var bridge = Native.FindWindowExW(bar, IntPtr.Zero, Bridge, null);
        if (!same || g.Show && (h == IntPtr.Zero || bridge != IntPtr.Zero && !IsAbove(h, bridge))) paint.Post(Apply);
        Report(g.Show);
    }

    void Report(bool ok) { if (fits != ok) { fits = ok; Fits?.Invoke(ok); } }

    IntPtr FindBar()
    {
        if (only != IntPtr.Zero) return Native.IsWindow(only) ? only : IntPtr.Zero;
        for (var t = Native.FindWindowExW(IntPtr.Zero, IntPtr.Zero, barClass, null); t != IntPtr.Zero; t = Native.FindWindowExW(IntPtr.Zero, t, barClass, null))
            if (Native.FindWindowExW(t, IntPtr.Zero, "TrayNotifyWnd", null) != IntPtr.Zero) return t;
        return IntPtr.Zero;
    }
}

/// <summary>
/// The taskbar at one moment, in pixels from its left edge, and all that can be said about a place in it. No window, no clock.
/// A place is told by its right edge, because that is what stays put when the chip changes size.
/// </summary>
sealed class Strip
{
    readonly int buttons, clock, wide, gap, spare, far;
    /// <summary>The neighbours, the rightmost first.</summary>
    readonly List<(int L, int R)> others;

    /// <summary>Between the end of the app buttons and the beginning of the clock area. "wide" is the chip when it says nothing.</summary>
    public Strip(int buttons, int clock, int wide, double scale, IEnumerable<(int L, int R)> others, int air = 32)
    {
        // One more icon beside the clock takes 32: with that much air on its right, the chip is not even touched. Where no icon ever comes, less is enough.
        this.buttons = buttons; this.clock = clock; this.wide = wide; gap = Math.Max(1, (int)(2 * scale)); spare = (int)Math.Round(air * scale); far = (int)Math.Round(140 * scale);
        this.others = others.Where(o => o.R > Low && o.L < clock).OrderByDescending(o => o.R).ThenByDescending(o => o.L).ToList();
    }

    int Low => buttons + 4 * gap;
    int Least => wide + 2 * gap;

    /// <summary>
    /// The best place: left of the crowd, which is the clock area and every neighbour up to the first roomy hole. In a narrow hole between two of them,
    /// each would push us in turn. Only when the app buttons come too close, the rightmost hole that holds us. Null when there is none.
    /// </summary>
    public int? Best()
    {
        var edge = clock; int? hole = null; int At(int room) => edge - gap - Math.Min(spare, room - Least);
        foreach (var (l, r) in others)
        {
            if (edge - r >= Least + spare) return At(edge - r);
            if (hole == null && edge - r >= Least) hole = At(edge - r);
            edge = Math.Min(edge, l);
        }
        var last = edge - Low + gap; return last >= Least ? At(last) : hole;
    }
    /// <summary>The same with room for two icons where there is any: for a move that nobody asked for, so that no other follows.</summary>
    public int? Airy() { var at = Best(); return at - spare is int more && !Covered(more) && !Tight(more) ? more : at; }

    /// <summary>Somebody stands on this place, or the app buttons need it.</summary>
    public bool Covered(int at) => at - wide < buttons + gap || at > clock || others.Any(o => o.L < at && o.R > at - wide);
    /// <summary>Between two neighbours, with nothing to spare.</summary>
    public bool Tight(int at) => others.Any(o => o.R <= at - wide) && at + Hole(at) - others.Where(o => o.R <= at - wide).Max(o => o.R) < Least + spare;
    /// <summary>A large part of the crowd has left: one time the usual coming and going, or more.</summary>
    public bool Deserted(int at, int times = 1) => Hole(at) > far * times;
    int Hole(int at) => others.Where(o => o.L >= at).Select(o => o.L).Append(clock).Min() - at;
    /// <summary>How wide the chip may grow to the left.</summary>
    public int Room(int at) => Math.Max(wide, at - others.Where(o => o.L < at - wide).Select(o => o.R + gap).Append(Low).Max());
    /// <summary>Somebody stands in the way. Who came over us from behind does not.</summary>
    public bool Crosses(int from, int to) => to < from ? clock < from - wide || others.Any(o => o.L < from - wide && o.R > to - wide) : others.Any(o => o.R > from && o.L < to);
    public bool Same(Strip o) => o != null && buttons == o.buttons && clock == o.clock && wide == o.wide && gap == o.gap && others.SequenceEqual(o.others);
}

/// <summary>
/// When to move. The neighbours catch up one after the other when an icon comes or goes, and most of the time there is nothing to do once they have:
/// a pocket that answers each of them never stands still. The time is given, in milliseconds.
/// </summary>
sealed class Patience
{
    const long Still = 300, Most = 1200, Early = 20_000, Calm = 1000, Back = 60_000, Memory = 600_000, Day = 8 * 3_600_000;

    /// <summary>The right edge of the chip. Null when there is no room for it.</summary>
    public int? Right { get; private set; }
    /// <summary>When to look again although nothing happened.</summary>
    public long Next { get; private set; } = long.MaxValue;
    /// <summary>Everything is new, and the neighbours are not in place yet: nothing is decided.</summary>
    public bool Waiting { get; private set; }
    /// <summary>The last look gave a place that has nothing to do with the one before.</summary>
    public bool Jumped { get; private set; }

    Strip last; int moves;
    bool fresh = true, first = true, held, corrected;
    long still, placed, moved, asked = -1, covered = -1, deserted = -1, pushed = -Day;

    /// <summary>Another taskbar, screen or scale: the place we had means nothing any more.</summary>
    public void Afresh() => fresh = true;

    /// <summary>For how long somebody may stand on us. Two moves within ten minutes are enough: after that, each one takes twice the patience of the one before, until it is quiet for as long.</summary>
    public long Limit => Most * Slow;
    long Slow => 1L << Math.Min(10, Math.Max(0, moves - 1));

    /// <summary>Gives the place for now. "busy" when the user is at it: then it does not move.</summary>
    public int? Look(Strip s, long now, bool busy)
    {
        if (!s.Same(last)) { last = s; still = now; }
        Next = long.MaxValue; Waiting = Jumped = false; if (now - moved >= Memory) moves = 0;
        if (fresh)
        {
            // The very first time it shows up at once.
            if (asked < 0) asked = now; if (!first && Wait(Math.Min(still + Still, asked + Most), now)) { Waiting = true; return Right; }
            fresh = first = corrected = false; asked = covered = deserted = -1; placed = now; moves = 0; Jumped = true; return Right = s.Best();
        }
        if (Right is not int at)
        {
            if (s.Best() is not int one) { covered = -1; return null; }
            if (covered < 0) covered = now; if (Wait(Math.Min(still + Still * Slow, covered + Limit), now)) return null;
            covered = -1; Jumped = true; return Right = one;
        }
        if (!s.Deserted(at)) deserted = -1; else if (deserted < 0) deserted = now;
        if (busy) { held = true; return at; }
        if (held) { held = false; still = now; covered = -1; }
        if (s.Covered(at))
        {
            if (covered < 0) covered = now; if (Wait(Math.Min(still + Still * Slow, covered + Limit), now)) return at;
            pushed = now; return Move(s.Best(), now);
        }
        covered = -1; if (moves > 1) { if (deserted >= 0) Wait(moved + Memory, now); return at; }
        // All programs start together with Windows: one that came after us may have shut us in.
        if (!corrected && now - placed < Early && s.Tight(at) && s.Best() is int better && better != at && !s.Tight(better)) { if (Wait(still + Calm, now)) return at; corrected = true; return Move(better, now); }
        // Back to the right, when much of the crowd has left for good. Whoever pushed us today will be back, unless the hole is a very large one.
        if (deserted >= 0 && s.Airy() is int right && right > at) { if (Wait(Math.Max(Math.Max(deserted + Back, still + Still), s.Deserted(at, 2) ? 0 : pushed + Day), now)) return at; return Move(right, now); }
        return at;
    }

    bool Wait(long until, long now) { if (now >= until) return false; Next = Math.Min(Next, until); return true; }
    int? Move(int? to, long now) { moves++; moved = now; deserted = covered = -1; return Right = to; }
}

/// <summary>Where the app buttons end, null when that could not be read, and where the clock area begins, null when there is none.</summary>
readonly record struct Edges(int? Buttons, int? Clock = null) { public static implicit operator Edges(int? buttons) => new(buttons); }

/// <summary>
/// Where the app buttons end and the clock begins. The old window rectangles lie about it, only UI Automation knows.
/// Asks the taskbar's own drawing surface, which skips the neighbours' windows and stays fast.
/// </summary>
static class AppButtons
{
    static IUIAutomation2 ui; static object everything; static ICacheRequest cache; static readonly object one = new();

    /// <summary>Each taskbar asks from a thread of its own: one after the other.</summary>
    public static Edges Look(IntPtr bar) { lock (one) return Ask(bar); }

    static Edges Ask(IntPtr bar)
    {
        try
        {
            var bridge = Native.FindWindowExW(bar, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);
            if (bridge == IntPtr.Zero)
            {
                // A taskbar in the older style, for example restored by a third-party tool: there the plain rectangle is true.
                var rebar = Native.FindWindowExW(bar, IntPtr.Zero, "ReBarWindow32", null); var tasks = Native.FindWindowExW(rebar, IntPtr.Zero, "MSTaskSwWClass", null);
                return tasks != IntPtr.Zero && Native.GetWindowRect(tasks, out var old) ? old.Right : default(int?);
            }
            if (ui == null)
            {
                var u = (IUIAutomation2)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("e22ad333-b25f-460c-83d0-0581107395c9")));
                u.put_ConnectionTimeout(500); u.put_TransactionTimeout(1000);
                u.CreateCacheRequest(out cache); cache.AddProperty(30001); cache.AddProperty(30011); cache.AddProperty(30012); cache.put_AutomationElementMode(0);
                u.CreateTrueCondition(out everything); ui = u;
            }
            if (ui.ElementFromHandle(bridge, out var root) < 0 || root == null || root.FindAllBuildCache(4, everything, cache, out var all) < 0 || all == null) return default;
            all.get_Length(out var n); int? right = null, clock = null;
            for (var i = 0; i < n; i++)
            {
                all.GetElement(i, out var e); e.GetCachedPropertyValue(30012, out var cls); e.GetCachedPropertyValue(30011, out var id);
                var tray = (cls as string)?.StartsWith("SystemTray.") == true; if (!tray && cls as string != "Taskbar.TaskListButtonAutomationPeer" && id as string is not ("StartButton" or "SearchButton" or "TaskViewButton")) continue;
                e.GetCachedPropertyValue(30001, out var r);
                if (r is not double[] { Length: 4 } d || d[2] <= 0) continue;
                if (tray) clock = Math.Min(clock ?? int.MaxValue, (int)Math.Floor(d[0])); else right = Math.Max(right ?? int.MinValue, (int)Math.Ceiling(d[0] + d[2]));
            }
            return new(right, clock);
        }
        catch (COMException) { ui = null; return default; }
    }

    // Only the few methods we call have a real signature, the others keep the table in order.
    [ComImport, Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IUIAutomation2
    {
        void a1(); void a2(); void a3(); [PreserveSig] int ElementFromHandle(IntPtr h, out IElement e); void a5(); void a6(); void a7(); void a8(); void a9(); void a10(); void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17();
        void CreateCacheRequest(out ICacheRequest c); void CreateTrueCondition([MarshalAs(UnmanagedType.IUnknown)] out object c);
        void a20(); void a21(); void a22(); void a23(); void a24(); void a25(); void a26(); void a27(); void a28(); void a29(); void a30(); void a31(); void a32(); void a33(); void a34(); void a35(); void a36(); void a37(); void a38(); void a39(); void a40(); void a41(); void a42(); void a43(); void a44(); void a45(); void a46(); void a47(); void a48(); void a49(); void a50(); void a51(); void a52(); void a53(); void a54(); void a55();
        void b1(); void b2(); void b3(); void put_ConnectionTimeout(uint ms); void b5(); void put_TransactionTimeout(uint ms);
    }
    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IElement { void a1(); void a2(); void a3(); void a4(); void a5(); [PreserveSig] int FindAllBuildCache(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition, ICacheRequest c, out IElementArray a); void a7(); void a8(); void a9(); [PreserveSig] int GetCachedPropertyValue(int id, [MarshalAs(UnmanagedType.Struct)] out object v); }
    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IElementArray { void get_Length(out int n); void GetElement(int i, out IElement e); }
    [ComImport, Guid("b32a92b5-bc25-4078-9c08-d7ee95c48e03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICacheRequest { void AddProperty(int id); void a2(); void a3(); void a4(); void put_TreeScope(int s); void a6(); void a7(); void a8(); void put_AutomationElementMode(int m); }
}
