using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Pouch;

/// <summary>A word found in a picture: what it says, where it is, and the line it belongs to according to the engine.</summary>
struct Seen
{
    public string Text; public double X, Y, W, H; public int Line;
    public Seen(string text, double x, double y, double w, double h, int line) { Text = text; X = x; Y = y; W = w; H = h; Line = line; }
    public double Mid => Y + H / 2;
    public double End => X + W;
}

/// <summary>
/// Puts the words found in a picture back in reading order. The engine cuts a line wherever there is a wide gap and then reads column by column,
/// which ruins code, terminals and tables. Where the words stand tells how it really was, down to the indentation.
/// </summary>
static class Layout
{
    public static string Text(IReadOnlyList<Seen> words)
    {
        var w = words.Where(x => !string.IsNullOrWhiteSpace(x.Text) && x.W > 0 && x.H > 0).ToList(); if (w.Count == 0) return "";
        var rows = Rows(w); var cell = Cell(w, rows);
        var b = new StringBuilder(); var pitch = Pitch(rows); var left = cell > 0 ? w.Min(x => Start(x, cell)) : 0; double before = double.NaN;
        foreach (var row in cell > 0 || !Columns(rows) ? rows : AsRead(w))
        {
            // A gap as tall as a line was an empty line. More than one says nothing more.
            var y = row.Average(x => x.Mid); if (b.Length > 0) { b.Append('\n'); if (pitch > 0 && Math.Abs(y - before) > pitch * 1.65) b.Append('\n'); } before = y;
            b.Append(cell > 0 ? OnGrid(row, cell, left) : Flowing(row));
        }
        return Digits(b.ToString());
    }

    /// <summary>The engine mixes up 0 and O, 1 and l, and takes a barred 0 for an e. Inside a number there is no doubt: "$38.oo", "43.ee", "1O0", "l.4.2".</summary>
    static string Digits(string t)
    {
        t = Regex.Replace(t, @"(?<![\p{L}\d_])[lI](?=[.,:]\d)|(?<=\d[.,:])[lI](?![\p{L}_])", "1"); t = Regex.Replace(t, @"(?<![\p{L}\d_])[oO](?=[.,:]\d)", "0");
        return Regex.Replace(t, @"(?<=\d[.,:]?)(?<![A-Z]\d)[oO]+(?![\p{L}_])|(?<=\d[.,])[eoO]{2,}(?![\p{L}\d_])", m => new string('0', m.Length));
    }

    /// <summary>What stands at the same height, from left to right, top row first.</summary>
    static List<List<Seen>> Rows(List<Seen> words)
    {
        var rows = new List<List<Seen>>(); var tall = Median(words.Select(x => x.H));
        // The engine is never wrong about words that follow each other closely, so its lines are kept whole.
        foreach (var piece in words.GroupBy(x => x.Line).Select(g => g.OrderBy(x => x.X).ToList()).OrderBy(Middle))
        {
            var y = Middle(piece); var row = rows.LastOrDefault(r => Math.Abs(Middle(r) - y) < Math.Max(tall, 1) * 0.5 && !r.Any(a => piece.Any(c => a.X < c.End - 1 && c.X < a.End - 1)));
            if (row == null) rows.Add(piece); else { row.AddRange(piece); row.Sort((a, c) => a.X.CompareTo(c.X)); }
        }
        return rows.OrderBy(Middle).ToList();
    }

    /// <summary>The height a piece of text stands at. Small signs hang high or low, so tall words decide.</summary>
    static double Middle(List<Seen> row) { var most = row.Max(x => x.H); var tall = row.Where(x => x.H > most * 0.6).ToList(); return tall.Average(x => x.Mid); }

    static double Pitch(List<List<Seen>> rows)
    {
        if (rows.Count < 3) return 0; var steps = rows.Zip(rows.Skip(1), (a, c) => Middle(c) - Middle(a)).Where(d => d > 1).ToList(); if (steps.Count == 0) return 0;
        steps.Sort(); return steps[steps.Count / 4];
    }

    static double Median(IEnumerable<double> n) { var l = n.OrderBy(x => x).ToList(); return l.Count == 0 ? 0 : l[l.Count / 2]; }

    // ---- code and terminals: every letter has the same width

