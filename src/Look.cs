using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Pouch;

/// <summary>Colours and type. One ink, one paper: the pictures and the files bring the colour. Follows the theme of the taskbar, since that is where Pouch lives.</summary>
static class Look
{
    const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool Dark { get; private set; }
    public static bool HighContrast { get; private set; }

    static SolidColorBrush B(string c) => B((Color)ColorConverter.ConvertFromString(c));
    static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Brush Fall(string top, string end) { var b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(end), 90); b.Freeze(); return b; }

    public static bool TaskbarIsDark() => Registry.GetValue(Personalize, "SystemUsesLightTheme", 1) is 0;

    public static void Apply(ResourceDictionary r, bool? dark = null, bool? contrast = null)
    {
        HighContrast = contrast ?? SystemParameters.HighContrast; Dark = dark ?? TaskbarIsDark();
        void Set(string key, string light, string darker) => r[key] = B(Dark ? darker : light);
        Set("Ground", "#EDEDF0", "#1C1C1E");      // behind everything
        Set("Paper", "#FFFFFF", "#2C2C2E");       // capsules, pills, menus
        Set("Ink", "#0B0B0C", "#F5F5F7");         // text, and what is on or picked
        Set("OnInk", "#FFFFFF", "#0B0B0C");
        Set("Muted", "#66666B", "#A1A1A6");
        Set("Fill", "#1F767680", "#3D767680");    // a quiet button
        Set("FillOver", "#33767680", "#59767680");
        Set("InkOver", "#2E2E31", "#D6D6DA");
        Set("Track", "#A9A9B2", "#6C6C73");       // a switch that is off
        Set("Thumb", "#FFFFFF", "#636368");       // the choice that is made
        Set("Hair", "#14000000", "#1FFFFFFF");    // the line between two rows
        Set("Rim", "#00000000", "#1AFFFFFF");     // the edge that dark surfaces need
        Set("PictureEdge", "#14000000", "#24FFFFFF");
        Set("Print", "#FFFFFF", "#3AFFFFFF");     // the border of the picture in the taskbar
        r["Face"] = Face; r["OnThumb"] = r["Ink"]; r["Cover"] = Dark ? Fall("#363639", "#2B2B2D") : B("#FFFFFF"); r["CoverRim"] = Dark ? Fall("#26FFFFFF", "#0AFFFFFF") : B("#12000000");
        // The button that lies on a picture, whatever the theme: white paper, then ink once it has done its work.
        r["Slip"] = B("#FFFFFF"); r["OnSlip"] = B("#0B0B0C"); r["SlipDone"] = B("#0B0B0C"); r["SlipRim"] = B("#1A000000"); r["SlipDoneRim"] = B(Dark ? "#3DFFFFFF" : "#00000000");
        r["SoftRim"] = Brushes.Transparent; r["PocketFront"] = Dark ? Fall("#FFFFFF", "#DCDCE2") : Fall("#42424B", "#18181C"); Set("PocketBack", "#0C0C0F", "#55555E"); // the pocket in the taskbar
        var g = ((SolidColorBrush)r["Ground"]).Color; r["GroundColor"] = g; r["GroundClear"] = Color.FromArgb(0, g.R, g.G, g.B);
        if (!HighContrast) return;
        foreach (var k in new[] { "Ground", "Paper", "Fill", "Cover", "Slip" }) r[k] = SystemColors.WindowBrush; r["Thumb"] = SystemColors.HighlightBrush; r["OnThumb"] = SystemColors.HighlightTextBrush;
        foreach (var k in new[] { "Ink", "Muted", "Rim", "PictureEdge", "Print", "CoverRim", "Hair", "PocketFront", "PocketBack", "OnSlip", "SlipDone", "SlipRim", "SlipDoneRim", "SoftRim" }) r[k] = SystemColors.WindowTextBrush; r["Track"] = SystemColors.GrayTextBrush;
        foreach (var k in new[] { "InkOver", "FillOver" }) r[k] = SystemColors.HighlightBrush; r["OnInk"] = SystemColors.WindowBrush;
        r["GroundColor"] = SystemColors.WindowColor; r["GroundClear"] = Color.FromArgb(0, SystemColors.WindowColor.R, SystemColors.WindowColor.G, SystemColors.WindowColor.B);
    }

    /// <summary>Draws again everything that paints itself, after the colours changed.</summary>
    public static void Repaint(DependencyObject d) { if (d is UIElement e) e.InvalidateVisual(); for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Repaint(VisualTreeHelper.GetChild(d, i)); }

    /// <summary>Loads one of the XAML files that travel inside the program.</summary>
    public static T Load<T>(string xaml) => (T)XamlReader.Parse(xaml.Replace("assembly=Pouch\"", "assembly=" + Assembly.GetExecutingAssembly().GetName().Name + "\""));

    public static Brush Get(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>Windows has a switch to turn animations off. We obey it.</summary>
    public static bool Animate => !Still && SystemParameters.ClientAreaAnimation;
    /// <summary>For tests: as if that switch were off.</summary>
    internal static bool Still;

    /// <summary>Starts fast and settles gently. "accelerate" is for what leaves.</summary>
    public static DoubleAnimation Ease(double to, int ms, bool accelerate = false, double? from = null, int after = 0) => new()
    {
        To = to, From = from, Duration = TimeSpan.FromMilliseconds(Animate ? ms : 0), BeginTime = TimeSpan.FromMilliseconds(Animate ? after : 0),
        EasingFunction = accelerate ? new CubicEase { EasingMode = EasingMode.EaseIn } : new QuarticEase { EasingMode = EasingMode.EaseOut },
    };

    // ---- type: two weights, few sizes

    /// <summary>The first one the computer has. Inter travels inside the program, cut down to the alphabets of its own; the last two draw the letters it lacks.</summary>
    static readonly FontFamily Family = new(new Uri(System.IO.Packaging.PackUriHelper.UriSchemePack + "://application:,,,/"),
#if TEST
        Environment.GetEnvironmentVariable("POUCH_FONTS") ??
#endif
        "Neue Haas Grotesk Text Pro, ./fonts/#Inter, Segoe UI Variable Text, Segoe UI");
    static readonly Typeface Regular = new(Family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Medium = new(Family, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    public static FontFamily Face => Family;

    public static FormattedText Text(string t, double size, Brush ink, double dpi, bool strong = false) => new(t, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, strong ? Medium : Regular, size, ink, dpi);
}

/// <summary>Finds the part of a picture worth showing small. A terminal with four lines in a corner is unreadable otherwise.</summary>
static class Focus
{
    /// <summary>The beginning of a picture: the whole of it when the proportions agree, the top of a tall one, the left of a wide one.</summary>
    public static Rect Top(BitmapSource s, double ratio) { double w = s.PixelWidth, h = s.PixelHeight; return new Rect(0, 0, Math.Min(1, h * ratio / w), Math.Min(1, w / ratio / h)); }

    /// <summary>The area to show, in fractions of the picture, with the given width to height ratio.</summary>
    public static Rect Find(BitmapSource s, double ratio, double closest = 0.38)
    {
        double w = s.PixelWidth, h = s.PixelHeight, bw = Math.Min(1, h * ratio / w), bh = Math.Min(1, w / ratio / h); var close = bw >= 0.86 && bh >= 0.86;
        // Tall pictures are read from the top, wide ones from the left.
        var whole = new Rect(0, 0, bw, bh); if (w < 40 || h < 40) return new Rect((1 - bw) / 2, (1 - bh) / 2, bw, bh);
        var k = Math.Min(1, 140 / Math.Max(w, h)); var g = new FormatConvertedBitmap(new TransformedBitmap(s, new ScaleTransform(k, k)), PixelFormats.Gray8, null, 0);
        int W = g.PixelWidth, H = g.PixelHeight; if (W < 8 || H < 8) return whole;
        var px = new byte[W * H]; g.CopyPixels(px, W, 0);
        var sum = new double[(W + 1) * (H + 1)];
        for (var y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var i = y * W + x; double e = (x + 1 < W ? Math.Abs(px[i] - px[i + 1]) : 0) + (y + 1 < H ? Math.Abs(px[i] - px[i + W]) : 0);
                sum[(y + 1) * (W + 1) + x + 1] = (e > 7 ? e * e : 0.0) + sum[y * (W + 1) + x + 1] + sum[(y + 1) * (W + 1) + x] - sum[y * (W + 1) + x];
            }
        double Energy(int x, int y, int a, int b) => sum[(y + b) * (W + 1) + x + a] - sum[y * (W + 1) + x + a] - sum[(y + b) * (W + 1) + x] + sum[y * (W + 1) + x];
        (double E, int X, int Y, int A, int B) Best(double scale)
        {
            int a = Math.Max(4, (int)(W * bw * scale)), b = Math.Max(4, (int)(H * bh * scale)); (double E, int X, int Y, int A, int B) r = (-1, 0, 0, a, b);
            for (var y = 0; y + b <= H; y += 2) for (var x = 0; x + a <= W; x += 2) { var e = Energy(x, y, a, b); if (e > r.E * 1.0001) r = (e, x, y, a, b); }
            return r;
        }
        var full = Best(1); if (full.E <= 0) return whole;
        var pick = full;
        for (var scale = 0.9; scale >= closest; scale -= 0.06) { var t = Best(scale); if (t.E >= full.E * 0.86) pick = t; else if (scale < 0.7) break; }
        // A slight zoom only cuts things off. It has to change everything, or nothing.
        // Nearly of the right shape, it starts where it starts: sliding by a few pixels would only cut its margin and its first letters.
        Rect Full() => close ? whole : new Rect((double)full.X / W, (double)full.Y / H, bw, bh); if (pick.A > full.A * 0.72) return Full();
        // Words cut in half are worse than words a little smaller: when everything there is fits in a window hardly larger, show everything.
        if (Content(Energy, W, H) is var (left, top, right, end))
        {
            double wide = Math.Max((right - left) / (double)W, (end - top) / (double)H * bw / bh) * 1.1, high = wide * bh / bw;
            if (wide <= pick.A * 1.1 / W * 1.45) { if (wide > bw * 0.94) return Full(); return new Rect(Math.Max(0, Math.Min(1 - wide, (left + right) / 2.0 / W - wide / 2)), Math.Max(0, Math.Min(1 - high, (top + end) / 2.0 / H - high / 2)), wide, high); }
        }
        // Never begin or end in the middle of a line of text: go to where it starts and stops, as long as that is close. When it is not, everything is shown.
        int x0 = pick.X, y0 = pick.Y, x1 = pick.X + pick.A; for (var n = 0; n < W * 0.15 && x0 > 0 && Energy(x0 - 1, pick.Y, 1, pick.B) > 0; n++) x0--; for (var n = 0; n < H * 0.15 && y0 > 0 && Energy(x0, y0 - 1, pick.A, 1) > 0; n++) y0--;
        for (var n = 0; n < W * 0.25 && x1 < W && Energy(x1, y0, 1, pick.B) > 0; n++) x1++; if (x1 - x0 > full.A * 0.8) return new Rect(close ? 0 : (double)full.X / W, Math.Min((double)y0 / H, 1 - bh), bw, bh);
        if (x1 - x0 > pick.A) { pick.B = Math.Min(H, pick.B * (x1 - x0) / pick.A); pick.A = x1 - x0; }
        // Leave a little air around what we found, without leaving the picture.
        double pw = Math.Min(bw, pick.A * 1.16 / W), ph = Math.Min(bh, pick.B * 1.16 / H), px0 = (x0 - pick.A * 0.08) / W, py0 = (y0 - pick.B * 0.08) / H;
        return new Rect(Math.Max(0, Math.Min(1 - pw, px0)), Math.Max(0, Math.Min(1 - ph, py0)), pw, ph);
    }

    /// <summary>The smallest frame around everything that is drawn.</summary>
    static (int Left, int Top, int Right, int End) Content(Func<int, int, int, int, double> energy, int w, int h)
    {
        int left = 0, top = 0, right = w, end = h; while (left < right - 4 && energy(left, 0, 1, h) <= 0) left++; while (right > left + 4 && energy(right - 1, 0, 1, h) <= 0) right--;
        while (top < end - 4 && energy(0, top, w, 1) <= 0) top++; while (end > top + 4 && energy(0, end - 1, w, 1) <= 0) end--; return (left, top, right, end);
    }
}

/// <summary>Draws a small item: a crop of its picture, or a cover where the name is the picture.</summary>
static class Mini
{
    /// <summary>Width to height of a cell on the wall. The picture in the taskbar has the same proportions, so the same crop serves both.</summary>
    public const double Ratio = 128.0 / 86;

    /// <summary>The picture, filling the shape. "part" is the area to show, in fractions.</summary>
    public static void Picture(DrawingContext dc, ImageSource pic, Rect part, Rect r, double radius, double dpi, bool edge = true)
    {
        var f = part.IsEmpty || part.Width <= 0 ? new Rect(0, 0, 1, 1) : part;
        var fill = new ImageBrush(pic) { Viewbox = f, Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        RenderOptions.SetBitmapScalingMode(fill, BitmapScalingMode.HighQuality); var shape = Shapes.Soft(r, radius);
        // Transparent pictures need something behind them.
        dc.DrawGeometry(Look.Get("Paper"), null, shape); dc.DrawGeometry(fill, null, shape);
        if (edge) Edge(dc, r, radius, dpi, "PictureEdge");
    }

    /// <summary>A very wide capture, readable: it starts at its left and lies on its own colours instead of being cut above and below.</summary>
    public static void Banner(DrawingContext dc, BitmapSource pic, double aspect, Rect r, double radius, double dpi)
    {
        double high = Math.Min(r.Height, Math.Max(r.Width / aspect, r.Height * 0.68)), part = Math.Min(1, r.Width / (high * aspect)), y = r.Y + (r.Height - high) / 2; var (top, end) = Margins(pic);
        dc.PushClip(Shapes.Soft(r, radius)); dc.DrawRectangle(new SolidColorBrush(top), null, new Rect(r.X, r.Y, r.Width, r.Height / 2)); dc.DrawRectangle(new SolidColorBrush(end), null, new Rect(r.X, r.Y + r.Height / 2, r.Width, r.Height / 2));
        var fill = new ImageBrush(pic) { Viewbox = new Rect(0, 0, part, 1), Stretch = Stretch.Fill }; RenderOptions.SetBitmapScalingMode(fill, BitmapScalingMode.HighQuality); dc.DrawRectangle(fill, null, new Rect(r.X, y, r.Width, high)); dc.Pop(); Edge(dc, r, radius, dpi, "PictureEdge");
    }

    /// <summary>The average colours of the first and the last row of a picture.</summary>
    static (Color Top, Color End) Margins(BitmapSource s)
    {
        var c = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0); int w = c.PixelWidth; var px = new byte[w * 4];
        Color Row(int y) { c.CopyPixels(new Int32Rect(0, y, w, 1), px, w * 4, 0); long b = 0, g = 0, r = 0; for (var i = 0; i < w; i++) { b += px[i * 4]; g += px[i * 4 + 1]; r += px[i * 4 + 2]; } return Color.FromRgb((byte)(r / w), (byte)(g / w), (byte)(b / w)); }
        return (Row(0), Row(c.PixelHeight - 1));
    }

    public static void Edge(DrawingContext dc, Rect r, double radius, double dpi, string key, double size = 1)
    {
        var t = Math.Max(1, Math.Round(size * dpi)) / dpi; r.Inflate(-t / 2, -t / 2);
        dc.DrawGeometry(null, new Pen(Look.Get(key), t), Shapes.Soft(r, Math.Max(0, radius - t / 2)));
    }

    public static void Draw(DrawingContext dc, Item item, Rect r, double radius, double dpi) { if (item == null) return; if (item.Thumb is BitmapSource pic && item.HasPicture) Picture(dc, pic, item.Focus, r, radius, dpi); else Covers.Tag(dc, item, r, radius, dpi); }
}

/// <summary>Breaks and shortens names the way people read them.</summary>
static class Names
{
    /// <summary>"invoice-of-december-final-version.pdf" becomes "invoice-of-dec…version.pdf".</summary>
    public static string Fit(string t, Func<string, double> measure, double width)
    {
        if (string.IsNullOrEmpty(t) || measure(t) <= width) return t ?? "";
        int low = 1, high = t.Length - 1, cut = 0, from = t.Length; var best = "…";
        while (low <= high)
        {
            // A little less than half goes to the end, which holds the version and the extension.
            var keep = (low + high) / 2; var tail = Math.Max(1, keep * 2 / 5); var head = Math.Max(0, keep - tail);
            var s = t.Substring(0, head).TrimEnd() + "…" + t.Substring(t.Length - tail);
            if (measure(s) <= width) { best = s; cut = head; from = t.Length - tail; low = keep + 1; } else high = keep - 1;
        }
        // "Photographs…site" rather than "Photograph…g site": the end starts with a whole word when one is near, and the beginning takes the room.
        var gap = from < t.Length && t[from - 1] != ' ' ? t.IndexOf(' ', from, Math.Min(4, t.Length - from)) : -1; if (gap < 0 || gap == t.Length - 1) return best;
        string With(int n) => t.Substring(0, n).TrimEnd() + "…" + t.Substring(gap + 1); while (cut < gap && measure(With(cut + 1)) <= width) cut++; return With(cut);
    }

    static readonly char[] Between = { ' ', '-', '_', '.' };

    /// <summary>The end of a name, from the start of a word when that keeps most of it: "…final-version".</summary>
    public static string End(string t, Func<string, double> measure, double width)
    {
        if (measure(t) <= width) return t;
        int low = 1, high = t.Length - 1; while (low < high) { var half = (low + high) / 2; if (measure("…" + t.Substring(half)) <= width) high = half; else low = half + 1; }
        var word = t.IndexOfAny(Between, low - 1) + 1; if (word > 0 && word < t.Length && word - low <= (t.Length - low) / 2) low = word;
        while (low < t.Length - 1 && Array.IndexOf(Between, t[low]) >= 0) low++;
        return "…" + t.Substring(low);
    }

    /// <summary>A name in at most this many lines. Too long, it loses its middle: the last line keeps its end, which is what tells two versions apart.</summary>
    public static List<string> Lines(string t, Func<string, double> measure, double width, int most)
    {
        var l = Wrap(t, measure, width, most); if (l.Count <= most) return l.Select(x => x.Text).ToList();
        var r = l.Take(most).Select(x => x.Text).ToList(); r[most - 1] = End(t.Substring(l[most - 1].Start), measure, width); if (most < 2 || !r[most - 1].StartsWith("…")) return r;
        // One sign for one cut, at the end of the line before.
        var head = r[most - 2].TrimEnd(Between); while (head.Length > 1 && measure(head + "…") > width) head = head.Substring(0, head.Length - 1).TrimEnd(Between); r[most - 2] = head + "…"; r[most - 1] = r[most - 1].Substring(1); return r;
    }

    /// <summary>
    /// Cuts a name into lines after a space, a hyphen, an underscore or a dot, and in the middle of a word only when it has to.
    /// Each line comes with the place where it starts in the name. Stops once there are more than "most" lines.
    /// </summary>
    public static List<(int Start, string Text)> Wrap(string t, Func<string, double> measure, double width, int most = int.MaxValue)
    {
        var lines = new List<(int, string)>(); var start = 0;
        while (start < t.Length && lines.Count <= most)
        {
            // The longest piece that fits, found by halves: measuring is what costs.
            int low = 1, high = t.Length - start, fit = 1;
            while (low <= high) { var half = (low + high) / 2; if (measure(t.Substring(start, half).TrimEnd()) <= width) { fit = half; low = half + 1; } else high = half - 1; }
            var end = start + fit;
            if (end < t.Length) { var cut = t.LastIndexOfAny(Between, end - 1, fit); if (cut >= start) end = cut + 1; }
            // "Step 3 readable - proposals": the dash between two parts says nothing at the end of a line, nor at the start of the next.
            if (start > 0 && end - start > 1 && t[start - 1] == ' ' && t[start] is '-' or '–' && t[start + 1] == ' ') start += 2; var line = t.Substring(start, end - start).TrimEnd(); if (line.EndsWith(" -") || line.EndsWith(" –")) line = line.Substring(0, line.Length - 2).TrimEnd(); if (line.Length > 0) lines.Add((start, line)); start = end;
        }
        return lines;
    }

    const string Day = @"(?:(?<y>(?:19|20)\d\d)[-_. ]?(?<m>0[1-9]|1[0-2])[-_. ]?(?<d>0[1-9]|[12]\d|3[01])|(?<d>0[1-9]|[12]\d|3[01])[-_.](?<m>0[1-9]|1[0-2])[-_.](?<y>(?:19|20)\d\d))(?:[-_ T]+\d\d[-_.h:]?\d\d(?:[-_.m:]?\d\d)?)?";
    static readonly Regex DayFirst = new("^" + Day + @"[\s\-–—_.]+(?=.*\p{L})", RegexOptions.CultureInvariant), DayLast = new(@"(?<=\p{L}.*)[\s\-–—_.(]+" + Day + @"\)?(?= \(\d+\)$|$)", RegexOptions.CultureInvariant);

    /// <summary>
    /// The same without its date, when it only repeats the line under the cover. A row of names that all begin alike tells nothing.
    /// Any other date stays: that of an invoice matters.
    /// </summary>
    public static string Short(Item i)
    {
        var n = Bare(i); if (i.Kind == ItemKind.Screenshot) return n;
        foreach (var r in new[] { DayFirst, DayLast }) n = r.Replace(n, m => DateTime.TryParse(m.Groups["y"].Value + "-" + m.Groups["m"].Value + "-" + m.Groups["d"].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && Math.Abs((day - i.When.ToLocalTime().Date).TotalDays) <= 1 ? "" : m.Value);
        return n;
    }

    /// <summary>Name without its extension, which has a place of its own.</summary>
    public static string Bare(Item i) => i.IsFolder || i.Extension.Length is 0 or > 5 ? i.Title : i.Kind == ItemKind.Screenshot ? i.Title : System.IO.Path.GetFileNameWithoutExtension(i.FileName);
}
