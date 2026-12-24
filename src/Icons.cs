using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Pouch;

/// <summary>One icon for each family of files: a sheet of paper in the colour people know it by, and a sign that says what is on it.</summary>
static class FileIcons
{
    // The kinds, the colour from top to foot, the sign.
    static readonly (string Kinds, string Top, string Foot, string Sign)[] Families =
    {
        ("html htm xhtml mhtml url", "#FF9A5C", "#F2622E", "web"), ("md txt rtf log tex markdown", "#A5B0C2", "#75829A", "text"), ("doc docx odt pages", "#5AA2FF", "#2166E8", "text"), ("csv tsv xls xlsx xlsm ods numbers", "#45CC7F", "#149652", "table"),
        ("pdf", "#FF7468", "#E1352B", "pdf"), ("ppt pptx odp key", "#FFB04A", "#EE7F14", "pie"), ("zip rar 7z tar gz tgz iso cab", "#FBCB52", "#E39C10", "zip"), ("mp3 wav flac m4a ogg aac", "#FF7CB4", "#E93A84", "note"), ("mp4 mov mkv avi webm wmv m4v", "#B98BFF", "#7C46EE", "play"),
        ("js ts jsx tsx json jsonl xml yaml yml toml ini css scss py ipynb cs java c cpp h go rs php rb sh ps1 bat cmd sql vue lua", "#8C93FF", "#5257E6", "code"), ("exe msi msix appx apk dmg jar vsix dll", "#54CBD8", "#1793A6", "app"),
        ("svg psd ai eps fig sketch xd glb obj stl", "#E08BFF", "#A93FDC", "pen"), ("ttf otf woff woff2", "#8A93A3", "#4F5868", "font"), ("png jpg jpeg gif webp bmp heic avif tif tiff ico", "#6CC5F7", "#2F8EE0", "view"),
    };
    static readonly Dictionary<string, int> family = Families.SelectMany((f, n) => f.Kinds.Split(' ').Select(k => (k, n))).ToDictionary(x => x.k, x => x.n, StringComparer.OrdinalIgnoreCase);

    // A box of 24 by 30, white strokes with round ends. The first number is their thickness, and a "!" fills the shape as well.
    const string Page = "M5.4,0 H14.4 C15.5,0 16.5,0.4 17.3,1.2 L22.8,6.7 C23.6,7.5 24,8.5 24,9.6 V24.6 A5.4,5.4 0 0 1 18.6,30 H5.4 A5.4,5.4 0 0 1 0,24.6 V5.4 A5.4,5.4 0 0 1 5.4,0 Z", Fold = "M15.2,0.1 C16,0.3 16.7,0.6 17.3,1.2 L22.8,6.7 C23.4,7.3 23.7,8 23.9,8.8 H18.8 A3.6,3.6 0 0 1 15.2,5.2 Z";
    static readonly Dictionary<string, string> Signs = new()
    {
        ["web"] = "1.35 M17.8,19 A5.8,5.8 0 1 1 6.2,19 A5.8,5.8 0 1 1 17.8,19 Z M14.4,19 A2.4,5.8 0 1 1 9.6,19 A2.4,5.8 0 1 1 14.4,19 Z M6.3,19 H17.7", ["text"] = "1.8 M6.6,14.6 H17.4 M6.6,18.9 H17.4 M6.6,23.2 H12.8",
        ["table"] = "1.35 M7.8,13.6 H16.2 A1.8,1.8 0 0 1 18,15.4 V22.4 A1.8,1.8 0 0 1 16.2,24.2 H7.8 A1.8,1.8 0 0 1 6,22.4 V15.4 A1.8,1.8 0 0 1 7.8,13.6 Z M6,17.2 H18 M6,20.7 H18 M10.4,17.2 V24.2", ["pie"] = "1.4! M11,14.2 A5.4,5.4 0 1 0 17,20.2 H11 Z M14.2,12.8 A4.4,4.4 0 0 1 18.6,17.1 H14.2 Z",
        ["pdf"] = "1.45 M5.7,21.3 V16.7 H7.1 A1.35,1.35 0 0 1 7.1,19.4 H5.7 M10.5,16.7 H11.6 A2.25,2.3 0 0 1 11.6,21.3 H10.5 Z M18.2,16.7 H16 V21.3 M16,19.1 H17.9", ["zip"] = "1.8 M12.9,3.2 H14 M10,6 H11.1 M12.9,8.8 H14 M10,11.6 H11.1 M12.9,14.4 H14 M10.6,18 H13.4 V22.2 A1.4,1.4 0 0 1 10.6,22.2 Z",
        ["note"] = "1.8 M9.8,22.4 V14.8 L16.8,13.3 V20.9 M9.8,22.4 A1.7,1.7 0 1 1 6.4,22.4 A1.7,1.7 0 1 1 9.8,22.4 Z M16.8,20.9 A1.7,1.7 0 1 1 13.4,20.9 A1.7,1.7 0 1 1 16.8,20.9 Z", ["play"] = "1.4! M9.6,14.4 L16.8,18.9 L9.6,23.4 Z", ["code"] = "1.8 M8.8,15.4 L5.4,19 L8.8,22.6 M15.2,15.4 L18.6,19 L15.2,22.6 M13.2,14.4 L10.8,23.6",
        ["app"] = "1.8 M12,12.6 V19.8 M8.6,16.7 L12,20.1 L15.4,16.7 M7,24 H17", ["pen"] = "1.8 M7.4,22.6 C8.6,15.4 15.4,22.6 16.6,15.4 M7.6,23.4 A1,1 0 1 1 5.6,23.4 A1,1 0 1 1 7.6,23.4 Z M18.4,14.6 A1,1 0 1 1 16.4,14.6 A1,1 0 1 1 18.4,14.6 Z", ["font"] = "1.8 M6.8,23.8 L12,13 L17.2,23.8 M8.7,20 H15.3", ["view"] = "1.5 M5.6,23.6 L9.8,17.8 L12.6,21.4 L14.6,19 L18.4,23.6 Z M16.6,15 A1.1,1.1 0 1 1 14.4,15 A1.1,1.1 0 1 1 16.6,15 Z",
    };
    static readonly Dictionary<(string, bool), Drawing> made = new();

