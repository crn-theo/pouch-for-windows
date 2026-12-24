using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>What just arrived, floating near the chip for a few seconds, or the latest file pulled out of the pocket. A screenshot is nothing but its picture.</summary>
sealed class FloatWindow : Popup
{
    /// <summary>The picture, the mat around it and the band under it.</summary>
    const double Wide = 256, Mat = 8, Band = 48, Side = 56, Above = 60, Air = 10;

    readonly Core core; readonly FrameworkElement view; readonly Grid card, mat; readonly ScaleTransform zoom; readonly RotateTransform turn; readonly TranslateTransform slide; readonly double high;
    readonly DispatcherTimer life = new(), calm = new() { Interval = TimeSpan.FromMilliseconds(220) }, feel = new() { Interval = TimeSpan.FromMilliseconds(40) };
    DateTime endsAt; TimeSpan left; bool inside, dragging, leaving, toChip, finished, saying, capturing; ContextMenu menu; double scale = 1; Native.RECT window; Point target;

    /// <summary>The newest first, as they are drawn.</summary>
    public IReadOnlyList<Item> Items { get; }
    /// <summary>The oldest first, as they are handed over: the steps of something are read in the order they were made.</summary>
    List<Item> Out => Items.Reverse().OrderBy(i => i.When).ToList();
    public bool Kept { get; private set; }
    /// <summary>The user is busy with it, on the way to it, or asked to keep it: nothing may take its place.</summary>
    public bool Held => Kept || inside || dragging || Asking || Lingers;
    public bool Leaving => leaving;
    bool Asking => menu is { IsOpen: true };
    /// <summary>It came out of the pocket, and not from outside.</summary>
    public bool Pulled { get; private set; }
    /// <summary>Where it was asked to be.</summary>
    public Home Home { get; private set; }
    public FloatCorner Where { get; private set; }
    /// <summary>The room it takes on screen with its mat, in pixels.</summary>
    public Native.RECT Card { get; private set; }
    public event Action<FloatWindow> Gone;

    T Get<T>(string n) => (T)view.FindName(n);
    readonly Stage stage; double cx, cy; bool launched, hurried;
    /// <summary>It is really on its way out of the pocket now: until then its picture is still in there.</summary>
    public event Action Launched;

    /// <summary>"now" is the picture when it is already in memory, so nothing has to be read again.</summary>
    public FloatWindow(Core core, IReadOnlyList<Item> items, BitmapSource now) : base(false)
    {
        this.core = core; stage = new(this); Items = items; view = Look.Load<FrameworkElement>(Embedded.FloatView); Content = view; card = Get<Grid>("Card"); mat = Get<Grid>("Mat");
        var g = (TransformGroup)card.RenderTransform; zoom = (ScaleTransform)g.Children[0]; turn = (RotateTransform)g.Children[1]; slide = (TranslateTransform)g.Children[2];
        // Real proportions, except for the very tall and the very wide, which show their beginning.
        var several = items.Count > 1; double wide = now?.PixelWidth ?? items[0].PixelWide, tall = now?.PixelHeight ?? items[0].PixelHigh;
        high = several ? 152 : wide > 0 && tall > 0 ? Math.Round(Math.Max(84, Math.Min(196, Wide * tall / wide))) : items[0].HasPicture || items[0].Extension == "pdf" ? 160 : items[0].Sheet != null ? 184 : Names.Wrap(Names.Short(items[0]), x => Look.Text(x, 19, Brushes.Black, 1, true).Width, 228, 2).Count > 1 ? 132 : 112; card.Width = Wide; card.Height = high;
        // Several files are held in one hand, like prints: one in front, two showing on the sides.
        Grid Print(Item i, double angle, double aside, double up)
        {
            var g = new Grid { Width = 178, Height = 124, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6), RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new TransformGroup { Children = { new RotateTransform(angle), new TranslateTransform(aside, up) } } };
            g.Children.Add(new Shade { Radius = Face.Round, Lift = "tile", Opacity = 0.7 }); g.Children.Add(new Face(i) { Large = true }); i.NeedThumb(); return g;
        }
        if (several)
        {
            Get<Shade>("Glow").Visibility = Visibility.Collapsed; var hand = Get<Grid>("Front"); if (items.Count > 2) hand.Children.Add(Print(items[2], 7, 25, -2)); hand.Children.Add(Print(items[1], -7, -25, -2)); hand.Children.Add(Print(items[0], 0, 0, 0));
        }
        else { var front = new Face(items[0]) { Large = true, Corner = 20 }; if (now != null) front.Give(now, Pouch.Focus.Top(now, Wide / high)); else items[0].NeedThumb(); Get<Grid>("Front").Children.Add(front); }
        if (items.Count > 1) { Get<Grid>("Count").Visibility = Visibility.Visible; Get<Button>("One").Content = items.Count + (items.All(i => i.Kind == ItemKind.Screenshot) ? " screenshots" : " files"); Get<Button>("Path").Content = "Copy " + items.Count + " paths"; }

