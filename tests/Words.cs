using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>The words in pictures: how they are put back in order, and the second process that finds them.</summary>
static class WordTests
{
    /// <summary>"text x y wide high", one engine line per line, as the engine really cuts them.</summary>
    static List<Seen> Found(string t) => t.Trim().Split('\n').SelectMany((l, n) => l.Trim().Split('~').Select(w => { var c = w.Trim().Split(' '); double N(int i) => double.Parse(c[c.Length - i], CultureInfo.InvariantCulture); return new Seen(string.Join(" ", c.Take(c.Length - 4)), N(4), N(3), N(2), N(1), n); })).ToList();
    static void Laid(string found, string wanted, string what) => Tests.Same(Layout.Text(Found(found)).Replace("\n", "⏎"), wanted.Replace("\n", "⏎"), what);

    static void TestLayoutOfCode()
    {
        // Recorded from the engine: it read the right half of a line after everything else.
        Laid(@"export 49 51 105 27~function 174 49 142 24~total 336 49 88 24~(items 430 48 102 30~: 540 57 6 16~Item[], 572 49 119 30
let 86 93 50 24~sum 158 101 51 16~= 229 103 16 10~O 264 95 17 22~; 285 101 10 22
if 122 181 33 24~( 178 180 10 30~! 198 181 6 24~item. 212 181 82 24~price) 301 180 103 31~continue; 427 181 156 30
delivery 715 49 142 30
return 86 316 104 21~sum 212 321 51 16~+ 282 319 17 16~delivery; 319 313 156 30", "export function total(items: Item[], delivery\n  let sum = O;\n\n    if (!item.price) continue;\n\n\n  return sum + delivery;".Replace("\n\n\n", "\n\n"), "code keeps its columns and its indentation");
        Laid(@"Test 66 491 70 22~Files 158 489 86 24
Tests 156 535 88 22
failed 318 489 106 24~| 450 485 5 34~3 482 491 14 22~passed 517 489 105 30~(4) 646 488 46 30
1 284 491 14 22
failed 318 533 106 24~| 450 529 5 34~13 482 535 32 22~passed 535 533 105 30~(14) 664 532 64 30
1 284 535 14 22", "Test Files  1 failed | 3 passed (4)\n     Tests  1 failed | 13 passed (14)", "a terminal keeps its columns");
        Laid("src/cart 176 225 140 28~. 324 243 6 6~test. 336 227 84 22~ts 426 227 34 22~> 483 230 13 18~total 516 225 88 24~adds 625 225 69 24~delivery 715 225 142 30", "src/cart.test.ts > total adds delivery", "and the dots of a name stay in it");
    }

    static void TestLayoutOfPages()
    {
        Laid("Subtotal 20 10 60 14\nDelivery 20 34 56 16\nTotal 20 58 34 14\n$38.oo 260 10 46 14\n$5.OO 268 34 38 14\n$43.00 260 58 46 14", "Subtotal\t$38.00\nDelivery\t$5.00\nTotal\t$43.00", "a label and its value are one line");
        Laid("Something 20 10 80 16~went 106 12 38 12~wrong 150 12 46 15\nPlease 20 60 50 14~try 76 60 20 16~again 102 60 40 16\nlater 20 84 34 14", "Something went wrong\n\nPlease try again\nlater", "an empty line stays one");
        var two = string.Join("\n", Enumerable.Range(0, 5).Select(n => $"left 10 {10 + n * 20} 30 12~side 45 {10 + n * 20} 30 12~goes 80 {10 + n * 20} 30 12~on 115 {10 + n * 20} 14 12")) + "\n" + string.Join("\n", Enumerable.Range(0, 5).Select(n => $"right 210 {10 + n * 20} 34 12~side 250 {10 + n * 20} 30 12~comes 285 {10 + n * 20} 38 12~after 328 {10 + n * 20} 34 12"));
        Tests.Check(Layout.Text(Found(two)).Split('\n') is { } l && l.Take(5).All(x => x == "left side goes on") && l.Skip(l.Length - 5).All(x => x == "right side comes after"), "two columns are read one after the other: " + Layout.Text(Found(two)).Replace("\n", "⏎"));
        Tests.Same(Layout.Text(new List<Seen>()), "", "nothing found, nothing said"); Tests.Same(Layout.Text(new[] { new Seen("Hello", 0, 0, 40, 12, 0) }), "Hello", "a single word");
        foreach (var (raw, good) in new[] { ("l.4.2", "1.4.2"), ("1OO", "100"), ("O.5", "0.5"), ("2O26", "2026"), ("O2", "O2"), ("l1", "l1"), ("10l", "10l"), ("3.old", "3.old"), ("v1.lib", "v1.lib"), ("Olga", "Olga"), ("12:O5", "12:05"), ("43.ee", "43.00"), ("$43.eø", "$43.00"), ("43,øø", "43,00"), ("5.7e", "5.7e"), ("3e", "3e") }) Tests.Same(Layout.Text(new[] { new Seen(raw, 0, 0, raw.Length * 9, 12, 0) }), good, "digits in " + raw);
    }

    /// <summary>A picture of some text, the way a screenshot shows it.</summary>
    public static byte[] Picture(string text, string font = "Consolas", double size = 16, bool dark = true, bool clear = false, string underlined = null)
    {
        var t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font), size, dark ? Brushes.Gainsboro : Brushes.Black, 1); if (underlined != null) t.SetTextDecorations(TextDecorations.Underline, text.IndexOf(underlined), underlined.Length); int w = (int)t.Width + 60, h = (int)t.Height + 60;
        var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { if (!clear) dc.DrawRectangle(dark ? new SolidColorBrush(Color.FromRgb(24, 24, 27)) : Brushes.White, null, new Rect(0, 0, w, h)); dc.DrawText(t, new Point(30, 30)); }
        var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); r.Render(v); r.Freeze(); return Dib.ToPng(r);
    }

