using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>Files that change, folders that are away, servers that keep us waiting, and what Windows starts at login.</summary>
static partial class Hands
{
    /// <summary>The two lists of Windows, in memory.</summary>
    sealed class NoLogin : LoginList
    {
        public readonly Dictionary<string, object> Lists = new();
        protected override object this[string list] { get => Lists.TryGetValue(list, out var v) ? v : null; set { if (value == null) Lists.Remove(list); else Lists[list] = value; } }
        public object Choice { get => Lists.FirstOrDefault(l => l.Key.Contains("StartupApproved")).Value; set => Lists[@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"] = value; }
    }

    /// <summary>A path that starts like the one of a server, on this disk.</summary>
    static string Far(string path) => @"\\?\" + path;
    static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(o);

    static void TestLogin()
    {
        var c = Make("login"); var w = (NoLogin)Core.Login; Check(!c.StartsWithWindows, "not in the list of Windows"); c.StartsWithWindows = true; Check(c.StartsWithWindows && w.Command.Trim('"') == typeof(Core).Assembly.Location, "in the list");
        w.Choice = new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }; Check(!c.StartsWithWindows, "turned off in Task Manager: the switch says so"); w.Command = "\"C:\\old place\\Pouch.exe\""; typeof(Core).GetMethod("FollowTheProgram", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null); Check(w.Command.Trim('"') == typeof(Core).Assembly.Location && !c.StartsWithWindows, "a program that moved is followed, and stays off");
        c.StartsWithWindows = true; Check(c.StartsWithWindows && w.Choice == null, "and the switch turns it on again"); w.Choice = new byte[] { 2, 0, 0, 0 }; Check(c.StartsWithWindows, "on, as Task Manager writes it"); c.StartsWithWindows = false; Check(!c.StartsWithWindows && w.Command == null, "off");
        typeof(Core).GetMethod("FollowTheProgram", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null); Check(w.Command == null, "following the program does not turn it on");
    }

    static void TestSameNameNewContent()
    {
        var c = Make("again"); var d = Path.Combine(Path.GetDirectoryName(Of(c, "x")), "elsewhere"); Directory.CreateDirectory(d); string chart = Path.Combine(d, "chart.png"), note = Path.Combine(d, "note.txt"); File.WriteAllBytes(chart, Dib.ToPng(Pic(1))); File.WriteAllText(note, "first");
        c.TakeIn(new[] { note, chart }); var i = c.Store.Find(chart); var n = c.Store.Find(note); i.NeedThumb(); n.NeedSheet(); Check(Until(() => i.Thumb != null && n.Sheet != null, 4000) && i.PixelWide == 320 && n.Sheet.Lines[0].Text == "first", "both are read"); var was = i.Thumb; n.Says("first");
        File.WriteAllBytes(chart, Dib.ToPng(Pic(2, 500, 100))); File.WriteAllText(note, "second one"); c.TakeIn(new[] { note, chart }); Check(c.Store.Items.Count == 2, "the same two files"); Check(Until(() => i.PixelWide == 500 && i.Thumb != was, 4000), "the picture is the new one: " + i.PixelWide); Check(Until(() => n.Sheet?.Lines[0].Text == "second one", 4000), "and so are the first lines"); Check(n.Inside != "first" && n.Size == 10, "what it says, and its size");
    }

    static void TestDriveComesBack()
    {
        // The list names a picture and a note that cannot be read yet.
        var c = Make("back"); string pic = Path.Combine(Of(c, "inbox"), "..", "later.png"), note = Path.Combine(Of(c, "inbox"), "..", "later.txt"); pic = Path.GetFullPath(pic); note = Path.GetFullPath(note);
        c.Store.Add(new[] { (pic, ItemKind.File, DateTime.UtcNow), (note, ItemKind.File, DateTime.UtcNow) }, false); var i = c.Store.Find(pic); var n = c.Store.Find(note); i.Sized(640, 400); i.NeedThumb(); n.NeedThumb(); n.NeedSheet(); Until(() => !i.Waiting && Field<bool>(n, "answered"), 3000); Pump(150);
        Check(i.Thumb == null && i.PixelWide == 640, "nothing to show, but its size is not forgotten: " + i.PixelWide); File.WriteAllBytes(pic, Dib.ToPng(Pic(3))); File.WriteAllText(note, "hello"); c.CheckMissing();
        Check(Until(() => i.Thumb != null && i.PixelWide == 320, 4000), "the picture comes once its drive is back"); Check(Until(() => n.Sheet != null, 4000), "and the first lines"); Check(i.Size > 0 && i.Available, "and the size");
    }

