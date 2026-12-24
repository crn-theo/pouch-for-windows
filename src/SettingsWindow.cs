using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Pouch;

/// <summary>Settings, on a card the size of the panel. Every choice applies at once, there is no OK button. What is rarely needed waits on a second page.</summary>
sealed class SettingsWindow : Popup
{
    const double Wide = 420, Side = 56;
    readonly Core core; readonly Settings s; readonly KeyRecorder recorder = new(); readonly Grid view = new() { Margin = new Thickness(Side, 44, Side, 12), VerticalAlignment = VerticalAlignment.Bottom, Width = Wide, UseLayoutRounding = true };
    readonly StackPanel sheet = new() { Margin = new Thickness(10, 0, 10, 2) }; readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; string open, note, listening; bool more, choosing;
    List<RowGroup> groups; FrameworkElement inner;

    public SettingsWindow(Core core) : base(true)
    {
        this.core = core; stage = new(this); s = core.Settings; Title = "Pouch settings"; TextOptions.SetTextRenderingMode(view, TextRenderingMode.Grayscale); TextOptions.SetTextFormattingMode(view, TextFormattingMode.Ideal); Content = view; scroll.Content = sheet;
        PreviewKeyDown += (_, a) => { if (a.Key == Key.Escape && !recorder.Listening) { if (more) Turn(false); else Close(); a.Handled = true; } }; Closed += (_, _) => recorder.Stop();
        // Like the panel, it leaves when the user goes back to something else: every choice is already in place.
        Deactivated += (_, _) => { recorder.Stop(); if (!choosing && !Demo && IsVisible) Dispatcher.BeginInvoke(new Action(() => { if (!IsActive && !choosing) Close(); })); };
        // While the card takes its height, the row that gets the keyboard must not scroll the page: there will be room for it.
        sheet.RequestBringIntoView += (_, a) => a.Handled |= view.Tag != null; Fill();
    }

