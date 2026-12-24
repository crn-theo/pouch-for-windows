using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pouch;

/// <summary>Where Pouch lives on screen at this moment, in pixels. Chip is empty when there is none.</summary>
readonly struct Home
{
    public readonly Native.RECT Chip; public readonly Native.MONITORINFO Screen; public readonly double Scale;
    /// <summary>Whose pocket it is. Null on a screen without one.</summary>
    public readonly Seat Seat;
    readonly int bar;
    /// <summary>"bar" is the height of the taskbar.</summary>
    public Home(Native.RECT chip, Native.MONITORINFO screen, double scale, int bar = 0, Seat seat = null) { Chip = chip; Screen = screen; Scale = scale; this.bar = bar; Seat = seat; }
    /// <summary>On the same screen.</summary>
    public bool Beside(Home o) => Screen.Monitor.Left == o.Screen.Monitor.Left && Screen.Monitor.Top == o.Screen.Monitor.Top;
    public bool HasChip => Chip.Width > 0;
    /// <summary>The middle of the pocket. It stands at the right end of the chip, which grows to the left when it has something to say.</summary>
    public int Pocket => Chip.Right - (int)Math.Round(ChipView.Rest / 2.0 * Scale);
    /// <summary>True for a taskbar at the bottom, the usual place.</summary>
    public bool AtBottom => !HasChip || Chip.Centre.Y > (Screen.Monitor.Top + Screen.Monitor.Bottom) / 2;
    /// <summary>The part of the screen a card may cover. A taskbar that hides itself keeps its place: it comes back over it, and the pocket with it.</summary>
    public Native.RECT Free { get { var w = Screen.Work; return !HasChip ? w : AtBottom ? new(w.Left, w.Top, w.Right, Math.Min(w.Bottom, Math.Min(Chip.Top, Screen.Monitor.Bottom - bar))) : new(w.Left, Math.Max(w.Top, Math.Max(Chip.Bottom, Screen.Monitor.Top + bar)), w.Right, w.Bottom); } }
}

/// <summary>
/// Holds everything together. This part starts and stops Pouch and decides which window shows up when.
/// Seats.cs is about the pockets, Arrivals.cs about what comes in, Actions.cs about what goes out.
/// </summary>
sealed partial class Core : IDisposable
{
    const uint TrayMessage = Native.WM_APP + 7;
    public static readonly uint OpenMessage = Native.RegisterWindowMessageW("Pouch.Open"), QuitMessage = Native.RegisterWindowMessageW("Pouch.Quit"), TaskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");

    public Settings Settings { get; }
    public Store Store { get; }
    readonly string data, settingsFile, name;
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer save = new() { Interval = TimeSpan.FromMilliseconds(700) }, dwell = new() { Interval = TimeSpan.FromMilliseconds(200) }, settle = new() { Interval = TimeSpan.FromSeconds(2) }, shifted = new() { Interval = TimeSpan.FromMilliseconds(1200) }, near = new() { Interval = TimeSpan.FromMilliseconds(1500) };

    ClipboardHub hub; TerminalPaste terminal; PanelWindow panel; SettingsWindow options; RawWindow host; TrayIcon tray;
    Native.WinEventProc onForeground; IntPtr foregroundHook;
    DateTime pausedUntil = DateTime.MinValue; DispatcherTimer resume;
    bool quitting, settingsChanged; int shifts;
    /// <summary>The pocket under the pointer, and the one that is dragged from.</summary>
    Seat over, dragged;

