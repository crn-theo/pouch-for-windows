using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pouch;

/// <summary>The switch: a pill and its knob. It slides when it is switched, and is simply there when it is built.</summary>
public sealed class Knob : FrameworkElement
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.Register("On", typeof(bool?), typeof(Knob), new FrameworkPropertyMetadata((bool?)false, (d, _) => ((Knob)d).Move()));
    static readonly DependencyProperty AtProperty = DependencyProperty.Register("At", typeof(double), typeof(Knob), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool? On { get => (bool?)GetValue(OnProperty); set => SetValue(OnProperty, value); }
    void Move() { var to = On == true ? 1.0 : 0; if (IsLoaded) BeginAnimation(AtProperty, Look.Ease(to, 200)); else { BeginAnimation(AtProperty, null); SetValue(AtProperty, to); } }

    /// <summary>Goes on from where another one was: the page is built again at every change, and the switch that was just pressed must still slide.</summary>
    public void From(Knob was) { var at = (double)was.GetValue(AtProperty); if (at != (On == true ? 1.0 : 0)) BeginAnimation(AtProperty, Look.Ease(On == true ? 1 : 0, 200, from: at)); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, at = (double)GetValue(AtProperty); if (w < 10 || h < 10) return;
        var pill = Shapes.Soft(new Rect(0, 0, w, h), h / 2); dc.DrawGeometry(Look.Get("Track"), null, pill); dc.PushOpacity(at); dc.DrawGeometry(Look.Get("Ink"), null, pill); dc.Pop();
        var r = new Rect(2 + (w - h) * at, 2, h - 4, h - 4); var c = new Point(r.X + r.Width / 2, h / 2); Shade.Draw(dc, r, r.Width / 2, "print", VisualTreeHelper.GetDpi(this).PixelsPerDip); dc.DrawEllipse(Look.HighContrast ? SystemColors.WindowBrush : Brushes.White, null, c, r.Width / 2, r.Width / 2);
        dc.PushOpacity(at); dc.DrawEllipse(Look.Get("OnInk"), null, c, r.Width / 2, r.Width / 2); dc.Pop();
    }
}

/// <summary>A button that unfolds something under it, and tells it to a screen reader.</summary>
sealed class Unfolder : Button
{
    readonly bool open; public Unfolder(bool open) => this.open = open;
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    sealed class Peer : ButtonAutomationPeer, IExpandCollapseProvider
    {
        readonly Unfolder b; public Peer(Unfolder b) : base(b) => this.b = b;
        public override object GetPattern(PatternInterface p) => p == PatternInterface.ExpandCollapse ? this : base.GetPattern(p);
        public ExpandCollapseState ExpandCollapseState => b.open ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
        // Later, like Invoke does: whoever asks must not wait for the page to be built again.
        void Press(bool from) { if (b.open == from) b.Dispatcher.BeginInvoke(new Action(() => b.RaiseEvent(new RoutedEventArgs(ClickEvent, b)))); }
        public void Expand() => Press(false); public void Collapse() => Press(true);
    }
}

/// <summary>One row with the line above it, or what a row unfolds. "Key" finds it again once the page is built anew.</summary>
sealed class Piece : StackPanel
{
    public string Key; public Grid Row; public FrameworkElement Under; public CheckBox Switch; public RotateTransform Arrow;
    static Knob Knob(Piece p) => p.Switch != null && VisualTreeHelper.GetChildrenCount(p.Switch) > 0 ? VisualTreeHelper.GetChild(p.Switch, 0) as Knob : null;

    /// <summary>Goes from what it was to what it is.</summary>
    public void From(Piece was)
    {
        double before = was.ActualHeight, after = ActualHeight; if (Knob(this) is { } k && Knob(was) is { } k0) k.From(k0);
        if (Arrow != null && was.Arrow != null && was.Arrow.Angle != Arrow.Angle) Arrow.BeginAnimation(RotateTransform.AngleProperty, Look.Ease(Arrow.Angle, 240, from: was.Arrow.Angle));
        if (Under != null && was.Under == null) Under.BeginAnimation(OpacityProperty, Look.Ease(1, 240, from: 0));
        if (Math.Abs(before - after) < 0.5) return;
        // A row that gets a second line grows around its words, anything else is uncovered.
        if (Row != null && was.Row != null && before >= was.Row.MinHeight) Row.BeginAnimation(MinHeightProperty, Look.Ease(Row.MinHeight, 240, from: before - (after - Row.ActualHeight))); else Glide(this, before, after);
    }