    /// <summary>The folder dialog hangs on to this window: closing it underneath would bring the whole program down.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // It goes away before it closes. Asked for again meanwhile, it turns round.
        var from = stage.On ? stage.Now : Pose.Rest; e.Cancel = choosing || leaving; if (!e.Cancel && !gone && seen && Look.Animate && IsVisible && Grow(new(from.Size, 0.965, 150, Way.Slow), new(from.Seen, 0, 130, Way.Slow), () => { gone = true; leaving = false; Close(); }, true)) { leaving = e.Cancel = true; SetGhost(true); } base.OnClosing(e);
    }
    protected override void OnClosed(EventArgs e) { stage.Close(); base.OnClosed(e); }

    readonly Stage stage; bool seen, leaving, gone; double aroundX, aroundY;
    bool Grow(Way size, Way seen, Action then, bool ghost = false) => stage.Go(aroundX, aroundY, size, seen, ghost: ghost, then: then);

    /// <summary>Where it stands.</summary>
    public Home At { get; private set; }
    /// <summary>A folder is being chosen: it cannot close.</summary>
    public bool Choosing => choosing;

    /// <summary>Opens where the panel does.</summary>
    public void Open(Home home)
    {
        if (!IsVisible)
        {
            At = home;
            var k = home.Scale; var a = home.Screen.Work; double w = (Wide + 2 * Side) * k, middle = home.HasChip ? home.Pocket : a.Right, h = Math.Min(900 * k, a.Height);
            view.VerticalAlignment = home.AtBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top; var left = Math.Max(a.Left + 12 * k, Math.Min(middle - Wide / 2 * k, a.Right - (12 + Wide) * k)); Place(Px(left - Side * k, home.AtBottom ? a.Bottom - h : a.Top, w / k, h / k, k));
            aroundX = middle - left + Side * k; aroundY = home.AtBottom ? h : 0; if (Stage.Works && Look.Animate) { Cloak(true); Show(); Painted(() => { seen = true; if (IsVisible && !leaving && !Grow(new(0.94, 1, 240), new(0, 1, 130), stage.Back)) Cloak(false); }); } else { seen = true; view.BeginAnimation(OpacityProperty, Look.Ease(1, 160, from: 0)); Show(); }
        }
        else if (leaving) { leaving = false; SetGhost(false); var at = stage.Now; Grow(new(at.Size, 1, 240), new(at.Seen, 1, 130), stage.Back); }
        Native.SetForegroundWindow(Handle); Activate();
    }

    /// <summary>For a choice that shows or hides something. A plain switch only needs to be applied.</summary>
    void Changed() { core.Apply(); Fill(); }
    public void Turn(bool to)
    {
        var from = view.ActualHeight; more = to; open = null; inner = null; groups = null; Fill(to ? "Back" : "More"); scroll.ScrollToTop(); if (!IsVisible) return;
        // The page comes from the side it is on, while the card takes its height.
        var side = new TranslateTransform(); foreach (var e in new UIElement[] { sheet, title }) { e.RenderTransform = side; e.BeginAnimation(OpacityProperty, Look.Ease(1, 180, from: 0)); } side.BeginAnimation(TranslateTransform.XProperty, Look.Ease(0, 200, from: to ? 16 : -16));
        view.UpdateLayout(); var high = view.ActualHeight; if (Look.Animate && Math.Abs(from - high) > 1) Piece.Glide(view, from, high, () => (Keyboard.FocusedElement as FrameworkElement)?.BringIntoView());
    }
    public void Fold(string id)
    {
        open = open == id ? null : id; inner = null; Fill(); if (groups.Select(g => g.Unfolded).FirstOrDefault(u => u != null) is not { } u) return;
        // On a small screen the page follows what unfolds, as it unfolds.
        u.SizeChanged += (_, _) => u.BringIntoView(); Dispatcher.BeginInvoke(new Action(u.BringIntoView), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    /// <summary>What is unfolded stays the same object while the page is built again, so that a choice slides to its place.</summary>
    FrameworkElement Same(Func<FrameworkElement> make) { inner ??= make(); (inner.Parent as Panel)?.Children.Remove(inner); return inner; }
    string Choose(string start) { if (leaving) return null; choosing = true; try { return FolderPicker.Ask(this, start); } finally { choosing = false; Activate(); } }

    static Button Round(string icon, string name, Action go) { var b = new Button { Style = (Style)Application.Current.Resources["Disc"], Content = new Icon { Kind = icon } }; AutomationProperties.SetName(b, name); b.Click += (_, _) => go(); return b; }
    /// <summary>The same in a row, where its sign ends on the same line as the switches.</summary>
    static Button Sign(string icon, string name, Action go) { var b = Round(icon, name, go); b.Width = b.Height = 28; if (icon == "next") { ((Icon)b.Content).Size = 14; b.SetResourceReference(Control.ForegroundProperty, "Muted"); } return b; }

    TextBlock title;
    void Fill(string focus = null)
    {
        // Rebuilt at every change, so what is shown is always what is true. The keyboard then finds its place again by name.
        var had = Keyboard.FocusedElement is DependencyObject f0 && IsAncestorOf(f0) ? AutomationProperties.GetName(f0) : null;
        if (had != null && focus != null) had = focus; var was = groups; view.Tag = null; view.BeginAnimation(HeightProperty, null);
        (scroll.Parent as Panel)?.Children.Remove(scroll); view.Children.Clear(); sheet.Children.Clear(); view.Children.Add(new Shade { Radius = 30, Lift = "panel" }); var body = new Plate { Radius = 30, Holds = true }; body.SetResourceReference(Plate.FillProperty, "Ground"); body.SetResourceReference(Plate.RimProperty, "Rim"); view.Children.Add(body);
        var all = new DockPanel(); var top = new Grid { Height = 58, Background = Brushes.Transparent }; top.MouseLeftButtonDown += (_, a) => { if (!InButton(a.OriginalSource) && a.LeftButton == MouseButtonState.Pressed) DragMove(); }; DockPanel.SetDock(top, Dock.Top); all.Children.Add(top); all.Children.Add(scroll); body.Child = all;
        title = new TextBlock { Text = more ? "More" : "Settings", Style = (Style)Application.Current.Resources["Strong"], FontSize = 20, Margin = new Thickness(more ? 48 : 26, 4, 0, 0) }; top.Children.Add(title);
        if (more) { var back = Round("back", "Back", () => Turn(false)); back.HorizontalAlignment = HorizontalAlignment.Left; back.Margin = new Thickness(12, 4, 0, 0); top.Children.Add(back); }
        var x = Round("close", "Close", Close); x.HorizontalAlignment = HorizontalAlignment.Right; x.Margin = new Thickness(0, 4, 12, 0); top.Children.Add(x);
        if (more) SecondPage(); else FirstPage();
        var end = new TextBlock { Text = $"Pouch {About.Version}. It never connects to the internet.", Style = (Style)Application.Current.Resources["Small"], HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 12) }; sheet.Children.Add(end);
        groups = sheet.Children.OfType<RowGroup>().ToList(); if (was?.Count == groups.Count && IsVisible && Look.Animate) { view.UpdateLayout(); for (var i = 0; i < was.Count; i++) groups[i].From(was[i]); }
        if (!string.IsNullOrEmpty(had)) Dispatcher.BeginInvoke(new Action(() => ((Named(view, had.Split(',')[0]) ?? Named(view, "Watch another folder")) as UIElement)?.Focus()), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>A row on its way out is still there for a moment, and cannot take the keyboard any more.</summary>
    static DependencyObject Named(DependencyObject d, string name)
    {
        if (d is System.Windows.Controls.Primitives.ButtonBase { IsEnabled: true } && AutomationProperties.GetName(d) is { Length: > 0 } n && n.Split(',')[0] == name) return d;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) if (Named(VisualTreeHelper.GetChild(d, i), name) is { } found) return found; return null;
    }

    RowGroup Group() { var g = new RowGroup(); sheet.Children.Add(g); return g; }

    void FirstPage()
    {
        var how = Group();
        var keys = ShortcutKeys(); how.Free("Shortcut", keys, Record, note ?? (core.ShortcutTaken && listening == null ? "Another program already uses this one" : null)); keys.Margin = new Thickness(0, 0, 10, 0);
        // The icon near the clock only takes clicks.
        if (s.ShowChip) how.Value("Hover over Pouch", s.Hover switch { HoverOpen.Never => "Does nothing", HoverOpen.Always => "Shows all files", _ => "Shows the latest file" }, open == "hover", () => Fold("hover"), () => Same(() => RowGroup.Segments(new[] { ("Nothing", 0), ("Latest file", 1), ("All files", 2) }, (int)s.Hover, n => { s.Hover = (HoverOpen)n; Changed(); })));
        how.Switch("Open at login", core.StartsWithWindows, v => { core.StartsWithWindows = v; core.Apply(); });

        var keep = Group();
        keep.Switch("Keep my screenshots", s.WatchScreenshots, v => { s.WatchScreenshots = v; core.Apply(); });
        keep.Switch("Keep my downloads", s.WatchDownloads, v => { s.WatchDownloads = v; core.Apply(); });
        keep.Switch("Paste as a path in terminals", s.TerminalPaste, v => { s.TerminalPaste = v; core.Apply(); }, "And where an app asks you to choose a file");

        var show = Group();
        show.Switch("Preview new screenshots", s.FloatScreenshots, v => { s.FloatScreenshots = v; Changed(); });
        // Two things for one capture. The choice is made in Windows, and by the user alone.
        if (s.FloatScreenshots && Notice.Announces) { var quiet = new Button { Style = (Style)Application.Current.Resources["Soft"], Content = "Open", Height = 30 }; AutomationProperties.SetName(quiet, "Open the settings of Windows"); quiet.Click += (_, _) => Notice.Open(); show.Free("Windows shows them too", quiet, () => Notice.Open(), "In Windows, turn off Snipping Tool"); }
        show.Switch("Preview new downloads", s.FloatFiles, v => { s.FloatFiles = v; Changed(); });
        if (s.FloatScreenshots || s.FloatFiles)
        {
            show.Value("For how long", s.FloatSeconds + " seconds", open == "stay", () => Fold("stay"), () => Same(() => RowGroup.Segments(Near(new[] { 3, 6, 10, 20 }, s.FloatSeconds).Select(n => (n + " s", n)), s.FloatSeconds, n => { s.FloatSeconds = n; Changed(); })));
            show.Value("Where", s.FloatCorner switch { FloatCorner.TopRight => "Top right", FloatCorner.BottomLeft => "Bottom left", FloatCorner.BottomRight => "Bottom right", _ => "Above Pouch" }, open == "where", () => Fold("where"), () => Same(Screen));
        }

        var rest = Group(); var next = Sign("next", "More", () => Turn(true)); rest.Free("More", next, () => Turn(true)); next.Margin = new Thickness(0, 0, 3, 0);
    }

    void SecondPage()
    {
        var where = Group(); var folder = new Button { Style = (Style)Application.Current.Resources["Soft"], Content = "Change", Height = 30 }; AutomationProperties.SetName(folder, "Change where screenshots go"); void Pick() { if (Choose(core.ShotsFolder) is { } f) { s.ScreenshotFolder = f; Changed(); } } folder.Click += (_, _) => Pick();
        where.Free("Screenshots go to", folder, Pick, Tidy(core.ShotsFolder, 280, FolderPicker.IsSynced(core.ShotsFolder) ? ", synced online" : "")).ToolTip = core.ShotsFolder;
        foreach (var f in s.ExtraFolderList.Distinct()) { var up = f.TrimEnd('\\').LastIndexOf('\\'); var gone = Sign("close", "Stop watching " + f, () => { s.ExtraFolders = string.Join("|", s.ExtraFolderList.Where(e => e != f)); Changed(); }); where.Free(Names.Fit(Path.GetFileName(f.TrimEnd('\\')) is { Length: > 0 } n ? n : f, t => Look.Text(t, 13, Brushes.Black, 1, true).Width, 330), gone, null, up > 1 ? Tidy(f.Substring(0, up), 330) : null, f).ToolTip = f; gone.Margin = new Thickness(0, 0, 5, 0); }
        void Add() { if (Choose(null) is { } f && !s.ExtraFolderList.Contains(f, StringComparer.OrdinalIgnoreCase)) { s.ExtraFolders = string.Join("|", s.ExtraFolderList.Concat(new[] { f })); Changed(); } }
        var plus = Sign("plus", "Watch another folder", Add); where.Free("Watch another folder", plus, Add); plus.Margin = new Thickness(0, 0, 5, 0);
        where.Switch("Also keep what I copy", s.WatchCopies, v => { s.WatchCopies = v; core.Apply(); }, "Files and pictures copied in other programs");

        var paths = Group(); var styles = new List<(string, PathStyle)> { (@"C:\a.png", PathStyle.Windows), ("C:/a.png", PathStyle.Slash) }; if (core.HasWsl || s.PathStyle == PathStyle.Wsl) styles.Add(("/mnt/c/a.png", PathStyle.Wsl));
        paths.Value("Copy path as", styles.First(p => p.Item2 == s.PathStyle).Item1, open == "path", () => Fold("path"), () => Same(() => RowGroup.Segments(styles, s.PathStyle, v => { s.PathStyle = v; Changed(); })));

        var bar = Group(); bar.Switch("Show in the taskbar", s.ShowChip, v => { s.ShowChip = v; Changed(); }, s.ShowChip ? null : "An icon near the clock takes its place");
        // A new file that is shown on a card says its name there.
        if (s.ShowChip && !(s.FloatScreenshots && s.FloatFiles)) bar.Switch("Show the name of new files", s.ChipLabel, v => { s.ChipLabel = v; core.Apply(); });
        var again = Group(); void Ask() => core.ShowSetup(At); var start = Sign("next", "Set up again", Ask); again.Free("Set up again", start, Ask); start.Margin = new Thickness(0, 0, 3, 0);
    }

    /// <summary>The usual choices, plus the one in use when it was typed by hand in the settings file.</summary>
    static IEnumerable<int> Near(int[] usual, int now) => usual.Concat(new[] { now }).Distinct().OrderBy(n => n);
    /// <summary>"C:\Users\me\Pictures\Pouch" reads better as "Pictures › Pouch". When there is no room for all of it, the end is what tells.</summary>
    static string Tidy(string path, double room, string then = "")
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\"; double Wide(string t) => Look.Text(t, 11, Brushes.Black, 1).Width;
        var parts = (path.Length > home.Length && path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? path.Substring(home.Length) : path).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries); if (parts.Length == 0) return path + then;
        for (var n = 0; n < parts.Length; n++) if ((n == 0 ? "" : "… › ") + string.Join(" › ", parts.Skip(n)) + then is var t && Wide(t) <= room) return t;
        return Names.Fit(parts.Last(), Wide, room - Wide(then)) + then;
    }

    /// <summary>A small drawing of the screen with the four places.</summary>
    FrameworkElement Screen()
    {
        var g = new Grid { Height = 118 }; var back = new Border { CornerRadius = new CornerRadius(14) }; back.SetResourceReference(Border.BackgroundProperty, "Fill"); g.Children.Add(back); var bar = new Border { Height = 14, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(0, 0, 14, 14) }; bar.SetResourceReference(Border.BackgroundProperty, "Fill"); g.Children.Add(bar);
        // The chosen place is ink. The ring of the keyboard follows the shape.
        var shape = new FrameworkElementFactory(typeof(Border), "B"); shape.SetValue(Border.CornerRadiusProperty, new CornerRadius(7)); shape.SetResourceReference(Border.BackgroundProperty, Look.HighContrast ? "Track" : "FillOver"); var look = new ControlTemplate(typeof(RadioButton)) { VisualTree = shape };
        foreach (var (when, ink) in new[] { (IsMouseOverProperty, "Track"), (System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Look.HighContrast ? "FillOver" : "Ink") }) { var t = new Trigger { Property = when, Value = true }; t.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension(ink), "B")); look.Triggers.Add(t); }
        var line = new FrameworkElementFactory(typeof(Border)); line.SetValue(Border.CornerRadiusProperty, new CornerRadius(10)); line.SetValue(Border.BorderThicknessProperty, new Thickness(2)); line.SetValue(MarginProperty, new Thickness(-4)); line.SetResourceReference(Border.BorderBrushProperty, "Ink"); var ring = new Style(); ring.Setters.Add(new Setter(TemplateProperty, new ControlTemplate { VisualTree = line }));
        void Spot(FloatCorner c, string name, HorizontalAlignment h, VerticalAlignment v, Thickness m)
        {
            var b = new RadioButton { Width = 58, Height = 34, HorizontalAlignment = h, VerticalAlignment = v, Margin = m, ToolTip = name, IsChecked = s.FloatCorner == c, Template = look, FocusVisualStyle = ring }; AutomationProperties.SetName(b, name); b.Click += (_, _) => { s.FloatCorner = c; Changed(); }; g.Children.Add(b);
        }
        Spot(FloatCorner.TopRight, "Top right", HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 10, 10, 0)); Spot(FloatCorner.BottomLeft, "Bottom left", HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(10, 0, 0, 22)); Spot(FloatCorner.BottomRight, "Bottom right", HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 10, 22)); Spot(FloatCorner.NearChip, "Above Pouch", HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 82, 22));
        var chip = new Border { Width = 14, Height = 6, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 104, 4) }; chip.SetResourceReference(Border.BackgroundProperty, "Ink"); g.Children.Add(chip); return g;
    }

    // ---- the shortcut

    FrameworkElement ShortcutKeys()
    {
        var b = new Button { Style = (Style)Application.Current.Resources["Word"], Height = 34, Padding = new Thickness(4, 0, 4, 0) }; AutomationProperties.SetName(b, "Shortcut, " + (listening ?? (s.Hotkey.Length == 0 ? "none" : string.Join(" ", Shortcut.Parse(s.Hotkey)?.Labels() ?? new[] { "none" })))); b.Click += (_, _) => Record();
        b.Content = listening?.EndsWith("keys") == true ? listening : RowGroup.Keys(listening?.Split(' ') ?? Shortcut.Parse(s.Hotkey)?.Labels() ?? new[] { "None" }); return b;
    }

    void StopListening(string said) { recorder.Stop(); listening = null; note = said; Fill(); }

    void Record()
    {
        if (recorder.Listening) { StopListening(null); return; }
        listening = "Press the new keys"; note = "Esc to cancel, Backspace for none"; Fill();
        recorder.Start(held => { listening = held.Count == 0 ? "Press the new keys" : string.Join(" ", held) + " …"; Fill(); }, (mods, vk) =>
        {
            if (vk == 0) { StopListening(null); return; }
            if (mods == 0 && vk is 0x08 or 0x2E) { s.Hotkey = ""; core.Apply(); StopListening(null); return; }
            var k = Shortcut.From(mods, vk); if (k == null) { StopListening("Add Win, Ctrl or Alt to it"); return; } if (k.IsNeeded) { StopListening("Other programs need this one"); return; }
            // On many keyboards AltGr is Ctrl+Alt: such a shortcut would eat characters like @ or €.
            if ((mods & (Shortcut.Ctrl | Shortcut.Alt)) == (Shortcut.Ctrl | Shortcut.Alt) && (mods & Shortcut.Win) == 0) { StopListening("Ctrl+Alt is also AltGr, try another one"); return; }
            var old = s.Hotkey; s.Hotkey = k.ToString(); core.Apply(); if (!core.ShortcutTaken) { StopListening(null); return; }
            s.Hotkey = old; core.Apply(); StopListening(string.Join("+", k.Labels()) + " is already taken");
        });
    }
}