    /// <summary>What our own rules promise, whatever the engine of this Windows sees: each of these was really read that way.</summary>
    static void TestLayoutOfNumbers()
    {
        foreach (var (raw, good) in new[] {
            // A crossed 0 is no Ø, no € and no @.
            ("CVE-2Ø26-1Ø483,", "CVE-2026-10483,"), ("SØØ", "500"), ("SOØ", "500"), ("5ØØ", "500"), ("v2Ø.11.1", "v20.11.1"), ("9f3ac1bØ7de4,", "9f3ac1b07de4,"), ("sha256:4fØc9eØb7a2Ød5Ø8Øbb1e6aØc3Øf", "sha256:4f0c9e0b7a20d5080bb1e6a0c30f"), ("backup_2Ø25-12-3Ø.zip", "backup_2025-12-30.zip"),
            ("127.ø.ø.1:5432", "127.0.0.1:5432"), ("root@lø.ø.ø.løS", "root@10.0.0.105"), ("root@1Ø.Ø.Ø.1", "root@10.0.0.1"), ("192.168.Ø.1Ø:", "192.168.0.10:"), ("CSOIØ3:", "CS0103:"), ("CSØ1Ø3:", "CS0103:"), ("Øx8ØØ7ØØØ5", "0x80070005"), ("ox8ØØ7Ø643", "0x80070643"), ("OxC€OO€21A", "0xC000021A"),
            ("15€0", "1500"), ("5€€", "500"), ("2@26-12-3@.zip", "2026-12-30.zip"), ("9e€b7a20d5€80", "9e0b7a20d5080"), ("CS@103", "CS0103"), ("orders/1@@50?page", "orders/10050?page"), ("v2@.11.1", "v20.11.1"), ("gate A2@", "gate A20"), ("0.Sø", "0.50"), ("3Øs", "30s"), ("8Ø%", "80%"), ("Ø.5", "0.5"),
            // An open 4 is no U.
            ("TS23U5", "TS2345"), ("KB503UUU1", "KB5034441"), ("550e8u00-e29b-U1dU-a716-UU6655UU0000", "550e8400-e29b-41d4-a716-446655440000"), ("invoice-2026-0€U2.pdf", "invoice-2026-0042.pdf"),
            // The slashes of an address, versions, and the first quotation mark of a word.
            ("https:/(example.com/reset", "https://example.com/reset"), ("https:/example.com", "https://example.com"), ("http:(/10.0.0.8", "http://10.0.0.8"), ("https:/[www.example.org/docs", "https://www.example.org/docs"), ("https•.//example.com", "https://example.com"), ("http://files.example.net(shared/notes", "http://files.example.net/shared/notes"), ("tag/vl.0.2", "tag/v1.0.2"), ("Pouch-I.O.O-setup.exe", "Pouch-1.0.0-setup.exe"), ("I0", "10"), ("•total'", "'total'") })
            Tests.Same(Layout.Text(new[] { new Seen(raw, 0, 0, raw.Length * 9, 12, 0) }), good, "a code, " + raw);
        // On the grid of a code font, a long dash inside a name is a short one.
        Laid("invoice—2026—0042.pdf 10 10 189 12~108 235 10 27 12~KB 271 10 18 12\nkernel 10 30 54 12~6.8.0—50—generic 73 30 135 12\nplain 10 50 45 12~words 64 50 45 12~follow 118 50 54 12", "invoice-2026-0042.pdf    108 KB\nkernel 6.8.0-50-generic\nplain words follow", "a dash of a code font");
    }

    /// <summary>And what they must never touch.</summary>
    static void TestLayoutKeepsWords()
    {
        foreach (var line in new[] {
            "København, Tromsø, Ærø, Ørsted og Bodø", "smørrebrød med rødgrød og øl", "SÆLGER SØGES I SØBORG, KØB NU", "2100 København Ø", "50øre, 50 øre og 2 ØRE", "en ø, to øer", "sjøørret og røkelaks", "FRØ, SMØR, BRØD, ØL", "Øya 10, Bodø 8000", "Møtet er flyttet til 20. oktober",
            "Ø12 mm, Ø 25, Ø10,5", "12€50, 5€, €20, €10-€20, 3€ et 10€", "10.000 €", "me@example.com, ADMIN@10.0.0.1, web01@10.0.0.5, dig @8.8.8.8", "npm i react@18.2.0 lodash@4 @types/node@20", "user1@10.0.0.7:/var", "u1@10.0.0.7, icon@2x.png, 1@2x.png",
            "Où est le café ? À côté de l'hôtel", "L'été, 20 élèves ont réussi à Orléans", "un œuf, une sœur, le maïs", "Größe über München, 30 Gäste", "Österreich, Öl, Übung 3b, Straße 12a", "El niño comió 3 piñas en España", "¿Qué? ¡Sí! José, Úrsula, Íñigo",
            "SOS: OSLO, SOLO, IO and ILLINOIS", "Oliver, Isla and Zoe", "O2, H2O, S3, S24, B2B, 2U, 4K", "USA, U.S., I.O.U., S.O.S., U.2", "Use 1U or 2U, U2 and U23", "I am, It is, II and III", "queue, aqua, 3 quid", "•Don't •Can't • Item", "the dogs' bowl", "word—word, 1914–1918", "https://link.com and http://a.b", "https://example.org/wiki/Mercury_(planet)", "(see https://example.com)", "http://[::1]:80, http://[fe80::1]/", "file:/C:/x", "and/or, km/h", "Solo qui, un uovo" })
            Tests.Same(Layout.Text(new[] { new Seen(line, 0, 0, line.Length * 9, 12, 0) }), line, "words");
        foreach (var (a, b, good) in new[] { ("10U83", "10483", "10483"), ("CVE-2026-19483", "CVE-2026-10483", "CVE-2026-10483"), ("TS234S", "TS2345", "TS2345"), ("1€483", "1Ø483", "1€483"), ("120.300", "1200300", "120.300"), ("H2O", "H20", "H2O"), ("København", "K0benhavn", "København"), ("IO", "10", "IO"), ("S24", "524", "S24"), ("B2B", "82B", "B2B"), ("48", "480", "48"), ("24.0u", "24.04", "24.04"), ("3a", "34", "34"), ("12th", "121h", "12th") }) Tests.Same(Layout.Agreed(a, b), good, $"{a} read again as {b}");
    }

