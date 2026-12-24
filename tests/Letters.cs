using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>How many letters are read wrong in what people capture every day, for each language this Windows can read in: PouchTests.exe letters [file for the wrong lines]</summary>
static class Letters
{
    /// <summary>Several pictures of each kind. The last one holds words that no rule for code may touch.</summary>
    public static readonly (string Kind, string Text)[] Sample =
    {
        ("terminal", "PS C:\\Users\\sam> git log --oneline -5\ncommit 9f3ac1b07de4 (HEAD -> main)\nDate:   2026-10-04 08:50:16 +0200\ne07fa10 Fix the 500 on /login\n3 files changed, 120 insertions(+), 40 deletions(-)\nnode v20.11.1, npm 10.2.4, python 3.12.0"),
        ("terminal", "$ curl -I https://api.example.com/v2/orders/10050?page=3\nHTTP/2 404\ncontent-length: 1080\nPING 192.168.0.10: 64 bytes, time=0.50 ms\nssh root@10.0.0.105 -p 2200\nListening on http://localhost:3000"),
        ("terminal", "sha256:4f0c9e0b7a20d5080bb1e6a0c30f\nid 550e8400-e29b-41d4-a716-446655440000\nPID 10804  CPU 0.7%  MEM 1500 MB\nubuntu 24.04 LTS, kernel 6.8.0-50-generic\nBuild 26100.3037 on x64"),
        ("error", "HRESULT 0x80070005 (E_ACCESSDENIED)\nerror TS2345 at 127.0.0.1:5432\nCVE-2026-10483, exit 500\nif (null || hello.wellKnown) OpenPanel(1, 11);\nerror CS0103: The name 'total' does not exist"),
        ("error", "Something went wrong. Error code: 0x80004005\nStop code 0xC000021A after 30 seconds\nUpdate KB5034441 failed with 0x80070643\nERR_CONNECTION_REFUSED (-102)\nat total (src/cart.ts:108:20)"),
        ("files", "invoice-2026-0042.pdf   108 KB\nIMG_20261004_185020.jpg   4.05 MB\nPouch-1.0.0-setup.exe   960 KB\nbackup_2025-12-30.zip   10.8 GB\nC:\\Program Files\\Node\\node.exe"),
        ("page", "Order #100482 confirmed\nTotal: $1,250.00 (VAT 20% included)\nArrives Monday 5 October, 08:00 to 10:30\nCall +1 (202) 555-0180 or write to help@example.com\nRead more on https://www.example.com/help/orders"),
        ("page", "Your code is 408 210. It expires in 10 minutes.\nVersion 12.0.8 is ready. Restart to update.\nSold out in S, M and XL. Size 40 is left.\nBoeing 737-800, seat 10B, gate A20\nOnly 3 items left at $49.90, was $80.00"),
        ("page", "See https://example.com/reset/access before Friday\nhttps://github.com/pouch-app/pouch/releases/tag/v1.0.2\nhttp://10.0.0.8:8080/status and ftp://files.example.org\nIPv6 fe80::1ff:fe23:4567:890a, port 8443\nTicket OPS-2050, build 1.20.300, B2B, H2O, CO2"),
        ("words", "Où est le café ? À côté de l'hôtel, près du marché.\nL'été a été très doux, 20 élèves ont réussi.\nKøbenhavn, Tromsø, Ærø og Ørsted: smørrebrød med rødgrød\nSÆLGER SØGES I SØBORG, 2 ØRE\nDie Größe über München, schön für 30 Gäste"),
        ("words", "Hello there, only a few cool books to look at.\nEl niño comió 3 piñas, ¿dónde está mañana?\nØystein bor på Øya 10, ikke langt fra Bodø\nSOS: OSLO, SOLO, IO and ILLINOIS in capitals\nOliver, Isla and Zoe sold 10 old violins"),
    };
    static readonly string[] Faces = { "Consolas", "Cascadia Mono", "Segoe UI" }; static readonly int[] Sizes = { 12, 13, 14, 16 };

