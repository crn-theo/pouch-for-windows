using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>One clipboard format and its content.</summary>
readonly record struct Block(uint Format, byte[] Bytes);

/// <summary>A picture that another program just put on the clipboard.</summary>
sealed class Snap
{
    public BitmapSource Image;
    public byte[] Png;
    public uint Sequence;
    /// <summary>What was read and a digest of it, to recognise the same content later.</summary>
    public uint Format; public ulong Digest;
    /// <summary>False for a picture copied out of a browser, a chat or an editor.</summary>
    public bool IsScreenshot;
}

/// <summary>What we put on the clipboard, and what the names of the formats are.</summary>
static class Formats
{
    static uint Reg(string s) => Native.RegisterClipboardFormatW(s);
    public const uint Dib = 8, Text = 13, Files = 15, DibV5 = 17;
    public static readonly uint Png = Reg("PNG"), Html = Reg("HTML Format"), Rtf = Reg("Rich Text Format"), Effect = Reg("Preferred DropEffect");
    public static readonly uint Marker = Reg("Pouch.Origin");
    public static readonly uint NoMonitor = Reg("ExcludeClipboardContentFromMonitorProcessing"), InHistory = Reg("CanIncludeInClipboardHistory"), InCloud = Reg("CanUploadToCloudClipboard"), ViewerIgnore = Reg("Clipboard Viewer Ignore");

    static readonly byte[] Yes = { 1, 0, 0, 0 }, No = { 0, 0, 0, 0 };

    /// <summary>Files, exactly like a copy in Explorer. Terminals turn them into a path, chats and mails into an attachment.</summary>
    public static IEnumerable<Block> ForFiles(IReadOnlyList<string> paths)
    {
        yield return new(Marker, Yes);
        var list = Encoding.Unicode.GetBytes(string.Join("\0", paths) + "\0\0");
        var drop = new byte[20 + list.Length]; drop[0] = 20; drop[16] = 1;
        Buffer.BlockCopy(list, 0, drop, 20, list.Length);
        yield return new(Files, drop);
        yield return new(Effect, Yes); // copy, never move
    }

    /// <summary>The picture itself, for programs that want pixels. PNG first: order matters to Word.</summary>
    public static IEnumerable<Block> ForPicture(BitmapSource image, byte[] png)
    {
        if (png != null) yield return new(Png, png);
        if (image != null) yield return new(Dib, Pouch.Dib.Encode(image));
    }

    /// <summary>A path is private enough to stay out of the synced clipboard.</summary>
    public static IEnumerable<Block> ForText(string text)
    {
        yield return new(Marker, Yes);
        yield return new(Text, Encoding.Unicode.GetBytes(text + "\0"));
        yield return new(InCloud, No);
    }

    /// <summary>Added when we touch the clipboard without being asked, so nothing shows up twice in Win+V.</summary>
    public static IEnumerable<Block> Quiet() { yield return new(NoMonitor, Yes); yield return new(InHistory, No); yield return new(InCloud, No); yield return new(ViewerIgnore, Yes); }
}

/// <summary>The few clipboard calls we need, so that the rules can be tested without touching the real one.</summary>
interface IClip
{
    uint Sequence { get; }
    bool Has(uint format);
    /// <summary>Program that filled the clipboard, "" when Windows does not know any more.</summary>
    string Owner { get; }
    bool Open();
    void Close();
    /// <summary>Only while open, like Replace.</summary>
    byte[] Read(uint format);
    bool Replace(IReadOnlyList<Block> blocks);
    /// <summary>False once another program has written after us.</summary>
    bool Ours { get; }
}

sealed class WindowsClip : IClip
{
    readonly Func<IntPtr> window;
    public WindowsClip(Func<IntPtr> window) => this.window = window;

    public uint Sequence => Native.GetClipboardSequenceNumber();
    public bool Has(uint f) => Native.IsClipboardFormatAvailable(f);
    public string Owner => Native.ProcessName(Native.GetClipboardOwner());
    public void Close() => Native.CloseClipboard();
    public bool Ours => Native.GetClipboardOwner() == window();

