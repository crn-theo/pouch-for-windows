using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>The boxes put on a picture to point at something. Every size is in pixels of the picture, so that the file and the screen agree.</summary>
static class Marks
{
    static readonly Color Red = Color.FromRgb(0xFF, 0x3B, 0x30); static readonly SolidColorBrush Ink = Solid(Red);
    static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Thick enough to be there still when Claude shrinks a large picture to 1568 pixels.</summary>
    public static double Line(Size of) => Math.Max(3, Math.Round(0.003 * Math.Max(of.Width, of.Height)));
    /// <summary>The white line outside, for red and dark pictures.</summary>
    public static double Rim(Size of) => Math.Round(Line(of) / 3);
    static double Round(Rect r, double line) => Math.Min(4 * line, Math.Min(r.Width, r.Height) / 3);
    /// <summary>How wide the disc of a number is, without its white line.</summary>
    public static double Disc(Size of) => Math.Max(24, 6.4 * Line(of));

    /// <summary>The box between two points: its lines fall on whole pixels, and it is never out of the picture nor too thin to be a box.</summary>
    public static Rect Box(Point a, Point b, Size of)
    {
        double line = Line(of), edge = line / 2 + Rim(of);
        (double From, double To) Span(double p, double q, double size)
        {
            double low = edge, high = Math.Max(edge, size - edge), least = Math.Min(4 * line, high - low), from = Math.Max(low, Math.Min(high, Math.Min(p, q))), to = Math.Max(low, Math.Min(high, Math.Max(p, q)));
            if (to - from < least) { from = Math.Max(low, Math.Min(high - least, (from + to - least) / 2)); to = from + least; } return (Whole(from), Whole(to));
        }
        double Whole(double v) => Math.Round(v - line / 2) + line / 2;
        var (x, X) = Span(a.X, b.X, of.Width); var (y, Y) = Span(a.Y, b.Y, of.Height); return new Rect(x, y, X - x, Y - y);
    }

    /// <summary>The middle of the disc: the top left corner of the box, or as close as the picture allows.</summary>
    public static Point Corner(Rect box, Size of)
    {
        var r = Disc(of) / 2 + Rim(of); double In(double v, double size) => size < 2 * r ? size / 2 : Math.Max(r, Math.Min(size - r, v)); return new(In(box.X, of.Width), In(box.Y, of.Height));
    }

    /// <summary>On the screen. Numbers come with the second box, and lie over every line.</summary>
    public static void Draw(DrawingContext dc, IReadOnlyList<Rect> boxes, Size of)
    {
        double line = Line(of), rim = Rim(of), wide = line / 2 + rim;
        foreach (var b in boxes)
        {
            // The white goes on under the red, so that nothing shows between the two.
            var round = Round(b, line); var white = Rect.Inflate(b, wide / 2, wide / 2); dc.DrawRoundedRectangle(null, new Pen(Brushes.White, wide), white, round + wide / 2, round + wide / 2); dc.DrawRoundedRectangle(null, new Pen(Ink, line), b, round, round);
        }
        if (boxes.Count > 1) for (var n = 0; n < boxes.Count; n++) Number(dc, n + 1, Corner(boxes[n], of), of);
    }

    static void Number(DrawingContext dc, int n, Point at, Size of)
    {
        double wide = Disc(of), rim = Rim(of); dc.DrawEllipse(Brushes.White, null, at, wide / 2 + rim, wide / 2 + rim); dc.DrawEllipse(Ink, null, at, wide / 2, wide / 2);
        // In the middle by what is drawn of it, not by the room its line takes.
        var sign = Look.Text(n.ToString(), wide * (n > 9 ? 0.5 : 0.62), Brushes.White, 1, true).BuildGeometry(new Point()); var b = sign.Bounds; dc.PushTransform(new TranslateTransform(at.X - b.X - b.Width / 2, at.Y - b.Y - b.Height / 2)); dc.DrawGeometry(Brushes.White, null, sign); dc.Pop();
    }

