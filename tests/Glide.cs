using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Controls.Primitives;

namespace Pouch;

/// <summary>A neighbour in the stand-in taskbar. It has to be another program, as the real ones are: PouchTests.exe neighbour taskbar, then lines with its left edge and its width.</summary>
static class Neighbour
{
    public static int Run(string bar)
    {
        using var t = new MessageThread("neighbour"); RawWindow w = null; t.Post(() => w = new RawWindow("Neighbour", new IntPtr(long.Parse(bar)), Native.WS_CHILD | Native.WS_VISIBLE, 0, (_, _, _) => null));
        while (Console.ReadLine() is { } line) { var p = line.Split(' ').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray(); t.Post(() => Native.SetWindowPos(w.Handle, IntPtr.Zero, p[0], 0, p[1], 48, 0x14)); }
        return 0;
    }
}

static partial class Hands
{
    /// <summary>Where the window of the chip is and how much of it shows, a thousand times a second for a while.</summary>
    static List<(int Left, int Right, int Alpha)> Follow(TaskbarChip chip, int ms, Action go)
    {
        var all = new List<(int, int, int)>(); var h = Native.FindWindowExW(bar.Handle, IntPtr.Zero, "PouchChip", null); var alpha = typeof(TaskbarChip).GetField("alpha", BindingFlags.Instance | BindingFlags.NonPublic); var done = false;
        var t = new Thread(() => { while (!done) { Native.GetWindowRect(h, out var r); var x = (r.Left, r.Right, (int)alpha.GetValue(chip)); if (all.Count == 0 || all[all.Count - 1] != x) all.Add(x); Thread.Sleep(1); } }) { IsBackground = true }; t.Start(); go(); Pump(ms); done = true; t.Join(); return all;
    }

    [DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags); [DllImport("gdi32")] static extern uint GetPixel(IntPtr dc, int x, int y);
    /// <summary>The colour of the window as Windows shows it: red first.</summary>
    static uint Colour(IntPtr h) { var dc = Native.CreateCompatibleDC(IntPtr.Zero); var b = new Pixels { W = 56, H = 48, Data = new int[56 * 48] }.ToBitmap(dc); var old = Native.SelectObject(dc, b); PrintWindow(h, dc, 2); var c = GetPixel(dc, 28, 24); Native.SelectObject(dc, old); Native.DeleteObject(b); Native.DeleteDC(dc); return c; }

