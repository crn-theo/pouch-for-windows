using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Pouch;

/// <summary>How a line of a document is set.</summary>
enum Set { Title, Head, Text, Bullet, Code, Folder, File }

/// <summary>The beginning of a document, ready to be drawn small: what it says, not how it is made.</summary>
sealed class Sheet
{
    /// <summary>From the top. Empty for a table.</summary>
    public readonly List<(Set Set, string Text)> Lines = new();
    /// <summary>The first rows of a table, header first, all of the same length. Null for anything else.</summary>
    public List<string[]> Rows;
    /// <summary>Null for a preview. Otherwise the whole document is wanted: it goes there, and nothing above is filled.</summary>
    public Copy All;
}

/// <summary>Everything a document says, as it is gathered to be copied.</summary>
sealed class Copy
{
    /// <summary>The most letters in all, and the most to hold for a single block before its entities are read.</summary>
    public const int Letters = 2_000_000, Raw = 8_000_000;
    /// <summary>Marks left between the pieces of a block: the next cell or a tab, and a new line.</summary>
    public const char Next = '\u0001', Break = '\u0002';
    readonly StringBuilder o = new(); readonly List<(int Row, int Col, string Text)> cells = new(); int have, tables, top = -1, titles; string first; bool fresh;
    public bool Cut;
    /// <summary>More than enough: what is still to come would be cut.</summary>
    public bool Full => o.Length > Letters || have > Letters;
    public bool Slides => top >= 0;

    public string Result()
    {
        if (o.Length > Letters) { Cut = true; o.Length = char.IsHighSurrogate(o[Letters - 1]) ? Letters - 1 : Letters; }
        var t = o.ToString(); if (!string.IsNullOrWhiteSpace(t)) return t; Cut = false; return null;
    }

    /// <summary>As it is, but for the ends of its lines.</summary>
    public void Plain(string t) { if (o.Length > 0) o.Append('\n'); o.Append(t.Replace("\r\n", "\n").Replace('\r', '\n')); }

    /// <summary>One block. An empty line comes before a heading, except on a slide.</summary>
    public void Line(string raw, Set set = Set.Text, bool row = false)
    {
        if (raw.Length >= Raw) Cut = true; var t = Reader.Fold(WebUtility.HtmlDecode(raw), int.MaxValue, true); if (!row) t = t.TrimStart(); if (t == "") return;
        if (fresh) { if (o.Length > 0) o.Append("\n\n"); top = o.Length; titles = 0; fresh = false; } else if (set == Set.Title && Slides && titles < 99) { } else if (o.Length > 0) o.Append(set <= Set.Head && !Slides ? "\n\n" : "\n");
        // The title of a slide may be written after the rest in the file, but it is read first.
        if (set == Set.Title && Slides && titles < 99) { t = titles++ > 0 ? "\n" + t : o.Length > top ? t + "\n" : t; o.Insert(top, t); top += t.TrimEnd('\n').Length; }
        else o.Append(set == Set.Bullet ? "- " : "").Append(t);
    }

    /// <summary>What follows is on another slide.</summary>
    public void Slide() { fresh = true; top = o.Length; }

    public void Cell(int row, int col, string t) { if (string.IsNullOrWhiteSpace(t)) return; if (t.IndexOfAny(new[] { '\n', '\r', '\t' }) >= 0) t = t.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' '); cells.Add((row, col, t)); have += t.Length + 1; }

    /// <summary>The cells since the last table. They come with a name only when there are several tables, and the first one learns it late.</summary>
    public void Table(string name)
    {
        if (cells.Count == 0) return; if (have > Letters) Cut = true; have = 0;
        if (tables++ == 0) first = name; else { if (tables == 2) o.Insert(0, first + "\n"); o.Append("\n\n").Append(name).Append('\n'); }
        int left = cells.Min(c => c.Col), row = cells[0].Row, col = left, least = 0;
        foreach (var c in cells)
        {
            // A lost cell a million rows below the others must not leave a million empty lines.
            if (c.Row != row) { o.Append('\n', Math.Max(1, Math.Min(c.Row - row, 99))); row = c.Row; col = left; least = 0; }
            o.Append('\t', Math.Max(least, c.Col - col)).Append(c.Text); col = c.Col; least = 1; if (o.Length > Letters) break;
        }
        cells.Clear();
    }
}

/// <summary>Reads the beginning of a file. Any thread, any file: it reads little, stops early and never throws.</summary>
static class Reader
{
    public const int Most = 24, Deep = 12, Wide = 160, Cap = 65536, Columns = 20;

    const string Pages = " html htm xhtml ", Codes = " json jsonl xml yaml yml toml ini cfg conf sql css scss less js mjs cjs ts tsx jsx vue svelte py cs java kt swift c cpp cc h hpp go rs php rb lua r sh ps1 psm1 bat cmd ",
        Zipped = " docx docm odt odp pptx pptm xlsx xlsm ods ", Plainly = " md markdown txt log csv tsv" + Codes,
        // Too rare or too dull for a preview, but text all the same. The last ones are names without a dot.
        Others = " text tab srt vtt ass lrc sass kts cxx hh hxx pyw pl pm vb vbs fs fsx scala dart ex exs erl hs clj groovy gradle asm bash zsh fish psd1 ahk reg json5 jsonc ndjson geojson ipynb xsd xsl xslt xaml resx csproj vbproj fsproj props targets sln manifest plist rss atom opml gpx kml po pot properties env config editorconfig gitignore gitattributes gitmodules dockerignore npmrc lock proto graphql tf tex bib rst adoc org ics vcf diff patch cmake mk nfo dockerfile makefile license licence readme changelog authors copying notice ";

    /// <summary>The extension between two spaces, or the whole name when there is none.</summary>
    static string Kind(string path) { try { var x = Path.GetExtension(path); return " " + (x is { Length: > 1 } ? x.Substring(1) : Path.GetFileName(path)).ToLowerInvariant() + " "; } catch (Exception) { return ""; } }

    /// <summary>True for the kinds Whole can read.</summary>
    public static bool HasText(string path) => Kind(path) is { Length: > 2 } k && k.IndexOf(' ', 1) == k.Length - 1 && (k == " rtf " || new[] { Pages, Zipped, Plainly, Others }.Any(x => x.Contains(k)));

    /// <summary>Everything a document says, as plain text. Null when it says nothing or cannot be read. "cut" is true when it was too long and only its beginning is there.</summary>
    public static string Whole(string path, out bool cut)
    {
        var all = new Copy(); var s = new Sheet { All = all }; cut = false;
        try
        {
            if (!HasText(path) || FolderWatch.IsOnlineOnly(File.GetAttributes(path))) return null; var kind = Kind(path);
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (Zipped.Contains(kind)) Office(s, new Zip(f, all), kind);
            else
            {
                // These two hold their pictures in the text, and what comes after a picture matters as much.
                var most = Pages.Contains(kind) || kind == " rtf " ? Zip.One : Zip.Side; all.Cut = f.Length > most; if (Decode(Take(f, most)) is not { } text) return null;
                if (Pages.Contains(kind)) Page(s, text); else if (kind == " rtf ") Words(all, Rich(text, true)); else all.Plain(text);
            }
        }
        // A file damaged somewhere still says what comes before.
        catch (Exception) { all.Cut = true; }
        var said = all.Result(); cut = all.Cut && said != null; return said;
    }

    static void Office(Sheet s, Zip z, string kind)
    {
        if (kind is " odt " or " odp ") Flow(s, z.Text("content.xml"), true);
        else if (kind == " ods ") Grid(s, z.Text("content.xml"));
        else if (kind[1] == 'x') Book(s, z);
        else if (kind[1] == 'd') { var main = Front(z, "word/document.xml"); Flow(s, z.Text(main), false, Styles(z.Text(Links(z, main).TryGetValue("/styles", out var at) ? at : "word/styles.xml", Zip.Side))); }
        else foreach (var (_, part) in Parts(z, Front(z, "ppt/presentation.xml"), "sldid")) { if (s.All.Full) return; s.All.Slide(); Flow(s, z.Text(part), false); }
    }

    /// <summary>The words of an RTF file, without the spaces at the ends of the lines and with the same bullets as elsewhere.</summary>
    static void Words(Copy all, string t)
    {
        if (t.Length > Copy.Letters) all.Cut = true;
        foreach (var line in t.Split('\n')) { var l = line.TrimEnd(); if (l.Length > 2 && l[1] == '\t' && "·•▪◦\uF0B7\uF0A7".IndexOf(l[0]) >= 0) l = "- " + l.Substring(2); if (l != "") all.Plain(l); if (all.Full) return; }
    }

    /// <summary>What a part of an Office file points to, by the name of each link, and by its kind after a slash.</summary>
    static Dictionary<string, string> Links(Zip z, string part)
    {
        var at = part.LastIndexOf('/') + 1; var home = part.Substring(0, at); var d = new Dictionary<string, string>();
        for (var t = new Tags(z.Text(home + "_rels/" + part.Substring(at) + ".rels", Zip.Side), true); t.Next();)
        {
            if (t.Name != "relationship" || t["target"] is not { Length: < 400 } to) continue;
            var full = to.StartsWith("/") ? to.Substring(1) : home + to; for (int i; (i = full.IndexOf("/../", StringComparison.Ordinal)) > 0;) { var up = full.LastIndexOf('/', i - 1) + 1; full = full.Remove(up, i + 4 - up); }
            // Some programs forget the slash of a full path.
            if (!z.Has(full)) full = to; if (t["id"] is { } id) d[id] = full; if (t["type"] is { } kind && kind.LastIndexOf('/') is >= 0 and var cut && !d.ContainsKey(kind = kind.Substring(cut))) d[kind] = full;
        }
        return d;
    }