    /// <summary>The width of one letter when they are all as wide, or 0.</summary>
    static double Cell(List<Seen> words, List<List<Seen>> rows)
    {
        var some = words.Where(x => x.Text.Length >= 4).Select(x => x.W / x.Text.Length).ToList(); if (some.Count < 2) return 0;
        // Two or three words may agree by chance: they have to agree more closely.
        var guess = Median(some); var near = guess * (some.Count < 4 ? 0.045 : 0.075); if (some.Count(r => Math.Abs(r - guess) < near) < some.Count * 0.8) return 0;
        // "Hello there" may agree by chance. With so few words, each step from one to the next must be a whole number of letters as well.
        if (some.Count < 4 && rows.Any(r => r.Skip(1).Where((x, i) => { var d = (Start(x, guess) - Start(r[i], guess)) / guess; return Math.Abs(d - Math.Round(d)) > 0.3; }).Any())) return 0;
        // From the start of one word to the start of the next there is a whole number of letters: over many words, that gives the exact width.
        double way = 0; var letters = 0;
        for (var round = 0; round < 3; round++)
        {
            way = 0; letters = 0; foreach (var r in rows) for (var i = 1; i < r.Count; i++) { var d = Start(r[i], guess) - Start(r[i - 1], guess); var n = (int)Math.Round(d / guess); if (n is > 0 and < 60 && Math.Abs(d / guess - n) < 0.3) { way += d; letters += n; } }
            if (letters < 8) return guess; guess = way / letters;
        }
        return guess;
    }

    /// <summary>Where the cell of its first letter begins. Letters stand in the middle of their cell, so a word is best placed by its own middle.</summary>
    static double Start(Seen x, double cell) { var wide = x.Text.Length * cell; return Math.Abs(x.W - wide) < cell * 1.2 ? x.X + x.W / 2 - wide / 2 : x.X - cell * 0.12; }

    static string OnGrid(List<Seen> row, double cell, double left)
    {
        var b = new StringBuilder(); double end = double.NegativeInfinity;
        foreach (var x in row)
        {
            var at = (int)Math.Round((Start(x, cell) - left) / cell);
            // Two signs that touch are one word, whatever the count says. Two that do not are two.
            if (at > b.Length) b.Append(' ', at - b.Length); else if (b.Length > 0 && x.X - end > cell * 0.8) b.Append(' ');
            b.Append(x.Text); end = x.End;
        }
        return b.ToString().TrimEnd();
    }

    // ---- letters taken for others

    const string Low = "acemnorsuvwxz", Tall = "ABDEFGHKLMNPRTUVXZ12346789bdhk";