    static void TestChipGlides()
    {
        using var other = Process.Start(new ProcessStartInfo(typeof(Hands).Assembly.Location, "neighbour " + bar.Handle.ToInt64()) { UseShellExecute = false, RedirectStandardInput = true }); void Stand(int left, int wide) { other.StandardInput.WriteLine(left + " " + wide); other.StandardInput.Flush(); }
        Pixels Img(int w) => new() { W = w, H = 48, Data = Enumerable.Repeat(unchecked((int)0x80FF0000), w * 48).ToArray() }; var clicks = 0; var room = 0; TaskbarChip chip = null;
        try
        {
            chip = new TaskbarChip("Shell_TrayWnd", _ => 300); chip.Mouse += (m, _, _) => { if (m == Native.WM_LBUTTONUP) clicks++; }; chip.Room += r => room = r; chip.SetImage(Img(56), 56); Check(Until(() => chip.ScreenRect.Right == 816, 4000), "alone, beside the clock with room for one more icon: " + chip.ScreenRect); Pump(1600);
            var h = Native.FindWindowExW(bar.Handle, IntPtr.Zero, "PouchChip", null); void Click_() { Native.PostMessageW(h, Native.WM_LBUTTONDOWN, new IntPtr(1), new IntPtr(24 << 16 | 28)); Native.PostMessageW(h, Native.WM_LBUTTONUP, IntPtr.Zero, new IntPtr(24 << 16 | 28)); }

            // A neighbour comes and stands on it. While it is on its way, it says where it goes, takes a click and a new picture.
            var going = 0; var seen = 0u; var way = Follow(chip, 1200, () => { Stand(790, 58); Until(() => { Native.GetWindowRect(h, out var r); return r.Right != 816; }, 3000); going = chip.ScreenRect.Right; seen = Colour(h); Click_(); chip.SetImage(Img(90), 56); }); var rights = way.Select(x => x.Right).Distinct().ToList();
            Check(rights[0] == 816 && rights.Last() == 756, "it gives way: " + string.Join(" ", rights)); Check(rights.Count >= 5 && rights.Zip(rights.Skip(1), (a, b) => a > b).All(x => x), "in a glide, never back: " + string.Join(" ", rights)); Check(rights.Zip(rights.Skip(1), (a, b) => a - b).First() >= 2, "that starts at once"); Check(way.All(x => x.Alpha == 255), "seen all the way"); Check(seen == 0xFF && Colour(h) == 0xFF, $"with its picture: {seen:X}, {Colour(h):X}");
            Check(going == 756 && chip.ScreenRect.Right == 756, "what opens meanwhile knows where it will be: " + going); Check(clicks == 1, "a click on its way counts"); Check(chip.ScreenRect.Width == 90, "and so does a new picture"); Check(room == 756 - 308, "it may grow up to the app buttons: " + room); chip.SetImage(Img(56), 56);
            Click_(); Check(Until(() => clicks == 2, 1000), "and it still takes clicks there"); way = Follow(chip, 900, () => { Stand(822, 26); }); Check(way.Count == 1, "the neighbour makes room again: the pocket stays"); way = Follow(chip, 900, () => { Stand(758, 58); }); Check(way.Count == 1, "comes closer without touching it: it stays");

            // The user is at it.
            chip.Busy = true; way = Follow(chip, 1700, () => Stand(740, 58)); Check(way.All(x => x.Right == 756), "covered, but the user is at it: it waits"); way = Follow(chip, 1200, () => chip.Busy = false); Check(way.Last().Right == 706, "then it goes: " + way.Last().Right);

            // Somebody stands right across the way.
            way = Follow(chip, 1300, () => Stand(630, 200)); Check(way.Last() == (540, 596, 255), "to the other side of a neighbour: " + way.Last()); Check(way.All(x => x.Right is 706 or 596), "never seen in between: " + string.Join(" ", way.Select(x => x.Right).Distinct())); Check(way.Any(x => x.Alpha is > 0 and < 255 && x.Right == 706) && way.Any(x => x.Alpha < 255 && x.Right == 596), "it fades out here and in there");

            // Without animations.
            Look.Still = true; chip.SetImage(Img(56), 56); // The fourth move in a row: its patience has grown.
            way = Follow(chip, 2600, () => Stand(580, 200)); Check(way.Select(x => x.Right).Distinct().SequenceEqual(new[] { 596, 546 }) && way.All(x => x.Alpha == 255), "without animations it is there at once: " + string.Join(" ", way));
        }
        finally { Look.Still = false; chip?.Dispose(); other.StandardInput.Close(); if (!other.WaitForExit(3000)) other.Kill(); Pump(100); }
    }

    static void TestChipHeldByCards() => AtThePocket("held", s => s.FloatSeconds = 2, 3, (c, to, over) =>
    {
        var chip = Secret<TaskbarChip>(c, "chip"); Check(!chip.Busy, "nothing is out"); var w = PullOut(c, to, over); Check(chip.Busy, "a card is out: the pocket stays under it"); to(new(5, 5)); over(Native.WM_MOUSELEAVE); Check(Until(() => c.Floats.Count == 0, 2500) && !chip.Busy, "gone: it may move");
        var p = Open(c); Check(chip.Busy, "so does the panel"); p.Dismiss(); Check(Until(() => !chip.Busy, 1500), "until it closes");
        w = PullOut(c, to, over); var pin = In<ToggleButton>(w, "Pin"); pin.IsChecked = true; Click(pin); Check(w.Kept && !chip.Busy, "a card that stays for good does not count"); w.Leave(false); Until(() => c.Floats.Count == 0, 2000);
    });
}
