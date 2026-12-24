using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Pouch;

/// <summary>
/// The one gesture that needs a real keyboard and real windows: the shortcut opens the panel, Enter pastes into the window that was in front.
/// The target is a small window of our own. A few seconds, only when nobody touched the computer for a minute: PouchTests.exe enter Pouch.exe
/// </summary>
static class RealEnter
{
    [StructLayout(LayoutKind.Sequential)] struct LII { public uint Size, Tick; } [DllImport("user32")] static extern bool GetLastInputInfo(ref LII i); [DllImport("user32")] static extern uint EnumClipboardFormats(uint f);
    static uint LastInput { get { var i = new LII { Size = 8 }; GetLastInputInfo(ref i); return i.Tick; } }
    static uint mine; sealed class UserIsBack : Exception { }
    static void Wait(int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { if (LastInput != mine) throw new UserIsBack(); Thread.Sleep(10); } }
    static bool Until(Func<bool> ok, int ms, bool watch = true) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { if (watch && LastInput != mine) throw new UserIsBack(); if (ok()) return true; Thread.Sleep(10); } return ok(); }

    static void Keys(params (ushort Vk, bool Up)[] keys)
    {
        if (LastInput != mine) throw new UserIsBack();
        foreach (var (vk, up) in keys) { Native.SendInput(1, new[] { new Native.INPUT { Type = 1, Key = new Native.KEYBDINPUT { Vk = vk, Scan = (ushort)Native.MapVirtualKeyW(vk, 0), Flags = up ? 2u : 0 } } }, Marshal.SizeOf<Native.INPUT>()); Thread.Sleep(12); } Thread.Sleep(20); mine = LastInput;
    }
    static void Tap(ushort vk, int hold = 0) { Keys((vk, false)); if (hold > 0) Wait(hold); Keys((vk, true)); }

    public static void Run(string exe)
    {
        mine = LastInput; var idle = unchecked((uint)Environment.TickCount - mine) / 1000.0; if (idle < 60) { Console.WriteLine($"not now: someone used the computer {idle:0} s ago"); return; }
        var front = Native.GetForegroundWindow(); var got = new List<string>(); using var thread = new MessageThread("target"); var clip = new WindowsClip(() => thread.Window); uint last = 0;
        T On<T>(Func<T> f) { T r = default; using var done = new ManualResetEventSlim(); thread.Post(() => { try { r = f(); } finally { done.Set(); } }); done.Wait(8000); return r; }
        T Opened<T>(Func<T> f) => On(() => { if (!clip.Open()) return default; try { return f(); } finally { clip.Close(); } });
        var before = Opened(() => { var l = new List<Block>(); for (var f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f)) if (f is not (2 or 3 or 9 or 14 or 0x82 or 0x83 or 0x8E) && clip.Read(f) is { } b) l.Add(new(f, b)); return l; }); if (before == null) { Console.WriteLine("not now: the clipboard cannot be opened, nothing was touched"); return; }
        IntPtr Window(string cls, int x) => On(() => { var w = new RawWindow(cls, IntPtr.Zero, Native.WS_POPUP | Native.WS_VISIBLE, Native.WS_EX_TOOLWINDOW, (m, k, _) => { if (m == 0x100) lock (got) got.Add(cls + " " + k.ToInt64().ToString("X")); return null; }); Native.SetWindowPos(w.Handle, IntPtr.Zero, x, 200, 120, 60, 0x40); return w.Handle; });
        var root = Tests.Dir("enter"); string inbox = Path.Combine(root, "inbox"), data = Path.Combine(root, "data"); Directory.CreateDirectory(inbox); Directory.CreateDirectory(data); var file = Path.Combine(inbox, "report one.pdf"); File.WriteAllText(file, "x");
        new Settings { FirstRun = false, WatchDownloads = false, WatchScreenshots = false, TerminalPaste = false, ScreenshotFolder = Path.Combine(root, "shots"), ExtraFolders = inbox, Hotkey = "Ctrl+Alt+Shift+F23" }.Save(Path.Combine(data, "settings.ini"));
        var app = Process.Start(new ProcessStartInfo(exe, "--data \"" + data + "\"") { UseShellExecute = false }); IntPtr Panel() { var p = IntPtr.Zero; Native.EnumWindows((h, _) => { if (Native.IsWindowVisible(h) && Native.ProcessOf(h) == app.Id && Native.ClassOf(h).StartsWith("HwndWrapper")) p = h; return true; }, IntPtr.Zero); return p; }
        (ushort, bool)[] Shortcut_ = { (0x11, false), (0x12, false), (0x10, false), (0x86, false), (0x86, true), (0x10, true), (0x12, true), (0x11, true) };
        try
        {
            Wait(2200); IntPtr chat = Window("SomeChat", 200), term = Window("mintty", 400); Wait(100); Keys((0x87, false), (0x87, true)); On(() => Native.SetForegroundWindow(chat)); if (!Until(() => Native.GetForegroundWindow() == chat, 1500)) { Console.WriteLine("Windows did not let our own test window come to the front: nothing to conclude"); return; }
            Wait(150); Keys(Shortcut_); Tests.Check(Until(() => Panel() != IntPtr.Zero, 2000), "the shortcut opens the panel"); Tests.Check(Until(() => Native.GetForegroundWindow() == Panel(), 1500), "with the keyboard"); Wait(250); lock (got) got.Clear();
            // Held down for half a second, as a slow finger does: it must not repeat in the other window.
            Tap(0x0D, 500); Tests.Check(Until(() => Native.GetForegroundWindow() == chat, 2500, false), "Enter gives the window back"); Until(() => { lock (got) return got.Contains("SomeChat 56"); }, 2000, false); mine = LastInput; lock (got) { Tests.Same(string.Join(",", got.Distinct()), "SomeChat 11,SomeChat 56", "which receives Ctrl+V and no Enter"); got.Clear(); } last = clip.Sequence; Tests.Check(On(() => clip.Has(Formats.Files) && !clip.Has(Formats.Text)), "with the file on the clipboard"); Tests.Check(Until(() => Panel() == IntPtr.Zero, 1500), "and the panel is gone");
            On(() => Native.SetForegroundWindow(term)); if (Until(() => Native.GetForegroundWindow() == term, 1000)) { Wait(150); Keys(Shortcut_); Until(() => Native.GetForegroundWindow() == Panel() && Panel() != IntPtr.Zero, 2000); Wait(250); lock (got) got.Clear(); Tap(0x0D); Until(() => { lock (got) return got.Contains("mintty 2D"); }, 2500, false); mine = LastInput; lock (got) Tests.Same(string.Join(",", got.Distinct()), "mintty 10,mintty 2D", "a terminal of this kind receives Shift+Insert"); var t = Opened(() => clip.Read(Formats.Text)); Tests.Same(t == null ? null : Encoding.Unicode.GetString(t).TrimEnd('\0'), PathText.Quote(file), "and the path, quoted"); last = clip.Sequence; }
            // Esc: everything as before.
            On(() => Native.SetForegroundWindow(chat)); Until(() => Native.GetForegroundWindow() == chat, 1000); Wait(100); Keys(Shortcut_); Until(() => Native.GetForegroundWindow() == Panel() && Panel() != IntPtr.Zero, 2000); Wait(200); Tap(0x1B); Tests.Check(Until(() => Native.GetForegroundWindow() == chat, 1500), "Esc closes and gives the window back"); var log = Path.Combine(data, "log.txt"); Tests.Check(!File.Exists(log), "clean log " + (File.Exists(log) ? File.ReadAllText(log) : ""));
        }
        catch (UserIsBack) { Console.WriteLine("stopped: someone is using the computer"); }
        finally
        {
            Process.Start(new ProcessStartInfo(exe, "--quit --data \"" + data + "\"") { UseShellExecute = false })?.WaitForExit(3000); if (!app.WaitForExit(3000)) app.Kill(); if (front != IntPtr.Zero && Native.ProcessOf(Native.GetForegroundWindow()) == Native.Me) On(() => Native.SetForegroundWindow(front));
            bool Mine(IClip c) => c.Has(Formats.Marker) || c.Sequence == last; var back = before.Count == 0 || On(() => ClipboardHub.Write(clip, () => before.Concat(Formats.Quiet().Where(q => before.All(b => b.Format != q.Format))), Mine)) != 0; Console.WriteLine(back ? "what the user had copied is back" : "the clipboard was not ours any more: left as it is");
        }
    }
}