    public bool Paused => pausedUntil > DateTime.UtcNow;
    public bool HasWsl { get; } = CountDistros() > 0;
    static int CountDistros() { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss"); return k?.SubKeyCount ?? 0; }
    /// <summary>True when another program already owns the chosen shortcut.</summary>
    public bool ShortcutTaken { get; private set; }

#if TEST
    // Tests bring their own. One that forgets must not reach the clipboard, the folders or the startup list of whoever runs it.
    public static Func<ClipboardHub> MakeHub = () => throw new InvalidOperationException("a test needs its own clipboard");
    public static Func<Guid, string> Known = _ => null;
    public static LoginList Login = new NoList();
    sealed class NoList : LoginList { protected override object this[string list] { get => null; set { } } }
#else
    public static readonly Func<ClipboardHub> MakeHub = () => new ClipboardHub();
    public static readonly Func<Guid, string> Known = Native.KnownFolder;
    public static readonly LoginList Login = new();
#endif

    /// <summary>"name" tells this Pouch from another one running on other data, for example a test.</summary>
    public Core(string dataFolder, string name = "Pouch")
    {
        data = dataFolder; this.name = name; settingsFile = Path.Combine(data, "settings.ini"); Log.Target = Path.Combine(data, "log.txt");
        Settings = Settings.Load(settingsFile); Log.Hold(Settings.FirstRun); Store = new Store(Path.Combine(data, "items.tsv"), () => Settings.KeepCount);
        Store.Dirty += () => { save.Stop(); save.Start(); }; save.Tick += (_, _) => SaveNow();
        near.Tick += (_, _) => { near.Stop(); panel.Unready(); };
        dwell.Tick += (_, _) => { dwell.Stop(); if (over is not { } s || !Listens(s) || Asking) return; if (Settings.Hover == HoverOpen.Always) OpenAt(s.Home, false); else Pull(s); };
        // Tidying up stops everything for a moment: never while the hand draws a box.
        settle.Tick += (_, _) => { if (marking != null && System.Windows.Input.Mouse.Captured != null) return; settle.Stop(); if (panel is not { IsOpen: true } && options == null && floats.All(f => f.Kept)) Task.Run(Tidy); };
        // The chip is placed again by another thread, which takes a moment, and longer when it waits for its neighbours. The cards follow it each time, or the screen they are on.
        shifted.Tick += (_, _) => { if (--shifts <= 0) shifted.Stop(); FollowBars(); var done = new List<Native.RECT>(); foreach (var f in floats.Where(f => !f.Leaving)) { f.Settle(On(f.Card.Centre), f.Where, done); done.Add(f.Card); } Hold(); };
    }

    /// <summary>
    /// Once nothing of ours is on screen, what a screenshot or the panel only needed for a moment goes back to Windows.
    /// Left alone, .NET waits for the next large picture before it looks, and that may be hours away.
    /// </summary>
    public void Settle() { settle.Stop(); settle.Start(); }
    static void Tidy()
    {
        // Pictures are released by the second round only. Packing what is left closes the holes they leave, which would otherwise count as ours.
        GC.Collect(); GC.WaitForPendingFinalizers();
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce; GC.Collect();
    }

    void SaveNow()
    {
        // Nothing is written before the user pressed Start on the setup page.
        save.Stop(); if (Settings.FirstRun) return; var kept = Store.Save(quitting ? 25 : 3);
        if (settingsChanged) try { Settings.Save(settingsFile); settingsChanged = false; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (kept) Log.Write("saving settings", e); kept = false; }
        // Somebody holds the file: again soon, then a little later each time.
        save.Interval = TimeSpan.FromMilliseconds(kept ? 700 : Math.Min(60_000, save.Interval.TotalMilliseconds * 2)); if (!kept && !quitting) save.Start();
    }

    // ---- start and stop

    public void Start()
    {
        Store.Load(); Store.Arrived += OnArrived;
        host = new RawWindow("PouchHost", IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_TOOLWINDOW, OnHost, name);
        hub = MakeHub(); hub.Picture += Keep; hub.FilesCopied += f => ui.BeginInvoke(new Action(() => { if (Settings.WatchCopies && !Settings.FirstRun) Take(f, ItemKind.Copy); }));
        terminal = new TerminalPaste(hub, () => Settings.TerminalPaste); hub.Replaced += terminal.Forget;
        terminal.Settled += paths => ui.BeginInvoke(new Action(() => { MarkUsed(paths); terminal.OnForeground(Native.GetForegroundWindow()); Settle(); }));
        terminal.Refused += () => ui.BeginInvoke(new Action(() => After(500, () => terminal.OnForeground(Native.GetForegroundWindow()))));
        terminal.Unsure += (h, ms) => After(ms, () => { var now = Native.GetForegroundWindow(); terminal.OnForeground(now == IntPtr.Zero ? h : now); });
        Remember(Native.GetForegroundWindow());
        onForeground = (_, _, h, _, _, _, _) => { try { Remember(h); terminal.OnForeground(h); if (floats.Count > 0) { var framing = Captures(Native.ProcessName(h)); foreach (var f in floats) f.Await(framing); } } catch (Exception e) { Log.Write("foreground", e); } };
        foregroundHook = Native.SetWinEventHook(3, 3, IntPtr.Zero, onForeground, 0, 0, 2);
        tray = new TrayIcon(host.Handle, TrayMessage);
        panel = new PanelWindow(this); panel.OpenChanged += () => { foreach (var s in seats) s.Face.SetOpen(panel.IsOpen && IsAt(s)); Hold(); }; panel.Away += () => { if (over != null) ui.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (over != null) panel.Ready(over.Home); })); };
        SystemParameters.StaticPropertyChanged += (_, a) => { if (a.PropertyName is "HighContrast") Retheme(); };
        if (name == "Pouch") FollowTheProgram(); Apply(); settingsChanged = false; Seed(); ShowLatest();
        After(900, panel.WarmUp, DispatcherPriority.ApplicationIdle); ahead = new Ahead(this);
        if (Settings.FirstRun) After(1200, () => ShowSetup());
        // Without a taskbar we are never told that the chip does not fit.
        After(3000, () => { Main.Fits ??= false; ShowTray(); CheckMissing(); });
    }

    static void After(int ms, Action go, DispatcherPriority priority = DispatcherPriority.Background)
    {
        var t = new DispatcherTimer(priority) { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); go(); }; t.Start();
    }

    /// <summary>Puts the current settings to work. Safe to call as often as needed.</summary>
    public void Apply()
    {
        Settings.Clamp(); RegisterShortcut(); WatchFolders(); hub.Enabled = !Paused && (Settings.WatchScreenshots || Settings.WatchCopies);
        if (Settings.ShowChip && Main.Chip == null) Sit(Main); else if (!Settings.ShowChip && Main.Chip != null) Unsit(Main);
        FollowBars(); ShowTray(); settingsChanged = true; save.Stop(); save.Start();
    }

    /// <summary>The chip keeps its place while something of ours stands above it. A card kept on screen may stay for hours: that one does not count.</summary>
    void Hold() { foreach (var s in seats) if (s.Chip != null) s.Chip.Busy = panel.IsOpen && IsAt(s) || floats.Any(f => !f.Kept && f.Home.Seat == s); }

    /// <summary>The icon near the clock only appears when the chip cannot, in the main taskbar.</summary>
    void ShowTray() => tray.Show(!Settings.ShowChip || Main.Fits == false);

    public void Dispose()
    {
        if (quitting) return;
        quitting = true; ahead?.Dispose(); SaveNow(); Native.UnhookWinEvent(foregroundHook); Native.UnregisterHotKey(host.Handle, 1); tray.Show(false);
        foreach (var w in watches) w.Watch.Dispose(); foreach (var s in seats) s.Chip?.Dispose(); hub.Dispose(); setup?.Close();
        // A screenshot taken just before is still on its way to the disk.
        try { saving.Wait(1000); } finally { host.Destroy(); }
    }

    public void Quit() { Dispose(); EndLoop(); }

    /// <summary>The loop is ours, see Program: closing the application does not end it.</summary>
    public static void EndLoop(int code = 0) { Application.Current.Shutdown(code); Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Normal); }

    IntPtr? OnHost(uint m, IntPtr w, IntPtr l)
    {
        if (m == Native.WM_HOTKEY) { if (panel.IsOpen && panel.HasFocus) panel.Dismiss(); else OpenPanel(true, true); return IntPtr.Zero; }
        if (m == OpenMessage) { OpenAt(Nearby().Home, true); return IntPtr.Zero; }
        if (m == QuitMessage) { ui.BeginInvoke(new Action(Quit)); return IntPtr.Zero; }
        // Windows is about to end the session: the list is safe from here on, whatever happens. But another program may still say no, so nothing closes yet.
        if (m == 0x11 /* WM_QUERYENDSESSION */) { SaveNow(); return new IntPtr(1); }
        // Now it is decided. Windows may stop us as soon as this returns.
        if (m == 0x16 /* WM_ENDSESSION */) { if (w != IntPtr.Zero) Quit(); return IntPtr.Zero; }
        // While a menu is open the keyboard is here: Esc closes it, as everywhere.
        if (m == 0x100 && w.ToInt64() == 0x1B && Asking) { Unmenu(); return IntPtr.Zero; }
        if (m == TaskbarCreated) { ui.BeginInvoke(new Action(Recheck)); tray.Restore(); return null; }
        // This window is never closed by Alt+F4: the shortcut and the icon depend on it.
        if (m == Native.WM_CLOSE) return IntPtr.Zero;
        // What was opened at a place that may be gone closes, as the menus of Windows do. The cards stay, and move.
        if (m == Native.WM_DISPLAYCHANGE) { Shift(); ui.BeginInvoke(new Action(() => { Recheck(); Unmenu(); panel?.Dismiss(); options?.Close(); })); }
        // 0x2F: the part of the screen left by the taskbar and its like has changed.
        else if (m == Native.WM_SETTINGCHANGE) ui.BeginInvoke(new Action(() => { Recheck(); Retheme(); if (w.ToInt64() == 0x2F) Shift(); }), DispatcherPriority.Background);
        else if (m == Native.WM_POWERBROADCAST && w.ToInt64() == 0x12) ui.BeginInvoke(new Action(WakeUp), DispatcherPriority.Background);
        else if (m == TrayMessage) { OnTray((uint)(l.ToInt64() & 0xFFFF)); return IntPtr.Zero; }
        return null;
    }

    void Shift() { shifts = 3; shifted.Stop(); shifted.Start(); }
    void WakeUp() { Recheck(); var all = watches.Select(w => w.Watch).ToList(); Task.Run(() => { foreach (var f in all) f.Restart(); }); }

    bool trayWasOpen;
    void OnTray(uint m)
    {
        // Pressing the icon already takes the focus away and closes the panel. Without this, a second click would open it again.
        if (m == Native.WM_LBUTTONDOWN) trayWasOpen = panel.IsOpen || DateTime.UtcNow - panel.ClosedAt < TimeSpan.FromMilliseconds(300);
        else if (m == Native.WM_LBUTTONUP) { if (trayWasOpen) panel.Dismiss(); else OpenPanel(true); trayWasOpen = false; }
        else if (m == Native.WM_RBUTTONUP) ShowMenu(Main);
    }

    bool? dark;
    void Retheme()
    {
        var now = Look.TaskbarIsDark(); if (dark == now && !SystemParameters.HighContrast && !Look.HighContrast) return;
        dark = now; Look.Apply(Application.Current.Resources); foreach (Window w in Application.Current.Windows) Look.Repaint(w); foreach (var s in seats) s.Face.SetHost(s.High, s.Dpi); UpdateLoad();
    }

    void RegisterShortcut()
    {
        Native.UnregisterHotKey(host.Handle, 1); var s = Shortcut.Parse(Settings.Hotkey);
        ShortcutTaken = s != null && !Native.RegisterHotKey(host.Handle, 1, s.Mods | 0x4000, s.Vk);
        if (ShortcutTaken) Log.Write("the shortcut is already taken");
    }

    static string Program => "\"" + Native.OwnPath() + "\"";

    /// <summary>Windows said no the last time.</summary>
    bool refused;
    public bool StartsWithWindows
    {
        get => Login.Command != null && !Login.TurnedOff;
        set { if (!Enlist(() => { Login.Command = value ? Program : null; if (value) Login.TurnOn(); })) { refused = true; Tell("Could not set Open at login", 6, failure: true); } }
    }

    /// <summary>A policy or an antivirus may forbid that list. Nothing else has to suffer from it.</summary>
    static bool Enlist(Action change) { try { change(); return true; } catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { Log.Write("the startup list", e); return false; } }

    /// <summary>When the program was moved to another folder, its entry in the Windows startup list moves with it. Turned off in Task Manager, it stays off.</summary>
    static void FollowTheProgram() => Enlist(() => { if (Login.Command is { } old && old != Program) Login.Command = Program; });

    // ---- which window, and where

    readonly List<FloatWindow> floats = new();
    void LeaveFloats() { foreach (var f in floats.Where(f => !f.Kept).ToList()) f.Leave(false); }

    /// <summary>In every pocket. "landing" lets it fall into one of them: "at", or the nearest. In the others it is simply there.</summary>
    void ShowLatest(bool landing = false, Seat at = null) { if (landing && !seats.Contains(at)) at = Nearby(); foreach (var s in seats) s.Face.SetItem(Store.Latest, landing && s == at); UpdateLoad(); }

    /// <summary>What a drag from the chip would hand over right now.</summary>
    public DragLoad InHand => Main.Chip?.Load;
    public PanelWindow Panel => panel;
    public IReadOnlyList<FloatWindow> Floats => floats;
    /// <summary>The panel was open when the pocket was pressed. The press alone may have closed it, by taking the focus: the release must not open it again.</summary>
    bool chipWasOpen; int pressedAt;
    /// <summary>The panel was the one of the pocket that is pressed. While the button is held it may have left, and be waiting at this one already.</summary>
    bool under;
    Item loaded;
    /// <summary>Gives the chips what they hand over when they are dragged. Follows the latest item when its picture arrives or its file is renamed.</summary>
    void UpdateLoad()
    {
        var i = Store.Latest;
        if (loaded != i) { if (loaded != null) loaded.PropertyChanged -= OnLoaded; loaded = i; if (i != null) i.PropertyChanged += OnLoaded; }
        var chips = seats.Where(s => s.Chip != null).ToList(); if (chips.Count == 0) return;
        if (i == null) { foreach (var s in chips) s.Chip.Load = null; return; }
        // The same for all, except for its size where the screens are not at the same scale.
        i.NeedThumb(); var paths = new[] { i.Path }; var loads = chips.GroupBy(s => s.Dpi).SelectMany(g => { var load = new DragLoad { Paths = paths, Image = DragPicture.Of(new[] { i }, g.Key / 96.0) }; return g.Select(s => (To: s.Chip, Load: load)); }).ToList();
        if (!Files.IsRemote(i.Path)) { foreach (var l in loads) l.To.Load = l.Load; return; }
        // Asking about a file on a server can take long. The chip shares its input with the taskbar, so it must not be the one waiting.
        foreach (var l in loads) l.To.Load = null;
        Task.Run(() => { var names = new ShellNames(paths); foreach (var l in loads) l.Load.Names = names; ui.BeginInvoke(new Action(() => { if (loaded == i && i.Path == paths[0]) foreach (var l in loads) l.To.Load = l.Load; })); });
    }
    void OnLoaded(object s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName is nameof(Item.Thumb) or nameof(Item.Path)) UpdateLoad(); }

    Item prepared; BitmapSource atHand;
    /// <summary>The pointer is on the pocket: the picture is read now, so that it is there when it comes out.</summary>
    void Prepare(Seat s)
    {
        prepared = Store.Latest; atHand = null; if (prepared is not { } i || floats.Any(f => !f.Leaving && IsOf(f, s) && f.Items.Contains(i))) return;
        if (i.IsImage) Pictures.Load(i.Path, (int)(300 * s.Home.Scale), ui, (image, real) => { if (prepared != i) return; if (real) atHand = image; Rehearse(i); }); else { i.NeedPage(); i.NeedSheet(); }
    }

    /// <summary>The card stands above this pocket: the pointer can go from one to the other.</summary>
    static bool IsOf(FloatWindow f, Seat s) => !f.Far && f.Home.Seat == s;

    FloatWindow ready;
    /// <summary>The card itself waits behind the scenes, so that it comes out the instant it is asked for.</summary>
    void Rehearse(Item i) { Unready(); if (over is not { } s || panel.IsOpen || !dwell.IsEnabled) return; ready = new FloatWindow(this, new[] { i }, atHand); ready.Wait(s.Home, Taken()); }
    void Unready() { ready?.Discard(); ready = null; }
    List<Native.RECT> Taken() => floats.Where(f => f.Held && !f.Leaving).Select(f => f.Card).ToList();

    /// <summary>Pulls the latest out of the pocket, for as long as the pointer stays.</summary>
    void Pull(Seat s)
    {
        if (Store.Latest is not { } i || quitting) return; var wait = ready; ready = null; if (wait != null && (wait.Items[0] != i || floats.Any(f => IsOf(f, s) && f.Items.Contains(i)))) { wait.Discard(); wait = null; }
        if (floats.FirstOrDefault(f => IsOf(f, s) && f.Items.Contains(i)) is { } there)
        {
            // Out already, because it just arrived: then it stays. On its way back in: it comes out again as soon as it is there.
            if (!there.Leaving) there.Linger(); else there.Gone += _ => { if (over != s) return; if (prepared != Store.Latest) Prepare(s); dwell.Stop(); dwell.Start(); };
            return;
        }
        // Out on another screen, where the hand is not any more.
        foreach (var f in floats.Where(f => !IsOf(f, s) && !f.Held && f.Items.Contains(i)).ToList()) f.Leave(false);
        var w = wait ?? new FloatWindow(this, new[] { i }, prepared == i ? atHand : null); prepared = null; atHand = null; w.Launched += () => s.Face.SetOut(true); w.Linger(); Put(w, s.Home, FloatCorner.NearChip, pulled: true);
    }

    /// <summary>Puts a card on screen, clear of those the user is busy with, and tells the pocket when it is gone.</summary>
    void Put(FloatWindow w, Home home, FloatCorner where, bool pulled = false, bool still = false)
    {
        var others = Taken(); floats.Add(w);
        w.Gone += f =>
        {
            floats.Remove(f); if (quitting) return; Hold();
            // The latest may still be on another card: the pocket gets it back with that one.
            var with = floats.Where(o => !o.Kept && o.Items.Contains(Store.Latest)).ToList(); foreach (var s in seats) if (s != dragged && !with.Any(o => o.Pulled && o.Home.Seat == s)) s.Face.SetOut(false); if (with.Count == 0) ShowLatest(!f.Pulled, f.Home.Seat); Settle();
        };
        w.Appear(home, where, others, pulled, still); Hold();
    }

    /// <summary>The first tries were bad: only the last one stays, in the same place.</summary>
    public void Only(FloatWindow f) { var w = new FloatWindow(this, new[] { f.Items[0] }, null); if (f.Kept) w.Keep(); f.Leave(false); Put(w, f.Home, f.Where, still: true); }

    /// <summary>A card that stays leaves the pocket to what it hands over. Once let go of, it has its file with it again.</summary>
    public void OnKept(FloatWindow f) { Hold(); var s = seats.Contains(f.Home.Seat) ? f.Home.Seat : Main; if (f.Kept) { s.Face.SetOut(false); ShowLatest(true, s); } else if (f.Items.Contains(Store.Latest)) s.Face.SetOut(true); }

    /// <summary>The capture tool of Windows, in its two forms.</summary>
    internal static bool Captures(string program) => program.ToLowerInvariant() is "snippingtool" or "screenclippinghost";

    void OnChipPressed(Seat s, int at) { dwell.Stop(); Unready(); pressedAt = at; under = IsAt(s); chipWasOpen = (panel.Slipped(at) || panel.IsOpen && panel.HasFocus) && under; }

    /// <summary>Resting on it does something: the panel is closed, or stands above another one and may come over.</summary>
    bool Listens(Seat s) => !panel.IsOpen || Settings.Hover == HoverOpen.Always && !IsAt(s) && !panel.HasFocus;

    void OnChipMouse(Seat s, uint m)
    {
        switch (m)
        {
            case Native.WM_MOUSEMOVE:
                if (over == s) return;
                // Each one speaks from a thread of its own: this one may be heard before the other says that the pointer left.
                if (over != null) OnChipMouse(over, Native.WM_MOUSELEAVE);
                over = s; s.Face.Hover(true); near.Stop(); ui.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (over == s) panel.Ready(s.Home); }));
                if (Settings.Hover == HoverOpen.Never || !Listens(s)) return; if (Settings.Hover == HoverOpen.Latest) Prepare(s); dwell.Start();
                return;
            case Native.WM_MOUSELEAVE: s.Face.Hover(false); if (over != s) return; over = null; near.Start(); dwell.Stop(); Unready(); prepared = null; atHand = null; return;
            case Native.WM_LBUTTONUP: dwell.Stop(); chipWasOpen |= panel.Slipped(pressedAt) && under; if (chipWasOpen) { chipWasOpen = false; panel.Dismiss(); } else OpenAt(s.Home, true); return;
            case Native.WM_MBUTTONUP: if (Store.Latest is { } i) CopyPath(new[] { i }, Settings.PathStyle, (said, ok) => Tell(said, 1.4, !ok, s)); return;
            case Native.WM_RBUTTONUP: ShowMenu(s); return;
        }
    }

    /// <summary>The user comes from VS Code or a relative of it, whose terminal takes a path and not a picture.</summary>
    public bool FromEditor => previous != IntPtr.Zero && ShiftForEditors.Editors.Contains(Native.ProcessName(previous));
    /// <summary>From the keyboard, it opens on the screen the user is looking at.</summary>
    public void OpenPanel(bool focus, bool byShortcut = false) => OpenAt(byShortcut ? Eyes() : Home, focus);
    void OpenAt(Home home, bool focus) { if (Settings.FirstRun) { ShowSetup(home); return; } Unmenu(); LeaveFloats(); options?.Close(); panel.Open(home, focus); }

    /// <summary>Opens where it was asked from: "at", or the panel that has just made room for it.</summary>
    public void ShowSettings(Home? at = null)
    {
        if (Settings.FirstRun) { ShowSetup(at); return; }
        var home = at ?? (panel.IsOpen || DateTime.UtcNow - panel.ClosedAt < TimeSpan.FromSeconds(1) ? Now(panel.At) : Home);
        // On its way out on another screen, it goes on leaving and another one opens here. While a folder is being chosen it cannot leave, and only comes to the front.
        if (options is { Choosing: false } old && !old.At.Beside(home)) { options = null; old.Close(); }
        if (options == null) { var w = options = new SettingsWindow(this); w.Closed += (_, _) => { if (options == w) options = null; Settle(); }; }
        options.Open(home);
    }

    void ShowMenu(Seat s)
    {
        // The card stood where the menu opens.
        dwell.Stop(); Unready(); LeaveFloats(); panel.Dismiss(); var m = new ContextMenu();
        void Add(string text, Action go, string keys = "", bool on = true) { var x = new MenuItem { Header = text, InputGestureText = keys, IsEnabled = on }; x.Click += (_, _) => go(); m.Items.Add(x); }
        Add("Open", () => OpenAt(s.Home, true), ShortcutTaken || Settings.Hotkey.Length == 0 ? "" : string.Join("+", Shortcut.Parse(Settings.Hotkey).Labels()));
        Add("Copy latest path", () => OnChipMouse(s, Native.WM_MBUTTONUP), "Middle click", Store.Latest != null); Add("Open screenshots folder", OpenShots);
        m.Items.Add(new Separator());
        if (Paused) Add("Resume", () => Pause(TimeSpan.Zero)); else Add("Pause for an hour", () => Pause(TimeSpan.FromHours(1)));
        Add("Settings", () => ShowSettings(s.Home)); m.Items.Add(new Separator()); Add("Quit Pouch", Quit);
        Show(m);
    }

    ContextMenu menu;
    bool Asking => menu is { IsOpen: true };
    void Unmenu() { if (Asking) menu.IsOpen = false; }
    /// <summary>Opens a menu at the pointer, for what never takes the focus itself.</summary>
    public void Show(ContextMenu m, Action closed = null)
    {
        Unmenu(); menu = m; m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        // Without a window of ours in front, the menu would not close when clicking elsewhere. Afterwards, the keyboard goes back where it was.
        m.Closed += (_, _) => { closed?.Invoke(); ui.BeginInvoke(new Action(() => { if (!quitting && !Asking && Native.GetForegroundWindow() == host.Handle && Native.IsWindow(previous)) Native.SetForegroundWindow(previous); }), DispatcherPriority.Background); };
        Native.SetForegroundWindow(host.Handle); m.IsOpen = true;
    }

    public void Pause(TimeSpan t)
    {
        pausedUntil = t == TimeSpan.Zero ? DateTime.MinValue : DateTime.UtcNow + t; resume?.Stop(); foreach (var s in seats) s.Face.SetPaused(Paused); tray.SetTip(Paused ? "Pouch, paused" : "Pouch"); Apply();
        if (Paused) { resume = new DispatcherTimer { Interval = t }; resume.Tick += (_, _) => Pause(TimeSpan.Zero); resume.Start(); }
    }

    /// <summary>Says something in the taskbar, at "at" or where the user is. A failure must be seen even when there is no chip, or no room in it for words.</summary>
    public void Tell(string text, double seconds, bool failure = false, Seat at = null)
    {
        bool Says(Seat s) => s.Chip != null && s.Fits == true && s.Face.Say(text, seconds); var one = at ?? Speaker(); if (Says(one) || !failure || one != Main && Says(Main)) return;
        tray.Show(true); tray.Notify(text); After(10_000, ShowTray);
    }
}

/// <summary>What Windows starts at login. It keeps two lists: the commands, and the ones the user turned off in Task Manager or in the settings of Windows.</summary>
class LoginList
{
    const string Commands = @"Software\Microsoft\Windows\CurrentVersion\Run", Choices = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    protected virtual object this[string list]
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(list); return k?.GetValue("Pouch"); }
        set { if (value != null) { using var k = Registry.CurrentUser.CreateSubKey(list); k.SetValue("Pouch", value); } else { using var k = Registry.CurrentUser.OpenSubKey(list, true); k?.DeleteValue("Pouch", false); } }
    }

    public string Command { get => this[Commands] as string; set => this[Commands] = value; }
    /// <summary>An odd first byte means off. Nothing written means on.</summary>
    public bool TurnedOff => this[Choices] is byte[] { Length: > 0 } b && (b[0] & 1) == 1;
    public void TurnOn() { if (TurnedOff) this[Choices] = null; }
}
