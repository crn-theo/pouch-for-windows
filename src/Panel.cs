using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Pouch;

/// <summary>What opens above the chip: the wall, and under it one capsule that searches, filters and tells what is going on.</summary>
sealed class PanelWindow : Popup
{
    public const double Wide = 420, Side = 56, Top0 = 44, Air = 12;
    const int MostRows = 5;

    readonly Core core; readonly FrameworkElement view; readonly Wall wall = new(); readonly LoupeWindow loupe = new();
    readonly TextBox query; readonly ToggleButton shots, docs; readonly Button path, pick;
    readonly DispatcherTimer rest = new() { Interval = TimeSpan.FromMilliseconds(600) }, leave = new() { Interval = TimeSpan.FromMilliseconds(150) }, clock = new() { Interval = TimeSpan.FromSeconds(20) }, undoUntil = new() { Interval = TimeSpan.FromSeconds(6) }, more = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly ScaleTransform zoom = new(1, 1);
    DateTime outsideSince = DateTime.MaxValue, graceUntil; bool dragging, menuOpen, stale, done, canUndo; double room = 700; string notice;
    Item pressed; int removed; ContextMenu asked;

    /// <summary>Where the visible card sits on screen, in pixels.</summary>
    public Native.RECT Card { get; private set; }
    public bool IsOpen { get; private set; }
    /// <summary>When it last closed, in universal time.</summary>
    public DateTime ClosedAt { get; private set; }
    public event Action OpenChanged;
    public Wall Wall => wall;