    /// <summary>The discs as small pictures with their place. They hold letters, which only the thread of the interface draws; what is long is left to "Paint".</summary>
    public static List<(int X, int Y, Pixels Of)> Numbers(IReadOnlyList<Rect> boxes, Size of)
    {
        var all = new List<(int, int, Pixels)>(); if (boxes.Count < 2) return all; var r = Disc(of) / 2 + Rim(of) + 1;
        for (var n = 0; n < boxes.Count; n++)
        {
            var at = Corner(boxes[n], of); int x = (int)Math.Floor(at.X - r), y = (int)Math.Floor(at.Y - r), side = (int)Math.Ceiling(2 * r) + 1; var v = new DrawingVisual(); using (var dc = v.RenderOpen()) Number(dc, n + 1, new(at.X - x, at.Y - y), of);
            var b = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32); b.Render(v); all.Add((x, y, Pixels.From(b)));
        }
        return all;
    }

    /// <summary>
    /// The same in the picture itself, on any thread and at any size: only the pixels under the lines are touched, one by one. Null when there is no memory for it.
    /// </summary>
    public static BitmapSource Paint(BitmapSource whole, IReadOnlyList<Rect> boxes, IReadOnlyList<(int X, int Y, Pixels Of)> numbers, double dpiX, double dpiY)
    {
        var c = new FormatConvertedBitmap(whole, PixelFormats.Bgra32, null, 0); int w = c.PixelWidth, h = c.PixelHeight, row = w * 4; var px = new byte[(long)row * h]; c.CopyPixels(px, row, 0);
        void Lay(int x, int y, double red, double green, double blue, double much)
        {
            var i = (long)y * row + x * 4; double under = px[i + 3] / 255.0 * (1 - much), all = much + under; if (much <= 0) return;
            px[i] = (byte)((blue * much + px[i] * under) / all + 0.5); px[i + 1] = (byte)((green * much + px[i + 1] * under) / all + 0.5); px[i + 2] = (byte)((red * much + px[i + 2] * under) / all + 0.5); px[i + 3] = (byte)(255 * all + 0.5);
        }
        var of = new Size(w, h); double line = Line(of), rim = Rim(of), reach = line / 2 + rim; static double Part(double d) => Math.Max(0, Math.Min(1, d));
        foreach (var b in boxes)
        {
            double round = Round(b, line), midX = b.X + b.Width / 2, midY = b.Y + b.Height / 2, halfX = b.Width / 2 - round, halfY = b.Height / 2 - round; int near = (int)Math.Ceiling(reach) + 1, deep = (int)Math.Ceiling(line / 2 + round) + 1;
            int x0 = Math.Max(0, (int)b.X - near), x1 = Math.Min(w, (int)Math.Ceiling(b.Right) + near), y0 = Math.Max(0, (int)b.Y - near), y1 = Math.Min(h, (int)Math.Ceiling(b.Bottom) + near);
            for (var y = y0; y < y1; y++)
            {
                // Between its corners a row only meets the two sides.
                var sides = y > b.Y + deep && y < b.Bottom - deep;
                for (var x = x0; x < x1; x++)
                {
                    if (sides && x == (int)b.X + deep) x = Math.Max(x, (int)b.Right - deep);
                    // How far from the middle of the line, outwards.
                    double qx = Math.Abs(x + 0.5 - midX) - halfX, qy = Math.Abs(y + 0.5 - midY) - halfY, ox = Math.Max(0, qx), oy = Math.Max(0, qy), d = Math.Min(Math.Max(qx, qy), 0) + Math.Sqrt(ox * ox + oy * oy) - round;
                    if (d > 0) Lay(x, y, 255, 255, 255, Part(reach - d + 0.5)); Lay(x, y, Red.R, Red.G, Red.B, Part(line / 2 - Math.Abs(d) + 0.5));
                }
            }
        }
        foreach (var (left, top, n) in numbers)
            for (var y = 0; y < n.H; y++) for (var x = 0; x < n.W; x++) if (left + x >= 0 && left + x < w && top + y >= 0 && top + y < h && (uint)n.Data[y * n.W + x] is var p && p >> 24 is > 0 and var a) Lay(left + x, top + y, (p >> 16 & 255) * 255.0 / a, (p >> 8 & 255) * 255.0 / a, (p & 255) * 255.0 / a, a / 255.0);
        var clear = false; for (long i = 3; i < px.LongLength && !clear; i += 4) clear = px[i] != 255; var s = BitmapSource.Create(w, h, dpiX, dpiY, clear ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, px, row); s.Freeze(); return s;
    }

    /// <summary>The picture at the very size it has on the screen: nothing is left to compute while a box is drawn over it.</summary>
    public static BitmapSource Fit(BitmapSource s, int w, int h) => Pictures.Own(new FormatConvertedBitmap(s.PixelWidth == w && s.PixelHeight == h ? s : new TransformedBitmap(s, new ScaleTransform((double)w / s.PixelWidth, (double)h / s.PixelHeight)), PixelFormats.Pbgra32, null, 0));

    public static (double X, double Y) Dpi(string path)
    {
        try { using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var f = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0]; return f.DpiX > 1 && f.DpiY > 1 ? (f.DpiX, f.DpiY) : (96, 96); }
        catch (Exception e) when (Pictures.IsDecodeError(e)) { return (96, 96); }
    }

    static readonly Regex Already = new(@"-marked(-\d+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>"shot-marked.png", then "shot-marked-2.png". A marked picture that is marked again does not say it twice.</summary>
    public static string Free(string folder, string original)
    {
        var name = Already.Replace(Path.GetFileNameWithoutExtension(original), ""); if (name.Length > 180) name = name.Substring(0, 180); name += "-marked"; var path = Path.Combine(folder, name + ".png");
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, name + "-" + i + ".png"); return path;
    }

    /// <summary>Beside its place first, then in it: whoever reads the file finds a whole picture, the old one or the new one.</summary>
    public static void Write(string path, byte[] png)
    {
        var tmp = path + ".tmp"; try { File.WriteAllBytes(tmp, png); Again(() => { if (File.Exists(path)) File.Replace(tmp, path, null, true); else File.Move(tmp, path); }); }
        catch { try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } throw; }
    }
    public static void Erase(string path) => Again(() => File.Delete(path));
    /// <summary>The program it was just given to may still be reading it.</summary>
    static void Again(Action go) { for (var tries = 0; ; tries++) try { go(); return; } catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 12) { Thread.Sleep(80); } }
}

