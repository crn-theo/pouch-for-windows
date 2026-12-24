using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Pouch;

/// <summary>
/// VS Code keeps a dropped file for itself unless Shift is held, so a panel like the one of Claude never sees it. Over VS Code, our drag
/// says that Shift is down: at once for a picture, and for a text only when the pointer rests there. Windows reads the keys of a drag from the mouse messages of the thread that drags and,
/// while nothing moves, from what that thread believes of the keyboard. Both belong to us: no key is pressed, no other program notices.
/// </summary>
sealed class ShiftForEditors : IDisposable
{
    const int Beat = 30, Rest = 120, Settle = 150, Still = 6;
    const int Shift = 4, Control = 8;

    internal static readonly HashSet<string> Editors = new(StringComparer.OrdinalIgnoreCase) { "Code", "Code - Insiders", "VSCodium", "Cursor", "Windsurf" };

    // What the Claude panel takes. For anything else it only shows an error, and VS Code is better off opening the file.
    static readonly HashSet<string> Taken = new((
        "png jpg jpeg gif webp pdf json yaml yml toml ini cfg conf config env properties js jsx ts tsx mjs cjs mts cts py pyw rb go rs java kt kts scala c h cpp hpp " +
        "cc cxx cs fs fsx swift php pl pm lua r jl ex exs erl hrl clj cljs cljc elm hs ml mli v sv vhd vhdl asm s html htm xhtml xml svg css scss sass less vue svelte " +
        "astro sh bash zsh fish ps1 psm1 psd1 bat cmd csv tsv sql graphql gql prisma md mdx markdown rst txt text rtf tex latex org adoc asciidoc makefile cmake gradle " +
        "dockerfile containerfile vagrantfile rakefile gemfile podfile fastfile brewfile procfile lock sum log diff patch gitignore gitattributes editorconfig " +
        "prettierrc eslintrc babelrc npmrc nvmrc yarnrc").Split(' '), StringComparer.OrdinalIgnoreCase);

