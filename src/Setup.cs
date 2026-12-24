using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Pouch;

/// <summary>What the setup page asks. It starts from the present choices, and nobody hears of it before Start.</summary>
sealed class SetupChoices
{
    public bool Shots, Files, Show, Login; public List<string> Folders; public FloatCorner Corner; public string Hotkey; readonly bool first; readonly SetupChoices was;

    public SetupChoices(Settings s, bool login) { Shots = s.WatchScreenshots; Files = s.WatchDownloads; Folders = s.ExtraFolderList.Distinct(StringComparer.OrdinalIgnoreCase).ToList(); Corner = s.FloatCorner; Show = s.FloatScreenshots || s.FloatFiles; Hotkey = s.Hotkey; Login = login; first = s.FirstRun; was = (SetupChoices)MemberwiseClone(); was.Folders = Folders.ToList(); }

    /// <summary>Only what was changed here. The page may stay open for hours, and what was chosen in Settings meanwhile is newer than what it shows.</summary>
    public void Give(Settings s)
    {
        if (Shots != was.Shots) s.WatchScreenshots = Shots; if (Files != was.Files) s.WatchDownloads = Files; if (Corner != was.Corner) s.FloatCorner = Corner; if (Hotkey != was.Hotkey) s.Hotkey = Hotkey; if (Show != was.Show) s.FloatScreenshots = s.FloatFiles = Show;
        var same = StringComparer.OrdinalIgnoreCase; s.ExtraFolders = string.Join("|", s.ExtraFolderList.Except(was.Folders.Except(Folders, same), same).Union(Folders.Except(was.Folders, same), same));
    }
    /// <summary>Null when it was not touched. The first time, what the page shows is not true yet.</summary>
    public bool? NewLogin => first || Login != was.Login ? Login : null;
}

/// <summary>Three small questions on a wide quiet ground, one at a time, each with a good answer already there: Enter three times is enough.</summary>
sealed class SetupPage : Grid
{
    readonly SetupChoices c; readonly FrameworkElement view; readonly Grid block, steps, figure; readonly Button go, back; readonly StackPanel dots; readonly Func<string> pick; readonly Func<Shortcut, bool> free; readonly bool chip;
    public readonly SetupScene Scene = new(); readonly KeyRecorder recorder = new(); int step = -1; Grid now; Canvas over; bool taken; double pic = 1, air = 1;
    T Get<T>(string n) => (T)view.FindName(n); Style Of(string key) => (Style)view.FindResource(key);

    /// <summary>The three answers are in.</summary>
    public event Action Done;
    /// <summary>It is closed without an answer.</summary>
    public event Action Later;
    public int At => step;
    public bool Recording => recorder.Listening;

    /// <summary>"pick" asks for a folder, "free" tells whether a shortcut can be had, "taken" that the present one cannot.</summary>
    public SetupPage(SetupChoices choices, Func<string> pick, Func<Shortcut, bool> free, bool taken, bool chip, bool again)
    {
        c = choices; this.pick = pick; this.free = free; this.taken = taken; this.chip = chip; view = Look.Load<FrameworkElement>(Embedded.SetupView); Children.Add(view); UseLayoutRounding = true; TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        block = Get<Grid>("Block"); steps = Get<Grid>("Steps"); figure = Get<Grid>("Figure"); go = Get<Button>("Go"); back = Get<Button>("Back"); dots = Get<StackPanel>("Dots"); figure.Children.Add(Scene); last = again ? "Done" : "Start";
        go.Click += (_, _) => Next(); back.Click += (_, _) => Turn(step - 1); Get<Button>("Later").Click += (_, _) => Later?.Invoke(); KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        for (var i = 0; i < 3; i++) { var n = i; var d = new RadioButton { Style = Of("Dot") }; AutomationProperties.SetName(d, $"Step {i + 1} of 3"); d.Click += (_, _) => Turn(n); dots.Children.Add(d); }
        Scene.Keep(c.Shots, c.Files, c.Folders.Count > 0); Scene.Show(c.Show, c.Corner); Scene.SetKeys(Labels().ToList()); Unloaded += (_, _) => recorder.Stop(); Turn(0);
    }
    readonly string last;