    /// <summary>A code that no reading saw is found by its ink, cut between its letters, and put together again.</summary>
    static void TestInkMissed()
    {
        const string Line = "error ERR_CONNECTION_REFUSED here"; var s = Pictures.FromPng(Picture("one line above\n" + Line + "\none line below", "Consolas", 16)); var f = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, h = f.PixelHeight; var px = new byte[w * h * 4]; f.CopyPixels(px, w * 4, 0);
        // Consolas 16: a letter is 8.8 wide, a line 18.7 high, and the text begins at 30, 30.
        Seen At(string t, int row, int column) => new(t, 30 + column * 8.797, 33 + row * 18.73, t.Length * 8.797, 12, row); var words = new List<Seen> { At("one", 0, 0), At("line", 0, 4), At("above", 0, 9), At("error", 1, 0), At("here", 1, 29), At("one", 2, 0), At("line", 2, 4), At("below", 2, 9) };
        var missed = Ink.Missed(words, px, w, h); Tests.Check(missed.Count == 1, "one place where nothing was read: " + string.Join(" ", missed)); if (missed.Count != 1) return; var r = missed[0]; double x0 = 30 + 6 * 8.797, x1 = 30 + 28 * 8.797; Tests.Check(r.X <= x0 + 1 && r.X > x0 - 9 && r.X + r.Width >= x1 - 1 && r.X + r.Width < x1 + 9 && r.Y is > 45 and < 54 && r.Y + r.Height is > 62 and < 71, "all of it and nothing else: " + r);
        var parts = Ink.Pieces(r, 44, 12, px, w); Tests.Check(parts.Count is >= 4 and <= 6 && parts[0].X == r.X && parts.Zip(parts.Skip(1), (a, b) => a.X + a.Width == b.X).All(x => x) && parts.Sum(p => p.Width) == r.Width, "in pieces that make the whole"); Tests.Check(parts.Skip(1).All(p => Math.Abs((p.X - 30) / 8.797 - Math.Round((p.X - 30) / 8.797)) < 0.25), "each cut stands between two letters: " + string.Join(" ", parts.Select(p => $"{(p.X - 30) / 8.797:0.00}")));
        Tests.Check(Ink.Missed(words.Append(At("ERR_CONNECTION_REFUSED", 1, 6)).ToList(), px, w, h).Count == 0, "nothing is missed when every word was read"); Tests.Check(Ink.Missed(new List<Seen>(), px, w, h).Count == 0, "and without any word, nobody knows what to look for");
        Tests.Same(string.Join("|", Ink.Joined(new List<List<Seen>> { new() { new("ERR_C", 0, 0, 40, 12, 0) }, new() { new("ONN", 42, 0, 30, 12, 1), new("at", 80, 0, 16, 12, 1) }, new() { new("9", 108, 0, 8, 12, 2) } }, 12, 7).Select(x => x.Text + x.Line)), "ERR_CONN7|at7|97", "pieces that touch are one word, the others keep their distance");
    }

