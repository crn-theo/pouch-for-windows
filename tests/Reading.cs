using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>What reading files for the search costs, in time, processor and memory, for us and for the second process: PouchTests.exe reading samples</summary>
static class Reading
{
    const string Said = "the invoice of december was sent again because the first address had changed, see src/cart.ts line 18 and ask Marie before friday 14:30 (total 1 284,50) ";

    /// <summary>A whole screen of small text, light or dark, no two alike.</summary>
    public static byte[] Screen(int wide, int high, int seed, double size = 15)
    {
        var dark = seed % 2 == 1; var v = new DrawingVisual(); var r = new Random(seed); var words = Said.Split(' ');
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(dark ? new SolidColorBrush(Color.FromRgb(24, 24, 27)) : Brushes.White, null, new Rect(0, 0, wide, high));
            for (var y = 20.0; y < high - 30; y += size * 1.5)
            {
                var line = string.Join(" ", Enumerable.Range(0, 60).Select(_ => words[r.Next(words.Length)]));
                var t = new FormattedText(line, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(dark ? "Consolas" : "Segoe UI"), size, dark ? Brushes.Gainsboro : Brushes.Black, 1) { MaxTextWidth = wide - 60, MaxLineCount = 1, Trimming = TextTrimming.None };
                dc.DrawText(t, new Point(30, y));
            }
        }
        var b = new RenderTargetBitmap(wide, high, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return Dib.ToPng(b);
    }

    /// <summary>A PDF of A4 pages full of lines.</summary>
    static byte[] Pages(int n, int seed)
    {
        var r = new Random(seed); var words = Said.Split(' ').Select(w => w.Trim('(', ')')).ToArray(); var b = new System.Text.StringBuilder("%PDF-1.4\n"); var at = new List<int>(); void Add(string o) { at.Add(b.Length); b.Append(at.Count + " 0 obj\n" + o + "\nendobj\n"); }
        Add("<</Type/Catalog/Pages 2 0 R>>"); Add("<</Type/Pages/Count " + n + "/Kids[" + string.Join(" ", Enumerable.Range(0, n).Select(i => 4 + i * 2 + " 0 R")) + "]>>"); Add("<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>");
        for (var i = 0; i < n; i++) { Add($"<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]/Resources<</Font<</F 3 0 R>>>>/Contents {5 + i * 2} 0 R>>"); var s = "BT /F 10 Tf 14 TL 40 800 Td " + string.Concat(Enumerable.Range(0, 54).Select(_ => "(" + string.Join(" ", Enumerable.Range(0, 14).Select(_ => words[r.Next(words.Length)])) + ") Tj T* ")) + "ET"; Add($"<</Length {s.Length}>>stream\n{s}\nendstream"); }
        var x = b.Length; b.Append("xref\n0 " + (at.Count + 1) + "\n0000000000 65535 f \n" + string.Concat(at.Select(o => o.ToString("0000000000") + " 00000 n \n")) + "trailer<</Size " + (at.Count + 1) + "/Root 1 0 R>>\nstartxref\n" + x + "\n%%EOF"); return System.Text.Encoding.ASCII.GetBytes(b.ToString());
    }

    static double Ms(int? id) { if (id == null) return 0; try { using var p = Process.GetProcessById(id ?? 0); return p.TotalProcessorTime.TotalMilliseconds; } catch (ArgumentException) { return 0; } }
    static string Weight(int? id) { if (id == null) return "gone"; try { using var p = Process.GetProcessById(id ?? 0); return $"{p.PrivateMemorySize64 / 1048576} MB, {p.PeakPagedMemorySize64 / 1048576} at most"; } catch (ArgumentException) { return "gone"; } }

