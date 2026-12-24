using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>How long each drawing brick takes: PouchTests.exe bricks samples</summary>
static class Bricks
{
    static void Time(string what, int times, Action go) { go(); var c = Stopwatch.StartNew(); for (var i = 0; i < times; i++) go(); Console.WriteLine($"{what,-34} {c.Elapsed.TotalMilliseconds / times,8:0.00} ms"); }
    static void Draw(Action<DrawingContext> a) { var v = new DrawingVisual(); using (var dc = v.RenderOpen()) a(dc); var b = new RenderTargetBitmap(500, 400, 96, 96, PixelFormats.Pbgra32); b.Render(v); }

    public static int Run(string samples)
    {
        Program.MakeApp(false); var first = Stopwatch.StartNew(); var t = Look.Text("hello", 13, Brushes.Black, 1, true).Width; Console.WriteLine($"{"first text",-34} {first.Elapsed.TotalMilliseconds,8:0.00} ms");
        Time("text: make", 200, () => Look.Text("invoice-of-december", 13, Brushes.Black, 1, true)); Time("text: make and measure", 200, () => _ = Look.Text("invoice-of-december", 13, Brushes.Black, 1, true).Width);
        Time("name: wrap", 30, () => Names.Wrap("invoice-of-december-final-version-signed", x => Look.Text(x, 16, Brushes.Black, 1, true).WidthIncludingTrailingWhitespace, 104)); Time("name: fit", 30, () => Names.Fit("invoice-of-december-final-version-signed", x => Look.Text(x, 13, Brushes.Black, 1, true).Width, 120));
        Time("empty picture", 20, () => Draw(_ => { })); Time("text: draw", 20, () => Draw(dc => dc.DrawText(Look.Text("invoice-of-december", 13, Brushes.Black, 1, true), new Point(5, 5))));
        Time("soft corners", 20, () => Draw(dc => dc.DrawGeometry(Brushes.Teal, null, Shapes.Soft(new Rect(20, 20, 400, 300), 30)))); foreach (var l in new[] { "panel", "card", "capsule", "tile", "print" }) Time("shadow " + l, 10, () => Draw(dc => Shade.Draw(dc, new Rect(60, 60, 300, 200), 20, l, 1)));
        var pic = Pictures.Whole(Path.Combine(samples, "capture-site.png")); Time("picture", 10, () => Draw(dc => Mini.Picture(dc, pic, new Rect(0, 0, 1, 1), new Rect(20, 20, 264, 190), 18, 1))); Time("focus", 10, () => Focus.Find(pic, 1.4));
        var item = new Item(Path.Combine(samples, "photo.jpg"), ItemKind.File, DateTime.UtcNow); var chip = new ChipView((_, _) => { }); chip.SetItem(item); Time("chip", 10, () => chip.Render());
        foreach (var f in new[] { "Neue Haas Grotesk Text Pro", "Neue Haas Grotesk Text Pro, Segoe UI Variable Text, Segoe UI", "Segoe UI Variable Text", "Arial" }) { var face = new Typeface(new FontFamily(f), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal); Time("font " + f.Substring(0, Math.Min(26, f.Length)), 50, () => _ = new FormattedText("invoice-of-december", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 13, Brushes.Black, 1.0).Width); }
        // One whole panel, step by step.
        var tmp = Path.Combine(Path.GetTempPath(), "pouch-tests", "bricks"); Directory.CreateDirectory(tmp); var core = new Core(Path.Combine(tmp, "data")); core.Settings.FirstRun = false; core.Store.Add(Directory.GetFiles(samples).Select((f, n) => (f, ItemKind.File, DateTime.UtcNow.AddMinutes(-n * 7))).ToList(), false);
        var clock = Stopwatch.StartNew(); void Step(string what) { Console.WriteLine($"{what,-34} {clock.Elapsed.TotalMilliseconds,8:0.0} ms"); clock.Restart(); }
        void Pump(int ms) { var f = new System.Windows.Threading.DispatcherFrame(); var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; timer.Tick += (_, _) => { timer.Stop(); f.Continue = false; }; timer.Start(); System.Windows.Threading.Dispatcher.PushFrame(f); }
        foreach (var i in core.Store.Items) i.NeedThumb(); Step("ask for thumbnails"); Pump(300); Step("pump 300 with thumbnails coming");
        var w = new PanelWindow(core); Step("new panel"); var v = (FrameworkElement)w.Content; w.Content = null; Step("take its content"); v.Measure(new Size(532, 900)); Step("measure"); v.Arrange(new Rect(0, 0, 532, 900)); Step("arrange"); v.UpdateLayout(); Step("update layout"); Pump(60); Step("pump 60"); v.UpdateLayout(); Step("update again"); Pump(400); Step("pump 400");
        var bmp = new RenderTargetBitmap(532, 900, 96, 96, PixelFormats.Pbgra32); bmp.Render(v); Step("render"); w.Wall.Point(w.Wall.Items[2], false); Step("point"); Pump(400); Step("pump 400 while it lifts"); bmp.Render(v); Step("render again");
        return 0;
    }
}
