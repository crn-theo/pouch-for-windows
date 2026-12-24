using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pouch;

/// <summary>
/// An ordinary day in a few seconds, and what is left in memory after each part of it: PouchTests.exe memory [a film]
/// Same invisible desktop and same clipboard made of a list as the other hands.
/// </summary>
static partial class Hands
{
    [StructLayout(LayoutKind.Sequential)] struct Counters { public uint cb, faults; public UIntPtr peak, set, a, b, c, d, page, peakPage, committed, own; public ulong shared; }
    [DllImport("kernel32", EntryPoint = "K32GetProcessMemoryInfo")] static extern bool GetProcessMemoryInfo(IntPtr p, ref Counters c, uint size);
    [StructLayout(LayoutKind.Sequential)] struct Region { public IntPtr Base, Block; public uint BlockProtect, Partition; public UIntPtr Size; public uint State, Protect, Type; }
    [DllImport("kernel32")] static extern UIntPtr VirtualQuery(IntPtr at, out Region r, UIntPtr size);
    [StructLayout(LayoutKind.Sequential)] struct HeapSum { public uint cb; public UIntPtr Allocated, Committed, Reserved, Most; }
    [DllImport("kernel32")] static extern bool HeapSummary(IntPtr h, uint flags, ref HeapSum s); [DllImport("kernel32")] static extern uint GetProcessHeaps(uint n, IntPtr[] all);

    static List<string> video = new();
    static double Mb(double bytes) => bytes / 1048576;
    static double Private() { var c = new Counters(); c.cb = (uint)Marshal.SizeOf<Counters>(); GetProcessMemoryInfo(Process.GetCurrentProcess().Handle, ref c, c.cb); return Mb((double)(ulong)c.committed); }