/// <summary>Listens to the whole keyboard for one shortcut, so that even Win combinations can be recorded. Only while the field is active.</summary>
sealed class KeyRecorder
{
    IntPtr hook; Native.HookProc proc; readonly HashSet<uint> down = new(); Action<List<string>> held; Action<uint, uint> done; System.Windows.Threading.DispatcherTimer limit;
    public bool Listening => hook != IntPtr.Zero;

    public void Start(Action<List<string>> held, Action<uint, uint> done)
    {
        Stop(); this.held = held; this.done = done; proc = OnKey; down.Clear(); hook = Native.SetWindowsHookExW(13, proc, IntPtr.Zero, 0);
        limit = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(12) }; limit.Tick += (_, _) => Finish(0, 0); limit.Start();
    }

    public void Stop() { limit?.Stop(); if (hook == IntPtr.Zero) return; Native.UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
    void Finish(uint mods, uint vk) { if (!Listening) return; Stop(); done(mods, vk); }

    static uint Mod(uint vk) => vk switch { 0x5B or 0x5C => Shortcut.Win, 0x11 or 0xA2 or 0xA3 => Shortcut.Ctrl, 0x12 or 0xA4 or 0xA5 => Shortcut.Alt, 0x10 or 0xA0 or 0xA1 => Shortcut.Shift, _ => 0 };

    IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code < 0) return Native.CallNextHookEx(hook, code, w, l);
        try
        {
            var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(l); var press = w.ToInt64() is 0x100 or 0x104; if (press) down.Add(k.Vk); else down.Remove(k.Vk);
            var mods = down.Aggregate(0u, (m, v) => m | Mod(v)); var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            if (press && Mod(k.Vk) == 0) { var vk = k.Vk == 0x1B && mods == 0 ? 0 : k.Vk; ui.BeginInvoke(new Action(() => Finish(mods, vk))); }
            else { var names = new List<string>(); if ((mods & 8) != 0) names.Add("Win"); if ((mods & 2) != 0) names.Add("Ctrl"); if ((mods & 1) != 0) names.Add("Alt"); if ((mods & 4) != 0) names.Add("Shift"); ui.BeginInvoke(new Action(() => { if (Listening) held(names); })); }
        }
        catch (Exception e) { Log.Write("recording a shortcut", e); }
        return new IntPtr(1);
    }
}