    public static int Run(string samples)
    {
        var d = Path.Combine(Path.GetTempPath(), "pouch-tests", "reading"); Directory.CreateDirectory(d); string Save(string n, Func<byte[]> make) { var f = Path.Combine(d, n); if (!File.Exists(f)) File.WriteAllBytes(f, make()); return f; }
        var words = typeof(Core).GetMethod("Words", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        void One(string what, params string[] files) => Paced(what, Haste.Search, files);
        void Paced(string what, Haste haste, params string[] files)
        {
            var clock = new Stopwatch(); double most = 0; long letters = 0; double was = Ms(Scribe.Helper), us = Ms(Process.GetCurrentProcess().Id);
            foreach (var f in files) { clock.Restart(); var t = (string)words.Invoke(null, new object[] { f, 3, false, haste }); if (t?.Length > 30_000) t = t.Substring(0, 30_000); Text.Plain(t ?? ""); var ms = clock.Elapsed.TotalMilliseconds; all += ms; most = Math.Max(most, ms); letters += t?.Length ?? 0; }
            Console.WriteLine($"{what,-44} {files.Length,2} x {all / files.Length,6:0} ms, {most,5:0} at most   processor {(Ms(Scribe.Helper) - was) / files.Length,6:0} ms there, {(Ms(Process.GetCurrentProcess().Id) - us) / files.Length,4:0} here   {letters / files.Length,6} letters   it weighs {Weight(Scribe.Helper)}"); all = 0;
        }
        string[] Shots(int w, int h, int n) => Enumerable.Range(0, n).Select(i => Save($"{w} {i}.png", () => Screen(w, h, i))).ToArray(); var small = Shots(1920, 1200, 6); var large = Shots(2560, 1440, 6); var pdf = Enumerable.Range(0, 3).Select(i => Save($"pages {i}.pdf", () => Pages(3, i))).ToArray(); var text = Save("long.txt", () => System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(Said + "\n", 6000)))); GC.Collect();
        Thread.Sleep(500); One("the very first, 1920 x 1200", small[0]); One("1920 x 1200 full of text", small); One("2560 x 1440 full of text", large); One("PDF, three full pages", pdf);
        foreach (var h in new[] { Haste.New, Haste.Old }) { Paced("1920 x 1200, as " + h.ToString().ToLowerInvariant(), h, small); Paced("2560 x 1440, as " + h.ToString().ToLowerInvariant(), h, large); }
        foreach (var f in Directory.GetFiles(samples).Concat(Directory.GetFiles(Path.Combine(samples, "docs"))).Where(f => FileKinds.IsImage(f) || f.EndsWith(".pdf") || Reader.HasText(f))) One(Path.GetFileName(f), f);
        One("a text of " + new FileInfo(text).Length / 1024 + " KB", text);
        // What the words of a full list weigh, each text a copy of its own as in the program. First as many as there can be, then as many as are read ahead.
        var said = small.Concat(large).Select(f => (string)words.Invoke(null, new object[] { f, 3, false, Haste.Search })).ToList(); var typical = Directory.GetFiles(samples).Where(FileKinds.IsImage).Select(f => (string)words.Invoke(null, new object[] { f, 3, false, Haste.Search })).ToList();
        void Weigh(string what, List<string> from, long most) { long Now() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return GC.GetTotalMemory(true); } var before = Now(); var all = new List<Item>(); long letters = 0; for (var n = 0; n < 300 && letters <= most; n++) { var t = new string(from[n % from.Count].ToCharArray()); var i = new Item(@"C:\none " + n, ItemKind.File, DateTime.UtcNow, look: false); i.Says(t, Text.Plain(t)); all.Add(i); letters += t.Length; } var weight = Now() - before; var c = Stopwatch.StartNew(); var found = all.Count(i => i.Folded.IndexOf("zebra", StringComparison.Ordinal) >= 0); Console.WriteLine($"{what,-44} {all.Count,3} files, {letters,8} letters, {weight / 1048576.0:0.0} MB; one word looked for in all of them: {c.Elapsed.TotalMilliseconds:0.0} ms"); GC.KeepAlive(all); }
        Weigh("words of 300 full screens", said, long.MaxValue); Weigh("the same, read ahead only", said, Ahead.Most); Weigh("words of 300 pictures like the samples", typical, long.MaxValue); Console.WriteLine($"this computer: disk {Native.BusOf('C')}, plugged in {Native.Plugged}, left alone for {Native.Calm():0.0} s");
        // A capture by itself, as on most days: the second process starts for it and leaves again.
        var was = Scribe.Rest; Scribe.Rest = 300; double alone = 0; for (var n = 0; n < 5; n++) { while (Scribe.Helper != null) Thread.Sleep(50); words.Invoke(null, new object[] { small[n], 3, false, Haste.New }); alone += Ms(Scribe.Helper) / 5; } Scribe.Rest = was;
        Console.WriteLine($"a capture by itself, the start of the second process included: {alone:0} ms of processor, so {alone * 60 / 1000:0} s for a day with 60 of them"); return 0;
    }
    static double all;
}

