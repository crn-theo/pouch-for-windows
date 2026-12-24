using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>
/// Gestures on the real windows, inside this process, on an invisible desktop and with a clipboard made of a list.
/// Nothing of the user's is touched: PouchTests.exe hands [part of a name]
/// </summary>
static partial class Hands
{
    static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (_, _) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static bool Until(Func<bool> ok, int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { if (ok()) return true; Pump(15); } return ok(); }
    /// <summary>What is about a pocket is about the main one, unless another is given.</summary>
    static object Call(object o, string name, params object[] with) { var m = o.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); return m.Invoke(o, m.GetParameters() is var p && p.Length == with.Length + 1 && p[0].ParameterType == typeof(Seat) ? with.Prepend(((Core)o).Main).ToArray() : with); }
    static void Check(bool ok, string what) => Tests.Check(ok, what);

    static RawWindow bar, tray; static readonly List<Core> cores = new();
    static More.FakeClip clip; static string TextIn(More.FakeClip c) => c.Data.TryGetValue(Formats.Text, out var b) ? Encoding.Unicode.GetString(b).TrimEnd('\0') : null;

    static BitmapSource Pic(int seed, int w = 320, int h = 200) { var p = new byte[w * h * 4]; new Random(seed).NextBytes(p); for (var i = 3; i < p.Length; i += 4) p[i] = 255; var s = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, p, w * 4); s.Freeze(); return s; }
    static Snap Shot(BitmapSource s) => new() { Image = s, Png = Dib.ToPng(s), Sequence = clip.Sequence, IsScreenshot = true, Format = Formats.Png };

    /// <summary>A whole Pouch with its own folders: "shots" for ours, "windows" for the one of the system, "inbox" for downloads.</summary>
    static Core Make(string name, Action<Settings> set = null, int files = 0)
    {
        var root = Tests.Dir(name); string D(string n) { var d = Path.Combine(root, n); Directory.CreateDirectory(d); return d; }
        clip = new More.FakeClip(); var mine = clip; Core.MakeHub = () => new ClipboardHub(mine); string win = D("windows"), inbox = D("inbox"); Core.Known = id => id == Native.Screenshots ? win : inbox; Core.Login = new NoLogin();
        var file = Path.Combine(D("data"), "settings.ini"); var s = new Settings { FirstRun = false, ScreenshotFolder = Path.Combine(root, "shots"), Hotkey = "", TerminalPaste = true, FloatSeconds = 2 }; set?.Invoke(s); s.Save(file);
        for (var i = 0; i < files; i++) { var f = Path.Combine(inbox, i % 3 == 0 ? $"picture {i}.png" : $"file-{i}.pdf"); if (i % 3 == 0) File.WriteAllBytes(f, Dib.ToPng(Pic(i))); else File.WriteAllText(f, "x" + i); File.SetCreationTimeUtc(f, DateTime.UtcNow.AddMinutes(-5 - i * 10)); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5 - i * 10)); }
        var core = new Core(Path.Combine(root, "data"), "Pouch test " + name); core.Start(); cores.Add(core); Check(Until(() => core.Store.Items.Count == files, 3000), $"{name}: starts with {files} files, got {core.Store.Items.Count}"); Pump(120); return core;
    }
    static string Of(Core c, string sub) => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Log.Target)), sub);

    // ---- a pointer and a keyboard made of events

    static void Press(UIElement e, bool down) => e.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = down ? Mouse.PreviewMouseDownEvent : Mouse.PreviewMouseUpEvent, Source = e });
    static void Click(UIElement e) { Press(e, true); Press(e, false); }
    static void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));
    static void Key_(PanelWindow p, Key k) => p.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(p), Environment.TickCount, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    static T In<T>(Window w, string name) => (T)((FrameworkElement)w.Content).FindName(name);
    static PanelWindow Open(Core c) { c.OpenPanel(false); Hold(c.Panel); Pump(300); Until(() => !Cloaked(c.Panel), 1500); Check(c.Panel.IsOpen, "the panel is open"); return c.Panel; }
    /// <summary>There is no pointer here, so the panel would close by itself after a moment.</summary>
    static void Hold(PanelWindow p) => ((DispatcherTimer)typeof(PanelWindow).GetField("leave", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p)).Stop();

    public static int Run(string only)
    {
        var ready = new ManualResetEventSlim(); new Thread(() =>
        {
            bar = new RawWindow("Shell_TrayWnd", IntPtr.Zero, Native.WS_POPUP | Native.WS_VISIBLE, 0, (_, _, _) => null); Native.SetWindowPos(bar.Handle, IntPtr.Zero, 0, 700, 1000, 48, 4); tray = new RawWindow("TrayNotifyWnd", bar.Handle, Native.WS_CHILD | Native.WS_VISIBLE, 0, (_, _, _) => null); Native.SetWindowPos(tray.Handle, IntPtr.Zero, 850, 0, 150, 48, 4); ready.Set();
            while (Native.GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) Native.DispatchMessageW(ref m);
        }) { IsBackground = true }.Start(); ready.Wait();
        // The same whatever this computer says of its own notifications.
        Notice.Read = (_, _) => 0; Notice.Open = () => { };
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; var app = Program.MakeApp(false); app.DispatcherUnhandledException += (_, e) => { Check(false, "error in the interface: " + string.Join(" ", e.Exception.ToString().Split('\n').Take(4).Select(l => l.Trim()))); e.Handled = true; }; var clock = Stopwatch.StartNew();
        foreach (var m in typeof(Hands).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Where(m => m.Name.StartsWith("Test") && only.Split('|').Any(o => m.Name.IndexOf(o, StringComparison.OrdinalIgnoreCase) >= 0)))
        {
            var from = clock.Elapsed; try { m.Invoke(null, null); } catch (TargetInvocationException e) { Check(false, m.Name + " threw " + string.Join(" ", e.InnerException.ToString().Split('\n').Take(5).Select(l => l.Trim()))); }
            foreach (var c in cores) { var log = Log.Target; c.Dispose(); if (File.Exists(log)) Check(false, m.Name + ", in the log: " + File.ReadAllText(log)); } cores.Clear(); Log.Target = null; Pump(30); Console.WriteLine($"{m.Name,-34} {(clock.Elapsed - from).TotalSeconds,5:0.0} s");
        }
        try { Directory.Delete(Tests.Root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Tests.Sum("hands");
    }

    static void TestClickCopiesThenCloses()
    {
        var c = Make("click", files: 7); var p = Open(c); var i = p.Wall.Items[1]; Check(!i.Used, "untouched"); Click(p.Wall.TileOf(i)); Check(i.Used, "a click on a picture or a cover asks for a copy"); Check(Until(() => clip.Has(Formats.Files), 1500), "the file is on the clipboard"); Check(!clip.Has(Formats.Text), "without any text");
        Check(string.Join("|", ClipRules.Paths(clip.Data[Formats.Files])) == i.Path, "the right one"); Check(Until(() => !p.IsOpen, 1500), "the panel confirms and leaves by itself"); p = Open(c); var first = p.Wall.Items[0]; Click(p.Wall.TileOf(first)); Check(Until(() => clip.Has(Formats.Png), 1500), "a picture also goes as pixels");
    }

    static void TestPulledOutOfThePocket()
    {
        var c = Make("pull", files: 4); Check(Until(() => c.Home.HasChip, 4000), "the pocket is in the taskbar"); Pump(300); void Over(uint m) => Call(c, "OnChipMouse", m); var was = FloatWindow.Pointer; var at = c.Home.Chip.Centre; FloatWindow.Pointer = () => at;
        try
        {
            Over(Native.WM_MOUSEMOVE); Check(Until(() => c.Floats.Count == 1, 1500), "resting on the pocket pulls something out"); var w = c.Floats[0]; Check(w.Items.Single() == c.Store.Latest, "the latest"); Pump(2600); Check(c.Floats.Count == 1, "it stays as long as the pointer does"); Over(Native.WM_MOUSEMOVE); Check(c.Floats.Count == 1, "and there is only one");
            at = new((w.Card.Left + w.Card.Right) / 2, (w.Card.Bottom + c.Home.Chip.Top) / 2); Over(Native.WM_MOUSELEAVE); Pump(700); Check(c.Floats.Count == 1, "the way from the pocket to the card is safe"); at = w.Card.Centre; Pump(700); Check(c.Floats.Count == 1, "so is the card"); at = new(5, 5); Check(Until(() => c.Floats.Count == 0, 1500), "then it goes back in");
            // On a busy computer the short visit may turn into a long one: only a short one counts.
            at = c.Home.Chip.Centre; for (var n = 0; n < 6; n++) { var visit = System.Diagnostics.Stopwatch.StartNew(); Over(Native.WM_MOUSEMOVE); Pump(60); Over(Native.WM_MOUSELEAVE); var brief = visit.ElapsedMilliseconds < 170; if (!brief) { at = new(5, 5); Until(() => c.Floats.Count == 0, 1500); at = c.Home.Chip.Centre; continue; } Pump(500); Check(c.Floats.Count == 0, "passing by pulls nothing out"); break; }
            Over(Native.WM_MOUSEMOVE); Until(() => c.Floats.Count == 1, 1500); Over(Native.WM_LBUTTONUP); Hold(c.Panel); Check(c.Panel.IsOpen && Until(() => c.Floats.Count == 0, 1000), "a click opens the panel in its place"); c.Panel.Dismiss(); Over(Native.WM_MOUSELEAVE); Pump(300);
            c.Settings.Hover = HoverOpen.Never; Over(Native.WM_MOUSEMOVE); Pump(600); Check(c.Floats.Count == 0 && !c.Panel.IsOpen, "nothing, when that is what the user wants"); Over(Native.WM_MOUSELEAVE); c.Settings.Hover = HoverOpen.Always; Over(Native.WM_MOUSEMOVE); Check(Until(() => c.Panel.IsOpen, 1500) && c.Floats.Count == 0, "or the whole panel"); c.Panel.Dismiss(); Over(Native.WM_MOUSELEAVE); c.Settings.Hover = HoverOpen.Latest; Pump(300);
            // A new file floats by itself: resting on the pocket keeps that card, and does not bring a second one.
            c.Settings.FloatSeconds = 3; File.WriteAllText(Path.Combine(Of(c, "inbox"), "fresh.txt"), "x"); at = new(5, 5); Check(Until(() => c.Floats.Count == 1, 4000), "a new file floats"); at = c.Home.Chip.Centre; Over(Native.WM_MOUSEMOVE); Pump(4200); Check(c.Floats.Count == 1, "for as long as the pointer rests on the pocket"); at = new(5, 5); Over(Native.WM_MOUSELEAVE); Check(Until(() => c.Floats.Count == 0, 1500), "and no longer");
        }
        finally { FloatWindow.Pointer = was; }
    }

    /// <summary>Nothing in it is wider than the room it got.</summary>
    static bool Fits(FrameworkElement e) { foreach (var t in Texts(e)) { t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); var clip_ = VisualTreeHelper.GetClip(t); if (clip_ != null || t.DesiredSize.Width > t.RenderSize.Width + t.Margin.Left + t.Margin.Right + 0.6) return false; } return true; }
    static IEnumerable<TextBlock> Texts(DependencyObject d) { if (d is TextBlock t) yield return t; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) foreach (var x in Texts(VisualTreeHelper.GetChild(d, i))) yield return x; }
    static void Shoot(Core c, int seed) { var x = Shot(Pic(seed)); Task.Run(() => Call(c, "OnPicture", x)).Wait(3000); }
    static T Secret<T>(object o, string name) => o is Core { Main: var main } && (name is "chip" or "face") ? (T)(name == "chip" ? main.Chip : (object)main.Face) : (T)o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(o);
    static bool Ghost(FloatWindow w) => (Native.GetWindowLongPtr(w.Handle, Native.GWL_EXSTYLE).ToInt64() & Native.WS_EX_TRANSPARENT) != 0;
    /// <summary>What the pocket shows: its picture is out, or in.</summary>
    static bool Empty(Core c) { var face = Secret<ChipView>(c, "face"); return Secret<bool>(face, "carried"); }
    static Item Shown(Core c) => Secret<Item>(Secret<ChipView>(c, "face"), "item");

    /// <summary>A pouch with its pocket in the taskbar, and a pointer that goes where it is told.</summary>
    static void AtThePocket(string name, Action<Settings> set, int files, Action<Core, Action<Native.POINT>, Action<uint>> play)
    {
        var c = Make(name, set, files); Check(Until(() => c.Home.HasChip, 4000), "the pocket is in the taskbar"); Pump(300); var was = FloatWindow.Pointer; var at = new Native.POINT(5, 5); FloatWindow.Pointer = () => at;
        try { play(c, p => at = p, m => Call(c, "OnChipMouse", m)); } finally { FloatWindow.Pointer = was; Look.Still = false; }
    }
    static FloatWindow PullOut(Core c, Action<Native.POINT> to, Action<uint> over) { to(c.Home.Chip.Centre); over(Native.WM_MOUSELEAVE); over(Native.WM_MOUSEMOVE); Check(Until(() => c.Floats.Any(f => f.Pulled && !f.Leaving), 2500), "the latest comes out"); return c.Floats.FirstOrDefault(f => f.Pulled && !f.Leaving); }

    static void TestPulledAmongTheRest() => AtThePocket("among", s => s.FloatSeconds = 2, 4, (c, to, over) =>
    {
        var w = PullOut(c, to, over); Check(Ghost(w), "the first instants belong to the pocket: the card lets the pointer through"); Check(Until(() => Empty(c), 1500), "what is out is not in the pocket"); Check(w.Card.Bottom <= c.Home.Chip.Top || w.Card.Top >= c.Home.Chip.Bottom, "the card stands clear of the pocket, wherever the taskbar is"); Pump(120); Check(Ghost(w), "and still does while the pointer is on the pocket");
        var old = c.Store.Latest; File.WriteAllText(Path.Combine(Of(c, "inbox"), "landed.txt"), "x"); Check(Until(() => c.Floats.Count == 2, 4000), "a download that lands meanwhile has a card of its own"); var news = c.Floats.Last(); Check(news.Items.Single().FileName == "landed.txt" && w.Items.Single() == old && !w.Leaving, "each one with its own file"); Check(!news.Card.Meets(w.Card), "side by side");
        to(new(5, 5)); over(Native.WM_MOUSELEAVE); Check(Until(() => c.Floats.Count == 1, 1500) && c.Floats.Contains(news), "the old one goes back"); Check(Shown(c) == old && !Empty(c), "in the pocket until the new one falls in"); Check(Until(() => c.Floats.Count == 0, 5000) && Shown(c) == c.Store.Latest && !Empty(c), "then the new one is there");

        // Back over the pocket while the card flies home.
        w = PullOut(c, to, over); Pump(500); w.Leave(true); Pump(40); over(Native.WM_MOUSELEAVE); over(Native.WM_MOUSEMOVE); Check(Until(() => c.Floats.Count == 1 && c.Floats[0] != w, 2500), "coming back while it flies home brings it out again"); to(new(5, 5)); over(Native.WM_MOUSELEAVE); Until(() => c.Floats.Count == 0, 2000);

        // The menu of the pocket.
        w = PullOut(c, to, over); over(Native.WM_RBUTTONUP); Check(Secret<ContextMenu>(c, "menu").IsOpen && w.Leaving, "the menu of the pocket opens alone"); Until(() => c.Floats.Count == 0, 1500); over(Native.WM_MOUSELEAVE); over(Native.WM_MOUSEMOVE); Pump(600); Check(c.Floats.Count == 0, "and nothing comes over it"); File.WriteAllText(Path.Combine(Of(c, "inbox"), "quiet.txt"), "x"); Check(Until(() => Shown(c)?.FileName == "quiet.txt", 4000) && c.Floats.Count == 0, "what arrives falls straight into the pocket"); Secret<ContextMenu>(c, "menu").IsOpen = false; over(Native.WM_MOUSELEAVE); Pump(100);

        c.Pause(TimeSpan.FromHours(1)); w = PullOut(c, to, over); c.Pause(TimeSpan.Zero); to(new(5, 5)); over(Native.WM_MOUSELEAVE); Check(w != null && Until(() => c.Floats.Count == 0, 1500), "a pause stops what comes in, not what is there");

        // Without animations.
        Look.Still = true; w = PullOut(c, to, over); Pump(2500); Check(c.Floats.Contains(w) && !w.Leaving, "without animations either, it stays as long as the pointer does"); to(new(5, 5)); over(Native.WM_MOUSELEAVE); Check(Until(() => c.Floats.Count == 0, 1500) && !Empty(c), "and no longer"); Look.Still = false;
    });

    static void TestFloatKept() => AtThePocket("kept", s => s.FloatSeconds = 2, 3, (c, to, over) =>
    {
        void Pin(FloatWindow f, bool on) { var b = In<ToggleButton>(f, "Pin"); b.IsChecked = on; Click(b); }
        var old = c.Store.Latest; File.WriteAllText(Path.Combine(Of(c, "inbox"), "new.txt"), "x"); Check(Until(() => c.Floats.Count == 1, 4000), "a new file floats"); var w = c.Floats[0]; Check(Shown(c) == old, "the pocket waits for it"); Pin(w, true); Check(w.Kept && Shown(c) == c.Store.Latest && !Empty(c) && Shown(c).Path == c.InHand.Paths.Single(), "once kept on screen, the pocket shows what it hands over");
        // The taskbar goes to the top of the screen.
        var before = w.Card; Native.SetWindowPos(bar.Handle, IntPtr.Zero, 0, 0, 1000, 48, 4); Call(c, "OnHost", Native.WM_DISPLAYCHANGE, IntPtr.Zero, IntPtr.Zero); Check(Until(() => w.Card.Top != before.Top, 5000), "a kept card follows when the screens change"); Native.GetWindowRect(w.Handle, out var r); var home = c.Home; Check(home.Chip.Bottom == 48 && w.Card.Top >= 48 && w.Card.Top < 100, "just below a taskbar at the top: " + w.Card); Check(r.Left <= w.Card.Left && r.Top <= w.Card.Top && r.Right >= w.Card.Right && r.Bottom >= w.Card.Bottom, "with its window"); to(new(w.Card.Centre.X, w.Card.Top + 20)); Check(Until(() => !Ghost(w), 1000), "and still takes the pointer");
        Native.SetWindowPos(bar.Handle, IntPtr.Zero, 0, 700, 1000, 48, 4); Call(c, "OnHost", Native.WM_SETTINGCHANGE, new IntPtr(0x2F), IntPtr.Zero); Check(Until(() => w.Card.Top == before.Top && w.Card.Left == before.Left, 5000), "and comes back with it"); Pin(w, false); Check(Empty(c), "let go of, it has its file with it"); to(new(5, 5)); w.Hover(true); w.Hover(false); Check(Until(() => c.Floats.Count == 0, 5000) && !Empty(c) && Shown(c) == c.Store.Latest, "and brings it home");
        // On the screen of the hand, when the taskbar is on another one, at 150 %.
        var gone = false; var far = new FloatWindow(c, new[] { old }, null); far.Gone += _ => gone = true; var screen = Native.MonitorAt(new(0, 0)); far.Appear(new Home(default, screen, 1.5), FloatCorner.NearChip, new List<Native.RECT>()); Check(far.Far && far.Card.Width == 408 && far.Card.Right == screen.Work.Right - 18 && far.Card.Bottom == screen.Work.Bottom - 15, "on a screen without the pocket, a card settles in the corner: " + far.Card); far.Leave(true); Check(Until(() => gone, 1500), "and simply fades");
    });

    static void TestFloatPiles() => AtThePocket("piles", s => s.FloatSeconds = 4, 1, (c, to, over) =>
    {
        FloatWindow Up() => c.Floats.LastOrDefault(f => !f.Leaving); string Count(FloatWindow f) => (string)In<Button>(f, "One").Content; Shoot(c, 1); Check(Until(() => Up()?.Items.Count == 1, 3000), "a screenshot floats"); Pump(60); Shoot(c, 2); Check(Until(() => Up()?.Items.Count == 2, 3000), "the next one joins it"); var w = Up(); Check(Count(w) == "2 screenshots" && w.Items[0] == c.Store.Latest, "the newest in front: " + Count(w));
        Shoot(c, 3); Check(Until(() => Up()?.Items.Count == 3, 3000), "and so does a third"); w = Up(); var inOrder = w.Items.Reverse().Select(i => i.Path).ToList(); clip.Data.Clear(); Click(In<Button>(w, "Path")); Check(Until(() => TextIn(clip) == PathText.Join(inOrder, PathStyle.Windows), 1500), "their paths go out the oldest first: " + TextIn(clip)); Check(Until(() => c.Floats.Count == 0, 3000), "all at once");
        Shoot(c, 4); Until(() => Up()?.Items.Count == 1, 3000); Shoot(c, 5); Until(() => Up()?.Items.Count == 2, 3000); w = Up(); inOrder = w.Items.Reverse().Select(i => i.Path).ToList(); var got = Drop(Native.GetCurrentThreadId(), () => Call(w, "StartDrag")); Check(got.Got?.SequenceEqual(inOrder) == true, "one drag takes them all, the oldest first"); Until(() => c.Floats.Count == 0, 2000);
        Shoot(c, 6); Until(() => Up()?.Items.Count == 1, 3000); Shoot(c, 7); Until(() => Up()?.Items.Count == 2, 3000); w = Up(); Click(In<Button>(w, "One")); var one = Up(); Check(one != w && one.Items.Single() == c.Store.Latest && one.Card.Bottom == w.Card.Bottom && one.Card.Centre.X == w.Card.Centre.X, "pressing the number leaves only the last one, in the same place"); Check(In<Grid>(one, "Count").Visibility == Visibility.Collapsed, "without a number"); Check(Math.Abs(In<Grid>(one, "Card").Height - 160) < 1, "at its real proportions: " + In<Grid>(one, "Card").Height);
        // Files and screenshots never mix.
        File.WriteAllText(Path.Combine(Of(c, "inbox"), "between.txt"), "x"); Check(Until(() => Up()?.Items[0].FileName == "between.txt", 4000) && Up().Items.Count == 1, "a file does not join a screenshot"); Shoot(c, 8); Check(Until(() => Up()?.Items[0].Kind == ItemKind.Screenshot, 3000) && Up().Items.Count == 1, "nor a screenshot a file"); w = Up();
        // The pointer rests on the pocket, or on the card: it is left alone.
        to(c.Home.Chip.Centre); over(Native.WM_MOUSEMOVE); Until(() => w.Lingers, 2000); Shoot(c, 9); Check(Until(() => Up() != w, 3000) && Up().Items.Count == 1 && w.Items.Count == 1 && !w.Leaving, "one that is looked at is joined by nothing"); to(new(5, 5)); over(Native.WM_MOUSELEAVE);
        for (var n = 10; n < 22 && (Up()?.Items.Count ?? 0) < 10; n++) { var had = Up()?.Items.Count ?? 0; Shoot(c, n); Until(() => Up() is { } u && u.Items.Count != had, 3000); } Check(Up().Items.Count == 10, "up to ten: " + Up().Items.Count); Shoot(c, 30); Check(Until(() => Up()?.Items.Count == 1, 3000), "then another pile begins");
        w = Up(); var life = Secret<DispatcherTimer>(w, "life"); w.Await(true); Check(life.Interval.TotalSeconds > 20, "while the next one is being framed, the card waits"); w.Hover(true); w.Hover(false); Check(life.Interval.TotalSeconds > 20, "even if the pointer went over it"); w.Await(false); Check(life.IsEnabled && life.Interval.TotalSeconds is >= 2.9 and < 5, "then stays a moment longer: " + life.Interval.TotalSeconds); w.Leave(false); Until(() => c.Floats.Count == 0, 2000);
    });

    static void TestFloatMenu() => AtThePocket("cardmenu", s => s.FloatSeconds = 2, 4, (c, to, over) =>
    {
        ContextMenu Ask(FloatWindow f) { In<Grid>(f, "Card").RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonUpEvent }); Pump(60); return Secret<ContextMenu>(f, "menu"); } void Take(ContextMenu m, string what) { var x = m.Items.OfType<MenuItem>().Single(i => (string)i.Header == what); m.IsOpen = false; x.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, x)); }
        var w = PullOut(c, to, over); Pump(500); var i = w.Items[0]; var m = Ask(w); Check(m.IsOpen, "a right click on the card opens a menu"); Check(string.Join("|", m.Items.OfType<MenuItem>().Select(x => x.Header).Where(x => !((string)x).Contains("WSL"))) == "Copy|Copy path|Copy text|Mark a spot|Open|Show in folder|Pin|Remove from list|Move to Recycle Bin", "the one of the wall: " + string.Join("|", m.Items.OfType<MenuItem>().Select(x => x.Header))); Check(!w.HasFocus, "the card does not take the focus");
        to(new(5, 5)); over(Native.WM_MOUSELEAVE); Pump(900); Check(c.Floats.Contains(w) && !w.Leaving && m.IsOpen, "the card stays under its menu"); File.WriteAllText(Path.Combine(Of(c, "inbox"), "other.txt"), "x"); Check(Until(() => c.Store.Items.Count == 5, 4000), "something arrives"); Pump(200); Check(c.Floats.Count == 1, "without a card over the menu"); Take(m, "Copy path"); Check(Until(() => TextIn(clip) == PathText.Quote(i.Path), 1500), "Copy path does it"); Check(Until(() => In<Grid>(w, "Done").IsVisible, 1000) && !w.Leaving, "the card says so"); Check(Until(() => c.Floats.Count == 0, 3000), "then leaves");
        w = PullOut(c, to, over); Pump(450); m = Ask(w); Call(c, "OnHost", 0x100u, new IntPtr(0x1B), IntPtr.Zero); Check(!m.IsOpen && !w.Leaving, "Esc closes the menu, not the card"); to(new(5, 5)); over(Native.WM_MOUSELEAVE); Check(Until(() => c.Floats.Count == 0, 2500), "closed without a choice, the card goes home"); w = PullOut(c, to, over); Pump(450); i = w.Items[0]; Take(Ask(w), "Pin"); Check(i.Pinned, "Pin pins"); Until(() => c.Floats.Count == 0, 3000);
        w = PullOut(c, to, over); Pump(450); Take(Ask(w), "Remove from list"); Check(!c.Store.Items.Contains(i) && File.Exists(i.Path) && Until(() => c.Floats.Count == 0, 1500), "what is removed takes its card with it, and the file stays"); Check(Shown(c) == c.Store.Latest, "the pocket shows the next one"); w = PullOut(c, to, over); Pump(450); m = Ask(w); c.OpenPanel(false); Hold(c.Panel); Check(!m.IsOpen && c.Panel.IsOpen && Until(() => c.Floats.Count == 0, 1500), "opening the panel closes everything else");
    });

    static void TestCopyPath()
    {
        var c = Make("path", files: 6); var p = Open(c); var pill = In<Button>(p, "Path"); Check(pill.IsVisible, "Copy path shows without pointing at anything"); Click(pill); Check(Until(() => TextIn(clip) == PathText.Quote(p.Wall.Items[0].Path), 1500), "and gives the path of the newest: " + TextIn(clip)); Check(Until(() => (string)pill.Tag == "done", 500) && pill.Content is StackPanel { Children: { Count: 2 } } said && ((TextBlock)said.Children[1]).Text == "Path copied", "and the button itself says what it did"); Pump(60); Check(((StackPanel)pill.Content).ActualWidth + 24 <= pill.ActualWidth + 0.5 && Fits(pill), $"with room for all of it: {((StackPanel)pill.Content).ActualWidth:0} in {pill.ActualWidth:0}"); Check(Until(() => !p.IsOpen, 1500), "then the panel leaves");
        p = Open(c); Check((string)pill.Content == "Copy path" && (string)pill.Tag != "done", "the next time, it is as new"); var other = p.Wall.Items[3]; p.Wall.Point(other, false); Pump(30); var at = p.Wall.RectOf(other); Check(Canvas.GetLeft(pill) - at.Left is > 4 and < 10 && Canvas.GetTop(pill) > at.Top && Canvas.GetTop(pill) < at.Bottom, "the only button follows the pointer"); Click(pill); Check(Until(() => TextIn(clip) == PathText.Quote(other.Path), 1500), "and gives the path of that one: " + TextIn(clip));
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct GUI { public int Size, Flags; public IntPtr Active, Focus, Capture, Menu, Move, Caret; public Native.RECT R; }
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool GetGUIThreadInfo(uint thread, ref GUI g);

    /// <summary>Another program that takes whatever is dropped on it.</summary>
    sealed class Taker : Native.IDropTarget
    {
        public string[] Got; public uint Allowed; public bool Accept = true;
        public int DragEnter(System.Runtime.InteropServices.ComTypes.IDataObject d, uint k, Native.POINT p, ref uint e) { Allowed = e; e = Accept ? 1u : 0; return 0; }
        public int DragOver(uint k, Native.POINT p, ref uint e) { e = Accept ? 1u : 0; return 0; } public int DragLeave() => 0;
        public int Drop(System.Runtime.InteropServices.ComTypes.IDataObject d, uint k, Native.POINT p, ref uint e) { Got = DragOut.FilesIn(d); e = 1; return 0; }
    }

    /// <summary>
    /// Windows allows one drag at a time, for all programs and all desktops of the user together. It refuses the others at once (80004005).
    /// Several of these programs may run side by side, so each waits for its turn.
    /// </summary>
    sealed class DragTurn : IDisposable
    {
        readonly Mutex turn = new(false, "PouchTests.Drag");
        public DragTurn() { try { if (!turn.WaitOne(30000)) throw new TimeoutException("another program keeps dragging"); } catch (AbandonedMutexException) { } }
        public void Dispose() { turn.ReleaseMutex(); turn.Dispose(); }
    }

    /// <summary>Runs a real drag from start to drop, with a window all over the invisible desktop to receive it.</summary>
    static Taker Drop(uint thread, Action drag, bool accept = true, int wait = 200)
    {
        using var alone = new DragTurn(); var taker = new Taker { Accept = accept }; using var there = new ManualResetEventSlim(); RawWindow w = null; var t = new MessageThread("taker"); t.Post(() => { w = new RawWindow("Taker", IntPtr.Zero, Native.WS_POPUP | Native.WS_VISIBLE, Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE, (_, _, _) => null); Native.SetWindowPos(w.Handle, new IntPtr(-1), -8000, -8000, 20000, 20000, 0x50); Native.RegisterDragDrop(w.Handle, taker); there.Set(); }); there.Wait();
        var stop = false; new Thread(() => { Thread.Sleep(250); for (int n = 0, held = 0; n < 150 && !stop; n++) { var g = new GUI { Size = System.Runtime.InteropServices.Marshal.SizeOf<GUI>() }; if (GetGUIThreadInfo(thread, ref g) && Native.ClassOf(g.Capture) == "CLIPBRDWNDCLASS") { Native.PostMessageW(g.Capture, Native.WM_MOUSEMOVE, new IntPtr(1), IntPtr.Zero); if (++held > wait / 40) Native.PostMessageW(g.Capture, Native.WM_LBUTTONUP, IntPtr.Zero, IntPtr.Zero); } Thread.Sleep(40); } }) { IsBackground = true }.Start();
        try { drag(); } finally { stop = true; t.Post(() => { Native.RevokeDragDrop(w.Handle); w.Destroy(); }); Pump(60); t.Dispose(); } return taker;
    }

    static void TestDragRightAfterCopy()
    {
        var c = Make("hasty", files: 5); var p = Open(c); var i = p.Wall.Items[2]; p.Wall.Point(i, false); Click(In<Button>(p, "Path")); Check(Until(() => (string)In<Button>(p, "Path").Tag == "done", 1500), "copied");
        // On a busy computer the panel may be gone before the hand gets there: then there is nothing to drag, and one tries again.
        for (var n = 0; n < 4 && !p.IsOpen; n++) { p = Open(c); p.Wall.Point(i, false); Click(In<Button>(p, "Path")); Until(() => (string)In<Button>(p, "Path").Tag == "done", 1500); }
        // The drag begins while the panel is about to leave, and lasts longer than that.
        Press(p.Wall.TileOf(i), true); var got = Drop(Native.GetCurrentThreadId(), () => Call(p, "StartDrag"), wait: 1100); Press(In<Grid>(p, "Host"), false); Check(got.Got?.Single() == i.Path, "a file dragged right after a copy still arrives"); Check((string)In<Button>(p, "Path").Tag != "done", "and the button is itself again");
    }

    static void TestDragWithoutThePicture()
    {
        var c = Make("hidden", files: 4); Until(() => c.Home.HasChip, 3000); c.Settings.ShowChip = false; c.Apply(); Pump(60); Check(!c.Home.HasChip, "the picture in the taskbar is gone"); var p = Open(c); var i = p.Wall.Items[1]; Press(p.Wall.TileOf(i), true); var got = Drop(Native.GetCurrentThreadId(), () => Call(p, "StartDrag")); Press(In<Grid>(p, "Host"), false);
        Check(got.Got?.Single() == i.Path, "a drag from the panel still works");
    }

    static void TestDragFromPanel()
    {
        var c = Make("drag", files: 5); var p = Open(c); var i = p.Wall.Items[2]; Press(p.Wall.TileOf(i), true); Check(!i.Used, "pressing alone does nothing"); var got = Drop(Native.GetCurrentThreadId(), () => Call(p, "StartDrag")); Check(got.Got?.Single() == i.Path, "a drag drops the pressed file in another program: " + string.Join(",", got.Got ?? new string[0])); Check((got.Allowed & 2) == 0, "and never offers to move it"); Check(i.Used && File.Exists(i.Path), "the original stays where it was"); Press(In<Grid>(p, "Host"), false); Check(Until(() => !p.IsOpen, 1500), "once dropped, the panel is gone");
        p = Open(c); var w = p.Wall; w.Toggle(w.Items[3]); w.Toggle(w.Items[1]); var both = w.Picked.Select(x => x.Path).ToList(); Press(w.TileOf(w.Items[1]), true); got = Drop(Native.GetCurrentThreadId(), () => Call(p, "StartDrag")); Check(got.Got != null && got.Got.OrderBy(x => x).SequenceEqual(both.OrderBy(x => x)), "a drag from a picked one takes them all"); Press(In<Grid>(p, "Host"), false); Until(() => !p.IsOpen, 1000);
        p = Open(c); Press(p.Wall.TileOf(p.Wall.Items[1]), true); got = Drop(Native.GetCurrentThreadId(), () => Call(p, "StartDrag"), accept: false); Press(In<Grid>(p, "Host"), false); Pump(300); Check(got.Got == null && p.IsOpen, "let go where nobody takes it: everything comes back"); Check(!File.Exists(Log.Target), "without a word in the log");
    }

    static void TestDragFromChipAndCard()
    {
        var c = Make("dragchip", s => s.FloatSeconds = 9, files: 4); var latest = c.Store.Latest; Check(Until(() => c.Home.HasChip, 3000), "the chip is in the taskbar"); var chip = c.Main.Chip; uint chipThread = 0; ((MessageThread)typeof(TaskbarChip).GetField("paint", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(chip)).Post(() => chipThread = Native.GetCurrentThreadId()); Until(() => chipThread != 0, 1000);
        var h = Native.FindWindowExW(bar.Handle, IntPtr.Zero, "PouchChip", null); IntPtr At(int x, int y) => new(y << 16 | x); Call(c, "Pull"); Pump(500); Check(c.Floats.Count == 1, "its card is out"); var stayed = false; var got = Drop(chipThread, () => { Native.PostMessageW(h, Native.WM_LBUTTONDOWN, new IntPtr(1), At(28, 24)); Native.PostMessageW(h, Native.WM_MOUSEMOVE, new IntPtr(1), At(40, 24)); Until(() => latest.Used, 3000); stayed = Until(() => c.Floats.Count == 0, 600) && DragOut.Active && Empty(c); Until(() => !DragOut.Active, 5000); Pump(100); }, wait: 900); Check(stayed, "the card gives way, and the pocket stays empty while its file is under the pointer"); Check(Until(() => !Empty(c), 1500), "then has it back"); Check(got.Got?.Single() == latest.Path, "the chip drags the latest file: " + string.Join(",", got.Got ?? new string[0]));
        File.WriteAllText(Path.Combine(Of(c, "inbox"), "new.pdf"), "x"); Check(Until(() => c.Floats.Count == 1, 3000), "a new file floats"); var f = c.Floats[0]; Pump(450); got = Drop(Native.GetCurrentThreadId(), () => Call(f, "StartDrag")); Check(got.Got?.Single() == f.Items[0].Path, "its card can be dragged too"); Check(Until(() => c.Floats.Count == 0, 1500), "and is gone once dropped");
    }

    static void TestPickSeveral()
    {
        var c = Make("pick", files: 9); var p = Open(c); var w = p.Wall; w.Point(w.Items[4], false); Click(In<Button>(p, "Pick")); w.Point(w.Items[1], false); Click(In<Button>(p, "Pick")); Pump(30); Check(w.Picked.Count == 2 && w.Picked[0] == w.Items[4], "the ring picks, in order"); Check(In<Grid>(p, "Many").IsVisible && In<TextBlock>(p, "ManyCount").Text == "2 selected", "the capsule says how many"); Check(!In<Button>(p, "Path").IsVisible, "and the single button steps aside");
        Click(w.TileOf(w.Items[6])); Check(w.Picked.Count == 3, "a plain click then keeps picking"); var want = w.Picked.Select(x => x.Path).ToList(); Click(In<Button>(p, "PathMany")); Check(Until(() => TextIn(clip) == PathText.Join(want, PathStyle.Windows), 1500), "the paths come in the order they were picked"); Check(Until(() => !p.IsOpen, 2000), "then it closes"); p = Open(c); Check(w.Picked.Count == 0 && w.Under == null && w.Offset == 0, "and opens fresh");
        w.Toggle(w.Items[1]); w.PickTo(w.Items[5]); Check(w.Picked.Count == 5, "from one to another"); bool Risen() => w.Picked.Zip(w.Picked.Skip(1), (a, b) => a.When < b.When).All(x => x); Check(Risen(), "the oldest first"); w.Toggle(w.Items[5]); w.Clear(); w.Toggle(w.Items[5]); w.PickTo(w.Items[1]); Check(w.Picked.Count == 5 && Risen(), "whatever the direction"); c.Store.SetPinned(w.Items[6], true); Call(p, "Refresh", true); Check(w.Items[1].Pinned, "one is pinned"); w.PickAll(); Check(w.Picked.Count == 9, "all of them"); Check(Risen(), "the oldest first, wherever the pinned ones stand"); Key_(p, Key.Escape); Check(w.Picked.Count == 0 && p.IsOpen, "Esc first lets go of the selection"); Key_(p, Key.Escape); Check(!p.IsOpen, "then closes");
    }

    static void TestKeyboard()
    {
        var c = Make("keys", files: 14); var p = Open(c); var w = p.Wall; Key_(p, Key.Delete); Check(c.Store.Items.Count == 14, "Del with nothing pointed at removes nothing"); Key_(p, Key.Left); Check(w.Under == w.Items[0] && w.ByKeyboard, "the first arrow lands on the newest");
        var seen = new HashSet<Item> { w.Under }; foreach (var k in new[] { Key.Left, Key.Up, Key.Right, Key.Up, Key.Left, Key.Left, Key.Up, Key.Up, Key.Up, Key.Right, Key.Down, Key.Down }) { Key_(p, k); seen.Add(w.Under); } Check(seen.Count >= 7, $"arrows walk around ({seen.Count} places)"); Key_(p, Key.Home); Check(w.Under == w.Items.Last(), "Home goes to the oldest"); Pump(350); Check(w.Offset > 0 && w.RectOf(w.Under).Top >= 0, $"and brings it into view ({w.Offset:0})"); Key_(p, Key.End); Check(w.Under == w.Items[0] && Until(() => w.Offset < 1, 900), "End comes back to the newest");
        // Left alone walks through everything, from the newest to the oldest, and Right comes back.
        Key_(p, Key.End); var way = new List<Item>(); for (var n = 0; n < 14; n++) { way.Add(w.Under); Key_(p, Key.Left); } Check(way.SequenceEqual(w.Items), "Left walks back in time through every item"); for (var n = 0; n < 20; n++) Key_(p, Key.Right); Check(w.Under == w.Items[0], "and Right comes back to the newest");
        Key_(p, Key.Tab); Check(In<ToggleButton>(p, "Shots").IsChecked == true, "Tab changes the filter"); Key_(p, Key.Tab); Check(In<ToggleButton>(p, "Docs").IsChecked == true, "again"); Key_(p, Key.Tab); Check(In<ToggleButton>(p, "Docs").IsChecked == false && w.Items.Count == 14, "and back to everything");
        In<TextBox>(p, "Query").Text = "FILE 13"; Pump(300); Check(w.Items.Count == 1 && w.Under == w.Items[0], $"typing finds, whatever the order and the case ({w.Items.Count})"); Key_(p, Key.Enter); Check(Until(() => clip.Has(Formats.Files), 2000), "Enter takes it"); Check(!p.IsOpen, "and closes");
    }

    static void TestPinAndRemove()
    {
        var c = Make("pin", files: 8); var p = Open(c); var w = p.Wall; var old = w.Items.Last(); Call(p, "Pin", new[] { old }, true); Check(w.Items[1] == old, "a pinned item stands right after the newest"); Check(w.Items[0] == c.Store.Latest, "never before it"); Key_(p, Key.Enter); Check(Until(() => clip.Has(Formats.Files), 2000) && ClipRules.Paths(clip.Data[Formats.Files])[0] == c.Store.Latest.Path, "Enter pastes the newest, not the pinned one");
        Until(() => !p.IsOpen, 1000); p = Open(c); var gone = w.Items[2]; w.Point(gone, true); Key_(p, Key.Delete); Check(!w.Items.Contains(gone) && File.Exists(gone.Path), "removed from the list, not from the disk"); Check(In<Grid>(p, "Notice").IsVisible && In<Button>(p, "NoticeDo").IsVisible, "with a way back"); Click(In<Button>(p, "NoticeDo")); Pump(50); Check(w.Items.Contains(gone), "Undo brings it back");
    }

    static void TestWheelAndTheme()
    {
        var c = Make("wheel", files: 14); c.Store.Add(Enumerable.Range(20, 26).Select(n => { var f = Path.Combine(Of(c, "inbox"), $"old {n}.pdf"); File.WriteAllText(f, "x"); return (f, ItemKind.File, DateTime.UtcNow.AddDays(-n)); }).ToList(), false); Pump(700); foreach (var f in c.Floats.ToList()) f.Leave(false); Check(c.Store.Items.Count == 40, "forty items"); var p = Open(c); var w = p.Wall; Check(w.Rows > 5 && w.MaxOffset > 400, $"a long wall ({w.Rows} rows)"); var made = w.Children.Count; Check(made < 30, $"only what is near the eye exists ({made} of 40)");
        void Wheel(int n) => In<Grid>(p, "Bar").RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, n) { RoutedEvent = Mouse.PreviewMouseWheelEvent }); Wheel(120); Pump(520); Check(Math.Abs(w.Offset - Wall.Step) < 1, "a notch is a row, even over the capsule: " + w.Offset); for (var n = 0; n < 40; n++) Wheel(120); Pump(700); Check(Math.Abs(w.Offset - w.MaxOffset) < 1, "it stops at the oldest"); Check(w.TileOf(w.Items.Last()) != null && w.TileOf(w.Items[0]) == null, "which now exists, while the newest does not");
        In<TextBox>(p, "Query").Text = "picture 0"; Pump(400); Check(w.Items.Count == 1 && w.Offset < 1 && w.RectOf(w.Items[0]).Top >= 0 && w.TileOf(w.Items[0])?.ActualHeight > 50, $"searching from far away shows the result ({w.Items.Count}, {w.Offset:0})"); In<TextBox>(p, "Query").Text = ""; Pump(400); Check(w.Items.Count == 40 && w.TileOf(w.Items[0]) != null, "and clearing brings the newest back");
        Look.Apply(Application.Current.Resources, true); foreach (Window x in Application.Current.Windows) Look.Repaint(x); Pump(60); Look.Apply(Application.Current.Resources, false); foreach (Window x in Application.Current.Windows) Look.Repaint(x); Pump(60); Check(p.IsOpen, "survives a change of theme");
    }

    static void TestArrivalWhileOpen()
    {
        var c = Make("arrive", files: 6); var p = Open(c); File.WriteAllText(Path.Combine(Of(c, "inbox"), "now.pdf"), "x"); Check(Until(() => p.Wall.Items.Count == 7, 3000), "what arrives while the panel is open shows on the wall"); Check(p.Wall.Items[0].FileName == "now.pdf" && c.Floats.Count == 0, "first, and without a card on top"); var gone = p.Wall.Items[3]; p.Wall.Point(gone, false); File.Delete(gone.Path); Check(Until(() => !p.Wall.Items.Contains(gone), 4000) && p.Wall.Under == null, "what is deleted leaves the wall, even while pointed at");
    }

    // ---- a real press: messages from Windows, with the button really down, as opposed to events raised by hand

    [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetKeyboardState(byte[] k); [System.Runtime.InteropServices.DllImport("user32")] static extern bool GetKeyboardState(byte[] k);
    static IEnumerable<DependencyObject> Tree(DependencyObject d) { yield return d; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) foreach (var x in Tree(VisualTreeHelper.GetChild(d, i))) yield return x; }
    static void TypeText(string t) { if (Keyboard.FocusedElement is { } f) TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, f, t)); }

    /// <summary>WPF drops mouse messages while the cursor of the user is not over the window. This tells it that it is.</summary>
    static void Hovering(Window w, int x, int y)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public; var a = typeof(InputManager).Assembly; var source = PresentationSource.FromVisual(w); var kind = a.GetType("System.Windows.Input.RawMouseActions");
        var report = Activator.CreateInstance(a.GetType("System.Windows.Input.RawMouseInputReport"), Any, null, new object[] { InputMode.Foreground, Environment.TickCount, source, Enum.ToObject(kind, 0x12), x, y, 0, IntPtr.Zero }, null); var e = (InputEventArgs)Activator.CreateInstance(a.GetType("System.Windows.Input.InputReportEventArgs"), Any, null, new object[] { Mouse.PrimaryDevice, report }, null); e.RoutedEvent = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent", Any).GetValue(null); InputManager.Current.ProcessInput(e);
        var held = typeof(System.Windows.Interop.HwndSource).GetFields(Any).First(z => z.Name == "_mouse").GetValue(source); var mouse = held.GetType().GetProperty("Value", Any)?.GetValue(held) ?? held; foreach (var (n, v) in new (string, object)[] { ("_active", true), ("_lastX", x), ("_lastY", y) }) mouse.GetType().GetField(n, Any).SetValue(mouse, v);
    }

    static void RealClick(Window w, UIElement e, double dx, double dy)
    {
        var at = ((UIElement)w.Content).TransformToAncestor(w).Transform(e.TranslatePoint(new Point(dx, dy), (UIElement)w.Content)); var k = VisualTreeHelper.GetDpi(w).DpiScaleX; int x = (int)(at.X * k), y = (int)(at.Y * k); var h = new System.Windows.Interop.WindowInteropHelper(w).Handle; var l = new IntPtr(y << 16 | x); Hovering(w, x, y);
        // Windows notices that the cursor of the user is elsewhere and says that it left. Not in this story.
        System.Windows.Interop.HwndSourceHook stay = (IntPtr _, int m, IntPtr _, IntPtr _, ref bool done) => { done |= m == 0x2A3; return IntPtr.Zero; }; var source = System.Windows.Interop.HwndSource.FromHwnd(h); source.AddHook(stay);
        var keys = new byte[256]; GetKeyboardState(keys); keys[1] = 0x80; SetKeyboardState(keys); new Thread(() => { Native.PostMessageW(h, Native.WM_LBUTTONDOWN, new IntPtr(1), l); Thread.Sleep(150); Native.PostMessageW(h, Native.WM_LBUTTONUP, IntPtr.Zero, l); }) { IsBackground = true }.Start(); Pump(420); keys[1] = 0; SetKeyboardState(keys); if (!source.IsDisposed) source.RemoveHook(stay); Pump(30);
    }

    static void TestRealClicksInSettings()
    {
        var c = Make("rows", files: 3); c.ShowSettings(); Pump(300); var w = Application.Current.Windows.OfType<SettingsWindow>().Single(); Until(() => !Cloaked(w), 1500); Pump(60); var seen = new List<string>(); foreach (var e in new[] { UIElement.PreviewMouseDownEvent, UIElement.PreviewMouseUpEvent, UIElement.MouseUpEvent }) w.AddHandler(e, new MouseButtonEventHandler((_, a) => seen.Add(e.Name + " on " + a.OriginalSource.GetType().Name + " handled " + a.Handled)), true); w.Closed += (_, _) => seen.Add("closed"); w.Deactivated += (_, _) => seen.Add("deactivated"); TextBlock Words(string t) => Tree((DependencyObject)w.Content).OfType<TextBlock>().First(x => x.Text == t); var was = c.Settings.FloatFiles; RealClick(w, Words("Keep my downloads"), 10, 5); Check(!c.Settings.WatchDownloads, "a click on the words of a row works like one on its switch: " + string.Join("; ", seen)); RealClick(w, Words("Keep my downloads"), 10, 5); Check(c.Settings.WatchDownloads, "and back");
        RealClick(w, Words("Where"), 10, 5); Check(Tree((DependencyObject)w.Content).OfType<ButtonBase>().Any(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Top right"), "a row unfolds"); Pump(200); RealClick(w, Words("More"), 10, 5); Check(Tree((DependencyObject)w.Content).OfType<TextBlock>().Any(t => t.Text == "Copy path as"), "the second page opens"); w.Close(); Pump(50);
    }

    static void TestRealClicksInPanel()
    {
        var c = Make("real", files: 8); var p = Open(c); var i = p.Wall.Items[1]; RealClick(p, p.Wall.TileOf(i), 40, 30); Check(Until(() => clip.Has(Formats.Files), 1500) && ClipRules.Paths(clip.Data[Formats.Files])[0] == i.Path, "a real click on a tile copies it"); Check(Until(() => !p.IsOpen, 1500), "and the panel leaves");
        p = Open(c); RealClick(p, In<Button>(p, "Path"), 20, 12); Check(Until(() => TextIn(clip) == PathText.Quote(p.Wall.Items[0].Path), 1500), "a real click on Copy path gives the path"); Until(() => !p.IsOpen, 1500); p = Open(c); RealClick(p, In<Button>(p, "Tune"), 10, 10); Check(Until(() => Application.Current.Windows.OfType<SettingsWindow>().Any(), 1500), "the little sliders open the settings"); foreach (var x in Application.Current.Windows.OfType<SettingsWindow>().ToList()) x.Close();
    }

    static void TestTypingAlwaysSearches()
    {
        var c = Make("typing", files: 9); var p = Open(c); var q = In<TextBox>(p, "Query"); void Focus() { p.Activate(); q.Focus(); Keyboard.Focus(q); Pump(30); } Focus(); Check(Keyboard.FocusedElement == q, "the search box has the keyboard"); TypeText("f"); Check(q.Text == "f", "typing searches"); q.Text = "";
        p.Wall.Toggle(p.Wall.Items[1]); Pump(40); Check(Keyboard.FocusedElement == q, "still, with something picked"); TypeText("pdf"); Pump(300); Check(q.Text == "pdf" && p.Wall.Picked.Count == 1, "typing then searches without losing the pick"); Check(In<TextBlock>(p, "ManyHint").Text.Contains("pdf"), "and the capsule shows it"); Key_(p, Key.Escape); Check(p.Wall.Picked.Count == 0 && q.Text == "pdf", "Esc drops the pick first"); Key_(p, Key.Escape); Check(q.Text == "" && p.IsOpen, "then the search");
        p.Wall.Point(p.Wall.Items[2], true); Key_(p, Key.Delete); Pump(40); Check(Keyboard.FocusedElement == q, "still, after removing something"); var next = p.Wall.Under; Check(next != null && next == p.Wall.Items[2], "the next one took its place"); Key_(p, Key.Delete); Check(p.Wall.Items.Count == 7, "so Del can be pressed again"); Key_(p, Key.Z); Click(In<Button>(p, "NoticeDo")); Click(In<Button>(p, "NoticeDo")); Pump(40); Check(p.Wall.Items.Count == 9, "and everything can be undone, one by one: " + p.Wall.Items.Count);
        Call(p, "Tell", "Moved to the Recycle Bin", false); p.Wall.Point(p.Wall.Items[3], false); Check(!In<Button>(p, "NoticeDo").IsVisible, "no Undo on what cannot be undone"); p.Dismiss(); Pump(200); c.Pause(TimeSpan.FromHours(1)); p = Open(c); Focus(); Check(Keyboard.FocusedElement == q && In<Button>(p, "Resume").IsVisible, "paused: the keyboard still works, with Resume at hand"); TypeText("f"); Check(q.Text == "f", "and so does the search"); q.Text = "yesterday"; Pump(250); Check(p.Wall.Items.Count == 0 && In<Button>(p, "Folder").IsVisible, "nothing found: offers to look in the folder"); q.Text = "today"; Pump(250); Check(p.Wall.Items.Count > 0, "days can be searched"); c.Pause(TimeSpan.Zero);
    }

    static void TestRenamedThenTerminal()
    {
        var c = Make("renamed"); var x = Shot(Pic(60)); clip.With(Formats.Png, x.Png); Task.Run(() => Call(c, "OnPicture", x)).Wait(3000); Check(Until(() => c.Store.Items.Count == 1, 2000), "captured"); Pump(700); var to = Path.Combine(Of(c, "shots"), "a better name.png"); File.Move(c.Store.Latest.Path, to); Check(Until(() => c.Store.Latest.Path == to, 3000), "the very first capture is followed too"); var term = new RawWindow("mintty", IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_TOOLWINDOW, (_, _, _) => null); var paste = (TerminalPaste)typeof(Core).GetField("terminal", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(c); x.Sequence = clip.Sequence;
        paste.OnForeground(term.Handle); Check(Until(() => clip.Has(Formats.Files), 1500) && ClipRules.Paths(clip.Data[Formats.Files])[0] == to, "a terminal gets the new name: " + (clip.Has(Formats.Files) ? ClipRules.Paths(clip.Data[Formats.Files])[0] : "nothing")); Check(clip.Has(Formats.Png), "and the picture is still there"); term.Destroy();
    }

    static void TestSettingsFit()
    {
        var c = Make("fit", files: 2); foreach (var (w, h) in new[] { (1093, 566), (1280, 672), (1366, 720), (2560, 1392) })
        {
            var s = new SettingsWindow(c); s.Open(new Home(new(w - 300, h, w - 244, h + 48), new Native.MONITORINFO { Monitor = new(0, 0, w, h + 48), Work = new(0, 0, w, h) }, 1)); Pump(200); foreach (var id in new[] { "where", "hover", "stay" }) { s.Fold(id); Pump(400); var scroll = Tree((DependencyObject)s.Content).OfType<ScrollViewer>().First(); var card = Tree((DependencyObject)s.Content).OfType<Plate>().First(); Check(card.ActualHeight <= h - 12, $"{w} x {h}, {id}: the card fits ({card.ActualHeight:0})"); scroll.ScrollToBottom(); Pump(30); var end = Tree((DependencyObject)s.Content).OfType<TextBlock>().First(t => t.Text.StartsWith("Pouch " + About.Version + ".")); var y = end.TranslatePoint(new Point(0, end.ActualHeight), card).Y; Check(y <= card.ActualHeight + 1, $"{w} x {h}, {id}: its last line can be reached"); } s.Close(); Pump(30);
        }
    }

    static void TestWideStays()
    {
        var c = Make("wide", files: 9); var f = Path.Combine(Of(c, "inbox"), "ribbon.png"); File.WriteAllBytes(f, Dib.ToPng(Pic(5, 900, 120))); c.Store.Add(new[] { (f, ItemKind.File, DateTime.UtcNow.AddMinutes(-34)) }, false); var p = Open(c); Pump(500); var i = c.Store.Find(f); Check(p.Wall.RectOf(i).Width > 200, "a very wide capture takes two places"); c.Store.Save(); var again = new Store(Path.Combine(Path.GetDirectoryName(Log.Target), "items.tsv"), () => 60); again.Load(); Check(again.Find(f)?.PixelWide == 900, $"and its size is known at the next start: {again.Find(f)?.PixelWide}, was {i.PixelWide}, " + File.ReadAllLines(Path.Combine(Path.GetDirectoryName(Log.Target), "items.tsv")).FirstOrDefault(l => l.Contains("ribbon"))?.Replace('\t', '|'));
    }

    /// <summary>The name of a file never reaches the place of the buttons: this is what "Copy path" lies on.</summary>
    static void TestCoversLeaveRoom()
    {
        var d = Tests.Dir("covers"); foreach (var name in new[] { "a.pdf", "electricity-bill.pdf", "signed-lease-agreement-final-version.pdf", "budget 2027.xlsx", "Yearly report 2026 - final version (3).docx", "a1b2c3d4-e5f6-7890-abcd-ef1234567890.zip", new string('m', 60) + ".txt", "WWWWWWWW WWWWWWWW WWWWWWWW.doc", "gypsy_jpg_query_gypsy.csv" })
        {
            var f = Path.Combine(d, name); File.WriteAllText(f, "x"); foreach (var (w, h, large, foot) in new[] { (128.0, 86.0, false, 36), (264.0, 86.0, false, 36), (264.0, 194.0, true, 36), (128.0, 194.0, true, 36), (400.0, 194.0, true, 36) })
            {
                var face = new Face(new Item(f, ItemKind.File, DateTime.UtcNow)) { Large = large, Covered = true }; face.Measure(new Size(w, h)); face.Arrange(new Rect(0, 0, w, h)); face.UpdateLayout(); var b = new RenderTargetBitmap((int)w * 2, (int)h * 2, 192, 192, PixelFormats.Pbgra32); b.Render(face);
                int W = b.PixelWidth, H = b.PixelHeight, low = 0, right = 0; var px = new byte[W * H * 4]; b.CopyPixels(px, W * 4, 0); for (var y = 8; y < H - 8; y++) for (var x = 8; x < W - 8; x++) if (px[(y * W + x) * 4 + 3] > 200 && px[(y * W + x) * 4] < 120) { low = Math.Max(low, y); right = Math.Max(right, x); }
                Check(low > 0 && low / 2.0 <= h - foot + 3, $"{name} on {w} x {h}: its name ends at {low / 2.0}, the buttons start at {h - foot + 1}"); Check(right / 2.0 < w - 6, $"{name} on {w} x {h}: it does not touch the edge ({right / 2.0})");
            }
        }
    }

    /// <summary>What is scrolled past gives its turn, what is far gives its memory back, and nothing on screen ever stays empty.</summary>
    static void TestManyPictures()
    {
        var c = Make("crowd", files: 2); c.Store.Add(Enumerable.Range(100, 240).Select(n => { var f = Path.Combine(Of(c, "shots"), $"m{n}.png"); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, Dib.ToPng(Pic(n % 9, 640, 400))); return (f, ItemKind.Screenshot, DateTime.UtcNow.AddHours(-n)); }).ToList(), false); foreach (var f in c.Floats.ToList()) f.Leave(false);
        var p = Open(c); var w = p.Wall; int Held() => c.Store.Items.Count(i => i.Thumb != null); bool Full() => w.Items.All(i => !i.IsImage || i.Thumb != null || w.TileOf(i) == null); Check(Until(Full, 3000), "every picture on screen is there"); w.ScrollTo(1e9); Pump(60); Check(w.Children.OfType<Tile>().Any(t => t.Item.Waiting), "scrolled at once to the oldest: they are being read"); Check(Until(() => w.Offset > w.MaxOffset - 1 && Full(), 3000), "then they are all there"); Pump(250);
        Check(w.Children.OfType<Tile>().All(t => Tree(t).OfType<Plate>().Count() == 0 && Tree(t).OfType<Face>().Single().Opacity == 1), "and nothing is left of what held their place"); var far = Held(); for (var n = 0; n < 90; n++) { w.ScrollBy(-Wall.Step); Pump(12); } Check(Until(Full, 3000), "the same on the way back"); Check(Held() < 150, $"far ones do not pile up in memory ({far}, then {Held()} of 242)");
        w.Toggle(w.Items[5]); var picked = w.Items[5]; w.ScrollTo(1e9); Pump(700); Check(picked.Thumb != null, "a picked one keeps its picture, for the drag"); p.Dismiss(); Pump(400); Check(Held() <= 45, $"once closed, only the newest stay ready ({Held()})"); Check(w.Offset == 0, "back at the newest"); p = Open(c); Check(Full(), "so that opening again shows them at once");
    }

    /// <summary>A pointer that only rests there, or trembles, never takes over from the keyboard. One that moves does, and the wheel then slides the wall under it.</summary>
    static void TestPointerAtRest()
    {
        var c = Make("rest", files: 14); var was = PanelWindow.Pointer; try
        {
            var at = new Native.POINT { X = 500, Y = 500 }; PanelWindow.Pointer = () => at; var p = Open(c); var w = p.Wall; void Over(int n) => Call(p, "Hover", w.TileOf(w.Items[n])); Over(4); Check(w.Under == null, "opening under a still pointer points at nothing"); Key_(p, Key.Left); Key_(p, Key.Left); var chosen = w.Under; Over(4); at.X += 3; Over(4); Check(w.Under == chosen && w.ByKeyboard, "a trembling mouse does not steal the selection");
            at.X += 6; Over(4); Check(w.Under == w.Items[4] && !w.ByKeyboard, "a real move does"); Over(7); Check(w.Under == w.Items[7], "and what slides under it with the wheel is pointed at"); Key_(p, Key.Left); chosen = w.Under; Over(4); Check(w.Under == chosen, "until the next key"); In<TextBox>(p, "Query").Text = "file"; Pump(250); Over(3); Check(w.Under == w.Items[0], "typing takes over too"); In<TextBox>(p, "Query").Text = ""; Pump(200);
        }
        finally { PanelWindow.Pointer = was; }
    }

    static void TestLoupeWalk()
    {
        var c = Make("loupe", files: 14); c.Store.Add(Enumerable.Range(40, 14).Select(n => { var f = Path.Combine(Of(c, "inbox"), $"p{n}.png"); File.WriteAllBytes(f, Dib.ToPng(Pic(n))); return (f, ItemKind.File, DateTime.UtcNow.AddDays(-n)); }).ToList(), false); Pump(700); foreach (var f in c.Floats.ToList()) f.Leave(false); var p = Open(c); In<ToggleButton>(p, "Docs").IsChecked = false; In<TextBox>(p, "Query").Text = "p"; Pump(300); In<TextBox>(p, "Query").Text = ""; Pump(300);
        var loupe = (LoupeWindow)typeof(PanelWindow).GetField("loupe", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p); p.Wall.Point(p.Wall.Items.First(i => i.IsImage), true); Pump(200); Key_(p, Key.Space); Check(Until(() => loupe.IsVisible, 1500), "Space shows a picture large"); for (var n = 0; n < 24; n++) { Key_(p, Key.Left); Pump(70); } Check(p.Wall.Offset > 0, "after a long walk back in time"); if (p.Wall.Under.HasPicture) Check(Until(() => loupe.IsVisible, 800), "it is still there"); Key_(p, Key.Space);
    }

    /// <summary>The page of a PDF is drawn after the panel is open: the buttons make room for it, and the ring lies on it or beside it, never across its edge.</summary>
    static void TestLatePage()
    {
        var c = Make("latepage", files: 4); File.WriteAllText(Path.Combine(Of(c, "inbox"), "new.pdf"), "x"); Check(Until(() => c.Store.Items.Count == 5 && c.Floats.Count == 0, 9000), "a new PDF"); var p = Open(c); var i = p.Wall.Items[0]; p.Wall.Point(i, false); Pump(60); Button path = In<Button>(p, "Path"), pick = In<Button>(p, "Pick"); var r = p.Wall.SpotOf(i); Check(r.Width > 200 && r.Height > 120 && Canvas.GetLeft(path) > r.Left + 100, "on a bare cover the buttons stand at its right");
        foreach (var (w, h, on) in new[] { (140, 198, true), (200, 112, false) })
        {
            typeof(Item).GetProperty("Page").SetValue(i, Pic(5, w, h)); typeof(Item).GetMethod("Changed", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(i, new object[] { "Page" }); Pump(60); var leaf = Covers.Leaf(i.Page, r); Rect ring = new(Canvas.GetLeft(pick) + 7, Canvas.GetTop(pick) + 7, 22, 22), pill = new(Canvas.GetLeft(path), Canvas.GetTop(path), path.ActualWidth, path.ActualHeight);
            Check(pill.Left == r.Left + 9 && !pill.IntersectsWith(leaf), $"once the page of {w} x {h} is there, the pill is beside it: {pill}, {leaf}"); Check(on ? leaf.Contains(ring) && pick.Tag == null : !leaf.IntersectsWith(ring) && r.Contains(ring) && pick.Tag as string == "cover", $"the ring is {(on ? "on it" : "clear of it")}: {ring}");
        }
        p.Dismiss(); Until(() => !p.IsVisible, 1500);
    }

    static void TestPages()
    {
        (Drawing Page, double High) Page(Sheet s) => Pages.Whole(s, "md", 400, 500, 1); var one = new Sheet(); one.Lines.Add((Set.Title, "Hello")); var few = Page(one).High; Tests.Check(few is >= 96 and < 140, "a short page is small: " + few);
        var all = new Sheet(); foreach (Set set in Enum.GetValues(typeof(Set))) for (var n = 0; n < 8; n++) all.Lines.Add((set, "    " + string.Join(" ", Enumerable.Repeat("words", 40)))); Tests.Same(Page(all).High, 500.0, "a long one stops where the screen does");
        Tests.Check(Page(new Sheet { Rows = new() { new[] { "a", "b" }, new string[0], new[] { "", "1", "2", "3", "4", "5" } } }).High >= 96, "a table with holes"); Tests.Check(Page(new Sheet { Rows = new() { new string[0] } }).High >= 96, "a table with nothing"); Tests.Check(Page(null).High > 140, "nothing to read: the icon alone");
    }

    static void TestPreviewOfDocuments()
    {
        var c = Make("preview", files: 3); var inbox = Of(c, "inbox"); File.WriteAllText(Path.Combine(inbox, "read me.md"), "# Hello\r\n\r\nA few words.\r\n\r\n- one\r\n- two\r\n"); Check(Until(() => c.Store.Items.Count == 4, 4000), "a new document arrives"); File.WriteAllText(Path.Combine(inbox, "last.txt"), "x");
        Check(Until(() => c.Store.Items[0].FileName == "last.txt", 4000), "then another"); Directory.CreateDirectory(Path.Combine(inbox, "sub")); c.Store.Add(new[] { (Path.Combine(inbox, "sub"), ItemKind.Drop, DateTime.UtcNow.AddMinutes(-30)) }, false); foreach (var f in c.Floats.ToList()) f.Leave(false); Pump(300);
        var p = Open(c); var loupe = (LoupeWindow)typeof(PanelWindow).GetField("loupe", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p); string Said() => ((TextBlock)((FrameworkElement)loupe.Content).FindName("Caption")).Text; Item N(string n) => p.Wall.Items.First(i => i.FileName == n);
        p.Wall.Point(N("read me.md"), false); Check(Until(() => loupe.IsVisible, 2500) && Said() == "read me.md", "resting on a document shows its beginning"); p.Wall.Point(N("file-1.pdf"), false); Pump(1500); Check(!loupe.IsVisible, "nothing opens for one that cannot be read");
        p.Wall.Point(N("file-1.pdf"), true); Key_(p, Key.Space); Check(Until(() => loupe.IsVisible, 1500) && Said() == "file-1.pdf", "but Space always answers"); p.Wall.Point(N("sub"), true); Key_(p, Key.Space); Pump(60); Key_(p, Key.Space); Check(Until(() => loupe.IsVisible, 1500) && Said() == "sub", "even for a folder");
        var item = N("read me.md"); item.NeedSheet(); Check(Until(() => item.Sheet != null, 1500) && item.Sheet.Lines[0].Text == "Hello", "read once"); File.WriteAllText(item.Path, "# Changed\r\n"); Check(Until(() => item.Sheet?.Lines[0].Text == "Changed", 5000), "and again when it changes");
    }

    static void TestAltF4()
    {
        var c = Make("altf4", files: 3); for (var n = 0; n < 2; n++) { var p = Open(c); var g = new GUI { Size = System.Runtime.InteropServices.Marshal.SizeOf<GUI>() }; GetGUIThreadInfo(Native.GetCurrentThreadId(), ref g); var sent = Native.PostMessageW(p.Handle, 0x112, new IntPtr(0xF060), IntPtr.Zero); Check(Until(() => !p.IsOpen, 1500), $"Alt+F4 closes the panel (sent {sent}, window {p.Handle}, alive {Native.IsWindow(p.Handle)}, flags {g.Flags}, mouse kept by {g.Capture} {Native.ClassOf(g.Capture)}, wpf {Mouse.Captured}, active {g.Active}, focus {g.Focus})"); Pump(200); } Check(Open(c).IsOpen, "and it can be opened again");
    }

    static void TestShots()
    {
        var c = Make("shots"); string ours = Of(c, "shots"), win = Of(c, "windows"); string[] Ours() => Directory.Exists(ours) ? Directory.GetFiles(ours) : new string[0]; void Copied(BitmapSource s) { var x = Shot(s); Task.Run(() => Call(c, "OnPicture", x)).Wait(3000); }
        var a = Pic(1); Copied(a); Check(Until(() => c.Store.Items.Count == 1, 2000) && Ours().Length == 1, "a captured picture becomes a file"); Check(c.Store.Latest.HasPicture && c.Store.Latest.PixelWide == 320, "with its picture at once"); Check(c.Floats.Count == 1, "and floats"); Copied(a); Pump(150); Check(Ours().Length == 1 && c.Store.Items.Count == 1, "the same one twice in a row counts once");
        File.WriteAllBytes(Path.Combine(win, "Screenshot 1.png"), Dib.ToPng(a)); Pump(1100); Check(c.Store.Items.Count == 1 && c.Store.Latest.Path.StartsWith(ours), "Windows saving it too adds nothing"); Check(Ours().Length == 1 && Directory.GetFiles(win).Length == 1, "and nobody deletes anything");
        Copied(Pic(2)); File.WriteAllBytes(Path.Combine(win, "Screenshot 2.png"), Dib.ToPng(Pic(3))); Check(Until(() => c.Store.Items.Count == 3, 3000), "two different pictures of the same size stay two: " + c.Store.Items.Count); Check(Ours().Length == 2 && Directory.GetFiles(win).Length == 2, "all the files are still there");
        var hand = c.InHand; Check(hand?.Paths[0] == c.Store.Latest.Path, "the chip hands over the latest"); var renamed = Path.Combine(win, "renamed.png"); File.Move(c.Store.Latest.Path, renamed); Check(Until(() => c.InHand?.Paths[0] == renamed, 2500), "and follows it when it is renamed: " + c.InHand?.Paths[0]);
    }

    static void TestShotsInWatchedFolder()
    {
        // The user picked the Screenshots folder of Windows as the place for ours: a very natural choice.
        var c = Make("same", s => { }); var win = Of(c, "windows"); c.Settings.ScreenshotFolder = win; c.Apply(); for (var n = 0; n < 2; n++) { var x = Shot(Pic(10 + n)); Task.Run(() => Call(c, "OnPicture", x)).Wait(3000); Pump(1000); } Check(Directory.GetFiles(win).Length == 2 && c.Store.Items.Count == 2 && c.Store.Items.All(i => i.Exists), $"each one is kept, once: {Directory.GetFiles(win).Length} files, {c.Store.Items.Count} in the list");
        c.Pause(TimeSpan.FromHours(1)); File.WriteAllText(Path.Combine(Of(c, "inbox"), "secret.txt"), "x"); File.WriteAllBytes(Path.Combine(win, "secret.png"), Dib.ToPng(Pic(30))); Pump(1100); Check(c.Store.Items.Count == 2, "nothing comes in while paused"); c.Pause(TimeSpan.Zero); File.WriteAllText(Path.Combine(Of(c, "inbox"), "later.txt"), "x"); Check(Until(() => c.Store.Items.Count == 3, 3000), "and it works again after");
    }

    static void TestShotsFolderGone()
    {
        // No drive with that letter: the capture goes to the usual place, which here is replaced to stay out of the user's home.
        var c = Make("nodisk"); var letter = "QZYXW".First(l => !Directory.Exists(l + ":\\")); c.Settings.ScreenshotFolder = letter + @":\shots"; var saved = Core.SaveShot(Path.Combine(Of(c, "x"), "a", "b"), new byte[] { 1, 2 }, DateTime.Now); Check(File.Exists(saved), "folders are made when needed");
        var threw = false; try { Core.SaveShot(letter + @":\shots", new byte[] { 1 }, DateTime.Now); } catch (IOException) { threw = true; } Check(threw, "a missing drive is noticed, so the usual folder can take over"); c.Settings.ScreenshotFolder = "";
    }

    static void TestRemovedStaysRemoved()
    {
        var c = Make("seen", files: 5); var data = Path.GetDirectoryName(Log.Target); var gone = c.Store.Latest.Path; c.Store.Remove(new[] { c.Store.Latest }); c.Store.Save(); var again = new Core(data, "Pouch test seen 2"); again.Start(); cores.Add(again); Pump(500); Check(again.Store.Items.Count == 4 && again.Store.Find(gone) == null, "what was removed stays out after a restart"); again.Store.Remove(again.Store.Items.ToList()); again.Store.Save(); var third = new Core(data, "Pouch test seen 3"); third.Start(); cores.Add(third); Pump(500); Check(third.Store.Items.Count == 0, "even when everything was removed: " + third.Store.Items.Count);
        foreach (var w in new[] { c, again, third }) w.Dispose(); cores.Clear(); Pump(30); File.WriteAllText(Path.Combine(Of(c, "inbox"), "meanwhile.txt"), "x"); var fourth = new Core(data, "Pouch test seen 4"); fourth.Start(); cores.Add(fourth); Check(Until(() => fourth.Store.Find(Path.Combine(Of(c, "inbox"), "meanwhile.txt")) != null, 2000), "but what came while Pouch was away is there");
    }

    static void TestListGoesFarBack()
    {
        var c = Make("deep", files: 3); string inbox = Of(c, "inbox"), root = Path.GetDirectoryName(inbox); var three = c.Store.Items.Select(i => i.Path).ToList(); c.Dispose(); cores.Clear(); Pump(30);
        for (var n = 0; n < 400; n++) { var f = Path.Combine(inbox, $"old {n}.txt"); File.WriteAllText(f, "x"); var then = DateTime.UtcNow.AddDays(-20 - n); File.SetCreationTimeUtc(f, then); File.SetLastWriteTimeUtc(f, then); }
        Core On(string data, string list) { var d = Path.Combine(root, data); Directory.CreateDirectory(d); File.Copy(Path.Combine(root, "data", "settings.ini"), Path.Combine(d, "settings.ini"), true); if (list != null) File.WriteAllText(Path.Combine(d, "items.tsv"), list); var o = new Core(d, "Pouch test deep " + data); o.Start(); cores.Add(o); return o; }
        void Off(Core o) { o.Store.Save(); o.Dispose(); cores.Clear(); Pump(30); }
        // The longest time during which nothing else could happen: the first list must not freeze the first screen.
        var tick = Stopwatch.StartNew(); double worst = 0, last = 0; var beat = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(5) }; beat.Tick += (_, _) => { worst = Math.Max(worst, tick.Elapsed.TotalMilliseconds - last); last = tick.Elapsed.TotalMilliseconds; };
        var fresh = On("new", null); last = tick.Elapsed.TotalMilliseconds; beat.Start(); Check(Until(() => fresh.Store.Items.Count >= 300, 4000), $"a new list goes back a year when there are files: {fresh.Store.Items.Count}"); Pump(200); beat.Stop();
        Check(fresh.Store.Items.Count == 300 && fresh.Store.Items[0].Path == three[0] && fresh.Store.Items[299].FileName == "old 296.txt", "the newest 300, in order"); Check(worst < 250, $"without freezing the screen ({worst:0} ms)"); Off(fresh);
        // The list of an earlier Pouch: two files kept, one removed by the user, nothing older.
        string Line(string p) => "File\t" + File.GetLastWriteTimeUtc(p).Ticks + "\t0\t" + p + "\t0\t0\r\n"; var before = On("earlier", "#pouch\t" + DateTime.UtcNow.Ticks + "\r\n" + Line(three[0]) + Line(three[2]));
        Check(Until(() => before.Store.Items.Count >= 300, 4000) && before.Store.Find(Path.Combine(inbox, "old 0.txt")) != null, $"an earlier list gets its older files: {before.Store.Items.Count}"); Check(before.Store.Find(three[1]) == null, "but not what was removed from it");
        before.Store.Remove(before.Store.Items.Skip(2).ToList()); Off(before); var later = On("earlier", null); Pump(500); Check(later.Store.Items.Count == 2, $"only once: what is removed now stays out ({later.Store.Items.Count})"); Off(later);
    }

    static void TestDrivesAndLocks()
    {
        var d = Tests.Dir("locks"); var f = Path.Combine(d, "f.txt"); File.WriteAllText(f, "x"); var list = Path.Combine(d, "items.tsv"); var s = new Store(list, () => 50); s.Add(new[] { (f, ItemKind.File, DateTime.UtcNow) }, false); s.SetPinned(s.Latest, true); s.Save();
        var letter = "QZYXW".First(l => !Directory.Exists(l + ":\\")); Check(!Files.IsGone(letter + @":\a.txt", false), "an unplugged drive is not a deleted file"); Check(Files.IsGone(Path.Combine(d, "nope.txt"), true) && Files.IsGone(Path.Combine(d, "no", "nope.txt"), true), "a deleted one is"); Check(!Files.IsRemote(d) && Files.IsRemote(@"\\server\share\a.txt"), "knows a server from a disk");
        File.AppendAllText(list, "File\t" + DateTime.UtcNow.Ticks + "\t1\t" + letter + ":\\key.txt\r\n"); var r = new Store(list, () => 50); r.Load(); Check(r.Items.Count == 2, "a file on an unplugged key stays in the list");
        // Another program holds the file open for writing at the wrong moment.
        var ini = Path.Combine(d, "settings.ini"); new Settings { FirstRun = false, FloatSeconds = 9 }.Save(ini); using (var h = new FileStream(ini, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) Check(Settings.Load(ini).FloatSeconds == 9, "read while another program writes");
        using (var h = new FileStream(ini, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { var t = Stopwatch.StartNew(); var blind = Settings.Load(ini); Check(!blind.FirstRun && t.ElapsedMilliseconds < 3000, "locked: patient, then goes on without asking everything again"); blind.Save(ini); } Check(Settings.Load(ini).FloatSeconds == 9, "and what could not be read is not overwritten"); Log.Target = null;
        new Settings { FirstRun = false, FloatSeconds = 11 }.Save(ini); File.WriteAllBytes(ini, new byte[300]); Check(Settings.Load(ini).FloatSeconds == 9, "a file full of zeros falls back to the copy before: " + Settings.Load(ini).FloatSeconds); foreach (var bad in new[] { "\"C:\\my files\"", "  C:\\a  " }) Check(Files.CleanFolder(bad) is @"C:\my files" or @"C:\a", "tidies " + bad); Check(Files.CleanFolder("C:\\a|b<") == "", "refuses nonsense");
    }

    /// <summary>A backup or an antivirus reads the list just when it should be written.</summary>
    static void TestSavesOnceFree()
    {
        var c = Make("held", files: 4); var list = Path.Combine(Path.GetDirectoryName(Log.Target), "items.tsv"); Check(Until(() => File.Exists(list), 3000), "the list is on the disk"); var gone = Path.GetFileName(c.Store.Latest.Path);
        string Written() { using var r = new StreamReader(new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); return r.ReadToEnd(); } Check(Until(() => Written().Contains(gone), 3000), "with its latest file");
        using (new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.Read)) { c.Store.Remove(new[] { c.Store.Latest }); Pump(1300); Check(Written().Contains(gone), "it cannot be written while it is held"); } Check(Until(() => !Written().Contains(gone), 4000), "and is written soon after");
        Check(!File.Exists(Log.Target) || !File.ReadAllText(Log.Target).Contains("saving"), "one miss is not worth a line in the log");
    }

    static void TestPanelPlaces()
    {
        var c = Make("places", files: 12); var m = Native.MonitorAt(new(0, 0)); var a = m.Work; Home At(int x, bool top) => new(new Native.RECT(x, top ? a.Top - 48 : a.Bottom, x + 56, top ? a.Top : a.Bottom + 48), m, Native.ScaleAt(new(0, 0)));
        foreach (var top in new[] { false, true }) foreach (var x in new[] { a.Left, a.Left + 300, a.Right - 60 }) { c.Panel.Open(At(x, top), false); Pump(40); var r = c.Panel.Card; Check(r.Left >= a.Left && r.Right <= a.Right && r.Top >= a.Top && r.Bottom <= a.Bottom && r.Height > 300, $"inside the screen from {x}{(top ? ", taskbar on top" : "")}: {r}"); Native.GetWindowRect(c.Panel.Handle, out var w); Check(top ? w.Top >= a.Top : w.Bottom <= a.Bottom + 1, "its window never lies over the taskbar"); c.Panel.Dismiss(); Pump(170); }
        var small = new Native.MONITORINFO { Monitor = new(0, 0, 1093, 614), Work = new(0, 0, 1093, 566) }; c.Panel.Open(new Home(new(900, 566, 956, 614), small, 1), false); Pump(40); Check(c.Panel.Card.Top >= 0 && c.Panel.Card.Height <= 566, "fits a small laptop: " + c.Panel.Card); c.Panel.Dismiss(); Pump(170);
        // Two rows picked, then removed: the panel keeps its shape.
        var p = Open(c); p.Wall.Toggle(p.Wall.Items[0]); p.Wall.Toggle(p.Wall.Items[1]); Pump(260); Native.GetWindowRect(p.Handle, out var win); Check(p.Card.Top >= win.Top && p.Card.Bottom <= win.Bottom, "never taller than its window");
    }

    static void TestFloats()
    {
        var c = Make("floats", s => s.FloatSeconds = 2); var inbox = Of(c, "inbox"); File.WriteAllText(Path.Combine(inbox, "a.pdf"), "x"); Check(Until(() => c.Floats.Count == 1, 3000), "a download floats"); var f = c.Floats[0]; File.WriteAllText(Path.Combine(inbox, "b.pdf"), "x"); Check(Until(() => c.Floats.Any(x => x.Items.Count == 2), 3000), "the next one joins it on the same card"); f = c.Floats.Last();
        f.Hover(true); Pump(2600); Check(c.Floats.Contains(f), "it waits while the pointer is on it"); File.WriteAllText(Path.Combine(inbox, "c.pdf"), "x"); Check(Until(() => c.Floats.Count == 2, 3000), "and nothing takes its place meanwhile"); Check(!c.Floats[0].Card.Meets(c.Floats[1].Card), "the new one stands apart"); f.Hover(false); Check(Until(() => c.Floats.Count == 0, 7000), "then everyone goes home");
        var weak = Enumerable.Range(0, 5).Select(n => { File.WriteAllText(Path.Combine(inbox, $"w{n}.pdf"), "x"); Until(() => c.Floats.Count == 1, 3000); var r = new WeakReference(c.Floats.Last()); c.Floats.Last().Leave(false); Until(() => c.Floats.Count == 0, 2000); return r; }).ToList(); Pump(200); for (var n = 0; n < 3; n++) { GC.Collect(); GC.WaitForPendingFinalizers(); Pump(60); } Check(weak.Count(w => w.IsAlive) <= 1, $"closed cards leave the memory ({weak.Count(w => w.IsAlive)} of 5 left)");
    }

    static void TestSettingsCard()
    {
        var c = Make("card", files: 2); c.ShowSettings(); Pump(250); var w = Application.Current.Windows.OfType<SettingsWindow>().Single(); Check(w.IsVisible, "opens"); foreach (var id in new[] { "hover", "stay", "where", null }) { w.Fold(id ?? "where"); Pump(30); } w.Turn(true); Pump(60); w.Fold("path"); Pump(60);
        IEnumerable<DependencyObject> All(DependencyObject d) { yield return d; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) foreach (var x in All(VisualTreeHelper.GetChild(d, i))) yield return x; }
        foreach (var page in new[] { true, false }) { w.Turn(page); Pump(60); foreach (var b in All((DependencyObject)w.Content).Where(x => x is ButtonBase).Cast<ButtonBase>()) { var name = new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(b).GetName(); if (string.IsNullOrEmpty(name)) name = System.Windows.Automation.AutomationProperties.GetName(b); if (string.IsNullOrEmpty(name)) name = b.Content as string; Check(!string.IsNullOrEmpty(name), "every control has a name for screen readers"); } }
        // The folder dialog opened on an existing folder used to bring the whole program down.
        var closer = new Thread(() => { for (var n = 0; n < 200; n++) { Thread.Sleep(30); var h = Native.FindWindowW("#32770", "Choose a folder"); if (h != IntPtr.Zero) { Thread.Sleep(300); Native.PostMessageW(h, Native.WM_COMMAND, new IntPtr(2), IntPtr.Zero); return; } } }) { IsBackground = true }; closer.Start(); new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150), IsEnabled = true }.Tick += (t, _) => { ((DispatcherTimer)t).Stop(); c.OpenPanel(false); }; Check(Call(w, "Choose", Path.GetTempPath()) == null, "the folder dialog opens and can be cancelled"); Check(w.IsVisible, "and nothing closes the settings underneath, not even the shortcut"); c.Panel.Dismiss(); Pump(200); w.Close(); Pump(60); c.ShowSettings(); Pump(60); Check(Application.Current.Windows.OfType<SettingsWindow>().Any(x => x.IsVisible), "opens a second time"); foreach (var x in Application.Current.Windows.OfType<SettingsWindow>().ToList()) x.Close();
    }

    static void TestChipRoom()
    {
        // 150 pixels free: enough for the picture, not for a long name.
        var sized = new List<(int, bool)>(); var chip = new TaskbarChip("Shell_TrayWnd", _ => 696); bool? fits = null; var room = 0; chip.Fits += ok => fits = ok; chip.Room += r => room = r; Pixels Img(int w) => new() { W = w, H = 48, Data = Enumerable.Repeat(unchecked((int)0x80FF0000), w * 48).ToArray() }; chip.SetImage(Img(56), 56); Check(Until(() => chip.ScreenRect.Width == 56, 3000), "there"); var at = chip.ScreenRect; Check(Until(() => room > 0, 1000) && room < 200, "knows the room it has: " + room);
        chip.SetImage(Img(room), 56); Check(Until(() => chip.ScreenRect.Width == room, 1500), "grows into it"); Check(chip.ScreenRect.Right == at.Right && fits == true, "without moving its right edge nor disappearing"); chip.SetImage(Img(56), 56); Pump(200); Check(chip.ScreenRect.Width == 56, "and shrinks back"); Native.SetWindowPos(bar.Handle, IntPtr.Zero, 0, 0, 60, 700, 4); chip.Recheck(); Check(Until(() => fits == false && chip.ScreenRect.Width == 0, 3000), "a vertical taskbar has no place for it"); Native.SetWindowPos(bar.Handle, IntPtr.Zero, 0, 700, 1000, 48, 4); chip.Recheck(); Check(Until(() => fits == true && chip.ScreenRect.Width == 56, 4000), "and it comes back"); chip.Dispose(); Pump(100);
        var view = new ChipView((_, _) => { }); view.SetHost(48, 96); view.SetRoom(90); view.Say("a very long name indeed", 5); Pump(400); Check(view.Render().PixelWidth == 56, "no room for words: it only nods"); view.SetRoom(190); view.Say("a very long name indeed", 5); Pump(400); Check(view.Render().PixelWidth is > 100 and <= 190, "some room: the name is shortened to fit " + view.Render().PixelWidth);
    }

    static void TestBin()
    {
        // Only asks what Windows would do, and refuses. Nothing goes to the real Recycle Bin.
        var f = Path.Combine(Tests.Dir("bin"), "local.txt"); File.WriteAllText(f, "x"); uint local = 0, share = 0; Bin.Send(new[] { f }, x => { local = x; return false; }); Check((local & 0x80) != 0 && File.Exists(f), $"a local file can be recycled (0x{local:X})"); var far = @"\\localhost\" + f[0] + "$" + f.Substring(2); if (!File.Exists(far)) { Console.WriteLine("  (no local share here, second half skipped)"); return; } Bin.Send(new[] { far }, x => { share = x; return false; }); Check((share & 0x80) == 0 && File.Exists(f), $"on a share it would be erased for good (0x{share:X})"); Bin.Send(new[] { far }); Check(File.Exists(f), "so Pouch refuses, and the file is still there");
    }
}