    public bool Open()
    {
        for (int wait = 2, total = 0; ; wait = Math.Min(wait * 2, 100))
        {
            if (Native.OpenClipboard(window())) return true;
            if (total >= 600) return false;
            Thread.Sleep(wait); total += wait;
        }
    }

    public byte[] Read(uint f)
    {
        if (!Has(f)) return null;
        var h = Native.GetClipboardData(f); if (h == IntPtr.Zero) return null;
        var p = Native.GlobalLock(h); if (p == IntPtr.Zero) return null;
        try
        {
            var n = Native.GlobalSize(h).ToUInt64(); if (n is 0 or > 1_000_000_000) return null;
            var b = new byte[n]; Marshal.Copy(p, b, 0, b.Length); return b;
        }
        finally { Native.GlobalUnlock(h); }
    }

    public bool Replace(IReadOnlyList<Block> blocks)
    {
        // Everything is allocated first, so a failure never leaves the clipboard empty.
        var ready = new List<(uint F, IntPtr H)>();
        try
        {
            foreach (var b in blocks)
            {
                var h = Native.GlobalAlloc(2, new UIntPtr((uint)b.Bytes.Length)); if (h == IntPtr.Zero) return false;
                ready.Add((b.Format, h));
                Marshal.Copy(b.Bytes, 0, Native.GlobalLock(h), b.Bytes.Length); Native.GlobalUnlock(h);
            }
            if (!Native.EmptyClipboard()) return false;
            // From here on Windows owns the memory it accepted.
            for (var i = 0; i < ready.Count; i++) if (Native.SetClipboardData(ready[i].F, ready[i].H) != IntPtr.Zero) ready[i] = (ready[i].F, IntPtr.Zero);
            return ready.All(r => r.H == IntPtr.Zero);
        }
        finally { foreach (var r in ready) if (r.H != IntPtr.Zero) Native.GlobalFree(r.H); }
    }
}

/// <summary>Decides what to do with something another program copied.</summary>
static class ClipRules
{
    public enum Outcome { Ignore, Later, Files, Picture }

