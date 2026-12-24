using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Pouch;

/// <summary>The settings card: it glides, keeps the keyboard where it was, and says the truth to a screen reader.</summary>
static partial class Hands
{
    /// <summary>Makes this process believe that Windows animations are on or off. Nothing of the computer is changed.</summary>
    static void Animations(bool? on) { _ = SystemParameters.ClientAreaAnimation; if (on is { } v) typeof(SystemParameters).GetField("_clientAreaAnimation", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, v); }

    static SettingsWindow Options(Core c) { c.ShowSettings(); Pump(300); return Application.Current.Windows.OfType<SettingsWindow>().Single(); }
    static T Called<T>(Window w, string name) where T : ButtonBase => Tree((DependencyObject)w.Content).OfType<T>().First(b => AutomationProperties.GetName(b).Split(',')[0] == name && b.IsEnabled);
    static bool Says(Window w, string text) => Tree((DependencyObject)w.Content).OfType<TextBlock>().Any(t => t.Text == text);
    static double Tall(Window w) { var v = (FrameworkElement)w.Content; v.UpdateLayout(); return v.ActualHeight; }

    static void TestSettingsGlide()
    {
        var was = SystemParameters.ClientAreaAnimation; var c = Make("glide", files: 2); var w = Options(c); try
        {
            Animations(true); double Foot() => Tall(w) - Called<Button>(w, "More").TranslatePoint(default, (UIElement)w.Content).Y; double closed = Tall(w), foot = Foot(), feet = 0;
            // What is really drawn, picture after picture.
            List<double> Film(Action act, Func<double> what = null) { var l = new List<double>(); void See(object s, EventArgs e) => l.Add(what == null ? Tall(w) : what()); CompositionTarget.Rendering += See; act(); Until(() => l.Count > 0, 1000); Pump(420); CompositionTarget.Rendering -= See; return l; }
            string Told(List<double> l) => string.Join(" ", l.Select(x => x.ToString("0.#"))); bool Near(double a, double b) => Math.Abs(a - b) < 1.1;
            var f = Film(() => w.Fold("where"), () => { feet = Math.Max(feet, Math.Abs(Foot() - foot)); return Tall(w); }); Check(Near(f[0], closed) && Near(f.Last(), closed + 130), $"unfolding starts from the card as it was and ends with all of it: {closed:0}, {Told(f)}"); Check(feet < 1.1, "what is under it never moves: " + feet);
            f = Film(() => w.Fold("stay")); Check(Near(f[0], closed + 130) && Near(f.Last(), closed + 46), "one closes while the other opens: " + Told(f)); f = Film(() => { w.Fold("stay"); Pump(60); w.Fold("stay"); w.Fold("stay"); }); Check(Near(f[0], closed + 46) && Near(f.Last(), closed) && !Tree((DependencyObject)w.Content).OfType<RadioButton>().Any(), "pressed in a hurry, it still ends closed, with nothing left behind: " + Told(f));
            f = Film(() => w.Turn(true)); Check(Near(f[0], closed) && f.Last() < closed - 100, "the other page starts from the same height and takes its own: " + Told(f)); var low = f.Last(); Called<Button>(w, "Back").Focus(); var page = Tree((DependencyObject)w.Content).OfType<ScrollViewer>().First(); var off = 0.0; f = Film(() => w.Turn(false), () => { var t = Tall(w); off = Math.Max(off, page.VerticalOffset); return t; }); Check(Near(f[0], low) && Near(f.Last(), closed), "and back: " + Told(f)); Check(off == 0, "without scrolling to the row that has the keyboard: " + off);
            f = Film(() => RealClick(w, Called<CheckBox>(w, "Preview new downloads"), 10, 10)); Check(f.All(x => Near(x, closed)), "one preview is enough to keep the two rows about it: " + Told(f)); double At() => (double)((Knob)VisualTreeHelper.GetChild(Called<CheckBox>(w, "Preview new screenshots"), 0)).GetValue((DependencyProperty)typeof(Knob).GetField("AtProperty", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)); void Press() { var s = Called<CheckBox>(w, "Preview new screenshots"); s.IsChecked = s.IsChecked != true; Click(s); }
            f = Film(Press); Check(Near(f[0], closed) && Near(f.Last(), closed - 94) && !Says(w, "Where"), "without previews, their two rows fold up: " + Told(f)); f = Film(Press, () => { Tall(w); return At(); }); Check(f[0] < 0.3 && f.Last() == 1, "a switch that adds rows still slides: " + Told(f)); Check(Near(Tall(w), closed), "and they come back");
            Animations(false); w.Fold("where"); Check(Math.Abs(Tall(w) - closed - 130) < 1, "with Windows animations off, it is simply there"); w.Fold("where"); Check(Math.Abs(Tall(w) - closed) < 1, "and simply gone"); w.Turn(true); Check(Tall(w) < closed - 100, "like the other page");
        }
        finally { Animations(was); w.Close(); Pump(30); }
    }