/// <summary>A picture that is being marked, and the file this makes. Every change has a number: only the last one counts.</summary>
sealed class Marking
{
    public readonly Item From; public BitmapSource Whole; public (double X, double Y) Dpi; volatile int turn;
    /// <summary>Kept from the first box to the end: a path that was already given stays right.</summary>
    public volatile string Path;
    public int Turn => turn;
    public Marking(Item from) => From = from;
    public int Next() => ++turn;
}

sealed partial class Core
{
    MarkWindow marking;
    public MarkWindow Marker => marking;
    public static bool CanMark(IReadOnlyList<Item> items) => items.Count == 1 && !items[0].IsFolder && items[0].IsImage;

    /// <summary>Opens a picture large, on the screen of this point, to put boxes on it. "from" is where it stands now, "now" what is in memory of it.</summary>
    public void Spot(Item i, Native.POINT at, Native.RECT? from = null, BitmapSource now = null)
    {
        if (quitting) return; if (!i.Available) { CheckMissing(); Tell(Missing, 2.2, failure: true); return; }
        marking?.Leave(); var w = marking = new MarkWindow(this, i); w.Gone += () => { if (marking == w) marking = null; if (!quitting) Settle(); }; w.Open(On(at), from, now);
    }
    public Home HomeAt(Native.POINT p) => On(p);
    /// <summary>What was marked falls into this pocket.</summary>
    public void Land(int after, Seat at) => After(after, () => { if (!quitting) ShowLatest(true, at); });

