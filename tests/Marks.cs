using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>Boxes on a picture: what is drawn in it, and the file it becomes.</summary>
static class MarkTests
{
    static void Check(bool ok, string what) => Tests.Check(ok, what); static void Same<T>(T got, T want, string what) => Tests.Same(got, want, what);

    /// <summary>A plain picture of one colour.</summary>
    static BitmapSource Flat(int w, int h, uint argb, double dpi = 96) { var p = new uint[w * h]; for (var i = 0; i < p.Length; i++) p[i] = argb; var s = BitmapSource.Create(w, h, dpi, dpi, PixelFormats.Bgra32, null, p, w * 4); s.Freeze(); return s; }
    static uint[] Dots(BitmapSource s) { var c = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0); var p = new uint[c.PixelWidth * c.PixelHeight]; c.CopyPixels(p, c.PixelWidth * 4, 0); return p; }
    static bool Red(uint p) => (p >> 16 & 255) > 230 && (p >> 8 & 255) < 110 && (p & 255) < 110; static bool White(uint p) => (p & 0xFFFFFF) > 0xF0F0F0 && (p & 255) > 0xE0;
    static BitmapSource Paint(BitmapSource s, params Rect[] boxes) => Marks.Paint(s, boxes, Marks.Numbers(boxes, new(s.PixelWidth, s.PixelHeight)), s.DpiX, s.DpiY);

    static void TestMarkLines()
    {
        foreach (var (w, h, line, rim) in new[] { (400, 300, 3, 1), (2000, 1400, 6, 2), (3000, 5000, 15, 5) })
        {
            var from = Flat(w, h, 0xFF102030, 144); var box = Marks.Box(new(w * 0.3, h * 0.3), new(w * 0.7, h * 0.6), new(w, h)); var made = Paint(from, box); var p = Dots(made); Check(made.PixelWidth == w && made.PixelHeight == h && Math.Abs(made.DpiX - 144) < 0.01, "the size and the dpi stay");
            var y = (int)(box.Y + box.Height / 2); var across = Enumerable.Range(0, (int)(box.X + box.Width / 2)).Select(x => p[y * w + x]).ToList(); int red = across.Count(Red), white = across.Count(White), first = across.FindIndex(Red), left = across.FindIndex(White);
            Check(Math.Abs(red - line) <= 1, $"{w} x {h}: a line of {line} pixels, got {red}"); Check(Math.Abs(white - rim) <= 1 && white > 0 && left < first && across.FindLastIndex(White) < first, $"and a white one of {rim} outside, got {white}"); Check(p[y * w + (int)(box.X + box.Width / 2)] == 0xFF102030, "nothing in the middle");
            var x0 = (int)(box.X + box.Width / 2); Check(Math.Abs(Enumerable.Range(0, y).Count(n => Red(p[n * w + x0])) - line) <= 1, "the same above"); Check(!Red(p[(int)box.Y * w + (int)box.X]) && !White(p[(int)box.Y * w + (int)box.X]), "the corners are round");
            var out_ = Rect.Inflate(box, line, line); Check(Enumerable.Range(0, h).All(n => Enumerable.Range(0, w).Where(m => !out_.Contains(m, n)).All(m => p[n * w + m] == 0xFF102030)), "and nothing changes anywhere else");
        }
        // As Claude will see it.
        var big = Flat(5120, 1440, 0xFFFFFFFF); var one = Marks.Box(new(1000, 300), new(2400, 900), new(5120, 1440)); var small = new TransformedBitmap(Paint(big, one), new ScaleTransform(1568 / 5120.0, 1568 / 5120.0)); var s = Dots(small); var row = (int)(600 * 1568 / 5120.0); Check(Enumerable.Range(0, 400).Count(x => Red(s[row * small.PixelWidth + x])) >= 3, "still there once shrunk to 1568 pixels");
    }

    static void TestMarkNumbers()
    {
        const int W = 1600, H = 1000; var of = new Size(W, H); var from = Flat(W, H, 0xFF204060); Rect a = Marks.Box(new(300, 300), new(700, 600), of), b = Marks.Box(new(-50, -50), new(400, 200), of), c = Marks.Box(new(1500, 900), new(9000, 9000), of);
        Check(b.X >= 2 && b.Y >= 2 && c.Right <= W - 2 && c.Bottom <= H - 2, "a box stays in the picture"); int Inside(uint[] p, Rect box, Func<uint, bool> what) { var at = Marks.Corner(box, of); var r = Marks.Disc(of) / 2 - 1; return Enumerable.Range(0, W * H).Count(i => (i % W + 0.5 - at.X) * (i % W + 0.5 - at.X) + (i / W + 0.5 - at.Y) * (i / W + 0.5 - at.Y) < r * r && what(p[i])); }
        var alone = Dots(Paint(from, a)); Check(Inside(alone, a, _ => true) > 600 && Inside(alone, a, Red) < Inside(alone, a, _ => true) / 2, "alone, a box has no number"); var all = Dots(Paint(from, a, b, c)); var signs = new List<int>();
        foreach (var box in new[] { a, b, c }) { var at = Marks.Corner(box, of); var room = Marks.Disc(of) / 2 + Marks.Rim(of) - 0.01; Check(at.X >= room && at.Y >= room && at.X <= W - room && at.Y <= H - room, "the disc is whole in the picture"); int every = Inside(all, box, _ => true), red = Inside(all, box, Red), white = Inside(all, box, White); signs.Add(white); Check(red > every / 2 && white > every / 60, $"a red disc with a white number: {red} red and {white} white of {every}"); }
        Check(signs.Distinct().Count() == 3, "three different ones: " + string.Join(", ", signs)); Same(Marks.Numbers(Enumerable.Repeat(a, 12).ToList(), of).Count, 12, "as many as one wants");
    }

    static void TestMarkFileAndScreenAgree()
    {
        const int W = 900, H = 700; var of = new Size(W, H); var from = Flat(W, H, 0xFF87A050); var boxes = new[] { Marks.Box(new(100, 100), new(500, 400), of), Marks.Box(new(600, 80), new(640, 640), of), Marks.Box(new(0, 500), new(300, 520), of) };
        var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawImage(from, new Rect(0, 0, W, H)); Marks.Draw(dc, boxes, of); } var r = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32); r.Render(v); uint[] x = Dots(r), y = Dots(Paint(from, boxes));
        int Far(uint p, uint q) => new[] { 0, 8, 16 }.Max(s => Math.Abs((int)(p >> s & 255) - (int)(q >> s & 255))); var off = Enumerable.Range(0, W * H).Count(i => Far(x[i], y[i]) > 48); Check(off < 60, $"what is saved is what was seen, but for {off} pixels at the edges");
    }

    static void TestMarkKeepsTransparency()
    {
        var made = Paint(Flat(300, 200, 0x40FF8000), Marks.Box(new(50, 50), new(250, 150), new(300, 200))); var p = Dots(made); Same(made.Format, PixelFormats.Bgra32, "transparent"); Same(p[0], 0x40FF8000u, "as it was"); Check(Red(p[100 * 300 + 50]) && p[100 * 300 + 50] >> 24 == 255, "and the line is solid"); Same(Paint(Flat(300, 200, 0xFF000000), new Rect(50, 50, 99, 99)).Format, PixelFormats.Bgr32, "a solid picture stays solid");
        var back = Pictures.FromPng(Dib.ToPng(made)); Check(back.PixelWidth == 300 && Dots(back).SequenceEqual(p), "also in the file");
    }

    static void TestMarkBoxes()
    {
        var of = new Size(1000, 800); var any = Marks.Box(new(300, 400), new(100, 200), of); Check(any.Width == 200 && any.Height == 200 && Math.Abs(any.X - 100) < 1 && Math.Abs(any.Y - 200) < 1, "drawn from any corner: " + any); var thin = Marks.Box(new(100, 300), new(600, 302), of); Check(thin.Height >= 12 && Math.Abs(thin.Y + thin.Height / 2 - 301) <= 1 && thin.Width == 500, "never a mere line: " + thin); var edge = Marks.Box(new(100, 799), new(600, 800), of); Check(edge.Height >= 11 && edge.Bottom < 800, "nor at the edge: " + edge);
        foreach (var n in new[] { 1, 5, 9, 30 }) { var tiny = Marks.Box(new(0, 0), new(n, n), new(n, n)); Check(tiny.Width >= 0 && Paint(Flat(n, n, 0xFF808080), tiny, tiny).PixelWidth == n, "a picture of " + n); }
    }

    static void TestMarkFile()
    {
        var d = Tests.Dir("marks"); string At(string n) => Path.Combine(d, n); Same(Marks.Free(d, @"C:\x\Été 1.jpeg"), At("Été 1-marked.png"), "named after the original"); File.WriteAllText(At("a-marked.png"), "x"); Same(Marks.Free(d, "a.png"), At("a-marked-2.png"), "another time"); File.WriteAllText(At("a-marked-2.png"), "x"); Same(Marks.Free(d, "a.png"), At("a-marked-3.png"), "and another"); Same(Marks.Free(d, "a-marked-2.png"), At("a-marked-3.png"), "a marked one that is marked again"); Check(Marks.Free(d, new string('n', 240) + ".png").Length - d.Length < 200, "a very long name");
        var f = At("w.png"); Marks.Write(f, new byte[] { 1 }); Marks.Write(f, new byte[] { 2, 2 }); Check(File.ReadAllBytes(f).Length == 2 && Directory.GetFiles(d, "w*").Length == 1, "replaced, and nothing left beside it"); using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) Marks.Write(f, new byte[3]); Same(new FileInfo(f).Length, 3L, "also while someone reads it");
        // A program that shares nothing, for a moment.
        var held = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read); Task.Delay(250).ContinueWith(_ => held.Dispose()); Marks.Write(f, new byte[4]); Same(new FileInfo(f).Length, 4L, "or keeps it to itself for an instant"); Marks.Erase(f); Check(!File.Exists(f), "taken away"); Marks.Erase(f);
        var failed = false; try { Marks.Write(Path.Combine(d, "nowhere", "x.png"), new byte[1]); } catch (IOException) { failed = true; } Check(failed, "it says when it could not");
    }
}

