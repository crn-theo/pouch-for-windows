using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace Pouch;

enum ItemKind { Screenshot, File, Copy, Drop }

/// <summary>One thing in the pocket. Always a real file or folder on disk.</summary>
sealed class Item : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    void Changed(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    /// <summary>"look" is false for a file on a server that may not answer: its size comes later.</summary>
    public Item(string path, ItemKind kind, DateTime when, bool look = true) { this.path = path; Kind = kind; When = when; if (look) Refresh(); }

    string path;
    public string Path { get => path; set { path = value; sought = turned = false; Unread(); if (!Files.IsRemote(value)) Refresh(); Changed(nameof(Path)); Changed(nameof(Title)); Changed(nameof(Detail)); } }
    public ItemKind Kind { get; }
    /// <summary>Universal time, so that a trip or the end of summer time never shuffles the list.</summary>
    public DateTime When { get; set; }
    public long Size { get; private set; }
    public bool IsFolder { get; private set; }

    bool pinned;
    public bool Pinned { get => pinned; set { if (pinned == value) return; pinned = value; Changed(nameof(Pinned)); } }

    ImageSource thumb;
    public ImageSource Thumb { get => thumb; set { thumb = value; Changed(nameof(Thumb)); } }

    /// <summary>True when the thumbnail shows the content, false when it is only an icon.</summary>
    public bool HasPicture { get => picture; set { picture = value; Changed(nameof(HasPicture)); } }
    bool picture;

    /// <summary>Size of the picture in pixels, once known. Kept with the list, so that the wall is laid out right from the start.</summary>
    public int PixelWide { get; private set; }
    public int PixelHigh { get; private set; }

    public void Sized(int wide, int high) { PixelWide = wide; PixelHigh = high; }

    /// <summary>The part of the picture shown when it is small, in fractions.</summary>
    public System.Windows.Rect Focus = System.Windows.Rect.Empty;
    /// <summary>True once the file was copied or dragged by the user: its path may be in use somewhere.</summary>
    public bool Used;

    /// <summary>False while its drive is unplugged or its server does not answer.</summary>
    public bool Available { get => available; set { if (available == value) return; available = value; Changed(nameof(Available)); } }
    bool available = true;

    /// <summary>The beginning of a document, for the places with room to show it. Null until it was read, and for what cannot be read.</summary>
    public Sheet Sheet { get; private set; }
    /// <summary>True once it is sure that there is nothing to read in it.</summary>
    public bool Blank { get; private set; }
    bool sought;

    /// <summary>Reads it the first time something wants to show it.</summary>
    public void NeedSheet()
    {
        if (sought || IsFolder || FileKinds.IsPicture(path)) return; sought = true; var from = path;
        Pictures.LoadSheet(from, System.Windows.Threading.Dispatcher.CurrentDispatcher, s => { if (from != path) return; Sheet = s; Blank = s == null; Changed(nameof(Sheet)); });
    }

    /// <summary>The first page of a PDF or the first slide of a presentation, small. Null until it was drawn, and for what cannot be.</summary>
    public System.Windows.Media.Imaging.BitmapSource Page { get; private set; }
    /// <summary>How many pages it has, 0 when nobody knows.</summary>
    public int Pages { get; private set; }
    bool turned;

    public void NeedPage()
    {
        if (turned || Extension is not ("pdf" or "pptx" or "pptm" or "ppsx")) return; turned = true; var from = path;
        Pictures.LoadPage(from, Pictures.MiniSize * 7 / 10, System.Windows.Threading.Dispatcher.CurrentDispatcher, (page, of) => { if (from != path) return; Page = page; Pages = of; Changed(nameof(Page)); });
    }

    /// <summary>What is written in it, read a little after it came or by the first search that needs it, null until then. Kept in memory only.</summary>
    public string Inside { get; private set; }
    /// <summary>The same as the search wants it, see Text.Plain.</summary>
    public string Folded { get; private set; }
    /// <summary>When the file had last been written to when it was read. Without a date it could not be, and is worth another try.</summary>
    public DateTime ReadAt { get; private set; }
    int missed;
    public void Says(string text, string folded = null, DateTime at = default) { Inside = text ?? ""; Folded = folded ?? Pouch.Text.Plain(Inside); if (text != null || ++missed >= 3) ReadAt = at; }
    public void Unread() { Inside = Folded = null; ReadAt = default; }

    bool asked, kept, answered; volatile bool passed; int turn;

    /// <summary>True while its picture is being read: there is nothing to show yet, not even a name.</summary>
    public bool Waiting => thumb == null && !answered && FileKinds.IsPicture(path) && !Files.IsRemote(path);

    /// <summary>Loads the thumbnail the first time something wants to show it. "whileSeen" is for the wall: what was scrolled past gives its turn to what is on screen.</summary>
    public void NeedThumb(bool whileSeen = false)
    {
        if (!whileSeen) kept = true; passed = false; if (asked) return;
        asked = true; var from = path; var mine = ++turn;
        Pictures.LoadMini(from, System.Windows.Threading.Dispatcher.CurrentDispatcher, () => passed, () => { if (mine != turn) return; asked = false; if (!passed) NeedThumb(whileSeen); }, (image, focus, wide, high) =>
        {
            // Changed or renamed while we were reading: this picture is out of date.
            if (mine != turn) return; if (from != path) { ReloadThumb(); return; }
            answered = true; Focus = focus;
            // A drive that is away says nothing about the size: the one we know stays, and the wall with it.
            if (image != null) Sized(wide, high);
            HasPicture = image != null; Thumb = image; Changed(nameof(Detail));
        });
    }
    public void PassThumb() { if (!kept) passed = true; }
    public void ReloadThumb() { asked = sought = turned = false; missed = 0; Unread(); NeedThumb(); if (Sheet != null) NeedSheet(); if (Page != null) NeedPage(); }
    /// <summary>Its drive or its server is back: what could not be read is asked for again.</summary>
    public void Retry() { if (!answered || thumb != null || Sheet != null || Page != null) return; bool sheet = sought, page = turned; ReloadThumb(); if (sheet) NeedSheet(); if (page) NeedPage(); }
    public void SetThumb(System.Windows.Media.Imaging.BitmapSource image, System.Windows.Rect focus, int wide, int high) { asked = answered = true; turn++; Focus = focus; PixelWide = wide; PixelHigh = high; HasPicture = true; Thumb = image; Changed(nameof(Detail)); }

    /// <summary>Gives the memory of the picture back. It is read again the next time it is needed. Only for what is not on screen: nobody is told.</summary>
    public bool DropThumb() { if (thumb == null || !asked) return false; asked = answered = kept = false; turn++; thumb = null; return true; }

    public string FileName => System.IO.Path.GetFileName(path);
    public string Extension => System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
    public bool IsImage => FileKinds.IsImage(path);
    /// <summary>A screenshot goes by its time, until the user gives it a name.</summary>
    public string Title => Kind != ItemKind.Screenshot ? FileName : IsNamed ? System.IO.Path.GetFileNameWithoutExtension(path) : "Screenshot " + Text.Clock(When);

    /// <summary>What a search by name looks at. A screenshot still answers to "screenshot" and to its time once it has a name of its own.</summary>
    public string Names => Kind == ItemKind.Screenshot ? "Screenshot " + Text.Clock(When) + " " + FileName : FileName;

    /// <summary>False for a name that a program made up, in any language: a date and a time with nothing after them but a number, or only a number in brackets.</summary>
    bool IsNamed => !Automatic.IsMatch(System.IO.Path.GetFileNameWithoutExtension(path));
    static readonly Regex Automatic = new(@"^\D*(19|20)\d\d[-_. ]?(0\d|1[0-2])[-_. ]?([0-2]\d|3[01])\D{0,4}([01]?\d|2[0-3])[-_. h]?[0-5]\d([-_. ]?[0-5]\d)?( ?[AP]M)?(@\dx)?[-_. ()\d]*$|^\D*\(\d+\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"15 min ago, 1440 × 900", or the size of a file.</summary>
    public string Detail
    {
        get
        {
            var size = IsFolder ? "Folder" : PixelWide > 0 ? PixelWide + " × " + PixelHigh : Text.Size(Size); var ago = Text.Short(When, DateTime.UtcNow);
            return size.Length == 0 ? ago : ago + ", " + size;
        }
    }

    /// <summary>Asks the disk, or the server. That one can take long, so there never on the UI thread: "Set" takes the answer.</summary>
    public static (bool Folder, long Size) Look(string path)
    {
        try { return Directory.Exists(path) ? (true, 0) : (false, new FileInfo(path) is { Exists: true } f ? f.Length : 0); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return default; }
    }
    public void Set((bool Folder, long Size) l) { IsFolder = l.Folder; Size = l.Size; }
    void Refresh() => Set(Look(path));

    /// <summary>Refreshes the "3 min ago" text.</summary>
    public void Tick() => Changed(nameof(Detail));
    public bool Exists => Files.Exists(path);
}

static class FileKinds
{
    static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".heif", ".avif", ".jxl", ".ico" };
    static readonly HashSet<string> Films = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v", ".wmv" };
    public static bool IsImage(string path) => Images.Contains(Path.GetExtension(path) ?? "");
    /// <summary>Best recognised by what it shows. Everything else is recognised by its name.</summary>
    public static bool IsPicture(string path) => IsImage(path) || Films.Contains(Path.GetExtension(path) ?? "");
}