    static string Front(Zip z, string usual) => Links(z, "").TryGetValue("/officeDocument", out var at) && z.Has(at) ? at : usual;

    /// <summary>The slides or the visible sheets, in the order in which they are shown. The numbers in the names of the files say nothing of it.</summary>
    static IEnumerable<(string Name, string Part)> Parts(Zip z, string main, string tag)
    {
        var links = Links(z, main); var seen = new HashSet<string>();
        for (var t = new Tags(z.Text(main), true); t.Next();) if (t.Name == tag && t["state"] is null or "visible" && t[":id"] is { } id && links.TryGetValue(id, out var part) && seen.Add(part)) yield return (t["name"], part);
    }

    /// <summary>The styles that make a heading or a bullet. Their ids change with the language of Word, but not what they are called inside.</summary>
    static Dictionary<string, Set> Styles(string xml)
    {
        var d = new Dictionary<string, Set>(); var id = "";
        for (var t = new Tags(xml, true); t.Next();)
        {
            if (t.Close) continue; var v = t["val"] ?? "";
            if (t.Name == "style") id = t["styleid"] ?? "";
            else if (t.Name == "name" && (v.StartsWith("heading ", StringComparison.OrdinalIgnoreCase) || v.Equals("title", StringComparison.OrdinalIgnoreCase)) || t.Name == "outlinelvl" && v != "9") d[id] = Set.Head;
            else if (t.Name == "basedon" && d.TryGetValue(v, out var x) && !d.ContainsKey(id)) d[id] = x;
            else if (t.Name == "numpr" && !d.ContainsKey(id)) d[id] = Set.Bullet;
        }
        return d;
    }

    /// <summary>Null when there is nothing worth showing.</summary>
    public static Sheet Read(string path)
    {
        var s = new Sheet();
        try
        {
            if (FolderWatch.IsOnlineOnly(File.GetAttributes(path))) return null;
            var kind = " " + Path.GetExtension(path).TrimStart('.').ToLowerInvariant() + " "; bool Is(string kinds) => kinds.Contains(kind);
            // Never locks the file: the user can still rename or delete it while we read.
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (kind == " pdf ") new Pdf(f).Read(s);
            else if (Is(" zip jar vsix apk epub war nupkg whl xpi aar ipa ")) new Zip(f).List(s);
            else if (Is(" docx docm ")) Flow(s, new Zip(f).Text("word/document.xml"), false);
            else if (Is(" pptx pptm ")) Flow(s, new Zip(f).Text("ppt/slides/slide1.xml"), false);
            else if (Is(" odt odp ")) Flow(s, new Zip(f).Text("content.xml"), true);
            else if (Is(" xlsx xlsm ")) Book(s, new Zip(f));
            else if (kind == " ods ") Grid(s, new Zip(f).Text("content.xml"));
            else
            {
                bool page = Is(Pages), mark = Is(" md markdown "), note = mark || Is(" txt log "), rich = kind == " rtf ", table = Is(" csv tsv ");
                if (!page && !note && !rich && !table && !Is(Codes)) return null;
                if (Decode(Take(f, Cap)) is not { } text) return null;
                if (page) Page(s, text); else if (note) Note(s, text, mark); else if (rich) Note(s, Rich(text), false); else if (table) Table(s, Cells(text)); else Source(s, text, kind);
            }
        }
        // Whatever is wrong with a file, it only means that there is nothing more to show.
        catch (Exception) { }
        return s.Lines.Count > 0 || s.Rows != null ? s : null;
    }

    /// <summary>The small picture of its first slide that PowerPoint keeps in a presentation. Null without one.</summary>
    public static byte[] Slide(string path)
    {
        try { using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return new Zip(f).Bytes("docProps/thumbnail.jpeg", 4 << 20); } catch (Exception) { return null; }
    }

    /// <summary>At most this many bytes from where the stream stands.</summary>
    public static byte[] Take(Stream s, long most)
    {
        if (most > 4096 && s.CanSeek) most = Math.Max(0, Math.Min(most, s.Length - s.Position));
        // A packed file may claim to be far larger than it is: the room grows with what really comes.
        var b = new byte[s.CanSeek ? most : Math.Min(most, 1 << 20)]; int n = 0, got; while (true) { if (n == b.Length) { if (n >= most) break; Array.Resize(ref b, (int)Math.Min(most, n * 2L)); } if ((got = s.Read(b, n, b.Length - n)) <= 0) break; n += got; }
        if (n < b.Length) Array.Resize(ref b, n); return b;
    }

    /// <summary>The text in these bytes, or null when they are something else.</summary>
    public static string Decode(byte[] b)
    {
        var n = b.Length; if (n == 0) return null;
        var pair = n < 4 ? null : b[0] == 0xFF && b[1] == 0xFE || b[0] != 0 && b[1] == 0 && b[3] == 0 ? Encoding.Unicode : b[0] == 0xFE && b[1] == 0xFF || b[1] != 0 && b[0] == 0 && b[2] == 0 ? Encoding.BigEndianUnicode : null; if (pair == null && Array.IndexOf(b, (byte)0) >= 0) return null;
        // What cannot be read becomes U+FFFD. One of them at the very end is only a character cut in two.
        var t = (pair ?? Encoding.UTF8).GetString(b); if (n >= Cap) t = t.TrimEnd('\uFFFD'); int lost = 0, fine = 0, odd = 0;
        foreach (var c in t) if (c == '\uFFFD') lost++; else if (c > 127) fine++;
        if (lost > fine) { if (pair != null) return null; t = Encoding.GetEncoding(1252).GetString(b); }
        foreach (var c in t) if (char.IsControl(c) && c is not ('\t' or '\n' or '\r' or '\f' or '\x1b')) odd++;
        return odd * 50 > t.Length ? null : t.TrimStart('\uFEFF');
    }

    static bool Full(Sheet s) => s.All?.Full ?? s.Lines.Count >= Most;

    /// <summary>One line, single spaces, nothing that cannot be drawn.</summary>
    public static string Fold(string t, int most, bool marks = false)
    {
        var b = new StringBuilder();
        for (var i = 0; i < t.Length && b.Length <= most; i++)
        {
            var c = t[i];
            if (marks && c == Copy.Next) { if (b.Length > 0 && b[b.Length - 1] == ' ') b.Length--; b.Append('\t'); }
            else if (char.IsWhiteSpace(c)) { if (b.Length > 0 && b[b.Length - 1] is not (' ' or '\t')) b.Append(' '); }
            // The colours of a terminal: ESC [ 31 m
            else if (c == '\x1b') while (i + 1 < t.Length && !char.IsLetter(t[i])) i++;
            else if (c != '\uFFFD' && !char.IsControl(c) && (c is '\u200C' or '\u200D' || char.GetUnicodeCategory(c) != UnicodeCategory.Format)) b.Append(c);
        }
        if (b.Length > most) b.Length = most; if (b.Length > 0 && char.IsHighSurrogate(b[b.Length - 1])) b.Length--;
        return b.ToString().TrimEnd();
    }

    public static void Add(Sheet s, Set set, string text)
    {
        text = Fold(text, Wide); if (set < Set.Code ? !text.Any(char.IsLetterOrDigit) : text.Length == 0) return;
        if (s.Lines.Count > 0 && s.Lines[0].Set == Set.Title)
        {
            // A page often says its title twice.
            var title = s.Lines[0].Text; if (title == text || set == Set.Title && title.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0) return;
            if (set == Set.Title) set = Set.Head;
        }
        if (set == Set.Title) { s.Lines.Insert(0, (set, text)); if (s.Lines.Count > Most) s.Lines.RemoveAt(Most); }
        else if (!Full(s)) s.Lines.Add((set, text));
    }

    // ---- pages

    const string Inline = " a abbr b bdi bdo big cite code data del dfn em font i img input ins kbd label mark q s samp small span strong sub sup time tt u var wbr ", Blocks = " address article aside blockquote body br caption center dd details dialog dir div dl dt fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 head header hgroup hr html legend li main menu nav ol option p pre search section summary table tbody td tfoot th thead title tr ul ",
        Void = " br hr img input link meta source wbr ";

