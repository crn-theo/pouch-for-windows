using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Pouch;

/// <summary>Screens that come and go: a laptop that is plugged into a larger one, then taken away.</summary>
static partial class Hands
{
    /// <summary>The stand-in taskbar takes the width of another screen. "clock" is where its clock area starts.</summary>
    static void Bar(int wide, int clock, int top = 700) { Native.SetWindowPos(tray.Handle, IntPtr.Zero, clock, 0, Math.Max(0, wide - clock), 48, 4); Native.SetWindowPos(bar.Handle, IntPtr.Zero, 0, top, wide, 48, 4); }
    static void Changed(Core c) => Call(c, "OnHost", Native.WM_DISPLAYCHANGE, IntPtr.Zero, IntPtr.Zero);

    static void TestScreensPocket()
    {
        // The app buttons are drawn at their new place a moment after the taskbar took its new width.
        var end = 1700; var chip = new TaskbarChip("Shell_TrayWnd", _ => end); try
        {
            Bar(2560, 2200); chip.SetImage(new Pixels { W = 56, H = 48, Data = new int[56 * 48] }, 56); Check(Until(() => chip.ScreenRect.Right == 2166, 4000), "beside the clock of the large screen: " + chip.ScreenRect); Pump(1200);
            Bar(1920, 1700); chip.Recheck(); Pump(250); end = 1200; Check(Until(() => chip.ScreenRect.Right == 1666, 3000), "back on the small one, it finds its place although the buttons came late: " + chip.ScreenRect);
            Bar(0, 0); chip.Recheck(); Check(Until(() => chip.ScreenRect.Width == 0, 3000), "nothing in a taskbar without any width"); Bar(1920, 1700); Check(Until(() => chip.ScreenRect.Right == 1666, 3000), "and back as soon as it has one: " + chip.ScreenRect);
        }
        finally { chip.Dispose(); Bar(1000, 850); Pump(100); }
    }

    static void TestScreensCards() => AtThePocket("screens", s => s.FloatSeconds = 2, 3, (c, to, over) =>
    {
        try
        {
            File.WriteAllText(Path.Combine(Of(c, "inbox"), "new.txt"), "x"); Check(Until(() => c.Floats.Count == 1, 4000), "a new file floats"); var w = c.Floats[0]; var pin = In<ToggleButton>(w, "Pin"); pin.IsChecked = true; Click(pin);
            // On a wider screen the pocket waits for its neighbours before it takes its place: the card must not have settled for good by then.
            Bar(1300, 1200); Changed(c); Check(Until(() => c.Home.Chip.Right == 1166, 5000), "the pocket goes to the new clock: " + c.Home.Chip); Check(Until(() => w.Card.Centre.X == c.Home.Pocket, 3000), $"and the kept card stands above it: {w.Card}, pocket {c.Home.Pocket}"); w.Leave(false); Until(() => c.Floats.Count == 0, 2000);
            // The pocket goes away under a card that is out for as long as the pointer is near.
            w = PullOut(c, to, over); Pump(500); w.Settle(new Home(default, Native.MonitorAt(new(0, 0)), 1), FloatCorner.NearChip, new List<Native.RECT>()); to(new(300, 300)); over(Native.WM_MOUSELEAVE); Check(Until(() => c.Floats.Count == 0, 2000), "a card that lost its pocket leaves with the pointer");
        }
        finally { Bar(1000, 850); Pump(100); }
    });

    static void TestScreensWindows()
    {
        var c = Make("screens2", files: 5); Check(Until(() => c.Home.HasChip, 4000), "the pocket is in the taskbar"); var p = Open(c); Changed(c); Check(Until(() => !p.IsOpen, 1000), "the panel does not stay on a screen that is gone");
        c.ShowSettings(); Pump(250); Check(Application.Current.Windows.OfType<SettingsWindow>().Any(x => x.IsVisible), "the settings are open"); Changed(c); Check(Until(() => !Application.Current.Windows.OfType<SettingsWindow>().Any(), 1000), "nor do the settings"); foreach (var x in Application.Current.Windows.OfType<SettingsWindow>().ToList()) x.Close();
        c.Show(new ContextMenu { Items = { new MenuItem { Header = "x" } } }); Pump(60); Changed(c); Check(Until(() => !Secret<ContextMenu>(c, "menu").IsOpen, 1000), "nor does a menu"); Secret<ContextMenu>(c, "menu").IsOpen = false;
        p = Open(c); Call(p, "Menu", p.Wall.Items[1], true); Pump(60); Check(Secret<bool>(p, "menuOpen"), "a menu is open on the wall"); Changed(c); Check(Until(() => !p.IsOpen && !Secret<bool>(p, "menuOpen"), 1000), "it goes with the panel");
    }

    static void TestScreensShapes()
    {
        // Left of the main one, above it, portrait, small, at each scale: sizes are those of the screens divided by their scale.
        var c = Make("shapes", files: 12); foreach (var (x, y, w, h) in new[] { (-1920, 0, 1920, 1200), (0, -1440, 2560, 1440), (-1200, -300, 1200, 1920), (-800, 0, 800, 1280), (1920, 0, 1093, 614), (0, 0, 911, 512), (-720, -200, 720, 1280) })
            foreach (var where in new[] { "none", "bottom", "top" }) foreach (var flags in new uint[] { 0, 1 })
            {
                var a = where == "top" ? new Native.RECT(x, y + 48, x + w, y + h) : new Native.RECT(x, y, x + w, y + h - 48); var bar_ = where == "none" ? default : where == "top" ? new Native.RECT(x + w - 250, y, x + w - 194, y + 48) : new Native.RECT(x + w - 250, y + h - 48, x + w - 194, y + h);
                var home = new Home(bar_, new Native.MONITORINFO { Monitor = new(x, y, x + w, y + h), Work = a, Flags = flags }, 1, 48); bool Inside(Native.RECT r) => r.Left >= a.Left && r.Right <= a.Right && r.Top >= a.Top && r.Bottom <= a.Bottom;
                foreach (FloatCorner corner in Enum.GetValues(typeof(FloatCorner))) foreach (var clear in new[] { true, false }) { var r = FloatWindow.Spot(home, corner, 272, 252, new List<Native.RECT>(), clear); if (!Inside(r)) Check(false, $"card {corner} on {w}x{h} at {x},{y}, taskbar {where}: {r}"); }
                c.Panel.Open(home, false); Hold(c.Panel); Pump(20); var card = c.Panel.Card; Check(Inside(card) && card.Width == 420 && card.Height > 250, $"panel on {w}x{h} at {x},{y}, taskbar {where}: {card}"); c.Panel.Dismiss(); Until(() => !c.Panel.IsVisible, 1000);
            }
    }
}