    /// <summary>
    /// The 0 of code fonts is crossed or dotted, and the engine takes it for an e: "ex8ee7eees". The height gives it away: an e is as low as an x, a 0 as tall as an H.
    /// "ink" tells where the ink begins and ends between two sides, from one height to another, all in pixels of the picture. Null when there is none.
    /// </summary>
    public static List<Seen> Measured(List<Seen> words, Func<double, double, double, double, (double Top, double End)?> ink)
    {
        var some = words.Where(x => !string.IsNullOrWhiteSpace(x.Text) && x.W > 0 && x.H > 0).ToList(); if (some.Count == 0) return words; var cell = Cell(some, Rows(some)); if (cell == 0 || some.Count(x => x.Text.Length >= 4) < 4) return words;
        var highs = words.Select(x =>
        {
            // Only when every letter has its place. With one missed or one too many, each would be measured for its neighbour.
            var at = Start(x, cell); if ((x.W - x.Text.Length * cell) / cell is < -0.95 or > 0.45) return null;
            return x.Text.Select((_, n) => ink(at + (n + 0.1) * cell, at + (n + 0.9) * cell, x.Y - x.H * 0.15, x.Y + x.H * 1.15) is { } i ? i.End - i.Top : 0).ToArray();
        }).ToList();
        double Usual(string of) => Median(words.SelectMany((x, n) => highs[n] == null ? new double[0] : x.Text.Select((c, k) => of.IndexOf(c) >= 0 ? highs[n][k] : 0).Where(h => h > 0)));
        double low = Usual(Low), tall = Usual(Tall); if (low == 0 || tall - low < Math.Max(1, low * 0.12)) return words; var middle = (low + tall) / 2;
        // In many code fonts an l stands a little higher than a 1, and a bar goes past both ends of either.
        double high = Usual("bdhk"), digit = Usual("23456789ABDEFGHKMNPRTUVXZ"); var steps = digit > 0 && high - digit >= Math.Max(0.8, digit * 0.05);
        return words.Select((x, n) =>
        {
            if (highs[n] == null) return x; var t = x.Text.ToCharArray();
            for (var k = 0; k < t.Length; k++)
            {
                var h = highs[n][k]; if (t[k] is '1' or 'l' or 'I' && h > Math.Max(high, tall) * 1.15) { t[k] = '|'; continue; }
                if (steps && t[k] is '1' or 'l' or 'I') { t[k] = h > (high + digit) / 2 ? 'l' : t[k] == 'l' ? '1' : t[k]; continue; }
                if (h < low * 0.7 || h > tall * 1.3) continue;
                // With its accent an é is as tall as a 0, so it only is one inside a number.
                var counts = k > 0 && char.IsDigit(t[k - 1]) || k + 1 < t.Length && char.IsDigit(t[k + 1]);
                if (h > middle) t[k] = t[k] switch { 'e' or 'a' or 'ø' => '0', 'ê' or 'é' or 'è' or 'ë' or 'â' or 'à' or 'ö' or 'ô' when counts => '0', 'o' => 'O', 'c' or 's' or 'v' or 'w' or 'x' or 'z' => char.ToUpperInvariant(t[k]), _ => t[k] };
                else t[k] = t[k] switch { '0' or 'O' or 'Q' => 'o', 'C' or 'S' or 'V' or 'W' or 'X' or 'Z' => char.ToLowerInvariant(t[k]), _ => t[k] };
            }
            x.Text = Regex.Replace(new string(t), @"[\p{L}\d]+", m => Sure(m.Value)); return x;
        }).ToList();
    }

    /// <summary>S and 5, O and 0, l and 1 are of the same height: what stands around them decides.</summary>
    static string Sure(string t)
    {
        // A number in hexadecimal, or the name of a commit, knows no other letters than a to f.
        if (Regex.IsMatch(t, "^SOO+$")) return Swap(t); if (Regex.IsMatch(t, @"^0[xX][\da-fA-FSOlI]+$")) return "0x" + Swap(t.Substring(2)); if (t.Length > 6 && t.Any(char.IsDigit) && Regex.IsMatch(t, @"^[\da-fSOlI]+$") && t.Count(char.IsDigit) * 3 > t.Length) return Swap(t);
        // But S3, S24, O2 and H2O are names.
        t = Regex.Replace(t, @"(?<!\p{L})S(?=00|\d{3,}(?!\p{L}))|(?<=\d)S(?!\p{L})", "5"); t = Regex.Replace(t, @"(?<=\d)(?<![A-Z]\d)O+(?![\p{Ll}])|(?<!\p{L})O(?=\d{2,}(?!\p{L}))", m => new string('0', m.Length)); t = Regex.Replace(t, @"(?<=\d)[lI](?!\p{L})(?<=\d\d[lI])", "1");
        // "10ca1host": a word with no other digit than 1 and 0 has none at all.
        return t.Length > 4 && t.Count(char.IsLetter) * 3 > t.Length * 2 && t.Where(char.IsDigit).All(c => c == '1') && !char.IsDigit(t[t.Length - 1]) ? t.Replace('1', 'l') : t;
    }
    static string Swap(string t) => t.Replace('S', '5').Replace('O', '0').Replace('l', '1').Replace('I', '1');

