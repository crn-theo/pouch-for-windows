using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Input;

namespace Pouch;

static partial class Hands
{
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint a);
    static uint Kept(IntPtr h) => GetWindowDisplayAffinity(h, out var a) ? a : 99;
    static bool Cloaked(Window w) => Native.DwmGetWindowAttribute(((Popup)w).Handle, 14, out var v, 4) == 0 && v != 0;
    static bool Picture(object owner) => Secret<RawWindow>(Secret<Stage>(owner, "stage"), "front") is { } f && Native.IsWindowVisible(f.Handle);
    static Pose Where(object owner) => Secret<Stage>(owner, "stage").Now;

    static void TestClicksOnThePocket()
    {
        AtThePocket("clicks", s => s.Hover = HoverOpen.Never, 9, (c, to, over) =>
        {
            var p = c.Panel; void Down() => Call(c, "OnChipPressed", Environment.TickCount); void Up() { over(Native.WM_LBUTTONUP); Hold(p); } void Lost() => typeof(Window).GetMethod("OnDeactivated", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(p, new object[] { EventArgs.Empty });
            to(c.Home.Chip.Centre); over(Native.WM_MOUSEMOVE); Check(Until(() => p.IsVisible, 1000) && !p.IsOpen && Cloaked(p) && !Picture(p), "it waits unseen as soon as the pointer is there");
            Down(); Up(); Check(p.IsOpen && Picture(p), "a click shows it at once"); Check(Until(() => !Cloaked(p) && !Picture(p), 1500), "then the window itself takes over"); Check(((FrameworkElement)p.Content).Opacity == 1, "whole");
            // Pressing the pocket takes the focus away, before or after we hear of the press.
            Lost(); Check(!p.IsOpen, "the focus goes elsewhere: it closes"); Down(); Up(); Check(!p.IsOpen, "the click that closed it does not open it again"); Pump(400); Check(!Picture(p), "nothing of it is left"); Check(p.IsVisible && Cloaked(p), "the pointer is still there, so it waits again");
            Down(); Up(); Check(p.IsOpen, "the next one opens it"); Pump(400); Down(); Lost(); Up(); Check(!p.IsOpen, "the same when we hear of the press first");
            Down(); var before = Where(p); Up(); var after = Where(p); Check(p.IsOpen && after.Seen >= before.Seen - 0.35 && after.Seen > 0, $"called back on its way out, it turns round where it is ({before.Seen:0.00}, {after.Seen:0.00})"); Pump(400); Check(!Cloaked(p) && !Picture(p) && p.IsOpen, "and stays");
            for (var n = 0; n < 7; n++) { if (p.IsOpen) Lost(); Down(); Up(); Pump(40); } Check(!p.IsOpen, "seven quick clicks: closed, open, closed..."); Down(); Up(); Pump(450); Check(p.IsOpen && !Cloaked(p) && !Picture(p), "and it still works after that");
            Key_(p, Key.Escape); over(Native.WM_MOUSELEAVE); Pump(500); Check(!Picture(p), "closed by the keyboard"); Check(Until(() => !p.IsVisible, 2500), "once the pointer has gone, nothing waits any more"); over(Native.WM_MOUSEMOVE); Until(() => p.IsVisible, 800); over(Native.WM_MOUSELEAVE); Check(Until(() => !p.IsVisible, 2500), "even without a click");
            // From the keyboard nothing was ready: it is painted first.
            c.OpenPanel(true, true); Hold(p); Check(p.IsOpen && Until(() => !Cloaked(p) && !Picture(p), 2000), "the shortcut opens it too"); p.Dismiss(); Check(Until(() => !p.IsVisible, 1500) && !Picture(p), "and it goes");
            c.OpenPanel(true, true); Hold(p); p.Dismiss(); Check(!Picture(p) && !p.IsVisible, "closed before it was painted, nobody sees it"); Pump(200); Check(!Picture(p) && !p.IsVisible && !p.IsOpen, "nor afterwards");
            // A hand quicker than the picture.
            over(Native.WM_MOUSEMOVE); Until(() => p.IsVisible, 800); Down(); Up(); var heard = 0; System.Windows.Interop.HwndSource.FromHwnd(p.Handle).AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) => { if (m == 0x201) { heard++; done = true; } return IntPtr.Zero; });
            Native.PostMessageW(Secret<RawWindow>(Secret<Stage>(p, "stage"), "front").Handle, 0x201, new IntPtr(1), new IntPtr(400 << 16 | 200)); Pump(60); Check(heard == 1 && !Picture(p) && !Cloaked(p) && p.IsOpen, "what is pressed on the picture reaches the window, which is there at once"); p.Dismiss(); Until(() => !p.IsVisible, 1500);
            c.OpenPanel(false); Until(() => Picture(p), 800); var bare = !p.HasFocus; Native.PostMessageW(Secret<RawWindow>(Secret<Stage>(p, "stage"), "front").Handle, 0x201, new IntPtr(1), new IntPtr(400 << 16 | 200)); Pump(60); Check(bare && heard == 2 && !Cloaked(p), "also when it was opened without the keyboard"); p.Dismiss(); Until(() => !p.IsVisible, 1500);
            // Windows starts its compositor again: what one window gives up does not stop the others.
            typeof(Stage).GetField("device", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, null); Down(); Up(); Check(p.IsOpen && Until(() => !Cloaked(p) && !Picture(p), 1500), "with a new device it opens as before"); p.Dismiss(); Check(Until(() => !p.IsVisible, 1500) && !Picture(p) && Stage.Works, "and closes");
            Look.Still = true; Down(); Up(); Check(p.IsOpen && p.IsVisible && !Cloaked(p) && !Picture(p), "without animations it is simply there"); Down(); Lost(); Up(); Pump(60); Check(!p.IsOpen && !p.IsVisible, "and simply not"); Look.Still = false; Stage.Works = false; try { Down(); Up(); Pump(400); Check(p.IsOpen && !Cloaked(p) && ((FrameworkElement)p.Content).Opacity == 1, "WPF does it where Windows does not want to"); p.Dismiss(); Check(Until(() => !p.IsVisible, 1500), "both ways"); } finally { Stage.Works = true; }
        });
    }

    static void TestCardsAreCarried()
    {
        AtThePocket("carried", s => s.FloatSeconds = 2, 6, (c, to, over) =>
        {
            Shoot(c, 5); Check(Until(() => c.Floats.Count == 1, 3000), "a capture floats"); var w = c.Floats[0]; Check(Until(() => Picture(w), 1500) && Cloaked(w), "Windows carries its picture"); IntPtr front() => Secret<RawWindow>(Secret<Stage>(w, "stage"), "front").Handle;
            // The picture of a window kept from captures would be black.
            Check(w.Private && Kept(w.Handle) == 0 && Kept(front()) == 0x11, "on its way out only what shows it is kept from captures"); Check(Until(() => !Picture(w) && !Cloaked(w), 1500), "then the card itself is there"); Check(Kept(w.Handle) == 0x11, "and kept from captures again"); Until(() => Picture(w), 4000); Check(w.Leaving && Kept(w.Handle) == 0 && Kept(front()) == 0x11, "the same on its way home"); var told = false; w.Gone += _ => told = w.IsVisible; Check(Until(() => c.Floats.Count == 0, 4000), "it leaves by itself"); Check(told, "the pocket hears of it a little before it is quite there"); Check(Until(() => !w.IsVisible, 1000), "then the card is closed"); Check(!Empty(c), "and its picture is back in the pocket");
            // The screens change while it is there: it goes home from its new place.
            Shoot(c, 6); Until(() => c.Floats.Count == 1, 3000); w = c.Floats[0]; Until(() => !Cloaked(w), 1500); w.Settle(w.Home, FloatCorner.TopRight, new List<Native.RECT>()); Check(Math.Abs(Secret<double>(w, "cx") - (w.Card.Left + w.Card.Right) / 2.0) < 2 && Math.Abs(Secret<double>(w, "cy") - w.Card.Top) < 260, "it knows where its middle is after a move"); w.Leave(false); Until(() => c.Floats.Count == 0, 1500);
            // Two files one after the other: the second one takes over before the first was even seen.
            Shoot(c, 7); Shoot(c, 8); Check(Until(() => c.Floats.Count(f => !f.Leaving) == 1, 3000), "two captures at once make one card"); Pump(700); var both = c.Floats.Single(f => !f.Leaving); Check(both.Items.Count == 2 && !Cloaked(both) && !Picture(both), "with both"); both.Leave(false); Until(() => c.Floats.Count == 0, 1500);
            to(c.Home.Chip.Centre); over(Native.WM_MOUSEMOVE); Until(() => Secret<FloatWindow>(c, "ready") != null, 190); var kept = Secret<FloatWindow>(c, "ready"); Check(!Empty(c), "while it waits its picture is still in the pocket"); over(Native.WM_MOUSELEAVE); Check(Secret<FloatWindow>(c, "ready") == null && (kept == null || !kept.IsVisible), "passing by leaves nothing behind"); to(new(5, 5)); Pump(300);
            var o = PullOut(c, to, over); Check(Until(() => Empty(c), 1500), "out of the pocket once it flies"); to(new(5, 5)); over(Native.WM_MOUSELEAVE); Check(Until(() => o.Leaving, 1500), "turned away"); Check(Until(() => c.Floats.Count == 0 && !o.IsVisible, 1500) && !Empty(c), "it goes home");
            // The hand is on its place before it is.
            o = PullOut(c, to, over); Until(() => Picture(o), 1500); to(new(o.Card.Centre.X, o.Card.Top + 40)); var quick = System.Diagnostics.Stopwatch.StartNew(); Check(Until(() => !Cloaked(o) && !Picture(o), 1500) && !Ghost(o), "it hurries to a hand that waits for it"); Check(quick.ElapsedMilliseconds < 330, "well before the end of its flight: " + quick.ElapsedMilliseconds); to(new(5, 5)); over(Native.WM_MOUSELEAVE); Until(() => c.Floats.Count == 0, 2500);
        });
    }

    /// <summary>The way the wall slides, sixtieth by sixtieth.</summary>
    static void TestSlides()
    {
        var c = Make("slides", files: 14); c.Store.Add(Enumerable.Range(20, 60).Select(n => { var f = Path.Combine(Of(c, "inbox"), $"old {n}.pdf"); File.WriteAllText(f, "x"); return (f, ItemKind.File, DateTime.UtcNow.AddDays(-n)); }).ToList(), false); Pump(500); foreach (var f in c.Floats.ToList()) f.Leave(false); var w = Open(c).Wall; Check(w.MaxOffset > 1200, "a long wall");
        var go = typeof(Wall).GetMethod("Go", BindingFlags.Instance | BindingFlags.NonPublic); List<double> Play(int frames, Action<int> hand) { var at = new List<double>(); for (var n = 0; n < frames; n++) { hand(n); var was = w.Offset; if (w.Rolling) go.Invoke(w, new object[] { 1 / 60.0 }); at.Add(w.Offset - was); } return at; }
        var wheel = Play(60, n => { if (n % 5 == 0 && n < 40) w.ScrollBy(Wall.Step); }); var way = wheel.Skip(4).Take(36).ToList(); Check(way.All(x => x is > 8 and < 32), "eight notches are one even movement: " + string.Join(" ", way.Select(x => x.ToString("0")))); Check(Math.Abs(w.Offset - 8 * Wall.Step) < 8, "that ends where it should: " + w.Offset); w.Offset = 0;
        var pad = Play(60, n => { if (n < 40) { w.ScrollBy(6.5, true); w.ScrollBy(6.5, true); } }); Check(pad.Skip(8).Take(30).All(x => Math.Abs(x - 13) < 0.6), "fingers on a touchpad are followed step by step"); Check(pad.Take(40).Sum() > 40 * 13 - 26, "close behind: " + pad.Take(40).Sum()); Check(!w.Rolling && w.Offset == 520, "and it rests with them");
        var give = new List<double>(); w.Offset = w.MaxOffset; Play(90, n => { if (n < 30) w.ScrollBy(13, true); give.Add(w.Shift.Y - w.Offset); }); Check(give.Max() is > 6 and < 44, $"at its end it gives a little ({give.Max():0})"); Check(!w.Rolling && w.Shift.Y == w.Offset && w.Offset == w.MaxOffset, "and comes back"); w.ScrollBy(-400); Play(4, _ => { }); w.Hold(); var held = w.Offset; Play(5, _ => { }); Check(!w.Rolling && w.Offset == held && held > w.MaxOffset - 400, "a hand on it stops it");
        w.Point(w.Items[2], false); w.ScrollBy(300, true); Call(c.Panel, "Hover", w.TileOf(w.Items[4])); Check(w.Under == w.Items[2], "nothing changes hands while it slides"); w.Offset = 0; Check(w.Children.Count < 40, "far away nothing is kept"); w.Point(w.Items.Last(), true); Play(120, _ => { }); Check(Secret<bool>(Secret<object>(w.TileOf(w.Items.Last()), "face"), "covered"), "a cover made anew knows that Copy path lies on it");
    }

    static void TestPocketPlaysAhead()
    {
        var one = 0; var reels = new List<(Pixels[] All, int Wide)>(); Pixels alone = null; var face = new ChipView((p, _) => { one++; alone = p; }, (all, rest) => reels.Add((all, rest))); face.SetHost(48, 96); Check(one == 1 && reels.Count == 0, "one picture when nothing moves"); face.Hover(true); Check(reels.Count == 1 && reels[0].All.Length is 10 or 11 && reels[0].Wide == 56, "a whole movement at once: " + reels.Last().All.Length);
        bool Same(Pixels a, Pixels b) => a.W == b.W && a.H == b.H && a.Data.SequenceEqual(b.Data); var end = reels[0].All.Last(); Pump(250); face.SetPaused(false); Check(Same(end, alone), "that ends as it stays"); Check(!Same(reels[0].All[0], end), "and did move"); face.Hover(false); face.SetRoom(400); face.Say("a name", 0.2); Check(reels.Last().All.Length >= 18 && reels.Last().All.Last().W > 56, "a name slides out"); Pump(900); Check(reels.Last().All.Last().W == 56, "and in again, to its width at rest");
    }
}