    /// <summary>
    /// Makes the file of what is marked, puts it in the list and on the clipboard. Without any box, the file goes and the original is copied again.
    /// "done" gets the words to show, whether something was copied and whether there is a file, unless another change came in the meantime.
    /// A very large picture takes seconds: whatever was copied while it was made is newer, and stays.
    /// </summary>
    public void Mark(Marking m, IReadOnlyList<Rect> boxes, Action<string, bool, bool> done)
    {
        var turn = m.Next(); var before = copies; uint at = hub.Sequence; var all = boxes.ToArray(); var numbers = Marks.Numbers(all, m.Whole == null ? default : new Size(m.Whole.PixelWidth, m.Whole.PixelHeight));
        // In the same line as the screenshots: one after the other, and the end of the program waits for the last one.
        lock (saved) saving = saving.ContinueWith(_ =>
        {
            if (m.Turn != turn) return; BitmapSource image = null, mini = null; byte[] png = null; string path = null, gone = null; var elsewhere = false; var focus = Rect.Empty;
            try
            {
                if (all.Length == 0) { if ((gone = m.Path) != null) Marks.Erase(gone); }
                else { image = Marks.Paint(m.Whole, all, numbers, m.Dpi.X, m.Dpi.Y); png = Dib.ToPng(image); mini = Small(image); focus = Focus.Find(mini, Mini.Ratio); path = SaveMark(m, png, out elsewhere); if (path != null) Recognise(image, path); }
            }
            catch (Exception e) { Log.Write("marking a picture", e); }
            ui.BeginInvoke(new Action(() =>
            {
                if (gone != null) { Store.Forget(new[] { gone }); ShowLatest(); }
                if (path != null) { var made = Store.Add(new[] { (path, m.From.Kind, Store.Now) }, announce: false, prepare: i => { i.Unread(); i.SetThumb(mini, focus, image.PixelWidth, image.PixelHeight); }); ahead?.Landed(made); ShowLatest(); }
                if (quitting) { SaveNow(); return; } if (elsewhere && path != null) Tell("Saved in Pouch instead", 6, failure: true); Settle(); if (m.Turn != turn) return;
                // Asked on the thread of the clipboard, between two copies: one of ours that is still on its way must not pass for one of someone else.
                var moved = false; hub.Put(() => new Block[0], c => { moved = c.Sequence != at && c.Sequence != hub.Last; return false; }, _ => ui.BeginInvoke(new Action(() => Give(moved || copies != before))));
            }));
            void Give(bool late)
            {
                if (quitting || m.Turn != turn) return;
                if (late) { done("Not copied, you copied something else", false, path != null); return; }
                if (all.Length == 0) Copy(new[] { m.From }, (said, ok) => done(ok ? "Original copied" : said, ok, false));
                else if (path != null) Copy(new[] { Store.Find(path) ?? new Item(path, m.From.Kind, Store.Now) }, (said, ok) => done(said, ok, true));
                else if (png == null) done("Could not mark it", false, false);
                else { copies++; terminal.Forget(); hub.Put(() => new[] { new Block(Formats.Marker, new byte[] { 1, 0, 0, 0 }) }.Concat(Formats.ForPicture((long)image.PixelWidth * image.PixelHeight > 9_000_000 ? null : image, png)), null, seq => ui.BeginInvoke(new Action(() => done(seq != 0 ? "Copied, but not saved" : ClipboardBusy, seq != 0, false)))); }
            }
        }, TaskScheduler.Default);
    }

    /// <summary>In our own folder, or in the usual one when that one is out of reach. Once it has a place it keeps it.</summary>
    string SaveMark(Marking m, byte[] png, out bool elsewhere)
    {
        elsewhere = false; if (m.Path is { } known) try { Marks.Write(known, png); return known; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("saving a marked picture again", e); return null; }
        foreach (var folder in new[] { ShotsFolder, DefaultShots }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // Said before it is there: the watcher of the folder must not take it for something new.
            try { if (Files.IsRemote(folder)) Knock(folder); else Directory.CreateDirectory(folder); var path = Marks.Free(folder, m.From.Path); lock (saved) saved.Add(path); Marks.Write(path, png); return m.Path = path; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Log.Write("saving a marked picture", e); elsewhere = true; }
        }
        return null;
    }

    /// <summary>Brought back by the clipboard history of Windows, it is the file we have, not another screenshot.</summary>
    void Recognise(BitmapSource image, string path) { if ((long)image.PixelWidth * image.PixelHeight > 9_000_000) return; var print = Dib.Fingerprint(image); lock (shotsGate) shots[print] = new Seen(path); }
}

