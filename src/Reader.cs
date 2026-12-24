using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace Pouch;

/// <summary>How soon an answer is wanted. Somebody waits for the first two, and the others step back for them.</summary>
enum Haste { Now, Search, New, Old }

/// <summary>What has to be known before a file is read ahead, in seconds. "Taken": this is no time for it at all. "Shown": something of ours is on screen, for a moment.</summary>
readonly record struct Moment(double Time, double Calm, bool Plugged, bool Taken, bool Shown);

/// <summary>
/// Reads files before anybody searches, so that the search is ready first. What just came in is read a few seconds later. The older ones only while the computer is plugged in and left alone.
/// It lives on the UI thread and only decides: the second process does the work. With nothing to read, no clock is running here.
/// </summary>
sealed class Ahead : IDisposable
{
    /// <summary>Seconds between the last arrival and its reading, and without a hand on the computer before the older ones are read.</summary>
    public const double Soon = 4, Still = 60;
    /// <summary>Never read ahead when it holds more than this, in bytes or in pixels. A search still does.</summary>
    const long Large = 30_000_000;
    /// <summary>Of the older ones, no more is read ahead than this many letters, about 12 MB in memory.</summary>
    internal const long Most = 3_000_000;
    /// <summary>More than this, each less than "Soon" after the one before, is a folder that was dropped or is being unpacked, and no capture: the rest of it waits with the older ones.</summary>
    const int Few = 10;
    const double Never = double.PositiveInfinity;

    // Tests put their own in place of the clock, of the hands of the user, of the cable, of the film and of the disk.
    public static bool On = true;
    public static Func<double> Time = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, Calm = Native.Calm;
    public static Func<bool> Plugged = () => Native.Plugged, Film = () => !Popup.Demo && Native.SHQueryUserNotificationState(out var s) == 0 && s is 2 or 3 or 4;
    /// <summary>In this very computer: neither on a server, nor on something one pulls out, a disk on a USB cable included.</summary>
    public static Func<string, bool> AtHome = p => p.Length > 2 && p[1] == ':' && Native.GetDriveTypeW(p.Substring(0, 2) + "\\") == 3 && Native.BusOf(p[0]) is not (7 or 12);

    readonly Core core; readonly DispatcherTimer next = new(DispatcherPriority.Background); readonly RawWindow ear; bool gone;
    readonly HashSet<Item> fresh = new(); double landed; int crowd;
    /// <summary>Those that are left to the search, with the path they had.</summary>
    readonly Dictionary<Item, string> passed = new();
    volatile Item reading;
    /// <summary>The one that is being read ahead right now.</summary>
    public Item Reading => reading;

    public Ahead(Core core)
    {
        this.core = core; next.Tick += (_, _) => Step(); if (!On) return;
        core.Store.Arrived += Landed; core.Panel.OpenChanged += Turned;
        // Never seen: Windows tells it when the cable comes and goes, and when a sleep is over, during which it may have come too.
        ear = new RawWindow("PouchCable", IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_TOOLWINDOW, (m, w, _) => { if (m == Native.WM_POWERBROADCAST) { if (w.ToInt64() == 0xA) Wake(1); else if (w.ToInt64() == 0x12 && !next.IsEnabled) Wake(Still); } return null; }); Wake(Still);
    }

    public void Dispose() { gone = true; next.Stop(); core.Store.Arrived -= Landed; core.Panel.OpenChanged -= Turned; ear?.Destroy(); }

    public void Landed(IReadOnlyList<Item> items)
    {
        foreach (var i in passed.Keys.Where(i => !core.Store.Items.Contains(i)).ToList()) passed.Remove(i);
        if (Time() - landed > Soon) crowd = 0; landed = Time();
        foreach (var i in items) { passed.Remove(i); if (++crowd <= Few) fresh.Add(i); } Wake(Soon);
    }
    void Turned() { if (!core.Panel.IsOpen) Wake(1); }

    void Wake(double seconds) { next.Stop(); if (gone || reading != null || seconds == Never) return; next.Interval = TimeSpan.FromSeconds(Math.Max(0.05, seconds)); next.Start(); }

    bool Waits(Item i) => i.Inside == null && i.Available && !(passed.TryGetValue(i, out var p) && p == i.Path) && Core.HasWords(i);

    /// <summary>What to read now, or in how many seconds to ask again. The newest first.</summary>
    internal (Item Item, Haste Haste, double Wait) Next(Moment m)
    {
        (Item, Haste, double) In(double seconds) => (null, default, seconds); var all = core.Store.Items;
        if (all.FirstOrDefault(Waits) is not { } old) { fresh.Clear(); return In(Never); }
        if (m.Taken) return In(30);
        if (fresh.Count > 0 && all.FirstOrDefault(i => fresh.Contains(i) && Waits(i)) is { } i) { var wait = Math.Max(landed + Soon - m.Time, m.Shown ? 1 : 0); return wait > 0 ? In(wait) : (i, Haste.New, 0); }
        // The cable tells us when it is back.
        fresh.Clear(); if (!m.Plugged || all.Sum(x => (long)(x.Inside?.Length ?? 0)) > Most) return In(Never);
        return m.Calm < Still ? In(Math.Max(1, Still - m.Calm)) : m.Shown ? In(5) : (old, Haste.Old, 0);
    }

    /// <summary>One file, then it looks around again: whoever is back finds it stopped.</summary>
    internal void Step()
    {
        next.Stop(); if (gone || reading != null) return; var (i, haste, wait) = Next(core.Around); if (i == null) { Wake(wait); return; }
        reading = i; var path = i.Path; core.ReadAhead(i, haste, read =>
        {
            reading = null; if (read == false) passed[i] = path;
            // Somebody who waits came first: this one is for later.
            if (read == null) Wake(2); else if (!gone) next.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Step));
        });
    }

    /// <summary>Asks the disk, so not on the UI thread. What is hidden or encrypted is private.</summary>
    public static bool Welcomes(string path, long pixels)
    {
        try
        {
            var f = new FileInfo(path); if (!AtHome(path) || !f.Exists || (f.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Encrypted)) != 0 || FolderWatch.IsOnlineOnly(f.Attributes) || f.Length > Large) return false;
            return !FileKinds.IsImage(path) || (pixels > 0 ? pixels : Pictures.Measure(path) is { } m ? (long)m.W * m.H : 0) <= Large;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }
}
