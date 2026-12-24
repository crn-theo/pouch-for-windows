using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Pouch;

/// <summary>
/// Another program that asks for a file with the real windows of Windows: PouchTests.exe picker kind folder answer
/// The words in "kind": open, save, folder or message; many; old in front for the style before Vista; busy for a program that stops answering for a while.
/// </summary>
static class PickerHost
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Spec { public string Name, What; }
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IItem { void Bind(); void Parent(); void Name(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string s); }
    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IItems { void Bind(); void Store(); void List(); void Has(); void Count(out uint n); void At(uint i, out IItem item); }
    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDialog
    {
        [PreserveSig] int Show(IntPtr owner); void SetFileTypes(uint n, [MarshalAs(UnmanagedType.LPArray)] Spec[] s); void SetType(uint i); void GetType_(out uint i); void Advise(); void Unadvise(uint c); void SetOptions(uint o); void GetOptions(out uint o); void DefaultFolder(IItem i); void SetFolder(IItem i);
    }
    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOpen { void A(); void B(); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void J(); void K(); void L(); void M(); void N(); void O(); void P(); void Q(); void R(); void S(); void T(); void U(); void V(); void W(); void X(); void Results(out IItems all); }

    delegate IntPtr Hook(IntPtr h, uint m, IntPtr w, IntPtr l); delegate void Tick(IntPtr h, uint m, UIntPtr id, uint t);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct OFN { public int Size; public IntPtr Owner, Inst; public string Filter; public IntPtr Custom; public int MaxCustom, Index; public IntPtr File; public int MaxFile; public IntPtr Title_; public int MaxTitle; public string Dir, Title; public int Flags; public short Name, Ext; public string Default; public IntPtr Data; public Hook Hook; public string Template; public IntPtr R; public int R2, More; }
    [DllImport("comdlg32", CharSet = CharSet.Unicode)] static extern bool GetOpenFileNameW(ref OFN o); [DllImport("comdlg32", CharSet = CharSet.Unicode)] static extern bool GetSaveFileNameW(ref OFN o);
    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string path, IntPtr ctx, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IItem item);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr owner, string text, string title, uint kind); [DllImport("user32")] static extern UIntPtr SetTimer(IntPtr h, UIntPtr id, uint ms, Tick t);

    public static int Run(string kind, string folder, string answer)
    {
        new Thread(() => { Thread.Sleep(60_000); Environment.Exit(3); }) { IsBackground = true }.Start(); var once = false; Tick tick = (_, _, _, _) => { if (once) return; once = true; Thread.Sleep(3000); }; if (kind.Contains("busy")) SetTimer(IntPtr.Zero, UIntPtr.Zero, 900, tick);
        var got = Ask(kind, folder); GC.KeepAlive(tick); if (got != null) { File.WriteAllLines(answer + ".tmp", got); File.Move(answer + ".tmp", answer); } return 0;
    }

    static string[] Ask(string kind, string folder)
    {
        bool save = kind.Contains("save"), many = kind.Contains("many"); if (kind.Contains("message")) { MessageBoxW(IntPtr.Zero, "Open", "Open", 0); return null; }
        if (kind.StartsWith("old"))
        {
            // A hook, even one that does nothing, brings back the windows of before Vista.
            const int max = 60000; var o = new OFN { Size = Marshal.SizeOf<OFN>(), Filter = "All\0*.*\0\0", Index = 1, File = Marshal.AllocHGlobal(max * 2), MaxFile = max, Dir = folder, Flags = 0x2080024 | (many ? 0x200 : 0), Hook = (_, _, _, _) => IntPtr.Zero }; Marshal.Copy(new byte[max * 2], 0, o.File, max * 2);
            if (!(save ? GetSaveFileNameW(ref o) : GetOpenFileNameW(ref o))) return null; var parts = Marshal.PtrToStringUni(o.File, max).Split('\0').TakeWhile(p => p.Length > 0).ToArray(); return parts.Length == 1 ? parts : parts.Skip(1).Select(p => Path.Combine(parts[0], p)).ToArray();
        }
        var d = (IDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(save ? "C0B4E2F3-BA21-4773-8DBA-335EC946EB8B" : "DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7"))); d.GetOptions(out var how); d.SetOptions(how | 0x2000040 | (kind.Contains("folder") ? 0x20u : 0) | (many ? 0x200u : 0));
        SHCreateItemFromParsingName(folder, IntPtr.Zero, typeof(IItem).GUID, out var at); d.SetFolder(at); if (!kind.Contains("folder")) d.SetFileTypes(1, new[] { new Spec { Name = "Text", What = "*.txt" } });
        if (d.Show(IntPtr.Zero) != 0 || !kind.Contains("open")) return null; ((IOpen)d).Results(out var all); all.Count(out var n); return Enumerable.Range(0, (int)n).Select(i => { all.At((uint)i, out var item); item.Name(0x80058000, out var s); return s; }).ToArray();
    }
}

