using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pouch;

/// <summary>The setup page, as someone meets it who has just started Pouch for the first time.</summary>
static partial class Hands
{
    static SetupWindow Setup() => Application.Current.Windows.OfType<SetupWindow>().SingleOrDefault();
    static void Type(SetupWindow w, Key k) { var on = Keyboard.FocusedElement as UIElement; if (on == null || !w.IsAncestorOf(on)) on = w.Page; on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), Environment.TickCount, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); }
    /// <summary>What can be pressed on the page right now, by its name.</summary>
    static ButtonBase On(SetupWindow w, string name) => Tree(w.Page).OfType<ButtonBase>().FirstOrDefault(b => b.IsEnabled && b.IsVisible && (AutomationProperties.GetName(b).Split(',')[0] == name || b.Content as string == name));
    static void Flip(SetupWindow w, string name) { var b = On(w, name); Check(b != null, "there is " + name); if (b is ToggleButton t) t.IsChecked = b is RadioButton || t.IsChecked != true; if (b != null) Click(b); }
    static string[] Written(Core c) => Directory.GetFiles(Path.GetDirectoryName(Log.Target)).Select(Path.GetFileName).ToArray();

    /// <summary>A Pouch nobody has set up yet. Its folder is empty, and some files wait in the one of the downloads.</summary>
    static Core Fresh(string name, int files = 0)
    {
        var c = Make(name, s => { s.FirstRun = true; s.Hotkey = ""; }); foreach (var f in Written(c)) File.Delete(Path.Combine(Path.GetDirectoryName(Log.Target), f));
        for (var i = 0; i < files; i++) File.WriteAllText(Path.Combine(Of(c, "inbox"), $"file-{i}.pdf"), "x" + i); File.WriteAllBytes(Path.Combine(Of(c, "windows"), "seen.png"), Dib.ToPng(Pic(3))); Check(Until(() => Setup() is { IsVisible: true }, 4000), name + ": the page comes by itself"); Check(Until(() => !Cloaked(Setup()), 2500), "and is there"); return c;
    }
    static bool Finished(Core c) => Until(() => Setup() == null, 5000) && !c.Settings.FirstRun;
    static bool Saved(Core c) => Until(() => Written(c).Contains("settings.ini"), 3000);

    static void TestSetupWithEnterAlone()
    {
        var c = Fresh("enter", 2); var w = Setup(); var login = (NoLogin)Core.Login; Check(w.Title == "Set up Pouch" && w.ShowInTaskbar && !w.Topmost && !w.AllowsTransparency, "an ordinary window, with a name");
        var ex = Native.GetWindowLongPtr(w.Handle, Native.GWL_EXSTYLE).ToInt64(); Check((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST)) == 0 && (ex & 0x40000) != 0, "among those of Alt+Tab and of the taskbar"); Native.GetWindowRect(w.Handle, out var r); var work = c.Home.Screen.Work; Check(r.ToString() == work.ToString(), $"all of the screen but the taskbar: {r}, {work}");
        Pump(1500); Check(c.Store.Items.Count == 0 && Written(c).Length == 0 && login.Lists.Count == 0, "before Start nothing is looked at, nothing is written: " + string.Join(",", Written(c)));
        Check(w.Page.At == 0, "the first question"); Type(w, Key.Enter); Pump(500); Check(w.Page.At == 1, "Enter, the second one"); Type(w, Key.Enter); Pump(500); Check(w.Page.At == 2, "Enter, the third one"); Check(Written(c).Length == 0 && c.Settings.FirstRun, "still nothing written"); Type(w, Key.Enter); Check(Finished(c), "Enter, and it is done");
        var s = c.Settings; var usual = new Settings(); Check(s.WatchScreenshots && s.WatchDownloads && s.FloatScreenshots && s.FloatFiles && s.FloatCorner == usual.FloatCorner && s.ExtraFolders == "" && s.TerminalPaste && s.Hover == usual.Hover && s.FloatSeconds == 2, "with the usual choices"); Check(login.Command != null, "and at the next login too, as the page said");
        Check(Until(() => c.Store.Items.Count == 3, 3000), "only then it finds what is already there: " + c.Store.Items.Count); Check(Until(() => Shown(c) == c.Store.Latest && !Empty(c), 2000), "the latest is in the pocket"); Check(Saved(c), "and everything is saved"); c.OpenPanel(false); Check(c.Panel.IsOpen, "from now on the panel opens"); c.Panel.Dismiss(); Until(() => !c.Panel.IsVisible, 1500);
    }

    static void TestSetupChoices()
    {
        var c = Fresh("choices", 2); var w = Setup(); var picked = new Queue<string>(); var was = SetupWindow.Ask; SetupWindow.Ask = _ => picked.Count > 0 ? picked.Dequeue() : null; string F(string n) { var d = Path.Combine(Of(c, "more"), n); Directory.CreateDirectory(d); return d; }
        try
        {
            Flip(w, "Downloads"); Flip(w, "Another folder"); Check(On(w, "Another folder") != null, "a dialog closed without an answer changes nothing"); foreach (var n in new[] { "Scans", "Notes", "Plans", "Notes" }) { picked.Enqueue(F(n)); Flip(w, "Another folder"); Pump(60); } Check(Tree(w.Page).OfType<TextBlock>().Any(t => t.Text == "+1"), "three folders, two tiles and the number of the others"); Flip(w, "Stop watching Notes"); Pump(60); Check(On(w, "Stop watching Scans") != null && On(w, "Stop watching Plans") != null, "one goes, the one that was hidden takes its place");
            File.WriteAllText(Path.Combine(F("Scans"), "page.txt"), "x"); Flip(w, "Continue"); Pump(400);
            foreach (var (name, want) in new[] { ("Bottom left", FloatCorner.BottomLeft), ("Top right", FloatCorner.TopRight), ("Bottom right", FloatCorner.BottomRight) }) { Flip(w, name); Pump(30); Check(Says_(w, name), "it says where: " + name); }
            Type(w, Key.Left); Check(Says_(w, "Above the pocket"), "the arrows do it too"); Type(w, Key.Left); Type(w, Key.Left); Check(Says_(w, "Bottom left"), "and stop at the edge"); Type(w, Key.Up); Check(Says_(w, "Top right"), "up"); Type(w, Key.Down); Check(Says_(w, "Bottom right"), "and down"); Type(w, Key.Left); Type(w, Key.Left); On(w, "Bottom left").Focus(); Type(w, Key.Right); Check(On(w, "Above the pocket").IsKeyboardFocused, "the ring goes along"); Type(w, Key.Left);
            Flip(w, "Don’t show them"); Check(On(w, "Show them") != null && On(w, "Bottom left") is RadioButton { IsChecked: false }, "or nowhere"); Type(w, Key.Escape); Pump(400); Check(w.Page.At == 0 && On(w, "Downloads") is ToggleButton { IsChecked: false } && On(w, "Stop watching Plans") != null, "Esc goes back, and what was answered is still there"); Flip(w, "Step 3 of 3"); Pump(400); Check(w.Page.At == 2, "the dots go anywhere"); Flip(w, "Open at login"); Check(c.Settings.WatchDownloads && c.Settings.ExtraFolders == "" && Written(c).Length == 0, "nobody has heard of it yet"); Flip(w, "Start"); Check(Finished(c), "done");
            var s = c.Settings; Check(s.WatchScreenshots && !s.WatchDownloads, "no downloads"); Check(s.ExtraFolders == F("Scans") + "|" + F("Plans"), "two more folders: " + s.ExtraFolders); Check(!s.FloatScreenshots && !s.FloatFiles && s.FloatCorner == FloatCorner.BottomLeft, "nothing is shown, and the place is remembered"); Check(((NoLogin)Core.Login).Lists.Count == 0, "not at login"); Check(Until(() => c.Store.Items.Count == 2, 3000) && c.Store.Items.All(i => i.FileName is "page.txt" or "seen.png"), "only what was asked for is in the pocket: " + string.Join(", ", c.Store.Items.Select(i => i.FileName)));
            // Once more, later.
            Saved(c); s.FloatScreenshots = true; login().Command = "x"; c.ShowSettings(); Pump(300); var o = Application.Current.Windows.OfType<SettingsWindow>().Single(); o.Turn(true); Pump(60); Click(Called<Button>(o, "Set up again")); Check(Until(() => Setup() != null, 2000), "Settings opens it again"); w = Setup(); Until(() => !Cloaked(w), 2000);
            Check(On(w, "Downloads") is ToggleButton { IsChecked: false } && On(w, "Stop watching Scans") != null, "with the present choices"); Flip(w, "Screenshots"); Type(w, Key.Escape); Check(Until(() => Setup() == null, 2000) && s.WatchScreenshots, "Esc changes nothing"); c.ShowSetup(); w = Setup(); Until(() => !Cloaked(w), 2000); Flip(w, "Downloads"); Flip(w, "Step 3 of 3"); Pump(300); Check(On(w, "Open at login") is CheckBox { IsChecked: true }, "it knows that it opens at login"); Flip(w, "Open at login"); Flip(w, "Done"); Check(Finished(c), "done again");
            Check(s.WatchDownloads && s.FloatScreenshots && !s.FloatFiles && s.FloatCorner == FloatCorner.BottomLeft && s.ExtraFolderList.Count() == 2 && login().Command == null, "what was changed is, what was not is not"); NoLogin login() => (NoLogin)Core.Login;
        }
        finally { SetupWindow.Ask = was; }
    }
    static bool Says_(SetupWindow w, string text) => Tree(w.Page).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == text);

    static void TestSetupNotNow()
    {
        var c = Fresh("later", 1); var w = Setup(); Flip(w, "Downloads"); Type(w, Key.Escape); Check(Until(() => Setup() == null, 2000), "Esc closes it"); Pump(900); Check(c.Settings.FirstRun && c.Settings.WatchDownloads && Written(c).Length == 0 && c.Store.Items.Count == 0, "without deciding anything"); Check(Told(c) == "Click me to go on", "and the pocket says how to come back: " + Told(c)); c.TakeIn(new[] { Path.Combine(Of(c, "inbox"), "file-0.pdf") }); Check(Told(c) == "Finish the setup first", "or why what is dropped on it does not show: " + Told(c));
        void Over(uint m) => Call(c, "OnChipMouse", c.Main, m); Over(Native.WM_LBUTTONUP); Check(Until(() => Setup() is { IsVisible: true }, 1500) && !c.Panel.IsOpen, "a press on the pocket brings it back"); w = Setup(); Until(() => !Cloaked(w), 2000); c.OpenPanel(true, true); Check(Setup() == w && !c.Panel.IsOpen, "the shortcut too, and there is only one"); c.ShowSettings(); Check(!Application.Current.Windows.OfType<SettingsWindow>().Any(), "Settings waits for it");
        Flip(w, "Not now"); Check(Until(() => Setup() == null, 2000), "Not now closes it"); c.OpenPanel(true); w = Setup(); w.Close(); Pump(200); Check(Setup() == null && c.Settings.FirstRun, "closed before it was even seen"); Over(Native.WM_LBUTTONUP); Until(() => Setup() is { } x && !Cloaked(x), 2500); Look.Still = true; try { Type(Setup(), Key.Enter); Type(Setup(), Key.Enter); Type(Setup(), Key.Enter); Pump(60); Check(Setup() == null && !c.Settings.FirstRun, "without animations it is simply gone"); } finally { Look.Still = false; }
        // Closed with the program.
        c.ShowSetup(); Pump(100); c.Dispose(); Check(Setup() == null, "it closes with the program");
    }

    static void TestSetupMeanwhile()
    {
        var c = Fresh("meanwhile"); var x = Shot(Pic(40)); Task.Run(() => Call(c, "OnPicture", x)).Wait(2000); Pump(900); Check(!Directory.Exists(Of(c, "shots")) && Written(c).Length == 0, "a screenshot taken meanwhile is not written yet"); var w = Setup(); Flip(w, "Step 3 of 3"); Pump(300); Flip(w, "Start"); Check(Finished(c), "done"); Check(Until(() => Directory.Exists(Of(c, "shots")) && Directory.GetFiles(Of(c, "shots")).Length == 1, 2500), "but it is kept after Start"); Until(() => c.Store.Items.Count == 2, 2000);
    }

    /// <summary>The capture tool of Windows saves each picture too, and before Start nobody saw it do so.</summary>
    static void TestSetupMeanwhileSavedTwice()
    {
        var c = Fresh("twice"); var x = Shot(Pic(41)); Task.Run(() => Call(c, "OnPicture", x)).Wait(2000); File.WriteAllBytes(Path.Combine(Of(c, "windows"), "capture.png"), x.Png); Pump(300); var w = Setup(); Flip(w, "Step 3 of 3"); Pump(300); Flip(w, "Start"); Check(Finished(c), "done");
        Check(Until(() => c.Store.Items.Count == 2, 3000), "what was there is found"); Pump(900); Check(c.Store.Items.Count == 2 && c.Store.Items.Any(i => i.FileName == "capture.png") && !Directory.Exists(Of(c, "shots")), "the same picture is there once, in the file of Windows: " + string.Join(", ", c.Store.Items.Select(i => i.FileName)));
    }

    /// <summary>A policy or an antivirus forbids the list of what Windows starts.</summary>
    sealed class NoWay : LoginList { protected override object this[string list] { get => null; set => throw new UnauthorizedAccessException(); } }

    static void TestSetupLoginRefused()
    {
        var c = Fresh("refused", 2); Core.Login = new NoWay(); var w = Setup(); Flip(w, "Step 3 of 3"); Pump(300); Check(On(w, "Open at login") is CheckBox { IsChecked: true }, "it asks to open at login"); Flip(w, "Start"); Check(Until(() => Told(c) == "Could not set Open at login", 2000), "refused, it is said: " + Told(c)); Check(Finished(c), "and the page goes all the same"); Check(Until(() => c.Store.Items.Count == 3, 3000) && Saved(c), "with everything else done"); Pump(300); Check(Told(c) == "Could not set Open at login", "Ready does not hide it"); File.Delete(Log.Target);
    }

    static void TestSetupKeepsItsLog()
    {
        var c = Fresh("log"); Log.Write("something went wrong"); Pump(100); Check(Written(c).Length == 0, "before Start, not even the log is written: " + string.Join(",", Written(c))); var w = Setup(); Flip(w, "Step 3 of 3"); Pump(300); Flip(w, "Start"); Check(Finished(c) && File.Exists(Log.Target) && File.ReadAllText(Log.Target).Contains("something went wrong"), "after it, nothing is lost"); File.Delete(Log.Target);
    }

    static void TestSetupShortcut()
    {
        // F21 and F22 are on no keyboard: whoever works at this computer does not miss them.
        var c = Fresh("keys"); var w = Setup(); w.Page.Turn(2); Pump(300); void Press(uint mods, uint vk) { Flip(w, "Change the shortcut"); Check(w.Page.Recording && Says_(w, "Press the new keys. Esc to cancel, Backspace for none."), "it listens, and says how"); var r = Secret<KeyRecorder>(w.Page, "recorder"); typeof(KeyRecorder).GetMethod("Finish", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(r, new object[] { mods, vk }); Check(!w.Page.Recording, "once"); }
        Press(0, 0x41); Check(Says_(w, "Add Win, Ctrl or Alt to it"), "a letter alone is not enough"); Press(Shortcut.Ctrl | Shortcut.Alt, 0x41); Check(Says_(w, "Ctrl+Alt is also AltGr, try another one"), "nor what writes a character"); Press(0, 0x7B); Check(Says_(w, "Other programs need this one"), "nor what other programs live on"); Press(0, 0); Check(Says_(w, "Or click the pocket in the taskbar"), "Esc changes nothing");
        using var other = new MessageThread("other"); var held = false; RawWindow owner = null; other.Post(() => { owner = new RawWindow("Other", IntPtr.Zero, Native.WS_POPUP, 0, (_, _, _) => null); held = Native.RegisterHotKey(owner.Handle, 1, Shortcut.Ctrl | Shortcut.Shift, 0x84); }); Check(Until(() => held, 2000), "another program has a shortcut"); Press(Shortcut.Ctrl | Shortcut.Shift, 0x84); Check(Says_(w, "Ctrl+Shift+F21 is already taken"), "one that is taken says so");
        Press(Shortcut.Win | Shortcut.Alt | Shortcut.Shift, 0x85); Check(On(w, "Shortcut") != null && AutomationProperties.GetName(On(w, "Shortcut")) == "Shortcut, Win Alt Shift F22", "a free one is taken: " + AutomationProperties.GetName(On(w, "Shortcut"))); Check(c.Settings.Hotkey == "", "nobody has heard of it yet"); Flip(w, "Change the shortcut"); Check(w.Page.Recording, "listening"); w.Page.Next(); Check(Setup() != null && w.Page.At == 2, "Enter is a key like the others then"); Flip(w, "Cancel"); Flip(w, "Start"); Check(Finished(c) && c.Settings.Hotkey == "Win+Alt+Shift+F22" && !c.ShortcutTaken, "after Start it is the one: " + c.Settings.Hotkey); c.Settings.Hotkey = ""; c.Apply();
    }

    /// <summary>Enter as a hand sends it: what the page does not take goes to whatever has the keyboard.</summary>
    static void Return(SetupWindow w)
    {
        var on = Keyboard.FocusedElement as UIElement ?? w.Page; var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent }; on.RaiseEvent(e); if (!e.Handled) { e.RoutedEvent = Keyboard.KeyDownEvent; on.RaiseEvent(e); } Pump(60);
    }
    /// <summary>Pressed by hand: it also takes the keyboard.</summary>
    static void Hit(SetupWindow w, string name) { var b = On(w, name); Check(b != null, "there is " + name); if (b == null) return; b.Focus(); Click(b); Pump(60); }
    static void Record(SetupWindow w, uint mods, uint vk) => typeof(KeyRecorder).GetMethod("Finish", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(Secret<KeyRecorder>(w.Page, "recorder"), new object[] { mods, vk });

    /// <summary>A screen without a pocket changes too: the page is as large as it is now, not as it was.</summary>
    static void TestSetupKnowsItsScreen()
    {
        var c = Fresh("screen"); var w = Setup(); var now = c.HomeAt(new(10, 10)); var work = now.Screen.Work; w.Open(new Home(default, new Native.MONITORINFO { Monitor = now.Screen.Monitor, Work = new(work.Left, work.Top, work.Right - 400, work.Bottom - 300) }, now.Scale)); Pump(200);
        Native.GetWindowRect(w.Handle, out var at); Check(at.ToString() == work.ToString(), $"the page takes what the taskbar leaves: {at} for {work}");
    }

    static void TestSetupEnterGoesOn()
    {
        var c = Fresh("goeson"); var w = Setup(); var asked = 0; string give = null; var was = SetupWindow.Ask; SetupWindow.Ask = _ => { asked++; return give; }; string F(string n) { var d = Path.Combine(Of(c, "more"), n); Directory.CreateDirectory(d); return d; }
        try
        {
            void Goes(string what) { var n = asked; Return(w); Check(w.Page.At == 1 && asked == n, $"Enter goes on {what}: step {w.Page.At + 1}, asked {asked - n} more"); w.Page.Turn(0); Pump(60); }
            Hit(w, "Another folder"); Goes("after a dialog closed without an answer"); give = F("one\\Images"); Hit(w, "Another folder"); Goes("after a folder"); Hit(w, "Stop watching Images"); Goes("after one was taken back");
            // Two folders of the same name.
            List<string> Tiles() => Tree(w.Page).OfType<ButtonBase>().Select(AutomationProperties.GetName).Where(n => n.StartsWith("Stop watching")).ToList(); Hit(w, "Another folder"); give = F("two\\Images"); Hit(w, "Another folder"); Check(string.Join("|", Tiles()) == "Stop watching one › Images|Stop watching two › Images", "each one says where it is: " + string.Join("|", Tiles()));
            Hit(w, "Stop watching one › Images"); Check(string.Join("|", Tiles()) == "Stop watching Images", "one goes: " + string.Join("|", Tiles())); give = F("Plans"); Hit(w, "Another folder"); Check(Tiles().Count == 2, "and another comes"); foreach (var n in Tiles()) Hit(w, n); Check(Tiles().Count == 0, "none left");
            // Nothing at all.
            Flip(w, "Screenshots"); Check(Says_(w, "Nothing ever leaves this PC"), "one kind is enough"); Flip(w, "Downloads"); Check(Says_(w, "Only what you drop on the pocket"), "with everything off, it says what is left"); Flip(w, "Screenshots"); Check(Says_(w, "Nothing ever leaves this PC"), "and no longer");
            w.Page.Turn(1); Pump(60); Hit(w, "Don’t show them"); Return(w); Check(w.Page.At == 2 && !Secret<SetupChoices>(w.Page, "c").Show, "Enter goes on after the previews are turned off, and does not turn them on again");
            // The row under the keys does not follow them.
            var row = Secret<RowGroup>(w.Page, "login"); var change = Secret<Button>(w.Page, "change"); w.UpdateLayout(); double wide = row.ActualWidth, middle = change.TranslatePoint(new Point(0, change.ActualHeight / 2), w.Page.Scene.Keys).Y; Check(Math.Abs(middle - SetupKeys.Face / 2) < 1, $"the button is as high as the tops of the keys: {middle}"); Hit(w, "Change the shortcut"); w.UpdateLayout(); Check(w.Page.Recording && row.ActualWidth == wide, $"the row keeps its width while keys are pressed: {wide}, {row.ActualWidth}");
            // The user goes elsewhere meanwhile.
            typeof(Window).GetMethod("OnDeactivated", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(w, new object[] { EventArgs.Empty }); Check(!w.Page.Recording && !Says_(w, "Press the new keys. Esc to cancel, Backspace for none.") && On(w, "Cancel") == null && On(w, "Change the shortcut") != null, "left while it listened, it says that it no longer does");
            Hit(w, "Change the shortcut"); Record(w, Shortcut.Win | Shortcut.Alt | Shortcut.Shift, 0x85); Return(w); Check(Finished(c), "Enter after new keys starts, and does not listen again"); c.Settings.Hotkey = ""; c.Apply();
        }
        finally { SetupWindow.Ask = was; }
    }

    /// <summary>The page is an ordinary window: Settings can be opened and changed beside it.</summary>
    static void TestSetupBesideSettings()
    {
        var c = Make("beside2", files: 1); string F(string n) { var d = Path.Combine(Of(c, "more"), n); Directory.CreateDirectory(d); return d; } var s = c.Settings; s.ExtraFolders = F("old") + "|" + F("gone"); c.ShowSetup(); var w = Setup();
        if (Look.Animate) Check(new[] { "go", "dots", "rest", "line" }.All(n => Secret<FrameworkElement>(w.Page, n).Opacity == 0), "what comes up later is not there before"); Until(() => !Cloaked(w), 2000); Check(Until(() => Secret<Button>(w.Page, "go").Opacity == 1 && Secret<StackPanel>(w.Page, "dots").Opacity == 1, 2500), "then it is");
        s.WatchDownloads = false; s.FloatCorner = FloatCorner.TopRight; s.ExtraFolders = F("old") + "|" + F("gone") + "|" + F("new"); ((NoLogin)Core.Login).Command = "x"; Flip(w, "Screenshots"); Flip(w, "Stop watching gone"); w.Page.Turn(2); Pump(60); Flip(w, "Done"); Check(Finished(c), "done");
        Check(!s.WatchDownloads && s.FloatCorner == FloatCorner.TopRight && ((NoLogin)Core.Login).Command == "x", "what was chosen in Settings meanwhile stays"); Check(!s.WatchScreenshots && s.ExtraFolders == F("old") + "|" + F("new"), "and so does what was chosen here: " + s.ExtraFolders);
    }

    /// <summary>What has left is gone, and what is there can be told.</summary>
    static void TestSetupIsClean()
    {
        var c = Fresh("clean"); var w = Setup(); var heard = new List<string>(); foreach (var step in new[] { 0, 1, 2, 1, 0 })
        {
            w.Page.Turn(step); Check(Until(() => Titles(w).Count == 1, 1500), $"step {step + 1}: the one before is really gone: " + string.Join(", ", Titles(w))); var all = Tree(w.Page).OfType<ButtonBase>().Where(b => b.IsVisible).ToList();
            foreach (var b in all) Check(!string.IsNullOrEmpty(AutomationProperties.GetName(b)) || b.Content is string { Length: > 0 }, "every control has a name"); foreach (var t in Tree(w.Page).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0)) Check(Look.Text(t.Text, t.FontSize, Brushes.Black, 1, t.FontWeight == FontWeights.Medium).Width <= t.ActualWidth + 1.5, "nothing is cut: " + t.Text);
            // Round with Tab: every control of this step, and none of another one.
            var met = new HashSet<string>(); Tree(w.Page).OfType<Button>().First(b => b.Content as string is "Continue" or "Start").Focus(); for (var n = 0; n < 24; n++) { if (Keyboard.FocusedElement is not UIElement f) break; met.Add(AutomationProperties.GetName(f) is { Length: > 0 } a ? a : (f as ContentControl)?.Content as string); f.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); }
            foreach (var need in step switch { 0 => new[] { "Screenshots", "Downloads", "Another folder", "Continue", "Not now" }, 1 => new[] { "Above the pocket", "Don’t show them", "Back", "Continue" }, _ => new[] { "Change the shortcut", "Open at login", "Back", "Start" } }) Check(met.Contains(need), $"step {step + 1}: Tab reaches {need}, among {string.Join(", ", met)}"); Check(step == 0 || !met.Contains("Screenshots"), "and nothing that has left");
        }
        // It has three weights: moving, at rest, and nobody looks.
        bool Runs() => Secret<bool>(w.Page.Scene, "running"); w.Page.Scene.Rest(true); Check(Until(() => !Runs(), 3000), "nothing moves once nobody looks"); Pump(1500); Check(!Runs(), "for as long as nobody does"); w.Page.Scene.Rest(false); Check(Until(Runs, 8000), "then it goes on");
        w.Close(); Pump(100); Check(!Runs() && Setup() == null, "and closed, it is quiet");
        static List<string> Titles(SetupWindow w) => Tree(w.Page).OfType<TextBlock>().Where(t => t.FontSize == 42 && t.IsVisible).Select(t => t.Text).ToList();
    }

    /// <summary>To look at how it moves: set POUCH_REEL to a folder. Without it, only how long the page takes to be there.</summary>
    static void TestSetupReel()
    {
        var to = Environment.GetEnvironmentVariable("POUCH_REEL"); var c = Make("reel", s => { s.FirstRun = true; s.Hotkey = ""; }); c.Settings.Hotkey = "Win+Alt+V"; var t = Stopwatch.StartNew(); c.ShowSetup(); var built = t.ElapsedMilliseconds; var w = Setup(); Check(Until(() => Picture(w) || !Cloaked(w), 3000), "it shows"); Console.WriteLine($"    setup page: {built} ms to build, {t.ElapsedMilliseconds} ms until it begins to show"); Check(built < 1000, "quickly: " + built + " ms");
        if (to != null)
        {
            Directory.CreateDirectory(to); void Reel(string name, int frames, int every) { for (var n = 0; n < frames; n++) { var b = new RenderTargetBitmap((int)w.Page.ActualWidth, (int)w.Page.ActualHeight, 96, 96, PixelFormats.Pbgra32); b.Render(w.Page); using var f = File.Create(Path.Combine(to, $"{name}-{n:00}.png")); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); e.Save(f); Pump(every); } }
            Reel("a", 14, 90); w.Page.Next(); Reel("b", 12, 60); Pump(500); w.Page.Next(); Reel("c", 16, 90);
        }
        // What it leaves behind once it is closed. The first time also loads what the rest of Pouch needs anyway.
        w.Close(); w = null; Pump(100); double Kept() { for (var n = 0; n < 2; n++) { typeof(Core).GetMethod("Tidy", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, null); Pump(150); } return Mb(GC.GetTotalMemory(true)); }
        double open = 0, before = Kept(), all = Private(); for (var n = 0; n < 3; n++) { Again(ref open); } void Again(ref double most) { c.ShowSetup(); Until(() => !Cloaked(Setup()), 2000); Pump(700); most = Math.Max(most, Private()); Setup().Close(); Pump(60); } double after = Kept(), end = Private(); Console.WriteLine($"    .NET objects {before:0.0} MB before, {after:0.0} after three more pages; asked for in all {all:0.0} before, {open:0.0} while it is open, {end:0.0} after"); Check(after - before < 1, $"a closed page leaves nothing behind: {after - before:0.00} MB"); c.Settings.Hotkey = "";
    }
}