    static void Page(Sheet s, string text)
    {
        var all = s.All; var t = new Tags(text, all != null, true); var b = new StringBuilder(); var set = Set.Text; var row = false; int cells = 0, drawn = -1; string name = null;
        // Any page may bring tags of its own, for a formula or a place name: for a copy, only what is known to stand alone cuts a sentence.
        bool Within(string plain) => all != null ? !Blocks.Contains(plain) : Inline.Contains(plain);
        void Flush()
        {
            if (all != null) { Say(b.ToString()); b.Clear(); drawn = -1; return; }
            if (b.Length == 0) return; var said = WebUtility.HtmlDecode(b.ToString()); b.Clear(); if (string.IsNullOrWhiteSpace(said)) return;
            if (set == Set.Code) Code(s, said); else { Add(s, set, said); set = Set.Text; }
        }
        void Say(string said)
        {
            if (string.IsNullOrWhiteSpace(said)) return;
            if (set == Set.Code && !row) { all.Plain(WebUtility.HtmlDecode(said).Trim('\r', '\n')); return; }
            // A page often says its title twice.
            var twice = name != null && Fold(WebUtility.HtmlDecode(said), int.MaxValue) == name; name = null; if (twice) return;
            // Empty cells around a single full one are margins, not a table.
            if (row && cells > 1)
            {
                bool Has(string x) => Fold(WebUtility.HtmlDecode(x), int.MaxValue) != ""; var full = said.Split(Copy.Next).Where(Has).Take(2).ToList();
                if (full.Count == 1 && full[0].Split(Copy.Break).Where(Has).Take(2).Count() > 1) { said = full[0]; cells = 1; }
            }
            // Many pages and most mails are laid out in tables: in a row of a single cell, a block keeps its own line.
            if (row && cells > 1) all.Line(said.Replace(Copy.Break, ' '), Set.Text, true); else foreach (var x in said.Split(Copy.Break)) all.Line(x, set == Set.Bullet ? set : Set.Text);
            set = Set.Text;
        }
        while (!Full(s) && t.Next())
        {
            var n = t.Name; if (n == null) { if (b.Length < (all != null ? Copy.Raw : 4000)) b.Append(t.Text); continue; }
            var plain = " " + n + " ";
            if (all != null)
            {
                if (n == "title" && !t.Close && name == null) { all.Line(t.Text); name = Fold(WebUtility.HtmlDecode(t.Text), int.MaxValue); continue; }
                if (!t.Close)
                {
                    if (n is "script" or "style" or "textarea") continue;
                    // Wikipedia shows a picture of each formula, and hides its words beside it.
                    if ((n is "svg" or "template" or "noscript" or "select" or "iframe" or "audio" or "video" or "canvas" || !Void.Contains(plain) && Hidden(t) && t["class"]?.Contains("mwe-math") != true) && t.Skip(n)) continue;
                }
                if (n is "nav" or "button") { if (n == "nav" && !row) Flush(); else b.Append(n == "nav" ? Copy.Break : ' '); continue; }
                if (n is "table" or "tr") { Flush(); row = n == "tr" && !t.Close; cells = 0; continue; }
                // A formula is often there twice: drawn sign by sign, then as it was typed. The second one says more.
                if (n == "semantics") { drawn = t.Close ? -1 : b.Length; continue; }
                if (n is "annotation" or "annotation-xml" && !t.Close) { if (drawn >= 0 && drawn <= b.Length && n == "annotation" && t["encoding"]?.IndexOf("tex", StringComparison.OrdinalIgnoreCase) >= 0) { b.Length = drawn; drawn = -1; } else t.Skip(n); continue; }
                if (n is "mi" or "mn" or "mo" or "mtext" && !t.Close) { b.Append(' '); continue; }
                // Code between cells is code first.
                if (row && n == "pre") { Flush(); row = false; }
                if (row)
                {
                    if (n is "td" or "th") { if (!t.Close && cells++ > 0) b.Append(Copy.Next); } else if (!Within(plain)) b.Append(Copy.Break).Append(n == "li" && !t.Close ? "- " : ""); continue;
                }
            }
            if (all == null && !t.Close)
            {
                if (n == "title") Add(s, Set.Title, WebUtility.HtmlDecode(t.Text));
                if (n is "script" or "style" or "title" or "textarea") continue;
                if (n is "nav" or "svg" or "template" or "noscript" or "button" or "select" or "iframe" || !Void.Contains(plain) && Hidden(t)) { t.Skip(n); continue; }
            }
            if (n is "td" or "th") b.Append(' '); if (all == null && n is "td" or "th" || Within(plain)) continue;
            if (n == "br" && set != Set.Text) { b.Append(set == Set.Code ? '\n' : ' '); continue; }
            Flush(); var head = n.Length == 2 && n[0] == 'h' && n[1] is >= '1' and <= '6';
            if (head || n is "li" or "pre") set = t.Close ? Set.Text : n == "h1" ? Set.Title : head ? Set.Head : n == "li" ? Set.Bullet : Set.Code;
        }
        Flush();
    }

    static bool Hidden(Tags t) => t["hidden"] != null || t.Name == "dialog" && t["open"] == null || t.Name == "datalist" || t["aria-hidden"] == "true" || t["style"]?.Replace(" ", "").Contains("display:none") == true || t["class"] is { } c && (c.Contains("sr-only") || c.Contains("visually-hidden") || c.Contains("skip-"));

    // ---- notes

    static void Note(Sheet s, string text, bool mark)
    {
        if (mark && text.StartsWith("---") && text.IndexOf("\n---", StringComparison.Ordinal) is > 0 and var past && text.IndexOf(':', 0, past) > 0) text = text.Substring(past + 4);
        var r = new StringReader(text); string held = "", fence = null; var set = Set.Text; var code = new StringBuilder(); var aside = false;
        void Flush() { if (held != "") Add(s, set, Plain(held, mark)); held = ""; set = Set.Text; }
        for (var row = 0; row < 3000 && !Full(s) && r.ReadLine() is { } line; row++)
        {
            var l = line.Trim(); if (l.Length > 800) l = l.Substring(0, 800);
            if (fence != null ? l.StartsWith(fence) : l.StartsWith("```") || l.StartsWith("~~~")) { Flush(); fence = fence == null ? l.Substring(0, 3) : null; Code(s, code.ToString()); code.Clear(); continue; }
            if (fence != null) { if (code.Length < 4000) code.Append(line).Append('\n'); continue; }
            if (mark && (aside || l.StartsWith("<!--"))) { aside = l.IndexOf("-->", StringComparison.Ordinal) < 0; continue; }
            // A line of signs: it underlines a heading, or it only divides.
            if (l.Trim('=', '-', '*', '_', ' ').Length == 0) { if (l.Length > 2 && l[0] is '=' or '-' && set == Set.Text) set = l[0] == '=' ? Set.Title : Set.Head; Flush(); continue; }
            var n = l.Length - l.TrimStart('#').Length;
            if (n is > 0 and < 7 && l.Length > n && l[n] == ' ' || mark && l.StartsWith("<h")) { Flush(); set = n == 1 || l.StartsWith("<h1") ? Set.Title : Set.Head; held = l.Substring(n).TrimEnd('#'); Flush(); continue; }
            if (l.Length > 1 && l[1] is ' ' or '\t' && "-*+•·".IndexOf(l[0]) >= 0)
            {
                Flush(); set = Set.Bullet; held = l.Substring(2).TrimStart();
                if (held.Length > 3 && held[0] == '[' && held[2] == ']') held = (held[1] == ' ' ? "☐" : "☑") + held.Substring(3); continue;
            }
            if (mark && l[0] == '>') { if (set == Set.Bullet) Flush(); l = l.TrimStart('>', ' '); } var cells = mark && l.StartsWith("|"); if (cells) l = l.Replace('|', ' ').Replace("--", "");
            // The lines of a paragraph belong together in Markdown. In a plain note each one stands alone.
            if (!mark || cells) Flush(); if (held.Length < 800) held += " " + l;
        }
        Code(s, code.ToString()); Flush();
    }

    /// <summary>Without the marks for bold, links, pictures and tags.</summary>
    static string Plain(string t, bool mark)
    {
        var b = new StringBuilder(); var open = ""; var code = false;
        for (var i = 0; i < t.Length; i++)
        {
            char c = t[i], before = i > 0 ? t[i - 1] : ' '; int n = 1, to;
            if (c == '`') { code = !code; continue; }
            if (!code)
            {
                if (mark && c == '\\' && i + 1 < t.Length && char.IsPunctuation(t[i + 1])) { b.Append(t[++i]); continue; }
                if (c is '[' or '!' or ']')
                {
                    var link = t.IndexOf("](", i, StringComparison.Ordinal); to = link < 0 ? -1 : t.IndexOf(')', link);
                    if (to > 0 && (c == '[' || c == ']' && link == i || c == '!' && i + 1 < t.Length && t[i + 1] == '[')) { if (c != '[') i = to; continue; }
                }
                if (mark && c == '<' && i + 1 < t.Length && (char.IsLetter(t[i + 1]) || t[i + 1] is '/' or '!') && (to = t.IndexOf('>', i)) > 0) { if (t.IndexOf("://", i, to - i, StringComparison.Ordinal) is > 0 and var at && t.IndexOf('=', i, at - i) < 0) b.Append(t, i + 1, to - i - 1); i = to; continue; }
                if (c is '*' or '_' or '~')
                {
                    while (i + n < t.Length && t[i + n] == c) n++; var after = i + n < t.Length ? t[i + n] : ' ';
                    if (open.IndexOf(c) >= 0 && before != ' ' && !char.IsLetterOrDigit(after)) { open = open.Replace(c.ToString(), ""); i += n - 1; continue; }
                    if ((c != '~' || n == 2) && after != ' ' && !char.IsLetterOrDigit(before) && Closes(t, i + n + 1, c)) { open += c; i += n - 1; continue; }
                }
            }
            b.Append(c, n); i += n - 1;
        }
        return b.ToString();
    }

    static bool Closes(string t, int i, char c) { for (; i < t.Length; i++) if (t[i] == c && t[i - 1] != ' ') return true; return false; }

