using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>Outlines and icons. Everything Pouch draws is made of these, so that nothing depends on the look of Windows.</summary>
static class Shapes
{
    /// <summary>A rectangle whose corners flow into the sides instead of meeting them with a sudden arc.</summary>
    public static Geometry Soft(Rect r, double radius, double smooth = 0.6)
    {
        double w = r.Width, h = r.Height, room = Math.Min(w, h) / 2; radius = Math.Min(radius, room);
        if (radius <= 0.5) { var plain = new RectangleGeometry(r); plain.Freeze(); return plain; }
        smooth = Math.Max(0, Math.Min(smooth, room / radius - 1)); if (smooth < 0.02) { var round = new RectangleGeometry(r, radius, radius); round.Freeze(); return round; }
        double Rad(double d) => d * Math.PI / 180;
        double p = (1 + smooth) * radius, arc = 90 * (1 - smooth), l = Math.Sin(Rad(arc / 2)) * radius * Math.Sqrt(2), beta = 45 * smooth;
        double c = radius * Math.Tan(Rad((90 - arc) / 4)) * Math.Cos(Rad(beta)), d = c * Math.Tan(Rad(beta)), b = (p - l - c - d) / 3, a = 2 * b;
        var g = new StreamGeometry(); var size = new Size(radius, radius);
        using (var s = g.Open())
        {
            double x = r.X, y = r.Y, X = r.Right, Y = r.Bottom; var at = new Point(X - p, y); s.BeginFigure(at, true, true);
            void Line(double lx, double ly) => s.LineTo(at = new Point(lx, ly), true, true);
            void Curve(double x1, double y1, double x2, double y2, double x3, double y3) { var o = at; at = new Point(o.X + x3, o.Y + y3); s.BezierTo(new Point(o.X + x1, o.Y + y1), new Point(o.X + x2, o.Y + y2), at, true, true); }
            void Arc(double dx, double dy) { at = new Point(at.X + dx, at.Y + dy); s.ArcTo(at, size, 0, false, SweepDirection.Clockwise, true, true); }
            Curve(a, 0, a + b, 0, a + b + c, d); Arc(l, l); Curve(d, c, d, b + c, d, a + b + c); Line(X, Y - p);
            Curve(0, a, 0, a + b, -d, a + b + c); Arc(-l, l); Curve(-c, d, -(b + c), d, -(a + b + c), d); Line(x + p, Y);
            Curve(-a, 0, -(a + b), 0, -(a + b + c), -d); Arc(-l, -l); Curve(-d, -c, -d, -(b + c), -d, -(a + b + c)); Line(x, y + p);
            Curve(0, -a, 0, -(a + b), d, -(a + b + c)); Arc(l, -l); Curve(c, -d, b + c, -d, a + b + c, -d);
        }
        g.Freeze(); return g;
    }

    // One family: a box of 20, a stroke of 1.5, round ends.
    static readonly Dictionary<string, string> Paths = new()
    {
        ["close"] = "M5.5,5.5 L14.5,14.5 M14.5,5.5 L5.5,14.5",
        ["pin"] = "M7.2,3.5 L12.8,3.5 M8,3.5 L8,8 C6.4,8.8 5.5,10 5.5,11.8 L14.5,11.8 C14.5,10 13.6,8.8 12,8 L12,3.5 M10,11.8 L10,16.8",
        ["back"] = "M11.8,5 L6.8,10 L11.8,15", ["next"] = "M8.2,5 L13.2,10 L8.2,15",
        ["tick"] = "M5,10.4 L8.5,13.8 L15,6.8",
        ["tune"] = "M3.5,7 L9.4,7 M14,7 L16.5,7 M3.5,13 L6,13 M10.6,13 L16.5,13 M14,7 A2.3,2.3 0 1 1 9.4,7 A2.3,2.3 0 1 1 14,7 M10.6,13 A2.3,2.3 0 1 1 6,13 A2.3,2.3 0 1 1 10.6,13",
        ["shot"] = "M3.5,7 L3.5,5.5 A2,2 0 0 1 5.5,3.5 L7,3.5 M13,3.5 L14.5,3.5 A2,2 0 0 1 16.5,5.5 L16.5,7 M16.5,13 L16.5,14.5 A2,2 0 0 1 14.5,16.5 L13,16.5 M7,16.5 L5.5,16.5 A2,2 0 0 1 3.5,14.5 L3.5,13 M12.4,10 A2.4,2.4 0 1 1 7.6,10 A2.4,2.4 0 1 1 12.4,10",
        ["term"] = "M4,5.5 L8.5,10 L4,14.5 M10.8,14.8 L16,14.8",
        ["spot"] = "M16.5,8.6 L16.5,6 A2.5,2.5 0 0 0 14,3.5 L6,3.5 A2.5,2.5 0 0 0 3.5,6 L3.5,14 A2.5,2.5 0 0 0 6,16.5 L8.6,16.5 M10.8,10.8 L17,13 L14.2,14.2 L13,17 Z", ["undo"] = "M7.3,4.6 L3.9,8 L7.3,11.4 M3.9,8 L12.2,8 A3.9,3.9 0 0 1 12.2,15.8 L8.6,15.8",
        ["power"] = "M10,3.5 L10,9.5 M6.2,5.6 A6,6 0 1 0 13.8,5.6",
        ["plus"] = "M5.5,10 L14.5,10 M10,5.5 L10,14.5",
        ["pouch"] = "M4.6,2.8 H15.4 A2.2,2.2 0 0 1 17.6,5 V11 A6.4,6.4 0 0 1 11.2,17.4 H8.8 A6.4,6.4 0 0 1 2.4,11 V5 A2.2,2.2 0 0 1 4.6,2.8 Z M2.4,7.2 C5.6,11.2 14.4,11.2 17.6,7.2",
        ["folder"] = "M3.5,6.5 A2,2 0 0 1 5.5,4.5 L8,4.5 L10,6.5 L14.5,6.5 A2,2 0 0 1 16.5,8.5 L16.5,13.5 A2,2 0 0 1 14.5,15.5 L5.5,15.5 A2,2 0 0 1 3.5,13.5 Z",
    };
    static readonly Dictionary<string, Geometry> Made = new();
    public static Geometry Icon(string name) { if (!Made.TryGetValue(name, out var g)) { g = Geometry.Parse(Paths[name]); g.Freeze(); Made[name] = g; } return g; }

