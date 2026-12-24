using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>Small test runner: every static method named Test* runs, folder tests run side by side.</summary>
static class Tests
{
    static int failed, passed;
    static readonly object Gate = new();
    public static readonly string Root = Path.Combine(Path.GetTempPath(), "pouch-tests", "run-" + Process.GetCurrentProcess().Id);

    [STAThread]
    static int Main(string[] args)
    {
        // Those that are about reading ahead turn it on: for the others it would come and go as it likes.
        Ahead.On = false;
        if (args.Length > 1 && args[0] == "live") return Live.Launch("live-inside", args[1]);
        if (args.Length > 0 && args[0] == "hands") return Live.Launch("hands-inside", args.Length > 1 ? args[1] : "");
        if (args.Length > 0 && args[0] == "hands-inside") { Console.OutputEncoding = System.Text.Encoding.UTF8; return Hands.Run(args.Length > 1 ? args[1] : ""); }
        if (args.Length > 0 && args[0] == "memory") { Hands.PreparePages(); return Live.Launch("memory-inside", args.Length > 1 ? args[1] : ""); } if (args.Length > 0 && args[0] == "memory-inside") { Console.OutputEncoding = System.Text.Encoding.UTF8; return Hands.RunMemory(args.Length > 1 ? args[1] : ""); }
        if (args.Length > 1 && args[0] == "neighbour") return Neighbour.Run(args[1]);
        if (args.Contains(Scribe.Flag)) return Scribe.Serve();
        if (args.Length > 3 && args[0] == "picker") return PickerHost.Run(args[1], args[2], args[3]);
        if (args.Length > 0 && args[0] == "crowd") return Live.Launch("crowd-inside", ""); if (args.Length > 0 && args[0] == "crowd-inside") return Crowd.Run();
        if (args.Length > 1 && args[0] == "weight") return Live.Launch("weight-inside", args[1]); if (args.Length > 1 && args[0] == "weight-inside") return Weight.Run(args[1]);
        if (args.Length > 2 && args[0] == "lab") return Lab.Run(args[1], int.Parse(args[2]), args.Contains("graphics"));
        if (args.Length > 1 && args[0] == "smooth") return Live.Launch("smooth-inside", args[1]);
        if (args.Length > 1 && args[0] == "smooth-inside") return Smooth.Run(args[1]);
        if (args.Length > 1 && args[0] == "cost") return Live.Launch("cost-inside", args[1]); if (args.Length > 1 && args[0] == "cost-inside") return Cost.Run(args[1]);
        if (args.Length > 0 && args[0] == "letters") { Console.OutputEncoding = System.Text.Encoding.UTF8; return Letters.Run(args.ElementAtOrDefault(1), args.ElementAtOrDefault(2)); }
        if (args.Length > 1 && args[0] == "reading") return Reading.Run(args[1]);
        if (args.Length > 1 && args[0] is "live-inside" or "clip" or "enter") { var t = new Thread(() => { try { if (args[0] == "clip") RealClip.Run(args[1]); else if (args[0] == "enter") RealEnter.Run(args[1]); else Live.Run(args[1]); } catch (Exception e) { Check(false, e.ToString()); } }); t.SetApartmentState(ApartmentState.MTA); t.Start(); t.Join(); Console.WriteLine($"live: {passed} checks passed, {failed} failed"); return failed == 0 ? 0 : 1; }
        Console.OutputEncoding = System.Text.Encoding.UTF8; if (args.Length > 1 && args[0] == "bricks") return Bricks.Run(args[1]);
        if (args.Length > 2 && args[0] == "snap") return Snap_.Run(args[1], args[2], args.Length > 4 ? double.Parse(args[4], CultureInfo.InvariantCulture) : 1, args.Length > 3 && args[3] == "dark");
        var only = args.FirstOrDefault() ?? ""; var clock = Stopwatch.StartNew();
        Directory.CreateDirectory(Root);
        var all = new[] { typeof(Tests), typeof(More), typeof(PlaceTests), typeof(MotionTests), typeof(SheetTests), typeof(WordTests), typeof(ReachTests), typeof(MarkTests) }.SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)).Where(m => m.Name.StartsWith("Test") && only.TrimStart('!').Split('|').Any(o => m.Name.IndexOf(o, StringComparison.OrdinalIgnoreCase) >= 0) != only.StartsWith("!")).ToList();
        var slow = all.Where(m => m.Name.StartsWith("TestWatch")).Select(m => Task.Factory.StartNew(() => Run(m), TaskCreationOptions.LongRunning)).ToArray();
        foreach (var m in all.Where(m => !m.Name.StartsWith("TestWatch"))) Run(m);
        Task.WaitAll(slow);
        try { Directory.Delete(Root, true); } catch (IOException) { }
        Console.WriteLine($"{passed} checks passed, {failed} failed, {clock.Elapsed.TotalSeconds:0.0} s");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>What to tell the shell at the end.</summary>
    public static int Sum(string what) { Console.WriteLine($"{what}: {passed} checks passed, {failed} failed"); return failed == 0 ? 0 : 1; }

    static void Run(MethodInfo m)
    {
        if (ReachTests.Lacks(m.Name) is { } what) { Console.WriteLine($"skipped {m.Name}: {what}"); return; }
        try { m.Invoke(null, null); }
        catch (TargetInvocationException e) { Check(false, m.Name + " threw " + e.InnerException); }
    }

    public static void Check(bool ok, string what)
    {
        lock (Gate) { if (ok) passed++; else { failed++; Console.WriteLine("FAIL  " + what); } }
    }

    public static void Same<TV>(TV got, TV want, string what) => Check(EqualityComparer<TV>.Default.Equals(got, want), $"{what}: got [{got}], wanted [{want}]");

    public static string Dir(string name) { var d = Path.Combine(Root, name); Directory.CreateDirectory(d); return d; }

    // ---- settings and shortcuts

    static void TestSettingsRoundTrip()
    {
        var f = Path.Combine(Dir("settings"), "settings.ini");
        var s = new Settings { Hotkey = "Ctrl+Shift+Space", Hover = HoverOpen.Always, FloatSeconds = 12, ExtraFolders = @"C:\Été = 1|D:\b", PathStyle = PathStyle.Wsl, TerminalPaste = false };
        s.Save(f); s.Save(f);
        var r = Settings.Load(f);
        Same(r.Hotkey, "Ctrl+Shift+Space", "hotkey"); Same(r.Hover, HoverOpen.Always, "hover"); Same(r.FloatSeconds, 12, "seconds");
        Same(string.Join(",", r.ExtraFolderList), @"C:\Été = 1,D:\b", "folders with an equal sign"); Same(r.PathStyle, PathStyle.Wsl, "style"); Same(r.TerminalPaste, false, "bool");
        Check(!File.Exists(f + ".tmp"), "no temporary file left");
    }

    static void TestSettingsSurviveGarbage()
    {
        var f = Path.Combine(Dir("garbage"), "settings.ini");
        File.WriteAllText(f, "FloatSeconds = 99999\nHover = 77\nPathStyle = nonsense\nHotkey = V\n=\nbroken line\nKeepCount = abc\nUnknown = 1\n\0\0\0");
        var r = Settings.Load(f); var d = new Settings();
        Same(r.FloatSeconds, 120, "clamped high"); Same(r.Hover, d.Hover, "bad enum number"); Same(r.PathStyle, d.PathStyle, "bad enum name");
        Same(r.Hotkey, d.Hotkey, "unusable hotkey"); Same(r.KeepCount, d.KeepCount, "bad number");
        Same(Settings.Load(Path.Combine(Root, "missing.ini")).Hotkey, d.Hotkey, "missing file");
    }

    static void TestShortcuts()
    {
        var s = Shortcut.Parse("Win+Alt+V");
        Same(s.Mods, Shortcut.Win | Shortcut.Alt, "modifiers"); Same(s.Vk, 0x56u, "key"); Same(s.ToString(), "Win+Alt+V", "text");
        foreach (var good in new[] { "Ctrl+Shift+Space", "F9", "Win+Shift+1", "Ctrl+#DC", "Ctrl+Alt+F12", "Win+Enter" }) Same(Shortcut.Parse(good)?.ToString(), good, "round trip " + good);
        foreach (var bad in new[] { "V", "Shift+A", "Win+", "", null, "Ctrl", "Ctrl+Alt", "Ctrl+#FFF", "Ctrl+9x", "Banana+V" }) Check(Shortcut.Parse(bad) == null, "refuses " + bad);
        foreach (var no in new[] { "Ctrl+C", "Ctrl+V", "Ctrl+1", "Ctrl+Enter", "Ctrl+Left", "F5", "Shift+F10", "Alt+F4", "Alt+Tab", "Alt+Left" }) Check(Shortcut.Parse(no).IsNeeded, "other programs need " + no);
        foreach (var free in new[] { "Win+Alt+V", "Ctrl+Shift+V", "Ctrl+Space", "Alt+Space", "Win+C", "F13", "Ctrl+F9", "Alt+V", "Ctrl+Alt+F12" }) Check(!Shortcut.Parse(free).IsNeeded, "one may have " + free);
        Same(string.Join("|", Shortcut.Parse("Ctrl+Shift+PageDown").Labels()), "Ctrl|Shift|Page Down", "a key has its own name, not the one of the number pad"); Same(Shortcut.Parse(Shortcut.Parse("Ctrl+Alt+Left").ToString()).Vk, 0x25u, "and is found again");
        Same(Shortcut.Parse("Win+#AD").Labels().Last(), "Media key", "nor the one of a letter");
    }

    // ---- words

    static void TestSizesAndTimes()
    {
        var keep = Text.Region;
        try
        {
            Text.Region = CultureInfo.GetCultureInfo("fr-FR");
            Same(Text.Size(0), "", "empty"); Same(Text.Size(512), "512 B", "bytes"); Same(Text.Size(284 * 1024), "284 KB", "KB"); Same(Text.Size((long)(1.4 * 1048576)), "1,4 MB", "MB"); Same(Text.Size(1010L * 1024), "1 MB", "no 1010 KB"); Same(Text.Size(5L << 40), "5 TB", "TB");
            var now = new DateTime(2026, 12, 23, 14, 2, 0);
            Same(Text.Short(now.AddSeconds(-5), now), "Just now", "now"); Same(Text.Short(now.AddMinutes(-3), now), "3 min ago", "minutes"); Same(Text.Short(now.AddHours(-3), now), "11:02", "today");
            Same(Text.Short(now.AddDays(-1), now), "Yesterday 14:02", "yesterday"); Same(Text.Short(now.AddDays(-3), now), "Sunday", "this week"); Same(Text.Short(now.AddDays(-30), now), "23 Nov", "older"); Same(Text.Short(now.AddDays(-400), now), "18 Nov 2025", "last year");
            Same(Text.Short(now.AddMinutes(5), now), "Just now", "clock moved back"); Same(Text.Clock(DateTime.SpecifyKind(now, DateTimeKind.Utc)), now.ToLocalTime().ToString("HH:mm"), "kept in universal time, shown in local time");
        }
        finally { Text.Region = keep; }
    }

    static void TestPaths()
    {
        const string p = @"C:\Users\Zoé\Pictures\Pouch\shot-1.png";
        Same(PathText.Join(new[] { p }, PathStyle.Windows), p, "accents need no quotes"); Same(PathText.Convert(p, PathStyle.Slash), "C:/Users/Zoé/Pictures/Pouch/shot-1.png", "slash");
        Same(PathText.Convert(p, PathStyle.Wsl), "/mnt/c/Users/Zoé/Pictures/Pouch/shot-1.png", "wsl"); Same(PathText.Convert(@"\\wsl.localhost\Ubuntu\home\z\a.png", PathStyle.Wsl), "/home/z/a.png", "wsl share");
        Same(PathText.Quote(@"C:\My files\a (1).png"), "\"C:\\My files\\a (1).png\"", "spaces"); Same(PathText.Quote(@"C:\a$b.png"), "'C:\\a$b.png'", "dollar"); Same(PathText.Quote(@"C:\l'a$b.png"), "\"C:\\l'a$b.png\"", "dollar and quote");
        Same(PathText.Join(new[] { @"C:\a.png", @"C:\b c.png" }, PathStyle.Windows), "C:\\a.png \"C:\\b c.png\"", "several");
    }

    // ---- the list

    static void TestStore()
    {
        var d = Dir("store"); string F(string n) { var f = Path.Combine(d, n); File.WriteAllText(f, "x"); return f; }
        var t = new DateTime(2026, 1, 1); var arrived = 0; var s = new Store(Path.Combine(d, "items.tsv"), () => 3); s.Arrived += l => arrived += l.Count;
        s.Add(new[] { (F("a.txt"), ItemKind.File, t), (F("b.txt"), ItemKind.File, t.AddMinutes(1)) }, false); Same(arrived, 0, "silent add");
        s.Add(new[] { (F("c.png"), ItemKind.Screenshot, t.AddMinutes(2)) }); Same(arrived, 1, "announced"); Same(s.Latest.FileName, "c.png", "newest first");
        s.Add(new[] { (Path.Combine(d, "A.TXT"), ItemKind.File, t.AddMinutes(3)) }); Same(s.Items.Count, 3, "same file once"); Same(s.Latest.FileName, "a.txt", "back on top");
        s.SetPinned(s.Items.Last(), true); s.Add(new[] { (F("d.txt"), ItemKind.File, t.AddMinutes(4)), (F("e.txt"), ItemKind.File, t.AddMinutes(5)) });
        Same(string.Join(" ", s.Items.Select(i => i.FileName)), "e.txt d.txt a.txt b.txt", "oldest dropped, pinned kept"); Check(File.Exists(Path.Combine(d, "c.png")), "dropping from the list keeps the file");
        s.Rename(Path.Combine(d, "d.txt"), F("new name.txt")); Same(s.Items[1].FileName, "new name.txt", "follows a rename");
        s.Save(); File.Delete(Path.Combine(d, "e.txt")); File.AppendAllText(Path.Combine(d, "items.tsv"), "junk\r\nFile\tx\t0\tC:\\nope\r\n");
        var r = new Store(Path.Combine(d, "items.tsv"), () => 3); r.Load(); Same(string.Join(" ", r.Items.Select(i => i.FileName)), "new name.txt a.txt b.txt", "reload without the missing one"); Check(r.Items.Last().Pinned, "pin remembered"); var two = r.Items.Take(2).ToList(); r.Remove(two); Same(r.Items.Count, 1, "removed"); r.Undo(); Same(string.Join(" ", r.Items.Select(i => i.FileName)), "new name.txt a.txt b.txt", "undo puts them back in place"); Check(!r.CanUndo, "only once");
    }

    static void TestScreenshotNames()
    {
        var at = new DateTime(2026, 12, 23, 12, 47, 2, DateTimeKind.Utc); string T(string name, ItemKind kind = ItemKind.Screenshot) => new Item(@"C:\nowhere\" + name, kind, at, look: false).Title; var time = "Screenshot " + Text.Clock(at);
        foreach (var made in new[] { "shot-20261223-134702.png", "shot-20261223-134702-2.png", "Screenshot 2026-12-23 134702.png", "Capture d\u2019\u00e9cran 2026-12-23 134702.png", "Capture d'\u00e9cran 2026-12-23 134702 (2).png", "Screenshot (12).png", "Bildschirmfoto (3).png", "Screenshot_20261223-134702.png", "CleanShot 2026-12-23 at 13.47.02@2x.png", "Screenshot 2026-12-23 at 1.47.02 PM.png", "2026-12-23 13_47_02.png", "2026-12-23_13-47.png" }) Same(T(made), time, "goes by its time: " + made);
        foreach (var given in new[] { "login bug", "invoice 2026-12-23", "page 12", "a better name", "Screenshot 2026-12-23 134702 login bug", "v2.1 final", "1920x1080 mockup", "budget 2026" }) Same(T(given + ".png"), given, "has a name of its own");
        Same(T("shot-20261223-134702.png", ItemKind.File), "shot-20261223-134702.png", "a file keeps its whole name"); var i = new Item(@"C:\nowhere\login bug.png", ItemKind.Screenshot, at, look: false); Check(i.Names.Contains("Screenshot") && i.Names.Contains(Text.Clock(at)) && i.Names.Contains("login bug.png"), "and is still found as a screenshot");
    }

    // ---- folder watching

    sealed class Spy : IDisposable
    {
        public readonly string Dir; public readonly FolderWatch Watch; public readonly List<string> Found = new(), Gone = new(), Moved = new(); public readonly Stopwatch Clock = Stopwatch.StartNew(); public double LastFound;
        public Spy(string dir)
        {
            Dir = dir; Watch = new FolderWatch(dir);
            Watch.Found += l => { lock (Found) { LastFound = Clock.Elapsed.TotalMilliseconds; Found.AddRange(l.Select(Path.GetFileName)); } };
            Watch.Gone += p => { lock (Found) Gone.Add(Path.GetFileName(p)); }; Watch.Moved += (a, b) => { lock (Found) Moved.Add(Path.GetFileName(a) + ">" + Path.GetFileName(b)); };
        }
        public string P(string n) => Path.Combine(Dir, n);
        public string All { get { lock (Found) return string.Join(" ", Found); } }
        public bool Until(Func<bool> ok, int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { lock (Found) if (ok()) return true; Thread.Sleep(10); } return false; }
        public void Dispose() => Watch.Dispose();
    }

    static void TestWatchChrome()
    {
        using var s = new Spy(Dir("chrome"));
        var tmp = s.P("Unconfirmed 1234.crdownload");
        using (var f = File.Create(tmp)) for (var i = 0; i < 4; i++) { f.Write(new byte[5000], 0, 5000); f.Flush(true); Thread.Sleep(120); }
        Same(s.All, "", "nothing before the end"); var t = s.Clock.Elapsed.TotalMilliseconds; File.Move(tmp, s.P("invoice.pdf"));
        Check(s.Until(() => s.Found.Count == 1, 3000), "chrome download seen"); Check(s.LastFound - t < 400, $"seen fast ({s.LastFound - t:0} ms)"); Thread.Sleep(500); Same(s.All, "invoice.pdf", "exactly once");
    }

    static void TestWatchFirefox()
    {
        using var s = new Spy(Dir("firefox"));
        File.WriteAllBytes(s.P("photo.zip"), new byte[0]); var part = s.P("k3f.zip.part");
        using (var f = File.Create(part)) for (var i = 0; i < 3; i++) { f.Write(new byte[9000], 0, 9000); f.Flush(true); Thread.Sleep(250); }
        Same(s.All, "", "empty placeholder ignored"); File.Delete(s.P("photo.zip")); File.Move(part, s.P("photo.zip"));
        Check(s.Until(() => s.Found.Count == 1, 3000), "firefox download seen"); Thread.Sleep(1700); Same(s.All, "photo.zip", "exactly once"); Same(s.Gone.Count, 0, "placeholder swap is not a deletion");
    }

    static void TestWatchSlowWriter()
    {
        using var s = new Spy(Dir("slow")); double closed;
        using (var f = new FileStream(s.P("disk.iso"), FileMode.Create, FileAccess.Write, FileShare.Read)) { for (var i = 0; i < 5; i++) { f.Write(new byte[1000], 0, 1000); f.Flush(true); Thread.Sleep(i == 2 ? 900 : 150); } closed = s.Clock.Elapsed.TotalMilliseconds; }
        Check(s.Until(() => s.Found.Count == 1, 4000), "slow copy seen"); Check(s.LastFound >= closed, "never before the writer lets go"); Same(s.All, "disk.iso", "exactly once");
    }

    static void TestWatchMany()
    {
        using var s = new Spy(Dir("many")); Parallel.For(0, 300, i => File.WriteAllText(s.P($"f{i:000}.txt"), "hello"));
        Check(s.Until(() => s.Found.Count >= 300, 15000), "300 files seen"); Thread.Sleep(300); lock (s.Found) { Same(s.Found.Count, 300, "none twice"); Same(s.Found.Distinct().Count(), 300, "all different"); }
    }

    static void TestWatchUserActions()
    {
        var d = Dir("user"); File.WriteAllText(Path.Combine(d, "old.txt"), "x"); File.WriteAllText(Path.Combine(d, "bye.txt"), "x"); File.WriteAllText(Path.Combine(d, "resave.txt"), "x");
        using var s = new Spy(d);
        File.Move(s.P("old.txt"), s.P("renamed.txt")); File.Delete(s.P("bye.txt")); File.Delete(s.P("resave.txt")); Thread.Sleep(200); File.WriteAllText(s.P("resave.txt"), "y"); File.AppendAllText(s.P("renamed.txt"), "edited");
        Check(s.Until(() => s.Gone.Count == 1, 4000), "deletion seen"); Thread.Sleep(600);
        Same(string.Join(" ", s.Gone), "bye.txt", "only the real deletion"); Same(string.Join(" ", s.Moved), "old.txt>renamed.txt", "rename reported"); Check(!s.All.Contains("renamed"), "a rename or an edit is not an arrival");
    }

    static void TestWatchNoise()
    {
        using var s = new Spy(Dir("noise"));
        File.WriteAllText(s.P("desktop.ini"), "x"); File.WriteAllText(s.P("~$report.docx"), "x"); File.WriteAllText(s.P("a.tmp"), "x"); File.WriteAllBytes(s.P("empty.txt"), new byte[0]);
        File.WriteAllText(s.P("hidden.txt"), "x"); File.SetAttributes(s.P("hidden.txt"), FileAttributes.Hidden); Directory.CreateDirectory(s.P("New folder")); File.WriteAllText(s.P("last.txt"), "x");
        Check(s.Until(() => s.Found.Contains("last.txt"), 4000), "real file seen"); Thread.Sleep(1200); Same(s.All, "last.txt", "noise ignored");
    }

    static void TestWatchOldDates()
    {
        var d = Dir("dates"); var src = Path.Combine(Dir("dates-src"), "old.pdf"); File.WriteAllText(src, "x"); File.SetCreationTime(src, new DateTime(2018, 3, 1)); File.SetLastWriteTime(src, new DateTime(2018, 3, 1));
        using var s = new Spy(d); File.Move(src, s.P("old.pdf")); Check(s.Until(() => s.Found.Count == 1, 4000), "a file moved in with old dates is still new");
        s.Watch.Restart(); Thread.Sleep(700); Same(s.All, "old.pdf", "starting over does not announce it again");
    }

    static void TestWatchSaveAndRedownload()
    {
        var d = Dir("save"); foreach (var n in new[] { "doc.docx", "note.txt", "again.pdf" }) File.WriteAllText(Path.Combine(d, n), "v1");
        using var s = new Spy(d); var updated = new List<string>(); s.Watch.Updated += p => { lock (s.Found) updated.Add(Path.GetFileName(p)); };
        File.WriteAllText(s.P("~WRD0001.tmp"), "v2"); File.Move(s.P("doc.docx"), s.P("~WRL0002.tmp")); File.Move(s.P("~WRD0001.tmp"), s.P("doc.docx")); File.Delete(s.P("~WRL0002.tmp"));
        File.WriteAllText(s.P("note.new"), "v2"); File.Replace(s.P("note.new"), s.P("note.txt"), null);
        Thread.Sleep(2600); Check(s.All.Split(' ').All(x => x is "" or "note.new"), "saving a document is not an arrival: " + s.All); lock (s.Found) Check(updated.Contains("doc.docx"), "but its thumbnail is refreshed"); Same(s.Gone.Count, 0, "and it is not reported as deleted");
        lock (s.Found) s.Found.Clear(); File.WriteAllText(s.P("again.pdf.crdownload"), "v2"); File.Delete(s.P("again.pdf")); File.Move(s.P("again.pdf.crdownload"), s.P("again.pdf"));
        Check(s.Until(() => s.Found.Contains("again.pdf"), 3000), "downloading the same name again is an arrival");
    }

    static void TestWatchExplorerCopy()
    {
        using var s = new Spy(Dir("explorer")); double closed;
        using (var f = new FileStream(s.P("film.mkv"), FileMode.Create, FileAccess.Write, FileShare.None)) { f.SetLength(5_000_000); f.Flush(true); Thread.Sleep(1300); closed = s.Clock.Elapsed.TotalMilliseconds; }
        Check(s.Until(() => s.Found.Count == 1, 4000), "copied file seen"); Check(s.LastFound >= closed, "full size at once does not mean finished");
    }

    static void TestWatchNeverHangs()
    {
        var d = Dir("hang"); using var stop = new ManualResetEventSlim(); var writers = Enumerable.Range(0, 3).Select(k => Task.Factory.StartNew(() => { for (var i = 0; !stop.IsSet; i++) { var f = Path.Combine(d, k + "-" + i % 50 + ".txt"); try { File.WriteAllText(f, "x"); File.Delete(f); } catch (IOException) { } } }, TaskCreationOptions.LongRunning)).ToArray();
        var work = Task.Factory.StartNew(() => { for (var i = 0; i < 80; i++) { using var w = new FolderWatch(d); w.Found += _ => { }; w.Restart(); } }, TaskCreationOptions.LongRunning);
        var ok = work.Wait(15000); stop.Set(); Check(ok, "starting over or stopping during heavy activity never blocks");
    }

    static void TestWatchFolderSwapped()
    {
        var d = Dir("swap"); using var s = new Spy(d); Directory.Move(d, d + "-old"); Directory.CreateDirectory(d); s.Watch.Restart(onlyIfBroken: true);
        File.WriteAllText(s.P("here.txt"), "x"); Check(s.Until(() => s.Found.Count == 1, 5000), "a renamed then recreated folder is followed");
    }

    static void TestWatchBesideALog()
    {
        // A program writes in the same folder all the time, faster than we ever wait.
        var d = Dir("log"); var log = Path.Combine(d, "server.log"); File.WriteAllText(log, "x"); using var s = new Spy(d); File.WriteAllText(s.P("gone.txt"), "x"); s.Until(() => s.Found.Count == 1, 4000); using var stop = new ManualResetEventSlim();
        var writer = Task.Factory.StartNew(() => { while (!stop.Wait(60)) try { File.AppendAllText(log, "line\r\n"); } catch (IOException) { } }, TaskCreationOptions.LongRunning); Thread.Sleep(500);
        File.WriteAllText(s.P("new.pdf"), "x"); File.Delete(s.P("gone.txt")); var ok = s.Until(() => s.Found.Contains("new.pdf"), 6000); var left = s.Until(() => s.Gone.Contains("gone.txt"), 6000); stop.Set(); writer.Wait(); Check(ok, "a new file is seen beside one that is written all the time"); Check(left, "and so is a deleted one");
    }

    static void TestWatchFromTheCloud()
    {
        // Online only, or hidden, when it was first seen. Later its content comes to the disk, and the computer wakes up from sleep.
        var d = Dir("cloud"); var src = Dir("cloud-src"); void Put(string n, FileAttributes a) { var f = Path.Combine(src, n); File.WriteAllText(f, "x"); File.SetAttributes(f, a); File.Move(f, Path.Combine(d, n)); }
        using var s = new Spy(d); Put("old.png", FileAttributes.Offline); Put("hidden.png", FileAttributes.Hidden); File.WriteAllText(s.P("real.txt"), "x"); Check(s.Until(() => s.Found.Contains("real.txt"), 4000), "a real file is seen"); Thread.Sleep(700);
        foreach (var n in new[] { "old.png", "hidden.png" }) File.SetAttributes(s.P(n), FileAttributes.Normal); s.Watch.Restart(); Thread.Sleep(900); Same(s.All, "real.txt", "a file fetched from the cloud is not a new one");
    }

    static void TestWatchDeafFolder()
    {
        // Some servers open a folder and refuse to report its changes, each time they are asked.
        var f = BindingFlags.Instance | BindingFlags.NonPublic; using var s = new Spy(Dir("deaf")); object Now() => typeof(FolderWatch).GetField("watcher", f).GetValue(s.Watch); object last = null; var asked = 0;
        void Refuse(int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { var w = Now(); if (w != null && w != last) { last = w; asked++; typeof(FileSystemWatcher).GetMethod("OnError", f).Invoke(w, new object[] { new ErrorEventArgs(new System.ComponentModel.Win32Exception(1)) }); ((FileSystemWatcher)w).EnableRaisingEvents = false; } Thread.Sleep(2); } }
        Refuse(700); Check(asked <= 2, "it is not asked again and again: " + asked); File.WriteAllText(s.P("quiet.txt"), "x"); Thread.Sleep(300); Same(s.All, "", "nothing is reported"); typeof(FolderWatch).GetMethod("MakeSure", f).Invoke(s.Watch, null); Refuse(100); Check(s.Until(() => s.Found.Contains("quiet.txt"), 4000), "but the regular look finds what is new"); Check(asked <= 3, "asked once per look: " + asked);
    }

    static void TestWatchFolderComesBack()
    {
        var d = Path.Combine(Root, "usb"); using var s = new Spy(d); var reached = 0; s.Watch.Reached += () => reached++; Thread.Sleep(200); s.Watch.Restart(); Check(reached == 0 && !s.Watch.Listed, "still away"); Directory.CreateDirectory(d);
        s.Watch.Restart(); s.Watch.Restart(); Check(reached == 1 && s.Watch.Listed, "says once that it is there"); File.WriteAllText(s.P("late.txt"), "x"); Check(s.Until(() => s.Found.Count == 1, 5000), "works once the drive is back");
    }

    // ---- pictures

    static byte[] Pixels(BitmapSource s) { var c = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0); var p = new byte[c.PixelWidth * c.PixelHeight * 4]; c.CopyPixels(p, c.PixelWidth * 4, 0); return p; }

    static BitmapSource Sample(int w, int h, bool alpha)
    {
        var p = new byte[w * h * 4]; for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) { var i = (y * w + x) * 4; p[i] = (byte)(x * 7); p[i + 1] = (byte)(y * 11); p[i + 2] = (byte)(x + y); p[i + 3] = alpha && x < w / 2 ? (byte)90 : (byte)255; }
        return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, p, w * 4);
    }

    static byte[] Raw32(BitmapSource s)
    {
        int w = s.PixelWidth, h = s.PixelHeight, stride = w * 4; var px = Pixels(s); var d = new byte[40 + px.Length]; d[0] = 40; BitConverter.GetBytes(w).CopyTo(d, 4); BitConverter.GetBytes(h).CopyTo(d, 8); d[12] = 1; d[14] = 32;
        for (var y = 0; y < h; y++) Buffer.BlockCopy(px, y * stride, d, 40 + (h - 1 - y) * stride, stride); return d;
    }

    static void TestDib()
    {
        var src = Sample(31, 17, false); var plain = Dib.Encode(src); Check(plain[14] == 24 && Pixels(Dib.Decode(plain)).SequenceEqual(Pixels(src)), "the bitmap we publish gives the same pixels"); Same(Dib.Fingerprint(src), Dib.Fingerprint(Dib.Decode(plain)), "same fingerprint whatever the format"); Check(Dib.Fingerprint(src) != Dib.Fingerprint(Sample(31, 18, false)), "different picture, different fingerprint"); var dib = Raw32(src); Check(Pixels(Dib.Decode(dib)).SequenceEqual(Pixels(src)), "encode then decode gives the same pixels");
        var top = (byte[])dib.Clone(); BitConverter.GetBytes(-17).CopyTo(top, 8); var stride = 31 * 4; for (var y = 0; y < 17; y++) Buffer.BlockCopy(dib, 40 + (16 - y) * stride, top, 40 + y * stride, stride);
        Check(Pixels(Dib.Decode(top)).SequenceEqual(Pixels(src)), "top-down bitmap");
        var masks = new byte[dib.Length + 12]; Buffer.BlockCopy(dib, 0, masks, 0, 40); masks[16] = 3; new byte[] { 0, 0, 255, 0, 0, 255, 0, 0, 255, 0, 0, 0 }.CopyTo(masks, 40); Buffer.BlockCopy(dib, 40, masks, 52, dib.Length - 40);
        Check(Pixels(Dib.Decode(masks)).SequenceEqual(Pixels(src)), "bitmap with colour masks");
        var a = Sample(20, 9, true); var ad = Raw32(a); var v5 = new byte[ad.Length - 40 + 124]; Buffer.BlockCopy(ad, 0, v5, 0, 40); v5[0] = 124; v5[16] = 3; new byte[] { 0, 0, 255, 0, 0, 255, 0, 0, 255, 0, 0, 0, 0, 0, 0, 255 }.CopyTo(v5, 40); Buffer.BlockCopy(ad, 40, v5, 124, ad.Length - 40);
        Check(Pixels(Dib.Decode(v5)).SequenceEqual(Pixels(a)), "transparency kept"); var clear = (byte[])v5.Clone(); for (var i = 127; i < clear.Length; i += 4) clear[i] = 0; Check(Pixels(Dib.Decode(clear)).Where((_, i) => i % 4 == 3).All(x => x == 255), "an all-zero alpha means opaque");
        var bgr = new byte[40 + 12 * 2]; dib.Take(16).ToArray().CopyTo(bgr, 0); BitConverter.GetBytes(3).CopyTo(bgr, 4); BitConverter.GetBytes(2).CopyTo(bgr, 8); bgr[14] = 24; for (var i = 40; i < bgr.Length; i++) bgr[i] = (byte)(i * 3);
        var small = Dib.Decode(bgr); Check(small != null && small.PixelWidth == 3 && small.PixelHeight == 2, "24-bit bitmap");
        foreach (var n in new[] { 0, 39, 40, 52, 200, dib.Length - 1 }) Check(Dib.Decode(dib.Take(n).ToArray()) == null, "truncated at " + n + " is refused"); Check(Dib.Decode(null) == null, "nothing"); var good = Dib.ToPng(src); Check(Pictures.FromPng(good) != null && Pictures.FromPng(good.Concat(new byte[9]).ToArray()) != null, "PNG from the clipboard, with padding"); Check(Pictures.FromPng(good.Take(good.Length / 2).ToArray()) == null, "a PNG cut short is refused");
        var png = Dib.ToPng(a); using var m = new MemoryStream(png); Check(Pixels(BitmapFrame.Create(m, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)).SequenceEqual(Pixels(a)), "PNG keeps everything");
    }

    static void TestThumbnails()
    {
        var d = Dir("pictures"); void Png(string n, int w, int h) => File.WriteAllBytes(Path.Combine(d, n), Dib.ToPng(Sample(w, h, false)));
        Png("wide.png", 1800, 170); Png("tall.png", 300, 2400); Png("tiny.png", 12, 8); File.WriteAllText(Path.Combine(d, "broken.png"), "not a picture"); File.WriteAllText(Path.Combine(d, "note.txt"), "hello");
        var (wide, r1) = Pictures.Get(Path.Combine(d, "wide.png"), 96); Check(r1 && wide.PixelHeight == 96 && Math.Abs(wide.PixelWidth - 1016) <= 2, $"wide {wide?.PixelWidth}x{wide?.PixelHeight}");
        var (tall, r2) = Pictures.Get(Path.Combine(d, "tall.png"), 96); Check(r2 && tall.PixelWidth == 96 && tall.PixelHeight == 768, "tall"); var (tiny, r3) = Pictures.Get(Path.Combine(d, "tiny.png"), 96); Check(r3 && tiny.PixelWidth == 12, "tiny is not blown up");
        var (_, r4) = Pictures.Get(Path.Combine(d, "broken.png"), 96); Check(!r4, "a broken picture falls back to an icon"); Same(Pictures.Measure(Path.Combine(d, "broken.png")), null, "a broken picture has no size"); var (note, r5) = Pictures.Get(Path.Combine(d, "note.txt"), 96); Check(note != null && !r5, "text file gets an icon"); Check(Pictures.Get(Path.Combine(d, "gone.png"), 96).Image == null, "missing file");
        var meta = new BitmapMetadata("jpg"); meta.SetQuery("System.Photo.Orientation", (ushort)6); var e = new JpegBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(Sample(400, 200, false), null, meta, null)); var phone = Path.Combine(d, "phone.jpg"); using (var f = File.Create(phone)) e.Save(f);
        Same(Pictures.Measure(phone), (200, 400), "sideways photo measured upright"); var (up, _) = Pictures.Get(phone, 96); Check(up.PixelHeight > up.PixelWidth, "sideways photo shown upright");
        File.Delete(phone); Check(!File.Exists(phone), "the file is never locked");
    }
}
