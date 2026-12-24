using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>
/// Runs the real Pouch.exe on an invisible desktop, with a stand-in taskbar. Nothing appears on screen, and everything
/// that listens to or writes the clipboard is turned off, because that one is shared with the user: PouchTests.exe live Pouch.exe
/// </summary>
static partial class Live
{
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string n, IntPtr d, IntPtr m, uint f, uint a, IntPtr s);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SI { public int cb; public string r1, desktop, title; public int x, y, w, h, cx, cy, fill, flags; public short show, r2; public IntPtr r3, i, o, e; }
    [DllImport("kernel32")] static extern IntPtr GetStdHandle(int n); [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr h, uint ms); [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
    [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr p, t; public int pid, tid; }
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string dir, ref SI si, out PI pi);

    /// <summary>The invisible desktop has to be named: a child process otherwise starts on the visible desktop.</summary>
    static Process StartHidden(string exe, string args, string desk)
    {
        var si = new SI { desktop = "WinSta0\\" + desk }; si.cb = Marshal.SizeOf<SI>(); si.flags = 0x100; si.i = GetStdHandle(-10); si.o = GetStdHandle(-11); si.e = GetStdHandle(-12);
        if (!CreateProcessW(exe, new StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref si, out var pi)) throw new System.ComponentModel.Win32Exception();
        return Process.GetProcessById(pi.pid);
    }

    static string shots, inbox, data; static IntPtr bar; static Process app;
    static bool Until(Func<bool> ok, int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { if (ok()) return true; Thread.Sleep(20); } return ok(); }
    static string[] Shots => Directory.Exists(shots) ? Directory.GetFiles(shots, "*.png") : new string[0];
    static string List { get { try { return File.ReadAllText(Path.Combine(data, "items.tsv")); } catch (IOException) { return ""; } } }

    static BitmapSource Pic(int seed)
    {
        var p = new byte[320 * 200 * 4]; new Random(seed).NextBytes(p); for (var i = 3; i < p.Length; i += 4) p[i] = 255;
        return BitmapSource.Create(320, 200, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, p, 320 * 4);
    }

    static void Dump()
    {
        var log = Path.Combine(data, "log.txt"); app.Refresh(); Console.WriteLine($"exited={app.HasExited} threads={app.Threads.Count} cpu={app.TotalProcessorTime.TotalMilliseconds} files={string.Join(",", Directory.GetFiles(data).Select(Path.GetFileName))} log={(File.Exists(log) ? File.ReadAllText(log) : "none")}");
        Native.EnumWindows((h, _) => { Native.GetWindowRect(h, out var r); Console.WriteLine($"  {Native.ClassOf(h)} pid={Native.ProcessOf(h)} visible={Native.IsWindowVisible(h)} {r}"); Native.EnumChildWindows(h, (c, _) => { Native.GetWindowRect(c, out var q); Console.WriteLine($"      {Native.ClassOf(c)} pid={Native.ProcessOf(c)} visible={Native.IsWindowVisible(c)} {q}"); return true; }, IntPtr.Zero); return true; }, IntPtr.Zero);
    }

    static Native.RECT Chip { get { var c = Native.FindWindowExW(bar, IntPtr.Zero, "PouchChip", null); return c != IntPtr.Zero && Native.IsShown(c) && Native.GetWindowRect(c, out var r) ? r : default; } }
    static int Windows() { var n = 0; Native.EnumWindows((h, _) => { if (Native.IsShown(h) && Native.ProcessOf(h) == app.Id && Native.ClassOf(h).StartsWith("HwndWrapper")) n++; return true; }, IntPtr.Zero); return n; }

    /// <summary>Creates the invisible desktop, then runs the scenario from a second process born on it.</summary>
    public static int Launch(string what, string exe)
    {
        var desk = "pouch-" + Process.GetCurrentProcess().Id; var dk = CreateDesktopW(desk, IntPtr.Zero, IntPtr.Zero, 0, 0xF01FF, IntPtr.Zero); if (dk == IntPtr.Zero) { Console.WriteLine("no hidden desktop: " + Marshal.GetLastWin32Error()); return 2; }
        using var p = StartHidden(typeof(Live).Assembly.Location, what + " \"" + exe + "\"", desk); WaitForSingleObject(p.Handle, what is "hands-inside" or "memory-inside" ? 600_000u : 50000u); if (!p.HasExited) { p.Kill(); Console.WriteLine("too slow"); return 1; } GetExitCodeProcess(p.Handle, out var code); return code;
    }

    /// <summary>A second screen is plugged in, a film fills it, and it is taken away again.</summary>
    static void Two(IntPtr chip)
    {
        Native.MONITORINFO m = default; foreach (var s in Native.Screens()) if ((s.Flags & 1) == 0) m = s; if (m.Size == 0) { Console.WriteLine("(a single screen here: the second one is skipped)"); return; }
        Until(() => Windows() == 0, 4000); Thread.Sleep(300); app.Refresh(); var threads = app.Threads.Count; IntPtr It(IntPtr b) => Native.FindWindowExW(b, IntPtr.Zero, "PouchChip", null); bool There(IntPtr b) => It(b) is var c && c != IntPtr.Zero && Native.IsShown(c) && Native.GetWindowRect(c, out var r) && r.Right == m.Monitor.Right - 124; var clock = Stopwatch.StartNew();
        using (var second = new Hands.Stand(Taskbars.Second, new(m.Monitor.Left, m.Monitor.Bottom - 48, m.Monitor.Right, m.Monitor.Bottom)))
        {
            Tests.Check(Until(() => There(second.Handle), 4000), "another taskbar has its own pocket"); Console.WriteLine($"a new taskbar has its pocket after {clock.ElapsedMilliseconds} ms"); var c = It(second.Handle);
            Native.PostMessageW(c, Native.WM_LBUTTONDOWN, new IntPtr(1), new IntPtr(24 << 16 | 30)); Native.PostMessageW(c, Native.WM_LBUTTONUP, IntPtr.Zero, new IntPtr(24 << 16 | 30)); bool Over() { var yes = false; Native.EnumWindows((h, _) => { if (Native.IsWindowVisible(h) && Native.ProcessOf(h) == app.Id && Native.ClassOf(h).StartsWith("HwndWrapper") && Native.GetWindowRect(h, out var r) && m.Monitor.Contains(r.Centre)) yes = true; return true; }, IntPtr.Zero); return yes; }
            Tests.Check(Until(Over, 3000), "a click there opens the panel there"); Until(() => Windows() == 0, 4000);
        }
        Tests.Check(Until(() => { app.Refresh(); return app.Threads.Count <= threads + 2; }, 5000), $"gone, it leaves no thread behind: {app.Threads.Count}, {threads} before"); Tests.Check(Native.IsWindow(chip) && Chip.Width > 0, "and the main one stays");
    }

    public static void Run(string exe)
    {
        var root = Tests.Dir("live"); shots = Path.Combine(root, "shots"); inbox = Path.Combine(root, "inbox"); data = Path.Combine(root, "data"); foreach (var d in new[] { inbox, data }) Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(inbox, "before.txt"), "already there");
        new Settings { FirstRun = false, WatchDownloads = false, WatchScreenshots = false, WatchCopies = false, TerminalPaste = false, ScreenshotFolder = shots, ExtraFolders = inbox, FloatSeconds = 2, Hotkey = "" }.Save(Path.Combine(data, "settings.ini"));

        RawWindow b = null, tray = null, next = null; using var ready = new ManualResetEventSlim();
        var ui = new Thread(() =>
        {
            b = new RawWindow("Shell_TrayWnd", IntPtr.Zero, Native.WS_POPUP | Native.WS_VISIBLE, 0, (_, _, _) => null); Native.SetWindowPos(b.Handle, IntPtr.Zero, 0, 700, 1000, 48, 4);
            tray = new RawWindow("TrayNotifyWnd", b.Handle, Native.WS_CHILD | Native.WS_VISIBLE, 0, (_, _, _) => null); Native.SetWindowPos(tray.Handle, IntPtr.Zero, 850, 0, 150, 48, 4); ready.Set();
            while (Native.GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) Native.DispatchMessageW(ref m);
        }) { IsBackground = true }; ui.Start(); ready.Wait(); bar = b.Handle;

        app = Process.Start(new ProcessStartInfo(exe, "--data \"" + data + "\"") { UseShellExecute = false });
        try
        {
            if (!Until(() => Chip.Width > 0, 5000)) { Tests.Check(false, "the chip shows up in the taskbar"); Dump(); return; } var at = Chip; Tests.Check(at.Right == 816 && at.Height == 48, "beside the clock area, with room for one more icon: " + at);
            Tests.Check(Until(() => List.Contains("before.txt"), 4000), "starts with the files already there"); Thread.Sleep(300);

            var dl = Path.Combine(inbox, "invoice é 1.pdf"); File.WriteAllText(dl + ".crdownload", "data"); Thread.Sleep(300); Tests.Check(!List.Contains("crdownload"), "an unfinished download stays out"); File.Move(dl + ".crdownload", dl); Tests.Check(Until(() => List.Contains("invoice é 1.pdf"), 4000), "a finished download comes in"); Thread.Sleep(500);
            Tests.Check(Until(() => Windows() > 0, 3000), "its floating preview appears"); Tests.Check(Until(() => Windows() == 0, 6000), "and goes away by itself"); var chip = Native.FindWindowExW(bar, IntPtr.Zero, "PouchChip", null);

            next = null; using (var made = new ManualResetEventSlim()) { var t = new Thread(() => { next = new RawWindow("Neighbour", bar, Native.WS_CHILD | Native.WS_VISIBLE, 0, (_, _, _) => null); Native.SetWindowPos(next.Handle, IntPtr.Zero, 770, 0, 78, 48, 4); made.Set(); while (Native.GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) Native.DispatchMessageW(ref m); }) { IsBackground = true }; t.Start(); made.Wait(); }
            // Windows of this very process stand for Explorer here, so the neighbour is only seen once the clock area grows over it.
            Native.SetWindowPos(tray.Handle, IntPtr.Zero, 760, 0, 240, 48, 4); Tests.Check(Until(() => Chip.Right == 726, 4000), "gives way when the clock area grows: " + Chip); Native.SetWindowPos(tray.Handle, IntPtr.Zero, 850, 0, 150, 48, 4); Thread.Sleep(2500); Tests.Check(Chip.Right == 726, "and stays when it shrinks again: " + Chip);
            Native.PostMessageW(chip, Native.WM_LBUTTONDOWN, new IntPtr(1), new IntPtr(24 << 16 | 30)); Native.PostMessageW(chip, Native.WM_LBUTTONUP, IntPtr.Zero, new IntPtr(24 << 16 | 30)); Tests.Check(Until(() => Windows() > 0, 3000), "a click opens the panel");
            File.Delete(dl); Tests.Check(Until(() => !List.Contains("invoice"), 6000), "a deleted file leaves the list");
            // Started a second time, it opens the panel of the first one and leaves. Closing its hidden window from outside changes nothing.
            Tests.Check(Until(() => Windows() == 0, 4000), "without the keyboard, the panel leaves by itself"); var host = IntPtr.Zero; Native.EnumWindows((h, _) => { if (Native.ClassOf(h) == "PouchHost" && Native.ProcessOf(h) == app.Id) host = h; return true; }, IntPtr.Zero); Native.PostMessageW(host, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(200); Tests.Check(Native.IsWindow(host), "its hidden window cannot be closed by accident");
            using (var second = Process.Start(new ProcessStartInfo(exe, "--data \"" + data + "\"") { UseShellExecute = false })) { Tests.Check(second.WaitForExit(4000), "a second start gives way to the first"); Tests.Check(Until(() => Windows() > 0, 3000), "and opens its panel"); }
            Two(chip);
            // Explorer crashes and comes back with a new taskbar.
            Native.PostMessageW(bar, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); Tests.Check(Until(() => !Native.IsWindow(bar), 2000), "the taskbar is gone"); Thread.Sleep(300); using (var made = new ManualResetEventSlim()) { var t = new Thread(() => { b = new RawWindow("Shell_TrayWnd", IntPtr.Zero, Native.WS_POPUP | Native.WS_VISIBLE, 0, (_, _, _) => null); Native.SetWindowPos(b.Handle, IntPtr.Zero, 0, 700, 1000, 48, 4); var y = new RawWindow("TrayNotifyWnd", b.Handle, Native.WS_CHILD | Native.WS_VISIBLE, 0, (_, _, _) => null); Native.SetWindowPos(y.Handle, IntPtr.Zero, 850, 0, 150, 48, 4); bar = b.Handle; made.Set(); while (Native.GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) Native.DispatchMessageW(ref m); }) { IsBackground = true }; t.Start(); made.Wait(); } Tests.Check(Until(() => Chip.Right == 816, 5000), "the chip settles in the new one: " + Chip);
            Tests.Check(!app.HasExited, "still running"); app.Refresh(); Console.WriteLine($"memory {app.WorkingSet64 / 1048576} MB, processor {app.TotalProcessorTime.TotalMilliseconds:0} ms in all"); var log = Path.Combine(data, "log.txt"); if (File.Exists(log)) Console.WriteLine("LOG\n" + File.ReadAllText(log)); Tests.Check(!File.Exists(log), "nothing went wrong in the log");
            // Windows asks every window whether the session may end, and another program says no.
            bool Asked(uint m, int w) { var yes = true; Native.EnumWindows((h, _) => { if (Native.ProcessOf(h) == app.Id && (Native.SendMessageTimeoutW(h, m, new IntPtr(w), IntPtr.Zero, 2, 5000, out var r) == IntPtr.Zero || m == 0x11 && r == IntPtr.Zero)) yes = false; return true; }, IntPtr.Zero); return yes; }
            var list = Path.Combine(data, "items.tsv"); File.Delete(list); Tests.Check(Asked(0x11, 0), "agrees to the end of the session"); Tests.Check(File.Exists(list), "and saves its list at once"); Asked(0x16, 0); Tests.Check(!app.WaitForExit(1500) && Chip.Width > 0, "but stays when the end is cancelled"); File.WriteAllText(Path.Combine(inbox, "after.txt"), "x"); Tests.Check(Until(() => List.Contains("after.txt"), 4000), "and goes on working");
            Process.Start(new ProcessStartInfo(exe, "--quit --data \"" + data + "\"") { UseShellExecute = false })?.WaitForExit(3000); Tests.Check(app.WaitForExit(4000), "quits when asked"); Tests.Check(File.ReadAllText(Path.Combine(data, "items.tsv")).StartsWith("#pouch"), "and leaves its list behind"); Tests.Check(app.ExitCode == 0 && Chip.Width == 0, "nothing is left in the taskbar");
            app = Process.Start(new ProcessStartInfo(exe, "--data \"" + data + "\"") { UseShellExecute = false }); Tests.Check(Until(() => Chip.Width > 0, 5000), "starts again"); Thread.Sleep(500); File.Delete(Path.Combine(data, "items.tsv"));
            var end = Stopwatch.StartNew(); Asked(0x11, 0); Asked(0x16, 1); Tests.Check(end.ElapsedMilliseconds < 3000, $"a real end of session does not wait for Pouch ({end.ElapsedMilliseconds} ms)"); Tests.Check(File.Exists(Path.Combine(data, "items.tsv")), "its list is saved by the time it has answered"); Tests.Check(app.WaitForExit(3000) && app.ExitCode == 0 && Until(() => Chip.Width == 0, 1000), "and it ends by itself, picture included"); Tests.Check(!File.Exists(log), "still nothing in the log");
            Newer(exe);
        }
        finally { if (!app.HasExited) { app.Kill(); app.WaitForExit(3000); } }
    }
}
