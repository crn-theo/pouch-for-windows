using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>What stands for a file that has no picture to show: its name in plain ink, and the icon of its kind.</summary>
static class Covers
{
    /// <summary>On the wall, and on a card that floats. "covered" leaves the foot to the buttons.</summary>
    public static void Draw(DrawingContext dc, Item i, Rect r, double round, double dpi, bool large, bool covered)
    {
        dc.DrawGeometry(Look.Get("Cover"), null, Shapes.Soft(r, round)); Mini.Edge(dc, r, round, dpi, "CoverRim"); i.NeedPage();
        bool roomy = large && r.Width > 200, low = r.Height < 150; double side = roomy ? 18 : 12, wide = r.Width - side - 10, size = !roomy ? 13 : low ? 19 : 22, tall = !roomy ? 27 : low ? 34 : 42, y = r.Y + (roomy ? 14 : 9), foot = r.Bottom - side - tall + (roomy ? 0 : 1);
        // The first page of a PDF says more than its icon. Where there is room it stands on the right, whole, and the name keeps to the left. Elsewhere it looks out from below.
        if (i.Page is { } page)
        {
            dc.PushClip(Shapes.Soft(r, round));
            if (roomy) { var leaf = Leaf(page, r); Leaf(dc, page, leaf, dpi); wide = r.Width - side - leaf.Width - 24; size = low ? 16 : 17; } else if (!covered && r.Width > 124) { double a = (double)page.PixelWidth / page.PixelHeight, w = Math.Min(40, 46 * Math.Sqrt(a)); Leaf(dc, page, new Rect(r.Right - 13 - w, r.Bottom - Math.Min(41, w / a + 12), w, w / a), dpi); } dc.Pop();
        }
        var ink = Look.Get("Ink"); var name = Names.Short(i); double Measure(string x) => Look.Text(x, size, ink, dpi, true).Width; double Snap(double at) => Math.Round(at * dpi) / dpi;
        // With nothing to read in it, the icon has the place to itself. What can be read keeps its room under two lines of name.
        var read = roomy && !low && i.Page == null; if (read) i.NeedSheet(); if (i.Page == null && i.Blank && r.Height > 150) { tall = roomy ? 64 : 40; foot = r.Bottom - side - tall; }
        foreach (var l in Names.Lines(name, Measure, wide, read && !i.Blank ? 2 : Fits(foot - y, size))) { dc.DrawText(Look.Text(l, size, ink, dpi, true), new Point(r.X + side, Snap(y))); y += Math.Round(size * 1.17); }
        if (read && i.Sheet != null) Pouch.Pages.Fade(dc, i.Sheet, new Rect(r.X + side, y + 7, r.Width - 2 * side, foot - y - 13), 10.5, dpi, 30);
        if (covered) return;
        FileIcons.Draw(dc, FileIcons.Kind(i), new Point(r.X + side, foot), tall); var kind = Look.Text(i.IsFolder ? "Folder" : i.Extension.Length is 0 or > 5 ? "File" : i.Extension.ToUpperInvariant(), roomy ? 13 : 11, Look.Get("Muted"), dpi, true);
        dc.DrawText(kind, new Point(r.X + side + FileIcons.Width(FileIcons.Kind(i), tall) + (roomy ? 10 : 7), Snap(foot + (tall - kind.Height) / 2)));
    }

    /// <summary>How many lines of a name have room above its icon, with some air between them: two at least, and never a column of words.</summary>
    internal static int Fits(double room, double size) => Math.Max(2, Math.Min(5, (int)((room - 8) / Math.Round(size * 1.17))));

    /// <summary>Where the first page stands on a wide cover.</summary>
    public static Rect Leaf(BitmapSource page, Rect r) { double a = (double)page.PixelWidth / page.PixelHeight, h = Math.Min(r.Height - 28, 124 / a), w = h * a; return new(r.Right - 14 - w, r.Y + (r.Height - h) / 2, w, h); }

    /// <summary>The corner of the page when it reaches down to where the ring is. Then it carries the ring, all of it. A page that ends higher leaves it on the cover.</summary>
    public static Point? Corner(Item i, Rect r) => !i.HasPicture && r.Width > 200 && r.Height > 120 && i.Page is { } page && Leaf(page, r).BottomRight is var at && at.Y > r.Bottom - 36 ? at : null;

