using System;
using System.Collections.Generic;
using System.Linq;

namespace Pouch;

/// <summary>When to say nothing: the computer is locked, a presentation is on, or a film or a game fills the very screen where we would speak.</summary>
static class Quiet
{
    /// <summary>What Windows says about the whole session: 1 nobody is there, 2 and 3 something fills a screen, it does not say which, 4 a presentation. Tests put their own.</summary>
    internal static Func<int> Says = () => Native.SHQueryUserNotificationState(out var s) == 0 ? s : 5;
    internal static Func<IntPtr, bool> Ours = h => Native.ProcessOf(h) == Native.Me;

    public static bool On(Native.MONITORINFO screen)
    {
        if (Popup.Demo) return false; var said = Says(); if (said is 1 or 4) return true;
        // Something that Windows sees and we do not: then it is right.
        var filled = Filled(); return filled.Any(f => Same(f, screen)) || said is 2 or 3 && filled.Count == 0;
    }

    static bool Same(Native.MONITORINFO a, Native.MONITORINFO b) => a.Monitor.Left == b.Monitor.Left && a.Monitor.Top == b.Monitor.Top;

    /// <summary>The screens whose topmost window leaves nothing of them to be seen.</summary>
    internal static List<Native.MONITORINFO> Filled()
    {
        var left = Native.Screens(); var filled = new List<Native.MONITORINFO>();
        Native.EnumWindows((h, _) =>
        {
            if (!Real(h, out var style, out var ex) || Native.DwmGetWindowRect(h, 9, out var r, 16) != 0 && !Native.GetWindowRect(h, out r)) return true;
            // Many programs keep a window that has no size, or stands beside the screens: it hides nothing.
            if (r.Width < 2 || r.Height < 2 || !left.Any(s => r.Meets(s.Monitor))) return true;
            var whole = left.Where(s => r.Left <= s.Monitor.Left && r.Top <= s.Monitor.Top && r.Right >= s.Monitor.Right && r.Bottom >= s.Monitor.Bottom).ToList();
            // A veil that some program lays over everything, or the picture of a screen that is being captured right now.
            if (whole.Count > 0 && ((ex & Native.WS_EX_LAYERED) != 0 || Core.Captures(Native.ProcessName(h)))) return true;
            // A maximised window is as large as the screen when the taskbar hides itself, or when there is none.
            filled.AddRange(whole.Where(s => (style & Zoomed) == 0 || (style & Caption) != Caption && s.Work.Height < s.Monitor.Height));
            var on = Native.MonitorAt(r.Centre); left.RemoveAll(s => whole.Contains(s) || Same(s, on)); return left.Count > 0;
        }, IntPtr.Zero);
        return filled;
    }

    const long Zoomed = 0x01000000, Caption = 0x00C00000, InTaskbar = 0x40000;

    /// <summary>A window one works in or looks at. Not a palette, a veil or a message above it, nor what belongs to Windows itself.</summary>
    static bool Real(IntPtr h, out long style, out long ex)
    {
        style = ex = 0; if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return false; style = Native.GetWindowLongPtr(h, Native.GWL_STYLE).ToInt64(); ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
        if ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT)) != 0 || Native.GetWindow(h, 4) != IntPtr.Zero && (ex & InTaskbar) == 0 || Ours(h)) return false;
        if (Native.DwmGetWindowAttribute(h, 14, out var hidden, 4) == 0 && hidden != 0) return false;
        return Native.ClassOf(h) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or Taskbars.Second or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow");
    }
}