    /// <summary>The way older programs and web pages draw text: on the grid of the screen, with coloured edges.</summary>
    static byte[] Sharp(string text, string font, int size)
    {
        using var probe = new System.Drawing.Bitmap(1, 1); using var f = new System.Drawing.Font(font, size, System.Drawing.GraphicsUnit.Pixel); using var how = new System.Drawing.StringFormat(System.Drawing.StringFormat.GenericTypographic); how.FormatFlags |= System.Drawing.StringFormatFlags.MeasureTrailingSpaces;
        System.Drawing.SizeF s; using (var g = System.Drawing.Graphics.FromImage(probe)) s = g.MeasureString(text, f, 4000, how); using var b = new System.Drawing.Bitmap((int)s.Width + 60, (int)s.Height + 60);
        using (var g = System.Drawing.Graphics.FromImage(b)) { g.Clear(System.Drawing.Color.White); g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; g.DrawString(text, f, System.Drawing.Brushes.Black, 30, 30, how); } using var to = new MemoryStream(); b.Save(to, System.Drawing.Imaging.ImageFormat.Png); return to.ToArray();
    }

    /// <summary>How many letters must be changed, added or taken away to go from one to the other. Spaces do not count.</summary>
    public static int Wrong(string got, string wanted)
    {
        string a = Regex.Replace(got ?? "", @"\s+", ""), c = Regex.Replace(wanted, @"\s+", ""); var row = Enumerable.Range(0, c.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++) { var slant = row[0]; row[0] = i; for (var k = 1; k <= c.Length; k++) { var up = row[k]; row[k] = Math.Min(Math.Min(up, row[k - 1]) + 1, slant + (a[i - 1] == c[k - 1] ? 0 : 1)); slant = up; } } return row[c.Length];
    }

    public static int Run(string log, string texts = null)
    {
        var sample = texts == null ? Sample : Regex.Split(File.ReadAllText(texts).Replace("\r", "").Trim(), @"\n\n+").Select(t => (Kind: "text", Text: t)).ToArray();
        var d = Path.Combine(Path.GetTempPath(), "pouch-tests", "letters" + (texts == null ? "" : " of " + Path.GetFileNameWithoutExtension(texts))); Directory.CreateDirectory(d); var said = new List<string>(); var clock = Stopwatch.StartNew();
        var all = (from s in sample.Select((x, n) => (x.Kind, x.Text, N: n)) from face in Faces from size in Sizes from dark in new[] { true, false } select (s.Kind, s.Text, Name: $"{s.N} {s.Kind} {face} {size} {(dark ? "dark" : "light")}", face, size, dark)).ToList();
        foreach (var x in all) { var f = Path.Combine(d, x.Name + ".png"); if (!File.Exists(f)) File.WriteAllBytes(f, x.dark ? WordTests.Picture(x.Text, x.face, x.size) : Sharp(x.Text, x.face, x.size)); }
        foreach (var tongue in Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).Append(null))
        {
            Scribe.ReadIn(tongue); clock.Restart(); var sums = new Dictionary<string, (int Wrong, int Of, int Lost, int Words)>();
            foreach (var x in all)
            {
                var got = Scribe.InPicture(Path.Combine(d, x.Name + ".png")) ?? ""; var wrong = Wrong(got, x.Text); var words = Regex.Split(x.Text, @"\s+"); var there = new HashSet<string>(Regex.Split(got, @"\s+")); var lost = words.Count(w => !there.Contains(w));
                foreach (var k in new[] { x.Kind, x.face, x.size + " px", x.Kind == "words" ? "all words" : "ALL BUT WORDS" }) { sums.TryGetValue(k, out var o); sums[k] = (o.Wrong + wrong, o.Of + x.Text.Count(c => !char.IsWhiteSpace(c)), o.Lost + lost, o.Words + words.Length); }
                if (wrong + lost > 0) { said.Add($"== {tongue ?? "as set"} {x.Name}: {wrong} letters, {lost} words"); var lines = got.Split('\n').Where(l => l != "").ToArray(); var want = x.Text.Split('\n'); for (var n = 0; n < Math.Max(lines.Length, want.Length); n++) if (lines.ElementAtOrDefault(n) != want.ElementAtOrDefault(n)) said.Add($"  - {want.ElementAtOrDefault(n)}\n  + {lines.ElementAtOrDefault(n)}"); }
            }
            Console.WriteLine($"{tongue ?? "as set"}, {all.Count} pictures, {clock.ElapsedMilliseconds / all.Count} ms each"); foreach (var o in sums.OrderBy(o => o.Key)) Console.WriteLine($"  {o.Key,-14} {o.Value.Wrong,5} wrong letters of {o.Value.Of,6} {100.0 * o.Value.Wrong / o.Value.Of,6:0.00} %   {o.Value.Lost,5} wrong words of {o.Value.Words,5}");
        }
        Scribe.ReadIn(null); if (log != null) File.WriteAllLines(log, said); return 0;
    }
}