    // Pictures copied from these are not screenshots. Anything unknown is treated as a capture tool,
    // because losing a screenshot is worse than keeping a picture the user sees and can remove.
    static readonly HashSet<string> NotCaptureTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "msedgewebview2", "firefox", "brave", "opera", "vivaldi", "arc", "zen", "WINWORD", "EXCEL", "POWERPNT", "OUTLOOK", "olk", "ONENOTE", "soffice.bin",
        "Photoshop", "Illustrator", "mspaint", "PaintDotNet", "gimp", "krita", "Figma", "Canva", "Affinity", "Photos", "Microsoft.Photos", "Discord", "Slack", "ms-teams", "Teams", "WhatsApp", "WhatsApp.Root", "Telegram", "Signal", "claude", "ChatGPT", "Code", "Cursor", "Notion", "Obsidian",
    };

    // And these always make screenshots, whatever else they put beside the picture.
    static readonly HashSet<string> CaptureTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "Greenshot", "ShareX", "SnippingTool", "ScreenClippingHost", "SnagitCapture", "SnagitEditor", "Snagit32", "Lightshot", "flameshot", "picpick", "Snipaste", "ksnip", "CleanShot", "monosnap", "Gyazowin",
    };

    /// <summary>A quick digest: the length and some sixty thousand bytes spread over the whole.</summary>
    static ulong Digest(byte[] b)
    {
        var h = 14695981039346656037UL ^ (ulong)b.Length; var step = Math.Max(1, b.Length / 65536);
        for (var i = 0; i < b.Length; i += step) h = (h ^ b[i]) * 1099511628211UL;
        return h;
    }

    /// <summary>True while the clipboard still holds this very picture. Only while open. The number alone is not enough: it also moves when a tool delivers a picture it had only promised.</summary>
    public static bool StillHolds(IClip c, Snap s) => c.Sequence == s.Sequence || !c.Has(Formats.Marker) && c.Read(s.Format) is { } b && Digest(b) == s.Digest;

    public static Outcome Examine(IClip c, out Snap snap, out List<string> files)
    {
        snap = null; files = null;
        if (c.Has(Formats.Marker)) return Outcome.Ignore;
        bool isFiles = c.Has(Formats.Files), isPicture = c.Has(Formats.Png) || c.Has(Formats.DibV5) || c.Has(Formats.Dib);
        // Spreadsheet cells and formatted text also carry a picture of themselves. They are not pictures.
        if (!isFiles && (!isPicture || c.Has(Formats.Text) || c.Has(Formats.Rtf))) return Outcome.Ignore;
        var tool = c.Owner; var web = c.Has(Formats.Html); byte[] png, dib; uint seq, dibFormat = c.Has(Formats.DibV5) ? Formats.DibV5 : Formats.Dib;
        if (!c.Open()) return Outcome.Later;
        try
        {
            // Password managers and private windows mark what must not be kept.
            if (c.Has(Formats.NoMonitor) || c.Has(Formats.ViewerIgnore) || c.Read(Formats.InHistory) is { Length: >= 4 } v && BitConverter.ToInt32(v, 0) == 0) return Outcome.Ignore;
            if (isFiles) { files = Paths(c.Read(Formats.Files)); return files.Count > 0 ? Outcome.Files : Outcome.Ignore; }
            png = c.Read(Formats.Png); dib = c.Read(dibFormat);
            if (dib == null && dibFormat != Formats.Dib) dib = c.Read(dibFormat = Formats.Dib);
            // Asked last: reading can make the owner deliver, and that counts as a change.
            seq = c.Sequence;
        }
        finally { c.Close(); }
        var image = Pictures.FromPng(png);
        if (image == null) { png = null; image = Dib.Decode(dib); }
        if (image == null) return Outcome.Later;
        snap = new Snap
        {
            Image = image, Png = png ?? Dib.ToPng(image), Sequence = seq, Format = png != null ? Formats.Png : dibFormat, Digest = Digest(png ?? dib),
            IsScreenshot = CaptureTools.Contains(tool) || !web && !NotCaptureTools.Contains(tool),
        };
        return Outcome.Picture;
    }

    public static List<string> Paths(byte[] drop)
    {
        var list = new List<string>(); if (drop == null || drop.Length < 22) return list;
        var at = BitConverter.ToInt32(drop, 0); if (at < 20 || at >= drop.Length) return list;
        var text = drop[16] != 0 ? Encoding.Unicode.GetString(drop, at, drop.Length - at) : Encoding.Default.GetString(drop, at, drop.Length - at);
        foreach (var p in text.Split('\0')) { if (p.Length == 0 || list.Count >= 500) break; list.Add(p); }
        return list;
    }
}

/// <summary>
/// Reads and writes the clipboard on a thread of its own: reading what another program copied can block for seconds.
/// </summary>
sealed class ClipboardHub : IDisposable
{
    /// <summary>Raised on the clipboard thread.</summary>
    public event Action<Snap> Picture;
    public event Action<IReadOnlyList<string>> FilesCopied;
    /// <summary>Another program changed the clipboard. Comes before Picture.</summary>
    public event Action Replaced;

    readonly MessageThread thread;
    readonly IClip clip;
    readonly System.Threading.Timer again;
    uint seen;
    volatile uint last;
    int tries;
    /// <summary>Which clipboard this is, and the last one that we wrote ourselves.</summary>
    public uint Sequence => clip.Sequence;
    public uint Last => last;
    public volatile bool Enabled = true;

    /// <summary>Tests hand over a clipboard of their own, so that the user's one is never touched.</summary>
    public ClipboardHub(IClip other = null)
    {
        thread = new MessageThread("clipboard", (m, _, _) => { if (m != Native.WM_CLIPBOARDUPDATE) return null; tries = 0; Changed(); return IntPtr.Zero; });
        clip = other ?? new WindowsClip(() => thread.Window); again = new System.Threading.Timer(_ => thread.Post(Changed));
        thread.Post(() => { seen = clip.Sequence; if (other == null) Native.AddClipboardFormatListener(thread.Window); });
    }

