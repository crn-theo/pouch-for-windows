using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Pouch;

/// <summary>What goes out: copies, paths, drags, and Enter that pastes into the program used just before.</summary>
sealed partial class Core
{
    // ---- the program the user is working in

    IntPtr previous;

    /// <summary>Notes the last real program that was in front. The taskbar, the Start menu and the like do not count, and the desktop means "nowhere".</summary>
    void Remember(IntPtr h)
    {
        if (h == IntPtr.Zero || Native.ProcessOf(h) == Native.Me) return;
        var cls = Native.ClassOf(h);
        if (cls is "Progman" or "WorkerW") { previous = IntPtr.Zero; return; }
        if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow" or "ForegroundStaging") return;
        previous = h;
    }

    /// <summary>Hands the keyboard back to that program.</summary>
    public void GiveBack() { if (Usable(previous)) Native.SetForegroundWindow(previous); }
    /// <summary>Still there, and neither minimised nor hidden in the notification area.</summary>
    static bool Usable(IntPtr h) => h != IntPtr.Zero && Native.IsWindow(h) && Native.IsWindowVisible(h) && !Native.IsIconic(h);

    // ---- copies

    public static IEnumerable<Block> BlocksFor(string[] paths)
    {
        var files = Formats.ForFiles(paths).ToList(); return files.Take(1).Concat(PixelsOf(paths)).Concat(files.Skip(1));
    }

    /// <summary>
    /// Up to a 4K picture, the pixels go along for the programs that want them. Beyond, the file alone is faster and better.
    /// Whatever goes wrong here never prevents the file itself from being copied.
    /// </summary>
    static List<Block> PixelsOf(string[] paths)
    {
        try
        {
            if (paths.Length != 1 || !FileKinds.IsImage(paths[0]) || Pictures.Measure(paths[0]) is not { } m || (long)m.W * m.H > 9_000_000 || Pictures.Whole(paths[0]) is not { } image) return new();
            var raw = Path.GetExtension(paths[0]).Equals(".png", StringComparison.OrdinalIgnoreCase) ? Pictures.Bytes(paths[0]) : null; return Formats.ForPicture(image, Pictures.IsPng(raw) ? raw : null).ToList();
        }
        catch (Exception e) when (Pictures.IsDecodeError(e)) { return new(); }
    }

    /// <summary>For the terminal, which keeps it for hours. Written where it is used, it would hold on to all that stands there: the window that asked, and its picture.</summary>
    static Func<IEnumerable<Block>> Later(string[] paths) => () => PixelsOf(paths);

    void MarkUsed(IEnumerable<string> paths) { foreach (var p in paths) if (Store.Find(p) is { } i) i.Used = true; }
    static string[] Present(IEnumerable<Item> items) { var l = items.Where(i => Files.IsRemote(i.Path) ? i.Available : i.Exists).ToList(); foreach (var i in l) i.Used = true; return l.Select(i => i.Path).ToArray(); }

    /// <summary>The clipboard as we last filled it with files.</summary>
    uint handed;
    const string Missing = "File not found", ClipboardBusy = "Clipboard is busy, try again";

    /// <summary>"done" gets the words to show and whether it worked, on the UI thread.</summary>
    public void Copy(IReadOnlyList<Item> items, Action<string, bool> done)
    {
        var paths = Present(items); if (paths.Length == 0) { done(Missing, false); CheckMissing(); return; }
        copies++; terminal.Forget(); hub.Put(() => BlocksFor(paths), null, seq => ui.BeginInvoke(new Action(() =>
        {
            // The card floats without taking the focus: the terminal may be in front already.
            if (seq != 0) { handed = seq; terminal.Remember(seq, paths, Later(paths)); terminal.OnForeground(Native.GetForegroundWindow()); }
            done(seq != 0 ? "Copied" : ClipboardBusy, seq != 0);
        })));
    }

