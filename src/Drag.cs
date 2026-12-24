using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>Pixels ready to hand to Windows: 32 bits, premultiplied, top row first.</summary>
sealed class Pixels
{
    public int[] Data; public int W, H;

    public static Pixels From(BitmapSource s)
    {
        if (s.Format != PixelFormats.Pbgra32) s = new FormatConvertedBitmap(s, PixelFormats.Pbgra32, null, 0);
        var p = new Pixels { W = s.PixelWidth, H = s.PixelHeight, Data = new int[s.PixelWidth * s.PixelHeight] };
        s.CopyPixels(p.Data, p.W * 4, 0); return p;
    }

    public IntPtr ToBitmap(IntPtr dc)
    {
        var bi = new Native.BITMAPINFOHEADER { Size = 40, Width = W, Height = -H, Planes = 1, BitCount = 32 };
        var bmp = Native.CreateDIBSection(dc, ref bi, 0, out var bits, IntPtr.Zero, 0);
        if (bmp != IntPtr.Zero) Marshal.Copy(Data, 0, bits, Data.Length);
        return bmp;
    }
}

/// <summary>What Windows calls some files. Can be prepared ahead, because asking may wait for a disk or a server.</summary>
sealed class ShellNames
{
    readonly List<IntPtr> ids = new();
    /// <summary>True when the Claude panel in VS Code would take at least one of them, and when one is a picture.</summary>
    public readonly bool ForPanels, AtOnce;
    public ShellNames(IEnumerable<string> paths) { foreach (var p in paths) { ForPanels |= ShiftForEditors.Takes(p); AtOnce |= ShiftForEditors.AtOnce(p); var id = Native.ILCreateFromPathW(p); if (id != IntPtr.Zero) ids.Add(id); } }
    ~ShellNames() { foreach (var id in ids) Native.ILFree(id); }

    /// <summary>
    /// The same object Explorer hands out, so every program that accepts files accepts it, even from several folders.
    /// Only files, never text: a terminal would paste the text and skip its own quoting. Null when nothing is left on disk.
    /// </summary>
    public IDataObject Data()
    {
        if (ids.Count == 0 || Native.SHCreateShellItemArrayFromIDLists((uint)ids.Count, ids.ToArray(), out var array) != 0) return null;
        Guid handler = new("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4"), iid = new("0000010e-0000-0000-C000-000000000046");
        var ok = array.BindToHandler(IntPtr.Zero, ref handler, ref iid, out var o) == 0;
        GC.KeepAlive(this); return ok ? (IDataObject)o : null;
    }
}

/// <summary>Drags real files out of Pouch. Always a copy: the original never moves, so a path pasted earlier stays valid.</summary>
static class DragOut
{
    const uint Copy = 1, Link = 4;
    const int Dropped = 0x40100, Cancelled = 0x40101, DefaultCursors = 0x40102;

    /// <summary>True while one of our own drags is on its way. Pouch never takes its own files back.</summary>
    public static bool Active => active;
    static volatile bool active;

    sealed class Source : Native.IDropSource
    {
        public Action<Native.POINT> Moved; public ShiftForEditors Shift;
        public int QueryContinueDrag(int escape, uint keys)
        {
            if (Moved != null && Native.GetCursorPos(out var p)) Moved(p);
            return escape != 0 || (keys & 2) != 0 ? Cancelled : (keys & 1) != 0 || Shift?.Ready() == false ? 0 : Dropped;
        }
        public int GiveFeedback(uint effect) => DefaultCursors;
    }

    /// <summary>Returns once the user lets go, while still pumping messages. True when some program took the files.</summary>
    public static bool Run(IntPtr window, ShellNames names, Pixels image, Action<Native.POINT> moved = null)
    {
        var data = names.Data();
        if (data == null) return false;
        if (image != null)
        {
            var bmp = image.ToBitmap(IntPtr.Zero); var taken = false;
            try
            {
                var helper = Native.Create<Native.IDragSourceHelper2>(Native.DragPictures); helper.SetFlags(1);
                var info = new Native.SHDRAGIMAGE { Size = new(image.W, image.H), Offset = new(image.W / 2, image.H / 2), Bitmap = bmp, ColorKey = 0xFFFFFFFF };
                taken = helper.InitializeFromBitmap(ref info, data) == 0;
            }
            // The picture is a nicety: without it, the files still go where they should.
            catch (Exception e) when (e is COMException or InvalidCastException) { Log.Write("drag picture", e); }
            if (!taken) Native.DeleteObject(bmp);
        }
        Native.ReleaseCapture(); active = true; using var shift = names.ForPanels ? new ShiftForEditors(names.AtOnce) : null;
        try { return Native.SHDoDragDrop(window, data, new Source { Moved = moved, Shift = shift }, Copy | Link, out var effect) == Dropped && effect != 0; }
        finally { active = false; }
    }

    /// <summary>Does this drag carry files? Only asks, because listing them can take the other program a long time.</summary>
    public static bool HasFiles(IDataObject data) { var f = Files; return data.QueryGetData(ref f) == 0; }

    static FORMATETC Files => new() { cfFormat = 15, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };

    public static string[] FilesIn(IDataObject data)
    {
        if (!HasFiles(data)) return Array.Empty<string>();
        var f = Files;
        data.GetData(ref f, out var m);
        try
        {
            var n = Native.DragQueryFileW(m.unionmember, 0xFFFFFFFF, null, 0); var list = new string[n];
            for (uint i = 0; i < n; i++) { var s = new StringBuilder((int)Native.DragQueryFileW(m.unionmember, i, null, 0) + 1); Native.DragQueryFileW(m.unionmember, i, s, (uint)s.Capacity); list[i] = s.ToString(); }
            return list;
        }
        finally { Native.ReleaseStgMedium(ref m); }
    }
}

/// <summary>Receives files dropped on a plain window, with the usual Windows drag picture.</summary>
sealed class DropIn : Native.IDropTarget
{
    readonly IntPtr window;
    readonly Action<bool> over;
    readonly Action<string[]> dropped;
    readonly Native.IDropTargetHelper helper;
    bool ok;

    public DropIn(IntPtr window, Action<bool> over, Action<string[]> dropped)
    {
        this.window = window; this.over = over; this.dropped = dropped;
        try { helper = Native.Create<Native.IDropTargetHelper>(Native.DragPictures); } catch (Exception e) when (e is COMException or InvalidCastException) { Log.Write("drop picture", e); }
    }

    public int DragEnter(IDataObject data, uint keys, Native.POINT p, ref uint effect)
    {
        ok = !DragOut.Active && DragOut.HasFiles(data); effect = Effect(effect);
        helper?.DragEnter(window, data, ref p, effect); if (ok) over(true); return 0;
    }
    // Asking for a link never moves nor copies the file: we only remember where it is.
    uint Effect(uint allowed) => !ok ? 0 : (allowed & 4) != 0 ? 4u : allowed & 1;
    public int DragOver(uint keys, Native.POINT p, ref uint effect) { effect = Effect(effect); helper?.DragOver(ref p, effect); return 0; }
    public int DragLeave() { helper?.DragLeave(); over(false); return 0; }
    public int Drop(IDataObject data, uint keys, Native.POINT p, ref uint effect)
    {
        effect = Effect(effect); helper?.Drop(data, ref p, effect); over(false);
        if (ok && DragOut.FilesIn(data) is { Length: > 0 } files) dropped(files);
        return 0;
    }
}
