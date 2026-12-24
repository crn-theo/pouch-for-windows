using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Pouch;

/// <summary>
/// Reads the words in a picture and draws the pages of a PDF, with the engines Windows has for that. They bring tens of megabytes along and never
/// give them back, and a damaged file can bring them down. So they work in a second Pouch.exe that has no window and leaves a moment after the last question.
/// </summary>
static class Scribe
{
    public const string Flag = "--scribe";
    /// <summary>A PDF is read page by page, and never further than this.</summary>
    public const int MostPages = 60;

    /// <summary>How long it waits for another question, in milliseconds.</summary>
    internal static int Rest = 4000;
    static readonly object Gate = new(); static readonly Timer Bored = new(_ => { lock (Gate) Leave(); });
    static volatile Process helper;
    /// <summary>The second process, null while there is none.</summary>
    internal static int? Helper { get { lock (Gate) return helper is { HasExited: false } h ? h.Id : null; } }

    /// <summary>What is written in a picture, "" when nothing is, null when it cannot be read. Once is good enough to search in, otherwise it is read twice.</summary>
    public static string InPicture(string path, Haste haste = Haste.Now) => Say(Ask("picture\t" + (haste == Haste.Now ? 2 : 1) + "\t" + path, haste: haste));
    /// <summary>What is written on one page of a PDF, counted from 0. "End" after the last one, null when it cannot be read.</summary>
    public static string OnPage(string path, int page, Haste haste = Haste.Now) => Say(Ask("words\t" + page + "\t" + path, haste: haste));
    public const string End = "\0";
    /// <summary>True when there is still something after that many pages.</summary>
    public static bool GoesOn(string path, int pages, Haste haste = Haste.Now) => Say(Ask("words\t-" + pages + "\t" + path, haste: haste)) == "";
    /// <summary>The first page of a PDF, this many pixels wide, and how many there are.</summary>
    public static (BitmapSource Page, int Of)? FirstPage(string path, int wide) => Ask("page\t" + wide + "\t" + path) is { Length: > 4 } b && Pictures.FromPng(b.Skip(4).ToArray()) is { } p ? (p, BitConverter.ToInt32(b, 0)) : null;
    /// <summary>Everything a document says. "cut" when that was too long, and only its beginning is there.</summary>
    public static string InDocument(string path, out bool cut, Haste haste = Haste.Now) { var b = Ask("document\t0\t" + path, haste == Haste.Search ? 10000 : 60000, haste); cut = b is { Length: > 0 } && b[0] == 1; return b is { Length: > 0 } ? Encoding.UTF8.GetString(b, 1, b.Length - 1) : null; }
    static string Say(byte[] b) => b == null ? null : Encoding.UTF8.GetString(b);

    static int urgent, searches;
    /// <summary>From the first file of a search to its last, nothing is read ahead.</summary>
    public static void Searching(bool on) { if (!on) { Interlocked.Decrement(ref searches); return; } Interlocked.Increment(ref searches); Hurry(); }
    /// <summary>Whoever reads ahead steps back for these.</summary>
    static bool Awaited => Volatile.Read(ref urgent) + Volatile.Read(ref searches) > 0;