    /// <summary>The words of an RTF file.</summary>
    static string Rich(string t, bool all = false)
    {
        var b = new StringBuilder(); int deep = 0, mute = 0, spare = 0, old = 1, most = all ? Copy.Letters + 1 : 8000; var page = Encoding.GetEncoding(1252); if (!t.StartsWith("{\\rtf")) return "";
        for (var i = 0; i < t.Length && b.Length < most; i++)
        {
            var c = t[i]; if (c == '{') { deep++; continue; }
            if (c == '}') { if (deep-- == mute) mute = 0; continue; }
            if (c is '\r' or '\n') continue; var said = c.ToString();
            if (c == '\\' && ++i < t.Length)
            {
                c = t[i]; said = "";
                if (c == '\'') { if (i + 2 < t.Length && byte.TryParse(t.Substring(i + 1, 2), NumberStyles.HexNumber, null, out var x)) said = page.GetString(new[] { x }); i += 2; }
                else if (all && c is '\r' or '\n') said = "\n";
                else if (all && c == '_') said = "-";
                else if (c == '*') { if (mute == 0) mute = deep; }
                else if (!char.IsLetter(c)) said = c is '~' or '\r' or '\n' ? " " : c is '-' or '_' ? "" : c.ToString();
                else
                {
                    var from = i; while (i < t.Length && char.IsLetter(t[i])) i++; var word = t.Substring(from, i - from);
                    from = i; while (i < t.Length && (char.IsDigit(t[i]) || t[i] == '-')) i++; int.TryParse(t.Substring(from, i - from), out var n); if (i < t.Length && t[i] != ' ') i--;
                    if (word is "fonttbl" or "colortbl" or "stylesheet" or "info" or "pict" or "header" or "footer" || all && word is "footnote" or "headerl" or "headerr" or "headerf" or "footerl" or "footerr" or "footerf") { if (mute == 0) mute = deep; }
                    else if (word == "ansicpg" && n is > 1249 and < 1259) page = Encoding.GetEncoding(n);
                    else if (all && word == "uc") old = Math.Max(0, Math.Min(n, 9));
                    else if (word == "u") { if (mute == 0) b.Append((char)n); spare = old; continue; }
                    else said = word switch { "par" or "line" or "row" or "sect" => "\n", "tab" or "cell" => "\t", "bullet" => "•", "emdash" or "endash" => "–", "lquote" or "rquote" => "’", "ldblquote" => "“", "rdblquote" => "”", _ => "" };
                    if (said == "") continue;
                }
            }
            // After a character in Unicode comes the same one for old programs.
            if (spare > 0) { spare--; continue; }
            if (mute == 0) b.Append(said);
        }
        return b.ToString();
    }

    // ---- code

    static void Source(Sheet s, string t, string kind)
    {
        // A licence says nothing of what is in the file.
        for (var i = 0; ;)
        {
            while (i < t.Length && char.IsWhiteSpace(t[i])) i++; t = t.Substring(i); string At(params string[] x) => x.FirstOrDefault(y => t.StartsWith(y, StringComparison.Ordinal));
            var shut = At("/*", "<!--", "<?xml") switch { "/*" => "*/", "<!--" => "-->", "<?xml" => "?>", _ => null }; i = 0;
            if (shut != null) { i = t.IndexOf(shut, StringComparison.Ordinal); if (i < 0) break; i += shut.Length; }
            else if (At("//", "#", "--", ";") is { } sign) while (string.CompareOrdinal(t, i, sign, 0, sign.Length) == 0) { i = t.IndexOf('\n', i) + 1; if (i == 0) i = t.Length; }
            if (i == 0 || shut != "?>" && !new[] { "licen", "copyright", "spdx" }.Any(x => t.IndexOf(x, 0, i, StringComparison.OrdinalIgnoreCase) >= 0)) break;
        }
        var first = t.IndexOf('\n'); if (kind != " jsonl " && (first < 0 ? t.Length : first) > Wide) t = Break(t, kind == " xml ", kind == " json ");
        Code(s, t);
    }

    /// <summary>Gives lines back to a file written in a single one.</summary>
    static string Break(string t, bool xml, bool json)
    {
        var b = new StringBuilder(); int deep = 0, lines = 0, round = 0; var quote = '\0';
        void Line() { b.Append('\n').Append(' ', 2 * Math.Max(0, Math.Min(deep, 9))); lines++; }
        for (var i = 0; i < t.Length && lines < 40 && b.Length < 9000; i++)
        {
            char c = t[i], next = i + 1 < t.Length ? t[i + 1] : '\0';
            if (xml) { if (c == '<') { if (next == '/') deep--; if (i > 0 && t[i - 1] == '>') Line(); if (next is not ('/' or '!' or '?')) deep++; } else if (c == '/' && next == '>') deep--; b.Append(c); continue; }
            if (quote != 0) { b.Append(c); if (c == '\\' && next != 0) { b.Append(next); i++; } else if (c == quote) quote = '\0'; continue; }
            if (c == '"' || !json && c is '\'' or '`') quote = c; if (c == '(') round++; if (c == ')') round--;
            if (c == '{' || json && c == '[') { b.Append(c); if (next is '}' or ']') { b.Append(next); i++; } else { deep++; round = 0; Line(); } }
            else if (c == '}' || json && c == ']') { deep--; Line(); b.Append(c); if (!json && next is not (',' or ';' or ')' or '}')) Line(); }
            else if (c == (json ? ',' : ';') && round <= 0) { b.Append(c); if (next != '}') Line(); }
            else if (!char.IsWhiteSpace(c) || b.Length > 0 && b[b.Length - 1] is not (' ' or '\n')) { b.Append(c); if (json && c == ':') b.Append(' '); }
        }
        return b.ToString();
    }

    /// <summary>The indentation stays, two spaces for each step.</summary>
    static void Code(Sheet s, string text)
    {
        if (text == "") return; var r = new StringReader(text); var got = new List<string>(); while (got.Count < Most - s.Lines.Count && r.ReadLine() is { } l) if (Fold(l, 9) != "") got.Add(l.Replace("\t", "    "));
        if (got.Count == 0) return; int In(string l) => l.Length - l.TrimStart().Length; var least = got.Min(In); var step = got.Select(l => In(l) - least).Where(x => x > 1).DefaultIfEmpty(2).Min();
        foreach (var l in got) { var n = Math.Min(16, (In(l) - least) * 2 / step); s.Lines.Add((Set.Code, new string(' ', n) + Fold(l, Wide - n))); }
    }

    // ---- tables

    /// <summary>The first rows, read with the separator that cuts most of them alike.</summary>
    static List<string[]> Cells(string t)
    {
        List<string[]> best = null; var most = -1;
        foreach (var by in ",;\t|")
        {
            var rows = Cells(t, by); if (rows.Count == 0) continue;
            var wide = rows[0].Length; var score = wide < 2 ? 0 : rows.Count(r => r.Length == wide) * 100 + wide; if (score > most) { most = score; best = rows; }
        }
        return best;
    }

    static List<string[]> Cells(string t, char by)
    {
        var rows = new List<string[]>(); var row = new List<string>(); var b = new StringBuilder(); var quoted = false;
        for (var i = 0; i <= t.Length && rows.Count < Deep; i++)
        {
            var c = i < t.Length ? t[i] : '\n';
            if (quoted && i < t.Length) { if (c != '"') { if (b.Length < 99) b.Append(c); } else if (i + 1 < t.Length && t[i + 1] == '"') { b.Append(c); i++; } else quoted = false; }
            else if (c == '"' && b.Length == 0) quoted = true;
            else if (c == by || c is '\n' or '\r')
            {
                if (c != by && row.Count == 0 && b.Length == 0) continue; if (row.Count < Columns) row.Add(b.ToString()); b.Clear(); if (c == by) continue;
                // Excel lets a file say which separator it uses, on a line of its own.
                if (row.Any(x => !string.IsNullOrWhiteSpace(x)) && !row[0].StartsWith("sep=")) rows.Add(row.ToArray()); row.Clear();
            }
            else if (b.Length < 99) b.Append(c);
        }
        return rows;
    }

    static void Table(Sheet s, List<string[]> rows)
    {
        if (rows == null) return; string At(string[] r, int c) => c < r.Length && r[c] != null ? Fold(r[c], 24) : "";
        var used = Enumerable.Range(0, Columns).Where(c => rows.Any(r => At(r, c).Any(char.IsLetterOrDigit))).Take(6).ToArray(); if (used.Length > 0) s.Rows = rows.Select(r => used.Select(c => At(r, c)).ToArray()).Where(r => r.Any(x => x != "")).ToList();
    }

    static void Grid(Sheet s, string xml)
    {
        if (s.All != null) { Tables(s.All, new Tags(xml, true)); return; }
        var rows = new List<string[]>(); var row = new string[Columns]; var col = 0; var t = new Tags(xml); var b = new StringBuilder(); var more = 0;
        while (rows.Count < Deep && t.Next())
        {
            if (t.Name == null) { if (more > 0 && b.Length < 99) b.Append(t.Text); }
            else if (t.Name is "table-cell" or "covered-table-cell")
            {
                if (!t.Close) { int.TryParse(t["number-columns-repeated"], out more); more = Math.Max(1, Math.Min(more, Columns)); b.Clear(); }
                if (t.Close || t.Empty) { if (col < Columns) row[col] = WebUtility.HtmlDecode(b.ToString()); col += more; more = 0; }
            }
            else if (t.Name == "annotation" && !t.Close) t.Skip(t.Name);
            else if (t.Name == "table-row" && t.Close) { if (row.Any(x => !string.IsNullOrEmpty(x))) rows.Add(row); row = new string[Columns]; col = 0; }
            else if (t.Name == "table" && t.Close) break;
        }
        Table(s, rows);
    }

