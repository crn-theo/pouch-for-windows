using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Pouch;

/// <summary>What the real program weighs, with a full pocket and out of sight: PouchTests.exe weight Pouch.exe</summary>
static class Weight
{
    [StructLayout(LayoutKind.Sequential)] struct Counters { public uint cb, faults; public UIntPtr peak, set, a, b, c, d, page, peakPage, committed, own; public ulong shared; }
    [DllImport("kernel32", EntryPoint = "K32GetProcessMemoryInfo")] static extern bool GetProcessMemoryInfo(IntPtr p, ref Counters c, uint size);

    /// <summary>The figure of the Task Manager, then everything the program asked for, in MB.</summary>
    static (long Own, long Committed, long Set) Memory(Process p) { var c = new Counters(); c.cb = (uint)Marshal.SizeOf<Counters>(); return GetProcessMemoryInfo(p.Handle, ref c, c.cb) ? ((long)c.own / 1048576, (long)c.committed / 1048576, (long)c.set / 1048576) : (-1, -1, -1); }
    static bool Until(Func<bool> ok, int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { if (ok()) return true; Thread.Sleep(5); } return ok(); }

    public static int Run(string exe)
    {
        var root = Tests.Dir("weight"); string data = Path.Combine(root, "data"), box = Path.Combine(root, "inbox"); Directory.CreateDirectory(data); Directory.CreateDirectory(box); IntPtr bar = IntPtr.Zero; using var ready = new ManualResetEventSlim(); Process app = null;
        new Thread(() =>
        {
            var b = new RawWindow("Shell_TrayWnd", IntPtr.Zero, Native.WS_POPUP | Native.WS_VISIBLE, 0, (_, _, _) => null); Native.SetWindowPos(b.Handle, IntPtr.Zero, 0, 700, 1000, 48, 4); var tray = new RawWindow("TrayNotifyWnd", b.Handle, Native.WS_CHILD | Native.WS_VISIBLE, 0, (_, _, _) => null); Native.SetWindowPos(tray.Handle, IntPtr.Zero, 850, 0, 150, 48, 4); bar = b.Handle; ready.Set();
            while (Native.GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) Native.DispatchMessageW(ref m);
        }) { IsBackground = true }.Start(); ready.Wait();
        try
        {
            var pages = Enumerable.Range(0, 6).AsParallel().Select(Crowd.Page).ToArray(); var now = DateTime.UtcNow; var list = new StringBuilder("#pouch\t" + now.Ticks + "\r\n");
            for (var n = 0; n < 300; n++) { var f = Path.Combine(box, "shot " + n + ".png"); File.WriteAllBytes(f, pages[n % pages.Length]); list.Append("Screenshot\t" + now.AddMinutes(-n - 1).Ticks + "\t0\t" + f + "\t2560\t1440\r\n"); }
            File.WriteAllText(Path.Combine(data, "items.tsv"), list.ToString()); new Settings { FirstRun = false, WatchDownloads = false, WatchScreenshots = false, WatchCopies = false, TerminalPaste = false, FloatSeconds = 2, Hotkey = "" }.Save(Path.Combine(data, "settings.ini"));

            var clock = Stopwatch.StartNew(); app = Process.Start(new ProcessStartInfo(exe, "--data \"" + data + "\"") { UseShellExecute = false }); IntPtr Chip() => Native.FindWindowExW(bar, IntPtr.Zero, "PouchChip", null); int Windows() { var n = 0; Native.EnumWindows((h, _) => { if (Native.IsShown(h) && Native.ProcessOf(h) == app.Id && Native.ClassOf(h).StartsWith("HwndWrapper")) n++; return true; }, IntPtr.Zero); return n; }
            Until(() => Chip() is var c && c != IntPtr.Zero && Native.IsShown(c), 8000); Console.WriteLine($"in the taskbar after         {clock.ElapsedMilliseconds,5} ms");
            void Say(string what) { var (own, committed, set) = Memory(app); app.Refresh(); Console.WriteLine($"{what,-28} {own,5} MB   ({committed} MB asked for, {set} MB working set, {app.Threads.Count} threads, {app.HandleCount} handles)"); }
            void Press() { var chip = Chip(); clock.Restart(); Native.PostMessageW(chip, Native.WM_LBUTTONDOWN, new IntPtr(1), new IntPtr(24 << 16 | 30)); Native.PostMessageW(chip, Native.WM_LBUTTONUP, IntPtr.Zero, new IntPtr(24 << 16 | 30)); }
            Thread.Sleep(3500); Say("at rest, never opened"); Press(); Until(() => Windows() > 0, 4000); Console.WriteLine($"panel there after            {clock.ElapsedMilliseconds,5} ms"); Thread.Sleep(900); Say("panel open"); Until(() => Windows() == 0, 6000); Thread.Sleep(2500); Say("closed again");
            Press(); Until(() => Windows() > 0, 4000); Console.WriteLine($"panel there after            {clock.ElapsedMilliseconds,5} ms"); Until(() => Windows() == 0, 6000); Thread.Sleep(2500); Say("closed a second time");
            var from = app.TotalProcessorTime; clock.Restart(); Thread.Sleep(8000); app.Refresh(); Console.WriteLine($"processor at rest            {(app.TotalProcessorTime - from).TotalMilliseconds / clock.ElapsedMilliseconds * 100,5:0.00} % of one core"); Say("at rest"); Console.WriteLine("graphics libraries: " + string.Join(", ", app.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).Where(n => new[] { "ig", "nv", "ati", "amd", "d3d", "mf", "media", "dxgi", "dcomp" }.Any(k => n.StartsWith(k, StringComparison.OrdinalIgnoreCase))).DefaultIfEmpty("none")));
            Process.Start(new ProcessStartInfo(exe, "--quit --data \"" + data + "\"") { UseShellExecute = false })?.WaitForExit(3000); app.WaitForExit(3000);
        }
        finally { if (app is { HasExited: false }) { app.Kill(); app.WaitForExit(3000); } try { Directory.Delete(root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        return 0;
    }
}