    void Changed()
    {
        var seq = clip.Sequence;
        if (seq == seen) return;
        if (tries == 0) Replaced?.Invoke();
        if (!Enabled) { seen = seq; return; }
        switch (ClipRules.Examine(clip, out var snap, out var files))
        {
            case ClipRules.Outcome.Picture: seen = snap.Sequence; Picture?.Invoke(snap); break;
            case ClipRules.Outcome.Files: seen = seq; FilesCopied?.Invoke(files); break;
            case ClipRules.Outcome.Ignore: seen = seq; break;
            // Capture tools sometimes promise a picture before it is ready.
            case ClipRules.Outcome.Later when tries++ < 4: again.Change(150 * tries, Timeout.Infinite); break;
            default: seen = seq; Log.Write("a copied picture could not be read"); break;
        }
    }

    /// <summary>
    /// Replaces the clipboard. With "still", only if it says that the clipboard has not moved on in the meantime.
    /// "done" gets the new sequence number, or 0 when nothing was written, on the clipboard thread.
    /// </summary>
    public void Put(Func<IEnumerable<Block>> build, Func<IClip, bool> still = null, Action<uint> done = null) => thread.Post(() =>
    {
        uint seq = 0;
        try { seq = Write(clip, build, still); }
        catch (Exception e) { Log.Write("writing the clipboard", e); }
        if (seq != 0) seen = last = seq;
        done?.Invoke(seq);
    });

    public static uint Write(IClip c, Func<IEnumerable<Block>> build, Func<IClip, bool> still = null)
    {
        // Prepared before opening, so that nobody waits for us.
        var blocks = build().ToList();
        if (!c.Open()) return 0;
        // Nobody else can copy while it is open, so this look cannot be wrong.
        try { if (still != null && !still(c) || !c.Replace(blocks)) return 0; }
        finally { c.Close(); }
        // A program that was waiting for its turn can write in this very instant. Its copy is not ours, and it must be looked at.
        var seq = c.Sequence; return c.Ours ? seq : 0;
    }

    public void Dispose() { again.Dispose(); thread.Post(() => Native.RemoveClipboardFormatListener(thread.Window)); thread.Dispose(); }
}

/// <summary>
/// The window of Windows in which the user chooses a file to open. It belongs to another program, which may be busy: nothing here waits for its answer.
/// Verified on Windows 11: the box for the name is 1148 in every Open window, 1152 in one that picks a folder, 1001 and elsewhere in a Save window.
/// </summary>
static class Picker
{
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int InternalGetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int LoadStringW(IntPtr module, uint id, StringBuilder s, int n);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibraryExW(string name, IntPtr file, uint flags);
    [DllImport("kernel32")] static extern bool FreeLibrary(IntPtr module);

    static bool IsDialog(IntPtr h) => Native.ClassOf(h) == "#32770";
    static bool HasBox(IntPtr h) => Native.ClassOf(Native.GetDlgItem(h, 1148)) == "ComboBoxEx32";
    static IntPtr Box(IntPtr h) => Native.FindWindowExW(Native.FindWindowExW(Native.GetDlgItem(h, 1148), IntPtr.Zero, "ComboBox", null), IntPtr.Zero, "Edit", null);

    public static bool Is(IntPtr h)
    {
        // All of them start with both boxes, for an instant. The one for folders goes away once Windows has made up its mind.
        if (!IsDialog(h) || !Native.IsWindowVisible(h) || !HasBox(h) || Native.GetDlgItem(h, 1152) != IntPtr.Zero) return false;
        if (Native.FindWindowExW(h, IntPtr.Zero, "DUIViewWndClassName", null) != IntPtr.Zero) return true;
        // In the old style, Open and Save only differ by their words. Without the very word of Windows, it is not for us.
        var s = new StringBuilder(80); InternalGetWindowText(Native.GetDlgItem(h, 1), s, 80); return s.Length > 0 && Plain(s) == Open.Value;
    }

