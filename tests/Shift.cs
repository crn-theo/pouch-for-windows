using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pouch;

/// <summary>Our drag over VS Code, on the invisible desktop: a window of ours stands for the editor and writes down the keys it is told.</summary>
static partial class Hands
{
    sealed class Spy : Native.IDropTarget
    {
        public readonly List<(string What, uint Keys)> Seen = new(); public uint Allowed, Effect = 1; public string[] Got;
        void Add(string what, uint k) { lock (Seen) if (Seen.Count == 0 || Seen[Seen.Count - 1] != (what, k)) Seen.Add((what, k)); }
        public int DragEnter(System.Runtime.InteropServices.ComTypes.IDataObject d, uint k, Native.POINT p, ref uint e) { Allowed = e; e = Effect; Add("enter", k); return 0; }
        public int DragOver(uint k, Native.POINT p, ref uint e) { e = Effect; Add("over", k); return 0; } public int DragLeave() { Add("leave", 0); return 0; }
        public int Drop(System.Runtime.InteropServices.ComTypes.IDataObject d, uint k, Native.POINT p, ref uint e) { Got = DragOut.FilesIn(d); e = Effect; Add("drop", k); return 0; }
        public override string ToString() { lock (Seen) return string.Join(" ", Seen.Select(s => s.What + ":" + s.Keys)); }
        public bool Shifted { get { lock (Seen) return Seen.Any(s => (s.Keys & 4) != 0); } }
        public uint Last { get { lock (Seen) return Seen.Last().Keys; } }
    }

    /// <summary>
    /// Drags one file onto the spy. The mouse is messages to our own thread: "moves" of them with these keys, then nothing for "rest", then the release.
    /// Returns what the thread itself thinks of Shift afterwards.
    /// </summary>
    static bool DragOver(Spy spy, string file, Func<Native.POINT, IntPtr> editor, int moves = 3, int rest = 600, int keys = 1, int late = 0)
    {
        using var alone = new DragTurn();
        // What the user holds is in the messages and in the state of the thread alike.
        var k = new byte[256]; GetKeyboardState(k); k[0x10] = (byte)((keys & 4) != 0 ? 0x80 : 0); k[0x11] = (byte)((keys & 8) != 0 ? 0x80 : 0); SetKeyboardState(k);
        Native.OleInitialize(IntPtr.Zero); File.WriteAllText(file, "x"); using var there = new ManualResetEventSlim(); RawWindow w = null; var t = new MessageThread("spy"); var was = ShiftForEditors.At; ShiftForEditors.At = editor;
        t.Post(() => { w = new RawWindow("Spy", IntPtr.Zero, Native.WS_POPUP | Native.WS_VISIBLE, Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE, (_, _, _) => null); Native.SetWindowPos(w.Handle, new IntPtr(-1), -8000, -8000, 20000, 20000, 0x50); Native.RegisterDragDrop(w.Handle, spy); there.Set(); }); there.Wait();
        var thread = Native.GetCurrentThreadId(); var over = false; new Thread(() =>
        {
            IntPtr c = IntPtr.Zero; for (var n = 0; n < 200 && c == IntPtr.Zero; n++) { var g = new GUI { Size = Marshal.SizeOf<GUI>() }; if (GetGUIThreadInfo(thread, ref g) && Native.ClassOf(g.Capture) == "CLIPBRDWNDCLASS") c = g.Capture; Thread.Sleep(10); }
            for (var n = 0; n < moves; n++) { Native.PostMessageW(c, Native.WM_MOUSEMOVE, new IntPtr(keys), IntPtr.Zero); Thread.Sleep(20); } Thread.Sleep(rest); if (late != 0) { Native.PostMessageW(c, Native.WM_MOUSEMOVE, new IntPtr(late), IntPtr.Zero); Thread.Sleep(60); }
            Native.PostMessageW(c, Native.WM_LBUTTONUP, new IntPtr(keys & ~1), IntPtr.Zero);
            // Should the drop never come, the test must still end.
            for (var n = 0; n < 100 && !over; n++) Thread.Sleep(20); if (!over) Native.PostMessageW(c, 0x100, new IntPtr(0x1B), IntPtr.Zero);
        }) { IsBackground = true }.Start();
        try { DragOut.Run(IntPtr.Zero, new ShellNames(new[] { file }), null); } finally { over = true; ShiftForEditors.At = was; t.Post(() => { Native.RevokeDragDrop(w.Handle); w.Destroy(); }); Pump(60); t.Dispose(); }
        var down = Native.GetKeyState(0x10) < 0; k[0x10] = k[0x11] = 0; SetKeyboardState(k); return down;
    }