/// <summary>The rest of the screen while a picture is marked: a little darker, and a press there closes. One flat colour that Windows lays by itself, without a picture of that size in memory.</summary>
sealed class Dim
{
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Native.RECT r); [DllImport("user32")] static extern int FillRect(IntPtr dc, ref Native.RECT r, IntPtr brush); [DllImport("gdi32")] static extern IntPtr GetStockObject(int i);
    const double Most = 0.3; readonly RawWindow window; readonly DispatcherTimer beat = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) }; readonly Stopwatch clock = new(); double from, to, now; int ms; bool ends;

    public IntPtr Handle => window.Handle;
    public Dim(Native.RECT screen, Action pressed)
    {
        window = new RawWindow("Pouch.Dim", IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_LAYERED | Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, (m, w, l) =>
        {
            if (m == 0x14 /* WM_ERASEBKGND */) { GetClientRect(window.Handle, out var r); FillRect(w, ref r, GetStockObject(4)); return new IntPtr(1); }
            if (m == Native.WM_MOUSEACTIVATE) return new IntPtr(3); if (m == Native.WM_SETCURSOR) { Native.SetCursor(Native.LoadCursorW(IntPtr.Zero, new IntPtr(32512))); return new IntPtr(1); }
            if (m is 0x201 or 0x204 or 0x207) { pressed(); return IntPtr.Zero; } return null;
        });
        Native.SetLayeredWindowAttributes(window.Handle, 0, 0, 2); Native.SetWindowPos(window.Handle, new IntPtr(-1), screen.Left, screen.Top, screen.Width, screen.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW); beat.Tick += (_, _) => Step(); Go(Most, 200);
    }

    void Go(double target, int time) { from = now; to = target; ms = Look.Animate ? time : 0; clock.Restart(); beat.Start(); Step(); }
    void Step()
    {
        var t = ms == 0 ? 1 : Math.Min(1, clock.Elapsed.TotalMilliseconds / ms); now = from + (to - from) * Way.Slow(t); Native.SetLayeredWindowAttributes(window.Handle, 0, (byte)(255 * now), 2); if (t < 1) return;
        beat.Stop(); if (ends) window.Destroy();
    }
    /// <summary>How long a second press still belongs to the first one.</summary>
    [DllImport("user32")] public static extern uint GetDoubleClickTime();
    /// <summary>Clicks go through at once, even while it fades.</summary>
    public void End() { if (ends) return; ends = true; Native.SetFlag(window.Handle, Native.GWL_EXSTYLE, Native.WS_EX_TRANSPARENT, true); Go(0, 160); }
}

/// <summary>What lies over the picture: the boxes that are made, and the one under the hand.</summary>
sealed class Boxes : FrameworkElement
{
    public Size Of; public readonly List<Rect> All = new(); public Rect? Now;
    public Boxes() { IsHitTestVisible = false; }
    protected override void OnRender(DrawingContext dc)
    {
        if (Of.Width < 1 || All.Count == 0 && Now == null) return; dc.PushTransform(new ScaleTransform(ActualWidth / Of.Width, ActualHeight / Of.Height)); Marks.Draw(dc, Now is { } n ? All.Append(n).ToList() : All, Of); dc.Pop();
    }
}

/// <summary>One picture, large, to put boxes on. Each time the hand lets go, the marked picture is already copied.</summary>
sealed class MarkWindow : Popup
{
    /// <summary>"Share" is the part of the free screen it may take, "Least" what the words and the buttons need, "Slip" what a press may move without being a drag.</summary>
    const double Mat = 8, Band = 48, Side = 56, Least = 404, Share = 0.86, Slip = 8;

    readonly Core core; readonly Marking mark; readonly Stage stage; readonly FrameworkElement view; readonly Grid field, front; readonly Plate shot; readonly Boxes boxes = new(); readonly DispatcherTimer slow = new() { Interval = TimeSpan.FromMilliseconds(350) };
    Home home; Size of; Native.RECT window, picture; Dim dim; double scale = 1; bool seen, leaving, finished, busy, lost; Point? down; Action then; readonly Stopwatch since = Stopwatch.StartNew();

    /// <summary>It is closed, or on the point of it.</summary>
    public event Action Gone;
    public IReadOnlyList<Rect> All => boxes.All;
    public bool Leaving => leaving;
    /// <summary>The picture on the screen, in pixels.</summary>
    public Native.RECT Picture => picture;

    T Get<T>(string n) => (T)view.FindName(n);