    /// <summary>Not an Open window, but it may still become one: they come to the front before they are finished.</summary>
    public static bool MayBecome(IntPtr h) => IsDialog(h) && (!Native.IsWindowVisible(h) || HasBox(h)) && !Is(h);

    static string Plain(StringBuilder s) => s.ToString().Replace("&", "").Trim();
    /// <summary>"Open", in the language of Windows, from where its own windows take it.</summary>
    static readonly Lazy<string> Open = new(() =>
    {
        var m = LoadLibraryExW("comdlg32.dll", IntPtr.Zero, 0x800); if (m == IntPtr.Zero) return null;
        var s = new StringBuilder(80); LoadStringW(m, 370, s, 80); FreeLibrary(m); return Plain(s);
    });

    /// <summary>
    /// The box takes 259 letters and cuts the rest without a word: the last files would be forgotten, or a long path refused. So it is asked to take more.
    /// False when it cannot be asked, as with a program running as administrator.
    /// </summary>
    public static bool MakeRoom(IntPtr h, string text) => text.Length < 260 || Native.PostMessageW(Box(h), 0xC5, new IntPtr(Math.Max(32767, text.Length)), IntPtr.Zero);

    /// <summary>Moves the keyboard into the box, with what it holds selected: the user may have been in the list of files, where a pasted path is lost.</summary>
    public static void Aim(IntPtr h) => Native.PostMessageW(h, 0x28, Box(h), new IntPtr(1));
}

/// <summary>
/// Makes Ctrl+V give the file path in a terminal and the picture or file everywhere else. A terminal cannot do anything
/// with a bare picture, so when one comes to the front, and only while the clipboard still holds our item, the file is added next to it.
/// A window that asks for a file to open gets the path alone: it takes no file in its name box, and one pasted in its list would be copied into that folder.
/// </summary>
sealed class TerminalPaste
{
    public enum Kind { None, TakesFiles, TextOnly, Picker }

    /// <summary>What the clipboard holds for us, and what was added to it so far. "Stale" means it names a file that moved since.</summary>
    sealed class Held { public Func<IClip, bool> Still; public string[] Paths; public Func<IEnumerable<Block>> Picture; public string Text; public bool HasFiles, Busy, Stale; public int Tries; }

    readonly ClipboardHub hub;
    readonly Func<bool> on;
    readonly object gate = new();
    Held held;

    /// <summary>These paths went out with the clipboard, and another window may have come to the front in the meantime. Clipboard thread.</summary>
    public event Action<string[]> Settled;
    /// <summary>Another program kept the clipboard to itself: worth another try in a moment. Clipboard thread.</summary>
    public event Action Refused;
    /// <summary>This window is not finished yet: worth another look after so many milliseconds.</summary>
    public event Action<IntPtr, int> Unsure;
    IntPtr asked; int looks;

    public TerminalPaste(ClipboardHub hub, Func<bool> on) { this.hub = hub; this.on = on; }

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>A picture someone copied, now also a file.</summary>
    public void Remember(Snap s, string file)
    {
        // This may be remembered for hours. The PNG is enough: the pixels, ten times larger, are used while someone else still has them and read again after that.
        var png = s.Png; var pixels = new WeakReference<BitmapSource>(s.Image); s.Image = null;
        lock (gate) held = new Held { Still = c => ClipRules.StillHolds(c, s), Paths = new[] { file }, Picture = () => Formats.ForPicture(pixels.TryGetTarget(out var image) ? image : Pictures.FromPng(png), png) };
    }
    /// <summary>Files we put on the clipboard ourselves, with their pixels when they had some. "text" when only their paths went there.</summary>
    public void Remember(uint seq, string[] files, Func<IEnumerable<Block>> picture = null, string text = null) { lock (gate) held = new Held { Still = c => c.Sequence == seq, Paths = files, Picture = picture, HasFiles = text == null, Text = text }; }
    public void Forget() { lock (gate) held = null; }

