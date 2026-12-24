using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Pouch;

/// <summary>Two screens, each with a taskbar and a pocket in it. They need a second screen: without one, they say so and leave.</summary>
static partial class Hands
{
    /// <summary>A window with a thread of its own, as the ones of other programs.</summary>
    internal sealed class Stand : IDisposable
    {
        readonly MessageThread thread = new("stand-in"); RawWindow w; public IntPtr Handle;
        public Stand(string cls, Native.RECT r, uint style = 0, uint ex = 0)
        {
            using var made = new ManualResetEventSlim(); thread.Post(() => { w = new RawWindow(cls, IntPtr.Zero, Native.WS_POPUP | Native.WS_VISIBLE | style, ex, (_, _, _) => null); Handle = w.Handle; Native.SetWindowPos(Handle, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, 0); made.Set(); }); made.Wait();
        }
        public void Dispose() { thread.Post(() => w.Destroy()); for (var n = 0; n < 100 && Native.IsWindow(Handle); n++) Thread.Sleep(10); thread.Dispose(); }
    }

    static Native.MONITORINFO? Other { get { foreach (var s in Native.Screens()) if ((s.Flags & 1) == 0) return s; Console.WriteLine("  (a single screen here: skipped)"); return null; } }
    static Stand SecondBar(Native.MONITORINFO m) => new(Taskbars.Second, new(m.Monitor.Left, m.Monitor.Bottom - 48, m.Monitor.Right, m.Monitor.Bottom));

    /// <summary>A pouch with a pocket on both screens, and a pointer that goes where it is told.</summary>
    static void AtBothPockets(string name, Action<Settings> set, int files, Action<Core, Seat, Native.MONITORINFO, Action<Native.POINT>> play)
    {
        if (Other is not { } m) return; using var second = SecondBar(m); var was = FloatWindow.Pointer; var at = new Native.POINT(5, 5); FloatWindow.Pointer = () => at; var says = Quiet.Says; Quiet.Says = () => 5;
        try { var c = Make(name, set, files); Check(Until(() => c.Home.HasChip && c.Seats.Count == 2 && c.Seats[1].Home.HasChip, 5000), "a pocket on each screen"); Pump(300); play(c, c.Seats[1], m, p => at = p); } finally { FloatWindow.Pointer = was; Quiet.Says = says; Look.Still = false; }
    }

    static bool Outside(Seat s) => Secret<bool>(s.Face, "carried"); static bool Opened(Seat s) => Secret<bool>(s.Face, "open"); static Item Holds(Seat s) => Secret<Item>(s.Face, "item"); static string Words(Seat s) => Secret<string>(s.Face, "text");
    static bool OnIt(Native.RECT r, Native.MONITORINFO m) => m.Monitor.Contains(r.Centre);
    /// <summary>Counts the movements that a pocket plays from now on.</summary>
    static Func<int> Moves(Seat s) { var n = 0; var f = typeof(ChipView).GetField("play", BindingFlags.Instance | BindingFlags.NonPublic); var real = (Action<Pixels[], int>)f.GetValue(s.Face); f.SetValue(s.Face, new Action<Pixels[], int>((all, rest) => { n++; real(all, rest); })); return () => n; }

