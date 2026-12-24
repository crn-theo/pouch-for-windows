using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>
/// The wall of pictures and covers. It fills from the bottom right corner, next to the chip and the pointer:
/// the newest item is large and comes first, time runs to the left, then up.
/// </summary>
sealed class Wall : Panel
{
    public const double CellWide = 128, Step = 110, Note = 24, Gap = 8, Pad = 10, Foot = 60, Peek = 50;

    /// <summary>A place on the wall, in cells: column from the left, row from the bottom.</summary>
    public readonly record struct Cell(int Left, int Row, int Wide, int High);

    /// <summary>
    /// Three columns, whatever the number of items. "aspects" are widths over heights, 0 for a file.
    /// Very wide pictures take two cells. At the end a file takes what is left of its row, a picture never does: stretched to a strip it shows nothing. The row then stops where time does, like the last line of a page.
    /// </summary>
    public static List<Cell> Lay(IReadOnlyList<double> aspects, out int rows)
    {
        var n = aspects.Count; var cells = new List<Cell>(); rows = n == 0 ? 0 : 2;
        if (n == 0) return cells;
        cells.Add(n == 1 ? new(0, 0, 3, 2) : new(1, 0, 2, 2));
        if (n == 2) cells.Add(new(0, 0, 1, 2));
        if (n > 2) { cells.Add(new(0, 0, 1, 1)); cells.Add(new(0, 1, 1, 1)); }
        int row = 2, free = 3;
        for (var i = 3; i < n; i++)
        {
            bool wide = aspects[i] >= 2.6; var left = n - i;
            var file = aspects[i] == 0;
            var w = left == 1 && file ? free : left == 2 && free == 3 && file && aspects[i + 1] is > 0 and < 2.6 || wide && free >= 2 ? 2 : 1;
            cells.Add(new(free - w, row, w, 1)); free -= w; rows = row + 1;
            if (free == 0) { free = 3; row++; }
        }
        return cells;
    }

    readonly Dictionary<Item, Tile> tiles = new();
    List<Item> items = new(); List<Cell> cells = new(); int rows;

    public Wall() { ClipToBounds = false; Background = Brushes.Transparent; Focusable = false; RenderTransform = Shift; }

    public IReadOnlyList<Item> Items => items;
    public int Rows => rows;

    // ---- what is shown

    /// <summary>Shows these items, newest first. What stays slides to its new place.</summary>
    public void Show(IReadOnlyList<Item> now, bool animate)
    {
        var old = items.Zip(cells, (i, c) => (i, c)).ToDictionary(x => x.i, x => x.c); items = now.ToList(); cells = Lay(items.Select(Aspect).ToList(), out rows);
        if (under != null && !items.Contains(under)) Point(null, false);
        var place = 0; foreach (var i in items) if (tiles.TryGetValue(i, out var t) && old.TryGetValue(i, out var from)) { var to = cells[place++]; if (animate && Look.Animate && from != to) t.Travel(from, to); } else place++;
        // Only when it has to: setting it stops a scroll that is on its way.
        if (goal > MaxOffset || at > MaxOffset) Offset = Math.Min(at, MaxOffset); Realize(); InvalidateArrange();
    }