    public static void DrawIcon(DrawingContext dc, string name, Rect r, Brush ink, double stroke = 1.5)
    {
        var k = r.Width / 20; dc.PushTransform(new MatrixTransform(k, 0, 0, k, r.X, r.Y));
        dc.DrawGeometry(null, new Pen(ink, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Icon(name)); dc.Pop();
    }
}

/// <summary>An icon that takes the colour of the text around it.</summary>
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register("Kind", typeof(string), typeof(Icon), new FrameworkPropertyMetadata("close", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register("Size", typeof(double), typeof(Icon), new FrameworkPropertyMetadata(18.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    protected override Size MeasureOverride(Size a) => new(Size, Size);
    protected override void OnRender(DrawingContext dc) => Shapes.DrawIcon(dc, Kind, new Rect((ActualWidth - Size) / 2, (ActualHeight - Size) / 2, Size, Size), (Brush)GetValue(ForegroundProperty), Kind == "tick" ? 2.1 : 1.5);
}

/// <summary>A surface with soft corners, and what holds the content inside of them.</summary>
public sealed class Plate : System.Windows.Controls.Decorator
{
    static FrameworkPropertyMetadata Draws(object d) => new(d, FrameworkPropertyMetadataOptions.AffectsRender);
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(Plate), Draws(null));
    public static readonly DependencyProperty RimProperty = DependencyProperty.Register("Rim", typeof(Brush), typeof(Plate), Draws(null));
    public static readonly DependencyProperty RimSizeProperty = DependencyProperty.Register("RimSize", typeof(double), typeof(Plate), Draws(1.0));
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register("Radius", typeof(double), typeof(Plate), Draws(20.0));
    public static readonly DependencyProperty HoldsProperty = DependencyProperty.Register("Holds", typeof(bool), typeof(Plate), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Rim { get => (Brush)GetValue(RimProperty); set => SetValue(RimProperty, value); }
    public double RimSize { get => (double)GetValue(RimSizeProperty); set => SetValue(RimSizeProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    /// <summary>True to cut whatever sticks out of the shape. Dear when what it holds moves.</summary>
    public bool Holds { get => (bool)GetValue(HoldsProperty); set => SetValue(HoldsProperty, value); }

    // The clip belongs to the layout. Setting it while drawing would ask for another layout, for ever.
    protected override Geometry GetLayoutClip(Size s) => Holds && RenderSize.Width > 1 && RenderSize.Height > 1 ? Shapes.Soft(new Rect(RenderSize), Radius) : base.GetLayoutClip(s);

    protected override void OnRender(DrawingContext dc)
    {
        var r = new Rect(0, 0, ActualWidth, ActualHeight); if (r.Width < 1 || r.Height < 1) return;
        if (Fill != null) dc.DrawGeometry(Fill, null, Shapes.Soft(r, Radius));
        if (Rim == null) return;
        var t = RimSize; r.Inflate(-t / 2, -t / 2); if (r.Width > 1 && r.Height > 1) dc.DrawGeometry(null, new Pen(Rim, t), Shapes.Soft(r, Radius - t / 2));
    }
}

/// <summary>Where the wall melts into the ground, at one of its ends. It has the corners of the panel itself, so that nothing that slides has to be cut to them.</summary>
public sealed class Veil : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(Veil), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public double Radius { get; set; } = 30;
    /// <summary>As far as this from the two ends, the corners are not straight yet: nothing that slides may show there.</summary>
    public const double Cut = 9;

    public Veil() { IsHitTestVisible = false; }
    protected override void OnRender(DrawingContext dc)
    {
        // It stops short of the rim, which stays whole.
        double w = ActualWidth, h = ActualHeight, far = h + 4 * Radius; if (w < 4 * Radius || h < 1) return; var whole = Shapes.Soft(new Rect(1, VerticalAlignment == VerticalAlignment.Top ? 1 : h - 1 - far, w - 2, far), Radius - 1);
        var shape = Geometry.Combine(whole, new RectangleGeometry(new Rect(0, 0, w, h)), GeometryCombineMode.Intersect, null); shape.Freeze(); dc.DrawGeometry(Fill, null, shape);
    }
}

/// <summary>
/// Soft shadows, computed once and stretched by their middle, like a nine-patch. Cheap enough to move without the graphics card.
/// Two layers, one tight that sets the object down and one wide that lifts it.
/// </summary>
public sealed class Shade : FrameworkElement
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register("Radius", typeof(double), typeof(Shade), new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LiftProperty = DependencyProperty.Register("Lift", typeof(string), typeof(Shade), new FrameworkPropertyMetadata("panel", FrameworkPropertyMetadataOptions.AffectsRender));
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    /// <summary>panel, card, capsule, tile or print.</summary>
    public string Lift { get => (string)GetValue(LiftProperty); set => SetValue(LiftProperty, value); }

    /// <summary>Under something that lets nothing through: only what can be seen around it is painted.</summary>
    public bool Hollow { get; set; }

    public Shade() { IsHitTestVisible = false; RenderOptions.SetEdgeMode(this, EdgeMode.Aliased); RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor); }

    static (double Blur, double Depth, double Power) Layer(string lift) => lift switch { "panel" => (40, 14, 1), "card" => (30, 10, 1), "capsule" => (18, 5, 0.6), "tile" => (14, 4, 0.8), _ => (6, 2, 0.6) };
    static readonly Dictionary<(string, int, int, int, int, bool), (BitmapSource Image, int Edge)> Made = new();

    protected override void OnRender(DrawingContext dc) => Draw(dc, new Rect(0, 0, ActualWidth, ActualHeight), Radius, Lift, VisualTreeHelper.GetDpi(this).PixelsPerDip, Hollow);

    public static void Draw(DrawingContext dc, Rect r, double radius, string lift, double dpi, bool hollow = false)
    {
        if (r.Width < 2 || r.Height < 2 || Look.HighContrast) return;
        int w = (int)Math.Round(r.Width * dpi), h = (int)Math.Round(r.Height * dpi), rad = (int)Math.Round(Math.Min(radius, Math.Min(r.Width, r.Height) / 2) * dpi);
        var (blur, depth, power) = Layer(lift); int reach = (int)Math.Ceiling((blur + depth) * dpi), hold = rad + reach, sw = Math.Min(w, 2 * hold + 1), sh = Math.Min(h, 2 * hold + 1);
        var key = (lift, sw, sh, rad, (int)(dpi * 100), Look.Dark);
        if (!Made.TryGetValue(key, out var m)) { if (Made.Count > 60) Made.Clear(); Made[key] = m = (Make(sw, sh, rad, reach, blur * dpi, depth * dpi, power, dpi), reach); }
        // Corners keep their size, the middle column and row are stretched.
        var (image, edge) = m; int W = image.PixelWidth, H = image.PixelHeight, cx = W / 2, cy = H / 2; bool wide = w > sw, high = h > sh;
        var xs = wide ? new[] { (0, cx, 0, cx), (cx, 1, cx, w - sw + 1), (cx + 1, W - cx - 1, cx + w - sw + 1, W - cx - 1) } : new[] { (0, W, 0, W) };
        var ys = high ? new[] { (0, cy, 0, cy), (cy, 1, cy, h - sh + 1), (cy + 1, H - cy - 1, cy + h - sh + 1, H - cy - 1) } : new[] { (0, H, 0, H) };
        // The stretched parts reach under the object: a few pixels are enough, where its edge is not quite solid.
        var seen = edge + (int)Math.Ceiling(3 * dpi); (int, int, int, int)[] Ends(int size, int to) => new[] { (0, seen, 0, seen), (size - seen, seen, to - seen, seen) };
        foreach (var (sx, spanX, dx, dw) in xs) foreach (var (sy, spanY, dy, dh) in ys)
        {
            void Part((int, int, int, int) across, (int, int, int, int) down) { var (ax, an, bx, bn) = across; var (ay, am, by, bm) = down; dc.DrawImage(new CroppedBitmap(image, new Int32Rect(ax, ay, an, am)), new Rect(r.X + (bx - edge) / dpi, r.Y + (by - edge) / dpi, bn / dpi, bm / dpi)); }
            bool middle = hollow && wide && sx == cx && H > 2 * seen, level = hollow && high && sy == cy && W > 2 * seen;
            if (middle) { if (sy == 0) Part((sx, spanX, dx, dw), Ends(H, h + 2 * edge)[0]); if (sy + spanY == H) Part((sx, spanX, dx, dw), Ends(H, h + 2 * edge)[1]); }
            else if (level) { if (sx == 0) Part(Ends(W, w + 2 * edge)[0], (sy, spanY, dy, dh)); if (sx + spanX == W) Part(Ends(W, w + 2 * edge)[1], (sy, spanY, dy, dh)); }
            else Part((sx, spanX, dx, dw), (sy, spanY, dy, dh));
        }
    }

    static BitmapSource Make(int w, int h, int rad, int reach, double blur, double depth, double power, double dpi)
    {
        int W = w + 2 * reach, H = h + 2 * reach; var dark = Look.Dark; var tight = Cast(W, H, w, h, rad, reach, 5 * dpi, dpi); var wide = Cast(W, H, w, h, rad, reach, blur, depth);
        double kt = (dark ? 0.30 : 0.10) * power, kw = (dark ? 0.55 : 0.20) * power; byte r = (byte)(dark ? 0 : 0x0B), g = (byte)(dark ? 0 : 0x12), b = (byte)(dark ? 0 : 0x20); var px = new byte[W * H * 4];
        for (var i = 0; i < W * H; i++) { var a = 1 - (1 - tight[i] * kt) * (1 - wide[i] * kw); px[i * 4] = (byte)(b * a); px[i * 4 + 1] = (byte)(g * a); px[i * 4 + 2] = (byte)(r * a); px[i * 4 + 3] = (byte)(255 * a + 0.5); }
        var s = BitmapSource.Create(W, H, 96, 96, PixelFormats.Pbgra32, null, px, W * 4); s.Freeze(); return s;
    }

    /// <summary>The blurred silhouette of a rounded rectangle, between 0 and 1. Three passes of a plain average come close enough to a true blur.</summary>
    static float[] Cast(int W, int H, int w, int h, int rad, int reach, double blur, double depth)
    {
        var a = new float[W * H]; double x0 = reach, y0 = reach + depth, x1 = x0 + w, y1 = y0 + h;
        for (var y = 0; y < H; y++)
            for (var x = 0; x < W; x++)
            {
                double px = x + 0.5, py = y + 0.5, dx = Math.Max(Math.Max(x0 + rad - px, px - (x1 - rad)), 0), dy = Math.Max(Math.Max(y0 + rad - py, py - (y1 - rad)), 0);
                if (px < x0 - 1 || px > x1 + 1 || py < y0 - 1 || py > y1 + 1) continue;
                a[y * W + x] = (float)Math.Max(0, Math.Min(1, rad - Math.Sqrt(dx * dx + dy * dy) + 0.5));
            }
        // An odd number: an even one would lean to one side, by a pixel that shows at 100 %.
        var box = Math.Max(1, (int)Math.Round(blur / 2 * 0.95)) | 1; var t = new float[W * H];
        for (var pass = 0; pass < 3; pass++) { Smear(a, t, W, H, 1, W, box); Smear(t, a, H, W, W, 1, box); }
        return a;
    }

    static void Smear(float[] from, float[] to, int count, int lines, int step, int next, int box)
    {
        int left = box / 2, right = box - left - 1;
        for (var l = 0; l < lines; l++)
        {
            var o = l * next; var sum = 0f; for (var i = 0; i <= right && i < count; i++) sum += from[o + i * step];
            for (var i = 0; i < count; i++)
            {
                to[o + i * step] = sum / box; int add = i + right + 1, drop = i - left;
                if (add < count) sum += from[o + add * step]; if (drop >= 0) sum -= from[o + drop * step];
            }
        }
    }
}