    // Nobody drops these on VS Code to see them opened there, while a text may well be meant for the editor.
    static readonly HashSet<string> Seen = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".pdf" };
    public static bool AtOnce(string path) => Seen.Contains(Path.GetExtension(path));

    /// <summary>Goes by the name alone, because looking at the disk could make the drag wait. What follows the last dot, or the whole name.</summary>
    public static bool Takes(string path) { var n = Path.GetFileName(path); return Taken.Contains(n.Substring(n.LastIndexOf('.') + 1)); }

    /// <summary>The window of VS Code, or of an editor made from it, at this place. Zero elsewhere.</summary>
    public static Func<Native.POINT, IntPtr> At = p =>
    {
        var top = Native.GetAncestor(Native.WindowFromPoint(p), 2);
        return Native.ClassOf(top) == "Chrome_WidgetWin_1" && Editors.Contains(Native.ProcessName(top)) ? top : IntPtr.Zero;
    };

    readonly Native.HookProc proc; // Kept here, or it would be collected while Windows still calls it.
    readonly IntPtr hook; readonly UIntPtr timer; readonly int rest;
    Native.POINT rested; Native.POINT? letGo; int restedAt, since; Native.MSG last;
    bool on, ours; // Our drag says that Shift is down. This thread believes it because of us.

    public ShiftForEditors(bool atOnce)
    {
        rest = atOnce ? 0 : Rest; proc = OnMessage; restedAt = Environment.TickCount;
        hook = Native.SetWindowsHookExW(3, proc, IntPtr.Zero, Native.GetCurrentThreadId());
        // Nothing moves while the pointer rests, so Windows would not ask anything. This keeps the drag awake.
        if (hook != IntPtr.Zero) timer = Native.SetTimer(IntPtr.Zero, UIntPtr.Zero, Beat, IntPtr.Zero);
    }

    public void Dispose()
    {
        Off();
        if (timer != UIntPtr.Zero) Native.KillTimer(IntPtr.Zero, timer);
        if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
    }

    IntPtr OnMessage(int code, IntPtr w, IntPtr l)
    {
        // An error must never travel into Windows, and the drag works without us.
        try { if (code >= 0 && w != IntPtr.Zero) Look(l); } catch (Exception e) { Log.Write("shift for an editor", e); }
        return Native.CallNextHookEx(hook, code, w, l);
    }

    void Look(IntPtr at)
    {
        var m = Marshal.PtrToStructure<Native.MSG>(at);
        if (m.Message == 0x113 && m.Hwnd == IntPtr.Zero && m.W == unchecked((IntPtr)(long)timer.ToUInt64())) { Tick(); return; }
        if (m.Message != Native.WM_MOUSEMOVE && m.Message != Native.WM_LBUTTONUP || Native.ClassOf(m.Hwnd) != "CLIPBRDWNDCLASS") return;
        last = m; var keys = m.W.ToInt64();
        // The pointer may have left since the last beat, and the next window must see the drag as it is. With Ctrl, the user has something else in mind.
        var was = on; if (on && (At(Pointer) == IntPtr.Zero || (keys & Control) != 0)) Off();
        if (!on && !was) return;
        m.W = Keys(keys); Marshal.StructureToPtr(m, at, false);
    }

    void Tick()
    {
        if (last.Hwnd == IntPtr.Zero) return;
        int now = Environment.TickCount; var was = on; if (Far(rested, Pointer)) { rested = Pointer; restedAt = now; }
        if (At(Pointer) == IntPtr.Zero || (last.W.ToInt64() & Control) != 0) Off();
        // A text that only passes by, or is dropped in full flight, stays as it was. Once on, it stays until the pointer leaves VS Code.
        else if (on || now - restedAt >= rest) Start();
        if (on || was) Native.PostMessageW(last.Hwnd, Native.WM_MOUSEMOVE, Keys(last.W.ToInt64()), last.L);
    }

    /// <summary>Windows writes in its messages what the thread believes, so ours has to be taken out again once it is over.</summary>
    IntPtr Keys(long keys) => new(on || Native.KeyDown(0x10) ? keys | Shift : keys & ~Shift);

    void Start() { if (!on) { on = true; since = Environment.TickCount; } Press(); }

    /// <summary>Tells this thread alone that Shift is down. Said again at each beat, because a real key let go meanwhile would undo it.</summary>
    void Press() { if (Native.GetKeyState(0x10) >= 0) { ours = true; Say(true); } }

    /// <summary>Takes it back. A Shift that the user really holds stays down.</summary>
    void Off() { on = false; if (ours) { ours = false; Say(Native.KeyDown(0x10)); } }

    static void Say(bool down) { var k = new byte[256]; if (Native.GetKeyboardState(k)) { k[0x10] = (byte)(down ? 0x80 : 0); Native.SetKeyboardState(k); } }

    /// <summary>The corner when Windows does not say, which is also what it then tells the other program.</summary>
    static Native.POINT Pointer => Native.GetCursorPos(out var p) ? p : default;

    static bool Far(Native.POINT a, Native.POINT b) => Math.Abs(a.X - b.X) > Still || Math.Abs(a.Y - b.Y) > Still;

    /// <summary>
    /// The button is up. Can the drop go ahead? VS Code needs a moment between seeing Shift and letting its panel receive anything.
    /// The hand may already be on its way elsewhere, and then the drop must not follow it.
    /// </summary>
    public bool Ready()
    {
        // A picture thrown in without stopping gets there too.
        letGo ??= Pointer; if (!on && rest == 0 && last.Hwnd != IntPtr.Zero && (last.W.ToInt64() & Control) == 0 && At(letGo.Value) != IntPtr.Zero) Start();
        return !on || Environment.TickCount - since >= Settle || Far(letGo.Value, Pointer);
    }
}