    // ---- its size: first the drawing gets smaller, then the air, then everything

    protected override Size MeasureOverride(Size a) { if (!double.IsInfinity(a.Height)) Fit(a); return base.MeasureOverride(a); }

    // From top to bottom: the drawing, the words, the choices, the black button with its dots, and the air between them. The same for the three steps, so that the eye stays where it is.
    const double Words = 82, Choices = 128, Under = 88, Air = 34 + 26 + 36, Low = 24;
    void Fit(Size a)
    {
        double over = SetupScene.High + Words + Choices + Under + Air + 2 * Low - a.Height; pic = Math.Max(0.76, Math.Min(1, 1 - over / SetupScene.High)); over -= (1 - pic) * SetupScene.High; air = Math.Max(0.6, Math.Min(1, 1 - over / Air));
        double high = SetupScene.High * pic + Words + Choices + Under + Air * air, all = Math.Min(Math.Min(1, (a.Height - 2 * Low) / high), (a.Width - 48) / 980); if (all >= 1) all = Math.Max(1, Math.Min(1.18, a.Height / high / 1.33));
        // The first drawing is lower than the two others. All of it stands in the middle as if they were like it, as long as the highest one keeps clear of the edge.
        block.Height = high; block.LayoutTransform = all == 1 ? Transform.Identity : new ScaleTransform(all, all); block.Margin = new Thickness(0, Math.Max(Low - 12, (a.Height * 0.98 - (high + 80 * pic) * all) / 2), 0, 0); figure.LayoutTransform = pic == 1 ? Transform.Identity : new ScaleTransform(pic, pic); foreach (var g in steps.Children.OfType<Grid>()) Stand(g);
    }
    void Stand(Grid g) => ((FrameworkElement)g.Children[0]).Margin = new Thickness(0, SetupScene.High * pic + 34 * air, 0, 0);

    // ---- from one step to another

    public void Next() { if (recorder.Listening) return; if (step < 2) Turn(step + 1); else Done?.Invoke(); }
    /// <summary>False at the first step.</summary>
    public bool Previous() { if (step == 0) return false; Turn(step - 1); return true; }