static partial class Hands
{
    /// <summary>One window of another program, that asks for a file.</summary>
    sealed class Asking : IDisposable
    {
        readonly Process p; readonly string answer; public readonly IntPtr Window;
        public Asking(string kind, string folder)
        {
            answer = Path.Combine(Tests.Dir("answers"), Guid.NewGuid() + ".txt"); p = Process.Start(new ProcessStartInfo(typeof(Hands).Assembly.Location, $"picker {kind} \"{folder}\" \"{answer}\"") { UseShellExecute = false }); IntPtr at = default;
            Check(Until(() => { Native.EnumWindows((h, _) => { if (Native.ProcessOf(h) == p.Id && Native.ClassOf(h) == "#32770" && Native.IsWindowVisible(h)) at = h; return at == IntPtr.Zero; }, IntPtr.Zero); return at != IntPtr.Zero; }, 15000), "the window is there: " + kind); Window = at;
        }
        public IntPtr Box => Native.FindWindowExW(Native.FindWindowExW(Native.GetDlgItem(Window, 1148), IntPtr.Zero, "ComboBox", null), IntPtr.Zero, "Edit", null);
        public int Limit { get { Native.SendMessageTimeoutW(Box, 0xD5, IntPtr.Zero, IntPtr.Zero, 2, 3000, out var n); return n.ToInt32(); } }
        /// <summary>What Ctrl+V and then the button Open would do: this desktop has no keyboard.</summary>
        public string[] Answer(string text)
        {
            Native.SendMessageTimeoutW(Box, Native.WM_SETTEXT, IntPtr.Zero, text, 2, 3000, out _); Native.PostMessageW(Window, Native.WM_COMMAND, new IntPtr(1), Native.GetDlgItem(Window, 1)); Until(() => File.Exists(answer), 8000); return File.Exists(answer) ? File.ReadAllLines(answer) : new string[0];
        }
        public bool Open => !p.HasExited && Native.IsWindowVisible(Window) && !File.Exists(answer);
        public IntPtr Focus { get { var g = new GUI(); g.Size = Marshal.SizeOf(g); return GetGUIThreadInfo(Native.GetWindowThreadProcessId(Window, out _), ref g) ? g.Focus : IntPtr.Zero; } }
        public void Dispose() { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } p.Dispose(); }
    }

    static bool WordsAlone => clip.Has(Formats.Text) && !clip.Has(Formats.Files) && !clip.Has(Formats.Png) && !clip.Has(Formats.Dib) && !clip.Has(Formats.Effect);
    static bool AllBut => clip.Has(Formats.Files) && clip.Has(Formats.Png) && !clip.Has(Formats.Text);
    static string Now => string.Join(" ", new[] { ("text", Formats.Text), ("files", Formats.Files), ("png", Formats.Png), ("dib", Formats.Dib) }.Where(f => clip.Has(f.Item2)).Select(f => f.Item1)) + " " + TextIn(clip);
    static TerminalPaste PasteOf(Core c) => (TerminalPaste)typeof(Core).GetField("terminal", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(c);

    /// <summary>A screenshot, then a window that asks for a file, then something else. Pouch is only told by Windows that they come to the front.</summary>
    static void TestPickerAfterShot()
    {
        var c = Make("ask é & co"); var folder = Of(c, "inbox"); var x = Shot(Pic(61)); clip.With(Formats.Png, x.Png); Task.Run(() => Call(c, "OnPicture", x)).Wait(3000); Check(Until(() => c.Store.Items.Count == 1, 2000), "captured"); Pump(300); x.Sequence = clip.Sequence; var shot = c.Store.Latest.Path;
        Check(clip.Has(Formats.Png) && !clip.Has(Formats.Text) && !clip.Has(Formats.Files), "before: the picture and nothing else: " + Now);
        using (var no = new Asking("save", folder)) { Pump(900); Check(!Picker.Is(no.Window) && !Picker.MayBecome(no.Window) && !clip.Has(Formats.Text) && !clip.Has(Formats.Files), "a Save window changes nothing: " + Now); }
        using (var ask = new Asking("open", folder)) { Check(Until(() => WordsAlone, 4000) && TextIn(clip) == "\"" + shot + "\"", "an Open window gets the path, and nothing but words: " + Now); Check(clip.Has(Formats.NoMonitor) && clip.Has(Formats.Marker), "silently"); Check(ask.Limit == 259, "its box is left as it is"); Pump(300); Check(WordsAlone, "for as long as it is in front: " + Now); Check(ask.Answer(TextIn(clip)).SequenceEqual(new[] { shot }), "and it takes that path, whatever the filter"); }
        using (var box = new Asking("message", folder)) Check(Until(() => AllBut, 3000) && ClipRules.Paths(clip.Data[Formats.Files]).Single() == shot && clip.Data[Formats.Png].SequenceEqual(x.Png), "a message comes next: picture and file are back: " + Now);
        foreach (var kind in new[] { "folder", "old-save" }) using (var no = new Asking(kind, folder)) { Pump(900); Check(!Picker.Is(no.Window) && AllBut, kind + " keeps picture and file: " + Now); }
        using (var ask = new Asking("old-open", folder)) { Check(Until(() => WordsAlone, 4000), "an Open window of the old style too: " + Now); Check(ask.Answer(TextIn(clip)).SequenceEqual(new[] { shot }), "takes the path as well"); }
        c.Settings.TerminalPaste = false; clip.Data.Clear(); clip.With(Formats.Png, x.Png); x.Sequence = clip.Sequence; PasteOf(c).Remember(x, shot); using (new Asking("open", folder)) { Pump(900); Check(!clip.Has(Formats.Text), "nothing when the switch is off: " + Now); }
    }

    /// <summary>Many paths, and long ones: the box cuts at 259 letters unless it is asked not to.</summary>
    static void TestPickerManyFiles()
    {
        var c = Make("ask many", files: 14); var folder = Of(c, "inbox"); var odd = new[] { "a & b [1], 100% #é.txt", "one;two.txt", "日本語 🙂.txt" }; foreach (var n in odd) File.WriteAllText(Path.Combine(folder, n), "x"); Check(Until(() => c.Store.Items.Count == 17, 5000), "all there");
        var all = c.Store.Items.ToList(); var paths = all.Select(i => i.Path).OrderBy(p => p).ToArray(); var chat = new RawWindow("SomeChat", IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_TOOLWINDOW, (_, _, _) => null);
        foreach (var kind in new[] { "open-many", "old-open-many" })
        {
            var done = false; c.Copy(all, (_, ok) => done = ok); Check(Until(() => done, 2000) && clip.Has(Formats.Files) && !clip.Has(Formats.Text), "copied as files: " + Now);
            using var ask = new Asking(kind, folder); Check(Until(() => WordsAlone, 4000), kind + " gets words"); var text = TextIn(clip); Check(text == PathText.ForPicker(all.Select(i => i.Path)) && text.Length > 1000, $"every path in quotes ({text?.Length} letters)"); Check(Until(() => ask.Limit >= text.Length, 2000), $"and there is room for them ({ask.Limit})");
            var got = ask.Answer(text).OrderBy(p => p).ToArray(); Check(got.SequenceEqual(paths), $"{kind} opens all {paths.Length} of them, odd names too: {got.Length}"); PasteOf(c).OnForeground(chat.Handle); Check(Until(() => clip.Has(Formats.Files) && !clip.Has(Formats.Text), 2000), "then files again");
        }
        chat.Destroy();
        // Longer than what Windows used to allow. The answer may come back with short names, but it is the same file.
        var deep = Path.Combine(folder, new string('a', 90) + " é", new string('b', 90), new string('c', 60)); Directory.CreateDirectory(@"\\?\" + deep); var far = Path.Combine(deep, "far & long.txt"); File.WriteAllText(@"\\?\" + far, "here"); Check(far.Length > 260, "a long path: " + far.Length);
        using (var ask = new Asking("open", folder)) { Check(TerminalPaste.Of(ask.Window, new[] { far }) == TerminalPaste.Kind.Picker && Until(() => ask.Limit > far.Length + 2, 2000), "room for it"); var got = ask.Answer(PathText.ForPicker(new[] { far })); Check(got.Length == 1 && File.ReadAllText(@"\\?\" + got[0]) == "here", "and it is found: " + string.Join("|", got)); }
        Directory.Delete(@"\\?\" + Path.Combine(folder, new string('a', 90) + " é"), true);
    }

    /// <summary>Enter in the panel, opened over such a window. There is no keyboard here: up to the keys, not the keys themselves.</summary>
    static void TestPickerEnter()
    {
        var c = Make("ask enter", s => { s.TerminalPaste = false; s.PathStyle = PathStyle.Wsl; }, files: 4); var folder = Of(c, "inbox"); object Before() => typeof(Core).GetField("previous", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(c); var chat = new RawWindow("SomeChat", IntPtr.Zero, Native.WS_POPUP, Native.WS_EX_TOOLWINDOW, (_, _, _) => null);
        using (var ask = new Asking("open", folder))
        {
            Check(Until(() => (IntPtr)Before() == ask.Window, 3000), "Pouch knows where the user was"); var p = Open(c); var first = p.Wall.Items[0].Path; Key_(p, Key.Enter); Check(Until(() => WordsAlone, 2500) && TextIn(clip) == "\"" + first + "\"", "Enter gives the path, even with the switch off and another style of path: " + Now); Pump(1200); Check(ask.Open && WordsAlone, "and never presses Open: " + Now);
            // Someone who clicked in the list of files: the keyboard goes back to the name.
            var list = Native.GetDlgItem(ask.Window, 1); Native.SendMessageTimeoutW(ask.Box, Native.WM_SETTEXT, IntPtr.Zero, "old", 2, 3000, out _); Native.PostMessageW(ask.Window, 0x28, list, new IntPtr(1)); Check(Until(() => ask.Focus == list, 2000), "the keyboard is elsewhere"); Picker.Aim(ask.Window); Check(Until(() => ask.Focus == ask.Box, 2000), "it goes to the box for the name"); Check(Until(() => { Native.SendMessageTimeoutW(ask.Box, 0xB0, IntPtr.Zero, IntPtr.Zero, 2, 3000, out var sel); return sel.ToInt64() == 3 << 16; }, 2000), "where the path will replace what was written");
            c.Settings.TerminalPaste = true; PasteOf(c).OnForeground(ask.Window); Pump(200); Check(WordsAlone, "coming back to it changes nothing"); PasteOf(c).OnForeground(chat.Handle); Check(Until(() => AllBut, 2000) && ClipRules.Paths(clip.Data[Formats.Files]).Single() == first, "elsewhere, picture and file are back: " + Now);
        }
        using (var ask = new Asking("save", folder)) { Check(Until(() => (IntPtr)Before() == ask.Window, 3000), "over a Save window"); var p = Open(c); Key_(p, Key.Enter); Check(Until(() => clip.Has(Formats.Files), 2500) && !clip.Has(Formats.Text), "Enter copies the file, as ever: " + Now); }
        chat.Destroy();
    }

    /// <summary>The program that asks has stopped answering: Pouch must not wait for it.</summary>
    static void TestPickerBusy()
    {
        using var ask = new Asking("open-many-busy", Tests.Dir("ask busy")); Check(Until(() => Native.SendMessageTimeoutW(ask.Window, 0, IntPtr.Zero, IntPtr.Zero, 0, 300, out _) == IntPtr.Zero, 5000), "it does not answer"); var paths = Enumerable.Range(0, 20).Select(i => $@"C:\some folder\file number {i}.png").ToArray();
        var clock = Stopwatch.StartNew(); var kind = TerminalPaste.Of(ask.Window, paths); Picker.Aim(ask.Window); var took = clock.ElapsedMilliseconds; var still = Native.SendMessageTimeoutW(ask.Window, 0, IntPtr.Zero, IntPtr.Zero, 0, 300, out _) == IntPtr.Zero; Check(kind == TerminalPaste.Kind.Picker && still && took < 1000, $"recognised all the same, at once ({took} ms, still busy: {still})"); Check(Until(() => ask.Limit >= 32767, 6000), "and it hears of it later");
    }
}
