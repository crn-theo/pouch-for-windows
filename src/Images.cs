using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>Clipboard bitmaps to images and PNG files.</summary>
static class Dib
{
    /// <summary>Reads a CF_DIB or CF_DIBV5 block. Null when it is damaged or of an unknown kind.</summary>
    public static BitmapSource Decode(byte[] d)
    {
        if (d == null || d.Length < 40) return null;
        int header = BitConverter.ToInt32(d, 0), w = BitConverter.ToInt32(d, 4), h = BitConverter.ToInt32(d, 8), bpp = BitConverter.ToInt16(d, 14), comp = BitConverter.ToInt32(d, 16);
        var topDown = h < 0; h = Math.Abs(h);
        if (header < 40 || header > 1024 || w <= 0 || h <= 0 || w > 65535 || h > 65535) return null;
        return bpp == 32 && comp is 0 or 3 or 6 ? Decode32(d, header, w, h, topDown, comp) : DecodeAsFile(d, header, bpp, comp);
    }

    static BitmapSource Decode32(byte[] d, int header, int w, int h, bool topDown, int comp)
    {
        uint r = 0xFF0000, g = 0xFF00, b = 0xFF, a = 0;
        var offset = header;
        if (comp != 0)
        {
            // The colour masks sit inside V4 and V5 headers, and right after a plain one.
            if (d.Length < 52) return null;
            r = BitConverter.ToUInt32(d, 40); g = BitConverter.ToUInt32(d, 44); b = BitConverter.ToUInt32(d, 48);
            if (header == 40) offset += comp == 6 ? 16 : 12;
        }
        if (header >= 56) a = BitConverter.ToUInt32(d, 52);
        if (r != 0xFF0000 || g != 0xFF00 || b != 0xFF) return DecodeAsFile(d, header, 32, comp);
        var stride = w * 4; var total = (long)stride * h;
        if (d.Length < offset + total) return null;
        var px = new byte[total];
        for (var y = 0; y < h; y++) Buffer.BlockCopy(d, offset + (topDown ? y : h - 1 - y) * stride, px, y * stride, stride);
        var alpha = false;
        if (a == 0xFF000000) for (var i = 3; i < px.Length; i += 4) if (px[i] != 0) { alpha = true; break; }
        if (!alpha) for (var i = 3; i < px.Length; i += 4) px[i] = 255;
        var s = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
        s.Freeze(); return s;
    }

    /// <summary>Everything else goes through the Windows BMP reader, with the missing file header added.</summary>
    static BitmapSource DecodeAsFile(byte[] d, int header, int bpp, int comp)
    {
        int used = BitConverter.ToInt32(d, 32), palette = bpp <= 8 ? (used > 0 ? used : 1 << bpp) * 4 : used * 4, masks = header == 40 && comp == 3 ? 12 : 0;
        var bmp = new byte[14 + d.Length];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        BitConverter.GetBytes(14 + header + palette + masks).CopyTo(bmp, 10);
        d.CopyTo(bmp, 14);
        try
        {
            using var m = new MemoryStream(bmp);
            var f = BitmapFrame.Create(m, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad); f.Freeze(); return f;
        }
        catch (Exception e) when (Pictures.IsDecodeError(e)) { return null; }
    }