    static void TestShiftOverEditors()
    {
        var d = Tests.Dir("shift"); string png = Path.Combine(d, "a.png"), zip = Path.Combine(d, "a.zip"), md = Path.Combine(d, "a.md"); IntPtr Editor(Native.POINT _) => new(1); IntPtr Elsewhere(Native.POINT _) => IntPtr.Zero;
        var spy = new Spy(); var left = DragOver(spy, png, Editor); Check(spy.Seen[0] == ("enter", 1u), "arrives as it is: " + spy); Check(spy.Seen.Contains(("over", 5u)), "Shift is down once the pointer rests: " + spy); Check(spy.Seen.Last() == ("drop", 4u) && spy.Got?.Single() == png, "and still at the drop: " + spy); Check((spy.Allowed & 2) == 0 && File.Exists(png), "without ever offering to move the file"); Check(!left, "no key of ours is left down");
        spy = new Spy(); DragOver(spy, png, Elsewhere); Check(!spy.Shifted && spy.Got != null, "any other program sees the drag as it is: " + spy);
        spy = new Spy(); DragOver(spy, zip, Editor); Check(!spy.Shifted && spy.Got != null, "so does VS Code for what its panel refuses: " + spy);
        spy = new Spy(); DragOver(spy, png, Editor, moves: 1, rest: 0); Check(spy.Seen.Contains(("over", 4u)) && spy.Seen.Last() == ("drop", 4u) && spy.Got != null, "a picture thrown in without stopping gets there too: " + spy);
        spy = new Spy(); DragOver(spy, md, Editor, moves: 1, rest: 0); Check(!spy.Shifted && spy.Got != null, "a text dropped in full flight is opened by the editor: " + spy);
        spy = new Spy(); DragOver(spy, md, Editor); Check(spy.Seen.Contains(("over", 5u)) && spy.Seen.Last() == ("drop", 4u), "and goes to the panel once the pointer rests: " + spy);
        spy = new Spy(); DragOver(spy, md, Editor, rest: 170); Check(spy.Seen.Last() == ("drop", 4u) && spy.Got != null, "released right after, the drop waits for the panel: " + spy);
        spy = new Spy(); DragOver(spy, png, Editor, keys: 1 | 8); Check(!spy.Shifted && spy.Got != null, "Ctrl held by the user wins: " + spy);
        spy = new Spy(); DragOver(spy, png, Elsewhere, keys: 1 | 4); Check(spy.Seen.All(s => (s.Keys & 4) != 0) && spy.Got != null, "Shift held by the user is passed on everywhere: " + spy); spy = new Spy(); left = DragOver(spy, png, Editor, keys: 1 | 4); Check(left, "and stays down afterwards"); Check(spy.Seen.All(s => (s.Keys & 4) != 0) && spy.Got != null, "and over VS Code too: " + spy);
        // In front of the editor for 400 ms, counted from the moment the drag first asks.
        var from = new System.Diagnostics.Stopwatch(); IntPtr Leaves(Native.POINT _) { from.Start(); return from.ElapsedMilliseconds < 400 ? new(1) : IntPtr.Zero; } spy = new Spy(); left = DragOver(spy, png, Leaves); Check(!left, "nothing left down there either"); Check(spy.Shifted && spy.Last == 0 && spy.Got != null, "leaving VS Code lets go of it: " + spy);
        from.Reset(); spy = new Spy(); DragOver(spy, png, Leaves, rest: 370, late: 1 | 4); lock (spy.Seen) Check(spy.Seen.Any(s => s == ("over", 5u)) && spy.Seen.Last() == ("drop", 0u), "even when Windows wrote ours in a message: " + spy);
        spy = new Spy { Effect = 0 }; DragOver(spy, png, Editor); Check(spy.Got == null && spy.Shifted, "refused by all: the drag ends all the same: " + spy);
    }

    static void TestShiftKinds()
    {
        foreach (var f in new[] { "a.png", "A.JPG", "b.webp", "c.pdf", "d.é.md", "Makefile", ".gitignore" }) Check(ShiftForEditors.Takes(@"C:\x.zip\" + f), "the panel takes " + f);
        foreach (var f in new[] { "a.zip", "b.xlsx", "c.docx", "folder", "png.exe", "x.png.lnk", "a.bmp" }) Check(!ShiftForEditors.Takes(@"C:\x.png\" + f), "the panel refuses " + f);
        Check(new ShellNames(new[] { @"C:\none.zip", @"C:\none.png" }).ForPanels && !new ShellNames(new[] { @"C:\none.zip" }).ForPanels, "one that it takes is enough");
        Check(ShiftForEditors.At(new Native.POINT(5, 5)) == IntPtr.Zero, "an ordinary window is no editor");
    }
}