/// <summary>What the pocket holds, newest first. UI thread only.</summary>
sealed class Store
{
    const string Header = "#pouch";
    readonly string file;
    readonly Func<int> max;
    bool unreadable;
    public ObservableCollection<Item> Items { get; } = new();

    /// <summary>New things just landed. Never raised while loading.</summary>
    public event Action<IReadOnlyList<Item>> Arrived;
    /// <summary>The list changed and should be saved.</summary>
    public event Action Dirty;

    public Store(string file, Func<int> max) { this.file = file; this.max = max; }

    /// <summary>The last moment Pouch was there to see files arrive. Null the very first time.</summary>
    public DateTime? Seen { get; private set; }

    /// <summary>False for a list that began with only a few files: the older ones are added to it once.</summary>
    public bool Deep { get; set; }

    public Item Latest => Items.FirstOrDefault();
    public Item Find(string path) => Items.FirstOrDefault(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>What just arrived always comes first, even when the clock of the computer was moved back.</summary>
    public DateTime Now { get { var n = DateTime.UtcNow; return Latest is { } l && l.When >= n ? l.When.AddTicks(1) : n; } }

    /// <summary>"prepare" gets each item before anyone sees it, for example to hand over a picture that is already in memory.</summary>
    public IReadOnlyList<Item> Add(IEnumerable<(string Path, ItemKind Kind, DateTime When)> news, bool announce = true, Action<Item> prepare = null)
    {
        var added = new List<Item>();
        foreach (var (path, kind, when) in news)
        {
            // What is on a server is looked at later, in the background: see CheckMissing.
            var item = Find(path); var remote = Files.IsRemote(path);
            if (item != null)
            {
                Items.Remove(item); item.When = when; item.Set(remote ? (item.IsFolder, 0) : Item.Look(path)); item.Available = true; item.Tick();
                // The same name does not mean the same content.
                if (prepare == null) item.ReloadThumb();
            }
            else item = new Item(path, kind, when, look: !remote);
            prepare?.Invoke(item); Insert(item); added.Add(item);
        }
        Trim();
        added.RemoveAll(i => !Items.Contains(i));
        if (added.Count > 0) { Dirty?.Invoke(); if (announce) Arrived?.Invoke(added); }
        return added;
    }

    void Insert(Item item)
    {
        var i = 0;
        while (i < Items.Count && Items[i].When > item.When) i++;
        Items.Insert(i, item);
    }

    /// <summary>Drops the oldest entries from the list, never from the disk. Pinned ones stay.</summary>
    void Trim()
    {
        var extra = Items.Count(i => !i.Pinned) - max();
        for (var i = Items.Count - 1; i >= 0 && extra > 0; i--) if (!Items[i].Pinned) { Items.RemoveAt(i); extra--; }
    }

    readonly Stack<List<Item>> removed = new();
    public void Remove(IEnumerable<Item> items) { var some = items.ToList(); removed.Push(some); foreach (var i in some) Items.Remove(i); Dirty?.Invoke(); }
    public bool CanUndo => removed.Count > 0;

    /// <summary>Puts back what the user last removed from the list, then what was removed before that.</summary>
    public IReadOnlyList<Item> Undo()
    {
        if (removed.Count == 0) return new List<Item>();
        var back = removed.Pop().Where(i => (Files.IsRemote(i.Path) || i.Exists) && Find(i.Path) == null).ToList();
        foreach (var i in back) Insert(i);
        if (back.Count > 0) Dirty?.Invoke();
        return back;
    }

    public void SetPinned(Item i, bool on) { i.Pinned = on; Dirty?.Invoke(); }

    /// <summary>These files are gone from the disk.</summary>
    public void Forget(IEnumerable<string> paths)
    {
        var gone = paths.Select(Find).Where(i => i != null).ToList();
        foreach (var i in gone) Items.Remove(i);
        if (gone.Count > 0) Dirty?.Invoke();
    }

    /// <summary>Follows a file renamed or moved by the user.</summary>
    public void Rename(string from, string to)
    {
        var i = Find(from);
        if (i == null) return;
        if (Find(to) is { } old && old != i) Items.Remove(old);
        i.Path = to; Dirty?.Invoke();
    }

    public void Load()
    {
        try { if (!Fill(Files.Read(file))) Fill(Files.Read(file + ".bak")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("loading the list", e); unreadable = true; Seen = DateTime.UtcNow; }
    }

    /// <summary>False when the text is not one of our lists.</summary>
    bool Fill(string text)
    {
        var lines = (text ?? "").Split('\n'); var first = lines[0].TrimEnd('\r').Split('\t');
        if (first[0] != Header || first.Length < 2 || !Time(first[1], out var seen)) return false;
        Seen = seen; Deep = first.Length > 2;
        foreach (var line in lines.Skip(1))
        {
            var c = line.TrimEnd('\r').Split('\t');
            if (c.Length < 4 || !Enum.TryParse<ItemKind>(c[0], out var kind) || !Enum.IsDefined(typeof(ItemKind), kind)) continue;
            if (!Time(c[1], out var when) || Find(c[3]) != null) continue;
            // A server that sleeps must not hold up the start: its files are looked at later, in the background.
            var pinned = c[2] == "1"; var remote = Files.IsRemote(c[3]);
            if (!remote && Files.IsGone(c[3], pinned)) continue;
            var item = new Item(c[3], kind, when, look: !remote) { Pinned = pinned }; if (c.Length > 5 && int.TryParse(c[4], out var w) && int.TryParse(c[5], out var h) && w > 0 && h > 0) item.Sized(w, h);
            Items.Add(item);
        }
        return true;
    }

    static bool Time(string ticks, out DateTime t)
    {
        var ok = long.TryParse(ticks, out var n) && n >= 0 && n <= DateTime.MaxValue.Ticks;
        t = new DateTime(ok ? n : 0, DateTimeKind.Utc); return ok;
    }

    /// <summary>False when it could not be written: whoever asked comes back in a moment. One miss is nothing, two are worth a line in the log.</summary>
    public bool Save(int tries = 3)
    {
        if (unreadable) return true;
        // Windows forbids tabs and line breaks in file names, so this format is safe.
        Seen = DateTime.UtcNow; var b = new StringBuilder(Header + "\t" + Seen.Value.Ticks + (Deep ? "\tdeep" : "") + "\r\n");
        foreach (var i in Items) b.Append(i.Kind).Append('\t').Append(i.When.Ticks).Append('\t').Append(i.Pinned ? '1' : '0').Append('\t').Append(i.Path).Append('\t').Append(i.PixelWide).Append('\t').Append(i.PixelHigh).Append("\r\n");
        try { Files.WriteAtomic(file, b.ToString(), tries); misses = 0; return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (++misses == 2 || tries > 3) Log.Write("saving the list", e); return false; }
    }
    int misses;
}

/// <summary>A small local log to understand a problem. It never holds file names.</summary>
static class Log
{
    static readonly object Gate = new();
    public static string Target;
    static List<string> held;

    /// <summary>Before the user pressed Start nothing is written, not even here: until then the lines wait in memory.</summary>
    public static void Hold(bool on) { lock (Gate) held = on ? new() : null; }
    public static void Release() { List<string> all; lock (Gate) { all = held; held = null; } if (all != null) foreach (var line in all) Append(line); }

    public static void Write(string what, Exception e = null)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {what}{(e == null ? "" : "  " + e.GetType().Name + " 0x" + e.HResult.ToString("X8") + "\r\n" + e.StackTrace)}\r\n";
        lock (Gate) if (held != null) { if (held.Count < 100) held.Add(line); return; } Append(line);
    }

    static void Append(string line)
    {
        if (Target == null) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Target));
                if (File.Exists(Target) && new FileInfo(Target).Length > 200_000) File.Delete(Target);
                File.AppendAllText(Target, line);
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}
