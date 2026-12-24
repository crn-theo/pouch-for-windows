using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>What comes in: screenshots, downloads, copies and drops. Nothing here ever deletes a file.</summary>
sealed partial class Core
{
    // Tests put their own here too, to stay out of the user's home and to play a server that does not answer.
    public static string DefaultShots = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pouch");
    public static Action<string> MakeFolder = f => Directory.CreateDirectory(f);
    public string ShotsFolder => Settings.ScreenshotFolder.Length > 0 ? Settings.ScreenshotFolder : DefaultShots;

    // ---- folders

    List<(FolderWatch Watch, ItemKind Kind)> watches = new();

    IEnumerable<(string Folder, ItemKind Kind)> Sources()
    {
        if (Settings.FirstRun) yield break;
        if (Settings.WatchScreenshots && Known(Native.Screenshots) is { } s) yield return (s, ItemKind.Screenshot);
        if (Settings.WatchDownloads && Known(Native.Downloads) is { } d) yield return (d, ItemKind.File);
        foreach (var e in Settings.ExtraFolderList) yield return (e, ItemKind.File);
    }

    void WatchFolders()
    {
        // What came during a pause stays out, also from a folder that was away.
        if (Paused) away.Clear();
        var want = Paused ? new() : Sources().GroupBy(x => x.Folder, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Kind, StringComparer.OrdinalIgnoreCase);
        // Our own folder is always watched, if only to follow what the user renames or deletes there.
        if (!want.ContainsKey(ShotsFolder)) want[ShotsFolder] = ItemKind.Copy;
        // A folder can also change role, for example when it becomes a source.
        bool Wanted((FolderWatch Watch, ItemKind Kind) w) => want.TryGetValue(w.Watch.Folder, out var kind) && kind == w.Kind;
        foreach (var w in watches.Where(w => !Wanted(w))) w.Watch.Dispose();
        watches = watches.Where(Wanted).ToList();
        foreach (var p in want.Where(p => watches.All(w => !w.Watch.Folder.Equals(p.Key, StringComparison.OrdinalIgnoreCase))).ToList()) watches.Add((Follow(p.Key, p.Value), p.Value));
    }

    FolderWatch Follow(string folder, ItemKind kind)
    {
        var w = new FolderWatch(folder);
        if (kind == ItemKind.Screenshot) w.Found += OnSystemShots;
        else if (kind == ItemKind.File) w.Found += l => { var news = l.Where(f => !IsOwnCopy(f)).ToList(); ui.BeginInvoke(new Action(() => Take(news, kind))); };
        w.Reached += () => ui.BeginInvoke(new Action(() => SeedAgain(folder)));
        w.Updated += f => { var now = Item.Look(f); ui.BeginInvoke(new Action(() => { if (Store.Find(f) is { } i) { i.Set(now); i.Tick(); i.ReloadThumb(); } })); };
        w.Moved += (a, b) =>
        {
            ui.BeginInvoke(new Action(() => { Store.Rename(a, b); terminal.Move(a, b); terminal.OnForeground(Native.GetForegroundWindow()); }));
            Task.Run(() => { lock (shotsGate) foreach (var s in shots.Values) if (s.Path.Equals(a, StringComparison.OrdinalIgnoreCase)) s.Path = b; });
        };
        w.Gone += f => ui.BeginInvoke(new Action(() => { terminal.Lost(f); Store.Forget(new[] { f }); ShowLatest(); }));
        return w;
    }

    /// <summary>
    /// Fills the list with the newest files that are already there, or with what arrived while Pouch was not running. Reads names and dates only.
    /// What the user removed from the list, or what came during a pause, stays out.
    /// </summary>
    void Seed()
    {
        // A list made by an earlier Pouch only began with a few files. What is older than all of them was never there, so the user cannot have removed it.
        var before = Store.Deep || Store.Seen == null || Store.Items.Count == 0 ? DateTime.MinValue : Store.Items.Min(i => i.When);
        gap = (Store.Seen ?? DateTime.MinValue, before); Seed(Sources().ToList());
    }