        Get<Button>("Copy").Click += (_, _) => core.Copy(Out, Done); Get<Button>("Path").Click += (_, _) => core.CopyPath(Out, core.Settings.PathStyle, Done); Get<Button>("One").Click += (_, _) => core.Only(this); Get<Button>("Close").Click += (_, _) => Leave(false);
        Get<Button>("Spot").Visibility = Core.CanMark(items) ? Visibility.Visible : Visibility.Collapsed; Get<Button>("Spot").Click += (_, _) => Mark(); shown = now;
        Get<ToggleButton>("Pin").Click += (_, _) => { Kept = Get<ToggleButton>("Pin").IsChecked == true; core.OnKept(this); }; card.MouseRightButtonUp += (_, a) => { a.Handled = true; Ask(); };
        card.MouseEnter += (_, _) => { calm.Stop(); Hover(true); }; card.MouseLeave += (_, _) => { calm.Stop(); calm.Start(); }; calm.Tick += (_, _) => { calm.Stop(); if (!card.IsMouseOver && !Asking && !saying) Hover(false); };
        OnDrag(card, _ => !leaving, StartDrag, _ => core.Copy(Out, Done)); life.Tick += (_, _) => { life.Stop(); if (!Held) Leave(true); }; SourceInitialized += (_, _) => HideFromCaptures();
        // Its shadow is wider than the card, and Windows would give it the clicks meant for what is under it. So the window only takes the mouse on the card itself, and on its picture alone while the mat is closed.
        feel.Tick += (_, _) =>
        {
            if (Asking) near = DateTime.UtcNow; if (leaving || dragging || Asking || Pointer() is not { } p) return; SetGhost(!(inside ? Card : picture).Contains(p));
            // The hand is already where it is going: it hurries to its place, to be taken.
            if (stage.On && !hurried && picture.Contains(p)) { hurried = true; var at = stage.Now; Fly(new(at.Size, 1, 80), new(at.Seen, 1, 60), new(at.Lean, 0, 80), new(at.X, 0, 80), new(at.Y, 0, 80), ghost: false); }
            if (!Lingers || Kept || saying) return;
            if (Near(p)) near = DateTime.UtcNow; else if (DateTime.UtcNow - near > TimeSpan.FromMilliseconds(300)) Leave(true);
        };
    }

    /// <summary>Where the pointer is. Tests put their own.</summary>
    internal static Func<Native.POINT?> Pointer = () => Native.GetCursorPos(out var p) ? p : null;
    DateTime near; Native.RECT pocket, picture;

    /// <summary>True for a card that stays exactly as long as the pointer does: on the pocket, on the card, or on its way from one to the other.</summary>
    public bool Lingers { get; private set; }
    public void Linger() { Lingers = true; life.Stop(); near = DateTime.UtcNow; }
    /// <summary>It is on a screen without the pocket: the pointer cannot go from one to the other.</summary>
    public bool Far => pocket.Width == 0;
    public void Keep() { Kept = true; Get<ToggleButton>("Pin").IsChecked = true; }
    bool Near(Native.POINT p)
    {
        int air = (int)(16 * scale); if (new Native.RECT(Card.Left - air, Card.Top - air, Card.Right + air, Card.Bottom + air).Contains(p) || pocket.Contains(p)) return true; if (Far) return false;
        return p.X >= Math.Min(pocket.Left, Card.Right) - air && p.X < Math.Max(pocket.Right, Card.Left) + air && p.Y >= Math.Min(Card.Bottom, pocket.Bottom) && p.Y < Math.Max(Card.Top, pocket.Top);
    }

    /// <summary>A free place for a card of this size: above the chip or in the chosen corner, never over a card the user kept.</summary>
    /// <remarks>
    /// Unless it was told not to, Windows confirms each screenshot itself, for longer than our card stays, in the bottom right corner of the main screen and over everything. "clear" keeps out of its way.
    /// </remarks>
    public static Native.RECT Spot(Home home, FloatCorner where, int w, int h, IReadOnlyList<Native.RECT> kept, bool clear = true)
    {
        var a = home.Free; int air = (int)(Air * home.Scale), side = (int)(12 * home.Scale); var near = where == FloatCorner.NearChip && home.HasChip; bool top = where == FloatCorner.TopRight || near && !home.AtBottom, onLeft = where == FloatCorner.BottomLeft;
        var end = a.Right - side; if (clear && !top && (home.Screen.Flags & 1) != 0 && a.Width > 396 * home.Scale + w + 2 * side) end = a.Right - (int)Math.Ceiling(396 * home.Scale);
        var x = near ? home.Pocket - w / 2 : onLeft ? a.Left + side : end - w; x = Math.Max(a.Left + side, Math.Min(x, end - w)); var first = new Native.RECT(x, top ? a.Top + air : a.Bottom - air - h, x + w, top ? a.Top + air + h : a.Bottom - air);
        for (var column = 0; column < 8; column++)
        {
            for (var y = first.Top; top ? y + h <= a.Bottom : y >= a.Top;)
            {
                var r = new Native.RECT(x, y, x + w, y + h); var hit = kept.Where(k => k.Meets(r)).ToList(); if (hit.Count == 0) return r;
                y = top ? hit.Max(k => k.Bottom) + air : hit.Min(k => k.Top) - air - h;
            }
            x += (onLeft ? 1 : -1) * (w + air); if (x < a.Left || x + w > a.Right) break;
        }
        return first;
    }

    /// <summary>Takes its place on screen, at first and each time the screens or the taskbar have changed.</summary>
    public void Settle(Home home, FloatCorner where, IReadOnlyList<Native.RECT> others)
    {
        if (stage.On) stage.Back(); Home = home; Where = where; scale = home.Scale; toChip = where == FloatCorner.NearChip && home.HasChip; var chip = pocket = home.Chip; Card = Spot(home, where, Px(Wide + 2 * Mat), Px(high + Mat + Band), others, clear: !Pulled && Notice.Announces || Native.Toast() != null); picture = new(Card.Left + Px(Mat), Card.Top + Px(Mat), Card.Right - Px(Mat), Card.Bottom - Px(Band));
        cx = Card.Left + Px(Mat + Wide / 2); cy = Card.Top + Px(Mat + high / 2);
        // The window also covers the way to the chip, and lets clicks through wherever it is empty.
        window = new(Card.Left - Px(Side), Card.Top - Px(Above), Card.Right + Px(Side), Card.Bottom + Px(Side)); if (toChip) window = new(Math.Min(window.Left, chip.Left), Math.Min(window.Top, chip.Top), Math.Max(window.Right, chip.Right), Math.Max(window.Bottom, chip.Bottom));
        // The pocket stands at the right end of the chip, and what sticks out of it is a little higher than the middle.
        target = new(home.Pocket, chip.Centre.Y - ChipView.PaperUp * scale);
        Canvas.SetLeft(card, (Card.Left - window.Left) / scale + Mat); Canvas.SetTop(card, (Card.Top - window.Top) / scale + Mat); Cut(); Place(window);
    }
    int Px(double d) => (int)Math.Round(d * scale);

    /// <summary>No shadow on the taskbar: it would take the clicks meant for what is under it.</summary>
    void Cut() { var area = Home.Free; view.Clip = new RectangleGeometry(new Rect(0, Math.Max(0, (area.Top - window.Top) / scale), (window.Right - window.Left) / scale, Math.Max(1, (Math.Min(area.Bottom, window.Bottom) - Math.Max(area.Top, window.Top)) / scale))); }

    /// <summary>"pulled" when it comes out of the pocket, small as it was in there. "still" when it takes the place of another card. Otherwise it rises from that side, or simply settles when there is no chip.</summary>
    public void Appear(Home home, FloatCorner where, IReadOnlyList<Native.RECT> others, bool pulled = false, bool still = false)
    {
        // It takes no click before the pointer is known to be on it: at first it may lie over the pocket.
        Pulled = pulled; Settle(home, where, others); SetGhost(true); feel.Start(); if (!Lingers && !Kept) Live(TimeSpan.FromSeconds(core.Settings.FloatSeconds));
        var from = toChip && Look.Animate ? 0.42 : 0.94;
        if (Stage.Works && Look.Animate)
        {
            Behind();
            launch = () =>
            {
                if (leaving) return; double far = toChip ? target.X - cx : 0, down = toChip ? target.Y - cy : 18 * scale; launched = true; Launched?.Invoke();
                if (!(still ? Fly(new(1, 1, 0), new(0, 1, 120)) : pulled && toChip ? Fly(new(ChipView.PaperWide / Wide, 1, 420, Way.Past(0.12)), new(1, 1, 0), new(-6, 0, 420, Way.Past(0.25)), new(far, 0, 420, Way.Slow), new(down, 0, 420, Way.Slow))
                    : Fly(new(from, 1, 380), new(0, 1, 120), default, new(far * 0.55, 0, 380), new(toChip ? down * 0.55 : down, 0, 380)))) Cloak(false);
            };
            if (painted) launch(); return;
        }
        launched = true; Launched?.Invoke(); card.Opacity = 0; Cloak(false); Show(); card.BeginAnimation(OpacityProperty, Look.Ease(1, 120, from: 0)); if (still) return; card.RenderTransformOrigin = new Point(0.5, 0.5);
        if (pulled && toChip && Look.Animate)
        {
            // Over the taskbar only for the time of the flight.
            view.Clip = null; card.BeginAnimation(OpacityProperty, null); card.Opacity = 1; const int Ms = 420; DoubleAnimation To(double from, double to, IEasingFunction how) => new(from, to, TimeSpan.FromMilliseconds(Ms)) { EasingFunction = how }; var grow = To(ChipView.PaperWide / Wide, 1, new BackEase { Amplitude = 0.12, EasingMode = EasingMode.EaseOut }); grow.Completed += (_, _) => { if (!leaving) Cut(); };
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, grow.Clone()); zoom.BeginAnimation(ScaleTransform.ScaleXProperty, grow); turn.BeginAnimation(RotateTransform.AngleProperty, To(-6, 0, new BackEase { Amplitude = 0.25, EasingMode = EasingMode.EaseOut }));
            var out_ = new CubicEase { EasingMode = EasingMode.EaseOut }; slide.BeginAnimation(TranslateTransform.XProperty, To((target.X - cx) / scale, 0, out_)); slide.BeginAnimation(TranslateTransform.YProperty, To((target.Y - cy) / scale, 0, out_)); return;
        }
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) zoom.BeginAnimation(p, Look.Ease(1, 380, from: from)); slide.BeginAnimation(TranslateTransform.YProperty, Look.Ease(0, 380, from: toChip ? (target.Y - cy) / scale * 0.55 : 18)); if (toChip) slide.BeginAnimation(TranslateTransform.XProperty, Look.Ease(0, 380, from: (target.X - cx) / scale * 0.55));
    }

    Action launch; bool painted;
    /// <summary>There and painted, but unseen until it is launched.</summary>
    void Behind() { if (IsVisible) return; Cloak(true); Show(); stage.Prepare(); Painted(() => { painted = true; launch?.Invoke(); }); }
    /// <summary>The pointer is on the pocket and may stay there: then it comes out at once.</summary>
    public void Wait(Home home, IReadOnlyList<Native.RECT> others) { if (!Stage.Works || !Look.Animate) return; Pulled = true; Settle(home, FloatCorner.NearChip, others); SetGhost(true); Behind(); }
    /// <summary>It was not needed after all.</summary>
    public void Discard() { if (launched) return; leaving = true; Finish(); }

    /// <summary>Windows itself carries it, around the middle of its picture.</summary>
    bool Fly(Way size, Way seen, Way lean = default, Way x = default, Way y = default, Action then = null, bool ghost = true) => stage.Go(cx - window.Left, cy - window.Top, size, seen, lean, x, y, ghost, then ?? stage.Back);

    void Live(TimeSpan t) { left = t; if (capturing) t += TimeSpan.FromSeconds(20); endsAt = DateTime.UtcNow + t; life.Stop(); life.Interval = t; life.Start(); }

    /// <summary>The next capture is being framed, which often takes longer than a card stays: this one waits to be joined, but not for ever.</summary>
    public void Await(bool on)
    {
        if (capturing == on || leaving) return; var least = TimeSpan.FromSeconds(3); if (on && life.IsEnabled) left = endsAt - DateTime.UtcNow; if (left < least) left = least;
        capturing = on; if (life.IsEnabled) Live(left);
    }

    public void Hover(bool on)
    {
        if (leaving || inside == on) return;
        inside = on; if (on) { if (!capturing) left = endsAt - DateTime.UtcNow; life.Stop(); } else if (!dragging && !Lingers) Live(left > TimeSpan.FromSeconds(1.8) ? left : TimeSpan.FromSeconds(1.8)); // time to come back
        mat.IsHitTestVisible = on; mat.BeginAnimation(OpacityProperty, Look.Ease(on ? 1 : 0, on ? 90 : 160)); Get<Shade>("Glow").BeginAnimation(OpacityProperty, Look.Ease(on ? 0 : 1, 160)); Get<Grid>("Band").BeginAnimation(OpacityProperty, Look.Ease(on ? 1 : 0, on ? 140 : 90, after: on ? 70 : 0));
        Thickness none = new(0), open = new(-Mat, -Mat, -Mat, -Band); mat.BeginAnimation(MarginProperty, new ThicknessAnimation(on ? none : open, on ? open : none, TimeSpan.FromMilliseconds(Look.Animate ? (on ? 240 : 170) : 0)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
    }

    public void Done(string text, bool ok)
    {
        if (leaving) return; Hover(true); life.Stop(); saying = true;
        Get<TextBlock>("Said").Text = text; Get<TextBlock>("SaidPath").Text = !ok ? "" : Items.Count > 1 ? "Ready to paste" : Names.Fit(Items[0].Path, s => Look.Text(s, 11, Brushes.Black, 1).Width, 196); Get<Grid>("Mark").Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        void Swap(bool said) { Get<StackPanel>("Acts").Visibility = Get<StackPanel>("Ends").Visibility = said ? Visibility.Collapsed : Visibility.Visible; Get<Grid>("Done").Visibility = said ? Visibility.Visible : Visibility.Collapsed; }
        Swap(true); foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) ((ScaleTransform)Get<Grid>("Mark").RenderTransform).BeginAnimation(p, new DoubleAnimation(0.5, 1, TimeSpan.FromMilliseconds(Look.Animate ? 260 : 0)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } });
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ok ? 900 : 2200) }; t.Tick += (_, _) => { t.Stop(); saying = false; near = DateTime.UtcNow; if (ok && !Kept) Leave(true); else { Swap(false); if (!card.IsMouseOver) Hover(false); } }; t.Start();
    }

    void StartDrag()
    {
        dragging = true; life.Stop(); bool hidden = false, ok = false; var from = Card;
        try { ok = core.Drag(Handle, Out, scale, p => { if (hidden || from.Contains(p)) return; hidden = true; SetGhost(true); card.BeginAnimation(OpacityProperty, Look.Ease(0, 90)); }, Items); }
        finally { dragging = false; }
        if (ok && !Kept) { Finish(); return; }
        // Not dropped anywhere: the card comes back where it was.
        SetGhost(false); if (hidden) card.BeginAnimation(OpacityProperty, Look.Ease(1, 160)); Hover(false); near = DateTime.UtcNow; if (!Kept && !Lingers) Live(TimeSpan.FromSeconds(3));
    }

    /// <summary>The picture grows out of the card, which leaves it the place unless it was asked to stay.</summary>
    void Mark() { if (leaving) return; core.Spot(Items[0], Card.Centre, picture, shown); if (!Kept) Leave(false); }
    readonly BitmapSource shown;

    /// <summary>The menu of its files, the same as on the wall. The card waits under it.</summary>
    void Ask()
    {
        if (leaving || dragging) return; var all = Out; void Off() { if (!Kept) Leave(false); }
        menu = Menus.Of(core, all, false, () => core.Copy(all, Done), style => core.CopyPath(all, style, Done), () => core.CopyText(all, (said, ok) => { if (leaving) core.Tell(said, 2.2); else Done(said, ok); }), () => { core.OpenFile(all[0]); Off(); }, () => { core.Reveal(all[0]); Off(); },
            on => { foreach (var i in all) core.Store.SetPinned(i, on); Done(on ? "Pinned" : "Unpinned", true); },
            () => { core.Store.Remove(all); core.AfterRemove(); Leave(false); core.Tell("Removed from the list", 2.2); }, () => { var said = core.Recycle(all); if (all.Any(i => i.Exists)) Done(said, false); else { Leave(false); core.Tell(said, 2.2); } }, Mark);
        Hover(true); life.Stop(); menu.PlacementTarget = this; core.Show(menu, () => { near = DateTime.UtcNow; calm.Start(); });
    }

    /// <summary>Flies into the chip, or simply fades when it was dismissed.</summary>
    public void Leave(bool home)
    {
        if (leaving) return;
        leaving = true; life.Stop(); calm.Stop(); feel.Stop(); SetGhost(true);
        // Not even out yet: nobody saw it. Turned away on its way in, it goes on from where it is.
        if (!launched) { Finish(); return; }
        if (Look.Animate && Stage.Works && IsVisible)
        {
            var at = stage.On ? stage.Now : Pose.Rest; if (inside) mat.BeginAnimation(OpacityProperty, Look.Ease(0, 90)); const int Trip = 340;
            // Sideways slows down while downwards speeds up: together they draw a curve into the chip.
            if (home && toChip ? Fly(new(at.Size, ChipView.PaperWide / Wide, Trip, Way.Both), new(at.Seen, 0, 40, t => t, Trip - 30), new(at.Lean, 0, Trip), new(at.X, target.X - cx, Trip, Way.Both), new(at.Y, target.Y - cy - 13 * scale, Trip, Way.Leave), Finish) && Told(Trip - 40)
                : Fly(new(at.Size, at.Size * 0.965, home ? 240 : 130, Way.Slow), new(at.Seen, 0, home ? 220 : 110, Way.Slow), new(at.Lean, at.Lean, 0), new(at.X, at.X, 0), new(at.Y, at.Y, 0), Finish)) return;
        }
        mat.BeginAnimation(OpacityProperty, Look.Ease(0, 90));
        if (!home || !toChip || !Look.Animate)
        {
            var fade = Look.Ease(0, home ? 220 : 130, true); fade.Completed += (_, _) => Finish(); card.BeginAnimation(OpacityProperty, fade); foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) zoom.BeginAnimation(p, Look.Ease(0.96, 130, true)); return;
        }
        const int Ms = 340; view.Clip = null; card.RenderTransformOrigin = new Point(0.5, 0.5);
        // Sideways slows down while downwards speeds up: together they draw a curve into the chip.
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation((target.X - cx) / scale, TimeSpan.FromMilliseconds(Ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } }); slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation((target.Y - cy) / scale, TimeSpan.FromMilliseconds(Ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) zoom.BeginAnimation(p, new DoubleAnimation(ChipView.PaperWide / Wide, TimeSpan.FromMilliseconds(Ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        var end = new DoubleAnimation(0, TimeSpan.FromMilliseconds(90)) { BeginTime = TimeSpan.FromMilliseconds(Ms - 70) }; end.Completed += (_, _) => Finish(); card.BeginAnimation(OpacityProperty, end);
    }

    // ---- the end

    void Finish() { if (finished) return; finished = true; life.Stop(); calm.Stop(); feel.Stop(); Close(); stage.Close(); Report(); }
    bool reported; void Report() { if (reported) return; reported = true; Gone?.Invoke(this); }
    /// <summary>The pocket takes it back a little before it is quite there: one movement flows into the other.</summary>
    bool Told(int after) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(after) }; t.Tick += (_, _) => { t.Stop(); Report(); }; t.Start(); return true; }
}