    public void Turn(int to)
    {
        if (to == step || to < 0 || to > 2) return; StopListening(null, false); var first = step < 0; var by = to > step ? 24 : -24; step = to; var was = now; var wasOver = over;
        if (was != null && !Look.Animate) { steps.Children.Remove(was); figure.Children.Remove(wasOver); } else if (was != null) { foreach (var e in new UIElement[] { was, wasOver }) { e.IsEnabled = false; e.IsHitTestVisible = false; var f = Look.Ease(0, 160); f.Completed += (_, _) => { steps.Children.Remove(was); figure.Children.Remove(wasOver); }; e.BeginAnimation(OpacityProperty, f); } var x = new TranslateTransform(); was.RenderTransform = x; x.BeginAnimation(TranslateTransform.XProperty, Look.Ease(-by, 220)); }
        now = new Grid(); var words = new StackPanel(); now.Children.Add(words); over = new Canvas { Width = SetupScene.Wide, Height = SetupScene.High }; title = new TextBlock { FontSize = 42, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, Height = 52 }; line = new TextBlock { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, Height = 22, Margin = new Thickness(0, 8, 0, 0) }; line.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite); AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        rest = new Grid { Height = Choices, Margin = new Thickness(0, 26 * air, 0, 0) }; words.Children.Add(title); words.Children.Add(line); words.Children.Add(rest); if (to == 0) Keep(); else if (to == 1) Show(); else Call();
        Stand(now); steps.Children.Add(now); figure.Children.Add(over); if (!first) { var x = new TranslateTransform(); now.RenderTransform = x; x.BeginAnimation(TranslateTransform.XProperty, Look.Ease(0, 260, from: by)); foreach (var e in new UIElement[] { now, over }) e.BeginAnimation(OpacityProperty, Look.Ease(1, 220, from: 0)); }
        for (var i = 0; i < 3; i++) ((RadioButton)dots.Children[i]).IsChecked = i == to; back.Visibility = to == 0 ? Visibility.Hidden : Visibility.Visible; go.Content = to == 2 ? last : "Continue"; if (!first && !go.IsKeyboardFocused) go.Focus(); Say(title); Scene.Turn(to);
    }
    TextBlock title, line; Grid rest;

    /// <summary>For those who listen to the screen.</summary>
    internal static void Say(TextBlock t) { if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) UIElementAutomationPeer.CreatePeerForElement(t)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged); }
    void Line(string t) { if (line.Text == t) return; line.Text = t; Say(line); }

    public void Ready() => go.Focus();

    /// <summary>The words and the choices come up one after the other, while the page is already there.</summary>
    public void Arrive()
    {
        // Until its turn comes, each one is not there yet: an animation that waits shows what is under it.
        if (!Look.Animate) return; var n = 0; foreach (var e in new UIElement[] { title, line, rest, go, dots }) { var y = new TranslateTransform(0, 14); e.RenderTransform = y; e.Opacity = 0; y.BeginAnimation(TranslateTransform.YProperty, Look.Ease(0, 420, from: 14, after: n * 50)); e.BeginAnimation(OpacityProperty, Look.Ease(1, 320, from: 0, after: n++ * 50)); }
    }

    // ---- 1. what to keep

    void Keep()
    {
        title.Text = "Hi, I’m Pouch. What should I keep?"; rest.HorizontalAlignment = HorizontalAlignment.Center; row = new StackPanel { Orientation = Orientation.Horizontal, Height = 128 }; rest.Children.Add(row);
        void Switch(string kind, string name, bool on, Action<bool> set) { var t = new Answer(kind, name, "tick") { On = on }; var b = new ToggleButton { Style = Of("Tile"), Content = t, IsChecked = on }; AutomationProperties.SetName(b, name); b.Click += (_, _) => { t.On = b.IsChecked == true; set(t.On); Kept(); }; row.Children.Add(b); }
        Switch("shot", "Screenshots", c.Shots, v => c.Shots = v); Switch("pdf", "Downloads", c.Files, v => c.Files = v); Folders(); Kept();
    }
    StackPanel row;
    void Kept() { Scene.Keep(c.Shots, c.Files, c.Folders.Count > 0); Line(c.Shots || c.Files || c.Folders.Count > 0 ? "Nothing ever leaves this PC" : "Only what you drop on the pocket"); }

    void Folders()
    {
        while (row.Children.Count > 2) row.Children.RemoveAt(2); const int Most = 2;
        // Two folders of the same name also say where they are.
        static string Last(string f) => Path.GetFileName(f.TrimEnd('\\')) is { Length: > 0 } n ? n : f; string Called(string f) => c.Folders.Count(o => Last(o).Equals(Last(f), StringComparison.OrdinalIgnoreCase)) > 1 && Path.GetDirectoryName(f.TrimEnd('\\')) is { } up ? Last(up).TrimEnd('\\') + " › " + Last(f) : Last(f);
        foreach (var f in c.Folders.Skip(Math.Max(0, c.Folders.Count - Most)))
        {
            var short_ = Called(f); var b = new Button { Style = Of("Tile"), Tag = f, ToolTip = f, Content = new Answer(FileIcons.Folder, Names.Fit(short_, t => Look.Text(t, 14, Brushes.Black, 1, true).Width, 128), "close") { On = true } }; AutomationProperties.SetName(b, "Stop watching " + short_);
            b.Click += (_, _) => { c.Folders.Remove(f); Again(); }; row.Children.Add(b);
        }
        if (c.Folders.Count > Most) { var hidden = c.Folders.Take(c.Folders.Count - Most).ToList(); var more = new TextBlock { Text = "+" + hidden.Count, FontSize = 16, FontWeight = FontWeights.Medium, Margin = new Thickness(10, 0, 10, 0), ToolTip = string.Join("\n", hidden) }; more.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); row.Children.Add(more); }
        var add = new Button { Style = Of("Tile"), Content = new Answer(FileIcons.Folder, "Another folder", "plus") }; AutomationProperties.SetName(add, "Another folder"); add.Click += (_, _) => { var f = pick(); if (f != null && !c.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)) c.Folders.Add(f); Again(); }; row.Children.Add(add);
    }
    /// <summary>The row is made again. What stays glides to its new place.</summary>
    void Again()
    {
        static object Key(ButtonBase b) => b.Tag ?? AutomationProperties.GetName(b); var before = row.Children.OfType<ButtonBase>().ToDictionary(Key, b => b.TranslatePoint(new Point(), block).X); Folders(); Kept(); UpdateLayout(); go.Focus();
        foreach (var b in row.Children.OfType<ButtonBase>()) if (before.TryGetValue(Key(b), out var x)) { var t = new TranslateTransform(); b.RenderTransform = t; t.BeginAnimation(TranslateTransform.XProperty, Look.Ease(0, 260, from: x - b.TranslatePoint(new Point(), block).X)); } else b.BeginAnimation(OpacityProperty, Look.Ease(1, 240, from: 0));
    }

    // ---- 2. where to show it

    static string Called(FloatCorner f) => f switch { FloatCorner.TopRight => "Top right", FloatCorner.BottomLeft => "Bottom left", FloatCorner.BottomRight => "Bottom right", _ => "Above the pocket" };
    readonly Dictionary<FloatCorner, RadioButton> places = new(); Button hide;

    void Show()
    {
        title.Text = "Where should I show new ones?"; places.Clear(); var group = Guid.NewGuid().ToString("N");
        foreach (var f in new[] { FloatCorner.NearChip, FloatCorner.BottomRight, FloatCorner.BottomLeft, FloatCorner.TopRight })
        {
            var r = SetupScene.Place(f); var b = new RadioButton { Style = Of("Over"), Width = r.Width, Height = r.Height, GroupName = group }; Canvas.SetLeft(b, r.X); Canvas.SetTop(b, r.Y); AutomationProperties.SetName(b, Called(f)); b.Click += (_, _) => Put(true, f);
            b.MouseEnter += (_, _) => Scene.Pointed = f; b.MouseLeave += (_, _) => Scene.Pointed = null; over.Children.Add(b); places[f] = b;
        }
        hide = new Button { Style = Of("Soft"), Height = 40, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(16, 0, 16, 0) }; hide.Click += (_, _) => { Put(!c.Show, c.Corner); go.Focus(); }; rest.Children.Add(hide); Put(c.Show, c.Corner);
    }

    void Put(bool on, FloatCorner where)
    {
        c.Show = on; c.Corner = where; Line(on ? Called(where) : "They go straight into the pocket"); hide.Content = on ? "Don’t show them" : "Show them"; foreach (var p in places) { p.Value.IsChecked = on && p.Key == where; p.Value.IsTabStop = p.Key == where; } Scene.Show(on, where);
    }

    /// <summary>The arrows go from place to place, whatever has the keyboard.</summary>
    bool Arrow(Key k)
    {
        if (step != 1 || k is not (Key.Left or Key.Right or Key.Up or Key.Down)) return false; var at = c.Corner;
        var to = !c.Show ? at : (k, at) switch { (Key.Up, _) => FloatCorner.TopRight, (Key.Down, FloatCorner.TopRight) => FloatCorner.BottomRight, (Key.Right, FloatCorner.BottomLeft) => FloatCorner.NearChip, (Key.Right, FloatCorner.NearChip) => FloatCorner.BottomRight, (Key.Left, FloatCorner.BottomRight or FloatCorner.TopRight) => FloatCorner.NearChip, (Key.Left, _) => FloatCorner.BottomLeft, _ => at };
        var on = places.Values.Any(p => p.IsKeyboardFocused); Put(true, to); if (on) places[to].Focus(); return true;
    }

    // ---- 3. how to call it

    Button change, caps; RowGroup login;
    IEnumerable<string> Labels() => Shortcut.Parse(c.Hotkey)?.Labels() ?? new[] { "None" };

    void Call()
    {
        title.Text = "How will you call me?"; (Scene.Keys.Parent as Panel)?.Children.Remove(Scene.Keys); var hold = new Grid(); hold.Children.Add(Scene.Keys); caps = new Button { Style = Of("Over"), IsTabStop = false }; caps.Click += (_, _) => Record(); hold.Children.Add(caps);
        change = new Button { Style = Of("Soft"), Height = 40, FontSize = 14, Padding = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, SetupKeys.Face / 2 - 20, 0, 0) }; change.Click += (_, _) => Record(); var one = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center }; one.Children.Add(hold); one.Children.Add(change);
        // As wide as the usual keys, whatever is being pressed.
        login = new RowGroup { Width = 324, Margin = new Thickness(0, 18, 0, 0) }; login.Children.Insert(0, new Shade { Radius = 20, Lift = "capsule" }); login.Switch("Open at login", c.Login, v => c.Login = v); var both = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top }; both.Children.Add(one); both.Children.Add(login); rest.Children.Add(both); Keys(null, null);
    }

    void Keys(IReadOnlyList<string> pressed, string note)
    {
        if (step != 2) return; Scene.SetKeys(pressed ?? Labels().ToList()); change.Content = recorder.Listening ? "Cancel" : "Change"; AutomationProperties.SetName(caps, "Shortcut, " + string.Join(" ", Labels())); AutomationProperties.SetName(change, recorder.Listening ? "Cancel" : "Change the shortcut");
        Line(note ?? (taken ? "Another program already uses these keys" : chip ? "Or click the pocket in the taskbar" : "Or click the icon near the clock"));
    }

    void StopListening(string said, bool show = true) { recorder.Stop(); if (!show) return; Keys(null, said); go.Focus(); }
    /// <summary>The user went elsewhere. The keyboard is not touched: it belongs to somebody else by now.</summary>
    public void Stop() { if (!recorder.Listening) return; recorder.Stop(); Keys(null, null); }

    void Record()
    {
        const string Help = "Press the new keys. Esc to cancel, Backspace for none."; if (recorder.Listening) { StopListening(null); return; }
        caps.Focus(); recorder.Start(held => Keys(held.Count == 0 ? new List<string> { "…" } : held, Help), (mods, vk) =>
        {
            if (vk == 0) { StopListening(null); return; }
            if (mods == 0 && vk is 0x08 or 0x2E) { c.Hotkey = ""; taken = false; StopListening(null); return; }
            var k = Shortcut.From(mods, vk); if (k == null) { StopListening("Add Win, Ctrl or Alt to it"); return; } if (k.IsNeeded) { StopListening("Other programs need this one"); return; }
            // On many keyboards AltGr is Ctrl+Alt: such a shortcut would eat characters like @ or €.
            if ((mods & (Shortcut.Ctrl | Shortcut.Alt)) == (Shortcut.Ctrl | Shortcut.Alt) && (mods & Shortcut.Win) == 0) { StopListening("Ctrl+Alt is also AltGr, try another one"); return; }
            if (!free(k)) { StopListening(string.Join("+", k.Labels()) + " is already taken"); return; }
            c.Hotkey = k.ToString(); taken = false; StopListening(null);
        }); Keys(new List<string> { "…" }, Help);
    }

    // ---- the keyboard

    /// <summary>Enter goes on from everywhere, except from a button that does something else. Once that is done, the keyboard is back on the black one: Enter never undoes what was just clicked.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e); if (e.Handled) return; if (recorder.Listening) { e.Handled = true; return; }
        if (e.Key == Key.Enter && (Keyboard.FocusedElement is not Button || go.IsKeyboardFocused || caps?.IsKeyboardFocused == true)) { if (!e.IsRepeat) Next(); e.Handled = true; }
        else if (e.Key == Key.Escape) { if (!Previous()) Later?.Invoke(); e.Handled = true; } else if (Arrow(e.Key)) e.Handled = true;
    }
}