    /// <summary>Runs out for a question nobody waits for. Null for the others.</summary>
    static volatile Timer slack;
    /// <summary>Somebody waits behind a file that is being read ahead: it goes on at full pace, and may not take longer than any other.</summary>
    static void Hurry() { Pace(Haste.Now); try { slack?.Change(20_000, Timeout.Infinite); } catch (ObjectDisposedException) { } }
    /// <summary>What nobody waits for only gets what the other programs leave.</summary>
    static void Pace(Haste haste)
    {
        try { if (helper is { } h) h.PriorityClass = haste switch { Haste.Old => ProcessPriorityClass.Idle, Haste.New => ProcessPriorityClass.BelowNormal, _ => ProcessPriorityClass.Normal }; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    /// <summary>One question, one answer, one at a time. Null when there is none. Never on the UI thread. A search lets everyone else go first: it must not hold up a preview.
    /// Reading ahead does not even wait: it gives up with an OperationCanceledException, and comes back another time.</summary>
    static byte[] Ask(string question, int patience = 20000, Haste haste = Haste.Now)
    {
        // On a busy computer, what only gets the leftovers takes longer, and that says nothing about the file.
        if (haste >= Haste.New) return Awaited ? throw new OperationCanceledException() : Answer(question, 120_000, haste);
        if (haste == Haste.Search) while (Volatile.Read(ref urgent) > 0) Thread.Sleep(15); else { Interlocked.Increment(ref urgent); Hurry(); }
        try { return Answer(question, patience, haste); } finally { if (haste == Haste.Now) Interlocked.Decrement(ref urgent); }
    }

    static byte[] Answer(string question, int patience, Haste haste)
    {
        lock (Gate)
        {
            Bored.Change(Timeout.Infinite, Timeout.Infinite); if (Environment.HasShutdownStarted) return null;
            try
            {
                if (helper is not { HasExited: false }) { Leave(); helper = Process.Start(new ProcessStartInfo(Native.OwnPath(), Flag + " " + Process.GetCurrentProcess().Id) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true }); }
                var h = helper; using var late = new Timer(_ => { try { h.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } }, null, patience, Timeout.Infinite);
                // In this order: whoever came a moment ago is either seen here, or hurries us from now on.
                slack = haste >= Haste.New ? late : null; Pace(haste); if (haste >= Haste.New && Awaited) throw new OperationCanceledException();
                var q = Encoding.UTF8.GetBytes(question + "\n"); var to = h.StandardInput.BaseStream; to.Write(q, 0, q.Length); to.Flush();
                var from = h.StandardOutput.BaseStream; var n = BitConverter.ToInt32(Exactly(from, 4), 0); return n < 0 ? null : Exactly(from, n);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { Leave(); return null; }
            finally { slack = null; Bored.Change(Rest, Timeout.Infinite); }
        }
    }

    static byte[] Exactly(Stream s, int n) { var b = new byte[n]; for (int at = 0, got; at < n; at += got) if ((got = s.Read(b, at, n - at)) <= 0) throw new EndOfStreamException(); return b; }

    /// <summary>With nobody left to ask it anything, it ends by itself.</summary>
    static void Leave()
    {
        if (helper == null) return; try { helper.StandardInput.BaseStream.Close(); } catch (Exception e) when (e is IOException or InvalidOperationException) { } helper.Dispose(); helper = null;
    }

#if TEST
    internal const string Tongue = "POUCH_READS";
    /// <summary>From here on, pictures are read in this language only, as on a Windows that knows no other. Null: as this one is set.</summary>
    internal static void ReadIn(string language) { lock (Gate) { Leave(); Environment.SetEnvironmentVariable(Tongue, language); } }
#endif

    // ---- in the second process

    public static int Serve()
    {
        // The rules for words are more than the 15 that .NET keeps ready: the others would be made anew for each word.
        System.Text.RegularExpressions.Regex.CacheSize = 100;
        // A file that brings it down is no business of the error reports of Windows, which could keep a copy of what was being read.
        Native.SetErrorMode(3);
        // Busy with a file when Pouch goes away, it would never notice. Ending at once loses nothing: it writes nothing.
        if (int.TryParse(Environment.GetCommandLineArgs().Last(), out var boss)) new Thread(() => { try { using var p = Process.GetProcessById(boss); p.WaitForExit(); } catch (ArgumentException) { } catch (Exception) { return; } Process.GetCurrentProcess().Kill(); }) { IsBackground = true }.Start();
        var from = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)); var to = Console.OpenStandardOutput();
        while (from.ReadLine() is { } q)
        {
            byte[] a = null; var p = q.Split(new[] { '\t' }, 3);
            // Whatever is wrong with a file, it only means that there is no answer.
            try { var n = int.Parse(p[1]); a = p[0] switch { "page" => Engines.Draw(p[2], n), "words" => Bytes(Engines.Words(p[2], n)), "document" => Reader.Whole(p[2], out var cut) is { } t ? new[] { (byte)(cut ? 1 : 0) }.Concat(Bytes(t)).ToArray() : null, _ => Bytes(Engines.Look(p[2], n)) }; } catch (Exception) { }
            var size = BitConverter.GetBytes(a?.Length ?? -1); to.Write(size, 0, 4); if (a != null) to.Write(a, 0, a.Length); to.Flush();
        }
        return 0;
    }
    static byte[] Bytes(string t) => t == null ? null : Encoding.UTF8.GetBytes(t);

    /// <summary>Kept apart, so that the first process never loads any of it.</summary>
    static class Engines
    {
        static OcrEngine reader; static PdfDocument pdf; static string open;

        static T Wait<T>(Windows.Foundation.IAsyncOperation<T> o) { using var done = new ManualResetEventSlim(); o.Completed = (_, _) => done.Set(); done.Wait(); return o.GetResults(); }
        static void Wait(Windows.Foundation.IAsyncAction o) { using var done = new ManualResetEventSlim(); o.Completed = (_, _) => done.Set(); done.Wait(); o.GetResults(); }

        // ---- words

        public static string Look(string picture, int times) => Pictures.Full(picture) is { } image ? Read(image, times) : null;