    /// <summary>A page of paper, with the shade it throws.</summary>
    static void Leaf(DrawingContext dc, BitmapSource page, Rect r, double dpi)
    {
        double Snap(double x) => Math.Round(x * dpi) / dpi; r = new Rect(Snap(r.X), Snap(r.Y), Snap(r.Width), Snap(r.Height));
        if (Under(r.Size, dpi) is { } shade) dc.DrawImage(shade, new Rect(r.X - Reach, r.Y - Reach, r.Width + 2 * Reach, r.Height + 2 * Reach));
        var fill = new ImageBrush(page) { Stretch = Stretch.Fill }; RenderOptions.SetBitmapScalingMode(fill, BitmapScalingMode.HighQuality); dc.DrawRoundedRectangle(fill, new Pen(Look.Get("PictureEdge"), 1 / dpi), r, 3, 3);
    }

    const double Reach = 9; static readonly Dictionary<(Size, double, bool), BitmapSource> shades = new();
    /// <summary>The shade of a page of this size. Pages have few sizes, so it is painted once and then laid down whole: a soft shade costs no more than a flat one.</summary>
    static BitmapSource Under(Size s, double dpi)
    {
        if (Look.HighContrast || s.Width < 2 || s.Height < 2) return null; if (shades.TryGetValue((s, dpi, Look.Dark), out var made)) return made; if (shades.Count > 30) shades.Clear();
        var v = new DrawingVisual(); using (var dc = v.RenderOpen()) Shade.Draw(dc, new Rect(new Point(Reach, Reach), s), 3, "print", dpi);
        var b = new RenderTargetBitmap((int)Math.Round((s.Width + 2 * Reach) * dpi), (int)Math.Round((s.Height + 2 * Reach) * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return shades[(s, dpi, Look.Dark)] = b;
    }

    /// <summary>Where there is no room for a name: only the icon.</summary>
    public static void Tag(DrawingContext dc, Item i, Rect r, double round, double dpi)
    {
        dc.DrawGeometry(Look.Get("Cover"), null, Shapes.Soft(r, round)); Mini.Edge(dc, r, round, dpi, "CoverRim"); var kind = FileIcons.Kind(i); double tall = r.Height * 0.74, wide = FileIcons.Width(kind, tall);
        FileIcons.Draw(dc, kind, new Point(r.X + (r.Width - wide) / 2, r.Y + (r.Height - tall) / 2), tall);
    }
}

/// <summary>Sets the beginning of a document in small type.</summary>
static class Pages
{
    static readonly Typeface Even = new(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    static FormattedText Type(string t, double size, Brush ink, double dpi, double wide, int lines, bool strong = false, bool even = false)
    {
        var f = even ? new FormattedText(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Even, size, ink, dpi) : Look.Text(t, size, ink, dpi, strong);
        f.MaxTextWidth = Math.Max(8, wide); f.MaxLineCount = lines; f.Trimming = TextTrimming.CharacterEllipsis; f.LineHeight = size * (strong ? 1.2 : 1.42); return f;
    }

    /// <summary>The same, melting away at its foot instead of being cut.</summary>
    public static void Fade(DrawingContext dc, Sheet s, Rect r, double unit, double dpi, double melt)
    {
        // One line squeezed under a name says nothing.
        if (r.Height < unit * 2.8) return; dc.PushClip(new RectangleGeometry(r)); dc.PushOpacityMask(Melting(r.Bottom, melt)); Draw(dc, s, r, unit, dpi, title: false); dc.Pop(); dc.Pop();
    }
    static Brush Melting(double end, double over) => new LinearGradientBrush(Colors.Black, Color.FromArgb(0, 0, 0, 0), new Point(0, end - over), new Point(0, end)) { MappingMode = BrushMappingMode.Absolute };

    /// <summary>A page of its own, as high as it needs to be and never higher than "most". Without anything to read, the icon alone.</summary>
    public static (Drawing Page, double High) Whole(Sheet s, string kind, double wide, double most, double dpi)
    {
        const double Side = 28, Unit = 13, Icon = 92; var text = new DrawingGroup(); double end; if (s == null) { end = Side * 2 + Icon; using var dc = text.Open(); FileIcons.Draw(dc, kind, new Point((wide - FileIcons.Width(kind, Icon)) / 2, Side * 1.4), Icon); } else using (var dc = text.Open()) end = Draw(dc, s, new Rect(Side, Side - 3, wide - 2 * Side, most), Unit, dpi);
        var high = Math.Max(96, Math.Min(most, end + Side - Unit * 0.6)); var page = new DrawingGroup(); if (end > most) text.OpacityMask = Melting(most - 8, 90);
        using (var dc = page.Open()) { dc.DrawRectangle(Look.Get("Cover"), null, new Rect(0, 0, wide, high)); dc.PushClip(new RectangleGeometry(new Rect(0, 0, wide, high))); dc.DrawDrawing(text); dc.Pop(); }
        return (page, high);
    }

    /// <summary>"unit" is the size of the plain text. Returns how far down it went.</summary>
    public static double Draw(DrawingContext dc, Sheet s, Rect r, double unit, double dpi, bool title = true)
    {
        Brush ink = Look.Get("Ink"), soft = Look.Get(title ? "InkOver" : "Muted"); var y = r.Y; double Snap(double at) => Math.Round(at * dpi) / dpi;
        if (s.Rows != null)
        {
            // As many columns as can be read, never more than there are.
            int columns = Math.Max(1, Math.Min(s.Rows.Max(c => c.Length), (int)(r.Width / (unit * 5.6)))); double step = unit * 2.05, w = r.Width / columns;
            // Numbers are compared by their ends.
            bool Number(string x) => x.Length == 0 || x.Any(char.IsDigit) && !x.Any(char.IsLetter) && x.Count(c => c is '/' or ':') == 0; var figures = Enumerable.Range(0, columns).Select(c => s.Rows.Count > 1 && s.Rows.Skip(1).All(row => c >= row.Length || Number(row[c])) && s.Rows.Skip(1).Any(row => c < row.Length && row[c] != "")).ToArray();
            for (var n = 0; n < s.Rows.Count && y < r.Bottom; n++, y += step)
            {
                for (var c = 0; c < columns && c < s.Rows[n].Length; c++) { var t = Type(s.Rows[n][c], unit, n == 0 ? ink : soft, dpi, w - unit * 0.8, 1, n == 0); if (figures[c]) t.TextAlignment = TextAlignment.Right; dc.DrawText(t, new Point(r.X + c * w, Snap(y))); }
                dc.DrawRectangle(Look.Get("Hair"), null, new Rect(r.X, Math.Round((y + step - unit * 0.36) * dpi) / dpi, r.Width, 1 / dpi));
            }
            return y;
        }
        var before = Set.Title;
        foreach (var (set, text) in s.Lines)
        {
            if (y > r.Bottom) break; if (set == Set.Title && !title) continue; double x = r.X; FormattedText t; if (before == Set.Bullet && set != Set.Bullet) y += unit * 0.5; before = set; y = Snap(y);
            if (set == Set.Title) { t = Type(text, unit * 1.75, ink, dpi, r.Width, 2, true); dc.DrawText(t, new Point(x, y)); y += t.Height + unit * 0.7; }
            else if (set == Set.Head) { if (y > r.Y) y += unit * 0.45; t = Type(text, unit * 1.1, ink, dpi, r.Width, 1, true); dc.DrawText(t, new Point(x, y)); y += t.Height + unit * 0.25; }
            else if (set == Set.Code) { var lead = (text.Length - text.TrimStart().Length) * unit * 0.5; t = Type(text.Trim(), unit * 0.95, soft, dpi, r.Width - lead, 1, even: true); dc.DrawText(t, new Point(x + lead, y)); y += unit * 1.5; }
            else if (set is Set.Folder or Set.File) { var kind = set == Set.Folder ? FileIcons.Folder : Path.GetExtension(text).TrimStart('.'); var high = unit * 1.5; FileIcons.Draw(dc, kind, new Point(x + (high - FileIcons.Width(kind, high)) / 2, y), high); dc.DrawText(Type(text, unit, set == Set.Folder ? ink : soft, dpi, r.Width - unit * 2.1, 1), new Point(x + unit * 2.1, y + unit * 0.04)); y += unit * 2; }
            else { var box = text[0] is '☐' or '☑'; var lead = set == Set.Bullet && !box ? unit * 1.1 : 0; t = Type(text, unit, soft, dpi, r.Width - lead, 6); if (lead > 0) dc.DrawEllipse(soft, null, new Point(x + unit * 0.3, y + unit * 0.76), unit * 0.17, unit * 0.17); dc.DrawText(t, new Point(x + lead, y)); y += t.Height + unit * (set == Set.Bullet ? 0.2 : 0.6); }
        }
        return y;
    }
}