    static void TestSettingsAnnounced()
    {
        var (read, open) = (Notice.Read, Notice.Open); var c = Make("announced", files: 2); var opened = 0; Notice.Open = () => opened++; try
        {
            Notice.Read = (_, _) => null; var w = Options(c); Check(Says(w, "Windows shows them too"), "while Windows announces captures, the settings say so"); Click(Called<Button>(w, "Open the settings of Windows")); Check(Says(w, "In Windows, turn off Snipping Tool"), "and which program it is"); Check(opened == 1, "and open the page where it is turned off");
            void Press() { var s = Called<CheckBox>(w, "Preview new screenshots"); s.IsChecked = s.IsChecked != true; Click(s); Pump(400); } Press(); Check(!Says(w, "Windows shows them too"), "without previews there is nothing to say"); Press(); Check(Says(w, "Windows shows them too"), "with them it is back"); w.Close(); Check(Until(() => !Application.Current.Windows.OfType<SettingsWindow>().Any(), 1500), "closed");
            Notice.Read = (_, _) => 0; w = Options(c); Check(!Says(w, "Windows shows them too"), "once it is off, the row is gone"); w.Close(); Pump(60);
        }
        finally { (Notice.Read, Notice.Open) = (read, open); }
    }

    /// <summary>A new capture leaves room for the notification of Windows only when there is one.</summary>
    static void TestCardBesideNotice()
    {
        var (read, toast) = (Notice.Read, Native.Toast); var c = Make("beside", s => s.FloatSeconds = 20, files: 1); try
        {
            Shoot(c, 71); Check(Until(() => c.Floats.Count == 1, 3000), "a capture floats"); var w = c.Floats[0]; var home = new Home(new(1600, 1032, 1656, 1080), new Native.MONITORINFO { Monitor = new(0, 0, 1920, 1080), Work = new(0, 0, 1920, 1032), Flags = 1 }, 1);
            Native.RECT At(object says, Native.RECT? there) { Notice.Read = (_, _) => says; Native.Toast = () => there; w.Settle(home, FloatCorner.NearChip, new List<Native.RECT>()); return w.Card; }
            Check(At(null, null).Right <= 1920 - 396, "beside the notification that will come: " + w.Card); Check(At(0, null).Centre.X == home.Pocket, $"right above the pocket when none will: {w.Card}, {home.Pocket}"); Check(At(0, new(1524, 800, 1920, 1032)).Right <= 1920 - 396, "beside the one that is there all the same: " + w.Card);
        }
        finally { (Notice.Read, Native.Toast) = (read, toast); }
    }

    /// <summary>The last row may stop short on its left. The oldest is the end all the same: Left must not fall back into the row below, and go round for ever.</summary>
    static void TestLeftEndsAtTheOldest()
    {
        var c = Make("left", s => s.FloatScreenshots = false, files: 0); for (var n = 0; n < 5; n++) { Shoot(c, 80 + n); Check(Until(() => c.Store.Items.Count == n + 1, 3000), "capture " + (n + 1)); }
        var p = Open(c); var w = p.Wall; Check(Until(() => w.RectOf(w.Items[4]).Left > 100, 3000), "five pictures leave a place at the end: " + w.RectOf(w.Items[4])); var way = new List<Item>(); for (var n = 0; n < 8; n++) { Key_(p, Key.Left); way.Add(w.Under); }
        Check(way.Take(5).SequenceEqual(w.Items) && way.Skip(4).All(i => i == w.Items[4]), "Left goes to the oldest and stays there: " + string.Join(" ", way.Select(i => w.Items.ToList().IndexOf(i)))); Key_(p, Key.Down); Check(w.Under != w.Items[4], "and Down leaves it");
    }

