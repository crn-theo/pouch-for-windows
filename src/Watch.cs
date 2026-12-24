using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Pouch;

/// <summary>
/// Watches one folder and reports a file only once it is finished and no longer being written.
/// "New" means a name that was not there before. Dates are not trusted: moving or copying a file keeps old ones.
/// Every event is raised outside the UI thread.
/// </summary>
sealed class FolderWatch : IDisposable
{
    /// <summary>"Skip" is for what is there but not for us, now or later. "Drop" is for what may still become a file.</summary>
    enum Verdict { Wait, Ready, Skip, Drop }

    sealed class Candidate
    {
        public DateTime Seen, Steady, Next;
        public long Size = -1, Written;
        /// <summary>The browser just renamed its temporary file: the content is complete.</summary>
        public bool Complete;
    }

    // Browsers do not lock their unfinished files, so this list is what keeps half a download out of the pouch.
    static readonly HashSet<string> UnfinishedExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload", ".part", ".partial", ".download", ".opdownload", ".tmp", ".temp", ".!ut", ".!qb", ".bc!", ".aria2", ".filepart", ".dtapart", ".ytdl", ".fdmdownload",
    };
    static readonly HashSet<string> NoiseNames = new(StringComparer.OrdinalIgnoreCase) { "desktop.ini", "thumbs.db", ".ds_store" };
    const FileAttributes OnlineOnly = (FileAttributes)(0x1000 | 0x40000 | 0x400000);
    static readonly TimeSpan SteadyFor = TimeSpan.FromMilliseconds(300);

    public event Action<IReadOnlyList<string>> Found;
    /// <summary>The user renamed a file (old path, new path).</summary>
    public event Action<string, string> Moved;
    public event Action<string> Gone;
    /// <summary>A file that was already there has new content.</summary>
    public event Action<string> Updated;
    /// <summary>The folder could be listed for the first time. For one on a server, that may be long after the start.</summary>
    public event Action Reached;
    public bool Listed { get { lock (gate) return listed; } }

    public string Folder { get; }
    readonly object gate = new();
    readonly HashSet<string> known = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Candidate> pending = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, DateTime> leaving = new(StringComparer.OrdinalIgnoreCase), touched = new(StringComparer.OrdinalIgnoreCase);
    readonly Timer timer, health;
    FileSystemWatcher watcher;
    bool disposed, ticking, listed, deaf;
    DateTime failed; long due = long.MaxValue;
    string identity;

    public FolderWatch(string folder)
    {
        Folder = folder;
        timer = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
        // Windows says nothing when the watched folder itself is renamed or its drive unplugged, hence this slow check.
        // One at a time: a server that does not answer can take longer than the interval.
        health = new Timer(_ => { MakeSure(); lock (gate) if (!disposed) health.Change(15_000, Timeout.Infinite); }, null, 15_000, Timeout.Infinite);
        if (Files.IsRemote(folder)) ThreadPool.QueueUserWorkItem(_ => Restart()); else Restart();
    }

    /// <summary>A folder that cannot report anything is compared with what we knew instead.</summary>
    void MakeSure() => Restart(onlyIfBroken: !deaf);

    public static bool IsUnfinished(string path) => UnfinishedExt.Contains(Path.GetExtension(path) ?? "");

    public static bool IsNoise(string path)
    {
        var n = Path.GetFileName(path) ?? "";
        return n.Length == 0 || n[0] == '~' || n.StartsWith(".~", StringComparison.Ordinal) || NoiseNames.Contains(n);
    }

    /// <summary>A OneDrive (or similar) file that only exists online: opening it would start a download.</summary>
    public static bool IsOnlineOnly(FileAttributes a) => (a & OnlineOnly) != 0;

    /// <summary>Starts over, for example after sleep, an event overflow or a drive that came back. Catches up on what was missed.</summary>
    public void Restart(bool onlyIfBroken = false)
    {
        // Disposing a watcher waits for its handlers, and they wait for our lock: it must happen outside of it.
        FileSystemWatcher old = null; var before = Listed;
        try { Restart(onlyIfBroken, out old); }
        catch (Exception e) { Log.Write("restarting a folder watch", e); }
        finally { old?.Dispose(); }
        if (!before && Listed) Reached?.Invoke();
    }

    void Restart(bool onlyIfBroken, out FileSystemWatcher old)
    {
        old = null; var id = Native.FolderIdentity(Folder);
        lock (gate)
        {
            if (disposed || onlyIfBroken && watcher != null && id == identity) return;
            old = watcher; watcher = null; identity = id; deaf = false;
            if (id == null) return;
            FileSystemWatcher fresh = null;
            try
            {
                var w = fresh = new FileSystemWatcher(Folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite, InternalBufferSize = 65536 };
                w.Created += (_, e) => Touch(e.FullPath, false);
                w.Changed += (_, e) => OnChanged(e.FullPath);
                w.Deleted += (_, e) => Leave(e.FullPath);
                w.Renamed += (_, e) => OnRenamed(e.OldFullPath, e.FullPath);
                w.Error += (_, e) => OnError(e.GetException());
                w.EnableRaisingEvents = true;
                watcher = w;
                Compare();
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { watcher = null; ThreadPool.QueueUserWorkItem(_ => fresh?.Dispose()); }
        }
    }

    void OnError(Exception e)
    {
        // Too much at once: catch up. Anything else may come from a folder that opens but has no way to report changes, as on some servers.
        // It says so each time it is asked, so asking again at once would never end.
        lock (gate) { var again = DateTime.UtcNow - failed < TimeSpan.FromSeconds(30); if (e is not InternalBufferOverflowException) { failed = DateTime.UtcNow; if (again) { deaf = true; return; } } }
        ThreadPool.QueueUserWorkItem(_ => Restart());
    }

    /// <summary>Compares the folder with what we knew. The very first time, everything counts as already known.</summary>
    void Compare()
    {
        var now = new HashSet<string>(Directory.EnumerateFiles(Folder), StringComparer.OrdinalIgnoreCase);
        if (listed)
        {
            foreach (var f in now) if (!known.Contains(f)) Touch(f, false);
            foreach (var f in known.ToArray()) if (!now.Contains(f)) Leave(f);
        }
        else { known.UnionWith(now.Where(f => !IsUnfinished(f))); listed = true; }
    }

    /// <summary>Never later than already planned: a file that is written all the time would otherwise put everyone else off for ever.</summary>
    void Wake(int ms)
    {
        var at = DateTime.UtcNow.AddMilliseconds(ms).Ticks; if (disposed || at >= due) return;
        due = at; timer.Change(ms, Timeout.Infinite);
    }

    void Touch(string path, bool complete, bool download = false)
    {
        lock (gate)
        {
            if (disposed || IsNoise(path) || IsUnfinished(path)) return;
            // Downloaded again over the old file: that is a new arrival.
            if (download) { known.Remove(path); leaving.Remove(path); }
            // Deleted then written again within a second: programs save that way, it is the same file.
            if (leaving.Remove(path) && known.Contains(path)) { touched[path] = DateTime.UtcNow.AddMilliseconds(700); Wake(750); return; }
            if (known.Contains(path)) return;
            if (!pending.TryGetValue(path, out var c)) pending[path] = c = new Candidate { Seen = DateTime.UtcNow, Steady = DateTime.UtcNow };
            c.Complete |= complete; c.Next = DateTime.MinValue;
            Wake(complete ? 30 : 120);
        }
    }

    void OnChanged(string path)
    {
        lock (gate)
        {
            if (disposed) return;
            if (pending.TryGetValue(path, out var c)) { c.Next = DateTime.MinValue; Wake(120); }
            else if (known.Contains(path)) { touched[path] = DateTime.UtcNow.AddMilliseconds(700); Wake(750); }
        }
    }

    void Leave(string path)
    {
        lock (gate) { if (disposed || IsUnfinished(path) || IsNoise(path)) return; leaving[path] = DateTime.UtcNow.AddMilliseconds(1500); Wake(1550); }
    }

    void OnRenamed(string from, string to)
    {
        var real = from != null && !IsUnfinished(from) && !IsNoise(from);
        if (real && !IsUnfinished(to) && !IsNoise(to))
        {
            // Renamed by the user: not an arrival, unless we were still waiting for that very file.
            bool waited; lock (gate) { waited = pending.Remove(from); known.Remove(from); if (!waited) known.Add(to); }
            if (waited) Touch(to, false); else Moved?.Invoke(from, to);
            return;
        }
        // "report.docx" becoming "~WRL0002.tmp" is Word saving, not the user throwing the file away.
        if (real) { Leave(from); return; }
        Touch(to, true, download: IsUnfinished(from ?? "") && !IsNoise(from) && !from.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
    }

    void Tick()
    {
        List<string> ready = null, gone = null, updated = null;
        lock (gate) { due = long.MaxValue; if (disposed || ticking) return; ticking = true; }
        try
        {
            KeyValuePair<string, Candidate>[] todo; var now = DateTime.UtcNow;
            lock (gate)
            {
                todo = pending.Where(p => p.Value.Next <= now).ToArray();
                gone = Due(leaving, now); updated = Due(touched, now);
            }
            // Disk access happens outside the lock, so a slow drive never holds up new events.
            foreach (var p in todo)
            {
                var v = Check(p.Key, p.Value, now);
                if (v == Verdict.Wait) { p.Value.Next = now.AddMilliseconds(now - p.Value.Seen > TimeSpan.FromSeconds(10) ? 1000 : 150); continue; }
                lock (gate) { pending.Remove(p.Key); if (v is Verdict.Ready or Verdict.Skip) known.Add(p.Key); }
                if (v == Verdict.Ready) (ready ??= new()).Add(p.Key);
            }
            gone = gone?.Where(g => !File.Exists(g)).ToList();
            if (gone != null) lock (gate) foreach (var g in gone) known.Remove(g);
        }
        catch (Exception e) { Log.Write("folder watch", e); }
        finally
        {
            lock (gate)
            {
                ticking = false;
                if (pending.Count > 0) Wake(pending.Values.All(c => c.Next > DateTime.UtcNow.AddMilliseconds(500)) ? 1000 : 150);
                else if (leaving.Count + touched.Count > 0) Wake(400);
            }
        }
        if (gone != null) foreach (var g in gone) Gone?.Invoke(g);
        if (updated != null) foreach (var u in updated) Updated?.Invoke(u);
        if (ready != null) Found?.Invoke(ready);
    }

    static List<string> Due(Dictionary<string, DateTime> d, DateTime now)
    {
        List<string> due = null;
        foreach (var p in d.Where(p => p.Value <= now).ToArray()) { d.Remove(p.Key); (due ??= new()).Add(p.Key); }
        return due;
    }

    static Verdict Check(string path, Candidate c, DateTime now)
    {
        try
        {
            var a = File.GetAttributes(path);
            if ((a & FileAttributes.Directory) != 0) return Verdict.Drop;
            // Known from now on: a file of last year is no news the day it is fetched from the cloud.
            if ((a & (FileAttributes.Hidden | FileAttributes.System)) != 0 || IsOnlineOnly(a)) return Verdict.Skip;
            var f = new FileInfo(path); long size = f.Length, written = f.LastWriteTimeUtc.Ticks;
            if (size != c.Size || written != c.Written) { c.Size = size; c.Written = written; c.Steady = now; }
            if (size == 0) return now - c.Steady > TimeSpan.FromMinutes(10) ? Verdict.Drop : Verdict.Wait;
            if (!c.Complete && now - c.Steady < SteadyFor) return Verdict.Wait;
            return IsFree(path) ? Verdict.Ready : Verdict.Wait;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return now - c.Seen > TimeSpan.FromSeconds(2) ? Verdict.Drop : Verdict.Wait; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return now - c.Seen > TimeSpan.FromSeconds(30) ? Verdict.Drop : Verdict.Wait; }
    }

    /// <summary>False while another program is still writing to the file. Explorer reserves the full size at once, so size alone proves nothing.</summary>
    static bool IsFree(string path)
    {
        try { using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) return true; }
        catch (UnauthorizedAccessException) { return true; }
        catch (FileNotFoundException) { throw; }
        catch (IOException) { return false; }
    }

    public void Dispose()
    {
        FileSystemWatcher old;
        lock (gate) { disposed = true; old = watcher; watcher = null; pending.Clear(); leaving.Clear(); touched.Clear(); }
        old?.Dispose(); timer.Dispose(); health.Dispose();
    }
}