    public static byte[] ToPng(BitmapSource s)
    {
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(s));
        using var m = new MemoryStream(); e.Save(m); return m.ToArray();
    }

    /// <summary>
    /// The same picture as a CF_DIB block, for programs that do not read PNG: 24 bits, bottom row first,
    /// transparency laid over white. It is the plainest kind, the one Word, Paint and the rest all agree on.
    /// </summary>
    public static byte[] Encode(BitmapSource s)
    {
        var c = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0);
        int w = c.PixelWidth, h = c.PixelHeight, from = w * 4, to = (w * 3 + 3) & ~3;
        var px = new byte[from * h]; c.CopyPixels(px, from, 0);
        var d = new byte[40 + to * h];
        BitConverter.GetBytes(40).CopyTo(d, 0); BitConverter.GetBytes(w).CopyTo(d, 4); BitConverter.GetBytes(h).CopyTo(d, 8);
        BitConverter.GetBytes((short)1).CopyTo(d, 12); BitConverter.GetBytes((short)24).CopyTo(d, 14); BitConverter.GetBytes(to * h).CopyTo(d, 20);
        for (var y = 0; y < h; y++)
            for (int x = 0, i = y * from, o = 40 + (h - 1 - y) * to; x < w; x++, i += 4, o += 3)
            {
                int a = px[i + 3];
                if (a == 255) { d[o] = px[i]; d[o + 1] = px[i + 1]; d[o + 2] = px[i + 2]; }
                else for (var k = 0; k < 3; k++) d[o + k] = (byte)((px[i + k] * a + 255 * (255 - a) + 127) / 255);
            }
        return d;
    }

    /// <summary>Same pixels, same text, whatever the file format: tells a screenshot seen twice.</summary>
    public static string Fingerprint(BitmapSource s)
    {
        var c = new FormatConvertedBitmap(s, PixelFormats.Bgr24, null, 0); var stride = c.PixelWidth * 3;
        var px = new byte[stride * c.PixelHeight]; c.CopyPixels(px, stride, 0);
        using var sha = System.Security.Cryptography.SHA256.Create();
        return c.PixelWidth + "x" + c.PixelHeight + ":" + System.Convert.ToBase64String(sha.ComputeHash(px));
    }
}

/// <summary>Thumbnails and large previews, made in the background.</summary>
static class Pictures
{
    const long MaxPixels = 120_000_000;
    /// <summary>Files on a server have a line of their own: one that does not answer must not hold up the others.</summary>
    static readonly Lazy<BlockingCollection<Action>> Near = new(() => Line("thumbnails", Math.Max(1, Math.Min(3, Environment.ProcessorCount / 2)))), Far = new(() => Line("thumbnails from servers", 1));
    static void Queue(string path, Action job) => (Files.IsRemote(path) ? Far : Near).Value.Add(job);
    /// <summary>Pages are drawn one at a time by the second process: whoever waits for them must not keep a picture waiting.</summary>
    static readonly Lazy<BlockingCollection<Action>> Drawn = new(() => Line("pages", 1));

    static BlockingCollection<Action> Line(string name, int hands)
    {
        // The shell thumbnail services are COM objects that expect a single-threaded apartment.
        var jobs = new BlockingCollection<Action>();
        for (var n = 0; n < hands; n++)
        {
            var t = new Thread(() => { Native.OleInitialize(IntPtr.Zero); foreach (var job in jobs.GetConsumingEnumerable()) try { job(); } catch (Exception e) { Log.Write("thumbnail", e); } }) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }
        return jobs;
    }

    public static bool IsDecodeError(Exception e) => e is NotSupportedException or FileFormatException or IOException or ArgumentException or OverflowException or COMException or UnauthorizedAccessException or InvalidOperationException or OutOfMemoryException;

    /// <summary>Loads a picture at least "px" wide or high, then hands it over on the UI thread. When "passed" says that nobody waits for it any more, nothing happens.</summary>
    public static void Load(string path, int px, Dispatcher ui, Action<BitmapSource, bool> done, Func<bool> passed = null) =>
        Queue(path, () => { if (passed?.Invoke() == true) return; var (image, real) = Get(path, px); ui.BeginInvoke(new Action(() => done(image, real))); });

    /// <summary>Short side of the small pictures, in pixels. Larger on a dense screen, so that a close crop stays sharp.</summary>
    public static volatile int MiniSize = 190;

    /// <summary>A small picture with the part of it worth showing, and its real size. Null for a file that is not a picture or a film: those get a cover with their name.</summary>
    /// <remarks>When "passed" says that nobody is waiting for it any more, nothing is read and "skipped" is called instead.</remarks>
    public static void LoadMini(string path, Dispatcher ui, Func<bool> passed, Action skipped, Action<BitmapSource, Rect, int, int> done) => Queue(path, () =>
    {
        if (passed()) { ui.BeginInvoke(skipped); return; }
        var (image, real) = FileKinds.IsPicture(path) ? Get(path, MiniSize, icons: false) : (null, false); if (!real) image = null;
        var focus = image != null ? Focus.Find(image, Mini.Ratio) : Rect.Empty; (int W, int H)? size = image == null ? null : Measure(path) ?? (image.PixelWidth, image.PixelHeight);
        ui.BeginInvoke(new Action(() => done(image, focus, size?.W ?? 0, size?.H ?? 0)));
    });