        /// <summary>
        /// The engine reads small letters better when they are larger, and at each size it misses others. So a picture is read at one and a half times its size, then as large as is reasonable
        /// for what was missed. The letters it takes for others are told apart by their height in the picture itself.
        /// </summary>
        static string Read(BitmapSource s, int times)
        {
            var many = (double)s.PixelWidth * s.PixelHeight; var found = Find(s, many < 4.2e6 ? 1.5 : 1); var twice = times > 1 && many < 9e6; if (twice) found = Layout.Both(found, Find(s, many < 1.4e6 ? 3 : many < 4.2e6 ? 2 : 1.5));
            if (many < 40e6) { var f = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, h = f.PixelHeight; var px = new byte[w * 4 * h]; f.CopyPixels(px, w * 4, 0); if (twice) found = Layout.Both(found, Again(found, px, w, h)); found = Layout.Measured(found, Ink.In(px, w, h)); }
            return Layout.Text(found);
        }

        /// <summary>The engine gives up on what it finds unlikely, a code or a name like ERR_CONNECTION_REFUSED. Alone, with some room around, it often reads it, and almost always in pieces of a few letters.
        /// So all that was missed goes on a sheet, one below the other, and is read again; what still says nothing goes there in pieces.</summary>
        static List<Seen> Again(List<Seen> found, byte[] px, int wide, int high)
        {
            var good = new List<Seen>(); var tall = Ink.Tall(found); var missed = Ink.Missed(found, px, wide, high); var some = new Dictionary<Int32Rect, List<Seen>>(); var line = 0;
            // Whole, then in pieces of seven letters, then of five.
            foreach (var (step, size) in new[] { (1e6, 2.5), (tall * 5, 2), (tall * 3.5, 2.5) })
            {
                if (missed.Count == 0) break; var parts = missed.Select(r => Ink.Pieces(r, step, tall, px, wide)).ToList(); var said = Sheet(parts.SelectMany(p => p).ToList(), (int)tall + 6, size, px, wide); var at = 0; var rest = new List<Int32Rect>();
                for (var n = 0; n < parts.Count; n++)
                {
                    var p = said.GetRange(at, parts[n].Count); at += p.Count; var r = missed[n]; var whole = step == 1e6;
                    if (whole ? p[0].Sum(x => x.W) > r.Width * 0.8 : p.All(l => l.Count > 0)) good.AddRange(Ink.Joined(p, tall, line++)); else { rest.Add(r); if (whole) some[r] = Ink.Joined(p, tall, line++); }
                }
                missed = rest;
            }
            // Of what never came whole, only what was read at first: half a code is worse than none.
            return good.Concat(missed.SelectMany(r => some[r])).ToList();
        }

        /// <summary>What these parts of a picture say, each of them alone.</summary>
        static List<List<Seen>> Sheet(List<Int32Rect> parts, int room, double size, byte[] px, int wide)
        {
            int w = parts.Max(r => r.Width) + room * 2, h = parts.Sum(r => r.Height + room) + room; var sheet = new byte[w * 4 * h]; var tops = new List<int>(); var top = 0;
            for (var n = 0; n < parts.Count; n++)
            {
                // The ground around it is the colour of its own corner.
                var r = parts[n]; int from = (r.Y * wide + r.X) * 4, end = n == parts.Count - 1 ? h : top + r.Height + room; for (var i = top * w * 4; i < end * w * 4; i += 4) { sheet[i] = px[from]; sheet[i + 1] = px[from + 1]; sheet[i + 2] = px[from + 2]; sheet[i + 3] = 255; }
                for (var y = 0; y < r.Height; y++) Array.Copy(px, from + y * wide * 4, sheet, ((top + room + y) * w + room) * 4, r.Width * 4); tops.Add(top + room); top = end;
            }
            var said = parts.Select(_ => new List<Seen>()).ToList();
            foreach (var x in Find(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, sheet, w * 4), size).OrderBy(x => x.X)) { var n = Math.Max(0, tops.FindLastIndex(t => t - room / 2 <= x.Mid)); said[n].Add(new Seen(x.Text, x.X + parts[n].X - room, x.Y + parts[n].Y - tops[n], x.W, x.H, x.Line)); }
            return said;
        }