    /// <summary>All the tables of a spreadsheet. A cell or a row says how many times it comes: the empty ones at the end, up to a million.</summary>
    static void Tables(Copy all, Tags t)
    {
        var b = new StringBuilder(); var hidden = new HashSet<string>(); var held = new List<(int Col, string Text)>(); int row = 0, col = 0, more = 0, times = 1, para = 0, letters = 0; string style = "", name = null;
        int Many(string key, int most) => int.TryParse(t[key], out var n) ? Math.Max(1, Math.Min(n, most)) : 1;
        while (!all.Full && t.Next())
        {
            var n = t.Name; var open = !t.Close;
            if (n == null) { if (more > 0 && para > 0 && b.Length < Copy.Raw) b.Append(t.Text); }
            else if (n is "p" && !t.Empty) { if (open && b.Length > 0) b.Append(' '); para = Math.Max(0, para + (open ? 1 : -1)); }
            else if (n is "s" or "tab" or "line-break") b.Append(' ');
            else if (n is "table-cell" or "covered-table-cell")
            {
                if (open) { more = Many("number-columns-repeated", 16384); b.Clear(); para = 0; }
                if (open && !t.Empty) continue; var said = b.Length > 0 ? WebUtility.HtmlDecode(b.ToString()) : ""; b.Clear();
                if (!string.IsNullOrWhiteSpace(said)) for (var i = 0; i < more && letters <= Copy.Letters; i++, letters += said.Length + 1) held.Add((col + i, said));
                col = Math.Min(col + more, 99999); more = 0;
            }
            else if (n == "table-row")
            {
                if (open) { times = Many("number-rows-repeated", 1 << 20); col = letters = 0; held.Clear(); }
                if (open && !t.Empty) continue; for (var i = 0; held.Count > 0 && i < times && !all.Full; i++) foreach (var c in held) { all.Cell(row + i, c.Col, c.Text); if (all.Full) break; }
                row = Math.Min(row + times, 1 << 28); held.Clear();
            }
            else if (n == "table") { if (!open) all.Table(name); else if (hidden.Contains(t["style-name"] ?? "")) t.Skip(n); else { name = t["name"]; row = 0; } }
            else if (!open) continue;
            else if (n is "annotation" or "tracked-changes") t.Skip(n);
            else if (n == "style") style = t["name"] ?? ""; else if (n == "table-properties" && t["display"] == "false") hidden.Add(style);
        }
        all.Table(name);
    }

    static void Book(Sheet s, Zip z)
    {
        if (s.All != null) { Sheets(s.All, z); return; }
        string id = null, part = null; for (var t = new Tags(z.Text("xl/workbook.xml")); id == null && t.Next();) if (t.Name == "sheet" && t["state"] is null or "visible") id = t["id"];
        for (var t = new Tags(z.Text("xl/_rels/workbook.xml.rels")); part == null && t.Next();) if (t.Name == "relationship" && t["id"] == id) part = t["target"].TrimStart('/'); if (part == null) return; if (!part.StartsWith("xl/")) part = "xl/" + part;
        var styles = Dates(new Tags(z.Text("xl/styles.xml")));
        var rows = new List<string[]>(); var row = new string[Columns]; var shared = new List<(string[] Row, int Col, int Of)>(); var col = -1; string kind = null, last = null, date = null; var early = Early(new Tags(z.Text("xl/workbook.xml")));
        for (var t = new Tags(z.Text(part)); rows.Count < Deep && t.Next();)
        {
            if (t.Name == null)
            {
                if (last is not ("v" or "t") || col < 0 || col >= Columns) continue; var v = t.Text;
                if (kind == "s") { if (int.TryParse(v, out var of)) { shared.Add((row, col, of)); row[col] = " "; } }
                else if (Shown(v, kind, date, early) is { } x) row[col] = x;
                else row[col] += WebUtility.HtmlDecode(v);
                continue;
            }
            last = t.Close ? null : t.Name;
            if (t.Name == "c" && !t.Close)
            {
                col = Column(t["r"], col + 1);
                kind = t["t"]; date = int.TryParse(t["s"], out var n) && n >= 0 && n < styles.Count ? styles[n] : null;
            }
            else if (t.Name == "row" && t.Close) { if (row.Any(x => x != null)) rows.Add(row); row = new string[Columns]; col = -1; }
        }
        if (shared.Count > 0)
        {
            var need = shared.ToLookup(x => x.Of); var b = new StringBuilder(); var n = 0; var max = shared.Max(x => x.Of);
            for (var t = new Tags(z.Text("xl/sharedStrings.xml")); n <= max && t.Next();)
                if (t.Name == null) { if (last == "t" && b.Length < 99) b.Append(t.Text); }
                else if (t.Name == "rph") t.Skip("rph");
                else { last = t.Close ? null : t.Name; if (t.Name == "si" && (t.Close || t.Empty)) { foreach (var x in need[n]) x.Row[x.Col] = WebUtility.HtmlDecode(b.ToString()); b.Clear(); n++; } }
        }
        Table(s, rows);
    }

    /// <summary>True when the days are counted from 1904, as Excel for Mac did for long.</summary>
    static bool Early(Tags t) { while (t.Next()) if (t.Name == "workbookpr") return t["date1904"] is "1" or "true"; return false; }

    /// <summary>For each style of a cell, how to write a date, a time or a percentage, null for a plain number. A date is a number like any other: only its style tells.</summary>
    static List<string> Dates(Tags t)
    {
        var looks = new Dictionary<string, string> { ["9"] = "%", ["10"] = "%", ["14"] = "d", ["15"] = "d", ["16"] = "d", ["17"] = "d", ["18"] = "t", ["19"] = "T", ["20"] = "t", ["21"] = "T", ["22"] = "g", ["45"] = "T", ["46"] = "[s]", ["47"] = "T" }; var styles = new List<string>(); var mine = false;
        while (t.Next()) if (t.Name == "numfmt" && t["formatcode"] is { } f && t["numfmtid"] is { } id) { if (looks.Count < 5000 && !looks.ContainsKey(id)) looks[id] = Look(f); } else if (t.Name == "cellxfs") mine = !t.Close; else if (mine && t.Name == "xf" && !t.Close) styles.Add(looks.TryGetValue(t["numfmtid"] ?? "", out var x) ? x : null);
        return styles;
    }