/// <summary>What is on a white tile: a small drawing, a name, and in the corner whether it is on.</summary>
sealed class Answer : FrameworkElement
{
    readonly string kind, name, mark; bool on; static readonly DependencyProperty FullProperty = DependencyProperty.Register("Full", typeof(double), typeof(Answer), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public Answer(string kind, string name, string mark) { this.kind = kind; this.name = name; this.mark = mark; }
    /// <summary>What is off is paler, and its disc only a ring.</summary>
    public bool On { get => on; set { on = value; if (IsLoaded) BeginAnimation(FullProperty, Look.Ease(value ? 1 : 0, 200)); else SetValue(FullProperty, value ? 1.0 : 0); } }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, full = mark is "plus" ? 1 : (double)GetValue(FullProperty), dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ActualHeight)); dc.PushOpacity(0.45 + 0.55 * full); SetupScene.Sign(dc, kind, new Point(w / 2, 52), 46, dpi); dc.Pop();
        var t = Look.Text(name, 14, Look.Get("Ink"), dpi, true); dc.DrawText(t, new Point((w - t.Width) / 2, 92)); var c = new Point(w - 21, 21); const double R = 10;
        if (mark != "tick") { dc.DrawEllipse(Look.Get("Fill"), null, c, R, R); Shapes.DrawIcon(dc, mark, new Rect(c.X - 7, c.Y - 7, 14, 14), Look.Get("Ink"), mark == "plus" ? 2.1 : 1.9); return; }
        if (full < 1) dc.DrawEllipse(null, new Pen(Look.Get("Track"), 1.5), c, R - 0.75, R - 0.75); if (full < 0.01) return;
        dc.PushOpacity(Math.Min(1, full * 1.5)); dc.PushTransform(new ScaleTransform(0.6 + 0.4 * full, 0.6 + 0.4 * full, c.X, c.Y)); dc.DrawEllipse(Look.Get("Ink"), null, c, R, R); Shapes.DrawIcon(dc, "tick", new Rect(c.X - 7.5, c.Y - 7.5, 15, 15), Look.Get("OnInk"), 2.4); dc.Pop(); dc.Pop();
    }
}