/// <summary>The modern Windows folder dialog.</summary>
static class FolderPicker
{
    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr owner); void a1(); void a2(); void a3(); void a4(); void a5(); void SetOptions(uint o); void GetOptions(out uint o); void a6(); void SetFolder(IShellItem i); void a7(); void a8(); void a9(); void a10(); void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string t); void a11(); void a12(); void GetResult(out IShellItem i);
    }
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem { void a1(); void a2(); void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name); }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string p, IntPtr c, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    public static string Ask(Window owner, string start)
    {
        var d = (IFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")));
        d.GetOptions(out var o); d.SetOptions(o | 0x20 | 0x40); d.SetTitle("Choose a folder");
        if (start != null && Directory.Exists(start) && SHCreateItemFromParsingName(start, IntPtr.Zero, typeof(IShellItem).GUID, out var item) == 0) d.SetFolder(item);
        if (d.Show(new WindowInteropHelper(owner).Handle) != 0) return null;
        d.GetResult(out var r); r.GetDisplayName(0x80058000, out var path); return path;
    }

    /// <summary>True inside OneDrive, Dropbox and the like.</summary>
    public static bool IsSynced(string path)
    {
        var roots = new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }.Select(Environment.GetEnvironmentVariable).Where(x => !string.IsNullOrEmpty(x));
        return roots.Any(r => (path + "\\").StartsWith(r.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) || path.Split('\\').Any(p => p.Equals("Dropbox", StringComparison.OrdinalIgnoreCase) || p.StartsWith("Google Drive", StringComparison.OrdinalIgnoreCase) || p.Equals("iCloudDrive", StringComparison.OrdinalIgnoreCase));
    }
}
