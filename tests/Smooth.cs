using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pouch;

/// <summary>Counts the pictures drawn during each animation, on an invisible desktop: PouchTests.exe smooth samples</summary>
static class Smooth
{
    static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (_, _) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }

    static void Measure(string what, int ms, Action go)
    {
        var at = new List<double>(); var clock = Stopwatch.StartNew(); var last = TimeSpan.MinValue;
        void Tick(object s, EventArgs e) { var t = ((RenderingEventArgs)e).RenderingTime; if (t == last) return; last = t; at.Add(clock.Elapsed.TotalMilliseconds); }
        var cpu = Process.GetCurrentProcess().TotalProcessorTime; CompositionTarget.Rendering += Tick; go(); var began = clock.Elapsed.TotalMilliseconds; Pump(ms); CompositionTarget.Rendering -= Tick; var used = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds;
        var gaps = at.Zip(at.Skip(1), (a, b) => b - a).ToList(); if (gaps.Count == 0) { Console.WriteLine(what + ": no frames"); return; } var worst = gaps.IndexOf(gaps.Max()); var when = at[worst]; gaps.Sort();
        Console.WriteLine($"{what,-22} start {began,4:0} ms   {gaps.Count * 1000.0 / gaps.Sum(),3:0} frames/s   middle {gaps[gaps.Count / 2],4:0} ms   worst {gaps.Last(),4:0} ms (at {when:0} ms)   processor {used,4:0} ms");
    }

    public static int Run(string samples)
    {
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; var app = Program.MakeApp(false); var tmp = Path.Combine(Path.GetTempPath(), "pouch-tests", "smooth"); Directory.CreateDirectory(tmp);
        var core = new Core(Path.Combine(tmp, "data")); core.Settings.FirstRun = false; var names = Directory.GetFiles(samples).Where(FileKinds.IsImage).ToList(); var now = DateTime.Now;
        core.Store.Add(Enumerable.Range(0, 40).Select(i => { var p = Path.Combine(tmp, i + Path.GetExtension(names[i % names.Count])); if (!File.Exists(p)) File.Copy(names[i % names.Count], p); return (p, ItemKind.File, now.AddMinutes(-i)); }).ToList(), false);
        var panel = new PanelWindow(core); var home = new Home(new(1500, 1000, 1556, 1048), Native.MonitorAt(new(0, 0)), 1); foreach (var i in core.Store.Items) i.NeedThumb(); Pump(700);
        Measure("panel, first time", 420, () => panel.Open(home, false)); Measure("panel closing", 200, () => panel.Dismiss()); Pump(100); Measure("panel, next times", 420, () => panel.Open(home, false));
        Measure("scrolling", 600, () => panel.Wall.ScrollTo(9999)); panel.Wall.ScrollTo(0); Pump(500);
        // A wheel, one notch every 90 ms; then two fingers on a touchpad: many small steps, one every 8 ms.
        void Roll(string what, int every, double by, int times) { var path = new List<(double T, double At)>(); var clock = Stopwatch.StartNew(); void Look_(object s, EventArgs e) => path.Add((clock.Elapsed.TotalMilliseconds, panel.Wall.Offset)); CompositionTarget.Rendering += Look_;
            Measure(what, every * times + 500, () => { var n = 0; var from = Stopwatch.StartNew(); var t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(1) }; t.Tick += (_, _) => { while (n < times && from.ElapsedMilliseconds >= n * every) { n++; panel.Wall.ScrollBy(by * Wall.Step, by < 1); } if (n >= times) t.Stop(); }; t.Start(); });
            CompositionTarget.Rendering -= Look_; Console.WriteLine($"   moved {path.Last().At - path[0].At:0} of {by * times * Wall.Step:0} px; where it was every 50 ms: " + string.Join(" ", Enumerable.Range(0, 16).Select(k => path.LastOrDefault(x => x.T <= k * 50).At.ToString("0")))); panel.Wall.ScrollTo(0); Pump(500); }
        Roll("wheel", 90, 1, 8); Roll("touchpad", 8, 0.12, 60); Measure("pointing around", 600, () => { var n = 0; var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }; t.Tick += (_, _) => { if (n > 4) { t.Stop(); return; } panel.Wall.Point(panel.Wall.Items[20 + n++], false); }; t.Start(); }); panel.Dismiss(); Pump(200);
        var item = core.Store.Items[1]; var w = new FloatWindow(core, new[] { item }, Pictures.Whole(item.Path)); Measure("preview arriving", 420, () => w.Appear(home, FloatCorner.NearChip, new List<Native.RECT>())); Measure("mat growing", 300, () => w.Hover(true)); Measure("preview flying home", 460, () => w.Leave(true));
        Console.WriteLine($"memory {Process.GetCurrentProcess().WorkingSet64 / 1048576} MB"); return 0;
    }
}