/// <summary>The same on the real window.</summary>
static partial class Hands
{
    /// <summary>Goes from one point of the picture to another with the button down. In parts of it. "held" happens before the button is up again.</summary>
    static void Sweep(MarkWindow w, double x0, double y0, double x1, double y1, Action held = null)
    {
        Native.GetWindowRect(w.Handle, out var o); var p = w.Picture; (int X, int Y) At(double t) => ((int)(p.Left - o.Left + p.Width * (x0 + (x1 - x0) * t)), (int)(p.Top - o.Top + p.Height * (y0 + (y1 - y0) * t))); IntPtr L((int X, int Y) a) => new(a.Y << 16 | a.X & 0xFFFF); var from = At(0); Hovering(w, from.X, from.Y);
        System.Windows.Interop.HwndSourceHook stay = (IntPtr _, int m, IntPtr _, IntPtr _, ref bool done) => { done |= m == 0x2A3; return IntPtr.Zero; }; var source = System.Windows.Interop.HwndSource.FromHwnd(w.Handle); source.AddHook(stay); var keys = new byte[256]; GetKeyboardState(keys); keys[1] = 0x80; SetKeyboardState(keys);
        void Say(uint m, double t) { var a = At(t); Hovering(w, a.X, a.Y); Native.PostMessageW(w.Handle, m, new IntPtr(1), L(a)); Pump(25); } Say(Native.WM_LBUTTONDOWN, 0); for (var n = 1; n <= 5; n++) Say(Native.WM_MOUSEMOVE, n / 5.0); held?.Invoke(); Native.PostMessageW(w.Handle, Native.WM_LBUTTONUP, IntPtr.Zero, L(At(1))); Pump(25); keys[1] = 0; SetKeyboardState(keys); if (!source.IsDisposed) source.RemoveHook(stay); Pump(30);
    }
    static void MarkKey(Window w, Key k, bool ctrl = false, bool shift = false)
    {
        var s = new byte[256]; GetKeyboardState(s); s[0x11] = s[0xA2] = (byte)(ctrl ? 0x80 : 0); s[0x10] = s[0xA0] = (byte)(shift ? 0x80 : 0); SetKeyboardState(s); try { w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), Environment.TickCount, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); } finally { s[0x10] = s[0x11] = s[0xA0] = s[0xA2] = 0; SetKeyboardState(s); }
    }
    static string Given => clip.Data.TryGetValue(Formats.Files, out var f) ? string.Join("|", ClipRules.Paths(f)) : "";
    static MarkWindow Marker(Core c) { Check(Until(() => c.Marker is { } m && Secret<Marking>(m, "mark").Whole != null && m.IsVisible && !Cloaked(m), 6000), "the picture opens large"); return c.Marker; }
    static string Said(MarkWindow w) => In<Grid>(w, "Done").IsVisible ? In<TextBlock>(w, "Said").Text : "";

    static void TestMarkFromTheCard() => AtThePocket("mark", s => s.FloatSeconds = 2, 4, (c, to, over) =>
    {
        var card = PullOut(c, to, over); Pump(500); var i = card.Items[0]; var spot = In<Button>(card, "Spot"); Check(spot.Visibility == Visibility.Visible, "a card with a picture has the button"); var before = File.ReadAllBytes(i.Path); int count = c.Store.Items.Count; Click(spot); var w = Marker(c); Check(card.Leaving, "the card leaves it the place");
        var dim = Secret<Dim>(w, "dim"); Native.GetWindowRect(dim.Handle, out var all); var screen = Native.MonitorAt(card.Card.Centre).Monitor; Check(all.Left == screen.Left && all.Bottom == screen.Bottom && Native.IsWindowVisible(dim.Handle), "the rest of that screen is dimmed"); Check(w.Picture.Width == 640 && w.Picture.Height == 400, "a small picture is twice as large: " + w.Picture); Pump(300);
        to(new(5, 5)); over(Native.WM_MOUSELEAVE); clip.Data.Clear(); Sweep(w, 0.5, 0.5, 0.505, 0.505); Pump(150); Check(w.All.Count == 0 && clip.Data.Count == 0 && !w.Leaving, "a press does nothing");
        Sweep(w, 0.2, 0.2, 0.6, 0.5); Check(w.All.Count == 1 && Math.Abs(w.All[0].X - 64) <= 2 && Math.Abs(w.All[0].Right - 192) <= 2 && Math.Abs(w.All[0].Bottom - 100) <= 2, "a drag makes a box where the hand went: " + (w.All.Count > 0 ? w.All[0].ToString() : "none")); var file = Path.Combine(c.ShotsFolder, Path.GetFileNameWithoutExtension(i.Path) + "-marked.png");
        Check(Until(() => Given == file, 4000), "on release the marked picture is copied already: " + Given); Check(clip.Has(Formats.Png) && clip.Has(Formats.Dib), "with its pixels"); Check(Until(() => Said(w) == "Copied", 1000) && In<Button>(w, "Undo").IsVisible, "and it says so"); var one = File.ReadAllBytes(file); Check(Pictures.Measure(file) is (320, 200) && !one.SequenceEqual(before) && File.ReadAllBytes(i.Path).SequenceEqual(before), "in a file of its own, the original is untouched");
        Check(c.Store.Items.Count == count + 1 && c.Store.Latest.Path == file && c.Store.Latest.HasPicture, "the newest of the list"); Sweep(w, 0.65, 0.6, 0.95, 0.95); Check(w.All.Count == 2 && Until(() => !File.ReadAllBytes(file).SequenceEqual(one), 4000), "a second box, in the same file"); Until(() => !Secret<bool>(w, "busy"), 3000); var two = File.ReadAllBytes(file); Check(clip.Data[Formats.Png].SequenceEqual(two) && Given == file, "copied again");
        MarkKey(w, Key.C, ctrl: true, shift: true); Check(Until(() => TextIn(clip) == PathText.Quote(file), 2000), "Ctrl+Shift+C gives its path"); MarkKey(w, Key.C, ctrl: true); Check(Until(() => Given == file, 2000), "Ctrl+C the picture"); Click(In<Button>(w, "Path")); Check(Until(() => TextIn(clip) == PathText.Quote(file), 2000) && Until(() => Said(w) == "Path copied", 1000), "and so does the button");
        MarkKey(w, Key.Z, ctrl: true); Check(w.All.Count == 1 && Until(() => Given == file && clip.Data.TryGetValue(Formats.Png, out var p) && p.SequenceEqual(one), 4000), "taken back, the first box alone is copied again"); Until(() => !Secret<bool>(w, "busy"), 2000); Click(In<Button>(w, "Undo")); Check(Until(() => Given == i.Path, 4000), "with none left it is the original: " + Given); Check(!File.Exists(file) && c.Store.Find(file) == null && c.Store.Items.Count == count, "and the marked file is gone"); Check(Until(() => !In<Button>(w, "Undo").IsVisible, 500), "nothing more to take back"); MarkKey(w, Key.Z, ctrl: true);
        Sweep(w, 0.1, 0.1, 0.5, 0.5); Check(Until(() => Given == file && File.Exists(file), 4000), "one more, under the same name"); Until(() => Said(w) == "Copied", 1000); var latest = c.Store.Latest; Pump(2600); Check(c.Store.Items.Count == count + 1 && c.Store.Latest == latest && c.Floats.Count == 0, "the folder does not bring it a second time, and no card comes");
        MarkKey(w, Key.Escape); Check(w.Leaving && Picture(w) && Native.GetWindowRect(dim.Handle, out _), "Esc closes, and the picture flies home"); Check(Until(() => c.Marker == null && !w.IsVisible && !Picture(w), 2000) && Shown(c) == latest && !Empty(c), "into the pocket"); Check(Until(() => !Native.IsWindow(dim.Handle), 1000), "nothing stays dimmed");
        // The clipboard history of Windows brings it back.
        var again = Pictures.Whole(file); var shot = Shot(again); Task.Run(() => Call(c, "OnPicture", shot)).Wait(3000); Pump(300); Check(c.Store.Items.Count == count + 1 && c.Store.Latest.Path == file, "it is known by its pixels too");
        // Another time.
        c.Spot(i, new(5, 5)); w = Marker(c); Pump(250); Sweep(w, 0.2, 0.2, 0.6, 0.5); Check(Until(() => Given.EndsWith("-marked-2.png"), 4000), "another time makes another file: " + Given); dim = Secret<Dim>(w, "dim"); Native.PostMessageW(dim.Handle, Native.WM_LBUTTONDOWN, new IntPtr(1), IntPtr.Zero); Check(Until(() => w.Leaving, 500) && Until(() => c.Marker == null, 2000), "a press outside closes");
        c.Spot(i, new(5, 5)); w = Marker(c); var held = clip.Sequence; MarkKey(w, Key.Enter); Check(w.Leaving && Until(() => c.Marker == null, 2000) && clip.Sequence == held && Directory.GetFiles(c.ShotsFolder).Length == 2, "without a box it closes, and nothing is made or copied");
    });

    static void TestMarkFromThePanel()
    {
        var c = Make("markpanel", files: 4); var p = Open(c); var pdf = p.Wall.Items.First(x => !x.IsImage); p.Wall.Point(pdf, false); MarkKey(p, Key.M, ctrl: true); Check(p.IsOpen && c.Marker == null && In<TextBlock>(p, "NoticeText").Text == "Point at one picture to mark it", "only pictures can be marked"); var i = p.Wall.Items.Last(x => x.IsImage); p.Wall.Point(i, false); MarkKey(p, Key.M, ctrl: true); Check(!p.IsOpen, "the panel leaves it the place"); var w = Marker(c); Pump(250);
        Sweep(w, 0.8, 0.9, 1.2, 1.4); Check(w.All.Count == 1 && w.All[0].Right < 320 && w.All[0].Bottom < 200, "a hand that goes out of the picture"); Check(Until(() => Given.EndsWith(Path.GetFileNameWithoutExtension(i.Path) + "-marked.png"), 4000), "what was pointed at: " + Given); var native = System.Windows.Interop.HwndSource.FromHwnd(w.Handle); Native.PostMessageW(w.Handle, Native.WM_DISPLAYCHANGE, IntPtr.Zero, IntPtr.Zero); Check(Until(() => w.Leaving, 800) && Until(() => c.Marker == null, 2000), "it closes when the screens change");
        string Heads(params Item[] of) { void No() { } return string.Join("|", Menus.Of(c, of, true, No, _ => { }, No, No, No, _ => { }, No, No, No).Items.OfType<MenuItem>().Select(x => x.Header + " " + x.InputGestureText)); } Check(Heads(i).Contains("Copy text Ctrl+T|Mark a spot Ctrl+M|"), "in the menu of a picture: " + Heads(i)); Check(!Heads(pdf).Contains("Mark") && !Heads(i, pdf).Contains("Mark"), "and of nothing else");
        var many = new FloatWindow(c, new[] { i, pdf }, null); Check(In<Button>(many, "Spot").Visibility == Visibility.Collapsed, "nor on a pile"); var doc = new FloatWindow(c, new[] { pdf }, null); Check(In<Button>(doc, "Spot").Visibility == Visibility.Collapsed, "nor on a document"); foreach (var f in new[] { many, doc }) f.Discard();
    }

    static void TestMarkByKeyboard()
    {
        var c = Make("markkeys", files: 1); c.Spot(c.Store.Items[0], new(5, 5)); var w = Marker(c); Pump(300); Sweep(w, 0.2, 0.2, 0.6, 0.5); Until(() => Said(w) == "Copied", 4000); var met = new HashSet<string>(); w.Focus(); for (var n = 0; n < 6; n++) { ((Keyboard.FocusedElement as UIElement) ?? w).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); if (Keyboard.FocusedElement is Button b) met.Add(b.Name); }
        Check(string.Join(" ", met.OrderBy(x => x)) == "Close Path Undo", "Tab reaches the three buttons: " + string.Join(" ", met)); Check(System.Windows.Automation.AutomationProperties.GetLiveSetting(In<TextBlock>(w, "Said")) == System.Windows.Automation.AutomationLiveSetting.Polite, "and what happened is told aloud");
        In<Button>(w, "Path").Focus(); MarkKey(w, Key.Enter); Check(!w.Leaving, "Enter belongs to the button that has the keyboard"); Click(In<Button>(w, "Path")); Check(!In<Button>(w, "Path").IsKeyboardFocused, "which lets go of it once pressed"); MarkKey(w, Key.Enter); Check(w.Leaving && Until(() => c.Marker == null, 2000), "then Enter closes");
    }

    static void TestMarkNotSaved()
    {
        // Where the folder should be, there is a file.
        var c = Make("marklost", files: 1); var usual = Core.DefaultShots; var root = Path.GetDirectoryName(Of(c, "x")); File.WriteAllText(Path.Combine(root, "wall"), "x"); Core.DefaultShots = Path.Combine(root, "wall"); var was = c.Settings.ScreenshotFolder; c.Settings.ScreenshotFolder = Path.Combine(root, "wall", "shots");
        try
        {
            c.Spot(c.Store.Items[0], new(5, 5)); var w = Marker(c); Pump(250); Sweep(w, 0.2, 0.2, 0.6, 0.5); Check(Until(() => Said(w) == "Copied, but not saved", 5000), "it says that it could not be saved: " + Said(w)); Check(clip.Has(Formats.Png) && clip.Has(Formats.Marker) && Given == "" && c.Store.Items.Count == 1, "the picture is on the clipboard all the same"); c.Settings.ScreenshotFolder = was;
            Click(In<Button>(w, "Path")); Check(Until(() => TextIn(clip)?.Contains("picture 0-marked.png") == true, 5000), "asking for its path tries again: " + TextIn(clip)); w.Leave(); Until(() => c.Marker == null, 2000);
        }
        finally { Core.DefaultShots = usual; c.Settings.ScreenshotFolder = was; File.Delete(Log.Target); }
    }

    /// <summary>What is saved waits until it is told to go on, as with a very large picture or a slow disk.</summary>
    static System.Threading.ManualResetEventSlim Stall(Core c)
    {
        var gate = new System.Threading.ManualResetEventSlim(); var line = typeof(Core).GetField("saving", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic); line.SetValue(c, ((Task)line.GetValue(c)).ContinueWith(_ => gate.Wait(20000), TaskScheduler.Default)); return gate;
    }
    static string Told(Core c) => Secret<string>(Secret<ChipView>(c, "face"), "text");

    static void TestMarkInAHurry() => AtThePocket("markhurry", s => s.FloatSeconds = 2, 4, (c, to, over) =>
    {
        var i = c.Store.Items.First(x => x.IsImage); string Made(string more = "") => Path.Combine(c.ShotsFolder, Path.GetFileNameWithoutExtension(i.Path) + "-marked" + more + ".png"); MarkWindow Go() { c.Spot(i, new(5, 5)); var m = Marker(c); Pump(200); return m; } void Gone(MarkWindow m) => Check(Until(() => c.Marker == null, 2000), "it closes");
        // The button was pressed twice: the second press falls on what is dark by then.
        c.Spot(i, new(5, 5)); var w = c.Marker; var dim = Secret<Dim>(w, "dim"); void Press() { Native.PostMessageW(dim.Handle, Native.WM_LBUTTONDOWN, new IntPtr(1), IntPtr.Zero); Pump(40); } Press(); Check(!w.Leaving, "a second press on the button does not close it"); Marker(c); Pump(700); Press(); Check(w.Leaving, "a press outside does"); Gone(w);
        // A flick: the button is up again before the pointer was seen on its way.
        w = Go(); { Native.GetWindowRect(w.Handle, out var o); var r = w.Picture; int X(double t) => (int)(r.Left - o.Left + r.Width * t); int Y(double t) => (int)(r.Top - o.Top + r.Height * t); var keys = new byte[256]; GetKeyboardState(keys); keys[1] = 0x80; SetKeyboardState(keys); Hovering(w, X(0.2), Y(0.2)); Native.PostMessageW(w.Handle, Native.WM_LBUTTONDOWN, new IntPtr(1), new IntPtr(Y(0.2) << 16 | X(0.2))); Pump(20); Hovering(w, X(0.6), Y(0.5)); Native.PostMessageW(w.Handle, Native.WM_LBUTTONUP, IntPtr.Zero, new IntPtr(Y(0.5) << 16 | X(0.6))); Pump(20); keys[1] = 0; SetKeyboardState(keys); Pump(60); }
        Check(w.All.Count == 1 && Math.Abs(w.All[0].Right - 192) <= 2, "a flick makes its box: " + (w.All.Count > 0 ? w.All[0].ToString() : "none")); Until(() => Given == Made(), 4000); MarkKey(w, Key.Escape); Gone(w);
        // Closed before it was made, and something else was copied since: that is what the user wants to paste.
        w = Go(); var gate = Stall(c); Sweep(w, 0.2, 0.2, 0.6, 0.5); MarkKey(w, Key.Escape); Gone(w); clip.Data = new() { [Formats.Text] = new byte[] { 65, 0, 0, 0 } }; clip.Sequence++; gate.Set(); Check(Until(() => c.Store.Find(Made("-2")) != null, 4000), "what was marked is in the list"); Pump(300); Check(TextIn(clip) == "A", "but does not take the place of what was copied since: " + Given); Check(Told(c) == "Not copied, you copied something else", "and it is said: " + Told(c));
        // Nothing else was copied: then it is, and so is the path that was asked for.
        w = Go(); gate = Stall(c); Sweep(w, 0.2, 0.2, 0.6, 0.5); MarkKey(w, Key.C, ctrl: true, shift: true); MarkKey(w, Key.Escape); Gone(w); gate.Set(); Check(Until(() => TextIn(clip) == PathText.Quote(Made("-3")), 4000), "closed at once, the path that was asked for still comes: " + TextIn(clip));
        // Two boxes in a row, the second before the first was copied: our own copies do not count as something else.
        w = Go(); gate = Stall(c); Sweep(w, 0.2, 0.2, 0.6, 0.5); Sweep(w, 0.3, 0.3, 0.8, 0.8); gate.Set(); Check(Until(() => Given == Made("-4"), 4000) && Until(() => Said(w) == "Copied", 1000), "two boxes in a row: " + Said(w)); Sweep(w, 0.1, 0.1, 0.3, 0.3); Sweep(w, 0.5, 0.1, 0.7, 0.3); MarkKey(w, Key.Z, ctrl: true); Sweep(w, 0.5, 0.5, 0.7, 0.9); Until(() => !Secret<bool>(w, "busy"), 4000); Check(Said(w) == "Copied" && w.All.Count == 4, "and more, as fast as the hand can: " + Said(w));
        // The clipboard is refused after it was closed: nobody would know.
        gate = Stall(c); Sweep(w, 0.2, 0.7, 0.4, 0.9); MarkKey(w, Key.Escape); Gone(w); clip.Busy = true; gate.Set(); Check(Until(() => Told(c) == "Clipboard is busy, try again", 4000), "a copy that failed is told, even once it is closed: " + Told(c)); clip.Busy = false;
    });

    static void TestMarkWhileTheRestGoesOn()
    {
        var c = Make("markrest", files: 1); var i = c.Store.Items[0]; c.Spot(i, new(5, 5)); var w = Marker(c); Pump(300);
        // Memory is not tidied up under the hand: that stops everything for a moment. It would be after two seconds, and twice in a row; the test before this one may do it a little earlier.
        Sweep(w, 0.2, 0.2, 0.6, 0.5, () => { c.Settle(); Pump(1700); var rounds = GC.CollectionCount(2); Pump(700); rounds = GC.CollectionCount(2) - rounds; Check(Mouse.Captured != null && rounds < 2, "no tidying up while the hand draws: " + rounds); });
        // Between two boxes it is, or each would add its whole pictures to those of the one before.
        Until(() => Said(w) == "Copied", 4000); var litter = Litter(); Check(Until(() => !litter.IsAlive, 6000) && c.Marker == w, "but once it rests, with the window still open"); MarkKey(w, Key.Z, ctrl: true); Until(() => !Secret<bool>(w, "busy"), 3000);
        // The file changed since it came into the list, and a box was drawn on the old one before that was known.
        ((List<Rect>)w.All).Add(new Rect(10, 10, 50, 50)); var mark = Secret<Marking>(w, "mark"); mark.Whole = null; Call(w, "Renew"); Check(Secret<bool>(w, "busy") && In<Button>(w, "Undo").IsVisible, "it waits for the picture"); Pump(500); Call(w, "Read", Pic(5, 500, 300), (96.0, 96.0), c.HomeAt(new(5, 5)), null); Pump(200); Check(w.All.Count == 0 && !Secret<bool>(w, "busy") && !In<Button>(w, "Undo").IsVisible && In<TextBlock>(w, "Hint").IsVisible, "with another picture it begins again"); Sweep(w, 0.2, 0.2, 0.6, 0.5); Check(Until(() => Said(w) == "Copied", 4000) && Pictures.Measure(Given) is (500, 300), "and works: " + Said(w));
        // The end of the program, with one more box on its way.
        var file = Given; var gate = Stall(c); Sweep(w, 0.5, 0.5, 0.9, 0.9); var one = File.ReadAllBytes(file); Task.Delay(200).ContinueWith(_ => gate.Set()); c.Dispose(); Pump(200); Check(!File.ReadAllBytes(file).SequenceEqual(one) && File.ReadAllText(Path.Combine(Of(c, "data"), "items.tsv")).Contains("-marked.png"), "the last box is saved before the end"); w.Leave(); Until(() => c.Marker == null, 1500);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference[] Marked(Core c)
    {
        c.Spot(c.Store.Items.First(i => i.IsImage), new(5, 5)); var w = Marker(c); Pump(300); Sweep(w, 0.2, 0.2, 0.6, 0.5); Check(Until(() => Said(w) == "Copied", 4000), "copied"); w.Leave(); Check(Until(() => c.Marker == null, 2000), "closed"); return new[] { new WeakReference(w), new WeakReference(Secret<Marking>(w, "mark").Whole) };
    }

    static void TestMarkLeavesNoWeight()
    {
        // The terminal remembers for hours what was copied, but not from where.
        var c = Make("markweight", files: 1); var left = Marked(c); Check(Until(() => left.All(r => !r.IsAlive), 9000), "closed, neither the window nor its picture stays in memory: " + left.Count(r => r.IsAlive)); Check(clip.Has(Formats.Files), "while the copy is still there");
    }

    /// <summary>What lands while a picture is marked goes straight into the pocket, and nothing is read ahead under the hand.</summary>
    static void TestMarkIsLeftInPeace() => Calmly("markpeace", (c, a, older) =>
    {
        var i = Comes(c, "page.png", "Boarding pass"); Until(() => c.Floats.Count == 1, 3000); c.Spot(i, new(5, 5)); var w = Marker(c); Until(() => c.Floats.Count == 0, 6000); time += 10; Check(a.Next(c.Around) is { Item: null, Wait: > 0 and <= 2 }, "nothing is read meanwhile: " + a.Next(c.Around));
        File.WriteAllText(Path.Combine(Of(c, "inbox"), "download.txt"), "x"); Check(Until(() => c.Store.Latest.FileName == "download.txt", 5000), "a download ends"); Pump(600); Check(c.Floats.Count == 0 && c.Marker == w, "no card comes over the picture"); Check(Until(() => Shown(c)?.FileName == "download.txt", 1500), "it is in the pocket");
        // What was marked counts as just arrived, on the battery too.
        plugged = false; Pump(200); Sweep(w, 0.2, 0.2, 0.6, 0.5); Check(Until(() => Said(w) == "Copied", 4000), "marked"); var made = c.Store.Latest; w.Leave(); Until(() => c.Marker == null, 2000); time += 5; a.Step(); Check(Until(() => made.Inside != null, 9000), "the marked picture is read a few seconds later, like all that is new");
    }, s => s.FloatFiles = true);

    /// <summary>A box as large as the screen allows, with one more around it: the most there is to paint at each move.</summary>
    static void TestMarkFollowsTheHand()
    {
        var c = Make("markpace"); File.WriteAllBytes(Path.Combine(Of(c, "inbox"), "wide.png"), Dib.ToPng(new TransformedBitmap(Pic(4, 384, 240), new ScaleTransform(10, 10)))); Check(Until(() => c.Store.Items.Count == 1 && c.Store.Latest.Thumb != null, 8000), "a picture of 3840 by 2400"); Until(() => c.Floats.Count == 0, 6000);
        var screen = new Native.RECT(0, 0, 1920, 1200); var w = new MarkWindow(c, c.Store.Latest); w.Open(new Home(default, new Native.MONITORINFO { Monitor = screen, Work = new(0, 0, 1920, 1152) }, 1), null, null); Check(Until(() => Secret<Marking>(w, "mark").Whole != null && w.IsVisible && !Cloaked(w), 6000), "it opens on a screen of 1920 by 1200"); Pump(700); var over = Secret<Boxes>(w, "boxes"); var of = over.Of; over.All.Add(Marks.Box(new(40, 40), new(of.Width - 40, of.Height - 40), of)); var used = Process.GetCurrentProcess().TotalProcessorTime; var at = new List<double>(); var clock = Stopwatch.StartNew(); var last = TimeSpan.MinValue; void Tick(object s, EventArgs e) { var t = ((RenderingEventArgs)e).RenderingTime; if (t == last) return; last = t; at.Add(clock.Elapsed.TotalMilliseconds); }
        var n = 0; var hand = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(8) }; hand.Tick += (_, _) => { if (++n > 90) return; over.Now = Marks.Box(new(100, 100), new(100 + (of.Width - 200) * n / 90, 100 + (of.Height - 200) * n / 90), of); over.InvalidateVisual(); }; CompositionTarget.Rendering += Tick; hand.Start(); Until(() => n > 90, 5000); hand.Stop(); CompositionTarget.Rendering -= Tick;
        var gaps = at.Zip(at.Skip(1), (a, b) => b - a).OrderBy(x => x).ToList(); Console.WriteLine($"    a box over {w.Picture.Width} x {w.Picture.Height}: {gaps.Count * 1000 / gaps.Sum():0} pictures a second, in the middle {gaps[gaps.Count / 2]:0} ms, at worst {gaps.Last():0} ms, {(Process.GetCurrentProcess().TotalProcessorTime - used).TotalMilliseconds:0} ms of processor in {clock.ElapsedMilliseconds}"); Check(gaps[gaps.Count / 2] < 45, "the box follows the hand"); over.All.Clear(); w.Leave(); Check(Until(() => !w.IsVisible, 2000), "and it closes");
    }

    static void TestMarkLargePicture()
    {
        var c = Make("marklarge"); var f = Path.Combine(Of(c, "inbox"), "huge.png"); var from = Pic(3, 400, 300); File.WriteAllBytes(f, Dib.ToPng(new TransformedBitmap(from, new ScaleTransform(20, 20)))); Check(Until(() => c.Store.Items.Count == 1 && c.Store.Latest.Thumb != null, 15000), "8000 by 6000 pixels"); Until(() => c.Floats.Count == 0, 6000);
        // The longest time the interface did not answer.
        double worst = 0; var clock = Stopwatch.StartNew(); double last = 0; var beat = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(10) }; beat.Tick += (_, _) => { var t = clock.Elapsed.TotalMilliseconds; worst = Math.Max(worst, t - last); last = t; };
        c.Spot(c.Store.Latest, new(5, 5)); Check(Until(() => c.Marker is { IsVisible: true } m && !Cloaked(m), 1500), "it opens before it is read"); var w = c.Marker; Pump(300); last = clock.Elapsed.TotalMilliseconds; beat.Start(); var asked = Stopwatch.StartNew(); Sweep(w, 0.2, 0.2, 0.6, 0.5); Check(w.All.Count == 1, "the box follows the hand"); Until(() => Said(w) == "Saving…", 3000); Check(Until(() => Given.EndsWith("huge-marked.png"), 30000), "and it is copied once it is made"); beat.Stop();
        Console.WriteLine($"    48 million pixels: copied after {asked.ElapsedMilliseconds} ms, the longest wait of the interface {worst:0} ms, {new FileInfo(Given).Length / 1048576.0:0.0} MB"); Check(worst < 400, $"the interface never waits: {worst:0} ms"); Check(Pictures.Measure(Given) is (8000, 6000), "at full size"); w.Leave(); Until(() => c.Marker == null, 2000);
    }
}
