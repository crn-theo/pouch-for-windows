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
/// One pass with the real clipboard and the real taskbar: a screenshot goes in, a path comes out. What the user had copied is put back.
/// Starts only when nobody touched the computer for a minute, stops at the first key or move, never takes the focus: PouchTests.exe clip Pouch.exe
/// </summary>
static class RealClip
{
    [DllImport("user32")] static extern uint EnumClipboardFormats(uint f);
    [DllImport("user32")] static extern void NotifyWinEvent(uint e, IntPtr h, int obj, int child);
    [StructLayout(LayoutKind.Sequential)] struct LII { public uint Size, Tick; } [DllImport("user32")] static extern bool GetLastInputInfo(ref LII i);
    static uint LastInput { get { var i = new LII { Size = 8 }; GetLastInputInfo(ref i); return i.Tick; } }
    sealed class UserIsBack : Exception { }
    static uint started;
    static bool Until(Func<bool> ok, int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { if (LastInput != started) throw new UserIsBack(); if (ok()) return true; Thread.Sleep(15); } return ok(); }

    public static void Run(string exe)
    {
        started = LastInput; var idle = unchecked((uint)Environment.TickCount - started) / 1000.0; if (idle < 60) { Console.WriteLine($"not now: someone used the computer {idle:0} s ago"); return; }
        Block[] promise = null; var asked = 0; using var thread = new MessageThread("test clipboard", (m, w, _) =>
        {
            // A tool that only promises its picture, and delivers it when someone reads it.
            if (m != 0x305 || promise == null) return null;
            asked++; var b = promise.FirstOrDefault(p => p.Format == (uint)w.ToInt64()); if (b.Bytes == null) return IntPtr.Zero;
            var h = Native.GlobalAlloc(2, new UIntPtr((uint)b.Bytes.Length)); Marshal.Copy(b.Bytes, 0, Native.GlobalLock(h), b.Bytes.Length); Native.GlobalUnlock(h); Native.SetClipboardData(b.Format, h); return IntPtr.Zero;
        });
        var clip = new WindowsClip(() => thread.Window); uint ours = 0;
        T On<T>(Func<T> f) { T r = default; using var done = new ManualResetEventSlim(); thread.Post(() => { try { r = f(); } finally { done.Set(); } }); done.Wait(8000); return r; }
        T Opened<T>(Func<T> f) => On(() => { if (!clip.Open()) return default; try { return f(); } finally { clip.Close(); } });
        // Memory blocks only. Pictures in the older formats are rebuilt by Windows from the others.
        var before = Opened(() => { var l = new List<Block>(); for (var f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f)) if (f is not (2 or 3 or 9 or 14 or 0x82 or 0x83 or 0x8E) && clip.Read(f) is { } b) l.Add(new(f, b)); return l; });
        if (before == null) { Console.WriteLine("not now: the clipboard cannot be opened, nothing was touched"); return; }
        var root = Tests.Dir("clip"); string shots = Path.Combine(root, "shots"), data = Path.Combine(root, "data"); Directory.CreateDirectory(data);
        new Settings { FirstRun = false, WatchDownloads = false, ScreenshotFolder = shots, FloatSeconds = 2, Hotkey = "" }.Save(Path.Combine(data, "settings.ini"));
        string[] Files() => Directory.Exists(shots) ? Directory.GetFiles(shots, "*.png") : new string[0]; string List() { try { return File.ReadAllText(Path.Combine(data, "items.tsv")); } catch (IOException) { return ""; } }
        IntPtr Chip() => Native.FindWindowExW(Native.FindWindowW("Shell_TrayWnd", null), IntPtr.Zero, "PouchChip", null);
        int Windows(int pid) { var n = 0; Native.EnumWindows((h, _) => { if (Native.IsWindowVisible(h) && Native.ProcessOf(h) == pid && Native.ClassOf(h).StartsWith("HwndWrapper")) n++; return true; }, IntPtr.Zero); return n; }
        byte[] Picture(System.Windows.Media.Brush c, out System.Windows.Media.Imaging.BitmapSource pic) { var v = new System.Windows.Media.DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new System.Windows.Rect(0, 0, 1280, 720)); dc.DrawEllipse(c, null, new System.Windows.Point(500, 300), 200, 120); } var r = new System.Windows.Media.Imaging.RenderTargetBitmap(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); r.Render(v); r.Freeze(); pic = r; return Dib.ToPng(r); }
        // Tells Pouch that a window came to the front, without moving anything on the user's screen.
        IntPtr term = IntPtr.Zero, chat = IntPtr.Zero; On(() => { term = new RawWindow("mintty", IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_TOOLWINDOW, (_, _, _) => null).Handle; chat = new RawWindow("SomeChat", IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_TOOLWINDOW, (_, _, _) => null).Handle; return 0; }); void Front(IntPtr h) => NotifyWinEvent(3, h, 0, 0);
        string Dropped() { var b = Opened(() => clip.Read(Formats.Files)); return b == null ? null : string.Join("|", ClipRules.Paths(b)); }

        var app = Process.Start(new ProcessStartInfo(exe, "--data \"" + data + "\"") { UseShellExecute = false, EnvironmentVariables = { ["POUCH_DEMO"] = "1" } });
        try
        {
            Tests.Check(Until(() => Chip() != IntPtr.Zero, 6000), "the chip is in the real taskbar"); Thread.Sleep(600);
            var png = Picture(System.Windows.Media.Brushes.SteelBlue, out var pic); ours = On(() => ClipboardHub.Write(clip, () => new[] { new Block(Formats.Png, png), new Block(Formats.Dib, Dib.Encode(pic)) })); var clock = Stopwatch.StartNew();
            Tests.Check(Until(() => Files().Length == 1, 4000), "a copied screenshot becomes a file"); var saved = clock.ElapsedMilliseconds; Tests.Check(Until(() => Windows(app.Id) > 0, 3000), "and floats above the chip"); Console.WriteLine($"file after {saved} ms, on screen after {clock.ElapsedMilliseconds} ms");
            var file = Files().Single(); Tests.Check(File.ReadAllBytes(file).SequenceEqual(png), "saved exactly as it was copied"); Tests.Check(On(() => clip.Has(Formats.Png) && !clip.Has(Formats.Marker) && !clip.Has(Formats.Files)), "the clipboard itself is left alone"); Tests.Check(Until(() => List().Contains(Path.GetFileName(file)), 3000), "it is in the list");
            Front(chat); Thread.Sleep(300); Tests.Check(On(() => !clip.Has(Formats.Files)), "a chat comes to the front: still nothing but the picture"); Front(term); Tests.Check(Until(() => On(() => clip.Has(Formats.Files)), 2000), "a terminal comes to the front: the file joins the picture"); Tests.Same(Dropped(), file, "with the right path"); Tests.Check(On(() => clip.Has(Formats.Png) && clip.Has(Formats.NoMonitor) && !clip.Has(Formats.Text)), "the picture is still there, without a second entry in Win+V and without text");

            // The same with a tool that only promises its picture.
            var second = Picture(System.Windows.Media.Brushes.Coral, out _); promise = new[] { new Block(Formats.Png, second) }; On(() => { if (clip.Open()) { Native.EmptyClipboard(); Native.SetClipboardData(Formats.Png, IntPtr.Zero); clip.Close(); } return 0; });
            Tests.Check(Until(() => Files().Length == 2, 4000), $"a promised picture is delivered and saved ({asked} time(s))"); var late = Files().OrderBy(f => f).Last(); Thread.Sleep(300); Front(term); Tests.Check(Until(() => Dropped() == late, 2000), "and the terminal gets its path too: " + Dropped()); promise = null; Thread.Sleep(300);
            Native.PostMessageW(Chip(), Native.WM_MBUTTONUP, IntPtr.Zero, new IntPtr(24 << 16 | 30)); Tests.Check(Until(() => On(() => clip.Has(Formats.Text)), 3000), "middle click copies a path"); var text = Opened(() => clip.Read(Formats.Text)); Tests.Same(text == null ? null : Encoding.Unicode.GetString(text).TrimEnd('\0'), PathText.Quote(late), "the one of the latest screenshot"); Thread.Sleep(400); Tests.Same(Files().Length, 2, "our own copies are never taken for new screenshots");
            var log = Path.Combine(data, "log.txt"); Tests.Check(!File.Exists(log), "clean log " + (File.Exists(log) ? File.ReadAllText(log) : ""));
        }
        catch (UserIsBack) { Console.WriteLine("stopped: someone is using the computer"); }
        finally
        {
            Process.Start(new ProcessStartInfo(exe, "--quit --data \"" + data + "\"") { UseShellExecute = false })?.WaitForExit(3000); if (!app.WaitForExit(3000)) { app.Kill(); Tests.Check(false, "quits when asked"); }
            // Only if nobody copied something else in the meantime.
            bool Mine(IClip c) => c.Has(Formats.Marker) || c.Sequence == ours || c.Owner.StartsWith("Pouch"); var back = before.Count == 0 || On(() => ClipboardHub.Write(clip, () => before.Concat(Formats.Quiet().Where(q => before.All(b => b.Format != q.Format))), Mine)) != 0; Console.WriteLine(back ? $"what the user had copied is back ({before.Count} formats)" : "the user copied something else meanwhile: left as it is");
        }
    }
}