    /// <summary>The beginning of a document.</summary>
    public static void LoadSheet(string path, Dispatcher ui, Action<Sheet> done) => Queue(path, () => { var s = Reader.Read(path); ui.BeginInvoke(new Action(() => done(s))); });

    /// <summary>The first page of a PDF, this many pixels wide, and how many there are, or the first slide of a presentation as it was saved. Null when there is none, for example without the password.</summary>
    public static void LoadPage(string path, int wide, Dispatcher ui, Action<BitmapSource, int> done, Func<bool> passed = null) => Drawn.Value.Add(() =>
    {
        if (passed?.Invoke() == true) return;
        (BitmapSource Page, int Of)? p = null; try { if (!Files.IsRemote(path) && !FolderWatch.IsOnlineOnly(File.GetAttributes(path))) p = path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? Scribe.FirstPage(path, wide) : Reader.Slide(path) is { } b && Picture(b) is { } slide ? (slide, 0) : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        ui.BeginInvoke(new Action(() => done(p?.Page, p?.Of ?? 0)));
    });

    /// <summary>A sharper picture for the large place on the wall, with the part to show there.</summary>
    public static void LoadLarge(string path, int px, double ratio, Dispatcher ui, Action<BitmapSource, Rect> done) => Queue(path, () =>
    {
        var (image, real) = Get(path, px, icons: false); if (!real) image = null;
        var part = image != null ? Focus.Find(image, ratio, closest: 0.6) : Rect.Empty; ui.BeginInvoke(new Action(() => done(image, part)));
    });

    /// <summary>Real is false when all we have is the icon of the file type.</summary>
    public static (BitmapSource Image, bool Real) Get(string path, int px, bool icons = true)
    {
        try
        {
            if (FolderWatch.IsOnlineOnly(File.GetAttributes(path))) return (icons ? Shell(path, px, 4) : null, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return (null, false); }
        if (FileKinds.IsImage(path) && Decode(path, px) is { } own) return (own, true);
        if (Shell(path, px, 8) is { } thumb) return (thumb, true);
        return (icons ? Shell(path, px, 4) : null, false);
    }

    static bool EndsWell(byte[] p)
    {
        // The clipboard rounds sizes up, so the end marker may be followed by a few stray bytes.
        for (var i = p.Length - 8; i >= Math.Max(8, p.Length - 4096); i--) if (p[i] == 'I' && p[i + 1] == 'E' && p[i + 2] == 'N' && p[i + 3] == 'D') return true;
        return false;
    }

    /// <summary>True for real PNG bytes: a JPEG that was only renamed must not be handed out as a PNG.</summary>
    public static bool IsPng(byte[] b) => b != null && b.Length > 24 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G';

    public static BitmapSource FromPng(byte[] png)
    {
        // A PNG cut short still opens, half empty. Its last chunk tells whether it is all there.
        if (png == null || png.Length < 24 || !EndsWell(png)) return null;
        try { using var m = new MemoryStream(png); var f = BitmapFrame.Create(m, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad); f.Freeze(); return f; }
        catch (Exception e) when (IsDecodeError(e)) { return null; }
    }

    /// <summary>The picture at full size, fetched first when it is only online.</summary>
    public static BitmapSource Full(string path) => FileKinds.IsImage(path) ? Decode(path, int.MaxValue) : null;

    /// <summary>The picture at full size, or null when it is not one, too large, or only online.</summary>
    public static BitmapSource Whole(string path)
    {
        try { return FileKinds.IsImage(path) && !FolderWatch.IsOnlineOnly(File.GetAttributes(path)) ? Decode(path, int.MaxValue) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Size in pixels as shown on screen, or null when the file is not a readable picture.</summary>
    public static (int W, int H)? Measure(string path)
    {
        try
        {
            if (FolderWatch.IsOnlineOnly(File.GetAttributes(path))) return null;
            using var s = Open(path);
            var f = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            return Turn(f) is 90 or 270 ? (f.PixelHeight, f.PixelWidth) : (f.PixelWidth, f.PixelHeight);
        }
        catch (Exception e) when (IsDecodeError(e)) { return null; }
    }

    // Never locks the file: the user can still rename or delete it while we read.
    static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    static BitmapSource Picture(byte[] b)
    {
        try { using var m = new MemoryStream(b); var f = BitmapFrame.Create(m, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad); f.Freeze(); return f; } catch (Exception e) when (IsDecodeError(e)) { return null; }
    }

    public static byte[] Bytes(string path) { using var s = Open(path); using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }

    static BitmapSource Decode(string path, int px)
    {
        try
        {
            using var s = Open(path);
            var f = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            int w = f.PixelWidth, h = f.PixelHeight, turn = Turn(f);
            if ((long)w * h > MaxPixels) return null;
            s.Position = 0;
            var b = new BitmapImage();
            b.BeginInit(); b.StreamSource = s; b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            // Fit the short side, but never decode more than four times the target on the long one.
            if (Math.Min(w, h) > px) { if (w < h) b.DecodePixelWidth = px; else b.DecodePixelHeight = px; }
            b.EndInit();
            BitmapSource r = b;
            if (turn != 0) r = Own(new TransformedBitmap(b, new RotateTransform(turn)));
            if (r.CanFreeze) r.Freeze();
            return r;
        }
        catch (Exception e) when (IsDecodeError(e)) { return null; }
    }

    /// <summary>The same picture with pixels of its own. A CachedBitmap would hold on to the one it was made from: every small screenshot would keep its large one in memory.</summary>
    public static BitmapSource Own(BitmapSource s)
    {
        var stride = (s.PixelWidth * s.Format.BitsPerPixel + 7) / 8; var px = new byte[stride * s.PixelHeight]; s.CopyPixels(px, stride, 0);
        var own = BitmapSource.Create(s.PixelWidth, s.PixelHeight, 96, 96, s.Format, s.Palette, px, stride); own.Freeze(); return own;
    }

    /// <summary>Phones store photos sideways and note the rotation next to them.</summary>
    static int Turn(BitmapFrame f)
    {
        try
        {
            return f.Metadata is BitmapMetadata m && m.ContainsQuery("System.Photo.Orientation") && m.GetQuery("System.Photo.Orientation") is ushort o ? o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 } : 0;
        }
        catch (Exception e) when (IsDecodeError(e)) { return 0; }
    }

    static BitmapSource Shell(string path, int px, int flags)
    {
        var bmp = IntPtr.Zero;
        try
        {
            Native.SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(Native.IShellItemImageFactory).GUID, out var item);
            if (item == null || item.GetImage(new Native.SIZE(px, px), flags, out bmp) != 0) return null;
            return FromHBitmap(bmp);
        }
        catch (Exception e) when (IsDecodeError(e)) { return null; }
        finally { if (bmp != IntPtr.Zero) Native.DeleteObject(bmp); }
    }

    /// <summary>Keeps the transparency that the built-in WPF conversion throws away.</summary>
    static BitmapSource FromHBitmap(IntPtr h)
    {
        if (Native.GetObject(h, Marshal.SizeOf<Native.BITMAP>(), out var b) == 0) return null;
        BitmapSource s;
        if (b.BitsPixel == 32 && b.Bits != IntPtr.Zero)
        {
            var px = new byte[b.WidthBytes * b.Height];
            for (var y = 0; y < b.Height; y++) Marshal.Copy(b.Bits + (b.Height - 1 - y) * b.WidthBytes, px, y * b.WidthBytes, b.WidthBytes);
            s = BitmapSource.Create(b.Width, b.Height, 96, 96, PixelFormats.Pbgra32, null, px, b.WidthBytes);
        }
        else s = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        s.Freeze(); return s;
    }
}