    /// <summary>What to look for between, as it was at the start: the list moves on.</summary>
    (DateTime Since, DateTime Before) gap;
    /// <summary>Folders that were out of reach when we looked for what had arrived, for example because the network came after us.</summary>
    readonly Dictionary<string, ItemKind> away = new(StringComparer.OrdinalIgnoreCase);
    void SeedAgain(string folder) { if (quitting || !away.TryGetValue(folder, out var kind)) return; away.Remove(folder); Seed(new() { (folder, kind) }); }

    void Seed(List<(string Folder, ItemKind Kind)> sources)
    {
        var (since, before) = gap; var most = Settings.KeepCount;
        Task.Run(() =>
        {
            var found = new List<(string Path, ItemKind Kind, DateTime When)>(); var missed = new List<(string Folder, ItemKind Kind)>();
            foreach (var (folder, kind) in sources)
            {
                try
                {
                    foreach (var f in new DirectoryInfo(folder).EnumerateFiles())
                    {
                        var when = f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc;
                        if (when <= since && when >= before || when > DateTime.UtcNow.AddMinutes(1) || f.Length == 0 || FolderWatch.IsNoise(f.FullName) || FolderWatch.IsUnfinished(f.FullName) || (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        found.Add((f.FullName, kind, when));
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { missed.Add((folder, kind)); }
                catch (Exception e) when (e is ArgumentException or NotSupportedException) { }
            }
            var newest = found.OrderByDescending(f => f.When).Take(most).ToList();
            ui.BeginInvoke(new Action(() =>
            {
                Store.Add(newest.Where(f => Store.Find(f.Path) == null).ToList(), announce: false); Store.Deep = true; ShowLatest(); if (newest.Any(f => Files.IsRemote(f.Path))) CheckMissing();
                foreach (var (folder, kind) in missed)
                {
                    away[folder] = kind;
                    // It answered the watcher in the meantime, which will not say so twice.
                    if (watches.Any(w => w.Watch.Folder == folder && w.Watch.Listed)) After(15_000, () => SeedAgain(folder));
                }
            }));
        });
    }

    /// <summary>Files that came into a folder, or that the user copied.</summary>
    void Take(IReadOnlyList<string> paths, ItemKind kind)
    {
        if (Paused) return;
        var fresh = paths.Where(p => !IsOurShot(p)).Select(p => (p, kind, Store.Now)).ToList();
        if (fresh.Count > 0) Store.Add(fresh); if (paths.Any(Files.IsRemote)) CheckMissing();
    }

    /// <summary>Files dropped on the chip or the panel. They stay where they are, we only remember them.</summary>
    public void TakeIn(IEnumerable<string> files)
    {
        if (Settings.FirstRun) Tell("Finish the setup first", 5);
        var some = files.Take(100).ToList(); Store.Add(some.Select(f => (f, ItemKind.Drop, Store.Now)).ToList()); if (some.Any(Files.IsRemote)) CheckMissing();
        // Some archive programs hand out a copy that they delete as soon as the drop is over. Better said now than found out later.
        var temp = Path.GetTempPath(); var brief = some.Where(f => f.StartsWith(temp, StringComparison.OrdinalIgnoreCase)).ToList();
        if (brief.Count > 0) After(2500, () => { if (!quitting && !brief.All(Files.Exists)) { CheckMissing(); Tell("Only a temporary copy, already gone", 6, failure: true); } });
    }

    readonly Dictionary<string, (DateTime At, long Size)> draggedOut = new(StringComparer.OrdinalIgnoreCase);
    void NoteDrag(string[] paths) { var now = DateTime.UtcNow; Task.Run(() => { foreach (var p in paths) if (Item.Look(p).Size is > 0 and var size) lock (draggedOut) draggedOut[p] = (now, size); }); }

    /// <summary>A file dragged from the pouch into a watched folder is not a new download. Never on the UI thread: the file may be on a server.</summary>
    bool IsOwnCopy(string path)
    {
        var n = Path.GetFileNameWithoutExtension(path); List<long> sizes;
        lock (draggedOut)
        {
            foreach (var k in draggedOut.Where(d => DateTime.UtcNow - d.Value.At > TimeSpan.FromSeconds(30)).Select(d => d.Key).ToList()) draggedOut.Remove(k);
            sizes = draggedOut.Where(d => n.StartsWith(Path.GetFileNameWithoutExtension(d.Key), StringComparison.OrdinalIgnoreCase)).Select(d => d.Value.Size).ToList();
        }
        return sizes.Count > 0 && sizes.Contains(Item.Look(path).Size);
    }

    // ---- screenshots: the same one can come through the clipboard and as a file saved by Windows

    sealed class Seen
    {
        public string Path; public DateTime At, Written;
        public Seen(string path) { Path = path; At = DateTime.UtcNow; Written = WrittenAt(path); }
        /// <summary>The file still holds that picture. Windows may finish its own a moment after us, later on a change is the work of the user.</summary>
        public bool Holds => File.Exists(Path) && (DateTime.UtcNow - At < TimeSpan.FromSeconds(30) || WrittenAt(Path) == Written);
        static DateTime WrittenAt(string path) { try { return File.GetLastWriteTimeUtc(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; } }
    }
    readonly Dictionary<string, Seen> shots = new();
    /// <summary>Every file we saved since the start.</summary>
    readonly HashSet<string> saved = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Held while deciding whether a picture is new and saving it, so that both ways in never miss each other.</summary>
    readonly object shotsGate = new();
    /// <summary>The latest one taken while the setup page still waits for its answer.</summary>
    (Snap Of, DateTime At)? waiting;

    Task saving = Task.CompletedTask;
    /// <summary>Pictures are saved one after the other, away from the clipboard: while a folder on a server makes us wait, one can still copy, and the next screenshot is seen.</summary>
    void Keep(Snap s) { lock (saved) saving = saving.ContinueWith(_ => { try { OnPicture(s); } catch (Exception e) { Log.Write("keeping a picture", e); } }, TaskScheduler.Default); }

    /// <summary>It is not lost. Windows usually saved it too, while nobody was watching: then its file is the one, and Seed has it.</summary>
    void KeepWaiting()
    {
        if (waiting is not var (s, at)) return; waiting = null; var folder = Settings.WatchScreenshots ? Known(Native.Screenshots) : null;
        lock (saved) saving = saving.ContinueWith(_ =>
        {
            try
            {
                if (folder == null) return; var print = Dib.Fingerprint(s.Image);
                foreach (var f in new DirectoryInfo(folder).EnumerateFiles()) if ((f.LastWriteTimeUtc - at).Duration() < TimeSpan.FromMinutes(1) && Pictures.Whole(f.FullName) is { } image && Dib.Fingerprint(image) == print) { lock (shotsGate) shots[print] = new Seen(f.FullName); return; }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }, TaskScheduler.Default); Keep(s);
    }

    /// <summary>Asked from the interface, so its lock is never held while a disk is working.</summary>
    bool IsOurShot(string path) { lock (saved) return saved.Contains(path); }

    /// <summary>A picture landed on the clipboard. Not on the UI thread.</summary>
    void OnPicture(Snap s)
    {
        if (Paused || !(s.IsScreenshot ? Settings.WatchScreenshots : Settings.WatchCopies)) return;
        // Nothing is saved before the user said yes, but the latest one waits for the answer.
        if (Settings.FirstRun) { waiting = (s, DateTime.UtcNow); ui.BeginInvoke(new Action(() => Tell("Finish the setup first", 5))); return; }
        var print = Dib.Fingerprint(s.Image); var mini = Small(s.Image); var focus = Focus.Find(mini, Mini.Ratio); string path; bool echo, elsewhere = false;
        lock (shotsGate)
        {
            // Kept by number and not by age: the clipboard history of Windows (Win+V) can bring back a picture of this morning.
            while (shots.Count > 500) shots.Remove(shots.OrderBy(x => x.Value.At).First().Key);
            // Some tools copy the same screenshot twice in a row.
            if (shots.TryGetValue(print, out var known) && known.Holds) { path = known.Path; echo = DateTime.UtcNow - known.At < TimeSpan.FromSeconds(3); known.At = DateTime.UtcNow; }
            else
            {
                path = Save(s.Png, out elsewhere); echo = false;
                if (path != null) shots[print] = new Seen(path);
            }
        }
        ui.BeginInvoke(new Action(() =>
        {
            // The last one before the end only has to be in the list.
            if (quitting) { if (path != null) { Store.Add(new[] { (path, s.IsScreenshot ? ItemKind.Screenshot : ItemKind.Copy, Store.Now) }, announce: false); SaveNow(); } return; }
            if (path == null) { Tell("Screenshot not saved", 6, failure: true); return; }
            if (elsewhere) Tell("Saved in Pouch instead", 6, failure: true);
            // The folder may have been made just now: from here on, what the user does in it is followed.
            foreach (var w in watches.Where(w => w.Watch.Folder.TrimEnd('\\').Equals(Path.GetDirectoryName(path), StringComparison.OrdinalIgnoreCase)).Select(w => w.Watch).ToList()) Task.Run(() => w.Restart(onlyIfBroken: true));
            if (!echo) Announce(path, s.IsScreenshot ? ItemKind.Screenshot : ItemKind.Copy, s.Image, mini, focus);
            // Saving can take long. What Pouch copied in the meantime comes after this picture.
            if (handed <= s.Sequence) terminal.Remember(s, path);
            // The terminal may already be back in front by the time the picture is saved.
            terminal.OnForeground(Native.GetForegroundWindow());
        }));
    }

    /// <summary>Saves where the user asked, or in the usual place when that folder is out of reach. A screenshot is never lost over a cable.</summary>
    string Save(byte[] png, out bool elsewhere)
    {
        elsewhere = false; var usual = DefaultShots;
        foreach (var folder in new[] { ShotsFolder, usual }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var remote = Files.IsRemote(folder);
            if (remote && folder != usual && silent.Folder == folder && DateTime.UtcNow < silent.Until) { elsewhere = true; continue; }
            try { if (remote) Knock(folder); return SaveShot(folder, png, DateTime.Now, p => { lock (saved) saved.Add(p); }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Log.Write("saving a screenshot", e); elsewhere = true; if (remote) silent = (folder, DateTime.UtcNow.AddMinutes(1)); }
        }
        return null;
    }

    /// <summary>A server that did not answer is left alone for a minute, or every screenshot would wait for it again.</summary>
    (string Folder, DateTime Until) silent;

    public static int Patience = 5000;
    /// <summary>Windows can wait half a minute for a server. A screenshot does not.</summary>
    static void Knock(string folder)
    {
        var made = Task.Run(() => MakeFolder(folder)); if (!((IAsyncResult)made).AsyncWaitHandle.WaitOne(Patience)) throw new IOException("no answer"); made.GetAwaiter().GetResult();
    }

    /// <summary>Plain names without spaces or accents: they never need quotes in a terminal, and they sort by date.</summary>
    public static string SaveShot(string folder, byte[] png, DateTime now, Action<string> soon = null)
    {
        Directory.CreateDirectory(folder); var name = "shot-" + now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture); var path = Path.Combine(folder, name + ".png");
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, name + "-" + i + ".png");
        var tmp = path + ".tmp";
        try { File.WriteAllBytes(tmp, png); soon?.Invoke(path); File.Move(tmp, path); return path; }
        catch { try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } throw; }
    }

    static BitmapSource Small(BitmapSource s)
    {
        var k = Math.Min(1, (double)Pictures.MiniSize / Math.Min(s.PixelWidth, s.PixelHeight)); if (k >= 1) return s;
        return Pictures.Own(new TransformedBitmap(s, new System.Windows.Media.ScaleTransform(k, k)));
    }

    BitmapSource fresh; string freshPath;
    void Announce(string path, ItemKind kind, BitmapSource image, BitmapSource mini, Rect focus)
    {
        // The picture is in memory already: nothing has to be read again to show it.
        fresh = image; freshPath = path;
        Store.Add(new[] { (path, kind, Store.Now) }, prepare: i => i.SetThumb(mini, focus, image.PixelWidth, image.PixelHeight));
        fresh = null;
    }

    /// <summary>Windows or another tool saved a screenshot by itself. When we already have the same picture, ours stays: its path may have been pasted somewhere. Watcher thread.</summary>
    void OnSystemShots(IReadOnlyList<string> files)
    {
        if (Paused) return;
        var news = new List<string>();
        foreach (var f in files)
        {
            if (IsOurShot(f) || IsOwnCopy(f)) continue;
            var print = Pictures.Whole(f) is { } image ? Dib.Fingerprint(image) : null;
            // Only the echo of what we just saved is skipped. The same screen captured again later is a new capture.
            lock (shotsGate) { if (print != null) { if (shots.TryGetValue(print, out var k) && File.Exists(k.Path) && DateTime.UtcNow - k.At < TimeSpan.FromSeconds(30)) continue; shots[print] = new Seen(f); } }
            news.Add(f);
        }
        if (news.Count > 0) ui.BeginInvoke(new Action(() => Take(news, ItemKind.Screenshot)));
    }

    // ---- showing what arrived

    int missed; DispatcherTimer back;

    /// <summary>What arrived in the meantime is told once, when the user is back.</summary>
    void TellLater(int n)
    {
        missed += n; if (back != null) return;
        back = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        back.Tick += (_, _) => { if (Quiet.On(Hand().Screen) || Quiet.On(Speaker().Home.Screen)) return; back.Stop(); back = null; if (Settings.ChipLabel) Tell(missed > 1 ? missed + " new files" : "1 new file", 6); missed = 0; };
        back.Start();
    }

    void OnArrived(IReadOnlyList<Item> items)
    {
        var first = items[0]; var shot = first.Kind == ItemKind.Screenshot; UpdateLoad(); Settle(); var home = Hand();
        if (Quiet.On(home.Screen)) { ShowLatest(); TellLater(items.Count); return; }
        if (panel.IsOpen) { ShowLatest(true); return; }
        if (!(shot ? Settings.FloatScreenshots : Settings.FloatFiles) || first.Kind == ItemKind.Drop)
        {
            ShowLatest(true); if (Settings.ChipLabel && first.Kind != ItemKind.Drop) Tell(items.Count > 1 ? items.Count + " new files" : first.Title, 4); return;
        }
        if (freshPath == first.Path && fresh != null) ShowCard(items, fresh);
        // A photo of a hundred megapixels takes half a second to read: never on this thread.
        else if (items.Count == 1 && first.IsImage) Pictures.Load(first.Path, (int)(300 * home.Scale), ui, (image, real) => ShowCard(items, real ? image : null));
        else ShowCard(items, null);
    }

    /// <summary>More screenshots than this are not steps of one thing any more: they begin another pile.</summary>
    const int MostShots = 10;

    void ShowCard(IReadOnlyList<Item> items, BitmapSource picture)
    {
        // It appears where the hand is.
        var home = Hand(); if (quitting || Quiet.On(home.Screen) || panel.IsOpen || marking != null || Asking) { ShowLatest(true); return; }
        // Files landing one after the other share a card, and so do screenshots taken in a row, but never one with the other.
        // A card under the pointer, or just pulled out of the pocket, is left alone: the user is busy with it.
        var shot = items[0].Kind == ItemKind.Screenshot; var current = floats.LastOrDefault(f => !f.Held && !f.Leaving); var all = items.ToList();
        if (current != null) { if (current.Items[0].Kind == ItemKind.Screenshot == shot && !(shot && current.Items.Count >= MostShots)) all.AddRange(current.Items.Where(i => !all.Contains(i) && Store.Items.Contains(i))); }
        Put(new FloatWindow(this, all, all.Count == 1 ? picture : null), home, Settings.FloatCorner);
        // Only then does the other one leave: the pocket must not believe that everything has come home.
        current?.Leave(false);
    }
}