    bool reconsidering;
    void Reconsider()
    {
        if (reconsidering) return; reconsidering = true;
        Dispatcher.BeginInvoke(new Action(() => { reconsidering = false; if (!Lay(items.Select(Aspect).ToList(), out _).SequenceEqual(cells)) { Show(items, true); Placed?.Invoke(); } }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>A picture that was not measured yet counts as a square one.</summary>
    static double Aspect(Item i) => !FileKinds.IsPicture(i.Path) ? 0 : i.PixelWide > 0 ? (double)i.PixelWide / Math.Max(1, i.PixelHigh) : 1;

    // ---- scrolling: 0 shows the newest, more goes back in time

    /// <summary>The whole wall slides as one, without laying anything out again. What lies on the pictures wears the same.</summary>
    public readonly TranslateTransform Shift = new();
    double at, goal, speed, give, giving; bool fine; TimeSpan last;

    /// <summary>Where it is. Setting it puts it there at once.</summary>
    public double Offset { get => at; set { Halt(); at = goal = value; Slide(); } }
    /// <summary>On its way somewhere.</summary>
    public bool Rolling { get; private set; }
    /// <summary>"Scrolled" at each step, "Rested" once it has arrived, "Placed" when the pictures themselves changed places.</summary>
    public event Action Scrolled, Rested, Placed;

    /// <summary>The height being laid out: during a layout, ActualHeight is still the previous one.</summary>
    double tall;
    double View => Math.Max(0, tall - Foot);
    double Tall => rows * Step + Pad - 2;
    public double MaxOffset => Math.Max(0, Tall - View);

    /// <summary>"touch" is for fingers on a touchpad: many small steps, that the wall follows instead of gliding after them.</summary>
    public void ScrollBy(double by, bool touch = false) { Head(goal + by); fine = touch; }
    public void ScrollTo(double to) { Head(Math.Max(0, Math.Min(MaxOffset, to))); fine = false; }

    void Head(double to)
    {
        goal = Math.Max(0, Math.Min(MaxOffset, to)); if (!Look.Animate || MaxOffset <= 0) { if (at != goal) Offset = goal; return; }
        // Pushed further than its end, it gives a little, then comes back.
        giving += (to - goal) * 4.8 * Math.Max(0, 1 - Math.Abs(give) / 44);
        if (Rolling || at == goal && giving == 0) return; Rolling = true; last = TimeSpan.MinValue; CompositionTarget.Rendering += Roll;
    }

    void Roll(object s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime; if (now == last) return; var t = last == TimeSpan.MinValue ? 1 / 60.0 : Math.Min(0.05, (now - last).TotalSeconds); last = now; Go(t);
    }

    /// <summary>What happens to it in that many seconds.</summary>
    void Go(double t)
    {
        var was = at;
        // Fingers are on the pad: only their trembling is taken out. After a wheel it is a spring, that keeps its speed when the goal moves on, so that one notch flows into the next.
        if (fine) { at += (goal - at) * (1 - Math.Exp(-38 * t)); speed = (at - was) / t; } else { var far = at - goal; Spring(ref far, ref speed, 17, t); at = goal + far; }
        Spring(ref give, ref giving, 14, t);
        if (Math.Abs(at - goal) < 0.3 && Math.Abs(speed) < 12 && Math.Abs(give) < 0.3 && Math.Abs(giving) < 12) { Halt(); at = goal; Slide(); Rested?.Invoke(); } else Slide();
    }
    /// <summary>Pulled back to 0 as fast as can be without ever swinging past it.</summary>
    static void Spring(ref double far, ref double speed, double k, double t) { double pull = (speed + k * far) * t, fade = Math.Exp(-k * t); far = (far + pull) * fade; speed = (speed - k * pull) * fade; }
    void Halt() { speed = give = giving = 0; if (!Rolling) return; Rolling = false; CompositionTarget.Rendering -= Roll; }
    /// <summary>A hand on it stops it where it is.</summary>
    public void Hold() { if (Rolling) Offset = Math.Round(at); }

    /// <summary>By whole pixels, so that words stay sharp on the way.</summary>
    void Slide() { var k = VisualTreeHelper.GetDpi(this).PixelsPerDip; Shift.Y = Math.Round((at + give) * k) / k; Realize(); Scrolled?.Invoke(); if (again) { again = false; Placed?.Invoke(); } }
    /// <summary>What the buttons lie on has been made anew, and does not know it.</summary>
    bool again;

    void Reveal(Item i)
    {
        var n = items.IndexOf(i); if (n < 0) return; var c = cells[n]; double low = c.Row * Step, high = (c.Row + c.High) * Step + Pad;
        if (low < goal) ScrollTo(low); else if (high > goal + View) ScrollTo(high - View);
    }

    int touchedAt; bool touched;
    /// <summary>A wheel moves by whole notches, a touchpad by small steps, even if one of them happens to be a whole notch.</summary>
    public void Wheel(int delta, int when)
    {
        if (delta % 120 != 0) { touchedAt = when; touched = true; } var touch = touched && when - touchedAt < 400; if (touch) touchedAt = when;
        var lines = SystemParameters.WheelScrollLines; ScrollBy(delta / 120.0 * (lines < 0 ? View - Step : Step * Math.Max(1, lines) / 3.0), touch);
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { Wheel(e.Delta, e.Timestamp); e.Handled = true; }

    // ---- only what is near the visible part exists

    /// <summary>In the coordinates of the wall itself, which slides.</summary>
    Rect Place(Cell c) => new(Pad + c.Left * (CellWide + Gap), tall - Foot + 2 - (c.Row + c.High) * Step, c.Wide * (CellWide + Gap) - Gap, c.High * Step);

    (int Low, int High, List<Cell> Of, double Tall) span; bool more;
    void Realize()
    {
        if (tall < 1) return;
        // Nothing to do until another row comes near. On the way somewhere it looks further ahead, and makes what is not in sight yet one at a time: a whole row at once would cost a picture.
        int first = (int)Math.Floor((at - Foot + 2) / Step), last = (int)Math.Floor((tall - Foot + 2 + at) / Step), low = first - (goal < at ? 4 : 2), high = last + (goal > at ? 4 : 2); if (!more && span == (low, high, cells, tall)) return; span = (low, high, cells, tall); more = false; var spare = Rolling ? 1 : int.MaxValue;
        var need = new HashSet<Item>(); for (var n = 0; n < items.Count; n++) if (cells[n].Row + cells[n].High > low && cells[n].Row <= high) need.Add(items[n]);
        foreach (var gone in tiles.Keys.Where(k => !need.Contains(k)).ToList()) { Children.Remove(tiles[gone]); tiles.Remove(gone); gone.PassThumb(); }
        for (var k = 0; k < items.Count; k++)
        {
            // The closest first.
            var n = goal < at ? items.Count - 1 - k : k; if (!need.Contains(items[n])) continue;
            if (!tiles.TryGetValue(items[n], out var t))
            {
                if ((cells[n].Row > last || cells[n].Row + cells[n].High <= first) && spare-- <= 0) { more = true; continue; }
                var made = tiles[items[n]] = t = new Tile(items[n]); t.Measured += Reconsider; t.Pictured += () => { if (made.Item == (under ?? items.FirstOrDefault())) Placed?.Invoke(); }; Children.Add(t); t.CacheMode = Print(); again |= items[n] == (under ?? items[0]); t.Order = picked.IndexOf(items[n]) + 1; if (items[n] == under) t.Lift(true);
            }
            t.Large = cells[n].High > 1;
        }
        Thin(90);
    }

    /// <summary>
    /// Each tile is kept painted, at the very size it has on screen: sliding the wall then only moves pictures, instead of scaling every one of them each time.
    /// Off for whoever looks at it from closer than a screen does.
    /// </summary>
    public static bool Prints = true;
    BitmapCache print; BitmapCache Print() { if (!Prints) return null; var k = VisualTreeHelper.GetDpi(this).PixelsPerDip; if (print?.RenderAtScale != k) { print = new BitmapCache(k) { SnapsToDevicePixels = true }; print.Freeze(); } return print; }
    protected override void OnDpiChanged(DpiScale was, DpiScale now) { base.OnDpiChanged(was, now); foreach (var t in tiles.Values) t.CacheMode = Print(); }

    /// <summary>A long way back in time must not fill the memory: only the pictures closest to what is shown are kept.</summary>
    void Thin(int keep)
    {
        var held = Enumerable.Range(0, items.Count).Where(n => items[n].Thumb != null).ToList(); if (held.Count < keep + 30) return; var middle = (Offset + View / 2) / Step;
        foreach (var n in held.OrderBy(n => Math.Abs(cells[n].Row - middle)).Skip(keep)) if (!tiles.ContainsKey(items[n]) && !picked.Contains(items[n])) items[n].DropThumb();
    }

    protected override Size MeasureOverride(Size s)
    {
        for (var n = 0; n < items.Count; n++) if (tiles.TryGetValue(items[n], out var t)) { var c = cells[n]; t.Measure(new Size(c.Wide * (CellWide + Gap) - Gap, c.High * Step)); }
        return new Size(double.IsInfinity(s.Width) ? 420 : s.Width, double.IsInfinity(s.Height) ? Tall + Foot : s.Height);
    }

    protected override Size ArrangeOverride(Size s)
    {
        if (tall != s.Height)
        {
            // A wall that got shorter may have nothing left where it was scrolled to.
            tall = s.Height; if (goal > MaxOffset || at > MaxOffset) { var end = Math.Min(goal, MaxOffset); Dispatcher.BeginInvoke(new Action(() => Offset = Math.Min(end, MaxOffset)), System.Windows.Threading.DispatcherPriority.Loaded); }
            Realize(); foreach (var t in tiles.Values) if (!t.IsMeasureValid) { var c = cells[items.IndexOf(t.Item)]; t.Measure(new Size(c.Wide * (CellWide + Gap) - Gap, c.High * Step)); }
        }
        for (var n = 0; n < items.Count; n++) if (tiles.TryGetValue(items[n], out var t)) t.Arrange(Place(cells[n]));
        return s;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); Placed?.Invoke(); }

    // ---- the item under the pointer or the keyboard, and the picked ones

    Item under; readonly List<Item> picked = new(); Item anchor;
    /// <summary>The item the next gesture is about. Null when nothing is pointed at.</summary>
    public Item Under => under;
    public bool ByKeyboard { get; private set; }
    public event Action UnderChanged, PickedChanged;
    /// <summary>In the order they were picked: the order they will be pasted in.</summary>
    public IReadOnlyList<Item> Picked => picked;

    public void Point(Item i, bool byKeyboard)
    {
        if (under == i) { ByKeyboard = byKeyboard; return; }
        if (under != null && tiles.TryGetValue(under, out var old)) { old.Lift(false); SetZIndex(old, 0); }
        under = i; ByKeyboard = byKeyboard;
        if (i != null) { if (byKeyboard && tall > 0) { Reveal(i); UpdateLayout(); } if (tiles.TryGetValue(i, out var t)) { t.Lift(true); SetZIndex(t, 1); } }
        UnderChanged?.Invoke();
    }

    /// <summary>Where the picture of an item is, seen from the panel. "atRest" is where it will be once the scrolling has stopped.</summary>
    public Rect RectOf(Item i, bool atRest = false) { var r = SpotOf(i); if (!r.IsEmpty) r.Y += atRest ? goal : at; return r; }
    /// <summary>The same on the wall itself, for what slides with it.</summary>
    public Rect SpotOf(Item i) { var n = i == null ? -1 : items.IndexOf(i); if (n < 0) return Rect.Empty; var r = Place(cells[n]); r.Height -= Note; return r; }

    public Tile TileOf(Item i) => i != null && tiles.TryGetValue(i, out var t) ? t : null;
    public static Item ItemAt(object source) { for (var d = source as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d)) if (d is Tile t) return t.Item; return null; }

    void Renumber() { foreach (var t in tiles.Values) t.Order = picked.IndexOf(t.Item) + 1; PickedChanged?.Invoke(); }
    public void Toggle(Item i) { if (!picked.Remove(i)) picked.Add(i); anchor = i; Renumber(); }
    /// <summary>These left the list for good.</summary>
    public void Unpick(Func<Item, bool> gone) { if (picked.RemoveAll(p => gone(p)) > 0) Renumber(); }
    public void Clear() { anchor = null; if (picked.Count == 0) return; picked.Clear(); Renumber(); }
    public void PickAll() { picked.Clear(); InTime(items); Renumber(); }
    /// <summary>Several at once are picked the oldest first: the steps of something are pasted in the order they were made.</summary>
    void InTime(IEnumerable<Item> some) => picked.AddRange(some.Reverse().OrderBy(i => i.When));

    /// <summary>From the last item picked or pointed at up to this one.</summary>
    public void PickTo(Item i)
    {
        int a = items.IndexOf(anchor ?? under ?? items[0]), b = items.IndexOf(i); if (a < 0) a = b; var from = items[a]; picked.Clear();
        InTime(items.Skip(Math.Min(a, b)).Take(Math.Abs(a - b) + 1));
        anchor = from; Renumber();
    }

    /// <summary>Moves with the arrow keys to the closest neighbour in that direction.</summary>
    public Item Next(Key key)
    {
        if (items.Count == 0) return null;
        var n = items.IndexOf(under ?? items[0]); if (under == null || n < 0) return items[0];
        if (key == Key.Home) return items[items.Count - 1]; if (key == Key.End) return items[0];
        // The last row may stop short: what lies further left is then in the row below, and newer.
        if (key == Key.Left && n == items.Count - 1) return under;
        var c = cells[n]; double x = c.Left + c.Wide / 2.0, y = c.Row + c.High / 2.0; Item best = null; var least = double.MaxValue;
        for (var k = 0; k < items.Count; k++)
        {
            var o = cells[k]; if (k == n) continue;
            var ok = key switch { Key.Left => o.Left + o.Wide <= c.Left, Key.Right => o.Left >= c.Left + c.Wide, Key.Up => o.Row >= c.Row + c.High, _ => o.Row + o.High <= c.Row }; if (!ok) continue;
            double dx = Math.Abs(o.Left + o.Wide / 2.0 - x), dy = Math.Abs(o.Row + o.High / 2.0 - y); var across = key is Key.Left or Key.Right;
            // Straight ahead counts more than close by.
            var d = across ? dx + dy * 3 : dy + dx * 2.2; if (d < least - 0.001) { least = d; best = items[k]; }
        }
        return best ?? (key is Key.Left or Key.Up ? n + 1 < items.Count && key == Key.Left ? items[n + 1] : under : key == Key.Right && n > 0 ? items[n - 1] : under);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}

/// <summary>One item on the wall: its picture or its cover, and a short line under it.</summary>
sealed class Tile : Grid
{
    readonly Face face; readonly NoteLine note; readonly Shade shade = new() { Lift = "tile", Radius = Face.Round, Opacity = 0, Visibility = Visibility.Collapsed };
    readonly ScaleTransform zoom = new(1, 1); readonly TranslateTransform slide = new();
    public Item Item { get; }

    /// <summary>The size of the picture is known now, and the picture itself is there.</summary>
    public event Action Measured, Pictured;

    public Tile(Item item)
    {
        // Moved by whole pixels, it needs no smoothing. What is in it asks for its own.
        Item = item; Background = Brushes.Transparent; RenderTransform = slide; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor); RowDefinitions.Add(new RowDefinition()); RowDefinitions.Add(new RowDefinition { Height = new GridLength(Wall.Note) });
        var up = new Grid { RenderTransform = zoom, RenderTransformOrigin = new Point(0.5, 0.5) }; face = new Face(item); up.Children.Add(shade); up.Children.Add(face); Children.Add(up); note = new NoteLine(item); SetRow(note, 1); Children.Add(note);
        var wide = item.PixelWide; item.NeedThumb(whileSeen: true);
        // A quiet shape holds the place of a picture that is still being read, then the picture fades in over it.
        var wait = item.Waiting ? new Plate { Radius = Face.Round } : null; if (wait != null) { wait.SetResourceReference(Plate.FillProperty, "Fill"); up.Children.Insert(1, wait); }
        PropertyChangedEventManager.AddHandler(item, arrived = (_, _) =>
        {
            // On a wall that slides it is simply there: painted once and not ten times, and mostly before it comes into sight.
            if (wait is { } w && !item.Waiting) { wait = null; if (VisualTreeHelper.GetParent(this) is Wall { Rolling: true }) up.Children.Remove(w); else { var come = Look.Ease(1, 180, from: 0); come.Completed += (_, _) => up.Children.Remove(w); face.BeginAnimation(OpacityProperty, come); } }
            if (item.PixelWide != wide) { wide = item.PixelWide; Measured?.Invoke(); } Pictured?.Invoke();
        }, nameof(Item.Thumb));
        // The page of a PDF comes late too, and its buttons stand elsewhere than on a bare cover.
        PropertyChangedEventManager.AddHandler(item, turned = (_, _) => Pictured?.Invoke(), nameof(Item.Page));
    }
    readonly EventHandler<PropertyChangedEventArgs> arrived, turned;

    public bool Large { set => face.Large = value; }
    /// <summary>True while "Copy path" lies on it.</summary>
    public bool Covered { set => face.Covered = value; }
    /// <summary>1 for the first item picked, 0 when it is not picked.</summary>
    public int Order { set { face.Order = value; } }
    public Rect PictureOn(Visual v) => face.TransformToAncestor(v).TransformBounds(new Rect(0, 0, face.ActualWidth, face.ActualHeight));
    public void Say(string text) => note.Say(text);

    bool pressed;
    // Under the pointer it only throws a shadow: a name that grows moves away from its buttons and blurs. A large picture gives way by the same few pixels as a small one.
    void Zoom(int ms) { var to = pressed ? 1 - 4 / Math.Max(128, ActualWidth) : 1; foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) zoom.BeginAnimation(p, Look.Ease(to, ms)); }

    /// <summary>It gives way under the finger.</summary>
    public void Press(bool on) { if (pressed == on) return; pressed = on; Zoom(on ? 70 : 200); }

    public void Lift(bool on)
    {
        pressed = false; Zoom(160);
        // Not there at all while it is not seen: what is painted is smaller by as much.
        lifted = on; if (on) shade.Visibility = Visibility.Visible; var a = Look.Ease(on ? 1 : 0, on ? 160 : 140); if (!on) a.Completed += (_, _) => { if (!lifted) shade.Visibility = Visibility.Collapsed; }; shade.BeginAnimation(OpacityProperty, a);
    }
    bool lifted;

    /// <summary>Slides from an old place, or fades in when its size changed.</summary>
    public void Travel(Wall.Cell from, Wall.Cell to)
    {
        if (from.Wide != to.Wide || from.High != to.High) { BeginAnimation(OpacityProperty, Look.Ease(1, 220, from: 0)); return; }
        slide.BeginAnimation(TranslateTransform.XProperty, Look.Ease(0, 260, from: (from.Left - to.Left) * (Wall.CellWide + Wall.Gap))); slide.BeginAnimation(TranslateTransform.YProperty, Look.Ease(0, 260, from: (to.Row - from.Row) * Wall.Step));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    sealed class Peer : FrameworkElementAutomationPeer
    {
        public Peer(Tile t) : base(t) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
        protected override string GetNameCore() { var i = ((Tile)Owner).Item; return i.Title + ", " + i.Detail; }
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}

/// <summary>The picture itself, or the cover of a file: its name set like the title of a book.</summary>
sealed class Face : FrameworkElement
{
    public const double Round = 18;
    readonly Item item; bool large, asked; int order; BitmapSource big; Rect bigPart;
    public double Corner = Round;
    /// <summary>Hands over a picture that is already in memory, with the part of it to show.</summary>
    public void Give(BitmapSource picture, Rect part) { big = picture; bigPart = part; asked = given = true; }
    bool given;

    public Face(Item item) { this.item = item; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); PropertyChangedEventManager.AddHandler(item, OnItem, ""); }
    void OnItem(object s, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(Item.Thumb) or nameof(Item.HasPicture) or nameof(Item.Title) or nameof(Item.Available) or nameof(Item.Sheet) or nameof(Item.Page)) { if (e.PropertyName == nameof(Item.Thumb) && !given) { big = null; asked = false; } InvalidateVisual(); } }

    public bool Large { set { if (large == value) return; large = value; InvalidateVisual(); } }
    public int Order { set { if (order == value) return; order = value; InvalidateVisual(); } }
    public bool Covered { set { if (covered == value) return; covered = value; if (!item.HasPicture) InvalidateVisual(); } }
    bool covered;

    protected override void OnRender(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, w = ActualWidth, h = ActualHeight; if (w < 8 || h < 8) return;
        var r = new Rect(0, 0, w, h); var round = Corner; if (!item.Available) dc.PushOpacity(0.4);
        // A picked item steps back inside its ring. The ring has a ground of its own, so that no shadow shows through.
        if (order > 0) { dc.DrawGeometry(Look.Get("Ground"), null, Shapes.Soft(r, round)); Mini.Edge(dc, r, round, dpi, "Ink", 2.5); r.Inflate(-5, -5); round -= 5; }
        if (given) { var a = (double)big.PixelWidth / big.PixelHeight; if (a > 2.6) Mini.Banner(dc, big, a, r, round, dpi); else Mini.Picture(dc, big, bigPart, r, round, dpi); }
        else if (item.HasPicture && item.Thumb is BitmapSource small)
        {
            if (large) NeedBig(dpi, w / h); var a = item.PixelHigh > 0 ? (double)item.PixelWide / item.PixelHigh : 0;
            if (a > 2.6) Mini.Banner(dc, large && big != null ? big : small, a, r, round, dpi);
            else if (large && big != null) Mini.Picture(dc, big, bigPart, r, round, dpi); else Mini.Picture(dc, small, item.Focus, r, round, dpi);
        }
        else if (!item.Waiting) Covers.Draw(dc, item, r, round, dpi, large, covered);
        if (order > 0)
        {
            // Where the ring was that picked it.
            var c = Covers.Corner(item, r) - new Vector(14, 14) ?? new Point(r.Right - 14, r.Bottom - (item.HasPicture ? 14 : 18)); dc.DrawEllipse(Look.Get("Ink"), new Pen(Look.Get("Paper"), 2), c, 12, 12);
            var t = Look.Text(order.ToString(), 12, Look.Get("OnInk"), dpi, true); dc.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2));
        }
        if (!item.Available) dc.Pop();
    }

    /// <summary>The large place deserves more pixels than the small picture has, and a closer look when most of the capture is empty.</summary>
    void NeedBig(double dpi, double ratio)
    {
        if (asked) return;
        asked = true; Pictures.LoadLarge(item.Path, (int)(350 * dpi), ratio, Dispatcher, (image, part) => { if (image == null) return; big = image; bigPart = part; InvalidateVisual(); });
    }
}

/// <summary>The line under a picture: when it came, then for a moment what was just done with it.</summary>
sealed class NoteLine : FrameworkElement
{
    readonly Item item; string said;
    public NoteLine(Item item) { this.item = item; IsHitTestVisible = false; PropertyChangedEventManager.AddHandler(item, OnItem, ""); }
    void OnItem(object s, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(Item.Detail) or nameof(Item.Pinned)) InvalidateVisual(); }
    public void Say(string text) { said = text; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, x = 12; const double Y = 2;
        if (said != null) { Shapes.DrawIcon(dc, "tick", new Rect(x - 2, Y, 14, 14), Look.Get("Ink"), 2.2); dc.DrawText(Look.Text(said, 11, Look.Get("Ink"), dpi, true), new Point(x + 14, Y)); return; }
        if (item.Pinned) { Shapes.DrawIcon(dc, "pin", new Rect(x - 2, Y, 13, 13), Look.Get("Ink"), 1.8); x += 13; }
        var t = Look.Text(item.When == default ? "" : Text.Short(item.When, DateTime.UtcNow), 11, Look.Get("Muted"), dpi); t.MaxTextWidth = Math.Max(20, ActualWidth - x); t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis; dc.DrawText(t, new Point(x, Y));
    }
}