    /// <summary>Changes a height at the pace of the panel, then lets the content decide again.</summary>
    public static void Glide(FrameworkElement e, double from, double to, Action then = null)
    {
        var a = Look.Ease(to, 240, from: from); if (e is Piece) e.ClipToBounds = true;
        a.Completed += (_, _) => { if (e.Tag != a) return; e.Tag = null; e.BeginAnimation(HeightProperty, null); if (e is Piece) e.ClipToBounds = false; then?.Invoke(); };
        e.Tag = a; e.BeginAnimation(HeightProperty, a);
    }
}

/// <summary>A group of rows on a sheet of paper: what it is on the left, how it is on the right. The whole row reacts, not only the control.</summary>
sealed class RowGroup : Grid
{
    const double High = 46;
    readonly StackPanel rows = new() { Margin = new Thickness(0, 2, 0, 2) };

    public RowGroup() { var p = new Plate { Radius = 20 }; p.SetResourceReference(Plate.FillProperty, "Paper"); p.SetResourceReference(Plate.RimProperty, "Rim"); Children.Add(p); Children.Add(rows); Margin = new Thickness(0, 0, 0, 8); }

    static Style Of(string key) => (Style)Application.Current.Resources[key];
    static TextBlock Words(string text, string style, double size = 0) { var t = new TextBlock { Text = text, Style = Of(style) }; if (size > 0) t.FontSize = size; return t; }

    /// <summary>One row. "right" is shown at its end, "press" happens anywhere on it.</summary>
    Piece Row(string text, string under, FrameworkElement right, Action press, string key = null)
    {
        var p = new Piece { Key = key ?? text }; if (rows.Children.Count > 0) { var line = new Border { Height = 1, Margin = new Thickness(16, 0, 0, 0) }; line.SetResourceReference(Border.BackgroundProperty, "Hair"); p.Children.Add(line); }
        var r = new Grid { MinHeight = under == null ? High : High + 8, Background = Brushes.Transparent, Cursor = Cursors.Arrow }; r.ColumnDefinitions.Add(new ColumnDefinition()); r.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Margin = new Thickness(16, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }; left.Children.Add(Words(text, "Strong")); if (under != null) { var u = Words(under, "Small"); u.Margin = new Thickness(0, 2, 0, 0); left.Children.Add(u); p.Under = u; if (right != null) AutomationProperties.SetHelpText(right, under); } r.Children.Add(left);
        if (right != null) { right.Margin = new Thickness(0, 0, 14, 0); right.VerticalAlignment = VerticalAlignment.Center; SetColumn(right, 1); r.Children.Add(right); }
        if (press != null) r.MouseLeftButtonUp += (_, a) => { if (!Popup.InButton(a.OriginalSource)) press(); };
        p.Row = r; p.Children.Add(r); rows.Children.Add(p); return p;
    }

    public CheckBox Switch(string text, bool on, Action<bool> set, string under = null)
    {
        var c = new CheckBox { Style = Of("Slide"), IsChecked = on }; AutomationProperties.SetName(c, text); c.Click += (_, _) => set(c.IsChecked == true);
        Row(text, under, c, () => { c.IsChecked = c.IsChecked != true; set(c.IsChecked == true); }).Switch = c; return c;
    }

    /// <summary>The part that was just unfolded, to bring into view.</summary>
    public FrameworkElement Unfolded { get; private set; }