    static Drawing Make(string kind, bool peeking)
    {
        Brush Fall(string top, string foot) => new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(foot), 90); void Fill(DrawingContext to, Brush b, string shape) => to.DrawGeometry(b, null, Geometry.Parse(shape));
        var g = new DrawingGroup(); var dc = g.Open();
        if (kind == Folder)
        {
            Fill(dc, Fall("#5FB4F5", "#3F97E6"), "M4.4,3 H10.4 C11.6,3 12.7,3.5 13.5,4.3 L15,5.8 H27.6 A4.4,4.4 0 0 1 32,10.2 V22 H0 V7.4 A4.4,4.4 0 0 1 4.4,3 Z"); Fill(dc, Fall("#8FD0FF", "#5DB2F8"), "M4.4,9.6 H27.6 A4.4,4.4 0 0 1 32,14 V22.6 A4.4,4.4 0 0 1 27.6,27 H4.4 A4.4,4.4 0 0 1 0,22.6 V14 A4.4,4.4 0 0 1 4.4,9.6 Z");
        }
        else
        {
            var (_, top, foot, sign) = family.TryGetValue(kind, out var n) ? Families[n] : ("", "#C3C7D0", "#9AA0AD", null); Fill(dc, Fall(top, foot), Page); Fill(dc, new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), Fold);
            if (sign != null)
            {
                var s = Signs[sign]; var at = s.IndexOf(' '); var full = s[at - 1] == '!'; var thick = double.Parse(s.Substring(0, full ? at - 1 : at), System.Globalization.CultureInfo.InvariantCulture);
                if (peeking) dc.PushTransform(new TranslateTransform(0, sign == "zip" ? 0 : -4));
                dc.DrawGeometry(full ? Brushes.White : null, new Pen(Brushes.White, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(s.Substring(at + 1))); if (peeking) dc.Pop();
            }
        }
        dc.Close(); g.Freeze(); return g;
    }

    /// <summary>What tells the icon of a folder from the one of a file: no extension can hold this sign.</summary>
    public const string Folder = "/";
    public static string Kind(Item i) => i.IsFolder ? Folder : i.Extension;

    public static double Width(string kind, double high) => high * (kind == Folder ? 1 : 0.8);

    /// <summary>"peeking" is for the pocket, which hides the foot of the sheet: the sign stands higher on it.</summary>
    public static void Draw(DrawingContext dc, string kind, Point at, double high, bool peeking = false)
    {
        // Every unknown kind shares one icon.
        if (kind != Folder && !family.ContainsKey(kind)) kind = ""; var key = (kind, peeking); if (!made.TryGetValue(key, out var d)) made[key] = d = Make(kind, peeking);
        // A folder is wider than it is high: it stands in the middle of the same height.
        var k = kind == Folder ? high / 32 : high / 30; dc.PushTransform(new MatrixTransform(k, 0, 0, k, at.X, at.Y + (kind == Folder ? k : 0))); dc.DrawDrawing(d); dc.Pop();
    }
}