/// <summary>
/// The window of the setup page: as large as the screen allows, so that the taskbar and the real pocket stay in sight under it.
/// Unlike the others it is an ordinary window, among those of Alt+Tab and of the taskbar, and never above the rest.
/// </summary>
sealed class SetupWindow : Popup
{
    readonly Core core; readonly SetupChoices choices; readonly SetupPage page; readonly Stage stage; bool choosing, over, gone; Native.RECT place; Home home;
    public SetupPage Page => page;

    public SetupWindow(Core core) : base(true)
    {
        this.core = core; stage = new(this); Title = "Set up Pouch"; AllowsTransparency = false; Topmost = false; ShowInTaskbar = true; ShowActivated = true; ResizeMode = ResizeMode.CanMinimize; SetResourceReference(BackgroundProperty, "Ground");
        choices = new(core.Settings, core.Settings.FirstRun || core.StartsWithWindows); page = new(choices, Choose, Free, core.ShortcutTaken, core.Settings.ShowChip, !core.Settings.FirstRun); Content = page; page.Done += Finish; page.Later += Later;
        // Nothing moves behind the back of the user.
        Activated += (_, _) => { if (!over) page.Scene.Rest(false); }; Deactivated += (_, _) => { if (over) return; page.Stop(); page.Scene.Rest(true); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e); Native.SetFlag(Handle, Native.GWL_EXSTYLE, Native.WS_EX_TOOLWINDOW, false);
        // Windows only gives away the picture of a layered window. This one lets nothing through.
        Native.SetFlag(Handle, Native.GWL_EXSTYLE, Native.WS_EX_LAYERED, true); Native.SetLayeredWindowAttributes(Handle, 0, 255, 2); var square = 1; Native.DwmSetWindowAttribute(Handle, 33, ref square, 4);
        System.Windows.Interop.HwndSource.FromHwnd(Handle).AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) => { if (m == Native.WM_DISPLAYCHANGE || m == Native.WM_SETTINGCHANGE && w.ToInt64() == 0x2F) Dispatcher.BeginInvoke(new Action(Fill), System.Windows.Threading.DispatcherPriority.Background); return IntPtr.Zero; });
    }

    /// <summary>All of the screen that the taskbar leaves.</summary>
    void Fill() { if (over || gone || WindowState != WindowState.Normal) return; home = home.Seat == null ? core.HomeAt(home.Screen.Monitor.Centre) : core.Now(home); var a = home.Screen.Work; if (a.ToString() == place.ToString()) return; place = a; if (stage.On) stage.Back(); Place(a); }

    /// <summary>On the screen it was asked from, also when it is open on another one.</summary>
    public void Open(Home at)
    {
        if (over) return; home = at; if (!IsVisible)
        {
            Fill(); if (Stage.Works && Look.Animate) { Cloak(true); Show(); page.Arrive(); Painted(() => { if (gone) return; if (over || !stage.Go(0, 0, Way.Still(1), new(0, 1, 200, Way.Slow), ghost: false, then: stage.Back)) Cloak(false); }); } else Show(); page.Ready();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Fill(); Native.SetForegroundWindow(Handle); Activate();
    }

    /// <summary>Tests answer in the place of the dialog.</summary>
    internal static Func<Window, string> Ask = w => FolderPicker.Ask(w, null);
    string Choose() { if (over) return null; choosing = true; try { return Ask(this); } finally { choosing = false; Activate(); } }

    /// <summary>Asks Windows for the shortcut, and gives it back at once.</summary>
    bool Free(Shortcut k) { if (k.ToString() == core.Settings.Hotkey) return !core.ShortcutTaken; if (!Native.RegisterHotKey(Handle, 2, k.Mods | 0x4000, k.Vk)) return false; Native.UnregisterHotKey(Handle, 2); return true; }

    void Later()
    {
        if (over || choosing) return; over = true; page.Stop(); if (core.Settings.FirstRun) core.Tell("Click me to go on", 6, at: core.Now(home).Seat); if (!Look.Animate || !stage.Go(0, 0, Way.Still(1), new(1, 0, 160, Way.Slow), then: Close)) Close();
    }

    /// <summary>The page falls into the real pocket, which takes it.</summary>
    void Finish()
    {
        if (over) return; over = true; core.FinishSetup(choices.Give, choices.NewLogin);
        page.Scene.Hop(() =>
        {
            home = core.Now(home); if (gone) return; Native.GetWindowRect(Handle, out var r); void End() { if (gone) return; Close(); core.Landed(home.Seat); }
            double x = home.HasChip ? home.Pocket - r.Left : r.Width, y = home.HasChip ? home.Chip.Centre.Y - r.Top : r.Height; if (!Look.Animate || WindowState != WindowState.Normal || !stage.Go(x, y, new(1, 0.015, 480, Way.Leave), new(1, 0, 480, t => t < 0.72 ? 0 : (t - 0.72) / 0.28), then: End)) End();
        });
    }

    /// <summary>The folder dialog hangs on to this window: closing it underneath would bring the whole program down.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { e.Cancel = choosing; base.OnClosing(e); }
    protected override void OnClosed(EventArgs e) { gone = over = true; page.Stop(); stage.Close(); base.OnClosed(e); Content = null; }
}

sealed partial class Core
{
    SetupWindow setup;
    /// <summary>The very first thing one sees. Later on it can be asked for again, with the present choices.</summary>
    public void ShowSetup(Home? at = null) { if (setup == null) { setup = new SetupWindow(this); setup.Closed += (_, _) => { setup = null; Settle(); }; } setup.Open(at ?? Home); }

    /// <summary>The answers of the setup page, all at once. Nothing was watched, saved or written before.</summary>
    public void FinishSetup(Action<Settings> give, bool? login)
    {
        var first = Settings.FirstRun; Settings.FirstRun = false; give(Settings); Log.Release(); Apply(); if (first) { Seed(); KeepWaiting(); }
        // Last, and what it has to say stays: Windows may refuse it.
        refused = false; if (login is { } on && on != StartsWithWindows) StartsWithWindows = on;
    }

    /// <summary>The page has fallen into the pocket.</summary>
    public void Landed(Seat at) { ShowLatest(true, at ?? Main); if (!refused) Tell("Ready", 2, at: at ?? Main); }
}