    /// <summary>How much of a text was read right, spaces aside, from 0 to 1.</summary>
    static double Right(string got, string wanted) => 1 - (double)Letters.Wrong(got, wanted) / wanted.Count(c => !char.IsWhiteSpace(c));
    static IEnumerable<string> Languages => Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag);
    /// <summary>The first language of this Windows that begins like one of these, null when it has none.</summary>
    public static string Reads(params string[] some) => Languages.FirstOrDefault(l => some.Any(s => l.StartsWith(s, StringComparison.OrdinalIgnoreCase)));

    /// <summary>These lines, in each font, size and ground, in one language or as this Windows is set: the engine of another Windows may take a letter for another, so what counts is how many are right.</summary>
    static void ReadIn(string language, double least, (string Font, double Size, bool Dark)[] ways, params string[] texts)
    {
        var d = Tests.Dir("read in " + language); double wrong = 0, of = 0; Scribe.ReadIn(language);
        try
        {
            foreach (var (font, size, dark) in ways) for (var n = 0; n < texts.Length; n++)
            {
                var f = Path.Combine(d, $"{n} {font} {size} {dark}.png"); File.WriteAllBytes(f, Picture(texts[n], font, size, dark)); var got = Scribe.InPicture(f); var part = Right(got, texts[n]); wrong += Letters.Wrong(got, texts[n]); of += texts[n].Count(c => !char.IsWhiteSpace(c));
                Tests.Check(part >= least - 0.1 && got.Count(c => c == '\n') == texts[n].Count(c => c == '\n'), $"{language ?? "as set"}, {font} {size}, {part:P0} right: {got?.Replace("\n", "⏎")}");
            }
        }
        finally { Scribe.ReadIn(null); }
        Tests.Check(1 - wrong / of >= least, $"{language ?? "as set"}: {1 - wrong / of:P1} of the letters are right, wanted {least:P0}"); Console.WriteLine($"  read in {language ?? "the language of this Windows"}: {1 - wrong / of:P1} of {of} letters right");
    }

    const string Codes = "HRESULT 0x80070005 (E_ACCESSDENIED)\nerror TS2345 at 127.0.0.1:5432\ncommit 9f3ac1b07de4, node v20.11.1\nCVE-2026-10483, exit 500\nif (null || hello.wellKnown) OpenPanel(1, 11);";
    static readonly (string, double, bool)[] Everyday = { ("Consolas", 13, true), ("Consolas", 14, true), ("Consolas", 16, true), ("Consolas", 20, true), ("Segoe UI", 16, false) };

    /// <summary>In every language this Windows has, English among them: most people have only one.</summary>
    static void TestScribeReadsCodes()
    {
        foreach (var l in Languages.ToList()) ReadIn(l, 0.95, Everyday, Codes, "retry in 10 seconds, 11 times in all\nS3 BUCKET, S24 at port 5432\nupload to the S2 bucket, keep the old one", "see https://example.com/reset/access\nbefore the end of the week");
    }
    static void TestScribeReadsEnglish() => ReadIn(Reads("en"), 0.95, Everyday, "Something went wrong. Please try again\nafter 30 seconds, error 500", "Total: $1,250.00, was $80.00\nmeeting on 12 October 2026 at 14:30", "ERR_CONNECTION_REFUSED (-102)\nat total (src/cart.ts:108:20)");
    /// <summary>What the rules for code must leave alone: they once made "0t0" of a French "été", and "H0llo" of a greeting.</summary>
    static void TestScribeReadsAccents() => ReadIn(Reads(Accents), 0.95, new[] { ("Consolas", 16.0, true), ("Cascadia Mono", 16.0, true), ("Segoe UI", 15.0, false), ("Segoe UI", 20.0, false) }, "Répertoire de travail modifié\nle fichier a été créé à côté\n3 fichiers supprimés, 12 ajoutés", "Montant à régler : 84,20 €\navant le 12 janvier");
    /// <summary>The languages whose engines know é, à and ô.</summary>
    public static readonly string[] Accents = { "fr", "pt", "ca", "it" };

    /// <summary>Without the letters of its own language, a word may lose its accents, but it stays a word: no digit gets in.</summary>
    static void TestScribeKeepsWords()
    {
        var d = Tests.Dir("words kept"); var n = 0;
        foreach (var l in Languages.Append(null).ToList())
        {
            Scribe.ReadIn(l);
            try
            {
                foreach (var font in new[] { "Consolas", "Cascadia Mono" }) foreach (var text in new[] { "Répertoire de travail modifié\nle fichier a été créé à côté\nles fichiers ont été supprimés", "Hello there, only a few cool books\nare left to look at on the shelf\nplease close the door" })
                { var f = Path.Combine(d, ++n + ".png"); File.WriteAllBytes(f, Picture(text, font, 16)); var got = Scribe.InPicture(f); Tests.Check(got?.Length > 60 && !got.Any(char.IsDigit), $"no digit among the words, {l ?? "as set"}, {font}: {got?.Replace("\n", "⏎")}"); }
                foreach (var size in new[] { 15, 20 }) foreach (var text in new[] { "Hello there", "Voir le panier" }) { var f = Path.Combine(d, ++n + ".png"); File.WriteAllBytes(f, Picture(text, "Segoe UI", size, false)); var got = Scribe.InPicture(f); Tests.Check(Right(got, text) > 0.9 && got.Count(c => c == ' ') == text.Count(c => c == ' '), $"{l ?? "as set"}, Segoe UI {size}: {got}"); }
                { var f = Path.Combine(d, ++n + ".png"); const string Link = "https://example.com/reset/access", Said = "see " + Link + "\nbefore the end of the week"; File.WriteAllBytes(f, Picture(Said, underlined: Link)); var got = Scribe.InPicture(f); Tests.Check(Right(got, Said) >= 0.95 && got.Contains("https://"), $"{l ?? "as set"}, an address with a line under it: {got?.Replace("\n", "⏎")}"); }
            }
            finally { Scribe.ReadIn(null); }
        }
    }

    /// <summary>A whole screen of small letters holds two thousand words, and every one of them passes here.</summary>
    static void TestLayoutIsQuick()
    {
        var some = "the invoice CVE-2Ø26-1Ø483 of december was sent again to 127.ø.ø.1:5432 because https:/(example.com/a had changed, see (total 1 284,50) 9f3ac1bØ7de4".Split(' '); var words = Enumerable.Range(0, 2400).Select(n => new Seen(some[n % some.Length], 20 + n % 24 * 78, 20 + n / 24 * 12, 70, 9, n / 12)).ToList();
        Layout.Text(Layout.Both(words, words)); var least = long.MaxValue; for (var n = 0; n < 3; n++) { var c = Stopwatch.StartNew(); Layout.Text(Layout.Both(words, words)); least = Math.Min(least, c.ElapsedMilliseconds); } Console.WriteLine($"  2400 words compared and put in order in {least} ms"); Tests.Check(least < 400, $"a full screen of words in {least} ms");
    }

    static void TestLayoutSecondReading()
    {
        // Two columns. The first reading missed two words in a row: they go back into their own line.
        string Side(int x, string words) => string.Join("\n", Enumerable.Range(0, 6).Select(r => { var at = x; return string.Join("~", words.Split(' ').Select(w => { var wide = w.Sum(c => "ijlftr".IndexOf(c) >= 0 ? 4 : "mw".IndexOf(c) >= 0 ? 11 : 7); var o = $"{w} {at} {10 + r * 20} {wide} 12"; at += wide + 5; return o; })); }));
        var all = Found(Side(10, "the quick brown fox jumped here") + "\n" + Side(330, "and nobody saw it leave again")); var missed = all.Where((x, i) => x.Line == 2 && x.Text is "brown" or "fox" && x.Line == 2).ToList(); Tests.Same(missed.Count, 2, "two words are missing"); var first = all.Except(missed).ToList();
        var text = Layout.Text(Layout.Both(first, all)).Split('\n'); Tests.Check(text.Take(6).All(l => l == "the quick brown fox jumped here") && text.Skip(text.Length - 6).All(l => l == "and nobody saw it leave again"), "and stand where they belong: " + string.Join("⏎", text));
    }

    static void TestPlain()
    {
        foreach (var (raw, plain) in new[] { ("Été à l\u2019Œuvre", "ete a l'oeuvre"), ("STRASSE Straße", "strasse strasse"), ("cart.TS", "cart.ts"), ("ﬁnal ½", "final 1\u20442"), ("", ""), ("a\uD83D", "a\uD83D") }) Tests.Same(Text.Plain(raw), plain, "plain " + raw.Replace("\uD83D", "?"));
        var c = Stopwatch.StartNew(); var t = string.Concat(Enumerable.Repeat("déjà vu l'été dernier, ", 1300)); for (var n = 0; n < 20; n++) Text.Plain(t); Tests.Check(c.ElapsedMilliseconds < 600, $"thirty thousand letters twenty times in {c.ElapsedMilliseconds} ms");
    }

    /// <summary>The second process does not outlive the first, even in the middle of a file.</summary>
    static void TestScribeFollows()
    {
        var me = typeof(WordTests).Assembly.Location; Process Start(string more) => Process.Start(new ProcessStartInfo(me, Scribe.Flag + more) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true });
        using var boss = Start(""); using var helper = Start(" " + boss.Id); Thread.Sleep(700); Tests.Check(!helper.HasExited, "it works for as long as somebody needs it"); boss.Kill(); Tests.Check(helper.WaitForExit(3000), "and ends with the one who started it"); if (!helper.HasExited) helper.Kill();
    }

    static void TestScribeHalfway()
    {
        var pdf = Path.Combine(Tests.Dir("halfway"), "three.pdf"); File.WriteAllBytes(pdf, Pdf("First page", "Second page", "Third page"));
        Tests.Check(Right(Scribe.OnPage(pdf, 0), "First page") >= 0.85, "a page of a PDF"); Tests.Same(Scribe.OnPage(pdf, 3), Scribe.End, "after the last one, it says so"); Tests.Check(Scribe.GoesOn(pdf, 2) && !Scribe.GoesOn(pdf, 3), "and knows whether there is more"); Tests.Check(Scribe.OnPage(pdf + ".gone", 1) == null, "which is not the same as a file that went away");
    }

    /// <summary>The smallest PDF with these lines, one page each.</summary>
    public static byte[] Pdf(params string[] pages)
    {
        var b = new System.Text.StringBuilder("%PDF-1.4\n"); var at = new List<int>(); void Add(string o) { at.Add(b.Length); b.Append(at.Count + " 0 obj\n" + o + "\nendobj\n"); }
        Add("<</Type/Catalog/Pages 2 0 R>>"); Add("<</Type/Pages/Count " + pages.Length + "/Kids[" + string.Join(" ", pages.Select((_, n) => 4 + n * 2 + " 0 R")) + "]>>"); Add("<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>");
        for (var n = 0; n < pages.Length; n++) { Add($"<</Type/Page/Parent 2 0 R/MediaBox[0 0 420 300]/Resources<</Font<</F 3 0 R>>>>/Contents {5 + n * 2} 0 R>>"); var s = "BT /F 28 Tf 40 200 Td (" + pages[n] + ") Tj ET"; Add($"<</Length {s.Length}>>stream\n{s}\nendstream"); }
        var x = b.Length; b.Append("xref\n0 " + (at.Count + 1) + "\n0000000000 65535 f \n" + string.Concat(at.Select(o => o.ToString("0000000000") + " 00000 n \n")) + "trailer<</Size " + (at.Count + 1) + "/Root 1 0 R>>\nstartxref\n" + x + "\n%%EOF"); return System.Text.Encoding.ASCII.GetBytes(b.ToString());
    }

    static void TestScribe()
    {
        var d = Tests.Dir("scribe"); string Save(string n, byte[] b) { var f = Path.Combine(d, n); File.WriteAllBytes(f, b); return f; } var was = Scribe.Rest; Scribe.Rest = 500;
        const string Error = "Error: expected NaN to be 43\n    at total (src/cart.ts:18:26)\n    at main (src/shop.ts:7:3)"; void Near(string got, string wanted, string what) => Tests.Check(Right(got, wanted) >= 0.95, $"{what}: got [{got?.Replace("\n", "⏎")}], wanted [{wanted.Replace("\n", "⏎")}]");
        try
        {
            var c = Stopwatch.StartNew(); var got = Scribe.InPicture(Save("error.png", Picture(Error))); var first = c.ElapsedMilliseconds; Near(got, Error, "a screenshot of an error"); Tests.Same(string.Join(",", (got ?? "").Split('\n').Select(l => l.Length - l.TrimStart().Length)), "0,4,4", "read as it stands"); c.Restart(); got = Scribe.InPicture(Save("été.png", Picture("Amount to pay: 84.20\nbefore the 12th of January", "Segoe UI", 15, dark: false))); var next = c.ElapsedMilliseconds;
            Near(got, "Amount to pay: 84.20\nbefore the 12th of January", "an accent in the file name does no harm"); Console.WriteLine($"  first answer in {first} ms, the next one in {next} ms"); Tests.Check(first < 4000 && next < 1500, "quickly");
            Near(Scribe.InPicture(Save("clear.png", Picture("White on nothing", "Segoe UI", 22, clear: true))), "White on nothing", "white letters on a transparent ground"); Near(Scribe.InPicture(Save("clear dark.png", Picture("Black on nothing", "Segoe UI", 22, dark: false, clear: true))), "Black on nothing", "and black ones");
            Tests.Same(Scribe.InPicture(Save("plain.png", Picture(" "))), "", "a picture without a word"); Tests.Check(Scribe.InPicture(Save("broken.png", new byte[] { 1, 2, 3 })) == null && Scribe.InPicture(Path.Combine(d, "gone.png")) == null, "a damaged picture has no answer, a missing one neither");
            var tall = string.Join("\n", Enumerable.Range(1, 260).Select(n => "line number " + n)); got = Scribe.InPicture(Save("tall.png", Picture(tall))); var lines = got?.Split('\n') ?? new string[0]; var right = lines.Count(l => l.StartsWith("line number ")); Tests.Check(lines.Length == 260 && right > 250, $"a very tall picture is read to its end, no line twice: {lines.Length} lines, {right} right");
            var id = Scribe.Helper; Tests.Check(id != null && id != Process.GetCurrentProcess().Id, "somebody else does the work"); bool There() { try { using var p = Process.GetProcessById(id ?? 0); return !p.HasExited; } catch (ArgumentException) { return false; } } for (var n = 0; n < 40 && There(); n++) Thread.Sleep(100); Tests.Check(!There() && Scribe.Helper == null, "and leaves soon after the last question");
            Near(Scribe.InPicture(Path.Combine(d, "clear.png")), "White on nothing", "the next question brings it back");
        }
        finally { Scribe.Rest = was; }
    }
}