    T Get<T>(string name) => (T)view.FindName(name);
    static void Seen(UIElement e, bool on) => e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    public PanelWindow(Core core) : base(true)
    {
        this.core = core; view = Look.Load<FrameworkElement>(Embedded.PanelView); view.Margin = new Thickness(Side, Top0, Side, Air); view.VerticalAlignment = VerticalAlignment.Bottom; view.RenderTransform = zoom; Content = view;
        query = Get<TextBox>("Query"); shots = Get<ToggleButton>("Shots"); docs = Get<ToggleButton>("Docs"); path = Get<Button>("Path"); pick = Get<Button>("Pick"); Get<Grid>("Host").Children.Insert(0, wall);

        // Many files can come at once: they are shown together.
        var coming = false; core.Store.Items.CollectionChanged += (_, _) => { if (!IsOpen || coming) return; coming = true; Dispatcher.BeginInvoke(new Action(() => { coming = false; Refresh(); })); };
        query.TextChanged += (_, _) => { walked = false; Seek(); Refresh(now: true); wall.ScrollTo(0); Aim(query.Text.Length > 0 ? wall.Items.FirstOrDefault() : null); Nothing(); };
        more.Tick += (_, _) =>
        {
            // What is found inside files waits while the pointer is on the wall: nothing may move under it.
            more.Stop(); if (!IsOpen || query.Text.Length == 0) return; if (wall.Under != null && !wall.ByKeyboard) { stale = true; RefreshBar(); return; }
            var none = wall.Items.Count == 0; Refresh(now: true); if (none && wall.Items.Count > 0) Aim(wall.Items[0]); Nothing();
        };
        shots.Click += (_, _) => { docs.IsChecked = false; Filtered(); }; docs.Click += (_, _) => { shots.IsChecked = false; Filtered(); };
        Get<Button>("Tune").Click += (_, _) => { Dismiss(); core.ShowSettings(); }; Get<Button>("Reset").Click += (_, _) => { query.Text = ""; query.Focus(); };
        Get<Button>("CopyMany").Click += (_, _) => Copy(Targets()); Get<Button>("PathMany").Click += (_, _) => CopyPath(Targets(), core.Settings.PathStyle); Get<Button>("NoneMany").Click += (_, _) => { wall.Clear(); query.Focus(); };
        path.Click += (_, _) => { if ((wall.Under ?? wall.Items.FirstOrDefault()) is { } i) CopyPath(new[] { i }, core.Settings.PathStyle); };
        pick.Click += (_, _) => { if (wall.Under is { } i) wall.Toggle(i); };
        Get<Button>("NoticeDo").Click += (_, _) => Undo(); Get<Button>("Resume").Click += (_, _) => { core.Pause(TimeSpan.Zero); RefreshBar(); }; Get<Button>("Folder").Click += (_, _) => { Dismiss(); core.OpenShots(); };
        undoUntil.Tick += (_, _) => Untell();

        var host = Get<Grid>("Host"); OnDrag(host, a => { pressed = Wall.ItemAt(a.OriginalSource); wall.Hold(); wall.TileOf(pressed)?.Press(true); return pressed != null; }, StartDrag, Click); host.PreviewMouseLeftButtonUp += (_, _) => wall.TileOf(pressed)?.Press(false);
        host.PreviewMouseRightButtonUp += (_, a) => { if ((Wall.ItemAt(a.OriginalSource) ?? (InButton(a.OriginalSource) ? wall.Under ?? wall.Items.FirstOrDefault() : null)) is { } i) { Menu(i, false); a.Handled = true; } };
        host.PreviewMouseMove += (_, a) => Hover(a.OriginalSource); host.MouseLeave += (_, _) => { if (menuOpen) return; if (!wall.ByKeyboard) wall.Point(null, false); if (stale) Refresh(now: true); };
        host.SizeChanged += (_, a) => host.Clip = new RectangleGeometry(new Rect(0, Veil.Cut, a.NewSize.Width, Math.Max(0, a.NewSize.Height - 2 * Veil.Cut)));
        view.MouseLeave += (_, _) => { if (stale) Refresh(now: true); }; view.PreviewMouseWheel += (_, a) => { loupe.Hide(); rest.Stop(); wall.Wheel(a.Delta, a.Timestamp); a.Handled = true; };
        wall.UnderChanged += OnUnder; wall.PickedChanged += () => { Untell(); PlaceButtons(); }; wall.Scrolled += Fades; wall.Rested += () => Settled(host); wall.Placed += () => { PlaceButtons(); Fades(); }; Get<Canvas>("Over").RenderTransform = wall.Shift;
        rest.Tick += (_, _) => { rest.Stop(); if (wall.Under is { IsFolder: false } i && (i != wall.Items.FirstOrDefault() || !i.HasPicture || i.PixelWide > 2 * wall.RectOf(i).Width * VisualTreeHelper.GetDpi(this).DpiScaleX)) ShowLoupe(i, false); };

        stage = new(this); PreviewKeyDown += OnKey; Deactivated += (_, _) => { if (!IsOpen || dragging || menuOpen || done || DateTime.UtcNow <= graceUntil) return; slipped = true; slippedAt = Environment.TickCount; Dismiss(); };
        leave.Tick += (_, _) => CheckPointer(); clock.Tick += (_, _) => { foreach (var i in core.Store.Items) i.Tick(); };

        view.AllowDrop = true; var drop = Get<Plate>("Drop"); bool Takes(DragEventArgs a) => !DragOut.Active && a.Data.GetDataPresent(DataFormats.FileDrop);
        view.PreviewDragEnter += (_, a) => Seen(drop, Takes(a)); view.PreviewDragLeave += (_, _) => Seen(drop, false);
        view.PreviewDragOver += (_, a) => { a.Effects = !Takes(a) ? DragDropEffects.None : (a.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : a.AllowedEffects & DragDropEffects.Copy; a.Handled = true; };
        view.PreviewDrop += (_, a) => { Seen(drop, false); if (Takes(a) && a.Data.GetData(DataFormats.FileDrop) is string[] f) { core.TakeIn(f); Dispatcher.BeginInvoke(new Action(() => Refresh(now: true))); } a.Handled = true; };
        SourceInitialized += (_, _) => System.Windows.Interop.HwndSource.FromHwnd(Handle).AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled) =>
        {
            // The shadow belongs to this window, but not in the eyes of the user: pressing there is pressing outside.
            if (m is 0x201 or 0x204 or 0x207 && IsOpen && Native.GetCursorPos(out var at) && !Card.Contains(at)) { handled = true; Dismiss(); } return IntPtr.Zero;
        });
        Refresh(now: true);
    }

    /// <summary>Closing is only ever hiding: there is one panel for the whole life of the program. Quitting does not ask.</summary>
    protected override void OnClosing(CancelEventArgs e) { e.Cancel = true; Dismiss(); }

    // ---- what the wall shows

    /// <summary>The filter that was in the way of a search. It comes back as soon as it finds something.</summary>
    ToggleButton lifted;
    void Filtered() { lifted = null; wall.Clear(); Refresh(now: true); wall.ScrollTo(0); query.Focus(); }

    /// <summary>0 when it is not what is searched for, 1 when its name or its day says so, 2 when only what is written in it does.</summary>
    int Rank(Item i)
    {
        if (shots.IsChecked == true && i.Kind != ItemKind.Screenshot || docs.IsChecked == true && i.Kind == ItemKind.Screenshot) return 0; var rank = 1; if (Asked.Length == 0) return rank;
        string name = Text.Plain(i.Names), day = null; var when = i.When.ToLocalTime(); var month = when.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant();
        // Days work too: "yesterday", "monday", "december".
        bool Named(string w) => w.Length > 2 && w.All(char.IsLetter) && Has(day ??= Text.Day(i.When, DateTime.UtcNow).ToLowerInvariant(), w); bool dated = Asked.Any(Named), monthly = Asked.Any(w => w.Length > 2 && Has(month, w)), real = Asked.Any(w => w.Length >= Least);
        // Every word must appear somewhere, in any order: "pdf bill" finds "electricity-bill.pdf".
        foreach (var word in Asked)
        {
            // "15 dec 2025", as it is written under the picture: beside the name of a day or a month, a number is a date. The time in the name of a screenshot holds many numbers.
            var date = dated && word.Length is 1 or 2 or 4 && word.All(char.IsDigit); if (date && int.Parse(word) == (word.Length == 4 ? when.Year : when.Day)) continue; if (date && monthly && word.Length < 3 && i.Kind == ItemKind.Screenshot) return 0;
            if (Has(name, word) || Named(word)) continue;
            // A short word is in every file. It only counts beside a longer one: "terms of payment".
            if (real && !date && i.Folded is { Length: > 0 } t && Has(t, word)) rank = 2; else return 0;
        }
        return rank;
    }
    (string Of, string[] Words) cut = ("", new string[0]);
    /// <summary>The words that are searched for, as plain as what they are compared with.</summary>
    string[] Asked { get { if (cut.Of != query.Text) cut = (query.Text, Text.Plain(query.Text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)); return cut.Words; } }
    static bool Has(string text, string word) => text.IndexOf(word, StringComparison.Ordinal) >= 0;

    /// <summary>A word shorter than this is in every file.</summary>
    const int Least = 3; volatile bool seeking;
    /// <summary>Once a real word is typed, pictures and documents are read too. What they say comes in while one looks at the first results.</summary>
    void Seek()
    {
        seeking = Asked.Any(w => w.Length >= Least); if (seeking) core.LookInside(() => seeking, () => { if (!more.IsEnabled) more.Start(); });
    }

    /// <summary>The line of a file where the searched word is.</summary>
    string Line(Item i)
    {
        if (query.Text.Length == 0 || i.Folded is not { Length: > 0 } t || Rank(i) != 2) return null; var name = Text.Plain(i.Names); bool Inside(string w) => !Has(name, w) && Has(t, w);
        if ((Asked.FirstOrDefault(w => w.Length >= Least && Inside(w)) ?? Asked.FirstOrDefault(Inside)) is not { } word) return null;
        // "total" is in "Subtotal" too, but the line that says "Total" is the one that was meant.
        static int Best(string text, string w, Func<string, int, int> find) { var first = find(text, 0); for (var n = first; n >= 0; n = n + 1 < text.Length ? find(text, n + 1) : -1) if (n == 0 || !char.IsLetterOrDigit(text[n - 1])) return n; return first; }
        var row = t.Take(Best(t, word, (x, from) => x.IndexOf(word, from, StringComparison.Ordinal))).Count(c => c == '\n'); var line = i.Inside.Split('\n').ElementAtOrDefault(row) ?? "";
        const System.Globalization.CompareOptions Loose = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace; var at = Math.Max(0, Best(line, word, (x, from) => System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(x, word, from, Loose)));
        // There is room for little more than the word: what comes before it starts on a whole word.
        var late = at > 22; var start = late ? line.IndexOfAny(new[] { ' ', '\t' }, at - 22, 22) + 1 : 0; if (late && start == 0) start = at;
        return "“" + (late ? "…" : "") + System.Text.RegularExpressions.Regex.Replace(line.Substring(start, Math.Min(line.Length - start, 70)), @"\s+", " ").Trim() + "”";
    }

    /// <summary>The newest first, then what the user pinned, then the rest by date.</summary>
    List<Item> Wanted()
    {
        if (query.Text.Length == 0) return InOrder(core.Store.Items.Where(i => Rank(i) > 0).ToList()).ToList();
        // What is found inside comes after what is found by name: nothing on screen moves when it arrives.
        var all = core.Store.Items.Select(i => (Item: i, Rank: Rank(i))).ToList(); return InOrder(all.Where(x => x.Rank == 1).Select(x => x.Item).ToList()).Concat(all.Where(x => x.Rank == 2).Select(x => x.Item)).ToList();
    }
    static IEnumerable<Item> InOrder(IReadOnlyList<Item> l) => l.Take(1).Concat(l.Skip(1).Where(i => i.Pinned)).Concat(l.Skip(1).Where(i => !i.Pinned));

    /// <summary>While the pointer is on the wall, something that arrives waits: a picture must never slip away from under a click.</summary>
    void Refresh(bool now = false)
    {
        if (lifted != null) { lifted.IsChecked = true; lifted = null; } var want = Wanted();
        // What one types is looked for everywhere rather than nowhere: the filters are out of sight by then.
        if (want.Count == 0 && query.Text.Length > 0 && (shots.IsChecked == true || docs.IsChecked == true)) { lifted = shots.IsChecked == true ? shots : docs; shots.IsChecked = docs.IsChecked = false; want = Wanted(); }
        if (!now && view.IsMouseOver && want.Any(i => !wall.Items.Contains(i))) { stale = true; return; }
        stale = false; wall.Unpick(i => !core.Store.Items.Contains(i)); wall.Show(want, IsOpen); Refit(IsOpen); RefreshBar(); PlaceButtons();
    }

    /// <summary>Under the title of an empty wall: only what will really bring something.</summary>
    internal static string Hope(Settings s, bool shotsOnly = false, bool docsOnly = false)
    {
        bool shots = s.WatchScreenshots, files = s.WatchDownloads; if (shotsOnly) return shots ? "The next one will land here" : "They are turned off in Settings";
        return docsOnly && files ? "Downloads will land here" : !docsOnly && shots ? files ? "Take a screenshot or download a file" : "Take a screenshot" : !docsOnly && files ? "Download a file" : s.ExtraFolderList.Any() ? "New files in your folders will land here" : "Drop a file here to keep it";
    }

    void Refit(bool animate)
    {
        double high; bool shotsOnly = shots.IsChecked == true, docsOnly = docs.IsChecked == true, empty = wall.Items.Count == 0 && query.Text.Length == 0; Seen(Get<StackPanel>("Empty"), empty);
        if (empty) { Get<TextBlock>("EmptyTitle").Text = shotsOnly ? "No screenshots yet" : docsOnly ? "No files yet" : "Nothing here yet"; Get<TextBlock>("EmptyText").Text = Hope(core.Settings, shotsOnly, docsOnly); }
        if (empty) high = 216;
        else { var fit = Math.Max(2, Math.Min(MostRows, (int)((room - Wall.Foot - Wall.Pad) / Wall.Step))); high = Wall.Foot + (wall.Rows == 0 ? 0 : Math.Min(fit, wall.Rows) * Wall.Step + (wall.Rows > fit ? Wall.Peek : Wall.Pad - 2)); }
        high = Math.Min(high, room); var from = view.ActualHeight; view.BeginAnimation(HeightProperty, null); view.Height = high;
        if (animate && from > 0 && Math.Abs(from - high) > 1) view.BeginAnimation(HeightProperty, Look.Ease(high, 240, from: from));
        MeasureCard(high); Fades();
    }

    void MeasureCard(double high)
    {
        if (Handle == IntPtr.Zero || !Native.GetWindowRect(Handle, out var w)) return;
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX; int side = (int)(Side * k), tall = (int)(high * k);
        Card = view.VerticalAlignment == VerticalAlignment.Bottom ? new(w.Left + side, w.Bottom - (int)(view.Margin.Bottom * k) - tall, w.Right - side, w.Bottom - (int)(view.Margin.Bottom * k)) : new(w.Left + side, w.Top + (int)(view.Margin.Top * k), w.Right - side, w.Top + (int)(view.Margin.Top * k) + tall);
    }

    void Fades() { Get<UIElement>("FadeTop").Opacity = Math.Max(0, Math.Min(1, (wall.MaxOffset - wall.Offset) / 10)); Get<UIElement>("FadeEnd").Opacity = Math.Min(1, wall.Offset / 14); }

    // ---- the capsule

    void RefreshBar()
    {
        int n = wall.Picked.Count; bool many = n > 0, told = !many && notice != null, plain = !many && !told, searching = query.Text.Length > 0, tell = plain && !searching && wall.Under != null, none = wall.Items.Count == 0; var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        // The search box only turns invisible, it never goes away: it holds the keyboard, whatever the capsule is saying.
        var find = Get<Grid>("Find"); find.Opacity = plain ? 1 : 0; find.IsHitTestVisible = plain; Seen(Get<Grid>("Many"), many); Seen(Get<Grid>("Notice"), told);
        if (many) { Get<TextBlock>("ManyCount").Text = n + " selected"; Get<TextBlock>("ManyHint").Text = searching ? "Searching “" + query.Text + "”, " + (none ? "nothing found" : wall.Items.Count + " found") : "Drag one, all follow"; Get<Button>("PathMany").Content = n > 1 ? "Copy " + n + " paths" : "Copy path"; }
        if (told) { Get<TextBlock>("NoticeText").Text = notice; Seen(Get<Button>("NoticeDo"), canUndo); Get<Button>("NoticeDo").Content = "Undo"; }

        void Fade(string name, bool on, int after = 0) { var e = Get<UIElement>(name); e.IsHitTestVisible = on; e.BeginAnimation(OpacityProperty, Look.Ease(on ? 1 : 0, 100, after: after)); }
        Fade("Told", tell, tell ? 40 : 0); Get<UIElement>("Told").IsHitTestVisible = false; Get<TextBlock>("Hint").Text = core.Paused ? "Paused" : HasFocus && core.FromEditor ? "Shift+Enter pastes the path" : "Type to search"; Get<TextBlock>("Hint").BeginAnimation(OpacityProperty, Look.Ease(tell || searching ? 0 : 1, 100)); query.Opacity = tell ? 0 : 1;
        if (tell)
        {
            var i = wall.Under; Get<TextBlock>("ToldName").Text = Names.Fit(i.Kind == ItemKind.Screenshot ? i.Title : i.FileName, s => Look.Text(s, 13, Brushes.Black, dpi, true).Width, 326);
            Get<TextBlock>("ToldInfo").Text = !i.Available ? "Not available right now" : stamped && ready != null ? Names.Fit(ready, s => Look.Text(s, 11, Brushes.Black, dpi).Width, 326) : (wall.ByKeyboard ? "Enter to paste, Shift+Enter for its path" : "Click to copy") + (i.PixelWide > 0 ? ", " + i.PixelWide + " × " + i.PixelHigh : i.Size > 0 ? ", " + Text.Size(i.Size) : "");
        }
        // While something is pointed at, its name takes the whole line.
        Fade("Filters", !tell, tell ? 40 : 0); Fade("Resume", !tell); Seen(Get<UIElement>("Filters"), !searching); Seen(Get<UIElement>("Resume"), core.Paused && !searching); Seen(Get<Button>("Tune"), !searching); Seen(Get<Button>("Reset"), searching); Seen(Get<TextBlock>("EnterHint"), searching && !none); Seen(Get<Button>("Folder"), searching && none && !core.Looking);
        var found = Get<TextBlock>("Found"); Seen(found, searching); if (!searching) return;
        // Found by what is written in it: the line itself says more than a number.
        var typed = Look.Text(query.Text, 15, Brushes.Black, dpi, true).WidthIncludingTrailingWhitespace; var line = wall.Under == null ? null : Line(wall.Under); if (line != null) Seen(Get<TextBlock>("EnterHint"), false);
        found.Text = line ?? (none ? core.Looking ? "Looking inside files…" : "Nothing found" : wall.Items.Count + " found" + (shots.IsChecked == true ? " in Screenshots" : docs.IsChecked == true ? " in Files" : "")); found.Margin = new Thickness(typed + 12, 1, 0, 0); found.MaxWidth = Math.Max(60, 322 - typed); found.TextTrimming = TextTrimming.CharacterEllipsis;
    }

    void Tell(string text, bool undo = false) { Speak(text); notice = text; canUndo = undo; undoUntil.Stop(); undoUntil.Interval = TimeSpan.FromSeconds(undo ? 6 : 2.6); undoUntil.Start(); RefreshBar(); }
    void Untell() { undoUntil.Stop(); notice = null; canUndo = false; RefreshBar(); }

    // ---- the pointer: one "Copy path" for the whole wall, on the newest until something else is pointed at

    /// <summary>Tests put a pointer of their own here.</summary>
    internal static Func<Native.POINT?> Pointer = () => Native.GetCursorPos(out var p) ? p : null;
    Native.POINT rested; bool resting;
    /// <summary>The panel just opened, or the keyboard took over: the pointer counts for nothing until a hand really moves it.</summary>
    void Still() { rested = Pointer() ?? default; resting = true; }

    void Hover(object source)
    {
        if (menuOpen || dragging || done || wall.Rolling || Pointer() is not { } now) return;
        // WPF also reports a "move" when things slide under a still pointer, and a knee against the desk makes the mouse tremble.
        if (resting && Math.Abs(now.X - rested.X) < 4 && Math.Abs(now.Y - rested.Y) < 4) return;
        resting = false;
        for (var d = source as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d)) if (d == path || d == pick) { if (wall.Under == null) wall.Point(wall.Items.FirstOrDefault(), false); return; }
        wall.Point(Wall.ItemAt(source), false);
    }

    /// <summary>While the wall slides under the pointer, nothing changes hands. What it stops on is then pointed at.</summary>
    void Settled(UIElement host)
    {
        if (!IsOpen) return; var was = wall.Under; if (host.IsMouseOver) Hover(host.InputHitTest(Mouse.GetPosition(host)));
        if (wall.Under == was && was is { IsFolder: false } && !wall.ByKeyboard) rest.Start();
    }

    /// <summary>Points at an item for the keyboard.</summary>
    void Aim(Item i) { Still(); wall.Point(i, true); }

    void OnUnder()
    {
        RefreshBar(); PlaceButtons(); rest.Stop(); if (wall.ByKeyboard) { if (wall.Under is { } i) Speak(i.Title + ", " + i.Detail); return; }
        loupe.Hide(); if (wall.Under is { IsFolder: false }) rest.Start();
    }

    /// <summary>For screen readers: the keyboard stays in the search box, so they are told what changed.</summary>
    string silent;
    void Nothing() { if (query.Text.Length > 0 && wall.Items.Count == 0 && !core.Looking && silent != query.Text) { silent = query.Text; Speak("Nothing found"); } }
    void Speak(string text) => (UIElementAutomationPeer.FromElement(query) ?? UIElementAutomationPeer.CreatePeerForElement(query))?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, text, "Pouch");

    Item pillOn;
    void PlaceButtons()
    {
        var on = wall.Under ?? wall.Items.FirstOrDefault(); var show = on != null && wall.Picked.Count == 0 && wall.SpotOf(on) is { Height: > 0 } r0; Seen(path, show); Seen(pick, wall.Under != null);
        if (on == null) return;
        var r = wall.SpotOf(on); bool cover = !on.HasPicture && !on.Waiting, big = r.Height > 120, wide = cover && big && r.Width > 200 && on.Page == null;
        // On a picture the two buttons nest in the corners, to hide as little as they can. On a cover they line up with the name, and on a large one they leave the left to its icon.
        double inset = !cover ? 7 : wide ? 16 : 11, high = big ? 32 : 28, y = r.Bottom - inset + 2 - high; path.Tag = stamped ? "done" : null; path.Height = high; path.Padding = new Thickness(big ? 14 : 12, 0, big ? 14 : 12, 0);
        path.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); var left = wide ? r.Right - inset + 2 - path.DesiredSize.Width : r.Left + inset - 2;
        Canvas.SetLeft(path, left); Canvas.SetTop(path, y);
        var page = Covers.Corner(on, r); var at = page - new Vector(19, 19) ?? new Point(wide ? left - 20 : r.Right - inset + (cover ? 10 : 6) - 18, y + high / 2);
        Canvas.SetLeft(pick, at.X - 18); Canvas.SetTop(pick, at.Y - 18); pick.Tag = wall.Picked.Contains(on) ? "picked" : cover && page == null ? "cover" : null;
        if (pillOn != on || !show) { if (wall.TileOf(pillOn) is { } old) old.Covered = false; } if (show && wall.TileOf(on) is { } now) now.Covered = !wide;
        if (pillOn == on || !show) { pillOn = show ? on : null; return; }
        pillOn = on; path.BeginAnimation(OpacityProperty, Look.Ease(1, 160, from: 0)); var s = (ScaleTransform)path.RenderTransform; foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) s.BeginAnimation(p, Look.Ease(1, 200, from: 0.86));
    }

    // ---- opening and closing

    readonly Stage stage; bool waiting, unseen, leaving, slipped; int slippedAt; double aroundX, aroundY;

    /// <summary>The pointer came to the pocket: everything is put in its place now, unseen, so that a click has nothing left to do but show it.</summary>
    public void Ready(Home home) { if (waiting && !At.Beside(home)) Unready(); if (IsOpen || IsVisible || !Stage.Works || !Look.Animate) return; Stand(home); Afresh(); Fill(); Whole(); Cloak(true); SetGhost(true); waiting = true; Show(); stage.Prepare(); }
    /// <summary>It left without a click.</summary>
    public void Unready() { if (!waiting) return; waiting = false; Hide(); }

    /// <summary>Where it stands, or stood the last time.</summary>
    public Home At { get; private set; }
    (Home Home, bool Focus)? next;

    public void Open(Home home, bool focus)
    {
        // Called to another screen, it first leaves the one it is on. Half faded, it would be seen jumping from one to the other.
        if ((IsOpen || leaving) && !At.Beside(home)) { Dismiss(); if (leaving) { next = (home, focus); return; } }
        next = null; if (waiting && !At.Beside(home)) Unready();
        if (IsOpen) { if (focus && !HasFocus) TakeFocus(); return; }
        // Called back on its way out, it turns round where it is. If it was waiting, it starts at once. What it has to show follows.
        bool back = leaving, there = back || waiting; waiting = leaving = false; Stand(home); var begun = there && Grow(); if (begun) Whole(); Afresh(); Fill(); IsOpen = true;
        Still(); SetGhost(false); dragging = false; graceUntil = DateTime.MinValue; outsideSince = DateTime.UtcNow;
        if (!there && Stage.Works && Look.Animate) { Whole(); Cloak(true); unseen = true; Show(); Painted(() => { unseen = false; if (IsOpen && !stage.On && !Grow()) Rise(false); }); }
        else if (!begun) Rise(back);
        if (focus) TakeFocus(); leave.Start(); clock.Start(); core.CheckMissing(); core.Freshen(); OpenChanged?.Invoke();
    }

    /// <summary>Its place on the screen, and the point it grows out of: the pocket.</summary>
    void Stand(Home home)
    {
        At = home; var k = home.Scale; var area = home.Screen.Work; var edge = home.AtBottom ? (home.HasChip ? Math.Min(home.Chip.Top, area.Bottom) : area.Bottom) : Math.Max(home.Chip.Bottom, area.Top);
        room = Math.Max(230, (home.AtBottom ? edge - area.Top : area.Bottom - edge) / k - 2 * Air);
        // Its lower edge stops at the taskbar: a shadow lying over it would swallow the clicks.
        view.VerticalAlignment = home.AtBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top; view.Margin = home.AtBottom ? new Thickness(Side, Top0, Side, Air) : new Thickness(Side, Air, Side, Side);
        double w = Wide + 2 * Side, h = Math.Min(room, Wall.Foot + MostRows * Wall.Step + Wall.Peek) + view.Margin.Top + view.Margin.Bottom, middle = home.HasChip ? home.Pocket : area.Right;
        // Right after a screenshot, Windows still says so in the corner, over the newest item: then the panel stands beside it.
        var end = area.Right - Air * k; if (home.AtBottom && Native.Toast() is { } toast && toast.Meets(area) && toast.Left - Wide * k > area.Left) end = Math.Min(end, toast.Left);
        var left = Math.Max(area.Left + Air * k, Math.Min(middle - Wide / 2 * k, end - Wide * k)); Place(Px(left - Side * k, home.AtBottom ? edge - h * k : edge, w, h, k));
        aroundX = Math.Max(0, Math.Min(Wide, (middle - left) / k)); aroundY = home.AtBottom ? h : 0; scale = k;
    }
    double scale = 1;

    /// <summary>As if it had never been used.</summary>
    void Afresh() { lifted = null; silent = null; if (query.Text.Length > 0) query.Text = ""; shots.IsChecked = docs.IsChecked = false; wall.Clear(); wall.Point(null, false); wall.Offset = 0; notice = null; canUndo = false; undoUntil.Stop(); done = false; Stamp(false); }
    void Fill() { foreach (var i in core.Store.Items) i.Tick(); wall.Show(Wanted(), false); stale = false; Refit(false); view.UpdateLayout(); RefreshBar(); PlaceButtons(); Fades(); }

    /// <summary>Windows itself opens it, at the pace of the screen, from where it stands.</summary>
    bool Grow() { if (!Look.Animate) return false; var from = stage.On ? stage.Now : new Pose(0.92, 0); return stage.Go((Side + aroundX) * scale, aroundY * scale, new(from.Size, 1, 240), new(from.Seen, 1, 130), ghost: false, then: stage.Back); }
    /// <summary>The same by WPF, where Windows does not want to.</summary>
    void Rise(bool back)
    {
        if (!back) view.Opacity = 0; if (stage.On) stage.Back(); else Cloak(false); Show(); zoom.CenterX = aroundX; zoom.CenterY = aroundY == 0 ? -Air : view.Height + Air;
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) zoom.BeginAnimation(p, Look.Ease(1, 260, from: back ? null : 0.92)); view.BeginAnimation(OpacityProperty, Look.Ease(1, 140, from: back ? null : 0));
    }
    /// <summary>Nothing of what WPF did to it is left.</summary>
    void Whole() { view.BeginAnimation(OpacityProperty, null); view.Opacity = 1; foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) { zoom.BeginAnimation(p, null); zoom.SetValue(p, 1.0); } }

    /// <summary>Builds everything once, far off the screen, so that the first opening is as quick as the next ones.</summary>
    public void WarmUp()
    {
        if (IsOpen || IsVisible) return;
        view.Opacity = 0; Place(new(-9000, -9000, -9000 + (int)(Wide + 2 * Side), -8000)); SetGhost(true); Refresh(now: true); Show();
        Dispatcher.BeginInvoke(new Action(() => { if (!IsOpen && !waiting) Hide(); }), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>True when it closed because the focus went elsewhere, around this instant: pressing the pocket does that. Told only once: one press, one answer.</summary>
    public bool Slipped(int at) { var yes = slipped && Math.Abs(unchecked(slippedAt - at)) < 250; slipped = false; return yes; }

    void TakeFocus()
    {
        Native.SetForegroundWindow(Handle); Activate();
        query.Focus(); Keyboard.Focus(query);
    }

    /// <summary>"whileTrue" keeps the window in front, already invisible, for as long as it says so.</summary>
    public void Dismiss(Func<bool> whileTrue = null)
    {
        next = null; if (!IsOpen) return;
        IsOpen = false; seeking = false; ClosedAt = DateTime.UtcNow; leave.Stop(); undoUntil.Stop(); clock.Stop(); rest.Stop(); loupe.Hide(); if (asked is { IsOpen: true }) asked.IsOpen = false; Seen(Get<Plate>("Drop"), false); OpenChanged?.Invoke();
        // Clicks pass through at once, even while it fades. A drag that is on its way holds the mouse too, and must go on. So does the keyboard, unless something is still to be typed for the user.
        if (!DragOut.Active) Native.ReleaseCapture(); SetGhost(true); leaving = true; if (whileTrue == null && HasFocus) core.GiveBack();
        // Nobody has seen it yet: there is nothing to take away.
        if (unseen) { unseen = false; Gone(); return; }
        var from = stage.On ? stage.Now : Pose.Rest; if (Look.Animate && stage.Go((Side + aroundX) * scale, aroundY * scale, new(from.Size, 0.965, 150, Way.Slow), new(from.Seen, 0, 130, Way.Slow), then: Gone)) return;
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) zoom.BeginAnimation(p, Look.Ease(0.96, 130, true));
        var fade = Look.Ease(0, 120, true); fade.Completed += (_, _) => Gone(); view.BeginAnimation(OpacityProperty, fade);
        void Gone()
        {
            if (IsOpen || !leaving) return;
            if (whileTrue != null && whileTrue()) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) }; t.Tick += (_, _) => { t.Stop(); Gone(); }; t.Start(); return; }
            leaving = false; if (HasFocus) core.GiveBack(); Hide(); stage.Off(); Rest(); Away?.Invoke(); if (next is { } n) Open(n.Home, n.Focus);
        }
    }
    /// <summary>It is closed, and nothing of it is on the screen any more.</summary>
    public event Action Away;

    /// <summary>Hidden, the wall goes back to the newest, ready for the next time. The pictures further away give their memory back.</summary>
    void Rest()
    {
        wall.Offset = 0; var near = new HashSet<Item>(InOrder(core.Store.Items).Take(24)); foreach (var i in core.Store.Items) if (!near.Contains(i) && wall.TileOf(i) == null) i.DropThumb();
        core.Settle();
    }

    /// <summary>Without the keyboard, it goes away as soon as the pointer leaves.</summary>
    void CheckPointer()
    {
        if (dragging || menuOpen || done || HasFocus || Demo) { outsideSince = DateTime.MaxValue; return; }
        Native.GetCursorPos(out var p); const int Around = 14; var c = Card;
        if (new Native.RECT(c.Left - Around, c.Top - Around, c.Right + Around, c.Bottom + Around * 2).Contains(p) || core.Now(At).Chip.Contains(p)) { outsideSince = DateTime.MaxValue; return; }
        if (outsideSince == DateTime.MaxValue) outsideSince = DateTime.UtcNow;
        if (DateTime.UtcNow > graceUntil && DateTime.UtcNow - outsideSince > TimeSpan.FromMilliseconds(450)) Dismiss();
    }

    // ---- gestures

    /// <summary>What a gesture is about: the picked items in their order, or the one pointed at, or the newest.</summary>
    List<Item> Targets() => wall.Picked.Count > 0 ? wall.Picked.ToList() : (wall.Under ?? wall.Items.FirstOrDefault()) is { } i ? new List<Item> { i } : new List<Item>();

    void Click(MouseButtonEventArgs a)
    {
        var i = pressed; if (i == null || !wall.Items.Contains(i)) return;
        var keys = Keyboard.Modifiers;
        // A plain click copies, and the panel is about to leave: the keyboard stays where it is.
        if (keys == ModifierKeys.None && wall.Picked.Count == 0) { Copy(new List<Item> { i }); return; }
        if ((keys & ModifierKeys.Control) != 0) wall.Toggle(i);
        else if ((keys & ModifierKeys.Shift) != 0) wall.PickTo(i);
        // Once some are picked, a plain click keeps picking. One click too many must never lose the selection.
        else wall.Toggle(i);
        if (!HasFocus) TakeFocus();
    }

    void StartDrag()
    {
        var i = pressed; if (i == null) return;
        var items = wall.Picked.Contains(i) ? wall.Picked.ToList() : new List<Item> { i }; dragging = true; done = false; Stamp(false); loupe.Hide(); rest.Stop(); bool away = false, ok = false; var from = Card;
        try
        {
            ok = core.Drag(Handle, items, VisualTreeHelper.GetDpi(this).DpiScaleX, p =>
            {
                // Out of the way as soon as the pointer leaves, so the file can be dropped on what is behind.
                if (away || from.Contains(p)) return;
                away = true; SetGhost(true); view.BeginAnimation(OpacityProperty, Look.Ease(0, 90));
            });
        }
        finally
        {
            dragging = false; graceUntil = DateTime.UtcNow.AddSeconds(3); outsideSince = DateTime.MaxValue;
            // Dropped somewhere: the job is done. Let go of in the void: everything comes back.
            if (ok && away) { view.Opacity = 0; Dismiss(); } else if (away && IsOpen) { SetGhost(false); view.BeginAnimation(OpacityProperty, Look.Ease(1, 140)); }
        }
    }

    bool stamped; string ready;
    /// <summary>The button answers where the hand is: it turns to ink and says what it did. "now" is what the line below the name says meanwhile.</summary>
    void Stamp(bool on, string said = null, string now = null)
    {
        if (stamped == on) return; stamped = on; ready = now; path.MinWidth = on ? path.ActualWidth : 0; path.Content = "Copy path"; pick.BeginAnimation(OpacityProperty, Look.Ease(on ? 0 : 1, 90));
        if (on)
        {
            var word = new TextBlock { Text = said, FontSize = path.FontSize, VerticalAlignment = VerticalAlignment.Center }; word.SetResourceReference(TextBlock.ForegroundProperty, "Slip"); path.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Icon { Kind = "tick", Size = 16, Margin = new Thickness(-4, 0, 4, 0) }, word } };
            foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) ((ScaleTransform)path.RenderTransform).BeginAnimation(p, new DoubleAnimation(0.84, 1, TimeSpan.FromMilliseconds(Look.Animate ? 320 : 0)) { EasingFunction = new BackEase { Amplitude = 0.9, EasingMode = EasingMode.EaseOut } });
        }
        PlaceButtons(); RefreshBar();
    }

    /// <summary>Confirms on the picture itself, then gets out of the way: the next key can be Ctrl+V.</summary>
    void Confirm(IReadOnlyList<Item> items, string said, bool ok, PathStyle style = PathStyle.Windows)
    {
        if (!ok) { Tell(said); return; }
        // The keyboard goes back at once, while the panel is still saying what it did: the next key can be Ctrl+V.
        done = true; if (HasFocus) core.GiveBack(); Speak(said); if (items.Count == 1 && items[0] == pillOn) Stamp(true, said.StartsWith("Text") ? "Text copied" : said, said.StartsWith("Path") ? PathText.Join(new[] { items[0].Path }, style) : said.Length > 11 && said.StartsWith("Text") ? said : "Ready to paste"); else foreach (var i in items) wall.TileOf(i)?.Say(said); if (items.Count > 1) { wall.Clear(); Tell(said.StartsWith("Text") ? said : items.Count + (said.StartsWith("Path") ? " paths copied" : " copied")); }
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(780) }; t.Tick += (_, _) => { t.Stop(); if (done) Dismiss(); else Stamp(false); foreach (var i in items) wall.TileOf(i)?.Say(null); }; t.Start();
    }

    void Copy(List<Item> items) { if (items.Count > 0) core.Copy(items, (said, ok) => Confirm(items, said, ok)); }
    void CopyPath(IReadOnlyList<Item> items, PathStyle style) { if (items.Count > 0) core.CopyPath(items, style, (said, ok) => Confirm(items, said, ok, style)); }
    void CopyText(IReadOnlyList<Item> items)
    {
        items = items.Where(Core.HasWords).ToList(); if (items.Count == 0) { Tell("No text in there"); return; }
        // Most pictures take less time than it takes to notice. A long PDF does not, and the panel may have been closed and opened again by then.
        var closed = ClosedAt;
        var slow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) }; slow.Tick += (_, _) => { slow.Stop(); foreach (var i in items) wall.TileOf(i)?.Say("Reading…"); }; slow.Start();
        core.CopyText(items, (said, ok) => { slow.Stop(); foreach (var i in items) wall.TileOf(i)?.Say(null); if (IsOpen && ClosedAt == closed) Confirm(items, said, ok); else core.Tell(said, 2.2); });
    }
    void Remove(IReadOnlyList<Item> items)
    {
        var at = wall.Items.ToList().IndexOf(items[0]); var byKeys = wall.ByKeyboard; removed = items.Count; core.Store.Remove(items); core.AfterRemove(); wall.Clear(); Refresh(now: true);
        // The next one slides into its place, so that Del can be pressed again.
        if (byKeys && wall.Items.Count > 0) Aim(wall.Items[Math.Max(0, Math.Min(at, wall.Items.Count - 1))]);
        Tell(removed > 1 ? removed + " removed from the list" : "Removed from the list", undo: true);
    }
    void Undo() { Untell(); var back = core.Store.Undo(); core.AfterRemove(); Refresh(now: true); if (back.Count > 0) Aim(back[0]); }
    void Pin(IReadOnlyList<Item> items, bool on) { foreach (var i in items) core.Store.SetPinned(i, on); Refresh(now: true); }

    void Menu(Item i, bool byKeyboard)
    {
        if (!wall.Picked.Contains(i)) wall.Clear(); if (byKeyboard) Aim(i); else wall.Point(i, false); var items = wall.Picked.Count > 0 ? wall.Picked.ToList() : new List<Item> { i }; rest.Stop(); loupe.Hide();
        var m = Menus.Of(core, items, true, () => Copy(items), style => CopyPath(items, style), () => CopyText(items), () => { core.OpenFile(i); Dismiss(); }, () => { core.Reveal(i); Dismiss(); }, on => Pin(items, on), () => Remove(items), () => { var said = core.Recycle(items); Refresh(now: true); Tell(said); }, () => Mark(items));
        asked = m; m.Opened += (_, _) => menuOpen = true; m.Closed += (_, _) => { menuOpen = false; if (IsOpen && HasFocus) query.Focus(); };
        m.PlacementTarget = byKeyboard ? wall.TileOf(i) : this; if (byKeyboard) m.Placement = PlacementMode.Center; m.IsOpen = true;
    }

    void Mark(IReadOnlyList<Item> items) { if (!Core.CanMark(items)) { Tell("Point at one picture to mark it"); return; } var at = Card.Centre; Dismiss(); core.Spot(items[0], at); }

    void ShowLoupe(Item i, bool always) { if (!IsOpen || dragging || menuOpen) return; var r = wall.RectOf(i, atRest: true); if (!r.IsEmpty) loupe.Aim(i, Card, Card.Top + (int)((r.Top + r.Height / 2) * VisualTreeHelper.GetDpi(this).DpiScaleY), always); }

    void OnKey(object s, KeyEventArgs e)
    {
        // The panel is saying goodbye: whatever is typed now is meant for the program behind.
        if (!IsOpen || done) { e.Handled = true; return; }
        // AltGr reads as Ctrl+Alt: those are letters on many keyboards.
        bool ctrl = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.Control, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, blank = query.Text.Length == 0; var targets = Targets(); var key = e.Key == Key.System ? e.SystemKey : e.Key; e.Handled = true;
        switch (key)
        {
            case Key.Escape: if (wall.Picked.Count > 0) wall.Clear(); else if (!blank) query.Text = ""; else Dismiss(); return;
            case Key.Left: case Key.Right: case Key.Up: case Key.Down: Step(key, shift); return;
            case Key.Home when blank: case Key.End when blank: Step(key, shift); return;
            case Key.PageUp: loupe.Hide(); wall.ScrollBy(3 * Wall.Step); return;
            case Key.PageDown: loupe.Hide(); wall.ScrollBy(-3 * Wall.Step); return;
            case Key.Tab: { bool a = shots.IsChecked == true, b = docs.IsChecked == true; shots.IsChecked = shift ? b : !a && !b; docs.IsChecked = shift ? !a && !b : a; Filtered(); return; }
            // Held down, Enter repeats: once is enough.
            case Key.Enter: if (!e.IsRepeat && targets.Count > 0) core.Paste(targets, asPath: ctrl || shift); return;
            case Key.C when ctrl && (shift || query.SelectionLength == 0): if (shift) CopyPath(targets, core.Settings.PathStyle); else Copy(targets); return;
            case Key.T when ctrl: if (!e.IsRepeat) CopyText(targets); return;
            case Key.M when ctrl: if (!e.IsRepeat) Mark(targets); return;
            case Key.A when ctrl && blank: wall.PickAll(); return;
            case Key.O when ctrl: if (targets.Count == 1) { core.OpenFile(targets[0]); Dismiss(); } return;
            case Key.P when ctrl: if (targets.Count > 0) Pin(targets, targets.Any(x => !x.Pinned)); return;
            // Only what was pointed at or picked on purpose, never the newest by accident.
            case Key.Delete when blank && (wall.Under != null || wall.Picked.Count > 0): Remove(targets); return;
            case Key.Z when ctrl && blank && core.Store.CanUndo: Undo(); return;
            case Key.OemComma when ctrl: Dismiss(); core.ShowSettings(); return;
            case Key.Space when ctrl && wall.Under != null: wall.Toggle(wall.Under); return;
            // While searching, a space belongs to what one types, until the arrows have moved to one of the results.
            case Key.Space when (blank || walked) && targets.Count == 1: if (loupe.IsVisible) loupe.Hide(); else ShowLoupe(targets[0], true); return;
            case Key.Apps: case Key.F10 when shift: if (targets.Count > 0) Menu(targets[0], true); return;
        }
        e.Handled = false;
    }

    bool walked;
    void Step(Key key, bool extend)
    {
        var to = wall.Next(key); if (to == null) return; walked = true;
        var looking = loupe.IsVisible; if (extend) wall.PickTo(to); Aim(to); PlaceButtons();
        if (looking) Dispatcher.BeginInvoke(new Action(() => ShowLoupe(to, true)), DispatcherPriority.Background);
    }
}