    static void TestSettingsByKeyboard()
    {
        var c = Make("tabbed", files: 2); var w = Options(c); string Focused() => Keyboard.FocusedElement is DependencyObject d ? AutomationProperties.GetName(d) : null; void Go(ButtonBase b) { b.Focus(); Click(b); Pump(120); }
        w.Activate(); Go(Called<Button>(w, "Hover over Pouch")); Check(Focused() == "Hover over Pouch, Shows the latest file", "a row keeps the keyboard when it unfolds: " + Focused()); var all = Called<RadioButton>(w, "All files"); all.IsChecked = true; Go(all);
        Check(c.Settings.Hover == HoverOpen.Always && Focused() == "All files" && Called<RadioButton>(w, "All files") == all, "a choice too: " + Focused()); Check(Says(w, "Shows all files"), "and the row says it");
        IExpandCollapseProvider Row(string n) => (IExpandCollapseProvider)UIElementAutomationPeer.CreatePeerForElement(Called<Button>(w, n)).GetPattern(PatternInterface.ExpandCollapse); Check(Row("Hover over Pouch").ExpandCollapseState == ExpandCollapseState.Expanded && Row("Where").ExpandCollapseState == ExpandCollapseState.Collapsed, "a screen reader knows what is unfolded");
        Row("Where").Expand(); Check(Until(() => Row("Where").ExpandCollapseState == ExpandCollapseState.Expanded, 1000), "and can unfold it"); Check(Called<RadioButton>(w, "Above Pouch").IsChecked == true, "and which place is chosen"); Go(Called<Button>(w, "More")); Check(Focused() == "Back", "the other page: the keyboard is on the way back: " + Focused()); Go(Called<Button>(w, "Back")); Check(Focused() == "More", "and returns where it was: " + Focused()); w.Close(); Pump(30);
    }

    static void TestSettingsRows()
    {
        // Those far folders are only shown: the settings are never applied while they are there, so nothing looks for them.
        var c = Make("few", files: 2); c.Settings.ExtraFolders = @"D:\Archive\A folder whose name goes on and on until there is no room left for anything else at all|\\nas\photos"; var w = Options(c); w.Turn(true); Pump(320); Check(!Says(w, "Pause for an hour") && !Says(w, "Show the name of new files"), "only what acts is shown"); c.Settings.FloatFiles = false; w.Turn(true); Check(Says(w, "Show the name of new files"), "names are asked about once a preview is off");
        Pump(320); foreach (var t in Tree((DependencyObject)w.Content).OfType<TextBlock>()) Check(Look.Text(t.Text, t.FontSize, Brushes.Black, 1, t.FontWeight == FontWeights.Medium).Width <= t.ActualWidth + 1.5, "nothing is cut: " + t.Text); Check(Says(w, "D: › Archive") && Says(w, "nas"), "a folder says where it is");
        var scans = Path.Combine(Of(c, "inbox"), "Scans"); Directory.CreateDirectory(scans); c.Settings.ExtraFolders = scans + "|" + scans; w.Turn(true); Check(Tree((DependencyObject)w.Content).OfType<TextBlock>().Count(t => t.Text == "Scans") == 1, "one written twice is shown once");
        var gone = Called<Button>(w, "Stop watching " + scans); w.Activate(); gone.Focus(); Click(gone); Pump(400); Check(!Says(w, "Scans") && Keyboard.FocusedElement == Called<Button>(w, "Watch another folder"), "once it is gone, the keyboard goes to the row that adds one");
        typeof(Core).GetProperty("ShortcutTaken").SetValue(c, true); w.Turn(false); Check(Says(w, "Another program already uses this one"), "a shortcut that does not work says so before one touches it"); w.Close(); Pump(30);
        string Tidy(string p, double room) => (string)typeof(SettingsWindow).GetMethod("Tidy", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { p, room, "" }); var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); foreach (var (p, want) in new[] { (home + @"\Pictures\Pouch", "Pictures › Pouch"), (@"C:\", "C:"), (@"\\nas\photos", "nas › photos"), (home, string.Join(" › ", home.Split('\\'))) }) Check(Tidy(p, 900) == want, p + " reads " + Tidy(p, 900)); Check(Tidy(@"C:\Work\Clients\Harbour\Visit", 90) == "… › Visit" || Tidy(@"C:\Work\Clients\Harbour\Visit", 90).EndsWith("› Visit"), "a long one keeps its end: " + Tidy(@"C:\Work\Clients\Harbour\Visit", 90));
    }
}