static partial class Hands
{
    static void TestCopyText()
    {
        var c = Make("words"); var inbox = Of(c, "inbox"); File.WriteAllBytes(Path.Combine(inbox, "a cart.png"), WordTests.Picture("Total  $43.00\nCheck out")); File.WriteAllText(Path.Combine(inbox, "b.zip"), "x"); File.WriteAllBytes(Path.Combine(inbox, "c blank.png"), WordTests.Picture(" "));
        Check(Until(() => c.Store.Items.Count == 3, 5000), "three files came"); Pump(400); var p = Open(c); Item At(string n) => p.Wall.Items.First(i => i.FileName.StartsWith(n));
        p.Wall.Point(At("a"), false); Call(p, "CopyText", new List<Item> { At("a") }); Check(Until(() => TextIn(clip) != null, 6000), "the words of a picture reach the clipboard"); Check(TextIn(clip) == "Total  $43.00\r\nCheck out", "as they stand in it: " + TextIn(clip)); Check(Until(() => !p.IsOpen, 2500), "confirmed, and out of the way"); Check(At("a").Used, "it counts as used");
        File.WriteAllText(Path.Combine(inbox, "d list.csv"), "Name;Price\nBread;2,50\n"); Check(Until(() => c.Store.Items.Count == 4, 5000), "a table came"); Pump(200); p = Open(c); clip.Data.Clear(); Call(p, "CopyText", new List<Item> { At("d"), At("a") }); Check(Until(() => TextIn(clip) != null, 6000) && TextIn(clip) == "Name;Price\r\nBread;2,50\r\n\r\nTotal  $43.00\r\nCheck out", "a document and a picture together: " + TextIn(clip)); Until(() => !p.IsOpen, 2500);
        // The user copies something else while a file is being read.
        p = Open(c); foreach (var i in c.Store.Items) i.Unread(); Call(p, "CopyText", new List<Item> { At("a") }); clip.Data.Clear(); clip.With(Formats.Text, System.Text.Encoding.Unicode.GetBytes("newer\0")); clip.Sequence++; Check(Until(() => In<TextBlock>(p, "NoticeText").Text == "Not copied, you copied something else", 6000), "what was copied meanwhile stays: " + In<TextBlock>(p, "NoticeText").Text); Check(TextIn(clip) == "newer", "untouched: " + TextIn(clip)); clip.Data.Clear(); p.Dismiss(); Pump(200);
        p = Open(c); clip.Data.Clear(); Call(p, "CopyText", new List<Item> { At("c") }); Check(Until(() => In<TextBlock>(p, "NoticeText").Text == "No text found", 5000) && p.IsOpen, "nothing written in it: it says so and stays"); Call(p, "CopyText", new List<Item> { At("b") }); Check(In<TextBlock>(p, "NoticeText").Text == "No text in there" && clip.Data.Count == 0, "and an archive is not asked");
        Call(p, "Menu", At("a"), false); Pump(200); var menus = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual?.FindMenu()).Where(x => x != null).ToList(); Check(menus.Count == 1, "one menu"); foreach (var w in menus) { Check(w.Items.OfType<MenuItem>().Any(i => (string)i.Header == "Copy text" && i.InputGestureText == "Ctrl+T"), "the menu offers it"); w.IsOpen = false; } Pump(100);
    }

    static ContextMenu FindMenu(this DependencyObject d) { if (d is ContextMenu m) return m; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) if (FindMenu(VisualTreeHelper.GetChild(d, i)) is { } x) return x; return null; }

    /// <summary>The large preview beside the panel, null while there is none.</summary>
    static LoupeWindow Loupe(PanelWindow p) => (LoupeWindow)typeof(PanelWindow).GetField("loupe", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(p) is { IsVisible: true } l ? l : null;
    static Size Shown(LoupeWindow l) { var s = (FrameworkElement)((FrameworkElement)l.Content).FindName("Shot"); return new Size(Math.Round(s.ActualWidth), Math.Round(s.ActualHeight)); }
    static string Caption(LoupeWindow l) => l == null ? "none" : ((TextBlock)((FrameworkElement)l.Content).FindName("Caption")).Text;

    static void TestPreviewOneCanRead()
    {
        var c = Make("read"); var inbox = Of(c, "inbox"); File.WriteAllBytes(Path.Combine(inbox, "small.png"), Dib.ToPng(Pic(1, 300, 200))); File.WriteAllBytes(Path.Combine(inbox, "broken.png"), new byte[] { 1, 2, 3 }); File.WriteAllBytes(Path.Combine(inbox, "screen.png"), Dib.ToPng(Pic(2, 1920, 1080))); File.WriteAllText(Path.Combine(inbox, "a note.txt"), "Hello");
        Check(Until(() => c.Store.Items.Count == 4, 5000), "four files"); Pump(500); var p = Open(c); Item At(string n) => p.Wall.Items.First(i => i.FileName.StartsWith(n)); var room = Native.MonitorAt(p.Card.Centre).Work; double free = Math.Max(p.Card.Left - room.Left, room.Right - p.Card.Right) / c.Home.Scale;
        p.Wall.Point(At("screen"), true); Key_(p, Key.Space); Check(Until(() => Loupe(p) != null, 3000), "Space opens the preview"); Pump(60); var big = Shown(Loupe(p)); var most = Math.Min(1200, free - 40); Check(Math.Abs(big.Width - Math.Min(most, (Math.Min(900, room.Height / c.Home.Scale - 90)) * 16 / 9)) < 2 && Math.Abs(big.Height - big.Width * 9 / 16) < 2, $"as large as there is room for: {big}, {free:0} free");
        p.Wall.Point(At("small"), true); Call(p, "ShowLoupe", At("small"), true); Check(Until(() => Caption(Loupe(p)) == "small.png", 3000) && Until(() => Shown(Loupe(p)) == new Size(300, 200), 500), "a small picture at its own size: " + Shown(Loupe(p)));
        Call(p, "ShowLoupe", At("broken"), true); Check(Until(() => Caption(Loupe(p)) == "broken.png", 3000), "one that cannot be read shows its icon, never the picture before it: " + Caption(Loupe(p))); Key_(p, Key.Space); Check(Loupe(p) == null, "Space closes it");
        p.Wall.Point(At("screen"), false); Call(p, "ShowLoupe", At("screen"), false); Until(() => Loupe(p) != null, 3000); Pump(60); Check(Shown(Loupe(p)).Width <= Math.Min(820, big.Width) + 1, "resting the pointer takes less room: " + Shown(Loupe(p))); Loupe(p).Hide();
        var query = In<TextBox>(p, "Query"); query.Text = "o"; Pump(100); Key_(p, Key.Space); Pump(150); Check(Loupe(p) == null, "while searching, a space is a letter"); Key_(p, Key.Left); Key_(p, Key.Space); Check(Until(() => Loupe(p) != null, 3000), "until an arrow has moved to a result"); query.Text = ""; p.Dismiss(); Pump(200);
    }

    static void TestPanelBesideNotification()
    {
        var c = Make("toast", files: 3); Check(Until(() => c.Home.HasChip, 4000), "the pocket is in the taskbar"); var was = Native.Toast; var chip = c.Home.Chip;
        try
        {
            Native.Toast = () => new Native.RECT(chip.Centre.X + 30, chip.Top - 220, chip.Centre.X + 426, chip.Top); var p = Open(c); Check(p.Card.Right <= chip.Centre.X + 30 && p.Card.Width > 380, "the newest item is not under the notification of Windows: " + p.Card); p.Dismiss(); Pump(250);
            Native.Toast = () => null; p = Open(c); Check(p.Card.Right > chip.Centre.X + 100, "without one, it stands above the pocket: " + p.Card); p.Dismiss(); Pump(200);
        }
        finally { Native.Toast = was; }
    }

    static void TestSearchIsKind()
    {
        var c = Make("kind", files: 6); var p = Open(c); var query = In<TextBox>(p, "Query"); var shots = In<ToggleButton>(p, "Shots"); var docs = In<ToggleButton>(p, "Docs"); string Found() => In<TextBlock>(p, "Found").Text;
        docs.IsChecked = true; Call(p, "Filtered"); query.Text = "file"; Pump(50); Check(Found() == "4 found in Files", "says where it looks: " + Found()); query.Text = "filez"; Pump(50); Check(docs.IsChecked == false && p.Wall.Items.Count == 0, "nowhere at all"); query.Text = "file"; Pump(50); Check(docs.IsChecked == true && Found() == "4 found in Files", "the filter comes back with what it finds"); query.Text = ""; docs.IsChecked = false; shots.IsChecked = true; Call(p, "Filtered"); Check(p.Wall.Items.Count == 0, "no screenshot here"); query.Text = "file"; Pump(50); Check(p.Wall.Items.Count == 4 && shots.IsChecked == false, "nothing there, so it looks everywhere: " + Found());
        var day = c.Store.Items[0].When.ToLocalTime(); query.Text = day.Day + " " + day.ToString("MMM", CultureInfo.InvariantCulture).ToLowerInvariant(); Pump(50); Check(p.Wall.Items.Count > 0 && p.Wall.Items.All(i => i.When.ToLocalTime().Date == day.Date), "a date as it is written under the pictures"); query.Text = "31 " + (day.Day == 31 ? "xyz" : day.ToString("MMM", CultureInfo.InvariantCulture)); Pump(50); Check(p.Wall.Items.Count == 0, "and not any other");
        // A screenshot of another day of this month, taken at a time that holds the number of today.
        var other = day.Day > 3 ? day.Date.AddDays(-2) : day.Date.AddDays(2); var name = $"shot-{other:yyyyMMdd}-{day.Day:00}{day.Day:00}03.png"; var file = Path.Combine(Of(c, "windows"), name); File.WriteAllBytes(file, Dib.ToPng(Pic(5, 60, 40))); Check(Until(() => c.Store.Items.Count == 7, 5000), "one more"); c.Store.Find(file).When = other.AddHours(12).ToUniversalTime(); Pump(300);
        query.Text = day.Day + " " + day.ToString("MMM", CultureInfo.InvariantCulture); Pump(50); Check(p.Wall.Items.All(i => i.FileName != name), "the time of a screenshot is not a day: " + p.Wall.Items.Count); query.Text = other.Day + " " + other.ToString("MMM yyyy", CultureInfo.InvariantCulture); Pump(50); Check(p.Wall.Items.Count == 1 && p.Wall.Items[0].FileName == name, "with its year too: " + p.Wall.Items.Count);
        query.Text = ""; Pump(50); shots.IsChecked = docs.IsChecked = false; Call(p, "Filtered"); Check(p.Wall.Items.Count == 7, "all back"); p.Dismiss(); Pump(150);
    }

    static void TestSearchInside()
    {
        var c = Make("inside", files: 4); var inbox = Of(c, "inbox"); File.WriteAllBytes(Path.Combine(inbox, "screen one.png"), WordTests.Picture("AssertionError: expected NaN\nto be 43")); File.WriteAllBytes(Path.Combine(inbox, "screen two.png"), WordTests.Picture("Your order is on its way", "Segoe UI", 18, dark: false)); File.WriteAllBytes(Path.Combine(inbox, "nan bread.png"), WordTests.Picture("Nothing here"));
        File.WriteAllText(Path.Combine(inbox, "cart.txt"), "Cart\nSubtotal 38.00\nTotal 43.00\n");
        Check(Until(() => c.Store.Items.Count == 8, 5000), "eight files"); Pump(300); var p = Open(c); var query = In<TextBox>(p, "Query"); Check(c.Store.Items.All(i => i.Inside == null), "nothing is read before it is asked for");
        query.Text = "na"; Pump(300); Check(c.Store.Items.All(i => i.Inside == null), "two letters are not a word yet"); query.Text = "nan"; Pump(20); Check(p.Wall.Items.Count == 1 && p.Wall.Items[0].FileName == "nan bread.png", "names answer at once"); Check(Until(() => p.Wall.Items.Count == 2, 8000), "then what is written in the pictures: " + p.Wall.Items.Count); Check(p.Wall.Items[1].FileName == "screen one.png", "after the names");
        p.Wall.Point(p.Wall.Items[1], false); Pump(60); Check(In<TextBlock>(p, "Found").Text == "“…expected NaN”", "and it shows the line: " + In<TextBlock>(p, "Found").Text); p.Wall.Point(null, false);
        query.Text = "order way"; Check(Until(() => p.Wall.Items.Count == 1, 4000) && p.Wall.Items[0].FileName == "screen two.png", "several words, all of them somewhere"); query.Text = "total"; Check(Until(() => p.Wall.Items.Count == 1, 4000) && In<TextBlock>(p, "Found").Text == "“Total 43.00”", "the word itself rather than a longer one that holds it: " + In<TextBlock>(p, "Found").Text); query.Text = "way o"; Pump(400); Check(p.Wall.Items.Count == 1, "a letter more does not hide what was found: " + p.Wall.Items.Count); query.Text = "order it\u2019s"; Pump(50); Check(p.Wall.Items.Count == 0, "every word counts"); query.Text = "zebra"; Check(Until(() => In<TextBlock>(p, "Found").Text == "Nothing found", 4000), "in the end, nothing is nothing: " + In<TextBlock>(p, "Found").Text);
        query.Text = ""; Pump(50); Check(p.Wall.Items.Count == 8, "everything is back"); p.Dismiss(); Pump(200);
        // A file that Pouch does not watch, written to again since it was read.
        var far = Path.Combine(Directory.CreateDirectory(Of(c, "elsewhere")).FullName, "letter.txt"); File.WriteAllText(far, "about the garden"); c.TakeIn(new[] { far }); p = Open(c); query.Text = "garden"; Check(Until(() => p.Wall.Items.Count == 1, 6000), "found by its words"); Check(p.Wall.Under == p.Wall.Items[0] && p.Wall.ByKeyboard, "what comes in late is chosen, ready for Enter"); p.Dismiss(); Pump(200);
        File.WriteAllText(far, "about the kitchen, with much more to say"); File.SetLastWriteTimeUtc(far, DateTime.UtcNow.AddSeconds(5)); p = Open(c); Pump(400); query.Text = "kitchen"; Check(Until(() => p.Wall.Items.Count == 1, 6000), "and by its new words the next time"); query.Text = "";
        // What is found late waits for the pointer to leave.
        foreach (var i in c.Store.Items) i.Unread(); query.Text = "nan"; p.Wall.Point(p.Wall.Items[0], false); Until(() => !c.Looking, 8000); Pump(500); Check(p.Wall.Items.Count == 1, "nothing moves under the pointer"); p.Wall.Point(null, false); Call(p, "Refresh", true); Check(p.Wall.Items.Count == 2, "and there it is"); query.Text = ""; p.Dismiss(); Pump(200);
    }
}
