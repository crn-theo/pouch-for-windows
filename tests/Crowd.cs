using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>A full pocket: 300 screenshots of 2560 x 1440, scrolled from one end to the other on an invisible desktop. PouchTests.exe crowd</summary>
static class Crowd
{
    const int Count = 300;
    static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (_, _) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static long Memory() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); using var p = Process.GetCurrentProcess(); return p.PrivateMemorySize64 / 1048576; }

    /// <summary>A page with lines of small print, so that it weighs and reads like a real capture.</summary>
    public static byte[] Page(int seed)
    {
        const int W = 2560, H = 1440; var r = new Random(seed); var px = new byte[W * H * 4]; byte back = (byte)(seed % 3 == 0 ? 24 : 250), ink = (byte)(255 - back); for (var i = 0; i < px.Length; i++) px[i] = (i & 3) == 3 ? (byte)255 : back;
        for (var y = 40; y < H - 40; y += 22) { var x = 60 + r.Next(3) * 40; while (x < W - 300) { var word = r.Next(20, 120); for (var a = x; a < x + word; a++) for (var b = y; b < y + 12; b++) if (((a * 7 + b * 13 + r.Next(4)) & 3) != 0) { var o = (b * W + a) * 4; px[o] = px[o + 1] = px[o + 2] = ink; } x += word + 10; } }
        for (var n = 0; n < 4; n++) { int x = r.Next(W - 500), y = r.Next(H - 300); var c = new[] { (byte)r.Next(256), (byte)r.Next(256), (byte)r.Next(256) }; for (var b = y; b < y + 260; b++) for (var a = x; a < x + 420; a++) { var o = (b * W + a) * 4; px[o] = c[0]; px[o + 1] = c[1]; px[o + 2] = c[2]; } }
        var s = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, px, W * 4); s.Freeze(); return Dib.ToPng(s);
    }

    public static int Run()
    {
        // There is no pointer here: without this, the panel would close by itself in the middle of the measure.
        Environment.SetEnvironmentVariable("POUCH_DEMO", "1");
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; var app = Program.MakeApp(false); var tmp = Path.Combine(Path.GetTempPath(), "pouch-tests", "crowd-" + Process.GetCurrentProcess().Id); Directory.CreateDirectory(tmp); var clock = Stopwatch.StartNew();
        try
        {
            var pages = new byte[8][]; Parallel.For(0, pages.Length, n => pages[n] = Page(n)); var now = DateTime.UtcNow; string Name(int n) => Path.Combine(tmp, "shot " + n + ".png");
            Parallel.For(0, Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, n => File.WriteAllBytes(Name(n), pages[n % pages.Length])); Console.WriteLine($"{Count} pictures of {pages.Average(p => p.Length) / 1048576:0.0} MB ready in {clock.Elapsed.TotalSeconds:0.0} s");
            clock.Restart(); Pictures.Get(Name(0), Pictures.MiniSize); Console.WriteLine($"one small picture: {clock.Elapsed.TotalMilliseconds:0} ms");
            var core = new Core(Path.Combine(tmp, "data")); core.Settings.FirstRun = false; core.Store.Add(Enumerable.Range(0, Count).Select(n => (Name(n), ItemKind.Screenshot, now.AddMinutes(-n))).ToList(), false); var rest = Memory();
            var panel = new PanelWindow(core); var home = new Home(new(1500, 1000, 1556, 1048), Native.MonitorAt(new(0, 0)), 1); var wall = panel.Wall;
            int Missing() => wall.Items.Count(i => i.Thumb == null && wall.RectOf(i) is var r && r.Bottom > 0 && r.Top < wall.ActualHeight - Wall.Foot); int Loaded() => core.Store.Items.Count(i => i.Thumb != null);
            double Full(int most) { var c = Stopwatch.StartNew(); while (Missing() > 0 && c.ElapsedMilliseconds < most) Pump(15); return c.Elapsed.TotalMilliseconds; }

            panel.Open(home, false); Pump(30); Console.WriteLine($"opened, everything there after      {Full(9000),5:0} ms");
            void Photo(string name) { if (Environment.GetEnvironmentVariable("POUCH_PHOTOS") is not { } to) return; var v = (FrameworkElement)panel.Content; var b = new RenderTargetBitmap((int)v.ActualWidth + 112, (int)v.ActualHeight + 56, 96, 96, PixelFormats.Pbgra32); b.Render(v); File.WriteAllBytes(Path.Combine(to, name + ".png"), Dib.ToPng(b)); }
            var frames = 0; void Tick(object s, EventArgs e) => frames++; CompositionTarget.Rendering += Tick; clock.Restart(); wall.ScrollTo(1e9); if (Environment.GetEnvironmentVariable("POUCH_PHOTOS") != null) { Pump(90); Photo("crowd-1"); Pump(60); Photo("crowd-2"); Pump(60); Photo("crowd-3"); } Pump(300); CompositionTarget.Rendering -= Tick;
            Console.WriteLine($"straight to the oldest               {frames / clock.Elapsed.TotalSeconds,5:0} frames/s, then everything there after {Full(26000):0} ms");
            Photo("crowd-4"); var full = Memory(); Console.WriteLine($"memory                               {rest,5} MB before, {full} MB now, {Loaded()} pictures held");
            // Back towards the newest, one notch every 50 ms: a hand in a hurry.
            var holes = new List<int>(); for (var n = 0; n < 60; n++) { wall.ScrollBy(-Wall.Step); Pump(50); holes.Add(Missing()); }
            if (!panel.IsOpen) { Console.WriteLine("the panel closed: these figures mean nothing"); return 1; }
            Console.WriteLine($"sixty notches in {60 * 0.05:0.0} s             {holes.Average(),5:0.0} of 12 pictures missing on average, {holes.Max()} at worst"); panel.Dismiss(); Pump(1500); Console.WriteLine($"closed                               {Memory(),5} MB, {Loaded()} pictures held");
        }
        finally { try { Directory.Delete(tmp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        return 0;
    }
}
