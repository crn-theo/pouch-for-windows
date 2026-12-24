using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pouch;

/// <summary>What each picture of a sliding wall costs, in millions of processor cycles: the only measure that says the same on a fast and on a sleepy processor. PouchTests.exe cost samples. With POUCH_COST=pdf, on a wall of PDF files.</summary>
static class Cost
{
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern IntPtr OpenThread(uint access, bool inherit, int id); [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool QueryThreadCycleTime(IntPtr h, out ulong cycles); [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    static Dictionary<int, double> Work() { var r = new Dictionary<int, double>(); foreach (ProcessThread t in Process.GetCurrentProcess().Threads) { var h = OpenThread(0x0040, false, t.Id); if (h == IntPtr.Zero) continue; if (QueryThreadCycleTime(h, out var c)) r[t.Id] = c / 1e6; CloseHandle(h); } return r; }
    static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (_, _) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }

    public static int Run(string samples)
    {
        var pages = Environment.GetEnvironmentVariable("POUCH_COST") == "pdf";
        // Held open: there is no pointer on an invisible desktop.
        Environment.SetEnvironmentVariable("POUCH_DEMO", "1"); RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; Program.MakeApp(false); var tmp = Path.Combine(Path.GetTempPath(), "pouch-tests", "smooth"); Directory.CreateDirectory(tmp);
        var core = new Core(Path.Combine(tmp, "data")); core.Settings.FirstRun = false; var names = Directory.GetFiles(samples).Where(f => pages ? f.EndsWith(".pdf") : FileKinds.IsImage(f)).ToList(); var now = DateTime.Now;
        core.Store.Add(Enumerable.Range(0, 40).Select(i => { var p = Path.Combine(tmp, i + Path.GetExtension(names[i % names.Count])); if (!File.Exists(p)) File.Copy(names[i % names.Count], p); return (p, ItemKind.File, now.AddMinutes(-i)); }).ToList(), false);
        var panel = new PanelWindow(core); foreach (var i in core.Store.Items) { i.NeedThumb(); if (pages) i.NeedPage(); } for (var n = 0; n < 200 && pages && core.Store.Items.Any(i => i.Page == null); n++) Pump(50); Pump(600); panel.Open(new Home(new(1500, 1000, 1556, 1048), Native.MonitorAt(new(0, 0)), 1), false); Pump(700); var wall = panel.Wall; var me = (int)Native.GetCurrentThreadId();
        void Weigh(string what, int ms, Action<int> each) { Pump(300); var n = 0; void Go(object s, EventArgs e) => each(n++); var before = Work(); CompositionTarget.Rendering += Go; Pump(ms); CompositionTarget.Rendering -= Go; var after = Work(); double Did(int id) => after[id] - (before.TryGetValue(id, out var b) ? b : 0); Console.WriteLine($"{what,-34} {n,3} pictures   ours {Did(me) / n,5:0.0}   drawing {after.Keys.Where(k => k != me).Max(Did) / n,5:0.0} million cycles each"); }
        wall.Offset = 230; Weigh("sliding, nothing new", 900, n => wall.Shift.Y = 230 + (n % 40 < 20 ? n % 20 * 4 : 80 - n % 20 * 4)); wall.Offset = 0; Weigh("scrolling, new rows all the time", 900, _ => wall.ScrollBy(18, true)); if (!pages) return 0;
        // One cover by itself, painted again and again.
        foreach (var (what, w, h, large) in new[] { ("a small cover", 128, 86, false), ("a large cover", 264, 196, true) })
        {
            var to = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); void Paint(int times) { for (var n = 0; n < times; n++) { var v = new DrawingVisual(); using (var dc = v.RenderOpen()) Covers.Draw(dc, core.Store.Items[0], new Rect(0, 0, w, h), Face.Round, 1, large, false); to.Clear(); to.Render(v); } }
            Paint(20); var before = Work().Values.Sum(); Paint(200); Console.WriteLine($"{what,-34} {(Work().Values.Sum() - before) / 200,5:0.00} million cycles each");
        }
        return 0;
    }
}