    /// <summary>A row that tells its value and unfolds to change it.</summary>
    public void Value(string text, string value, bool open, Action toggle, Func<FrameworkElement> inside, string under = null)
    {
        var arrow = new RotateTransform(open ? 270 : 90); var sign = new Icon { Kind = "next", Size = 14, Margin = new Thickness(4, 0, 0, 0), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = arrow }; sign.SetResourceReference(Icon.ForegroundProperty, "Muted");
        var says = new StackPanel { Orientation = Orientation.Horizontal }; says.Children.Add(new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center }); says.Children.Add(sign);
        var b = new Unfolder(open) { Style = Of("Word"), Content = says, Padding = new Thickness(10, 0, 7, 0), Height = 30 }; b.SetResourceReference(Control.ForegroundProperty, open ? "Ink" : "Muted"); AutomationProperties.SetName(b, text + ", " + value); b.Click += (_, _) => toggle();
        Row(text, under, b, toggle).Arrow = arrow; b.Margin = new Thickness(0, 0, 4, 0); if (!open) return;
        var more = inside(); more.Margin = new Thickness(12, 0, 12, 12); var p = new Piece { Key = text + ", unfolded" }; p.Children.Add(more); rows.Children.Add(p); Unfolded = p;
    }

    public Piece Free(string text, FrameworkElement right, Action press, string under = null, string key = null) => Row(text, under, right, press, key);

    IEnumerable<Piece> Pieces => rows.Children.OfType<Piece>();

    /// <summary>Glides from the group as it was: what is new unfolds, what is gone folds up where it stood, and nothing else moves.</summary>
    public void From(RowGroup was)
    {
        var mine = Pieces.ToDictionary(p => p.Key); var known = new HashSet<string>(was.Pieces.Select(p => p.Key)); var at = 0;
        foreach (var old in was.Pieces.ToList())
        {
            if (mine.TryGetValue(old.Key, out var now)) { at = rows.Children.IndexOf(now) + 1; now.From(old); continue; }
            was.rows.Children.Remove(old); old.IsEnabled = false; rows.Children.Insert(at++, old); old.BeginAnimation(OpacityProperty, Look.Ease(0, 160)); Piece.Glide(old, old.ActualHeight, 0, () => rows.Children.Remove(old));
        }
        foreach (var p in mine.Values.Where(p => !known.Contains(p.Key))) { p.BeginAnimation(OpacityProperty, Look.Ease(1, 240, from: 0)); Piece.Glide(p, 0, p.ActualHeight); }
    }

    /// <summary>A few choices side by side.</summary>
    public static FrameworkElement Segments<T>(IEnumerable<(string Text, T Value)> choices, T now, Action<T> set)
    {
        var all = choices.ToList(); var g = new Grid { Height = 34 }; var track = new Border { CornerRadius = new CornerRadius(17) }; track.SetResourceReference(Border.BackgroundProperty, "Fill"); g.Children.Add(track);
        var line = new Grid { Margin = new Thickness(3) }; var group = Guid.NewGuid().ToString("N"); var shift = new TranslateTransform(); var thumb = new Grid { RenderTransform = shift }; thumb.Children.Add(new Shade { Radius = 14, Lift = "print" }); var face = new Border { CornerRadius = new CornerRadius(14) }; face.SetResourceReference(Border.BackgroundProperty, "Thumb"); thumb.Children.Add(face); line.Children.Add(thumb);
        void Slide(int to) { var by = (GetColumn(thumb) - to) * line.ActualWidth / all.Count; if (by == 0) return; SetColumn(thumb, to); shift.BeginAnimation(TranslateTransform.XProperty, Look.Ease(0, 200, from: shift.X + by)); }
        for (var i = 0; i < all.Count; i++)
        {
            var (text, value) = all[i]; var at = i; line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var b = new RadioButton { Style = Of("Segment"), Content = text, GroupName = group, IsChecked = EqualityComparer<T>.Default.Equals(value, now) }; AutomationProperties.SetName(b, text); if (b.IsChecked == true) SetColumn(thumb, i); b.Click += (_, _) => { Slide(at); set(value); }; SetColumn(b, i); line.Children.Add(b);
        }
        g.Children.Add(line); return g;
    }

    /// <summary>The keys of a shortcut, drawn as keys.</summary>
    public static FrameworkElement Keys(IEnumerable<string> keys, double high = 26)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var k in keys) { var b = new Border { CornerRadius = new CornerRadius(high * 0.3), MinWidth = high + 2, Height = high, Padding = new Thickness(high * 0.3, 0, high * 0.3, 0), Margin = new Thickness(p.Children.Count == 0 ? 0 : 4, 0, 0, 0), Child = new TextBlock { Text = k, Style = Of("Strong"), FontSize = high < 26 ? 11 : 12, HorizontalAlignment = HorizontalAlignment.Center } }; b.SetResourceReference(Border.BackgroundProperty, "Fill"); p.Children.Add(b); }
        return p;
    }
}
