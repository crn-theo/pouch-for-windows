using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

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
        t = Codes(t); t = Regex.Replace(t, @"(?<![\p{L}\d_])I(?=0+(?![\p{L}\d]))|(?<=(?<![\p{L}\d_])v?)[lI](?=[.,:]\d)|(?<=\d[.,:])[lI](?![\p{L}_])", "1"); t = Regex.Replace(t, @"(?<![\p{L}\d_])[oO](?=[.,:]\d)", "0");
        // "The name •total' does not exist": a quotation mark that opens a word stands high and small like a bullet, but a bullet has a space after it and nothing to close.
        t = Regex.Replace(t, @"(?<!\S)•(?=[\w.$/@-]+'(?!\p{L}))", "'");
        return Regex.Replace(t, @"(?<=\d[.,:]?)(?<![A-Z]\d)[oO]+(?![\p{L}_])|(?<=\d[.,])[eoOØø]{2,}(?![\p{L}\d_])", m => new string('0', m.Length));
    }

    /// <summary>The 0 of code fonts is crossed, and the engine takes it for an Ø, a € or an @, and an open 4 for a U. In a number, a code or an address there is no doubt.
    /// København, 50øre, Ø12 (a diameter), 12€50 and me@10.0.0.1 stay what they are.</summary>
    internal static string Codes(string t)
    {
        // Most words hold nothing to put right.
        if (!t.Any(c => char.IsDigit(c) || c is 'Ø' or 'ø' or '€' or '@' or ':') && t.IndexOf(".O", StringComparison.Ordinal) < 0) return t; string Each(string rule) => t = Regex.Replace(t, rule, m => Swap(m.Value));
        // The slashes of an address with a line under it look like brackets. One that never closes is none.
        t = Regex.Replace(t, @"\b(https?|ftp|wss?)(:/[(|/]|:/\[(?![\da-fA-F]*:)|:[(|]/|:/|:,?'/|[•.][.']//)(?=[\p{L}\d\[])", "$1://"); t = Regex.Replace(t, @"(?<=\b(https?|ftp)://[^\s()]*)\((?=\w[^\s()]*(\s|$))", "/");
        // An address of four numbers. An identifier in five parts, or a long number in hexadecimal: they know no letter after f.
        Each($@"(?<![\p{{L}}\d.])(?=[^\s]*[\dØø])(?![€@]){Num}{{1,3}}(\.{Num}{{1,3}}){{3}}(?![\p{{L}}\d])");
        t = Regex.Replace(t, $@"(?<![\p{{L}}\d])({Hex}{{8}}(-{Hex}{{4}}){{3}}-{Hex}{{12}}|{Hex}{{7,}})(?![\p{{L}}\d])", m => m.Value.Count(c => char.IsDigit(c) || Crossed.IndexOf(c) >= 0) * 3 > m.Length && m.Value.Any(char.IsDigit) && m.Value.Any(c => Crossed.IndexOf(c) >= 0) ? Swap(m.Value) : m.Value);
        // 0x80070005 and 1.0.0, whose first letters say what they are.
        t = Regex.Replace(t, $@"(?<![\p{{L}}\d])[0OoØø@]x(?=[^\s]*\d)([\dA-Fa-fSOolIØø€@Uuq]{{4,}})(?![\p{{L}}\d])", m => "0x" + Swap(m.Groups[1].Value)); Each(@"(?<![\p{L}\d.])(?=[\w.]*\d|[IlO]\.O\.O)[IlOØø\d]{1,3}(\.[IOØø\d]{1,3}){2}(?![\p{L}\d]|\.\p{L})");
        // A number that begins with a digit, or goes on after a sign. 500. The end of a code in capitals.
        Each(@"(?<![\p{L}\d])((?<=\d[.,:_-])|(?=\d))(?=[^\s]*[Øø])[\dSOØøI]+(?![\p{L}\d])"); Each(@"(?<![\p{L}\d])S(?=O*[Øø0])[OØø0]{2,}(?![\p{L}\d])"); Each(@"(?<=(?<![\p{L}\d])[A-Z]{2,}?)(?=[OI]*[\dØ])(?=[OI\d]*Ø)[OØI\d]*\d[OØI\d]*(?![\p{L}\d])");
        Each(@"(?<![\p{L}\d])[Øø@](?=[xX][\da-fA-FØø€@]{2}|[.,]\d)|(?<=[.,:_-])[Øø](?=[.,:_-])|(?<=\d)(Ø+|ø+(?=[^\p{L}]|[a-f]|$))");
        Each(@"(?<=(?<![\p{L}\d])\p{L}?\d+)@+(?![\p{L}@]|\d+\.\d|\dx)|(?<=[A-Z.,:-])@+(?=\d+(?![\d.]))|(?<=\d)€€+|(?<=\d)€(?=\d(?!\d)|\d{3}|\d*[a-f])|(?<=\d)[Uuq]+(?=\d)|(?<=\d[-_])(?![€@]\d)(?=[^\s]*\d)[\dOØ€@Uu]{3,}(?![\p{L}\d])"); return t;
    }
    const string Num = "[\\dSOØøIl€@]", Hex = "[\\da-fSOolIØø€@Uuq]"; const string Crossed = "Øø€@Uuq";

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
        // A dash of a code font is as wide as its letter, and is taken for a long one: "invoice—2026".
        return Regex.Replace(b.ToString().TrimEnd(), @"(?<=\d)—(?=[\p{L}\d])|(?<=\p{L})—(?=\d)", "-");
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
            // The ä of Gäste is as tall as a 0 too. A word holds a number when it has a digit, or nothing but what a digit can look like: "see" for 500.
            var codes = new bool[t.Length]; foreach (Match m in Regex.Matches(x.Text, @"[\p{L}\d]+")) if (Regex.IsMatch(m.Value, @"\d|^[seaolugqSOIUøØ]+$|^[eaoø]x[seaolugqSOIUøØ]{4,}$")) for (var k = 0; k < m.Length; k++) codes[m.Index + k] = true;
            for (var k = 0; k < t.Length; k++)
            {
                var h = highs[n][k]; if (t[k] is '1' or 'l' or 'I' && h > Math.Max(high, tall) * 1.15) { t[k] = '|'; continue; }
                if (steps && t[k] is '1' or 'l' or 'I') { t[k] = h > (high + digit) / 2 ? 'l' : t[k] == 'l' ? '1' : t[k]; continue; }
                if (h < low * 0.7 || h > tall * 1.3) continue;
                // With its accent an é is as tall as a 0, so it only is one inside a number.
                var counts = k > 0 && char.IsDigit(t[k - 1]) || k + 1 < t.Length && char.IsDigit(t[k + 1]);
                if (h > middle) t[k] = t[k] switch { 'e' or 'a' when codes[k] => '0', 'ê' or 'é' or 'è' or 'ë' or 'â' or 'à' or 'ö' or 'ô' or 'û' when counts => '0', 'o' => 'O', 'c' or 's' or 'v' or 'w' or 'x' or 'z' => char.ToUpperInvariant(t[k]), _ => t[k] };
                else t[k] = t[k] switch { '0' or 'O' or 'Q' => 'o', 'C' or 'S' or 'V' or 'W' or 'X' or 'Z' => char.ToLowerInvariant(t[k]), _ => t[k] };
            }
            x.Text = Regex.Replace(Codes(new string(t)), @"[\p{L}\d]+", m => Sure(m.Value)); return x;
        }).ToList();
    }

    /// <summary>S and 5, O and 0, l and 1 are of the same height: what stands around them decides.</summary>
    static string Sure(string t)
    {
        if (!t.Any(char.IsDigit) && !t.StartsWith("SOO", StringComparison.Ordinal)) return t;
        // A number in hexadecimal, or the name of a commit, knows no other letters than a to f.
        if (Regex.IsMatch(t, "^SOO+$")) return Swap(t); if (Regex.IsMatch(t, @"^0[xX][\da-fA-FSOlI]+$")) return "0x" + Swap(t.Substring(2)); if (t.Length > 6 && t.Any(char.IsDigit) && Regex.IsMatch(t, @"^[\da-fSOlI]+$") && t.Count(char.IsDigit) * 3 > t.Length) return Swap(t);
        // But S3, S24, O2 and H2O are names.
        t = Regex.Replace(t, @"(?<!\p{L})S(?=00|\d{3,}(?!\p{L}))|(?<=\d)S(?!\p{L})", "5"); t = Regex.Replace(t, @"(?<=\d)(?<![A-Z]\d)O+(?![\p{Ll}])|(?<!\p{L})O(?=\d{2,}(?!\p{L}))", m => new string('0', m.Length)); t = Regex.Replace(t, @"(?<=\d)[lI](?!\p{L})(?<=\d\d[lI])", "1");
        // "10ca1host": a word with no other digit than 1 and 0 has none at all.
        return t.Length > 4 && t.Count(char.IsLetter) * 3 > t.Length * 2 && t.Where(char.IsDigit).All(c => c == '1') && !char.IsDigit(t[t.Length - 1]) ? t.Replace('1', 'l') : t;
    }
    static string Swap(string t) => new(t.Select(c => c switch { 'S' => '5', 'O' or 'o' or 'Ø' or 'ø' or '€' or '@' => '0', 'l' or 'I' => '1', 'U' or 'u' or 'q' => '4', _ => c }).ToArray());

    /// <summary>Two readings of one word seldom go wrong at the same place. In a number, the one that says a digit is right, and a crossed 0 looks like 6, 8 or 9 but they never look like it.
    /// S24, H2O and B2B begin or end with a letter all the same: only one that follows a digit, and more of a number, is in doubt.</summary>
    internal static string Agreed(string a, string b)
    {
        if (a.Length != b.Length || a == b || !a.Any(char.IsDigit)) return a; bool Is(int k, Func<char, bool> what) => k >= 0 && k < a.Length && what(a[k]); bool Digit(int k) => Is(k, char.IsDigit) || k >= 0 && k < b.Length && char.IsDigit(b[k]);
        return new(a.Select((c, k) => !char.IsDigit(b[k]) || !Digit(k - 1) && !Digit(k + 1) ? c : c is '6' or '8' or '9' ? b[k] == '0' ? '0' : c : c is '€' or '@' || char.IsLetter(c) && Digit(k - 1) && (Digit(k + 1) || !Is(k + 1, char.IsLetter) && !Is(k - 2, char.IsLetter)) ? b[k] : c).ToArray());
    }

    /// <summary>What a second reading saw where the first one saw nothing, or only the beginning of a word.</summary>
    public static List<Seen> Both(List<Seen> first, List<Seen> second)
    {
        var seen = first.ToArray(); var gone = new bool[seen.Length]; var more = new List<Seen>(); var lines = first.Count == 0 ? 0 : first.Max(x => x.Line) + 1;
        bool Over(Seen a, Seen b) => a.X < b.End - 1 && b.X < a.End - 1 && Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y) > Math.Max(1, Math.Min(a.H, b.H) * 0.25);
        foreach (var x in second)
        {
            var under = new List<int>(); for (var n = 0; n < seen.Length; n++) if (seen[n].X < x.X + x.W && Over(x, seen[n])) under.Add(n); var part = x.H * 0.4; if (under.Count == 1) seen[under[0]].Text = Agreed(seen[under[0]].Text, x.Text);
            if (under.Count > 0 && (x.W < under.Sum(n => seen[n].W) * 1.25 || x.X > under.Min(n => seen[n].X) + part || x.End < under.Max(n => seen[n].End) - part)) continue; foreach (var n in under) gone[n] = true;
            // Where nothing was seen, it belongs to the line of its closest neighbour.
            var add = x; if (under.Count > 0) add.Line = seen[under[0]].Line;
            else { var beside = seen.Where((_, n) => !gone[n]).Concat(more).Where(y => Math.Abs(y.Mid - x.Mid) < Math.Max(x.H, y.H) * 0.5 && Math.Max(y.X - x.End, x.X - y.End) < x.H * 2).OrderBy(y => Math.Max(y.X - x.End, x.X - y.End)).ToList(); add.Line = beside.Count > 0 ? beside[0].Line : x.Line + lines; }
            more.Add(add);
        }
        return seen.Where((_, n) => !gone[n]).Concat(more).ToList();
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
    static int Off(byte[] px, int a, int g) => Math.Abs(px[a] - px[g]) + Math.Abs(px[a + 1] - px[g + 1]) + Math.Abs(px[a + 2] - px[g + 2]);

    /// <summary>Where something is written that no reading saw: ink away from every word, as high as a line and at least four letters wide. In pixels of the picture, line by line, a dozen at most.</summary>
    public static List<Int32Rect> Missed(List<Seen> words, byte[] px, int wide, int high)
    {
        var tall = Tall(words); var found = new List<Int32Rect>(); if (tall < 5) return found;
        // Seen from afar: cells of half a letter, where something changes from one pixel to the next.
        var c = Math.Max(2, (int)(tall / 2)); int w = (wide + c - 1) / c, h = (high + c - 1) / c; var ink = new bool[w * h]; int Cell(double at, int most) => Math.Max(0, Math.Min(most - 1, (int)at / c));
        for (var y = 1; y < high; y++) for (int x = 1, i = (y * wide + 1) * 4, row = y / c * w; x < wide; x++, i += 4) if (!ink[row + x / c]) ink[row + x / c] = Off(px, i, i - 4) > 90 || Off(px, i, i - wide * 4) > 90;
        foreach (var x in words) for (var cy = Cell(x.Y - 2, h); cy <= Cell(x.Y + x.H + 1, h); cy++) for (var cx = Cell(x.X - 2, w); cx <= Cell(x.End + 1, w); cx++) ink[cy * w + cx] = false;
        var next = new Stack<int>();
        for (var start = 0; start < ink.Length; start++)
        {
            if (!ink[start]) continue; int x0 = w, x1 = 0, y0 = h, y1 = 0; ink[start] = false; next.Push(start);
            while (next.Count > 0)
            {
                int at = next.Pop(), x = at % w, y = at / w; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                for (var cy = Math.Max(0, y - 1); cy <= Math.Min(h - 1, y + 1); cy++) for (var cx = Math.Max(0, x - 2); cx <= Math.Min(w - 1, x + 2); cx++) if (ink[cy * w + cx]) { ink[cy * w + cx] = false; next.Push(cy * w + cx); }
            }
            if ((x1 - x0 + 1) * c < tall * 2.2 || (x1 - x0 + 1) * c > tall * 60 || (y1 - y0 + 1) * c < tall * 0.7 || (y1 - y0 + 1) * c > tall * 12) continue;
            int left = Math.Max(0, x0 * c - 1), right = Math.Min(wide, (x1 + 1) * c + 1), top = Math.Max(0, y0 * c - 2), end = Math.Min(high, (y1 + 1) * c + 2);
            // Its lines, one by one. What is very low belongs to the line above or below: an accent, the bar of a "_".
            var lines = new List<(int From, int To)>(); var from = -1;
            for (var y = top; y <= end; y++)
            {
                var any = false; if (y < end) for (int x = left + 1, i = (y * wide + left + 1) * 4; x < right && !any; x++, i += 4) any = Off(px, i, i - 4) > 60;
                if (any) { if (from < 0) from = y; } else if (from >= 0) { if (lines.Count > 0 && lines[lines.Count - 1] is var b && from - b.To < tall * 0.3 && Math.Min(b.To - b.From, y - from) < tall * 0.45) lines[lines.Count - 1] = (b.From, y); else lines.Add((from, y)); from = -1; }
            }
            foreach (var (a, b) in lines)
            {
                if (b - a < tall * 0.6 || b - a > tall * 2.2) continue;
                // As far as the words on either side: a cell that touches one was left out, with the beginning of a letter perhaps.
                int first = Math.Max(0, left - c), last = Math.Min(wide, right + c); foreach (var x in words) if (x.Mid > a && x.Mid < b) { if (x.X < left && x.End > first) first = Math.Min(left, (int)x.End + 1); if (x.End > right && x.X < last) last = Math.Max(right, (int)x.X - 1); }
                found.Add(new Int32Rect(first, Math.Max(0, a - 1), last - first, Math.Min(high, b + 1) - Math.Max(0, a - 1)));
            }
        }
        return found.OrderByDescending(r => r.Width).Take(12).OrderBy(r => r.Y).ToList();
    }
    /// <summary>How high the words of a picture usually are.</summary>
    public static double Tall(List<Seen> words) => words.Count == 0 ? 0 : words.Select(x => x.H).OrderBy(h => h).ElementAt(words.Count / 2);

    /// <summary>A line in pieces of about this width, cut between two letters.</summary>
    public static List<Int32Rect> Pieces(Int32Rect r, double step, double tall, byte[] px, int wide)
    {
        int Full(int x) { var n = 0; for (var y = r.Y; y < r.Y + r.Height; y++) n += Off(px, (y * wide + x) * 4, (r.Y * wide + r.X) * 4); return n; }
        var cuts = new List<int> { r.X }; int end = r.X + r.Width, near = Math.Max(2, (int)(tall * 0.4));
        while (end - cuts[cuts.Count - 1] > step * 1.4) { var at = (int)(cuts[cuts.Count - 1] + step); cuts.Add(Enumerable.Range(at - near, near * 2 + 1).OrderBy(x => Full(x) + Full(x + 1)).ThenBy(x => Math.Abs(x - at)).First()); }
        cuts.Add(end); return cuts.Skip(1).Select((x, n) => new Int32Rect(cuts[n], r.Y, x - cuts[n], r.Height)).ToList();
    }

    /// <summary>A line that was read in pieces is whole again.</summary>
    public static List<Seen> Joined(IReadOnlyList<List<Seen>> pieces, double tall, int line)
    {
        var all = new List<Seen>();
        foreach (var p in pieces) for (var n = 0; n < p.Count; n++)
        {
            var x = p[n]; if (n == 0 && all.Count > 0 && all[all.Count - 1] is var b && x.X - b.End < tall * 0.45) { double top = Math.Min(b.Y, x.Y), end = Math.Max(b.Y + b.H, x.Y + x.H); all[all.Count - 1] = new Seen(b.Text + x.Text, b.X, top, x.End - b.X, end - top, b.Line); }
            else { x.Line = line; all.Add(x); }
        }
        return all;
    }

    /// <summary>"px" holds four bytes for each pixel. The ground is the colour just above and below the box.</summary>
    public static Func<double, double, double, double, (double, double)?> In(byte[] px, int wide, int high) => (left, right, top, end) =>
    {
        int x0 = Math.Max(0, (int)Math.Round(left)), x1 = Math.Min(wide - 1, (int)Math.Round(right) - 1), y0 = Math.Max(0, (int)Math.Floor(top)), y1 = Math.Min(high - 1, (int)Math.Ceiling(end)); if (x1 < x0 || y1 <= y0) return null;
        int Off(int x, int y, int gx, int gy) => Ink.Off(px, (y * wide + x) * 4, (gy * wide + gx) * 4);
        var most = 0; for (var y = y0; y <= y1; y++) for (var x = x0; x <= x1; x++) most = Math.Max(most, Off(x, y, x0, y0)); if (most < 90) return null;
        // Pieces of ink one above the other, and whether they go from one side to the other.
        var runs = new List<(int From, int To, bool Bar)>(); var from = -1; var bar = true;
        for (var y = y0; y <= y1 + 1; y++)
        {
            var n = 0; if (y <= y1) for (var x = x0; x <= x1; x++) if (Off(x, y, x0, y0) * 5 > most * 2) n++;
            if (n > 0) { if (from < 0) { from = y; bar = true; } bar &= n > x1 - x0; } else if (from >= 0) { runs.Add((from, y, bar)); from = -1; }
        }
        // A line under a link is no part of the letter. Neither is what comes in from the lines above and below, the top of a bar for example.
        if (runs.Count > 1 && runs[runs.Count - 1].Bar) runs.RemoveAt(runs.Count - 1); var main = runs.Count == 0 ? 0 : runs.Max(r => r.To - r.From);
        while (runs.Count > 1 && runs[0] is var a && a.From == y0 && a.To - a.From < main) runs.RemoveAt(0); while (runs.Count > 1 && runs[runs.Count - 1] is var b && b.To == y1 + 1 && b.To - b.From < main) runs.RemoveAt(runs.Count - 1);
        return runs.Count == 0 ? null : (runs[0].From, runs[runs.Count - 1].To);
    };
}