    static void TestServerFiles()
    {
        var c = Make("server"); var d = Path.Combine(Path.GetDirectoryName(Of(c, "x")), "share"); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "a.txt"), "12345"); var far = Far(Path.Combine(d, "a.txt")); Check(Files.IsRemote(far) && File.Exists(far), "stands for a file on a server");
        c.TakeIn(new[] { far }); var i = c.Store.Latest; Check(i.Path == far && i.Size == 0, "is not looked at right away"); Check(Until(() => i.Size == 5, 3000), "but a moment later"); File.WriteAllText(far, "1234567"); c.TakeIn(new[] { far }); Check(i.Size == 0 && Until(() => i.Size == 7, 3000), "each time it comes");
        // Asked while an answer is awaited: once more afterwards.
        File.WriteAllText(Path.Combine(d, "b.txt"), "123"); c.CheckMissing(); c.TakeIn(new[] { Far(Path.Combine(d, "b.txt")) }); Check(Until(() => c.Store.Latest.Size == 3, 3000), "nobody is forgotten");
        // A drag only starts while the button is held.
        var held = true; var was = Core.Held; Core.Held = () => held; try { var names = typeof(Core).GetMethod("NamesOf", BindingFlags.Static | BindingFlags.NonPublic); Check(names.Invoke(null, new object[] { new[] { far } }) != null, "a file on a server can be dragged"); held = false; Check(names.Invoke(null, new object[] { new[] { far } }) == null, "unless the hand let go meanwhile"); } finally { Core.Held = was; }
    }

    static void TestOwnCopies()
    {
        var c = Make("own", files: 2); var inbox = Of(c, "inbox"); var from = c.Store.Items.First(i => i.Extension == "pdf").Path; Call(c, "NoteDrag", (object)new[] { from }); Pump(100); var name = Path.GetFileNameWithoutExtension(from);
        File.Copy(from, Path.Combine(inbox, name + " - Copy.pdf")); File.WriteAllText(Path.Combine(inbox, name + " - other.pdf"), "something else"); Check(Until(() => c.Store.Items.Count == 3, 4000) && c.Store.Latest.FileName.EndsWith("other.pdf"), "another file with a name like it comes in"); Pump(700); Check(c.Store.Items.Count == 3, "the copy that was just dragged out does not");
    }

    static void TestTemporaryCopy()
    {
        var c = Make("brief"); Pump(3100); var d = Path.Combine(Path.GetDirectoryName(Of(c, "x")), "7zE1"); Directory.CreateDirectory(d); string gone = Path.Combine(d, "gone.txt"), stays = Path.Combine(d, "stays.txt"); File.WriteAllText(gone, "x"); File.WriteAllText(stays, "x"); c.TakeIn(new[] { gone, stays }); File.Delete(gone);
        Check(c.Store.Items.Count == 2 && Until(() => c.Store.Items.Count == 1, 5000) && c.Store.Latest.Path == stays, "a copy that an archive program takes back leaves the list by itself");
    }

    static void TestFolderReachedLate()
    {
        // Files came overnight, and the folder answers only a while after the start.
        var c = Make("overnight"); var root = Path.GetDirectoryName(Of(c, "x")); string nas = Path.Combine(root, "nas"), data = Path.Combine(root, "data"); c.Settings.ExtraFolders = nas; c.Settings.Save(Path.Combine(data, "settings.ini")); c.Dispose(); cores.Clear(); Pump(30);
        File.WriteAllText(Path.Combine(data, "items.tsv"), "#pouch\t" + DateTime.UtcNow.AddHours(-9).Ticks + "\tdeep\r\n"); var late = new Core(data, "Pouch test overnight 2"); late.Start(); cores.Add(late); Pump(500); late.Store.Save(); Check(late.Store.Items.Count == 0, "out of reach");
        Directory.CreateDirectory(nas); void Came(string n, int hours) { var f = Path.Combine(nas, n); File.WriteAllText(f, "x"); File.SetCreationTimeUtc(f, DateTime.UtcNow.AddHours(-hours)); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddHours(-hours)); } Came("night.pdf", 4); Came("older.pdf", 30); Call(late, "WakeUp");
        Check(Until(() => late.Store.Items.Count > 0, 4000), "what came meanwhile is there once the folder is"); Pump(700); Check(late.Store.Items.Count == 1 && late.Store.Latest.FileName == "night.pdf", "and nothing older: " + late.Store.Items.Count); Check(late.Floats.Count == 0, "without a card for each");
        late.Store.Remove(late.Store.Items.ToList()); Call(late, "WakeUp"); Pump(700); Check(late.Store.Items.Count == 0, "what is removed then stays out"); File.WriteAllText(Path.Combine(nas, "fresh.pdf"), "x"); Check(Until(() => late.Store.Items.Count == 1, 4000), "and a new one comes in as usual");
    }

    static void TestShotsFolderSilent()
    {
        // The folder for screenshots is on a server that does not answer.
        string usual = Core.DefaultShots; var make = Core.MakeFolder; var wait = Core.Patience; using var answers = new ManualResetEventSlim(); var asked = 0; var c = Make("silent"); var root = Path.GetDirectoryName(Of(c, "x")); var home = Path.Combine(root, "home"); var log = Log.Target;
        try
        {
            Core.DefaultShots = home; Core.Patience = 1500; Core.MakeFolder = _ => { Interlocked.Increment(ref asked); answers.Wait(8000); }; c.Settings.ScreenshotFolder = Far(Path.Combine(root, "nas")); var hub = Field<ClipboardHub>(c, "hub"); var thread = Field<MessageThread>(hub, "thread");
            void Copied(int seed) { using var seen = new ManualResetEventSlim(); thread.Post(() => { clip.Data = new() { [Formats.Png] = Dib.ToPng(Pic(seed)) }; clip.Sequence++; Call(hub, "Changed"); seen.Set(); }); Check(seen.Wait(1200), "the clipboard does not wait for the server"); }
            Copied(80); Copied(81); uint put = 0; hub.Put(() => Formats.ForText("x"), null, n => put = n); Check(Until(() => put != 0, 1200), "one can copy meanwhile"); Check(!Directory.Exists(home), "while the first one is still being saved");
            Check(Until(() => c.Store.Items.Count == 2, 6000) && Directory.GetFiles(home).Length == 2, "both end up in the usual place"); Check(asked == 1, "and the server was asked only once: " + asked); Check(Pictures.Bytes(c.Store.Items[1].Path).SequenceEqual(Dib.ToPng(Pic(80))), "in the order they were taken");
        }
        finally { answers.Set(); c.Dispose(); Core.DefaultShots = usual; Core.MakeFolder = make; Core.Patience = wait; File.Delete(log); }
    }

    static void TestShotFromHistory()
    {
        var c = Make("history"); string[] Ours() => Directory.GetFiles(Of(c, "shots")); void Copied(BitmapSource s) { var x = Shot(s); Task.Run(() => Call(c, "OnPicture", x)).Wait(3000); Pump(60); }
        void Later() { foreach (var s in ((System.Collections.IDictionary)Field<object>(c, "shots")).Values) s.GetType().GetField("At").SetValue(s, DateTime.UtcNow.AddHours(-3)); }
        Copied(Pic(90)); Copied(Pic(91)); Check(Ours().Length == 2, "two screenshots"); var first = c.Store.Items[1].Path; Later(); Copied(Pic(90)); Check(Ours().Length == 2 && c.Store.Items.Count == 2 && c.Store.Latest.Path == first, "one of this morning, picked again in the history of Windows, is not a new one");
        var named = Path.Combine(Of(c, "shots"), "login bug.png"); File.Move(first, named); Check(Until(() => c.Store.Latest.Path == named, 4000) && c.Store.Latest.Title == "login bug", "it has a name now"); Later(); Pump(100); Copied(Pic(90)); Check(Ours().Length == 2 && c.Store.Latest.Path == named, "and is still recognised");
        File.WriteAllBytes(named, Dib.ToPng(Pic(92))); File.SetLastWriteTimeUtc(named, DateTime.UtcNow.AddMinutes(-5)); Later(); Copied(Pic(90)); Check(Ours().Length == 3, "unless the user drew on the file: then the untouched one is kept beside it");
        for (var n = 0; n < 3; n++) { var all = Field<object>(c, "shots"); var add = all.GetType().GetProperty("Item"); var one = ((System.Collections.IDictionary)all).Values.Cast<object>().First(); for (var k = 0; k < 300; k++) add.SetValue(all, one, new object[] { n + "-" + k }); Copied(Pic(93 + n)); } Check(((System.Collections.IDictionary)Field<object>(c, "shots")).Count <= 501, "and only the last few hundred are remembered");
    }
}