        /// <summary>The words at one size. A very tall picture is read in slices that overlap, so that no line is lost at a cut.</summary>
        static List<Seen> Find(BitmapSource s, double size)
        {
            reader ??= Asked() ?? OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(OcrEngine.AvailableRecognizerLanguages.First());
            var k = Math.Min(size, (OcrEngine.MaxImageDimension - 8.0) / s.PixelWidth); const int Slice = 3000, Lap = 160;
            var found = new List<Seen>(); var line = 0; int high = s.PixelHeight, step = k * high <= Slice * 1.5 ? high : (int)(Slice / k), lap = (int)(Lap / k);
            for (var top = 0; top < high; top += step)
            {
                int from = Math.Max(0, top - lap / 2), to = Math.Min(high, top + step + lap / 2); BitmapSource part = from == 0 && to == high ? s : new CroppedBitmap(s, new Int32Rect(0, from, s.PixelWidth, to - from)); if (k != 1) part = new TransformedBitmap(part, new ScaleTransform(k, k));
                using var soft = Flat(part); foreach (var l in Wait(reader.RecognizeAsync(soft)).Lines) { foreach (var w in l.Words) { var r = w.BoundingRect; var y = r.Y / k + from; if (y + r.Height / k / 2 is var mid && mid >= top && mid < top + step) found.Add(new Seen(w.Text, r.X / k, y, r.Width / k, r.Height / k, line)); } line++; }
            }
            return found;
        }

        /// <summary>The language a test wants to read in. In the program there is none, and Windows says which.</summary>
        static OcrEngine Asked()
        {
#if TEST
            if (Environment.GetEnvironmentVariable(Tongue) is { Length: > 0 } one) return OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(one));
#endif
            return null;
        }

        /// <summary>Its pixels as the engine wants them, on a plain ground where they let it through.</summary>
        static SoftwareBitmap Flat(BitmapSource s)
        {
            var f = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, h = f.PixelHeight; var px = new byte[w * 4 * h]; f.CopyPixels(px, w * 4, 0);
            // White letters on nothing need a dark ground, the others a white one.
            long ink = 0, light = 0; var clear = false; for (var i = 0; i < px.Length; i += 4) { int a = px[i + 3]; if (a == 255) continue; clear = true; ink += a; light += a * (px[i] + px[i + 1] * 2 + px[i + 2]) / 4; }
            if (clear) { var ground = ink > 0 && light / ink > 170 ? 0 : 255; for (var i = 0; i < px.Length; i += 4) { int a = px[i + 3]; for (var c = 0; c < 3; c++) px[i + c] = (byte)((px[i + c] * a + ground * (255 - a)) / 255); } }
            using var to = new DataWriter(); to.WriteBytes(px); return SoftwareBitmap.CreateCopyFromBuffer(to.DetachBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        }

        // ---- pages

        static PdfDocument Open(string path)
        {
            var mark = path + File.GetLastWriteTimeUtc(path).Ticks; if (open == mark) return pdf; open = null;
            // From memory: the file must stay free to be renamed or deleted.
            if (new FileInfo(path).Length > 150_000_000) return null; var bytes = Pictures.Bytes(path); var s = new InMemoryRandomAccessStream(); using (var w = new DataWriter(s)) { w.WriteBytes(bytes); var o = w.StoreAsync(); using var done = new ManualResetEventSlim(); o.Completed = (_, _) => done.Set(); done.Wait(); w.DetachStream(); } s.Seek(0);
            pdf = Wait(PdfDocument.LoadFromStreamAsync(s)); open = mark; return pdf;
        }

        static byte[] Png(PdfPage page, uint wide)
        {
            using var to = new InMemoryRandomAccessStream(); Wait(page.RenderToStreamAsync(to, new PdfPageRenderOptions { DestinationWidth = wide }));
            using var r = new DataReader(to.GetInputStreamAt(0)); var o = r.LoadAsync((uint)to.Size); using (var done = new ManualResetEventSlim()) { o.Completed = (_, _) => done.Set(); done.Wait(); } var b = new byte[to.Size]; r.ReadBytes(b); return b;
        }

        public static byte[] Draw(string path, int wide)
        {
            var doc = Open(path); if (doc == null || doc.PageCount == 0) return null; using var page = doc.GetPage(0);
            // A plan or a till receipt can be of any shape.
            if (page.Size.Height > page.Size.Width * 8 || page.Size.Width > page.Size.Height * 8) return null; return BitConverter.GetBytes((int)doc.PageCount).Concat(Png(page, (uint)Math.Max(16, Math.Min(4000, wide)))).ToArray();
        }

        public static string Words(string path, int n)
        {
            var doc = Open(path); if (doc == null) return null; if (n < 0) return -n < doc.PageCount ? "" : End; if (n >= doc.PageCount) return End; using var page = doc.GetPage((uint)n);
            // About 200 dots per inch, what the engine reads best.
            var k = Math.Min(2.1, 3400 / Math.Max(page.Size.Width, page.Size.Height)); return Pictures.FromPng(Png(page, (uint)Math.Max(1, page.Size.Width * k))) is { } image ? Layout.Text(Find(image, 1)) : "";
        }
    }
}