static partial class Hands
{
    /// <summary>A Pouch that reads ahead, on a computer whose clock, cable, film and idle hands are ours: nothing here is waited for but the reading itself.</summary>
    static double time, calm; static bool plugged, film;
    static void Calmly(string name, Action<Core, Ahead, Func<string, string, Item>> go, Action<Settings> set = null)
    {
        var was = (Ahead.Time, Ahead.Calm, Ahead.Plugged, Ahead.Film, Ahead.AtHome); (time, calm, plugged, film) = (1000, 0, true, false);
        (Ahead.On, Ahead.Time, Ahead.Calm, Ahead.Plugged, Ahead.Film, Ahead.AtHome) = (true, () => time, () => calm, () => plugged, () => film, p => !p.Contains("a key"));
        try
        {
            var c = Make(name, s => { s.FloatFiles = false; set?.Invoke(s); }); var minutes = 0; var here = Directory.CreateDirectory(Of(c, "older")).FullName;
            // One that was there before: each is older than the one before it.
            Item Older(string file, string says) { var f = Path.Combine(here, file); Directory.CreateDirectory(Path.GetDirectoryName(f)); if (file.EndsWith(".png")) File.WriteAllBytes(f, WordTests.Picture(says)); else File.WriteAllText(f, says); return c.Store.Add(new[] { (f, ItemKind.File, DateTime.UtcNow.AddHours(-1).AddMinutes(-++minutes)) }, announce: false)[0]; }
            go(c, (Ahead)typeof(Core).GetField("ahead", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(c), Older);
        }
        finally { (Ahead.Time, Ahead.Calm, Ahead.Plugged, Ahead.Film, Ahead.AtHome) = was; Ahead.On = false; }
    }
    static Item Comes(Core c, string file, string says) { var f = Path.Combine(Of(c, "inbox"), file); if (file.EndsWith(".png")) File.WriteAllBytes(f, WordTests.Picture(says)); else File.WriteAllText(f, says); Check(Until(() => c.Store.Find(f) != null, 5000), file + " came"); return c.Store.Find(f); }
    /// <summary>Looks twice: between two files it is quiet for an instant too.</summary>
    static bool Asleep(Ahead a) { bool Quiet() => a.Reading == null && !((DispatcherTimer)typeof(Ahead).GetField("next", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(a)).IsEnabled; if (!Quiet()) return false; Pump(40); return Quiet(); }
    /// <summary>The second process itself: Scribe.Helper only answers between two files.</summary>
    static Process Second => (Process)typeof(Scribe).GetField("helper", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
    static ProcessPriorityClass? Pace() { try { using var p = Process.GetProcessById(Second?.Id ?? -1); return p.PriorityClass; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; } }

    static void TestAheadNewOnes() => Calmly("ahead new", (c, a, older) =>
    {
        plugged = false; var old = older("old.png", "Something of last week"); var i = Comes(c, "new.png", "Boarding pass\nGate closes soon"); Check(a.Next(c.Around) is { Item: null, Wait: > 3 and <= 4 }, "not at once: " + a.Next(c.Around)); a.Step(); Check(a.Reading == null && i.Inside == null, "nothing is read before its time");
        time += 5; a.Step(); Check(Until(() => i.Inside != null, 8000) && i.Folded.Contains("gate closes"), "a few seconds later it is read, nobody asked: " + i.Inside); Check(Pace() == ProcessPriorityClass.BelowNormal, "behind the work of the user: " + Pace()); Pump(200); Check(old.Inside == null, "on the battery, the older ones are left alone"); Check(Until(() => Asleep(a), 1000), "and no clock is running for them");
        var helper = Scribe.Helper; var p = Open(c); var query = In<TextBox>(p, "Query"); query.Text = "boarding"; Check(p.Wall.Items.Count == 1 && p.Wall.Items[0] == i, "the search has it before the first pause: " + p.Wall.Items.Count); query.Text = "last week"; Check(Until(() => p.Wall.Items.Count == 1, 8000) && p.Wall.Items[0] == old, "and reads the rest by itself, as ever"); Check(Pace() == ProcessPriorityClass.Normal, "at full pace: " + Pace()); query.Text = ""; p.Dismiss(); Pump(200);
        // A folder that was unpacked is not ten captures and more.
        var inbox = Of(c, "inbox"); var many = Enumerable.Range(0, 14).Select(n => { var f = Path.Combine(inbox, "unpacked", n + ".txt"); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, "page " + n); return f; }).ToList(); c.TakeIn(many); time += 5; a.Step(); Check(Until(() => c.Store.Items.Count(x => x.Inside == null) <= 4, 8000), "they are read"); Pump(300); Check(Asleep(a), "and it comes to an end"); Check(c.Store.Items.Count(x => x.Inside == null) == 4, "of a crowd, only the first ten on the battery: " + c.Store.Items.Count(x => x.Inside == null) + " left");
        // An archive opened into a folder that is watched comes a few files at a time, for as long as that takes.
        for (var n = 0; n < 14; n++) { var f = Path.Combine(inbox, "unpacked", "slow " + n + ".txt"); File.WriteAllText(f, "page " + n); c.TakeIn(new[] { f }); time += 0.3; }
        time += 5; a.Step(); Check(Until(() => c.Store.Items.Count(x => x.Inside == null) <= 8, 8000), "they are read"); Until(() => Asleep(a), 3000); Check(c.Store.Items.Count(x => x.Inside == null) == 8, "nor when they come one by one: " + c.Store.Items.Count(x => x.Inside == null) + " left");
        var last = Comes(c, "after.txt", "the day after"); time += 5; a.Step(); Check(Until(() => last.Inside == "the day after", 8000), "and the next one is read again");
    });

    static void TestAheadLeavesTheTriesToTheSearch() => Calmly("ahead locked", (c, a, older) =>
    {
        // Some program keeps the file to itself, and the panel is opened a few times meanwhile. Then it lets go, and the date of the file is still the same.
        calm = 100; var i = older("locked.txt", "about the violin");
        using (new FileStream(i.Path, FileMode.Open, FileAccess.Read, FileShare.None))
            for (var n = 0; n < 4; n++) { a.Step(); Check(Until(() => Asleep(a), 8000), "it tries and goes on"); Open(c).Dismiss(); Pump(200); }
        var p = Open(c); Pump(200); In<TextBox>(p, "Query").Text = "violin"; Check(Until(() => p.Wall.Items.Count == 1, 6000), "the search finds it all the same: " + p.Wall.Items.Count); p.Dismiss(); Pump(100);
    });

    /// <summary>The panel opens, asks and closes again and again while files are read ahead, and the second process is lost in the middle.</summary>
    static void TestAheadBetweenQuickHands() => Calmly("ahead quick", (c, a, older) =>
    {
        calm = 100; var all = Enumerable.Range(1, 8).Select(n => older($"page {n}.png", string.Join("\n", Enumerable.Range(1, 30).Select(l => "violin number " + l)))).ToList(); var pdf = Path.Combine(Of(c, "older"), "tune.pdf"); File.WriteAllBytes(pdf, WordTests.Pdf("Violin tune")); all.AddRange(c.Store.Add(new[] { (pdf, ItemKind.File, DateTime.UtcNow.AddDays(-1)) }, announce: false));
        for (var n = 0; n < 7; n++)
        {
            a.Step(); Pump(30 + n * 45); if (n == 3) { try { Second?.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
            c.OpenPanel(false); Hold(c.Panel); In<TextBox>(c.Panel, "Query").Text = "violin"; Pump(n % 2 * 120); c.Panel.Dismiss(); if (n % 3 == 0) { c.OpenPanel(false); Hold(c.Panel); c.Panel.Dismiss(); }
        }
        Check(Until(() => !c.Looking && a.Reading == null, 9000), "everybody stopped"); foreach (var f in new[] { "urgent", "searches" }) Check(0.Equals(typeof(Scribe).GetField(f, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)), "nobody waits any more: " + f);
        var p = Open(c); Pump(200); In<TextBox>(p, "Query").Text = "violin"; Check(Until(() => p.Wall.Items.Count == all.Count, 15000), "every file is found in the end: " + p.Wall.Items.Count + " of " + all.Count); Check(all.Where(i => i.IsImage).All(i => i.Folded.Contains("number 2")), "each with its own words"); p.Dismiss(); Check(Until(() => Asleep(a), 5000), "and no clock is left");
        // Pouch is quit while a file is being read.
        all[0].Unread(); a.Step(); Check(a.Reading == all[0], "one more on its way"); c.Dispose(); Check(Until(() => Asleep(a), 9000), "nothing starts again after the end"); Pump(200); Check(Asleep(a), "nor later");
    });

    static void TestAheadWaitsForCards() => Calmly("ahead cards", (c, a, older) =>
    {
        var i = Comes(c, "download.txt", "The garden plan"); Check(Until(() => c.Floats.Count == 1, 3000), "its card is on screen"); time += 10; Check(a.Next(c.Around) is { Item: null, Wait: > 0 and <= 2 }, "nothing is read under it: " + a.Next(c.Around)); a.Step(); Check(i.Inside == null, "not even when asked"); Check(Until(() => c.Floats.Count == 0, 8000) && Until(() => i.Inside == "The garden plan", 8000), "once it is gone, the file is read without anybody's help: " + i.Inside);
    }, s => s.FloatFiles = true);

    static void TestAheadOldOnes() => Calmly("ahead old", (c, a, older) =>
    {
        var all = Enumerable.Range(1, 5).Select(n => older($"letter {n}.txt", "letter number " + n)).ToList(); int Read() => all.Count(i => i.Inside != null); bool Not(string when, Func<double, bool> wait) { var n = a.Next(c.Around); a.Step(); Pump(60); Check(n.Item == null && wait(n.Wait) && Read() == 0, $"nothing is read {when}: {n.Wait} s, {Read()} read"); return true; }
        calm = 20; Not("while somebody is there", w => w == 40); calm = 100; plugged = false; Not("on the battery", double.IsPositiveInfinity); Check(Asleep(a), "and nobody asks again before the cable is back");
        plugged = true; film = true; Not("during a film or a game", w => w >= 30); film = false; c.Pause(TimeSpan.FromHours(1)); Not("while Pouch is paused", w => w >= 30); c.Pause(TimeSpan.Zero); var p = Open(c); Not("while the panel is open", w => w >= 30); p.Dismiss();
        // The hand comes back during the second one.
        var turns = 0; Ahead.Calm = () => Read() >= 2 ? 0 : 100; a.Step(); Check(Until(() => Read() == 2 && a.Reading == null, 8000), "left alone and plugged in, they are read"); Pump(300); turns = Read(); Check(turns == 2 && !Asleep(a), "and it stops between two files when somebody is back: " + turns); Check(all[0].Inside != null && all[1].Inside != null, "the newest came first"); Check(Pace() == ProcessPriorityClass.Idle, "with what the others leave of the processor: " + Pace());
        var id = Scribe.Helper; Ahead.Calm = () => 100; a.Step(); Check(Until(() => Read() == 5, 8000), "then the rest"); Check(id != null && Scribe.Helper == id, "all in one go of the second process"); Check(Until(() => Asleep(a), 1000), "with nothing left to read, no clock is running"); Check(Until(() => Scribe.Helper == null, 8000), "and the second process is gone");
    });

    static void TestAheadCableComesBack() => Calmly("ahead cable", (c, a, older) =>
    {
        plugged = false; calm = 100; var i = older("letter.txt", "about the cable"); a.Step(); Check(Asleep(a), "on the battery, it sleeps"); var ear = Native.FindWindowW("PouchCable", null); Check(Native.ProcessOf(ear) == Native.Me, "it listens to Windows");
        foreach (var turn in new[] { "first", "second" }) { plugged = true; i.Unread(); Native.PostMessageW(ear, Native.WM_POWERBROADCAST, new IntPtr(0xA), IntPtr.Zero); Check(Until(() => i.Inside != null, 8000), $"the cable is back for the {turn} time: it reads on"); Until(() => Asleep(a), 1000); }
        // Plugged in while the computer slept: nobody may tell, so it looks again after the sleep, once the hands are gone.
        i.Unread(); Native.PostMessageW(ear, Native.WM_POWERBROADCAST, new IntPtr(0x12), IntPtr.Zero); Check(Until(() => !Asleep(a), 1000), "after a sleep, it looks again"); Pump(300); Check(i.Inside == null, "but not at once");
    });

    static void TestAheadLeavesAlone() => Calmly("ahead not", (c, a, older) =>
    {
        calm = 100; var key = older("a key\\letter.txt", "from the garden"); var hidden = older("hidden.txt", "of the garden"); File.SetAttributes(hidden.Path, FileAttributes.Hidden); var large = older("large.log", "to the garden"); File.AppendAllText(large.Path, new string('\n', 31_000_000)); var wide = older("wide.png", "in the garden"); wide.Sized(9000, 4000); var fine = older("fine.txt", "the garden");
        a.Step(); Check(Until(() => Asleep(a), 8000), "it goes through all of them once"); Check(fine.Inside != null && new[] { key, hidden, large, wide }.All(i => i.Inside == null), "what can be pulled out, what is hidden and what is very large is left alone: " + string.Join(", ", c.Store.Items.Where(i => i.Inside != null).Select(i => i.FileName)));
        var p = Open(c); In<TextBox>(p, "Query").Text = "garden"; Check(Until(() => p.Wall.Items.Count == 5, 9000), "a search finds them all the same: " + p.Wall.Items.Count); p.Dismiss(); Pump(200); Check(!Ahead.Welcomes(@"\\server\share\a.txt", 0) && !Ahead.Welcomes(Path.Combine(Of(c, "older"), "gone.txt"), 0), "nor what is not there");
    });

    static void TestAheadKnowsThisComputer() { Check(Native.Calm() is >= 0 and < 1e7, "how long nobody touched it: " + Native.Calm()); Check(Native.BusOf(Environment.SystemDirectory[0]) > 0, "how its disk is connected"); Check(Native.BusOf('?') == 0, "and nothing about one that is not there"); }

    static void TestAheadIsBounded() => Calmly("ahead weight", (c, a, older) =>
    {
        calm = 100; for (var n = 0; n < 101; n++) older(n + ".txt", "x").Says(new string('x', 30_000)); var i = older("one more.txt", "one more"); Check(a.Next(c.Around) is { Item: null, Wait: double.PositiveInfinity }, "enough is enough: " + a.Next(c.Around)); a.Step(); Check(Asleep(a), "and it sleeps"); var now = Comes(c, "new.txt", "just in"); time += 5; a.Step(); Check(Until(() => now.Inside == "just in", 8000) && i.Inside == null, "what just came in is always read");
    });

    static void TestAheadStepsBack()
    {
        var d = Tests.Dir("steps back"); var f = Path.Combine(d, "tall.png"); File.WriteAllBytes(f, WordTests.Picture(string.Join("\n", Enumerable.Range(1, 260).Select(n => "line number " + n)))); bool Refused(Func<string> ask) { try { ask(); return false; } catch (OperationCanceledException) { return true; } }
        Scribe.Searching(true); try { Check(Refused(() => Scribe.InPicture(f, Haste.New)) && Refused(() => Scribe.InPicture(f, Haste.Old)), "while a search is on, nothing is read ahead"); } finally { Scribe.Searching(false); }
        var ahead = Task.Run(() => Scribe.InPicture(f, Haste.Old)); Check(Until(() => Pace() == ProcessPriorityClass.Idle, 5000), "read ahead in the background"); Check(!ahead.IsCompleted, "and not done yet"); Scribe.Searching(true); try { Check(Pace() == ProcessPriorityClass.Normal, "and hurried up as soon as somebody searches: " + Pace()); Check(Until(() => ahead.IsCompleted, 9000) && ahead.Result.Contains("line number 2"), "without being lost"); } finally { Scribe.Searching(false); }
    }

    static void TestAheadThenSearch() => Calmly("ahead search", (c, a, older) =>
    {
        // The search starts while that very file is being read ahead.
        calm = 100; var i = older("tall.png", string.Join("\n", Enumerable.Range(1, 260).Select(n => "line number " + n))); a.Step(); Check(a.Reading == i, "it is being read"); var p = Open(c); In<TextBox>(p, "Query").Text = "number"; Check(Until(() => p.Wall.Items.Count == 1, 9000), "and the search gets it"); Check(Until(() => !c.Looking, 3000), "which ends there"); p.Dismiss(); Pump(100);
    });

    /// <summary>What the README promises: the words are in memory, and nowhere else.</summary>
    static void TestAheadWritesNothing() => Calmly("ahead disk", (c, a, older) =>
    {
        const string Word = "zanzibar"; calm = 100; var all = new[] { older("one.png", "flight to " + Word), older("two.txt", "hotel in " + Word) }; var pdf = Path.Combine(Of(c, "older"), "three.pdf"); File.WriteAllBytes(pdf, WordTests.Pdf("Map of " + Word)); all = all.Append(c.Store.Add(new[] { (pdf, ItemKind.File, DateTime.UtcNow.AddDays(-1)) }, announce: false)[0]).ToArray();
        // Only what this test and the second process can write to: other programs use the folder for temporary files too.
        List<string> There() => Directory.GetFiles(Path.GetTempPath()).Concat(Directory.GetFiles(Tests.Root, "*", SearchOption.AllDirectories)).OrderBy(x => x).ToList(); Call(c, "SaveNow"); var before = There();
        a.Step(); Check(Until(() => all.All(i => i.Folded?.Contains(Word) == true), 9000), "all three are read: " + string.Join(" | ", all.Select(i => i.Inside))); Until(() => Scribe.Helper == null, 8000); c.Store.SetPinned(all[0], true); Call(c, "SaveNow"); var now = There().Except(before).ToList(); Check(now.All(f => Path.GetFileName(f).StartsWith("items.tsv")), "no new file but the list: " + string.Join(", ", now.Select(Path.GetFileName)));
        foreach (var f in Directory.GetFiles(Of(c, "data"))) { var b = File.ReadAllBytes(f); Check(new[] { System.Text.Encoding.UTF8, System.Text.Encoding.Unicode }.All(e => e.GetString(b).IndexOf(Word, StringComparison.OrdinalIgnoreCase) < 0), "not a word of it in " + Path.GetFileName(f)); }
    });
}
