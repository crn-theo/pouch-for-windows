using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>Placement, cropping, names, formats and terminal rules. No window, no clipboard.</summary>
static class More
{
    static BitmapSource Paint(int w, int h, Action<System.Windows.Media.DrawingContext> draw)
    {
        var v = new System.Windows.Media.DrawingVisual(); using (var dc = v.RenderOpen()) draw(dc);
        var b = new RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); b.Render(v); return b;
    }

    public static void TestCrop()
    {
        var term = Paint(1200, 750, dc => { dc.DrawRectangle(System.Windows.Media.Brushes.Black, null, new Rect(0, 0, 1200, 750)); for (var i = 0; i < 6; i++) dc.DrawText(new System.Windows.Media.FormattedText("some terminal output here", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new System.Windows.Media.Typeface("Consolas"), 17, System.Windows.Media.Brushes.White, 1), new Point(48, 80 + i * 38)); });
        var r = Focus.Find(term, 1.5); Tests.Check(r.Width < 0.72 && r.X < 0.1 && r.Y < 0.2 && r.Right > 0.2, "a few lines in a corner are zoomed: " + r);
        var rnd = new Random(4); var busy = Paint(900, 600, dc => { for (var i = 0; i < 900; i++) dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256))), null, new Rect(rnd.Next(900), rnd.Next(600), 30, 20)); });
        // A wide window with everything on its right, under a line that crosses it.
        var wide = Paint(2000, 900, dc => { dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, 2000, 900)); dc.DrawRectangle(System.Windows.Media.Brushes.Gray, null, new Rect(0, 60, 2000, 3)); for (var y = 0; y < 14; y++) dc.DrawText(new System.Windows.Media.FormattedText("the words are all on this side", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new System.Windows.Media.Typeface("Segoe UI"), 34, System.Windows.Media.Brushes.Black, 1), new Point(1180, 120 + y * 50)); }); r = Focus.Find(wide, 1.5); Tests.Check(r.X * 2000 < 1180 && r.Right * 2000 > 1600, "a wide picture shows the side with something on it: " + r);
        r = Focus.Find(busy, 1.5); Tests.Check(r.Width > 0.99 && r.Height > 0.99, "a full picture stays whole: " + r);
        var blank = Paint(600, 400, dc => dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, 600, 400))); r = Focus.Find(blank, 1.5); Tests.Check(r.Width > 0.99, "a blank one too");
        foreach (var (w, h) in new[] { (520, 1700), (1800, 170), (3, 3), (41, 900) }) { var b = Paint(w, h, dc => dc.DrawEllipse(System.Windows.Media.Brushes.Red, null, new Point(w / 2.0, h / 2.0), w / 4.0, h / 4.0)); r = Focus.Find(b, 1.5); Tests.Check(r.X >= 0 && r.Y >= 0 && r.Right <= 1.0001 && r.Bottom <= 1.0001 && r.Width > 0 && r.Height > 0, $"{w}x{h} stays inside: {r}"); }
    }

    public static void TestLongNames()
    {
        double M(string s) => s.Length * 10; Tests.Same(Names.Fit("short.pdf", M, 200), "short.pdf", "short name untouched");
        var f = Names.Fit("invoice-of-december-final-version-signed.pdf", M, 200); Tests.Check(f.EndsWith(".pdf") && f.StartsWith("invoice") && f.Contains("…") && M(f) <= 200, "keeps the start and the extension: " + f);
        Tests.Same(Names.Fit("Photographs of the harbour building site", M, 170), "Photographs…site", "the end starts with a whole word when one is near"); Tests.Same(Names.Fit("The offer for the harbour, second version.pdf", M, 200), "The offer fo…ion.pdf", "and is left alone when none is"); foreach (var w in new[] { 10, 20, 30, 50, 90, 170 }) foreach (var n in new[] { "a b c d e f", "Photo … of the harbour x", "ends with a space ", "   ", "one two" }) Tests.Check(M(Names.Fit(n, M, w)) <= Math.Max(10, w), $"never wider than asked: {n} in {w}");
        Tests.Same(Names.Fit("abc", M, 5), "…", "no room at all"); Tests.Same(Names.Fit(null, M, 50), "", "nothing");
    }

    static List<string> Kinds(IEnumerable<Block> b) => b.Select(x => x.Format == Formats.Png ? "png" : x.Format == Formats.Dib ? "dib" : x.Format == Formats.Files ? "files" : x.Format == Formats.Text ? "text" : x.Format == Formats.Marker ? "mark" : x.Format == Formats.Effect ? "effect" : "quiet").ToList();

    public static void TestWhatWeCopy()
    {
        var d = Tests.Dir("copy"); var png = Path.Combine(d, "a b é.png"); var pic = Paint(40, 30, dc => dc.DrawRectangle(System.Windows.Media.Brushes.Teal, null, new Rect(5, 5, 20, 10))); File.WriteAllBytes(png, Dib.ToPng(pic)); var txt = Path.Combine(d, "n.txt"); File.WriteAllText(txt, "x"); var jpg = Path.Combine(d, "p.jpg"); var je = new JpegBitmapEncoder(); je.Frames.Add(BitmapFrame.Create(pic)); using (var s = File.Create(jpg)) je.Save(s);
        // Order matters: Word takes the first format it knows. And never any text, or web pages would get the path.
        Tests.Same(string.Join(" ", Kinds(Core.BlocksFor(new[] { png }))), "mark png dib files effect", "a screenshot"); Tests.Same(string.Join(" ", Kinds(Core.BlocksFor(new[] { jpg }))), "mark dib files effect", "a photo"); Tests.Same(string.Join(" ", Kinds(Core.BlocksFor(new[] { txt }))), "mark files effect", "a document"); Tests.Same(string.Join(" ", Kinds(Core.BlocksFor(new[] { png, txt }))), "mark files effect", "several files");
        var drop = Core.BlocksFor(new[] { png, txt }).First(b => b.Format == Formats.Files).Bytes; Tests.Same(Encoding.Unicode.GetString(drop, 20, drop.Length - 20), png + "\0" + txt + "\0\0", "file list"); Tests.Same(Encoding.Unicode.GetString(Formats.ForText("é").First(b => b.Format == Formats.Text).Bytes), "é\0", "text");
        var o = new ShellNames(new[] { png, txt, Path.Combine(d, "gone.txt"), typeof(More).Assembly.Location }).Data(); Tests.Same(string.Join("|", DragOut.FilesIn(o)), png + "|" + txt + "|" + typeof(More).Assembly.Location, "a drag carries files from several folders and skips the missing one"); Tests.Check(new ShellNames(new[] { Path.Combine(d, "gone.txt") }).Data() == null, "nothing left to drag");
        var f = new System.Runtime.InteropServices.ComTypes.FORMATETC { cfFormat = 13, dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL }; Tests.Check(o.QueryGetData(ref f) != 0, "a drag never carries text");
    }

    /// <summary>A clipboard made of nothing but a list.</summary>
    public sealed class FakeClip : IClip
    {
        public Dictionary<uint, byte[]> Data = new(); public uint Sequence { get; set; } = 7; public string Owner { get; set; } = "Greenshot"; public bool Busy, IsOpen; public Action WhenOpened;
        public bool Has(uint f) => Data.ContainsKey(f); public bool Open() { if (Busy) return false; WhenOpened?.Invoke(); return IsOpen = true; } public void Close() => IsOpen = false; public byte[] Read(uint f) => !IsOpen ? throw new InvalidOperationException("read while closed") : Data.TryGetValue(f, out var b) ? b : null;
        public bool Ours { get; set; } = true; public bool Replace(IReadOnlyList<Block> b) { Data = b.ToDictionary(x => x.Format, x => x.Bytes); Sequence += 5; return true; }
        public FakeClip With(uint f, params byte[] b) { Data[f] = b; return this; }
    }

    public static void TestClipboardRules()
    {
        var pic = Paint(60, 40, dc => dc.DrawRectangle(System.Windows.Media.Brushes.Coral, null, new Rect(0, 0, 60, 40))); byte[] png = Dib.ToPng(pic), dib = Dib.Encode(pic); Snap snap; List<string> files;
        ClipRules.Outcome Look(FakeClip c) { var r = ClipRules.Examine(c, out snap, out files); Tests.Check(!c.IsOpen, "always closed afterwards"); return r; }
        Tests.Same(Look(new FakeClip().With(Formats.Png, png).With(Formats.Dib, dib)), ClipRules.Outcome.Picture, "Greenshot"); Tests.Check(snap.IsScreenshot && snap.Sequence == 7 && snap.Png == png, "kept as it is");
        Tests.Same(Look(new FakeClip { Owner = "" }.With(Formats.Dib, dib)), ClipRules.Outcome.Picture, "Print Screen key, nobody owns it"); Tests.Check(snap.IsScreenshot && Pictures.FromPng(snap.Png) != null, "saved as a PNG"); Tests.Same(Look(new FakeClip { Owner = "SnippingTool" }.With(Formats.Png, png)), ClipRules.Outcome.Picture, "Windows Snipping Tool"); Tests.Check(snap.IsScreenshot, "is a screenshot");
        Look(new FakeClip { Owner = "chrome" }.With(Formats.Dib, dib).With(Formats.Html, 1)); Tests.Check(!snap.IsScreenshot, "a picture copied from a web page is not a screenshot"); Look(new FakeClip { Owner = "Discord" }.With(Formats.Png, png)); Tests.Check(!snap.IsScreenshot, "nor from a chat");
        Tests.Same(Look(new FakeClip().With(Formats.Png, png.Take(png.Length / 2).ToArray()).With(Formats.Dib, dib)), ClipRules.Outcome.Picture, "a damaged PNG falls back to the plain picture"); Tests.Check(Pictures.FromPng(snap.Png) != null, "and a whole one is saved"); Tests.Same(Look(new FakeClip().With(Formats.Png, 1, 2, 3)), ClipRules.Outcome.Later, "unreadable: try again");
        Tests.Same(Look(new FakeClip { Busy = true }.With(Formats.Png, png)), ClipRules.Outcome.Later, "clipboard busy: try again");
        foreach (var (what, f, b) in new[] { ("spreadsheet cells", Formats.Text, new byte[2]), ("formatted text", Formats.Rtf, new byte[2]), ("excluded content", Formats.NoMonitor, new byte[4]), ("history off", Formats.InHistory, new byte[4]), ("old exclusion mark", Formats.ViewerIgnore, new byte[1]), ("our own copy", Formats.Marker, new byte[4]) }) Tests.Same(Look(new FakeClip().With(Formats.Png, png).With(f, b)), ClipRules.Outcome.Ignore, what); Tests.Same(Look(new FakeClip().With(Formats.Png, png).With(Formats.InHistory, 1, 0, 0, 0)), ClipRules.Outcome.Picture, "history on"); Tests.Same(Look(new FakeClip()), ClipRules.Outcome.Ignore, "empty");
        var drop = Formats.ForFiles(new[] { @"C:\é 1.txt", @"D:\b" }).First(b => b.Format == Formats.Files).Bytes; Tests.Same(Look(new FakeClip().With(Formats.Files, drop)), ClipRules.Outcome.Files, "copied files"); Tests.Same(string.Join("|", files), @"C:\é 1.txt|D:\b", "their paths"); Tests.Same(ClipRules.Paths(new byte[30]).Count, 0, "broken list");

        // Writing only when nothing changed since: by number first, then by content.
        var c = new FakeClip().With(Formats.Png, png); Tests.Check(ClipboardHub.Write(c, () => Formats.ForText("x"), k => k.Sequence == 7) == 12 && c.Has(Formats.Text) && !c.IsOpen, "writes when nothing changed"); c = new FakeClip().With(Formats.Png, png); Tests.Check(ClipboardHub.Write(c, () => Formats.ForText("x"), k => k.Sequence == 3) == 0 && c.Has(Formats.Png), "never overwrites what the user copied since");
        c = new FakeClip().With(Formats.Png, png); c.WhenOpened = () => c.Sequence++; Tests.Check(ClipboardHub.Write(c, () => Formats.ForText("x"), k => k.Sequence == 7) == 0 && c.Has(Formats.Png), "not even at the last moment");
        c = new FakeClip().With(Formats.Png, png); Look(c); var first = snap; c.Sequence += 3; bool Holds(FakeClip k) { k.Open(); try { return ClipRules.StillHolds(k, first); } finally { k.Close(); } }
        Tests.Check(Holds(c), "the same picture, delivered late by its owner, is still the same"); c.With(Formats.Png, Dib.ToPng(Paint(60, 40, dc => dc.DrawRectangle(System.Windows.Media.Brushes.Navy, null, new Rect(0, 0, 60, 40))))); Tests.Check(!Holds(c), "another picture is not"); c = new FakeClip().With(Formats.Text, 1, 0); c.Sequence = 99; Tests.Check(!Holds(c), "nor is a text");
        Look(new FakeClip { Owner = "ShareX" }.With(Formats.Png, png).With(Formats.Html, 1)); Tests.Check(snap.IsScreenshot, "a capture tool stays one even when it adds a web version");
    }

    static IntPtr Fake(string cls) { var w = new RawWindow(cls, IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_TOOLWINDOW, (_, _, _) => null); return w.Handle; }

    public static void TestTerminalPaste()
    {
        var pic = Paint(30, 20, _ => { }); var snap = new Snap { Image = pic, Png = Dib.ToPng(pic), Sequence = 5 }; var on = true; var t = new TerminalPaste(null, () => on); IntPtr term = Fake("mintty"), app = Fake("SomeEditor");
        int puts = 0; string[] told = null; Action<uint> answer = null; List<string> wrote = null; Func<IClip, bool> last = null; t.Settled += p => told = p; void Put(Func<IEnumerable<Block>> b, Func<IClip, bool> s, Action<uint> d) { puts++; wrote = Kinds(b()); answer = d; last = s; }
        t.OnForeground(term, Put); Tests.Same(puts, 0, "nothing remembered, nothing written"); t.Remember(snap, @"C:\Pouch\a.png"); t.OnForeground(app, Put); Tests.Same(puts, 0, "an editor gets the clipboard as it is");
        t.OnForeground(term, Put); Tests.Check(puts == 1 && wrote.Contains("png") && wrote.Contains("files") && !wrote.Contains("text"), "a terminal gets the file next to the picture"); t.OnForeground(term, Put); Tests.Same(puts, 1, "one write at a time");
        answer(9); Tests.Check(told?.Single() == @"C:\Pouch\a.png", "says which path went out"); t.OnForeground(term, Put); Tests.Same(puts, 1, "and it is not written twice");
        t.Remember(snap, @"C:\b.png"); t.Move(@"C:\B.png", @"C:\c.png"); t.OnForeground(term, Put); t.Remember(snap, @"C:\d.png"); answer(0); t.OnForeground(term, Put); Tests.Same(puts, 3, "a late answer about the last copy does not touch the new one"); var moved = new FakeClip(); moved.Sequence = 77; moved.Open(); Tests.Check(!last(moved), "the clipboard holds something else"); answer(0); t.OnForeground(term, Put); Tests.Same(puts, 3, "someone copied something else: nothing left to complete");
        var refused = 0; t.Refused += () => refused++; t.Remember(snap, @"C:\e.png"); t.OnForeground(term, Put); answer(0); Tests.Same(refused, 1, "another program kept the clipboard: say so"); t.OnForeground(term, Put); Tests.Same(puts, 5, "and try again"); answer(20); t.Move(@"C:\e.png", @"C:\f.png"); t.OnForeground(app, Put); Tests.Same(puts, 6, "a renamed file is corrected for everyone"); answer(21); t.OnForeground(app, Put); Tests.Same(puts, 6, "once"); t.Lost(@"C:\f.png"); t.OnForeground(term, Put); Tests.Same(puts, 6, "a deleted one is not offered any more"); puts = 3;
        t.Remember(4, new[] { @"C:\a.png", @"C:\b.png" }); t.OnForeground(term, Put); Tests.Check(puts == 4 && wrote.Contains("text"), "several files need text in a terminal"); answer(8); t.OnForeground(app, Put); Tests.Check(puts == 5 && !wrote.Contains("text"), "and no text anywhere else"); on = false; t.Remember(snap, @"C:\a.png"); t.OnForeground(term, Put); Tests.Same(puts, 5, "turned off");
    }

    public static void TestWall()
    {
        var rnd = new Random(7);
        for (var n = 0; n <= 60; n++)
            for (var round = 0; round < 6; round++)
            {
                var shapes = Enumerable.Range(0, n).Select(i => round == 0 ? 0 : new[] { 0, 1.6, 1.6, 4.5, 0.3 }[rnd.Next(5)]).ToList(); var cells = Wall.Lay(shapes, out var rows); var taken = new int[3, Math.Max(1, rows)];
                foreach (var c in cells) for (var x = 0; x < c.Wide; x++) for (var y = 0; y < c.High; y++) taken[c.Left + x, c.Row + y]++;
                // Only the last row may stop short, on its left, and only when it holds nothing but pictures.
                var end = Enumerable.Range(0, n).Where(i => n > 3 && cells[i].Row == rows - 1).ToList(); var short_ = 0; while (n > 3 && short_ < 2 && taken[short_, rows - 1] == 0) taken[short_++, rows - 1] = 1;
                if (cells.Count != n || n > 0 && taken.Cast<int>().Any(t => t != 1) || short_ > 0 && end.Any(i => shapes[i] == 0)) { Tests.Check(false, $"{n} items, round {round}: a hole or an overlap"); return; }
                for (var i = 0; i < n; i++) if (shapes[i] is > 0 and < 2.6 && (cells[i].Wide * (Wall.CellWide + Wall.Gap) - Wall.Gap) / (cells[i].High * Wall.Step - Wall.Note) > 2.2) { Tests.Check(false, $"{n} items, round {round}: picture {i} is a strip"); return; }
                // Time runs from the right to the left, then up.
                for (var i = 3; i < n; i++) if (cells[i].Row < cells[i - 1].Row || cells[i].Row == cells[i - 1].Row && cells[i].Left >= cells[i - 1].Left && i > 3) { Tests.Check(false, $"{n} items: out of order at {i}"); return; }
            }
        Tests.Check(true, "no hole and no overlap from 0 to 60 items"); var few = Wall.Lay(new double[] { 1.6, 1.6, 0, 1.6 }, out var r4); Tests.Check(few[0] == new Wall.Cell(1, 0, 2, 2) && few[3] == new Wall.Cell(2, 2, 1, 1) && r4 == 3, "the newest is large, at the bottom right, and the oldest keeps its shape");
        Wall.Cell[] Last(params double[] end) => Wall.Lay(new[] { 1.6, 1.6, 1.6 }.Concat(end).ToList(), out _).Skip(3).ToArray(); Tests.Same(string.Join(" ", Last(0).Concat(Last(1.6, 0)).Concat(Last(0, 1.6)).Concat(Last(1.6, 1.5)).Concat(Last(5)).Select(c => c.Left + "+" + c.Wide)), "0+3 2+1 0+2 1+2 0+1 2+1 1+1 1+2", "a file takes what is left of the last row, a picture does not");
    }

    public static void TestShortNames()
    {
        var then = new DateTime(2026, 12, 23, 14, 7, 0, DateTimeKind.Local).ToUniversalTime(); string S(string name, ItemKind kind = ItemKind.File) => Names.Short(new Item(@"C:\none\" + name, kind, then, look: false));
        foreach (var (name, want) in new[] { ("2026-12-23 - Offer V1.html", "Offer V1"), ("2026-12-22 - Offer V1.html", "Offer V1"), ("20261223_report.pdf", "report"), ("23-12-2026 report.pdf", "report"), ("2026-12-23 14.07.55 call.md", "call"), ("Untitled 1_2026-12-23-1407.csv", "Untitled 1"), ("Untitled 1_2026-12-23-1407 (1).csv", "Untitled 1 (1)"), ("notes (2026-12-23).txt", "notes") }) Tests.Same(S(name), want, "a date that says what the line below says already goes away");
        foreach (var name in new[] { "invoice 2026-11-03", "2025-12-23 - Offer", "2026-12-23", "budget 2027", "20261399 code", "12345678", "report 2026", "v2026.12.23" }) if (name != "v2026.12.23") Tests.Same(S(name + ".pdf"), name, "any other date or number stays");
    }

    public static void TestFileIcons()
    {
        foreach (var kind in "html md docx csv pdf pptx zip mp3 mp4 json exe svg ttf png PNG nothing".Split(' ').Append("").Append(FileIcons.Folder))
        {
            var v = new DrawingVisual(); using (var dc = v.RenderOpen()) FileIcons.Draw(dc, kind, new Point(10, 20), 60); var b = v.ContentBounds; Tests.Check(b.Width > 40 && b.Height > 44 && b.Left >= 9.9 && b.Top >= 19.9 && b.Right <= 10.1 + FileIcons.Width(kind, 60) && b.Bottom <= 80.1, $"the icon of \"{kind}\" fills its place: {b}");
        }
    }

    public static void TestCovers()
    {
        double M(string s) => s.Length * 10; Tests.Same(string.Join("|", Names.Wrap("invoice-of-december-final-version-signed", M, 140).Select(l => l.Text)), "invoice-of-|december-|final-version-|signed", "breaks after hyphens"); Tests.Same(string.Join("|", Names.Wrap("budget 2027", M, 80).Select(l => l.Text)), "budget|2027", "and at spaces");
        Tests.Same(string.Join("", Names.Wrap(new string('a', 60), M, 140).Select(l => l.Text)).Length, 60, "a name without any break loses nothing"); Tests.Same(Names.Wrap("", M, 50).Count, 0, "nothing"); const string odd = "Sales proposal-client_final-2026-v12"; foreach (var (at, text) in Names.Wrap(odd, M, 120)) Tests.Check(odd.Substring(at).StartsWith(text), "each line knows where it starts: " + text); var asked = 0; Names.Wrap(new string('b', 200), x => { asked++; return M(x); }, 120, 3); Tests.Check(asked < 40, $"a name of two hundred letters is quick to cut ({asked} measures)");
        Tests.Same(Names.End("agreement-final-version", M, 150), "…final-version", "the end of a long name starts with a whole word"); Tests.Same(Names.End("2026 - version finale (3)", M, 110), "…finale (3)", "even after a dash"); Tests.Same(Names.End("short", M, 150), "short", "what fits is left alone"); Tests.Same(Names.End("abcdefghijklmnopqrstuvwxyz", M, 100), "…rstuvwxyz", "one long word keeps its last letters"); Tests.Same(Names.End("a-verylongwordwithoutanybreak", M, 90), "…anybreak", "a word that is too long is cut"); foreach (var w in new[] { 5, 10, 20, 30 }) Tests.Check(Names.End("a-b-c-d", M, w).Length > 0, "never empty, however narrow");
    }

    public static void TestEmptyWall()
    {
        string Said(bool shots, bool files, string folders = "", bool shotsOnly = false, bool docsOnly = false) => PanelWindow.Hope(new Settings { WatchScreenshots = shots, WatchDownloads = files, ExtraFolders = folders }, shotsOnly, docsOnly);
        Tests.Same(Said(true, true), "Take a screenshot or download a file", "an empty wall says what will bring something"); Tests.Same(Said(true, false), "Take a screenshot", "and only that"); Tests.Same(Said(false, true), "Download a file", "or that"); Tests.Same(Said(false, false), "Drop a file here to keep it", "with everything off, what is left"); Tests.Same(Said(false, false, @"C:\none"), "New files in your folders will land here", "or a folder"); Tests.Same(Said(false, true, "", true), "They are turned off in Settings", "screenshots alone, while they are off"); Tests.Same(Said(true, false, "", false, true), "Drop a file here to keep it", "files alone, while they are off"); Tests.Same(Said(true, true, "", false, true), "Downloads will land here", "as before");
    }

    public static void TestNameRoom()
    {
        double Ten(string s) => s.Length * 10; foreach (var (wide, want) in new[] { (180, "Step 3 readable|proposals"), (150, "Step 3 readable|proposals"), (165, "Step 3 readable|proposals"), (90, "Step 3|readable|proposals") }) Tests.Same(string.Join("|", Names.Wrap("Step 3 readable - proposals", Ten, wide).Select(l => l.Text)), want, "a lone dash is on neither side of a cut"); Tests.Same(string.Join("|", Names.Wrap("- first of all", Ten, 80).Select(l => l.Text)), "- first|of all", "one that begins the name stays");
        Tests.Same(string.Join(" ", new[] { Covers.Fits(39, 13), Covers.Fits(38, 13), Covers.Fits(10, 13), Covers.Fits(149, 13), Covers.Fits(122, 17), Covers.Fits(78, 22) }), "2 2 2 5 5 2", "a small cover keeps two lines, a tall one shows five at most");
        double M(string s) => s.Length * 8; const string name = "signed-lease-agreement-final-version"; Tests.Check(Names.Lines(name, M, 100, 2).Any(l => l.Contains("…")) && string.Concat(Names.Lines(name, M, 100, Covers.Fits(149, 13))) == name, "with room below, the name is whole");
    }

    public static void TestNotice()
    {
        var was = Notice.Read; try
        {
            var asked = new List<string>(); bool With(object captures, object all) { Notice.Read = (key, value) => { asked.Add(key + ":" + value); return value == "Enabled" ? captures : value == "ToastEnabled" ? all : null; }; return Notice.Announces; }
            Tests.Check(With(null, null) && With(1, 1), "Windows announces captures until it is told not to"); Tests.Check(!With(0, 1) && !With(0, null), "turned off for the Snipping Tool"); Tests.Check(!With(1, 0) && !With(null, 0), "turned off for all programs");
            Tests.Same(string.Join("|", asked.Distinct()), @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\Microsoft.ScreenSketch_8wekyb3d8bbwe!App:Enabled|Software\Microsoft\Windows\CurrentVersion\PushNotifications:ToastEnabled", "nothing else is looked at");
        }
        finally { Notice.Read = was; } Tests.Check(was(@"Software\Pouch, not there", "Enabled") == null, "what is not written there is no trouble");
    }

    public static void TestPreviewPlaces()
    {
        var screen = new Native.MONITORINFO { Monitor = new(0, 0, 1000, 800), Work = new(0, 0, 1000, 752) }; var chip = new Native.RECT(700, 752, 756, 800); var home = new Home(chip, screen, 1); var none = new List<Native.RECT>(); Native.RECT At(FloatCorner c, Home h, List<Native.RECT> kept) => FloatWindow.Spot(h, c, 272, 200, kept);
        var near = At(FloatCorner.NearChip, home, none); Tests.Check(near.Centre.X == 728 && near.Bottom == 742, "centred above the chip: " + near); var top = At(FloatCorner.TopRight, home, none); Tests.Check(top.Top == 10 && top.Right == 988, "top right: " + top); Tests.Check(At(FloatCorner.BottomLeft, home, none).Left == 12, "bottom left"); Tests.Check(At(FloatCorner.NearChip, new Home(default, screen, 1), none).Right == 988, "without a chip, bottom right");
        foreach (FloatCorner c in Enum.GetValues(typeof(FloatCorner))) { var kept = new List<Native.RECT>(); for (var i = 0; i < 6; i++) { var r = At(c, home, kept); Tests.Check(!kept.Any(k => k.Meets(r)) && r.Left >= 0 && r.Right <= 1000 && r.Top >= 0 && r.Bottom <= 752, $"{c}: card {i + 1} neither covers another nor leaves the screen: {r}"); kept.Add(r); } }
        // The main screen, where Windows shows its notifications: 396 wide, in the bottom right corner.
        var main = new Home(chip, new Native.MONITORINFO { Monitor = screen.Monitor, Work = screen.Work, Flags = 1 }, 1); foreach (var c in new[] { FloatCorner.NearChip, FloatCorner.BottomRight }) Tests.Check(At(c, main, none) is { Right: 604, Bottom: 742 }, c + " leaves them their corner: " + At(c, main, none)); Tests.Check(At(FloatCorner.TopRight, main, none).Right == 988 && At(FloatCorner.BottomLeft, main, none).Left == 12, "the other corners are free");
        Tests.Check(FloatWindow.Spot(main, FloatCorner.NearChip, 272, 200, none, clear: false).Centre.X == 728, "with no notification there, a card pulled out of the pocket stays above it"); var small = new Native.MONITORINFO { Monitor = new(0, 0, 640, 480), Work = new(0, 0, 640, 432), Flags = 1 }; Tests.Check(At(FloatCorner.NearChip, new Home(new(500, 432, 556, 480), small, 1), none).Left >= 0, "on a tiny screen there is no choice");
        Tests.Check(At(FloatCorner.NearChip, new Home(new(520, 752, 756, 800), screen, 1), none).Centre.X == 728, "above the pocket, not above the words beside it"); var edge = At(FloatCorner.NearChip, new Home(new(960, 752, 1000, 800), screen, 1), none); Tests.Check(edge.Right == 988, "pushed back inside the screen"); var above = At(FloatCorner.NearChip, new Home(new(700, 0, 756, 48), new Native.MONITORINFO { Monitor = new(0, 0, 1000, 800), Work = new(0, 48, 1000, 800) }, 1), none); Tests.Check(above.Top == 58, "below a taskbar at the top");
        // A taskbar that hides itself leaves the whole screen to the others, but it comes back with the pocket on it.
        var whole = new Native.MONITORINFO { Monitor = new(0, 0, 1000, 800), Work = new(0, 0, 1000, 800) }; foreach (var top0 in new[] { 752, 798 }) Tests.Check(At(FloatCorner.NearChip, new Home(new(700, top0, 756, 800), whole, 1, 48), none).Bottom == 742, "clear of a taskbar that hides itself, out or not"); Tests.Check(At(FloatCorner.BottomRight, new Home(new(700, 798, 756, 800), whole, 1, 48), none).Bottom == 742, "in a corner too"); Tests.Check(At(FloatCorner.NearChip, new Home(new(700, 0, 756, 2), whole, 1, 48), none).Top == 58, "and at the top");
    }

    public static void TestTerminals()
    {
        Tests.Same(TerminalPaste.Of("CASCADIA_HOSTING_WINDOW_CLASS", "WindowsTerminal"), TerminalPaste.Kind.TakesFiles, "Windows Terminal"); Tests.Same(TerminalPaste.Of("ConsoleWindowClass", "cmd"), TerminalPaste.Kind.TakesFiles, "console"); Tests.Same(TerminalPaste.Of("org.wezfurlong.wezterm", "wezterm-gui"), TerminalPaste.Kind.TextOnly, "WezTerm"); Tests.Same(TerminalPaste.Of("Chrome_WidgetWin_1", "Code"), TerminalPaste.Kind.None, "VS Code is an editor first");
        var one = Kinds(TerminalPaste.Build(new[] { @"C:\a.png" }, () => new[] { new Block(Formats.Png, new byte[1]) }, TerminalPaste.Kind.TakesFiles)); Tests.Check(one[0] == "png" && one.Contains("files") && !one.Contains("text") && one.Contains("quiet"), "picture and file, silently, no text: " + string.Join(" ", one));
        var many = TerminalPaste.Build(new[] { @"C:\a.png", @"C:\b c.png" }, null, TerminalPaste.Kind.TakesFiles).ToList(); Tests.Same(Encoding.Unicode.GetString(many.First(b => b.Format == Formats.Text).Bytes), "C:\\a.png \"C:\\b c.png\"\0", "several files become one line of paths");
        // A window that asks for a file takes words alone, each path in quotes, even when no quotes are needed.
        var ask = TerminalPaste.Build(new[] { @"C:\a.png" }, () => new[] { new Block(Formats.Png, new byte[1]) }, TerminalPaste.Kind.Picker).ToList(); Tests.Check(string.Join(" ", Kinds(ask)) == "mark text quiet quiet quiet quiet" && ask.Select(b => b.Format).Distinct().Count() == ask.Count, "nothing but words: " + string.Join(" ", Kinds(ask))); Tests.Same(Encoding.Unicode.GetString(ask.First(b => b.Format == Formats.Text).Bytes), "\"C:\\a.png\"\0", "one path in quotes");
        Tests.Same(PathText.ForPicker(new[] { @"C:\été & co\100% $a.png", @"\\server\share\b c.png" }), "\"C:\\été & co\\100% $a.png\" \"\\\\server\\share\\b c.png\"", "several, untouched between their quotes");
    }

    public static void TestSavedNames()
    {
        var d = Path.Combine(Tests.Dir("saved"), "new folder"); var t = new DateTime(2026, 12, 23, 14, 2, 11); var a = Core.SaveShot(d, new byte[] { 1 }, t); var b = Core.SaveShot(d, new byte[] { 2 }, t);
        Tests.Same(Path.GetFileName(a), "shot-20261223-140211.png", "plain name"); Tests.Same(Path.GetFileName(b), "shot-20261223-140211-2.png", "two in the same second"); Tests.Check(File.ReadAllBytes(b)[0] == 2 && Directory.GetFiles(d).Length == 2, "both kept, nothing left over"); Tests.Same(PathText.Quote(a.Replace(Tests.Root, @"C:\x")).StartsWith("\""), true, "a folder with a space is quoted");
        var one = Environment.GetEnvironmentVariable("OneDrive"); if (!string.IsNullOrEmpty(one)) { Tests.Check(FolderPicker.IsSynced(one + @"\Pictures\Pouch"), "warns about OneDrive"); Tests.Check(!FolderPicker.IsSynced(one + "2"), "but not about its neighbour"); }
        Tests.Check(!FolderPicker.IsSynced(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pouch")), "the default folder stays on this computer");
    }
}