    public void CopyPath(IReadOnlyList<Item> items, PathStyle style, Action<string, bool> done)
    {
        var paths = Present(items); if (paths.Length == 0) { done(Missing, false); CheckMissing(); return; }
        copies++; terminal.Forget(); hub.Put(() => Formats.ForText(PathText.Join(paths, style)), null, seq => ui.BeginInvoke(new Action(() => done(seq == 0 ? ClipboardBusy : paths.Length > 1 ? "Paths copied" : "Path copied", seq != 0))));
    }

    // ---- the words in files

    /// <summary>True for what may say something: pictures, PDF files, documents, plain text.</summary>
    public static bool HasWords(Item i) => !i.IsFolder && (i.IsImage || i.Extension == "pdf" || Reader.HasText(i.Path));

    /// <summary>What a file says, null when it cannot be read. This takes its time: never on the UI thread.</summary>
    static string Words(string path, int pages, out bool cut, Haste haste = Haste.Now)
    {
        cut = false; if (FileKinds.IsImage(path)) return Scribe.InPicture(path, haste); if (!path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return Scribe.InDocument(path, out cut, haste);
        var said = new List<string>(); string All() => string.Join("\n\n", said);
        for (var n = 0; n < pages; n++)
        {
            var t = Scribe.OnPage(path, n, haste); if (t == Scribe.End) return All();
            // It went away halfway, or something broke: what was read so far is only its beginning.
            if (t == null) { cut = n > 0; return n == 0 ? null : All(); } if (t.Length > 0) said.Add(t);
        }
        cut = Scribe.GoesOn(path, pages, haste); return All();
    }

    /// <summary>How many times the user copied something in Pouch.</summary>
    int copies;
    /// <summary>Puts what these files say on the clipboard. "done" gets the words to show and whether it worked, on the UI thread.</summary>
    public void CopyText(IReadOnlyList<Item> items, Action<string, bool> done)
    {
        var paths = Present(items.Where(HasWords)); if (paths.Length == 0) { done(Missing, false); CheckMissing(); return; } void Say(string text, bool ok) => ui.BeginInvoke(new Action(() => done(text, ok)));
        uint at = hub.Sequence; var before = copies;
        Task.Run(() =>
        {
            var all = new List<string>(); var cut = false; var bad = 0;
            foreach (var p in paths) { var t = Words(p, Scribe.MostPages, out var c); cut |= c; if (t == null) bad++; else if (!string.IsNullOrWhiteSpace(t)) all.Add(t.Trim('\r', '\n')); }
            if (all.Count == 0) { Say(bad > 0 ? "Could not read it" : "No text found", false); return; }
            var text = string.Join("\n\n", all).Replace("\r\n", "\n").Replace("\n", "\r\n"); var none = paths.Length - all.Count; var said = none > 0 ? "Text of " + all.Count + " copied, " + none + (bad == none ? " could not be read" : " had none") : cut ? "Text copied, only its beginning" : "Text copied";
            // Whatever was copied while we were reading is newer, and it is what the user wants to paste now.
            var moved = false; hub.Put(() => Formats.ForText(text), c => !(moved = System.Threading.Volatile.Read(ref copies) != before || c.Sequence != at && c.Sequence != hub.Last),
                seq => { if (seq != 0) terminal.Forget(); Say(seq != 0 ? said : moved ? "Not copied, you copied something else" : ClipboardBusy, seq != 0); });
        });
    }

    /// <summary>What a search has to know about a file: what it says, of a long document the beginning, the same as the search wants it, and when it had last been written to.</summary>
    static (string Text, string Folded, DateTime At) Inside(string path, Haste haste)
    {
        string t = null; DateTime at = default;
        try { if (!FolderWatch.IsOnlineOnly(File.GetAttributes(path))) { at = File.GetLastWriteTimeUtc(path); t = Words(path, 3, out _, haste); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (t?.Length > 30_000) t = t.Substring(0, 30_000); return (t, Text.Plain(t ?? ""), at);
    }

    Ahead ahead;
    /// <summary>What goes on around us, for the one who reads ahead. Before the user pressed Start, nothing is read.</summary>
    internal Moment Around => new(Ahead.Time(), Ahead.Calm(), Ahead.Plugged(), Settings.FirstRun || Paused || panel.IsOpen || looking || Ahead.Film(), options != null || marking != null || Asking || dragged != null || DragOut.Active || floats.Any(f => !f.Kept));

    /// <summary>Reads one file before anybody asks. "done" is told on the UI thread: false when this file is not for that or could not be read, null when somebody came first.</summary>
    internal void ReadAhead(Item i, Haste haste, Action<bool?> done)
    {
        var path = i.Path; var pixels = (long)i.PixelWide * i.PixelHigh;
        Task.Run(() =>
        {
            // What cannot be read now is left to the search, with all its tries.
            bool? read = false; (string Text, string Folded, DateTime At) said = default;
            try { if (Ahead.Welcomes(path, pixels)) { said = Inside(path, haste); read = said.Text != null; } } catch (OperationCanceledException) { read = null; } catch (Exception e) { Log.Write("reading ahead", e); }
            ui.BeginInvoke(new Action(() => { if (read == true && i.Path == path && i.Inside == null) i.Says(said.Text, said.Folded, said.At); done(read); if (looking) heard?.Invoke(); }));
        });
    }

    bool looking; Action heard;
    /// <summary>
    /// Reads what the files say, the newest first, for as long as "wanted" says so, and calls "found" on the UI thread each time there is more to search in.
    /// What was read ahead is there already. What it finds stays in memory and goes away with it.
    /// </summary>
    public void LookInside(Func<bool> wanted, Action found)
    {
        if (looking) return; var rest = Store.Items.Where(i => i.Inside == null && i.Available && HasWords(i) && !Files.IsRemote(i.Path)).ToList(); if (rest.Count == 0) return; looking = true; heard = found; Scribe.Searching(true);
        Task.Run(() =>
        {
            try
            {
                foreach (var i in rest)
                {
                    // This one is being read ahead, and almost done.
                    while (ahead?.Reading == i && wanted() && !quitting) System.Threading.Thread.Sleep(15);
                    if (!wanted()) break; if (i.Inside != null) continue; var path = i.Path; var said = Inside(path, Haste.Search); ui.BeginInvoke(new Action(() => { if (i.Path == path) i.Says(said.Text, said.Folded, said.At); found(); }));
                }
            }
            finally { Scribe.Searching(false); ui.BeginInvoke(new Action(() => { looking = false; heard = null; found(); })); }
        });
    }

    /// <summary>What was written to since it was read, or could not be read, is read again for the next search.</summary>
    public void Freshen()
    {
        var read = Store.Items.Where(i => i.Inside != null && !Files.IsRemote(i.Path)).Select(i => (Item: i, i.Path, i.ReadAt)).ToList(); if (read.Count == 0) return;
        Task.Run(() =>
        {
            var old = read.Where(r => { try { return File.GetLastWriteTimeUtc(r.Path) != r.ReadAt; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }).ToList(); if (old.Count == 0) return;
            ui.BeginInvoke(new Action(() => { foreach (var o in old) if (o.Item.Path == o.Path && o.Item.ReadAt == o.ReadAt) o.Item.Unread(); }));
        });
    }
    public bool Looking => looking;

    Task<uint> Put(Func<IEnumerable<Block>> build) { var t = new TaskCompletionSource<uint>(); hub.Put(build, null, seq => t.TrySetResult(seq)); return t.Task; }

    static bool KeysDown => new[] { 0x0D, 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(Native.KeyDown);

    /// <summary>Puts the files straight into the program used just before. When that is not possible, they are simply copied.</summary>
    public async void Paste(IReadOnlyList<Item> items, bool asPath)
    {
        try
        {
            var paths = Present(items); if (paths.Length == 0) { CheckMissing(); return; }
            var to = previous; var cls = Native.ClassOf(to); var kind = TerminalPaste.Of(to, paths); var picker = kind == TerminalPaste.Kind.Picker; var path = asPath || kind != TerminalPaste.Kind.None; var text = picker ? PathText.ForPicker(paths) : path ? PathText.Join(paths, Settings.PathStyle) : null;
            // The key must be up before the other program comes back: held down, it would repeat there and send the message.
            copies++; terminal.Forget(); panel.Dismiss(whileTrue: () => KeysDown);
            var seq = await Put(() => path ? Formats.ForText(text) : BlocksFor(paths));
            if (seq == 0) { Tell("Clipboard is busy", 3, failure: true); return; }
            if (!path) terminal.Remember(seq, paths, Later(paths));
            try
            {
                for (var i = 0; i < 100 && KeysDown; i++) await Task.Delay(15);
                if (KeysDown) { Tell("Copied, press Ctrl+V", 2.6); return; }
                if (!Usable(to)) { Tell("Copied", 1.6); return; }
                Native.SetForegroundWindow(to); for (var i = 0; i < 40 && Native.GetForegroundWindow() != to; i++) await Task.Delay(15);
                // A program running as administrator would never receive our keys.
                if (Native.GetForegroundWindow() != to || KeysDown || Native.IsElevated(to) && !Native.IsElevated(host.Handle)) { Tell("Copied, press Ctrl+V", 2.6); return; }
                if (picker) Picker.Aim(to);
                await Task.Delay(30); Press(cls == "mintty" ? (ushort)0x10 : (ushort)0x11, cls == "mintty" ? (ushort)0x2D : (ushort)0x56);
            }
            // From an Open window, picture and file come back once the user leaves it. Only from now on: a window passing by would take the path away before the keys arrive.
            finally { if (picker && !asPath) terminal.Remember(seq, paths, Later(paths), text); }
        }
        catch (Exception e) { Log.Write("pasting", e); }
    }

    static void Press(ushort modifier, ushort key)
    {
        Native.INPUT K(ushort vk, bool up) => new() { Type = 1, Key = new Native.KEYBDINPUT { Vk = vk, Scan = (ushort)Native.MapVirtualKeyW(vk, 0), Flags = (up ? 2u : 0u) | (vk == 0x2D ? 1u : 0u) } };
        var keys = new[] { K(modifier, false), K(key, false), K(key, true), K(modifier, true) }; Native.SendInput(4, keys, Marshal.SizeOf<Native.INPUT>());
    }

    // ---- drags, opening, forgetting

    public bool Drag(IntPtr window, IReadOnlyList<Item> items, double scale, Action<Native.POINT> moved, IReadOnlyList<Item> drawn = null)
    {
        var paths = Present(items); if (paths.Length == 0) { CheckMissing(); return false; }
        if (NamesOf(paths) is not { } names) return false;
        NoteDrag(paths); var ok = DragOut.Run(window, names, DragPicture.Of(drawn ?? items, scale), moved); if (ok) NoteDrag(paths); return ok;
    }

    /// <summary>Tests have no real button to hold.</summary>
    public static Func<bool> Held = () => Native.KeyDown(Native.GetSystemMetrics(23) != 0 ? 2 : 1);

    /// <summary>
    /// Windows wants to see a file before it is dragged, and a server can take long to show it. The windows stay alive meanwhile.
    /// Null when the hand let go before the answer: a drag that starts then would drop the file where the pointer happens to be.
    /// </summary>
    static ShellNames NamesOf(string[] paths)
    {
        if (!paths.Any(Files.IsRemote)) return new ShellNames(paths);
        ShellNames names = null; var wait = new DispatcherFrame(); var beat = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) }; beat.Tick += (_, _) => { if (!Held()) wait.Continue = false; };
        Task.Run(() => { try { names = new ShellNames(paths); } finally { wait.Continue = false; } }); beat.Start(); Dispatcher.PushFrame(wait); beat.Stop(); return Held() ? names : null;
    }

    static void Shell(string file, string args = null)
    {
        try { Process.Start(new ProcessStartInfo(file, args ?? "") { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { Log.Write("opening", e); }
    }

    public void OpenShots() { try { Directory.CreateDirectory(ShotsFolder); Shell(ShotsFolder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("opening the folder", e); } }

    /// <summary>Goes through Windows, so its warnings about downloaded programs still appear.</summary>
    public void OpenFile(Item i) { if (i.Exists) { i.Used = true; Shell(i.Path); } else CheckMissing(); }
    public void Reveal(Item i) { if (i.Exists) { i.Used = true; Shell("explorer.exe", "/select,\"" + i.Path + "\""); } else CheckMissing(); }

    /// <summary>Moves files to the Recycle Bin and says how it went. Nothing is ever erased for good from here.</summary>
    public string Recycle(IReadOnlyList<Item> items)
    {
        var there = items.Where(i => i.Exists).ToList(); if (there.Count == 0) { CheckMissing(); return Missing; }
        try { Bin.Send(there.Select(i => i.Path)); } catch (COMException e) { Log.Write("recycling", e); }
        var gone = there.Where(i => !i.Exists).ToList(); Store.Forget(gone.Select(i => i.Path).ToList()); ShowLatest();
        if (gone.Count == there.Count) return gone.Count > 1 ? gone.Count + " moved to the Recycle Bin" : "Moved to the Recycle Bin";
        return there.Any(i => Files.IsRemote(i.Path)) ? "No Recycle Bin there, nothing was deleted" : "Could not move it, the file may be open";
    }

    bool checking, once;
    /// <summary>Quietly forgets files that were deleted since, and greys out those whose drive is away.</summary>
    public void CheckMissing()
    {
        // Someone asks while a server keeps us waiting: once more afterwards, for what came in since.
        if (checking) { once = true; return; }
        checking = true; once = false; var look = Store.Items.Select(i => (Item: i, i.Path, i.Pinned, Unseen: i.Size == 0)).ToList();
        Task.Run(() =>
        {
            var seen = look.Select(l => { var there = Files.Exists(l.Path); return (l.Item, l.Path, There: there, Gone: !there && Files.IsGone(l.Path, l.Pinned), Now: there && l.Unseen ? Item.Look(l.Path) : default); }).ToList();
            ui.BeginInvoke(new Action(() =>
            {
                checking = false;
                foreach (var s in seen.Where(s => s.Item.Path == s.Path && !s.Gone))
                {
                    var back = s.There && (!s.Item.Available || s.Item.Size == 0 && s.Now.Size > 0);
                    if (s.There && s.Item.Size == 0) { s.Item.Set(s.Now); s.Item.Tick(); } s.Item.Available = s.There; if (back) s.Item.Retry();
                }
                var gone = seen.Where(s => s.Gone && s.Item.Path == s.Path).Select(s => s.Path).ToList(); if (gone.Count > 0) { Store.Forget(gone); ShowLatest(); }
                if (once && !quitting) CheckMissing();
            }));
        });
    }

    public void AfterRemove() => ShowLatest();
}

/// <summary>The classic icon near the clock, for when the chip has no room or is turned off.</summary>
sealed class TrayIcon
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DATA { public int Size; public IntPtr Hwnd; public uint Id, Flags, Message; public IntPtr Icon; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip; public uint State, Mask; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info; public uint Version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle; public uint InfoFlags; public Guid Guid; public IntPtr Balloon; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint what, ref DATA d);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern uint ExtractIconExW(string file, int i, IntPtr large, out IntPtr small, uint n);

    DATA d; bool shown;
    public TrayIcon(IntPtr window, uint message) { ExtractIconExW(Assembly.GetExecutingAssembly().Location, 0, IntPtr.Zero, out var icon, 1); d = new DATA { Size = Marshal.SizeOf<DATA>(), Hwnd = window, Id = 1, Flags = 7, Message = message, Icon = icon, Tip = "Pouch" }; }
    public void Show(bool on) { if (on == shown) return; shown = on; Shell_NotifyIconW(on ? 0u : 2u, ref d); }
    public void SetTip(string text) { d.Tip = text; if (shown) Shell_NotifyIconW(1, ref d); }
    /// <summary>A Windows notification, kept for what the user must not miss. Needs the icon.</summary>
    public void Notify(string text) { if (!shown) return; var n = d; n.Flags = 0x10; n.Info = text; n.InfoTitle = "Pouch"; Shell_NotifyIconW(1, ref n); }
    /// <summary>Explorer restarted and forgot every icon.</summary>
    public void Restore() { if (shown) Shell_NotifyIconW(0, ref d); }
}