    /// <summary>What a second reading saw where the first one saw nothing, or only the beginning of a word.</summary>
    public static List<Seen> Both(List<Seen> first, List<Seen> second)
    {
        var all = first.ToList(); var lines = first.Count == 0 ? 0 : first.Max(x => x.Line) + 1; bool Over(Seen a, Seen b) => a.X < b.End - 1 && b.X < a.End - 1 && a.Y < b.Y + b.H - 1 && b.Y < a.Y + a.H - 1;
        foreach (var x in second)
        {
            var under = first.Where(y => Over(x, y)).ToList(); var part = x.H * 0.4; if (under.Count > 0 && (x.W < under.Sum(y => y.W) * 1.25 || x.X > under.Min(y => y.X) + part || x.End < under.Max(y => y.End) - part)) continue;
            foreach (var y in under) all.Remove(y);
            // Where nothing was seen, it belongs to the line of its closest neighbour.
            var beside = all.Where(y => Math.Abs(y.Mid - x.Mid) < Math.Max(x.H, y.H) * 0.5 && Math.Max(y.X - x.End, x.X - y.End) < x.H * 2).OrderBy(y => Math.Max(y.X - x.End, x.X - y.End)).ToList();
            var more = x; more.Line = under.Count > 0 ? under[0].Line : beside.Count > 0 ? beside[0].Line : x.Line + lines; all.Add(more);
        }
        return all;
    }

    // ---- everything else

    /// <summary>Two columns of running text are read one after the other. Labels and their values are read across.</summary>
    static bool Columns(List<List<Seen>> rows) => rows.Count(r => { var p = r.GroupBy(x => x.Line).ToList(); return p.Count > 1 && p.Count(g => g.Count() >= 4) > 1; }) >= 4;
    static List<List<Seen>> AsRead(List<Seen> words) => words.GroupBy(x => x.Line).OrderBy(g => g.Key).Select(g => g.OrderBy(x => x.X).ToList()).ToList();

    static string Flowing(List<Seen> row)
    {
        var b = new StringBuilder(); var tall = Median(row.Select(x => x.H));
        for (var i = 0; i < row.Count; i++)
        {
            if (i > 0)
            {
                var gap = row[i].X - row[i - 1].End;
                // A wide gap separates two cells of a table: with a tab, they stay two cells in a spreadsheet.
                if (row[i].Line != row[i - 1].Line && gap > tall * 1.6) b.Append('\t'); else if (gap > tall * 0.11 || row[i].Line == row[i - 1].Line && !Clings(row[i - 1].Text, row[i].Text)) b.Append(' ');
            }
            b.Append(row[i].Text);
        }
        return b.ToString();
    }

    /// <summary>The engine puts a space around the dots of "cart.ts" and "$38.00". Tight against its neighbours, a sign belongs to them.</summary>
    static bool Clings(string a, string c) => !char.IsLetterOrDigit(a[a.Length - 1]) || !char.IsLetterOrDigit(c[0]);
}

/// <summary>Finds the ink of a letter in the pixels of a picture.</summary>
static class Ink
{
    /// <summary>"px" holds four bytes for each pixel. The ground is the colour just above and below the box.</summary>
    public static Func<double, double, double, double, (double, double)?> In(byte[] px, int wide, int high) => (left, right, top, end) =>
    {
        int x0 = Math.Max(0, (int)Math.Round(left)), x1 = Math.Min(wide - 1, (int)Math.Round(right) - 1), y0 = Math.Max(0, (int)Math.Floor(top)), y1 = Math.Min(high - 1, (int)Math.Ceiling(end)); if (x1 < x0 || y1 <= y0) return null;
        int Off(int x, int y, int gx, int gy) { int a = (y * wide + x) * 4, g = (gy * wide + gx) * 4; return Math.Abs(px[a] - px[g]) + Math.Abs(px[a + 1] - px[g + 1]) + Math.Abs(px[a + 2] - px[g + 2]); }
        var most = 0; for (var y = y0; y <= y1; y++) for (var x = x0; x <= x1; x++) most = Math.Max(most, Off(x, y, x0, y0)); if (most < 90) return null;
        int first = -1, last = -1, above = -1, bars = 0;
        for (var y = y0; y <= y1; y++)
        {
            var n = 0; for (var x = x0; x <= x1; x++) if (Off(x, y, x0, y0) * 5 > most * 2) n++; if (n == 0) continue;
            if (first < 0) first = y; if (last >= 0 && y > last + 1) { above = last; bars = 0; }
            if (n < x1 - x0 + 1) bars = -99; else bars++; last = y;
        }
        // A line under a link goes from one side to the other, clear of the letter: it is no part of it.
        if (above >= 0 && bars > 0) last = above;
        return first < 0 ? null : (first, last + 1);
    };
}