    public MarkWindow(Core core, Item item) : base(true)
    {
        this.core = core; mark = new(item); stage = new(this); Title = "Mark a spot"; view = Look.Load<FrameworkElement>(Embedded.MarkView); view.Margin = new Thickness(Side); Content = view; field = Get<Grid>("Field"); front = Get<Grid>("Front"); shot = Get<Plate>("Shot"); front.Children.Add(boxes);
        Get<Button>("Undo").Click += (_, _) => Undo(); Get<Button>("Path").Click += (_, _) => CopyPath(); Get<Button>("Close").Click += (_, _) => Leave(); view.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => { if (leaving) return; FocusManager.SetFocusedElement(this, null); Focus(); })); PreviewKeyDown += OnKey; slow.Tick += (_, _) => { slow.Stop(); if (busy) Say("Saving…", "", false); };
        field.MouseLeftButtonDown += (_, a) => { if (leaving || of.Width < 1) return; down = a.GetPosition(front); field.CaptureMouse(); a.Handled = true; };
        field.MouseMove += (_, a) => { if (down is not { } from) return; if (a.LeftButton != MouseButtonState.Pressed) { LetGo(); return; } var to = a.GetPosition(front); if (boxes.Now == null && Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)) < Slip) return; boxes.Now = Marks.Box(In(from), In(to), of); boxes.InvalidateVisual(); };
        field.MouseLeftButtonUp += (_, _) => { var made = boxes.Now; LetGo(); if (made is { } b) { boxes.All.Add(b); Renew(); } }; field.LostMouseCapture += (_, _) => LetGo();
        // Its shadow belongs to this window, but not in the eyes of the user.
        PreviewMouseDown += (_, a) => { var p = a.GetPosition(view); if (p.X < 0 || p.Y < 0 || p.X >= view.ActualWidth || p.Y >= view.ActualHeight) { a.Handled = true; Outside(); } };
        Deactivated += (_, _) => { if (!Demo) Dispatcher.BeginInvoke(new Action(() => { if (!IsActive) Leave(); })); };
        // The screens change: it closes, as everything that was opened at a place that may be gone.
        SourceInitialized += (_, _) => HwndSource.FromHwnd(Handle).AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) => { if (m == Native.WM_DISPLAYCHANGE) Dispatcher.BeginInvoke(new Action(Leave)); return IntPtr.Zero; });
    }

    Point In(Point p) => new(p.X * of.Width / front.Width, p.Y * of.Height / front.Height);
    /// <summary>What is under the hand is not kept.</summary>
    void LetGo() { if (down == null) return; down = null; boxes.Now = null; boxes.InvalidateVisual(); field.ReleaseMouseCapture(); }

    // ---- its place

    /// <summary>As large as the screen allows, a small one up to twice its size: the hand has to aim.</summary>
    internal Native.RECT Lay(Size size, Home home)
    {
        this.home = home; boxes.Of = of = size; scale = home.Scale; var a = home.Free; double k = Math.Min(2, Math.Min((a.Width * Share - 2 * Mat * scale) / of.Width, (a.Height * Share - (Mat + Band) * scale) / of.Height)); int w = Math.Max(1, (int)(of.Width * k)), h = Math.Max(1, (int)(of.Height * k));
        front.Width = w / scale; front.Height = h / scale; field.Height = front.Height + 2 * Mat; view.Width = Math.Max(front.Width, Least) + 2 * Mat; view.Height = front.Height + Mat + Band;
        double x = a.Left + (a.Width - view.Width * scale) / 2, y = a.Top + (a.Height - view.Height * scale) / 2; window = Px(x - Side * scale, y - Side * scale, view.Width + 2 * Side, view.Height + 2 * Side, scale);
        var left = (int)Math.Round(window.Left + (Side + (view.Width - front.Width) / 2) * scale); var top = (int)Math.Round(window.Top + (Side + Mat) * scale); picture = new(left, top, left + w, top + h); return window;
    }
    internal void Fill(BitmapSource s) => shot.Fill = s == null ? null : new ImageBrush(s) { Stretch = Stretch.Fill };

    // ---- opening

    /// <summary>At once with what is in memory, when the size is known. The real picture takes its place as soon as it is read.</summary>
    public void Open(Home home, Native.RECT? from, BitmapSource now)
    {
        dim = new Dim(home.Screen.Monitor, Outside); var i = mark.From; if (i.PixelWide > 0 && i.PixelHigh > 0) { Lay(new(i.PixelWide, i.PixelHigh), home); Fill(now ?? (i.HasPicture ? i.Thumb as BitmapSource : null)); Appear(from); }
        Task.Run(() =>
        {
            BitmapSource whole = null; (double, double) dpi = (96, 96); try { whole = Pictures.Full(i.Path); if (whole != null) dpi = Marks.Dpi(i.Path); } catch (Exception e) { Log.Write("opening a picture to mark", e); }
            Dispatcher.BeginInvoke(new Action(() => Read(whole, dpi, home, from)));
        });
    }

    void Read(BitmapSource whole, (double, double) dpi, Home home, Native.RECT? from)
    {
        // Closed before it was read, what was marked is still made.
        if (finished && boxes.All.Count == 0) return; if (whole == null) { core.Tell("This picture cannot be opened", 3, failure: true); boxes.All.Clear(); Leave(); return; }
        mark.Whole = whole; mark.Dpi = dpi; var size = new Size(whole.PixelWidth, whole.PixelHeight); if (finished) { if (size == of) Renew(); return; } var first = !IsVisible;
        // The file changed since it came into the list.
        if (size != of) { LetGo(); boxes.All.Clear(); if (busy) Again(); Lay(size, home); if (!first) { if (stage.On) stage.Back(); Place(window); } boxes.InvalidateVisual(); }
        int w = picture.Width, h = picture.Height; Task.Run(() => { BitmapSource fit = null; try { fit = Marks.Fit(whole, w, h); } catch (Exception e) when (Pictures.IsDecodeError(e)) { } Dispatcher.BeginInvoke(new Action(() => { if (finished) return; Fill(fit ?? whole); if (first) Appear(from); })); });
        if (boxes.All.Count > 0) Renew();
    }

    void Appear(Native.RECT? from)
    {
        if (leaving) { Finish(); return; } Place(window); double cx = (picture.Left + picture.Right) / 2.0, cy = (picture.Top + picture.Bottom) / 2.0;
        // It grows out of the picture that was pressed, and otherwise comes as the preview does.
        bool Grow() => from is { } f ? Fly(new(Math.Min(1, (double)f.Width / picture.Width), 1, 320), new(0, 1, 110), new(f.Centre.X - cx, 0, 320), new(f.Centre.Y - cy, 0, 320), stage.Back, false) : Fly(new(0.94, 1, 240), new(0, 1, 130), default, default, stage.Back, false);
        if (Stage.Works && Look.Animate) { Cloak(true); Show(); stage.Prepare(); Painted(() => { if (leaving) return; seen = true; if (!Grow()) Cloak(false); }); } else { seen = true; view.BeginAnimation(OpacityProperty, Look.Ease(1, 160, from: 0)); Show(); }
        Native.SetForegroundWindow(Handle); Activate();
    }

    /// <summary>Windows itself carries it, around the middle of its picture.</summary>
    bool Fly(Way size, Way seen, Way x, Way y, Action then, bool ghost) => stage.Go((picture.Left + picture.Right) / 2.0 - window.Left, (picture.Top + picture.Bottom) / 2.0 - window.Top, size, seen, default, x, y, ghost, then);

    // ---- what the boxes make

    void Renew()
    {
        var any = boxes.All.Count > 0; boxes.InvalidateVisual(); Get<Button>("Undo").Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        // Still being read: it is saved as soon as it is there.
        busy = true; slow.Stop(); if (!leaving) slow.Start(); if (any && mark.Whole == null) return;
        core.Mark(mark, boxes.All, (said, ok, saved) =>
        {
            busy = false; slow.Stop(); lost = any && !saved; var next = then; then = null;
            if (!leaving) Say(said, lost ? ok ? "The folder for screenshots could not take it" : "" : any ? mark.Path : mark.From.Path, ok); else if (lost || !ok) core.Tell(said, 3, failure: true);
            // Also once it is closed: the path that was asked for is what will be pasted.
            if (ok && !lost) next?.Invoke();
        });
    }

    /// <summary>As it was at the start: nothing is waited for any more.</summary>
    void Again() { busy = false; then = null; slow.Stop(); Get<Button>("Undo").Visibility = Get<Grid>("Done").Visibility = Visibility.Collapsed; Get<TextBlock>("Hint").Visibility = Visibility.Visible; }

    void Undo() { if (boxes.All.Count == 0) return; boxes.All.RemoveAt(boxes.All.Count - 1); Renew(); }

    /// <summary>The file as it is now: the marked one, or the original while there is no box.</summary>
    Item Current => boxes.All.Count == 0 ? mark.From : core.Store.Find(mark.Path) ?? new Item(mark.Path, mark.From.Kind, DateTime.UtcNow);
    void Copy() { if (busy) return; if (lost) { Renew(); return; } var i = Current; core.Copy(new[] { i }, (said, ok) => { if (!leaving && !busy) Say(said, i.Path, ok); }); }
    void CopyPath()
    {
        // The path comes with the file, and after the picture: the last thing asked for is what is pasted.
        if (busy) { then = CopyPath; return; } if (lost) { then = CopyPath; Renew(); return; } if (boxes.All.Count > 0 && mark.Path == null) return;
        var i = Current; core.CopyPath(new[] { i }, core.Settings.PathStyle, (said, ok) => { if (leaving) { if (!ok) core.Tell(said, 3, failure: true); } else if (!busy) Say(said, i.Path, ok); });
    }

    internal void Say(string text, string under, bool ok)
    {
        Get<TextBlock>("Hint").Visibility = Visibility.Collapsed; Get<Grid>("Done").Visibility = Visibility.Visible; Get<Grid>("Tick").Visibility = ok ? Visibility.Visible : Visibility.Collapsed; Get<StackPanel>("Words").Margin = new Thickness(ok ? 42 : 10, 0, 0, 0);
        Get<TextBlock>("Said").Text = text; var small = Get<TextBlock>("SaidPath"); small.Visibility = under.Length > 0 ? Visibility.Visible : Visibility.Collapsed; small.Text = Names.Fit(under, s => Look.Text(s, 11, Brushes.Black, 1).Width, Math.Min(460, view.Width - 2 * Mat - 42 - 12 - 174));
        SetupPage.Say(Get<TextBlock>("Said")); if (ok) foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) ((ScaleTransform)Get<Grid>("Tick").RenderTransform).BeginAnimation(p, new DoubleAnimation(0.5, 1, TimeSpan.FromMilliseconds(Look.Animate ? 260 : 0)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } });
    }

    void OnKey(object s, KeyEventArgs a)
    {
        // AltGr reads as Ctrl+Alt: those are letters on many keyboards.
        bool ctrl = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.Control, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0; a.Handled = true; if (leaving) return;
        switch (a.Key)
        {
            // The first Esc lets go of what is under the hand.
            case Key.Escape: if (boxes.Now != null) LetGo(); else Leave(); return;
            // On a button reached with Tab it presses that one. Once pressed, by hand or by key, the button lets go of the keyboard.
            case Key.Enter when Keyboard.FocusedElement is not Button: if (!a.IsRepeat) Leave(); return;
            case Key.Z when ctrl: Undo(); return;
            case Key.C when ctrl: if (!a.IsRepeat) { if (shift) CopyPath(); else Copy(); } return;
        }
        a.Handled = false;
    }

    // ---- closing

    /// <summary>A press beside it. The button that opened it may have been pressed twice, and what was under the hand is dark by then: that is not a press to close.</summary>
    void Outside() { if (since.ElapsedMilliseconds > Dim.GetDoubleClickTime()) Leave(); }

    /// <summary>What was marked flies home into the pocket, like a card. Without a box it only fades. The keyboard goes back at once: the next key can be Ctrl+V.</summary>
    public void Leave()
    {
        if (leaving) return; LetGo(); leaving = true; slow.Stop(); SetGhost(true); dim?.End(); if (HasFocus) core.GiveBack();
        // Not even seen yet: there is nothing to take away.
        if (!seen) { Finish(); return; } const int Trip = 340; var at = stage.On ? stage.Now : Pose.Rest; var to = core.HomeAt(picture.Centre); double wide = ChipView.PaperWide * to.Scale / picture.Width;
        if (Look.Animate && Stage.Works && IsVisible)
        {
            if (boxes.All.Count > 0 && to.HasChip)
            {
                Get<Grid>("Mat").BeginAnimation(OpacityProperty, Look.Ease(0, 90)); double x = to.Pocket - (picture.Left + picture.Right) / 2.0, y = to.Chip.Centre.Y - ChipView.PaperUp * to.Scale - (picture.Top + picture.Bottom) / 2.0;
                if (Fly(new(at.Size, wide, Trip, Way.Both), new(at.Seen, 0, 40, t => t, Trip - 30), new(at.X, x, Trip, Way.Both), new(at.Y, y - 13 * to.Scale, Trip, Way.Leave), Finish, true)) { core.Land(Trip - 40, to.Seat); return; }
            }
            else if (Fly(new(at.Size, at.Size * 0.965, 150, Way.Slow), new(at.Seen, 0, 130, Way.Slow), new(at.X, at.X, 0), new(at.Y, at.Y, 0), Finish, true)) return;
        }
        var fade = Look.Ease(0, 130, true); fade.Completed += (_, _) => Finish(); view.BeginAnimation(OpacityProperty, fade);
    }

    void Finish() { if (finished) return; finished = leaving = true; dim?.End(); if (HasFocus) core.GiveBack(); Close(); stage.Close(); shot.Fill = null; Gone?.Invoke(); }
    /// <summary>Asked to close by Windows, it leaves as it always does.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { if (!finished) { e.Cancel = true; Leave(); } base.OnClosing(e); }
}
