using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pouch;

/// <summary>
/// A second Pouch on the real desktop, with pictures of its own, to watch how things move: PouchTests.exe lab samples seconds [graphics]
/// It takes nothing from the user's Pouch, and says at each drawing where everything is.
/// </summary>
static class Lab
{
    public static int Run(string samples, int seconds, bool graphics)
    {
        if (!graphics) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; Environment.SetEnvironmentVariable("POUCH_DEMO", "1"); var app = Program.MakeApp();
        var root = Path.Combine(Path.GetTempPath(), "pouch-tests", "lab"); if (Directory.Exists(root)) Directory.Delete(root, true); string D(string n) { var d = Path.Combine(root, n); Directory.CreateDirectory(d); return d; } string shots = D("shots"), files = D("files"), data = D("data");
        var clip = new More.FakeClip(); Core.MakeHub = () => new ClipboardHub(clip); Core.Known = id => id == Native.Screenshots ? shots : files; Core.Login = new Quiet();
        new Settings { FirstRun = false, ScreenshotFolder = D("kept"), Hotkey = "", TerminalPaste = false, FloatSeconds = 5, Hover = Environment.GetEnvironmentVariable("POUCH_ALWAYS") != null ? HoverOpen.Always : new Settings().Hover }.Save(Path.Combine(data, "settings.ini"));
        var all = Directory.GetFiles(samples); var now = DateTime.UtcNow; for (var i = 0; i < 150; i++) { var f = all[i % all.Length]; var to = Path.Combine(i % 3 == 0 && FileKinds.IsImage(f) ? shots : files, $"{Path.GetFileNameWithoutExtension(f)} {i}{Path.GetExtension(f)}"); File.Copy(f, to); var t = now.AddMinutes(-3 - i * 7); File.SetCreationTimeUtc(to, t); File.SetLastWriteTimeUtc(to, t); }
        var core = new Core(data, "Pouch lab"); core.Start(); var clock = Stopwatch.StartNew(); var last = TimeSpan.MinValue; using var log = new StreamWriter(Path.Combine(root, "frames.txt"));
        // Listening at each drawing makes WPF draw all the time: the pace is measured without it.
        if (Environment.GetEnvironmentVariable("POUCH_PACE") == null) CompositionTarget.Rendering += (_, e) =>
        {
            var t = ((RenderingEventArgs)e).RenderingTime; if (t == last) return; last = t; var p = core.Panel; if (!p.IsVisible && core.Floats.Count == 0) return;
            var view = (System.Windows.FrameworkElement)p.Content; var z = (ScaleTransform)view.RenderTransform; log.WriteLine($"{Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency:0.0} draw {t.TotalMilliseconds:0.0} panel {(p.IsOpen ? "open" : p.IsVisible ? "closing" : "hidden")} focus {p.HasFocus} opacity {view.Opacity:0.00} zoom {z.ScaleX:0.000} offset {p.Wall.Offset:0.0} cards {core.Floats.Count}");
        };
        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) }; end.Tick += (_, _) => { end.Stop(); core.Quit(); }; end.Start(); File.WriteAllText(Path.Combine(root, "ready.txt"), Process.GetCurrentProcess().Id.ToString()); Dispatcher.Run(); return 0;
    }
    sealed class Quiet : LoginList { protected override object this[string list] { get => null; set { } } }
}