    /// <summary>The user renamed or moved a file: what is on the clipboard follows it.</summary>
    public void Move(string from, string to)
    {
        lock (gate) { if (held is not { } h || !h.Paths.Any(p => Same(p, from))) return; h.Paths = h.Paths.Select(p => Same(p, from) ? to : p).ToArray(); h.Stale |= h.HasFiles || h.Text != null; }
    }
    /// <summary>The file is gone: its path must not be handed to anyone.</summary>
    public void Lost(string path) { lock (gate) if (held is { } h && h.Paths.Any(p => Same(p, path))) held = null; }

    public static Kind Of(string cls, string process) => cls switch
    {
        "CASCADIA_HOSTING_WINDOW_CLASS" or "ConsoleWindowClass" or "mintty" => Kind.TakesFiles,
        _ => process.ToLowerInvariant() is "wezterm-gui" or "alacritty" or "tabby" or "hyper" or "warp" or "conemu64" or "conemu" or "ghostty" or "rio" ? Kind.TextOnly : Kind.None,
    };

    /// <summary>What this window makes of these files.</summary>
    public static Kind Of(IntPtr window, string[] paths) => !Picker.Is(window) ? Of(Native.ClassOf(window), Native.ProcessName(window)) : Picker.MakeRoom(window, PathText.ForPicker(paths)) ? Kind.Picker : Kind.None;

    /// <summary>The words it needs, null for none. Terminals that understand files only ever paste the first one, so several files need text as well.</summary>
    static string TextFor(Kind kind, string[] paths) => kind == Kind.Picker ? PathText.ForPicker(paths) : kind == Kind.TextOnly || kind == Kind.TakesFiles && paths.Length > 1 ? PathText.Join(paths, PathStyle.Windows) : null;

    /// <summary>Call whenever another window comes to the front. "put" replaces the real clipboard in tests.</summary>
    public void OnForeground(IntPtr window, Action<Func<IEnumerable<Block>>, Func<IClip, bool>, Action<uint>> put = null)
    {
        // For an instant, nobody is in front. The next one will say so.
        if (window == IntPtr.Zero || held == null || !on()) return;
        if (Picker.MayBecome(window)) { looks = window == asked ? looks + 1 : 1; asked = window; if (looks <= 24) Unsure?.Invoke(window, Math.Min(50 * looks, 500)); }
        Held h; string[] paths; Kind kind; string text;
        lock (gate)
        {
            h = held; if (h == null || h.Busy) return;
            paths = h.Paths; kind = Of(window, paths); text = TextFor(kind, paths);
            if (!h.Stale && h.Text == text && (kind == Kind.None || h.HasFiles == (kind != Kind.Picker))) return;
            h.Busy = true;
        }
        var gone = false; Func<IClip, bool> still = c => { var ok = h.Still(c); gone = !ok; return ok; };
        (put ?? hub.Put)(() => Build(paths, h.Picture, kind), still, seq =>
        {
            lock (gate)
            {
                h.Busy = false; if (h != held) return;
                // Someone copied something else, there is nothing left to complete.
                if (gone) { held = null; return; }
                if (seq != 0) { h.Still = c => c.Sequence == seq; h.HasFiles = kind != Kind.Picker; h.Text = text; h.Stale = !h.Paths.SequenceEqual(paths); h.Tries = 0; }
                else if (++h.Tries > 20) return;
            }
            if (seq != 0) Settled?.Invoke(paths); else Refused?.Invoke();
        });
    }

    public static IEnumerable<Block> Build(string[] paths, Func<IEnumerable<Block>> picture, Kind kind)
    {
        var text = TextFor(kind, paths); if (kind == Kind.Picker) return Formats.ForText(text).Where(b => b.Format != Formats.InCloud).Concat(Formats.Quiet());
        var all = (picture?.Invoke() ?? Enumerable.Empty<Block>()).Concat(Formats.ForFiles(paths)).Concat(Formats.Quiet());
        return text != null ? all.Concat(Formats.ForText(text).Where(b => b.Format == Formats.Text)) : all;
    }
}