    static void Weigh(string when, bool parts = false)
    {
        var c = new Counters(); c.cb = (uint)Marshal.SizeOf<Counters>(); var me = Process.GetCurrentProcess(); GetProcessMemoryInfo(me.Handle, ref c, c.cb);
        Console.WriteLine($"{when,-40} {Mb((double)(ulong)c.committed),6:0.0} MB asked for {Mb((double)(ulong)c.set),6:0.0} working set {Mb((double)(ulong)c.own),6:0.0} of its own");
        var now = me.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).Where(n => new[] { "ig", "d3d", "mf", "media", "dxgi", "dcomp" }.Any(k => n.StartsWith(k, StringComparison.OrdinalIgnoreCase))).ToList(); if (now.Except(video).Any()) Console.WriteLine("    libraries of the graphics card or of video, new: " + string.Join(", ", now.Except(video))); video = now; if (!parts) return;
        double stacks = 0, image = 0, open = 0; var at = IntPtr.Zero; var size = new UIntPtr((uint)Marshal.SizeOf<Region>()); var blocks = new Dictionary<IntPtr, (double Size, bool Stack)>();
        while (VirtualQuery(at, out var r, size) != UIntPtr.Zero)
        {
            // Committed and private to the process. A page that guards tells a stack from the rest.
            if (r.State == 0x1000) { var mb = Mb((double)(ulong)r.Size); if (r.Type == 0x20000) { blocks.TryGetValue(r.Block, out var b); blocks[r.Block] = (b.Size + mb, b.Stack || (r.Protect & 0x100) != 0); } else if (r.Type == 0x1000000 && (r.Protect & 0xCC) != 0) image += mb; }
            var next = r.Base.ToInt64() + (long)(ulong)r.Size; if (next <= at.ToInt64()) break; at = new IntPtr(next);
        }
        stacks = blocks.Values.Where(b => b.Stack).Sum(b => b.Size); open = blocks.Values.Where(b => !b.Stack).Sum(b => b.Size);
        var heaps = new IntPtr[256]; var n = GetProcessHeaps(256, heaps); double held = 0, used = 0; for (var i = 0; i < n; i++) { var s = new HeapSum(); s.cb = (uint)Marshal.SizeOf<HeapSum>(); if (HeapSummary(heaps[i], 0, ref s)) { held += Mb((double)(ulong)s.Committed); used += Mb((double)(ulong)s.Allocated); } }
        Console.WriteLine($"    .NET objects {Mb(GC.GetTotalMemory(false)):0.0}; native heaps {held:0.0}, {used:0.0} of it in use; {me.Threads.Count} threads {stacks:0.0}; data of the libraries {image:0.0}; everything private and not a stack {open:0.0}, in blocks of a megabyte and more: {string.Join(" ", blocks.Values.Where(b => !b.Stack && b.Size >= 1).Select(b => b.Size).OrderByDescending(x => x).Take(14).Select(x => x.ToString("0.0")))}");
    }

    /// <summary>A capture tool fills the clipboard: the picture as a PNG and as plain pixels, like most of them do.</summary>
    static void Capture(Core c, byte[] png)
    {
        clip.Data = new() { [Formats.Png] = png, [Formats.Dib] = Dib.Encode(Pictures.FromPng(png)) }; clip.Sequence++;
        var hub = typeof(Core).GetField("hub", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(c); Task.Run(() => Call(hub, "Changed")).Wait(5000);
    }

    static string PageFile(int n) => Path.Combine(Path.GetTempPath(), "pouch-tests", "page-" + n + ".png");
    /// <summary>Made by the process that waits outside: drawing them takes far more memory than what is measured here.</summary>
    public static void PreparePages() { Directory.CreateDirectory(Path.GetDirectoryName(PageFile(0))); Parallel.For(0, 10, n => { if (!File.Exists(PageFile(n))) File.WriteAllBytes(PageFile(n), Crowd.Page(n)); }); }

    static void Day(string film)
    {
        var pages = Enumerable.Range(0, 10).Select(n => File.ReadAllBytes(PageFile(n))).ToArray(); var c = Make("day"); var inbox = Of(c, "inbox"); var now = DateTime.UtcNow;
        c.Store.Add(Enumerable.Range(0, 60).Select(n => { var f = Path.Combine(inbox, n % 3 == 0 ? $"file {n}.pdf" : $"page {n}.png"); if (n % 3 == 0) File.WriteAllText(f, "x"); else File.WriteAllBytes(f, pages[n % 10]); return (f, n % 3 == 0 ? ItemKind.File : ItemKind.Screenshot, now.AddMinutes(-5 - n)); }).ToList(), false); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Weigh("just started"); Pump(2500); Weigh("at rest", true);
        foreach (var turn in new[] { "once", "twice" }) { Open(c); Pump(900); Weigh("panel open"); c.Panel.Dismiss(); Pump(3000); Weigh("panel closed " + turn, true); }
        if (film != null) { var f = Path.Combine(inbox, "film " + Guid.NewGuid().ToString("N") + Path.GetExtension(film)); File.Copy(film, f); var t = Stopwatch.StartNew(); Until(() => c.Store.Items.Any(i => i.Path == f), 5000); t.Restart(); var i0 = c.Store.Items.FirstOrDefault(i => i.Path == f); Until(() => i0?.Thumb != null, 8000); Console.WriteLine($"a film came in, its picture {(i0?.HasPicture == true ? "there" : "missing")} after {t.ElapsedMilliseconds} ms"); Until(() => c.Floats.Count == 0, 6000); Pump(2500); Weigh("after the film", true); }
        for (var n = 0; n < 6; n++) { Capture(c, pages[(n + 3) % 10].Concat(new byte[n]).ToArray()); Pump(900); } Until(() => c.Floats.Count == 0, 6000); clip.Data = new(); Pump(2500); Weigh("after six screenshots", true);
        var p = Open(c); var loupe = (LoupeWindow)typeof(PanelWindow).GetField("loupe", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p); p.Wall.Point(p.Wall.Items.First(i => i.IsImage), true); Pump(200); Key_(p, Key.Space); Until(() => loupe.IsVisible, 1500); for (var n = 0; n < 6; n++) { Key_(p, Key.Left); Pump(250); } p.Dismiss(); Pump(3000); Weigh("after the large pictures", true);
        c.ShowSettings(); Pump(500); foreach (var x in Application.Current.Windows.OfType<SettingsWindow>().ToList()) x.Close(); Pump(3000); Weigh("after the settings", true);
        var tidy = Stopwatch.StartNew(); typeof(Core).GetMethod("Tidy", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, null); Console.WriteLine($"tidying up takes {tidy.Elapsed.TotalMilliseconds:0} ms"); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Pump(300); GC.Collect(); Weigh("all that is really in use", true);
    }

    public static int RunMemory(string film) { memory = true; day = film; return Run("Day"); }
    static bool memory; static string day;

    // ---- the promises behind these figures, checked with the other hands

    static void TestNoGraphicsDriver()
    {
        // WPF would load the driver with its first drawing. See app.manifest.
        Open(Make("driver", files: 3)); var all = Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Select(m => m.ModuleName.ToLowerInvariant()).ToList(); Check(all.Contains("wpfgfx_v0400.dll") && !all.Contains("d3d9.dll"), "WPF draws without Direct3D 9, and so without the driver of the graphics card");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference Taken(Core c, int seed) { var x = Shot(Pic(seed, 1600, 1000)); clip.Data = new() { [Formats.Png] = x.Png }; clip.Sequence++; x.Sequence = clip.Sequence; var r = new WeakReference(x.Image); Task.Run(() => Call(c, "OnPicture", x)).Wait(3000); return r; }

    static void TestScreenshotsLeaveNoWeight()
    {
        var c = Make("light"); var large = new List<WeakReference>(); for (var n = 0; n < 4; n++) { large.Add(Taken(c, 70 + n)); Pump(400); } Check(Until(() => c.Store.Items.Count == 4 && c.Store.Items.All(i => i.Thumb != null), 3000), "four captures, four small pictures"); Check(Until(() => c.Floats.Count == 0, 6000), "the last card went home");
        // Nobody asks here: Pouch has to think of it by itself.
        Check(Until(() => large.All(r => !r.IsAlive), 7000), "none of the large ones stays in memory: " + large.Count(r => r.IsAlive) + " left");
        var term = new RawWindow("mintty", IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_TOOLWINDOW, (_, _, _) => null); var paste = (TerminalPaste)typeof(Core).GetField("terminal", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(c); paste.OnForeground(term.Handle);
        Check(Until(() => clip.Has(Formats.Files), 2000) && clip.Has(Formats.Png) && clip.Data.TryGetValue(Formats.Dib, out var d) && Dib.Decode(d) is { PixelWidth: 1600, PixelHeight: 1000 }, "and a terminal coming to the front still finds the whole picture beside the file"); term.Destroy();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference Litter() { var b = new byte[3_000_000]; b[0] = 1; return new WeakReference(b); }

    static void TestTidiesUpWhenAway()
    {
        var c = Make("tidy", files: 7); Pump(2600); var p = Open(c); var loupe = (LoupeWindow)typeof(PanelWindow).GetField("loupe", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p);
        p.Wall.Point(p.Wall.Items.First(i => i.IsImage), true); Pump(100); Key_(p, Key.Space); Check(Until(() => loupe.IsVisible, 1500), "a picture is shown large"); var shot = (Plate)((FrameworkElement)loupe.Content).FindName("Shot"); Check(shot.Fill != null, "it is there");
        var left = Litter(); p.Dismiss(); Check(shot.Fill == null, "the large picture goes with its window"); Check(Until(() => !left.IsAlive, 6000), "once the panel is closed, what it left behind goes too"); p = Open(c); Check(p.Wall.Items.Where(i => i.HasPicture).All(i => i.Thumb != null), "and the wall is ready for the next time");
    }
    static void TestDay() { if (memory) Day(day is { Length: > 0 } ? day : null); }
}