    static void TestSeatsPlace()
    {
        if (Other is not { } m) return; using var second = SecondBar(m); var e = m.Monitor; Edges read = new(e.Left + 900, e.Right - 78); var chip = new TaskbarChip(look: _ => read, only: second.Handle);
        try
        {
            chip.SetImage(new Pixels { W = 56, H = 48, Data = new int[56 * 48] }, 56); Check(Until(() => chip.ScreenRect.Right == e.Right - 78 - 14, 3000), $"beside the clock that is only drawn, with a little air: {chip.ScreenRect} on {e}"); Check(chip.ScreenRect.Bottom == e.Bottom, "in that taskbar");
            void Now(Edges x) { read = x; typeof(TaskbarChip).GetField("measureAt", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(chip, 0L); chip.Recheck(); }
            Now(new(null)); Pump(900); Check(chip.ScreenRect.Right == e.Right - 92, "what could not be read this time is as it was: " + chip.ScreenRect); Now(new(e.Left + 900, e.Right - 140)); Check(Until(() => chip.ScreenRect.Right == e.Right - 154, 3000), "gives way to a clock that takes more room: " + chip.ScreenRect);
            // Hidden, the taskbar leaves only its edge on the screen.
            Native.SetWindowPos(second.Handle, IntPtr.Zero, e.Left, e.Bottom - 2, e.Width, 48, 4); Pump(100); Check(chip.ScreenRect.Top == e.Bottom - 2 && chip.ScreenRect.Bottom == e.Bottom && OnIt(new(chip.ScreenRect.Left, e.Bottom - 2, chip.ScreenRect.Right, e.Bottom - 1), m), "where it would come out: " + chip.ScreenRect);
        }
        finally { chip.Dispose(); }
        foreach (var (what, x, want) in new[] { ("no clock in it", new Edges(e.Left + 900), e.Right - 8 - 14), ("not read yet", default, e.Right - 110 - 14) })
        {
            Native.SetWindowPos(second.Handle, IntPtr.Zero, e.Left, e.Bottom - 48, e.Width, 48, 4); var one = new TaskbarChip(look: _ => x, only: second.Handle); one.SetImage(new Pixels { W = 56, H = 48, Data = new int[56 * 48] }, 56); Check(Until(() => one.ScreenRect.Right == want, 3000), $"{what}: {one.ScreenRect}, wanted {want}"); one.Dispose(); Pump(60);
        }
    }

    static void TestSeatsComeAndGo()
    {
        if (Other is not { } m) return; var c = Make("seats", files: 3); Check(Until(() => c.Home.HasChip, 4000), "the pocket is in the taskbar"); Check(c.Seats.Count == 1, "one taskbar, one pocket"); var live = Secret_<System.Collections.IDictionary>(typeof(RawWindow), "Live"); var before = live.Count; Pump(300);
        for (var n = 0; n < 2; n++)
        {
            // Nobody says that the screens changed: the window alone tells.
            var second = SecondBar(m); var clock = System.Diagnostics.Stopwatch.StartNew(); Check(Until(() => c.Seats.Count == 2 && c.Seats[1].Home.HasChip, 4000), "another taskbar comes, and has its pocket"); if (n == 0) Console.WriteLine($"  its pocket is there after {clock.ElapsedMilliseconds} ms"); if (c.Seats.Count < 2) { second.Dispose(); return; }
            var s = c.Seats[1]; Check(OnIt(s.Home.Chip, m) && s.Home.Beside(new Home(default, m, 1)), "on its screen: " + s.Home.Chip); Check(Holds(s) == c.Store.Latest && s.Chip.Load?.Paths.Single() == c.Store.Latest.Path, "with the same file in it"); Check(OnIt(c.Home.Chip, Native.MonitorAt(new(0, 0))), "the first stays where it is");
            var chip = s.Chip; var watch = Secret<Thread>(chip, "watch"); var paint = Secret<Thread>(Secret<MessageThread>(chip, "paint"), "thread"); second.Dispose(); clock.Restart(); Check(Until(() => c.Seats.Count == 1, 4000), "it goes, and so does its pocket"); if (n == 0) Console.WriteLine($"  gone after {clock.ElapsedMilliseconds} ms");
            Check(Until(() => !watch.IsAlive && !paint.IsAlive, 2500), "no thread is left, nor what it listened to"); Check(Until(() => live.Count == before, 1000), $"nor any window: {live.Count}, {before} before"); Check(s.Chip == null && c.Home.HasChip, "the main one is not touched");
        }
        using (var second = SecondBar(m))
        {
            Check(Until(() => c.Seats.Count == 2 && c.Seats[1].Home.HasChip, 4000), "once more"); c.Settings.ShowChip = false; c.Apply(); Check(c.Seats.Count == 1 && !c.Home.HasChip, "the user wants none: both go"); c.Settings.ShowChip = true; c.Apply(); Check(Until(() => c.Home.HasChip && c.Seats.Count == 2 && c.Seats[1].Home.HasChip, 4000), "and both come back");
            c.Pause(TimeSpan.FromHours(1)); Check(c.Seats.All(s => Secret<bool>(s.Face, "paused")), "both say when it is paused"); c.Pause(TimeSpan.Zero); Check(!c.Seats.Any(s => Secret<bool>(s.Face, "paused")), "and when it is not");
        }
        Check(Until(() => c.Seats.Count == 1, 4000), "alone again");
        // Windows keeps what takes the drops until it is told to let go.
        var left = Gone(c, m); Check(Until(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return left.All(r => !r.IsAlive); }, 5000), "a pocket that is gone is not kept in memory: " + left.Count(r => r.IsAlive));
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference[] Gone(Core c, Native.MONITORINFO m) { using (SecondBar(m)) { Until(() => c.Seats.Count == 2 && c.Seats[1].Home.HasChip, 4000); var r = new[] { new WeakReference(c.Seats[1]), new WeakReference(c.Seats[1].Chip) }; Pump(200); return r; } }
    static void TestChipThreadHeldUp()
    {
        // On a busy computer one picture of a movement can take longer than the next one waits for it.
        var c = Make("heldup", files: 1); Check(Until(() => c.Home.HasChip, 4000), "the pocket is in the taskbar"); Pump(300); var chip = c.Main.Chip; var paint = Secret<MessageThread>(chip, "paint"); var one = new Pixels { W = 56, H = 48, Data = new int[56 * 48] };
        for (var n = 0; n < 2; n++) { chip.Play(Enumerable.Repeat(one, 12).ToArray(), 56); paint.Post(() => Thread.Sleep(500)); Pump(700); } Check(!File.Exists(Log.Target), "it goes on without a word");
    }
    static T Secret_<T>(Type t, string name) => (T)t.GetField(name, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

    static void TestSeatsHover() => AtBothPockets("seats2", s => s.FloatSeconds = 2, 4, (c, s, m, to) =>
    {
        var main = c.Main; Func<int> here = Moves(s), there = Moves(main); void Over(Seat x, uint what) => Call(c, "OnChipMouse", x, what);
        foreach (var x in new[] { s, main })
        {
            var other = x == s ? main : s; var still = x == s ? there : here; var moves = x == s ? here : there; int a = still(), b = moves(); to(x.Home.Chip.Centre); Over(x, Native.WM_MOUSEMOVE); Check(Until(() => c.Floats.Count == 1, 2500), "resting on it pulls the latest out"); var w = c.Floats[0]; Check(w.Card.Centre.X == x.Home.Pocket || Math.Abs(w.Card.Centre.X - x.Home.Pocket) < 200 && w.Home.Seat == x, $"above that pocket: {w.Card}, {x.Home.Chip}"); Check(w.Home.Beside(x.Home) && !w.Far, "on its screen");
            Check(Until(() => Outside(x), 1500) && !Outside(other), "it is out of that pocket, not of the other"); Check(x.Chip.Busy && !other.Chip.Busy, "and only that one waits under it"); to(new(300, 300)); Over(x, Native.WM_MOUSELEAVE); Check(Until(() => c.Floats.Count == 0, 2500) && !Outside(x), "it goes home"); Check(still() == a && moves() > b, $"the other pocket never moved: {still() - a} and {moves() - b}"); Pump(300);
        }
        // From one to the other, faster than the first can say that the pointer left.
        to(main.Home.Chip.Centre); Over(main, Native.WM_MOUSEMOVE); Until(() => c.Floats.Count == 1, 2500); var first = c.Floats[0]; to(s.Home.Chip.Centre); Over(s, Native.WM_MOUSEMOVE); Over(main, Native.WM_MOUSELEAVE); Check(Until(() => c.Floats.Any(f => f != first && f.Home.Seat == s), 2500), "it comes out of the second"); Check(Until(() => c.Floats.Count == 1 && c.Floats[0] != first, 2500), "and goes back into the first"); Check(!Outside(main) && Outside(s), "each pocket knows"); to(new(300, 300)); Over(s, Native.WM_MOUSELEAVE); Check(Until(() => c.Floats.Count == 0, 2500) && !Outside(s), "then home");

        // What arrives floats where the hand is, and falls into the pocket of that screen.
        foreach (var x in new[] { s, main })
        {
            var still = x == s ? there : here; var moves = x == s ? here : there; Pump(500); int a = still(), b = moves(); to(new(x.Home.Screen.Monitor.Left + 300, x.Home.Screen.Monitor.Top + 300)); File.WriteAllText(Path.Combine(Of(c, "inbox"), (x == s ? "one" : "two") + ".txt"), "x"); Check(Until(() => c.Floats.Count == 1, 4000), "a new file floats"); var w = c.Floats[0]; Check(w.Home.Seat == x && w.Home.Beside(x.Home), "above the pocket of the screen of the hand: " + w.Card);
            Check(Holds(s) == Holds(main) && Holds(s) != c.Store.Latest, "both pockets wait for it"); Check(Until(() => c.Floats.Count == 0, 6000), "it flies home"); Check(Holds(s) == c.Store.Latest && Holds(main) == c.Store.Latest, "both have it"); Check(moves() > b && still() == a, $"it falls into one only: {moves() - b}, {still() - a}");
        }
        // The middle button, and the words that answer it.
        clip.Data.Clear(); Over(s, Native.WM_MBUTTONUP); Check(Until(() => TextIn(clip) == PathText.Quote(c.Store.Latest.Path), 1500), "a middle click copies the path from there too"); Check(Until(() => Words(s) == "Path copied", 1000) && Words(main) == "", "and is answered there");
    });

    static void TestSeatsPanel() => AtBothPockets("seats3", s => s.Hover = HoverOpen.Never, 9, (c, s, m, to) =>
    {
        var p = c.Panel; var main = c.Main; void Click_(Seat x) { to(x.Home.Chip.Centre); Call(c, "OnChipPressed", x, Environment.TickCount); Call(c, "OnChipMouse", x, Native.WM_LBUTTONUP); Hold(p); } void Lost() => typeof(Window).GetMethod("OnDeactivated", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(p, new object[] { EventArgs.Empty }); bool Settled() => p.IsOpen && !Cloaked(p) && !Picture(p); Native.RECT Now() { Native.GetWindowRect(p.Handle, out var r); return r; }
        // It waits where the pointer is, and follows it.
        to(main.Home.Chip.Centre); Call(c, "OnChipMouse", main, Native.WM_MOUSEMOVE); Check(Until(() => p.IsVisible, 1500) && Cloaked(p) && !OnIt(Now(), m), "it waits unseen at the first"); to(s.Home.Chip.Centre); Call(c, "OnChipMouse", s, Native.WM_MOUSEMOVE); Check(Until(() => p.IsVisible && OnIt(Now(), m), 1500) && Cloaked(p) && !p.IsOpen, "then at the second");
        Click_(s); Check(p.IsOpen && Picture(p), "a click shows it at once"); Check(Until(Settled, 1500) && OnIt(p.Card, m) && p.Card.Bottom <= s.Home.Chip.Top, "above that pocket: " + p.Card); Check(Opened(s) && !Opened(main) && s.Chip.Busy && !main.Chip.Busy, "that pocket is empty, not the other");

        // Open at one, called to the other. What can be seen of it is noted all the way.
        foreach (var x in new[] { main, s, main })
        {
            var way = new List<(bool Second, double Seen)>(); var watch = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(4) }; void Note(object a, EventArgs b) { if (p.IsVisible) way.Add((OnIt(Now(), m), Picture(p) ? Where(p).Seen : Cloaked(p) ? 0 : 1)); } watch.Tick += Note; watch.Start(); if (x != s) Call(c, "OnChipPressed", x, Environment.TickCount); if (x != s) Lost(); Click_(x);
            Check(Until(() => Settled() && OnIt(p.Card, m) == (x == s), 2500), "it comes to the other pocket: " + p.Card); watch.Stop(); var cut = way.FindIndex(v => v.Second == (x == s)); Check(cut >= 0 && way.Skip(cut).All(v => v.Second == (x == s)), "and does not go back"); Check(cut >= 0 && way[cut].Seen < 0.7 && (cut == 0 || way[cut - 1].Seen < 0.5), "faded out here before it is seen there: " + string.Join(" ", way.Skip(Math.Max(0, cut - 4)).Take(8).Select(v => (v.Second ? "2:" : "1:") + v.Seen.ToString("0.00"))));
            Check(Opened(x) && !Opened(x == s ? main : s), "and out of that pocket"); Hold(p);
        }
        Click_(s); Until(Settled, 2000); Lost(); Click_(s); Check(!p.IsOpen, "a second click on the same pocket closes it"); Pump(500); Check(!p.IsOpen && !Picture(p) && !Opened(s), "and it stays closed");
        // Called elsewhere, then sent away before it is there.
        Click_(main); Until(Settled, 2000); Click_(s); p.Dismiss(); Pump(500); Check(!p.IsOpen && !Picture(p), "closed on its way, it does not come back");
        Look.Still = true; Click_(main); Pump(60); Check(p.IsOpen && !OnIt(p.Card, m), "without animations"); Click_(s); Check(Until(() => p.IsOpen && OnIt(p.Card, m), 1000), "the same"); p.Dismiss(); Pump(100); Look.Still = false;

        // All files on hover: the panel comes along without a click.
        c.Settings.Hover = HoverOpen.Always; Call(c, "OnChipMouse", s, Native.WM_MOUSELEAVE); to(main.Home.Chip.Centre); Call(c, "OnChipMouse", main, Native.WM_MOUSEMOVE); Check(Until(() => p.IsOpen, 2000), "resting opens it"); Hold(p); Until(Settled, 1500); if (p.HasFocus) Console.WriteLine("  (it has the focus here: the rest is skipped)"); else { to(s.Home.Chip.Centre); Call(c, "OnChipMouse", s, Native.WM_MOUSEMOVE); Check(Until(() => p.IsOpen && OnIt(p.Card, m), 2500), "and on the other brings it over"); } p.Dismiss(); Pump(400);
    });

    static void TestSeatsWindows() => AtBothPockets("seats4", null, 5, (c, s, m, to) =>
    {
        SettingsWindow Options() => Application.Current.Windows.OfType<SettingsWindow>().SingleOrDefault(x => x.IsVisible && !Secret<bool>(x, "leaving")); Native.RECT Its(Popup w) { Native.GetWindowRect(w.Handle, out var r); return r; } void Open_(Seat x) { Call(c, "OpenAt", x.Home, false); Hold(c.Panel); Until(() => !Cloaked(c.Panel), 1500); }
        foreach (var x in new[] { s, c.Main, s })
        {
            Open_(x); Check(OnIt(c.Panel.Card, m) == (x == s), "the panel is open at one of them"); Click(In<Button>(c.Panel, "Tune")); Pump(60); Check(Options() is { } w && OnIt(Its(w), m) == (x == s), "its settings open on the same screen"); Pump(300);
        }
        // They are still leaving one screen when they are asked for on the other.
        c.ShowSettings(c.Main.Home); Pump(60); Check(Options() is { } o && !OnIt(Its(o), m), "asked for on the other screen, they open there"); Until(() => Application.Current.Windows.OfType<SettingsWindow>().Count() == 1, 1500); Check(Application.Current.Windows.OfType<SettingsWindow>().Count() == 1, "and only there: " + string.Join(", ", Application.Current.Windows.OfType<SettingsWindow>().Select(x => $"{Its(x)} seen {Secret<bool>(x, "seen")} leaving {Secret<bool>(x, "leaving")} gone {Secret<bool>(x, "gone")} visible {x.IsVisible} current {x == Secret<SettingsWindow>(c, "options")}"))); foreach (var w in Application.Current.Windows.OfType<SettingsWindow>().ToList()) w.Close(); Pump(300);
        Call(c, "ShowMenu", s); var menu = Secret<ContextMenu>(c, "menu"); var item = menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Settings"); menu.IsOpen = false; item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item)); Pump(60); Check(Options() is { } q && OnIt(Its(q), m), "from the menu of a pocket too"); foreach (var w in Application.Current.Windows.OfType<SettingsWindow>().ToList()) w.Close(); Pump(300);

        // Words.
        Open_(s); c.Panel.Dismiss(); to(new(5, 5)); c.Tell("near the panel", 1); Check(Words(s) == "near the panel" && Words(c.Main) == "", "it speaks where the panel just was"); typeof(PanelWindow).GetProperty("ClosedAt").SetValue(c.Panel, DateTime.UtcNow.AddMinutes(-1)); c.Tell("near the hand", 1); Check(Words(c.Main) == "near the hand", "later, where the hand is"); Pump(1500); to(new(m.Monitor.Left + 200, m.Monitor.Top + 200)); c.Tell("over there", 1); Check(Words(s) == "over there" && Words(c.Main) != "over there", "wherever that is");

        // The shortcut follows the window in front.
        var front = Core.Front; void Keys(IntPtr h, Seat x, string what) { Core.Front = () => h; c.OpenPanel(true, true); Hold(c.Panel); Check(Until(() => c.Panel.IsOpen && !Cloaked(c.Panel), 2500) && c.Panel.At.Seat == x && OnIt(c.Panel.Card, m) == (x == s), what + ": " + c.Panel.Card); c.Panel.Dismiss(); Pump(300); }
        try
        {
            to(new(5, 5)); using (var far = new Stand("Front", new(m.Monitor.Left + 100, m.Monitor.Top + 100, m.Monitor.Left + 700, m.Monitor.Top + 500))) Keys(far.Handle, s, "the shortcut opens above the pocket of the screen one looks at"); using (var desk = new Stand("Progman", new(0, 0, m.Monitor.Right, m.Monitor.Bottom))) { Keys(desk.Handle, c.Main, "with only the desktop in front, the hand tells"); to(new(m.Monitor.Left + 200, m.Monitor.Top + 200)); Keys(desk.Handle, s, "on either screen"); }
            using (var here = new Stand("Front", new(100, 100, 700, 500))) Keys(here.Handle, c.Main, "the window in front counts more than the hand");
        }
        finally { Core.Front = front; }

        // A drag from one pocket and a drop on it, as its own window tells of them.
        void Tell(Seat x, string what, params object[] with) { ((Delegate)typeof(TaskbarChip).GetField(what, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(x.Chip)).DynamicInvoke(with); Pump(60); }
        foreach (var x in new[] { s, c.Main })
        {
            Pump(600); var other = x == s ? c.Main : s; to(x.Home.Chip.Centre); var paths = new[] { c.Store.Latest.Path }; Check(x.Chip.Load?.Paths.Single() == paths[0] && x.Chip.Load.Image != null, "it has the latest at hand"); var count = Moves(other); var still = count(); Tell(x, "DragStarted", new object[] { paths }); Check(Outside(x) && !Outside(other), "dragged out of one, it is still in the other"); Tell(x, "DragEnded", paths, true); Check(!Outside(x), "then it is back"); Check(count() == still, "the other did not move");
            Tell(x, "DragOver", true); Check(count() == still, "nor when something is held over the one"); Tell(x, "DragOver", false); var f0 = Path.Combine(Of(c, "shots"), "dropped " + (x == s ? 1 : 2) + ".txt"); Directory.CreateDirectory(Of(c, "shots")); File.WriteAllText(f0, "x"); Tell(x, "FilesDropped", new object[] { new[] { f0 } }); Check(Holds(x)?.Path == f0 && Holds(other)?.Path == f0, "what is dropped on one is in both"); Check(count() == still, "and falls into that one only");
        }

        // The second screen is unplugged while a card stands there.
        to(new(m.Monitor.Left + 200, m.Monitor.Top + 200)); File.WriteAllText(Path.Combine(Of(c, "inbox"), "new.txt"), "x"); Check(Until(() => c.Floats.Count == 1, 4000), "a new file floats"); var f = c.Floats[0]; var pin = In<ToggleButton>(f, "Pin"); pin.IsChecked = true; Click(pin); Check(f.Home.Seat == s, "on the second screen"); Native.PostMessageW(s.Bar, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); Check(Until(() => c.Seats.Count == 1, 4000), "its taskbar goes"); Check(Until(() => f.Far && f.Home.Seat == null, 4000), "the kept card has no pocket any more, and knows it"); f.Leave(true); Check(Until(() => c.Floats.Count == 0, 2000) && Holds(c.Main) == c.Store.Latest, "it still leaves");
    });

    static void TestSeatsSetupAndMark() => AtBothPockets("seats8", null, 4, (c, s, m, to) =>
    {
        // The setup page stands where it was asked for, moves when it is asked for elsewhere, and falls into the pocket of its screen.
        Native.RECT Its() { Native.GetWindowRect(Setup().Handle, out var r); return r; } var main = c.Main; Func<int> here = Moves(s), there = Moves(main); c.ShowSettings(s.Home); Pump(300); var o = Application.Current.Windows.OfType<SettingsWindow>().Single(); o.Turn(true); Pump(60); Click(Called<Button>(o, "Set up again")); Check(Until(() => Setup() is { } w && !Cloaked(w), 2500) && Its().ToString() == m.Work.ToString(), "asked for in the settings of the second screen, the page is there: " + Its()); Pump(400);
        c.ShowSetup(main.Home); Check(Its().ToString() == main.Home.Screen.Work.ToString(), "asked for on the first, it moves: " + Its()); c.ShowSetup(s.Home); Check(OnIt(Its(), m), "and back"); foreach (var x in Application.Current.Windows.OfType<SettingsWindow>().ToList()) x.Close(); Pump(500); int a = there(), b = here(); Flip(Setup(), "Step 3 of 3"); Pump(60); Flip(Setup(), "Done"); Check(Finished(c), "done"); Check(here() > b && there() == a, $"it falls into the pocket of its screen: {here() - b}, {there() - a}"); Pump(2600);
        // What was marked on one screen falls into the pocket of that one, wherever the hand is by then.
        var i = c.Store.Items.First(x => x.IsImage); to(m.Monitor.Centre); c.Spot(i, m.Monitor.Centre); var mark = Marker(c); Pump(300); Sweep(mark, 0.2, 0.2, 0.6, 0.5); Until(() => Said(mark) == "Copied", 4000); Pump(700); to(new(300, 300)); a = there(); b = here(); mark.Leave(); Check(Until(() => c.Marker == null, 2000), "it closes"); Pump(700); Check(here() > b && there() == a, $"it falls where it flew to: {here() - b}, {there() - a}");
    });

    /// <summary>The clumsy moments: a button held too long, a taskbar that goes under the pointer, or has no room any more.</summary>
    static void TestSeatsHurry()
    {
        AtBothPockets("seats6", s => s.Hover = HoverOpen.Never, 5, (c, s, m, to) =>
        {
            var p = c.Panel; void Lost() => typeof(Window).GetMethod("OnDeactivated", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(p, new object[] { EventArgs.Empty });
            // The focus is lost a little after the press is heard, and the panel is gone and waits at the other pocket before the button comes up.
            to(c.Main.Home.Chip.Centre); Call(c, "OpenAt", c.Main.Home, true); Hold(p); Pump(500); to(s.Home.Chip.Centre); Call(c, "OnChipMouse", s, Native.WM_MOUSEMOVE); Call(c, "OnChipPressed", s, Environment.TickCount); Lost(); Pump(500); Call(c, "OnChipMouse", s, Native.WM_LBUTTONUP); Hold(p); Pump(400); Check(p.IsOpen && OnIt(p.Card, m), "a slow click on the other pocket opens it there"); p.Dismiss(); Pump(400);
            // More and more buttons: the pocket gives up its place while the panel stands above it.
            Call(c, "OpenAt", s.Home, false); Hold(p); Pump(400); Native.SetWindowPos(s.Bar, IntPtr.Zero, m.Monitor.Left, m.Monitor.Bottom - 48, 260, 48, 4); Check(Until(() => !s.Home.HasChip, 4000), "no room left"); Click(In<Button>(p, "Tune")); Pump(300); var o = Application.Current.Windows.OfType<SettingsWindow>().Single(); Native.GetWindowRect(o.Handle, out var r); Check(OnIt(r, m), "the settings open on that screen all the same: " + r); o.Close(); Pump(300);
        });
        AtBothPockets("seats7", null, 5, (c, s, m, to) =>
        {
            to(s.Home.Chip.Centre); Call(c, "OnChipMouse", s, Native.WM_MOUSEMOVE); Check(Until(() => c.Floats.Count == 1, 2500) && c.Panel.IsVisible, "its card is out, and the panel waits"); Native.PostMessageW(s.Bar, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); Check(Until(() => c.Seats.Count == 1, 3000), "its taskbar goes under the pointer"); Check(Until(() => c.Floats.Count == 0, 4000), "so does the card"); Check(Until(() => !c.Panel.IsVisible, 3000), "and what waited"); Check(!Outside(c.Main) && Holds(c.Main) == c.Store.Latest, "the main pocket is as it was");
        });
        if (Other is not { } e) return; IntPtr dead; using (var b = SecondBar(e)) dead = b.Handle; var chip = new TaskbarChip(only: dead); Thread.Sleep(300); var told = 0; chip.BarsChanged += () => told++; Check(Until(() => Volatile.Read(ref told) > 0, 4000), "a taskbar gone before anybody listened is told all the same"); chip.Dispose();
    }

    static void TestSeatsQuiet() => AtBothPockets("seats5", s => { s.FloatSeconds = 2; }, 2, (c, s, m, to) =>
    {
        var ours = Quiet.Ours; var alone = new HashSet<IntPtr>(); Quiet.Ours = h => !alone.Contains(h); var main = Native.MonitorAt(new(0, 0)); Native.POINT there = new(m.Monitor.Left + 300, m.Monitor.Top + 300), here = new(300, 300); int number = 0; void Arrive() => File.WriteAllText(Path.Combine(Of(c, "inbox"), $"n{number++}.txt"), "x"); string Said() => (Quiet.On(main) ? "1" : "-") + (Quiet.On(m) ? "2" : "-"); const uint Zoomed = 0x01000000, Caption = 0x00C00000;
        Stand Window(Native.RECT r, uint style = 0, uint ex = 0) { var w = new Stand("Film", r, style, ex); alone.Add(w.Handle); Native.SetWindowPos(w.Handle, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOACTIVATE); return w; }
        try
        {
            Tests.Same(Said(), "--", "nothing is in the way"); foreach (var (says, want) in new[] { (1, "12"), (4, "12"), (2, "12"), (3, "12"), (5, "--"), (7, "--") }) { Quiet.Says = () => says; Tests.Same(Said(), want, "Windows says " + says + ", and no window fills a screen"); } Quiet.Says = () => 5;
            using (var film = Window(m.Monitor))
            {
                Tests.Same(Said(), "-2", "a film fills the second"); Quiet.Says = () => 2; Tests.Same(Said(), "-2", "Windows says so too, without telling where"); Quiet.Says = () => 1; Tests.Same(Said(), "12", "locked: everywhere"); Quiet.Says = () => 2;
                to(there); Arrive(); Check(Until(() => Holds(s) == c.Store.Latest && c.Store.Items.Count == 3, 4000), "what comes goes into the pocket"); Pump(300); Check(c.Floats.Count == 0, "without a card over the film"); Pump(2300); Check(Words(s) == "" && Words(c.Main) == "", "nor a word"); to(here); Arrive(); Check(Until(() => c.Floats.Count == 1, 4000) && !OnIt(c.Floats[0].Card, m), "on the other screen the card comes"); Check(Until(() => Words(c.Main) == "1 new file", 3000), "and the one before is told there, where the hand is now"); Until(() => c.Floats.Count == 0, 6000); Pump(1200); to(there);
                using (var note = Window(new(m.Monitor.Left + 100, m.Monitor.Top + 100, m.Monitor.Left + 500, m.Monitor.Top + 400), 0, Native.WS_EX_TOOLWINDOW)) Tests.Same(Said(), "-2", "a palette above the film changes nothing"); foreach (var r in new[] { new Native.RECT(m.Monitor.Left + 50, m.Monitor.Top + 50, m.Monitor.Left + 50, m.Monitor.Top + 50), new(m.Monitor.Right + 9000, m.Monitor.Top, m.Monitor.Right + 9400, m.Monitor.Top + 300) }) using (Window(r)) { Quiet.Says = () => 5; Tests.Same(Said(), "-2", "nor does a window without any size, or beside the screens: " + r); Quiet.Says = () => 2; } Quiet.Says = () => 5; using (var work = Window(new(m.Monitor.Left + 100, m.Monitor.Top + 100, m.Monitor.Left + 900, m.Monitor.Top + 700))) Tests.Same(Said(), "--", "a window one works in does");
            }
            Quiet.Says = () => 5; Tests.Same(Said(), "--", "the film is over"); using (Window(m.Monitor, Zoomed | Caption)) Tests.Same(Said(), "--", "a maximised window beside a taskbar that hides is no film"); using (Window(m.Monitor, 0, Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED)) Tests.Same(Said(), "--", "nor is a veil that lets clicks through"); using (Window(new(m.Monitor.Left, m.Monitor.Top, m.Monitor.Right, m.Monitor.Bottom - 48))) Tests.Same(Said(), "--", "nor what leaves the taskbar"); using (Window(main.Monitor)) Tests.Same(Said(), "1-", "and one on the first is on the first");
            // Told once, when it is over.
            using (var film = Window(m.Monitor)) { to(there); c.Main.Face.Say("a", 0.1); Until(() => Words(c.Main) == "", 3000); var had = c.Store.Items.Count; Arrive(); Check(Until(() => c.Store.Items.Count == had + 1, 4000), "one more"); Pump(200); } Check(Until(() => Words(s) == "1 new file", 4500), "what came meanwhile is told there: " + Words(s)); Check(Words(c.Main) == "", "and only there");
        }
        finally { Quiet.Ours = ours; }
    });
}