    /// <summary>The nearest of our ways to write a date for one of Excel: "dd/mm hh:mm" gives "g". A count of hours that goes past 24 gives "[h]", or "[s]" with its seconds.</summary>
    static string Look(string code)
    {
        // Without the words, the colours, the currencies and the padding. Excel allows 255 letters.
        var c = Regex.Replace((code.Length > 255 ? code.Substring(0, 255) : code).ToLowerInvariant(), @"""[^""]*""|\\.|_.|\*.|\[(?!(h+|m+|s+)\])[^\]]*\]", "").Split(';')[0]; if (c.Contains("general")) return null;
        bool day = c.Contains("y") || c.Contains("d") || c.Contains("mmm"), sec = c.Contains("s"), time = sec || c.Contains("h"); return c.Contains("[") ? sec ? "[s]" : "[h]" : day && time ? sec ? "G" : "g" : day ? "d" : !time ? c.Contains("%") ? "%" : null : sec ? "T" : "t";
    }

    /// <summary>A number, a date or a yes as the sheet shows it, a number with all its decimals for a copy. Null for words.</summary>
    static string Shown(string v, string kind, string date, bool early, bool all = false)
    {
        if (kind == "b") return v == "1" ? "TRUE" : "FALSE"; if (kind is not (null or "n") || !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return null;
        // Excel believes that 1900 had a 29th of February: before it, its days are one behind.
        var day = date is "d" or "g" or "G"; var from = !day ? 0 : early ? 1462 : d < 60 ? 1 : 0; if (date == "%") d *= 100;
        // Midnight is 0, but no day is. A time is often a hair before its second.
        else if (date != null && d + from < 2958465 && d >= (day && !early ? 1 : 0))
        {
            d += from; var s = (long)Math.Round(d * 86400); return date[0] == '[' ? s / 3600 + ":" + (s / 60 % 60).ToString("00") + (date == "[s]" ? ":" + (s % 60).ToString("00") : "") : DateTime.FromOADate(date == "d" ? d : s / 86400.0).ToString(date, Text.Region);
        }
        // Past what Excel writes in full, only the powers of ten still say something.
        return d.ToString(Math.Abs(d) >= 1e21 || all && d != 0 && Math.Abs(d) < 1e-15 ? "G15" : all ? "0.##############################" : Math.Abs(d) < 1 ? "0.####" : "0.##", Text.Region) + (date == "%" ? "%" : "");
    }

    /// <summary>The column in "AB12", counted from 0.</summary>
    static int Column(string at, int next) { if (at == null) return next; var col = 0; foreach (var x in at) if (char.IsLetter(x) && col < 999) col = col * 26 + char.ToUpperInvariant(x) - 64; return col - 1; }

    /// <summary>All the visible sheets of a workbook.</summary>
    static void Sheets(Copy all, Zip z)
    {
        var main = Front(z, "xl/workbook.xml"); var links = Links(z, main); string At(string kind, string usual) => links.TryGetValue(kind, out var x) ? x : usual;
        var styles = Dates(new Tags(z.Text(At("/styles", "xl/styles.xml")), true)); var words = Shared(z.Text(At("/sharedStrings", "xl/sharedStrings.xml"))); var early = Early(new Tags(z.Text(main), true)); var b = new StringBuilder();
        foreach (var (name, part) in Parts(z, main, "sheet"))
        {
            if (all.Full) return; int row = -1, col = -1; string kind = null, last = null, date = null;
            for (var t = new Tags(z.Text(part), true); !all.Full && t.Next();)
            {
                var n = t.Name; if (n == null) { if (last is not ("v" or "t") || col < 0 || b.Length > Copy.Raw) continue; b.Append(kind == "s" ? int.TryParse(t.Text, out var of) && of >= 0 && of < words.Count ? words[of] : "" : Shown(t.Text, kind, date, early, true) ?? Worded(t.Text)); continue; }
                if (n == "rph") { t.Skip(n); continue; }
                last = t.Close ? null : n;
                if (n == "row" && !t.Close) { row = int.TryParse(t["r"], out var r) ? r : row + 1; col = -1; }
                else if (n == "c" && !t.Close) { b.Clear(); col = Column(t["r"], col + 1); kind = t["t"]; date = int.TryParse(t["s"], out var x) && x >= 0 && x < styles.Count ? styles[x] : null; }
                else if (n == "c" && b.Length > 0) { all.Cell(row, col, b.ToString()); b.Clear(); }
            }
            all.Table(name);
        }
    }

    /// <summary>The words that the cells share, each written once in the file.</summary>
    static List<string> Shared(string xml)
    {
        var words = new List<string>(); var b = new StringBuilder(); string last = null;
        for (var t = new Tags(xml, true); t.Next();)
            if (t.Name == null) { if (last == "t" && b.Length < Copy.Raw) b.Append(t.Text); }
            else if (t.Name == "rph") t.Skip("rph");
            else { last = t.Close ? null : t.Name; if (t.Name == "si" && (t.Close || t.Empty)) { words.Add(b.Length == 0 ? "" : Worded(b.ToString())); b.Clear(); } }
        return words;
    }

    /// <summary>Excel writes a return as _x000D_.</summary>
    static string Worded(string raw) => WebUtility.HtmlDecode(raw).Replace("_x000D_", "");

    // ---- documents and slides

    static void Flow(Sheet s, string xml, bool open, Dictionary<string, Set> styles = null)
    {
        var all = s.All; var t = new Tags(xml, all != null); var b = new StringBuilder(); Set set = Set.Text, frame = Set.Text; bool said = false, list = false; int pages = 0, row = 0, cells = 0, para = 0; string titled = null;
        void Flush() { if (all != null) { if (b.Length > 0) all.Line(b.ToString(), row > 0 ? Set.Text : set, row > 0); b.Clear(); set = Set.Text; return; } if (b.Length > 0) Add(s, set, WebUtility.HtmlDecode(b.ToString())); b.Clear(); set = Set.Text; }
        Set Head() => all == null && s.Lines.Count == 0 ? Set.Title : Set.Head;
        while (!Full(s) && t.Next())
        {
            var n = t.Name; if (n == null) { if (said && b.Length < (all != null ? Copy.Raw : 2000)) b.Append(t.Text); continue; }
            if (all != null && Apart(n)) continue;
            if (n is "p" or "h")
            {
                // A picture or a box inside a paragraph has paragraphs of its own: after them, the first one goes on.
                if (t.Empty) continue; para = all == null ? t.Close ? 0 : 1 : Math.Max(0, para + (t.Close ? -1 : 1)); if (row > 0) { b.Append(' '); said = open && para > 0; continue; }
                Flush(); said = open && para > 0; if (!t.Close) set = n == "h" ? Head() : titled != null && t["style-name"] == titled || all != null && open && t["style-name"] == "Title" || frame == Set.Title ? Set.Title : list ? Set.Bullet : Set.Text;
            }
            else if (n == "t") { if (!open) said = !t.Close && !t.Empty; }
            else if (n is "tr" or "table-row") { Flush(); row = t.Close ? 0 : 1; }
            else if (n is "br" or "tab" or "s" or "line-break") b.Append(' ');
            else if (n == "list-item") list = !t.Close;
            else if (t.Close) continue;
            else if (n == "pstyle")
            {
                var v = t["val"]?.ToLowerInvariant() ?? ""; var name = v.TrimEnd("0123456789".ToCharArray());
                // Word names its styles in the language it was installed in.
                if (name is "title" or "titre" or "titel" or "ttulo" or "titolo" or "heading" or "berschrift" or "kop") set = name == v ? Set.Title : Head();
            }
            else if (n is "numpr" or "buchar" or "buautonum") { if (set == Set.Text) set = Set.Bullet; }
            else if (n == "sp") frame = Set.Text;
            else if (n == "ph") { var v = t["type"]; if (v is "title" or "ctrTitle") frame = Set.Title; else if (v is "sldNum" or "dt" or "ftr") t.Skip("sp"); }
            else if (n == "frame") frame = t["class"] == "title" ? Set.Title : Set.Text;
            else if (n == "style" && t["parent-style-name"] == "Title") titled = t["name"];
            else if (n == "page" && ++pages > 1) break;
            else if (n is "fallback" or "tracked-changes" or "annotation" or "notes" && !t.Empty) t.Skip(n);
        }
        Flush();

        // What only matters to the whole document: true when there is nothing more to do with this tag.
        bool Apart(string n)
        {
            if (n is "tr" or "table-row")
            {
                // A table inside a cell belongs to that cell.
                if (t.Empty) return true; if (row > (t.Close ? 1 : 0)) b.Append(' '); else { Flush(); cells = 0; }
                row = Math.Max(0, row + (t.Close ? -1 : 1)); return true;
            }
            if (n is "tc" or "table-cell" or "covered-table-cell") { if (!t.Close && row == 1 && cells++ > 0) b.Append(Copy.Next); return true; }
            if (n is "tab" or "ptab") { b.Append(row > 0 ? ' ' : Copy.Next); return true; }
            if (n is "br" or "cr" or "line-break" && row == 0 && set == Set.Text) { Flush(); return true; }
            if (n == "cr") { b.Append(' '); return true; } if (n == "nobreakhyphen") { b.Append('-'); return true; }
            if (n == "frame" && t.Close) { frame = Set.Text; return true; }
            if (t.Close) return false;
            if (n is "del" or "movefrom" or "pprchange" or "note" or "desc" || n == "title" && t.Of("svg:") || all.Slides && (n == "page-number" || open && n is "date" or "time" || n == "fld" && t["type"] is { } x && (x == "slidenum" || x.StartsWith("datetime")))) { t.Skip(n); return true; }
            if (n == "frame" && t["class"] is "page-number" or "date-time" or "footer" or "header") { t.Skip(n); return true; }
            if (n == "page") { Flush(); all.Slide(); frame = Set.Text; return true; }
            if (n == "pstyle" && styles != null && styles.TryGetValue(t["val"] ?? "", out var known)) { set = known; return true; }
            if (n == "outlinelvl" && t["val"] != "9") set = Set.Head; else if (n == "numid" && t["val"] == "0" && set == Set.Bullet) set = Set.Text;
            return false;
        }
    }
}

/// <summary>Walks through HTML or XML, one tag or one run of words at a time. It never goes back, fetches nothing and knows no entity of its own: no file can slow it down or make it open another one.</summary>
sealed class Tags
{
    readonly string s; readonly bool all, page; int at, tag, from, to; HashSet<string> open;
    /// <summary>Of the tag, in small letters and without its prefix. Null for words.</summary>
    public string Name { get; private set; }
    /// <summary>The words, or what a title holds. No more of them than anyone would show.</summary>
    public string Text { get; private set; }
    public bool Close { get; private set; }
    public bool Empty { get; private set; }
    /// <summary>With "all", nothing is shortened. Only a "page" has scripts, styles and titles that hold no tags: in a document those names mean something else.</summary>
    public Tags(string text, bool all = false, bool page = false) { s = text ?? ""; this.all = all; this.page = page; }

    int Find(string what, int i) => s.IndexOf(what, i, StringComparison.OrdinalIgnoreCase) is >= 0 and var n ? n : s.Length;
    bool Opens(int i) => s[i] == '<' && i + 1 < s.Length && (char.IsLetter(s[i + 1]) || s[i + 1] is '/' or '!' or '?');

    public bool Next()
    {
        while (at < s.Length)
        {
            var i = at; Name = Text = null;
            if (!Opens(i)) { do i++; while (i < s.Length && !Opens(i)); Text = s.Substring(at, Math.Min(all ? Copy.Raw : 4000, i - at)); at = i; return true; }
            if (s[i + 1] is '!' or '?') { at = string.CompareOrdinal(s, i, "<!--", 0, 4) == 0 ? Find("-->", i + 4) + 3 : Find(">", i) + 1; continue; }
            tag = i; Close = s[i + 1] == '/'; if (Close) i++; var name = ++i; while (i < s.Length && s[i] > ' ' && s[i] is not ('>' or '/')) { if (s[i] == ':') name = i + 1; i++; }
            Name = s.Substring(name, all ? Math.Min(99, i - name) : i - name).ToLowerInvariant(); from = i; char quote = '\0', last = ' ';
            // A ">" between quotes does not end the tag.
            for (; i < s.Length && (quote != 0 || s[i] != '>'); i++) if (quote != 0) { if (s[i] == quote) quote = '\0'; } else { if (last == '=' && s[i] is '"' or '\'') quote = s[i]; if (s[i] > ' ') last = s[i]; }
            // Cut in the middle of a tag: nothing more to say.
            if (i >= s.Length) { at = i; return false; }
            to = i; Empty = last == '/'; at = i + 1;
            if (page && !Close && !Empty && Name is "script" or "style" or "title" or "textarea") { i = Find("</" + Name, at); Text = s.Substring(at, Math.Min(4000, i - at)); at = i; }
            // A title may be there and say nothing.
            if (page && !Close && Empty && Name == "title") Text = ""; return true;
        }
        return false;
    }

    /// <summary>True when the name in the file comes with this prefix.</summary>
    public bool Of(string prefix) => from - Name.Length - prefix.Length is > 0 and var i && string.CompareOrdinal(s, i, prefix, 0, prefix.Length) == 0;

    /// <summary>What an attribute says, "" when it is only there, null when it is not. ":id" is the one that has a prefix.</summary>
    public string this[string name]
    {
        get
        {
            for (var i = from; i < to;)
            {
                while (i < to && (s[i] <= ' ' || s[i] == '/')) i++; var key = i; while (i < to && s[i] > ' ' && s[i] is not ('=' or '/')) i++; var end = i; while (i < to && s[i] <= ' ') i++;
                int a = i, z = i;
                if (i < to && s[i] == '=')
                {
                    i++; while (i < to && s[i] <= ' ') i++; a = i;
                    if (i < to && s[i] is '"' or '\'') { z = s.IndexOf(s[i], i + 1, to - i - 1); if (z < 0) z = to; a++; i = z + 1; } else { while (i < to && s[i] > ' ') i++; z = i; }
                }
                var k = end - name.Length; if (k >= key && (k == key || s[k - 1] == ':' || name[0] == ':') && string.Compare(s, k, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0) return WebUtility.HtmlDecode(s.Substring(a, z - a));
            }
            return null;
        }
    }

    /// <summary>Goes past the end of the element we are in. False when it is known to have none.</summary>
    public bool Skip(string name)
    {
        if (open != null && (open.Contains(name) || open.Count > 8)) return false; int start = tag, deep = Empty && Name == name ? 0 : 1; while (deep > 0 && Next()) if (Name == name) deep += Close ? -1 : Empty ? 0 : 1;
        // Never closed: back to the tag, or the rest of the page would be lost. The next time it is told that there is no end to go to, since each search reads all that is left.
        if (deep > 0 && all) { at = start; (open ??= new()).Add(name); }
        return true;
    }
}

/// <summary>What a zip holds. The reader that comes with Windows keeps the whole list in memory, however long it is: this one walks through it.</summary>
sealed class Zip
{
    /// <summary>The most to unpack for one part, for a part that only points to others, and for all of them: a loop or a bomb ends there.</summary>
    public const int One = 40 << 20, Side = 4 << 20, Every = 100 << 20;
    readonly Stream s; readonly long at, end, shift; readonly Copy all; Dictionary<string, (string Name, long At, int Way, long Size)> index; long left = Every;

    /// <summary>With "all", parts are read whole and found at once, since many will be asked for.</summary>
    public Zip(Stream s, Copy all = null)
    {
        this.all = all;
        this.s = s; var back = Math.Max(0, s.Length - 65557); s.Position = back; var b = Reader.Take(s, 65557);
        for (var i = b.Length - 22; i >= 0; i--)
        {
            if (b[i] != 'P' || b[i + 1] != 'K' || b[i + 2] != 5 || b[i + 3] != 6) continue;
            // Something may stand before the archive, and then every place is off by as much.
            long size = BitConverter.ToUInt32(b, i + 12), from = BitConverter.ToUInt32(b, i + 16); end = back + i;
            // Some programs always add the record for archives over 4 GB, just before this one.
            if (i >= 76 && BitConverter.ToInt32(b, i - 20) == 0x07064B50 && BitConverter.ToInt32(b, i - 76) == 0x06064B50) { end -= 76; if (size == uint.MaxValue) size = BitConverter.ToInt64(b, i - 36); if (from == uint.MaxValue) from = BitConverter.ToInt64(b, i - 28); }
            at = end - size; shift = at - from; if (shift < 0) throw new InvalidDataException(); return;
        }
        throw new InvalidDataException();
    }

    IEnumerable<(string Name, long At, int Way, long Size)> Entries()
    {
        s.Position = at;
        for (var n = 0; n < (all != null ? 65535 : 6000) && s.Position < end; n++)
        {
            var h = Reader.Take(s, 46); if (h.Length < 46 || BitConverter.ToInt32(h, 0) != 0x02014B50) throw new InvalidDataException();
            int name = BitConverter.ToUInt16(h, 28); var b = Reader.Take(s, name); var more = Reader.Take(s, BitConverter.ToUInt16(h, 30)); Reader.Take(s, BitConverter.ToUInt16(h, 32));
            // A number that does not fit is written as FFFFFFFF, and in full further on: the size, the packed size, the place, and only those that need it.
            long size = BitConverter.ToUInt32(h, 24), place = BitConverter.ToUInt32(h, 42);
            for (var i = 0; i + 4 <= more.Length; i += 4 + BitConverter.ToUInt16(more, i + 2))
            {
                if (BitConverter.ToUInt16(more, i) != 1) continue; var p = i + 4; long Full(long had) { if (had != uint.MaxValue || p + 8 > more.Length) return had; p += 8; return BitConverter.ToInt64(more, p - 8); }
                size = Full(size); Full(BitConverter.ToUInt32(h, 20)); place = Full(place); break;
            }
            var t = Encoding.UTF8.GetString(b); if (t.IndexOf('\uFFFD') >= 0) t = Encoding.GetEncoding(437).GetString(b);
            yield return (t.Replace('\\', '/').TrimStart('/'), place + shift, (h[8] & 1) != 0 ? -1 : BitConverter.ToUInt16(h, 10), size);
        }
    }

    public bool Has(string name)
    {
        if (index == null) { index = new(StringComparer.OrdinalIgnoreCase); foreach (var e in Entries()) if (e.Name.Length < 300 && !index.ContainsKey(e.Name)) index[e.Name] = e; }
        return index.ContainsKey(name);
    }

    /// <summary>The beginning of one of the files inside. Null when it is not there.</summary>
    public string Text(string name, int most = One)
    {
        if (all != null) return Has(name) ? Unpacked(index[name], Math.Min(most, left)) : null;
        // A small archive can hold a huge file: never more than its beginning.
        foreach (var e in Entries()) if (e.Name == name) return Unpacked(e, 131072); return null;
    }

    /// <summary>One of the files inside as it is, or null.</summary>
    public byte[] Bytes(string name, int most) { foreach (var e in Entries()) if (e.Name == name) return e.Size > most ? null : Raw(e, most); return null; }

    string Unpacked((string Name, long At, int Way, long Size) e, long most) => Raw(e, most) is { } b ? Reader.Decode(b) : null;
    byte[] Raw((string Name, long At, int Way, long Size) e, long most)
    {
        s.Position = e.At; var h = Reader.Take(s, 30); if (h.Length < 30 || BitConverter.ToInt32(h, 0) != 0x04034B50 || e.Way is not (0 or 8)) return null; s.Position = e.At + 30 + BitConverter.ToUInt16(h, 26) + BitConverter.ToUInt16(h, 28);
        most = Math.Min(e.Size, most); using var d = e.Way == 0 ? null : new DeflateStream(s, CompressionMode.Decompress, true); var b = Reader.Take(d ?? s, most);
        if (all != null) { left -= b.Length; if (b.Length == most && e.Size > most) all.Cut = true; } return b;
    }

    /// <summary>The first level, folders first. When all of it sits in a single folder, what that one holds.</summary>
    public void List(Sheet s)
    {
        var inside = ""; for (var pass = 0; ; pass++)
        {
            List<string> folders = new(), files = new();
            foreach (var e in Entries())
            {
                if (!e.Name.StartsWith(inside, StringComparison.Ordinal) || e.Name.StartsWith("__MACOSX") || e.Name.EndsWith(".DS_Store")) continue;
                var name = e.Name.Substring(inside.Length); var cut = name.IndexOf('/'); if (cut >= 0) name = name.Substring(0, cut);
                var to = cut < 0 ? files : folders; if (name != "" && to.Count < Reader.Most && !to.Contains(name)) to.Add(name); if (folders.Count == Reader.Most) break;
            }
            if (folders.Count == 1 && files.Count == 0 && pass < 2) { inside += folders[0] + "/"; continue; }
            foreach (var x in folders) Reader.Add(s, Set.Folder, x); foreach (var x in files) Reader.Add(s, Set.File, x); return;
        }
    }
}

/// <summary>The title of a PDF and the words of its first page, when they are written plainly enough to be sure of them.</summary>
sealed class Pdf
{
    static readonly Encoding Latin = Encoding.GetEncoding(28591);
    readonly Stream s; readonly Dictionary<int, long> places = new(); int lost, sure;
    public Pdf(Stream s) => this.s = s;

    string Raw(long from, int most) { s.Position = from; return Latin.GetString(Reader.Take(s, most)); }
    static int Find(string t, string what, int from = 0) => t.IndexOf(what, from, StringComparison.Ordinal);

    /// <summary>Where the value of a key begins, or -1.</summary>
    static int Key(string t, string key)
    {
        for (var i = 0; (i = Find(t, key, i)) >= 0;) { i += key.Length; if (i < t.Length && !char.IsLetterOrDigit(t[i])) { while (i < t.Length && t[i] is ' ' or '\r' or '\n' or '[') i++; return i; } }
        return -1;
    }

    static int Number(string t, ref int i) { while (i < t.Length && char.IsWhiteSpace(t[i])) i++; var n = 0; for (; i < t.Length && t[i] is >= '0' and <= '9'; i++) n = n * 10 + t[i] - '0'; return n; }
    static int Number(string t, string key) { var i = Key(t, key); return i < 0 ? 0 : Number(t, ref i); }

    string Thing(int n) { if (!places.TryGetValue(n, out var at)) return ""; var t = Raw(at, 8192); var end = Find(t, "endobj"); return end < 0 ? t : t.Substring(0, end); }
    /// <summary>What a key holds, there or elsewhere in the file.</summary>
    string Value(string t, string key) { var i = Key(t, key); return i < 0 || i >= t.Length ? "" : char.IsDigit(t[i]) ? Thing(Number(t, ref i)) : t.Substring(i); }

    string Unpacked(int n)
    {
        var t = Thing(n); var i = Find(t, "stream"); if (i < 0) return ""; var head = t.Substring(0, i); i += 6; if (i < t.Length && t[i] == '\r') i++; if (i < t.Length && t[i] == '\n') i++;
        if (Find(head, "/Filter") < 0) { t = Raw(places[n] + i, 65536); i = Find(t, "endstream"); return i < 0 ? t : t.Substring(0, i); }
        if (Find(head, "/FlateDecode") < 0 || Find(head, "85") >= 0 && Find(head, "ASCII85") >= 0) return "";
        s.Position = places[n] + i + 2; using var d = new DeflateStream(s, CompressionMode.Decompress, true); return Latin.GetString(Reader.Take(d, 65536));
    }

    public void Read(Sheet sheet)
    {
        var t = Raw(Math.Max(0, s.Length - 2048), 2048); var i = t.LastIndexOf("startxref", StringComparison.Ordinal); if (i < 0) return;
        i += 9; long at = Number(t, ref i); string trailer = "";
        for (var n = 0; n < 4 && at > 0; n++)
        {
            t = Raw(at, 65536); if (!t.StartsWith("xref")) return; i = 4;
            while (true)
            {
                int first = Number(t, ref i), many = Number(t, ref i); while (i < t.Length && t[i] <= ' ') i++; if (many == 0) break;
                for (var k = 0; k < many && i + 18 <= t.Length; k++, i += 20) if (t[i + 17] == 'n' && long.TryParse(t.Substring(i, 10), out var place) && !places.ContainsKey(first + k)) places[first + k] = place;
            }
            i = Find(t, "trailer"); if (i < 0) break; t = t.Substring(i); trailer += t; at = Number(t, "/Prev");
        }
        if (Key(trailer, "/Encrypt") >= 0) return;
        t = Thing(Number(trailer, "/Info")); i = Key(t, "/Title"); if (i > 0 && i < t.Length && t[i] is '(' or '<') { var title = Words(String(t, ref i)); if (Real(title)) Reader.Add(sheet, Set.Title, title); }
        t = Value(Thing(Number(trailer, "/Root")), "/Pages"); var shared = ""; for (var n = 0; n < 9 && Find(t, "/Kids") >= 0; n++) { if (Key(t, "/Resources") >= 0) shared = t; t = Value(t, "/Kids"); }
        var fonts = Value(Value(Key(t, "/Resources") >= 0 ? t : shared, "/Resources"), "/Font"); i = Key(t, "/Contents"); if (i < 0) return; var body = "";
        for (var n = 0; n < 4 && i < t.Length && char.IsDigit(t[i]) && body.Length < 65536; n++) { body += Unpacked(Number(t, ref i)) + "\n"; Number(t, ref i); while (i < t.Length && t[i] is ' ' or 'R' or '\r' or '\n') i++; }
        var lines = Page(body, fonts); var all = string.Join(" ", lines); var words = all.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); var asian = all.Any(c => c >= 0x2E80);
        // Cut in pieces, or letters that mean nothing: better nothing than that.
        if (words.Length < 3 || lost * 50 > sure || all.Count(char.IsLetterOrDigit) < all.Length * 0.6 || !asian && (words.Average(w => w.Length) is < 2.7 or > 14 || words.Count(w => w.Length == 1) * 4 > words.Length)) return;
        foreach (var l in lines) Reader.Add(sheet, Set.Text, l);
    }

    /// <summary>Many programs leave the name of the file they came from.</summary>
    static bool Real(string t) { var x = t.ToLowerInvariant(); return t.Count(char.IsLetter) > 2 && !x.StartsWith("microsoft ") && !x.StartsWith("untitled") && !x.StartsWith("sans titre") && !(x.LastIndexOf('.') is > 0 and var dot && dot >= x.Length - 6 && dot < x.Length - 2 && x.IndexOf(' ', dot) < 0); }

    static string Words(string t) => t.StartsWith("þÿ") ? Encoding.BigEndianUnicode.GetString(Latin.GetBytes(t.Substring(2))) : Encoding.GetEncoding(1252).GetString(Latin.GetBytes(t));

    /// <summary>The bytes of a string, written in letters or in hexadecimal.</summary>
    static string String(string t, ref int i)
    {
        var b = new StringBuilder();
        if (t[i] == '<')
        {
            int have = 0, n = 0; for (i++; i < t.Length && t[i] != '>'; i++) { if (!Uri.IsHexDigit(t[i])) continue; have = have * 16 + Uri.FromHex(t[i]); if (++n % 2 == 0) { b.Append((char)have); have = 0; } }
            return b.ToString();
        }
        var deep = 1;
        for (i++; i < t.Length; i++)
        {
            var c = t[i]; if (c == '(') deep++; if (c == ')' && --deep == 0) break;
            if (c == '\\' && ++i < t.Length)
            {
                c = t[i]; if (c is '\r' or '\n') continue;
                if (c is >= '0' and < '8') { var n = 0; var k = 0; for (; k < 3 && i + k < t.Length && t[i + k] is >= '0' and < '8'; k++) n = n * 8 + t[i + k] - '0'; i += k - 1; c = (char)(n & 255); }
                else c = c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => c };
            }
            b.Append(c);
        }
        return b.ToString();
    }

    sealed class Font { public readonly Dictionary<int, string> Says = new(); public int Bytes = 1; public bool Plain; }

    Font Learn(string t)
    {
        var f = new Font(); var map = Number(t, "/ToUnicode");
        if (map == 0) { f.Plain = Find(t, "/Type0") < 0 && Find(t, "/Type3") < 0 && Find(Value(t, "/Encoding") is { Length: > 0 } e && e[0] != '/' ? e : "", "/Differences") < 0 && (Find(t, "/WinAnsiEncoding") >= 0 || Key(t, "/FontDescriptor") < 0); return f; }
        var c = Unpacked(map);
        for (var i = 0; (i = Find(c, "beginbf", i)) >= 0;)
        {
            var range = c[Math.Min(c.Length - 1, i + 7)] == 'r'; var end = Find(c, "endbf", i); if (end < 0) end = c.Length;
            string Next() { while (i < end && c[i] is not ('<' or '[')) i++; if (i < end && c[i] == '[') return "["; return i < end ? String(c, ref i) : null; }
            int Code(string x) => x.Aggregate(0, (n, y) => n * 256 + y & 0xFFFF); string Wide(string x) => Encoding.BigEndianUnicode.GetString(Latin.GetBytes(x));
            while (Next() is { } a && a != "[")
            {
                f.Bytes = Math.Max(1, a.Length); int first = Code(a), last = range && Next() is { } z ? Code(z) : first; var to = Next(); if (to == null) break; var each = to == "["; if (each) { i++; to = Next(); }
                for (var n = first; n <= last && f.Says.Count < 4000 && !string.IsNullOrEmpty(to); n++) { var said = Wide(to); if (!each && n > first) said = said.Substring(0, said.Length - 1) + (char)(said[said.Length - 1] + n - first); f.Says[n] = said; if (each && n < last) to = Next(); }
            }
            i = Math.Max(i, end);
        }
        return f;
    }

    string[] Page(string t, string fonts)
    {
        List<string> lines = new(); StringBuilder line = new(), held = new(); var known = new Dictionary<string, Font>(); Font font = null; var name = ""; double last = 0, down = 0, moved = 0; var array = false;
        void Line() { if (line.Length > 0) lines.Add(line.ToString()); line.Clear(); }
        void Show(string raw)
        {
            if (font == null) { lost += raw.Length; return; }
            if (font.Plain) { held.Append(Words(raw)); sure += raw.Length; return; }
            for (var i = 0; i + font.Bytes <= raw.Length; i += font.Bytes) if (font.Says.TryGetValue(font.Bytes == 1 ? raw[i] : raw[i] << 8 | raw[i + 1], out var x) && x[0] is >= ' ' and not (>= '\uE000' and < '\uF900')) { held.Append(x); sure++; } else lost++;
        }
        for (var i = 0; i < t.Length && lines.Count < Reader.Most; i++)
        {
            var c = t[i]; if (c <= ' ' || c is '>' or '{' or '}' or ')') continue;
            if (c == '(' || c == '<' && i + 1 < t.Length && t[i + 1] != '<') { Show(String(t, ref i)); continue; }
            if (c == '<') { i++; continue; }
            if (c is '[' or ']') { array = c == '['; continue; }
            var from = i; while (i + 1 < t.Length && t[i + 1] > ' ' && "/[]()<>".IndexOf(t[i + 1]) < 0) i++; var w = t.Substring(from, i - from + 1);
            if (c == '/') { name = w; continue; }
            // A wide step back between two pieces is how many programs write a space.
            if (char.IsDigit(c) || c is '-' or '+' or '.') { double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out last); if (array && last < -200 && held.Length > 0) held.Append(' '); continue; }
            if (w == "BI") break;
            if (w == "Tf") { if (!known.TryGetValue(name, out font)) known[name] = font = Value(fonts, name) is { Length: > 0 } f ? Learn(f) : null; }
            else if (w is "T*" or "'" or "\"" || w is "Td" or "TD" && last != 0 || w == "Tm" && Math.Abs(last - down) > 1 || w == "cm" && last != moved) Line(); else if (w is "Td" or "TD" or "Tm" && line.Length > 0) line.Append(w == "Tm" ? ' ' : '\u0001');
            if (w == "Tm") down = last; if (w == "cm") moved = last; if (w is "Tj" or "TJ" or "'" or "\"") line.Append(held); held.Clear();
        }
        Line(); var all = string.Join("\n", lines);
        // A small step to the right: between two words, or between two letters when the words already have their spaces.
        return all.Replace("\u0001", all.Count(x => x == ' ') * 12 > all.Length ? "" : " ").Split('\n');
    }
}
