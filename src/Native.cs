using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Pouch;

/// <summary>Everything that talks straight to Windows. No logic in here.</summary>
static class Native
{
    public delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
    public delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public RECT(int l, int t, int r, int b) { Left = l; Top = t; Right = r; Bottom = b; }
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public bool Contains(POINT p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
        public bool Meets(RECT o) => Left < o.Right && o.Left < Right && Top < o.Bottom && o.Top < Bottom;
        public POINT Centre => new((Left + Right) / 2, (Top + Bottom) / 2);
        public override string ToString() => $"{Left},{Top} {Width}x{Height}";
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int W, H; public SIZE(int w, int h) { W = w; H = h; } }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG { public IntPtr Hwnd; public uint Message; public IntPtr W; public IntPtr L; public uint Time; public POINT Pt; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAP { public int Type, Width, Height, WidthBytes; public short Planes, BitsPixel; public IntPtr Bits; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASSEX
    {
        public int Size; public uint Style; public WndProc Proc; public int ClsExtra, WndExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string MenuName, ClassName;
        public IntPtr IconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TRACKMOUSEEVENT { public int Size; public uint Flags; public IntPtr Hwnd; public uint HoverTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT { public uint Vk, Scan, Flags, Time; public IntPtr Extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint Type; public KEYBDINPUT Key; public long Pad; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 8)]
    public struct SHFILEOPSTRUCT
    {
        public IntPtr Hwnd; public uint Func;
        [MarshalAs(UnmanagedType.LPWStr)] public string From, To;
        public ushort Flags; public bool Aborted; public IntPtr Map;
        [MarshalAs(UnmanagedType.LPWStr)] public string Title;
    }

    // --- windows
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern ushort RegisterClassExW(ref WNDCLASSEX c);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32")] public static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32")] public static extern int GetMessageW(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32")] public static extern bool PeekMessageW(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32")] public static extern uint MsgWaitForMultipleObjectsEx(uint n, IntPtr[] handles, uint ms, uint mask, uint flags);
    [DllImport("user32")] public static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32")] public static extern IntPtr DispatchMessageW(ref MSG m);
    [DllImport("user32")] public static extern void PostQuitMessage(int code);
    [DllImport("user32", SetLastError = true)] public static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32")] public static extern bool PostThreadMessageW(uint thread, uint m, IntPtr w, IntPtr l);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeoutW(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeoutW(IntPtr h, uint m, IntPtr w, string l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeoutW(IntPtr h, uint m, IntPtr w, StringBuilder l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32", SetLastError = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32")] public static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
    [DllImport("user32")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, string title);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32")] public static extern IntPtr GetDesktopWindow();
    [DllImport("user32")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    [DllImport("user32")] public static extern IntPtr GetAncestor(IntPtr h, uint flag);
    [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32")] public static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("user32")] public static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("shcore")] public static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
    [DllImport("user32")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(IntPtr m, ref MONITORINFO i);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessageW(string s);
    [DllImport("user32")] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLENDFUNCTION f, uint flags);
    [DllImport("user32")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc p, uint pid, uint tid, uint flags);
    [DllImport("user32")] public static extern bool UnhookWinEvent(IntPtr h);
    delegate bool ScreenProc(IntPtr m, IntPtr dc, IntPtr r, IntPtr l);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, ScreenProc p, IntPtr l);

    // --- mouse, keyboard
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32")] public static extern UIntPtr SetTimer(IntPtr h, UIntPtr id, uint ms, IntPtr proc);
    [DllImport("user32")] public static extern bool KillTimer(IntPtr h, UIntPtr id);
    [DllImport("user32")] public static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32")] public static extern bool ReleaseCapture();
    [DllImport("user32")] public static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
    [DllImport("user32")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32")] public static extern IntPtr SetCursor(IntPtr c);
    [DllImport("user32")] public static extern IntPtr LoadCursorW(IntPtr inst, IntPtr id);
    [DllImport("user32")] public static extern short GetKeyState(int vk);
    [DllImport("user32")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")] public static extern bool GetKeyboardState([Out] byte[] k);
    [DllImport("user32")] public static extern bool SetKeyboardState(byte[] k);
    [DllImport("user32", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] public static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32", SetLastError = true)] public static extern IntPtr SetWindowsHookExW(int id, HookProc p, IntPtr mod, uint thread);
    [DllImport("user32")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetKeyNameTextW(int l, StringBuilder s, int n);
    [DllImport("user32")] public static extern uint MapVirtualKeyW(uint code, uint type);
    [DllImport("user32")] static extern bool GetLastInputInfo([In, Out] uint[] sizeAndTime);
    /// <summary>Seconds since anybody touched the mouse, the keyboard or the screen.</summary>
    public static double Calm() { var i = new uint[] { 8, 0 }; return GetLastInputInfo(i) ? unchecked((uint)Environment.TickCount - i[1]) / 1000.0 : 0; }

    // --- clipboard
    [DllImport("user32", SetLastError = true)] public static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32", SetLastError = true)] public static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32")] public static extern bool CloseClipboard();
    [DllImport("user32")] public static extern bool EmptyClipboard();
    [DllImport("user32", SetLastError = true)] public static extern IntPtr SetClipboardData(uint f, IntPtr h);
    [DllImport("user32")] public static extern IntPtr GetClipboardData(uint f);
    [DllImport("user32")] public static extern bool IsClipboardFormatAvailable(uint f);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern uint RegisterClipboardFormatW(string s);
    [DllImport("user32")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")] public static extern IntPtr GetClipboardOwner();
    [DllImport("kernel32")] public static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
    [DllImport("kernel32")] public static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32")] public static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32")] public static extern UIntPtr GlobalSize(IntPtr h);
    [DllImport("kernel32")] public static extern IntPtr GlobalFree(IntPtr h);

    // --- drawing
    [DllImport("gdi32")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32", EntryPoint = "GetObjectW")] public static extern int GetObject(IntPtr h, int n, out BITMAP b);
    [DllImport("dwmapi")] public static extern int DwmFlush();
    [DllImport("user32")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")] public static extern int DwmGetWindowRect(IntPtr h, int attr, out RECT v, int size);
    [DllImport("dwmapi")] public static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref RECT margins);

    // --- system
    [DllImport("kernel32")] public static extern uint GetCurrentThreadId();
    [DllImport("kernel32")] static extern uint GetCurrentProcessId();
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern uint GetDriveTypeW(string root);
    [DllImport("advapi32")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32")] static extern bool GetTokenInformation(IntPtr token, int what, out int value, int size, out int used);
    [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32")] static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, [Out] uint[] info);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder s, ref int n);
    [DllImport("kernel32")] public static extern uint SetErrorMode(uint mode);
    /// <summary>Where this program is now: it can be moved while it runs.</summary>
    public static string OwnPath() { var s = new StringBuilder(1024); var n = s.Capacity; return QueryFullProcessImageNameW((IntPtr)(-1), 0, s, ref n) ? s.ToString() : System.Reflection.Assembly.GetExecutingAssembly().Location; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out string path);
    [DllImport("shell32", CharSet = CharSet.Unicode)] public static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);
    [DllImport("shell32", CharSet = CharSet.Unicode)] public static extern IntPtr ILCreateFromPathW(string path);
    [DllImport("shell32")] public static extern void ILFree(IntPtr pidl);
    [DllImport("shell32")] public static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint n, IntPtr[] items, uint flags);
    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)]
    public static extern void SHCreateItemFromParsingName(string path, IntPtr ctx, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
    [DllImport("shell32")] public static extern int SHCreateShellItemArrayFromIDLists(uint n, IntPtr[] pidls, [MarshalAs(UnmanagedType.Interface)] out IShellItemArray array);
    [DllImport("shell32")] public static extern int SHDoDragDrop(IntPtr h, IDataObject data, IDropSource source, uint allowed, out uint effect);
    [DllImport("shell32")] public static extern int SHQueryUserNotificationState(out int state);
    [DllImport("ole32")] public static extern int RegisterDragDrop(IntPtr h, IDropTarget target);
    [DllImport("ole32")] public static extern int RevokeDragDrop(IntPtr h);
    [DllImport("shell32", CharSet = CharSet.Unicode)] public static extern uint DragQueryFileW(IntPtr drop, uint i, StringBuilder s, uint n);
    [DllImport("ole32")] public static extern int OleInitialize(IntPtr r);
    [DllImport("ole32")] public static extern void OleUninitialize();
    [DllImport("ole32")] public static extern void ReleaseStgMedium(ref STGMEDIUM m);
    [DllImport("ole32")] static extern int CoCreateInstance(ref Guid cls, IntPtr outer, uint context, ref Guid iid, out IntPtr o);
    [DllImport("kernel32")] static extern bool GetSystemPowerStatus([Out] byte[] status);
    /// <summary>False only when the battery alone feeds the computer.</summary>
    public static bool Plugged { get { var s = new byte[12]; return !GetSystemPowerStatus(s) || s[0] != 0; } }
    [DllImport("kernel32")] static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint what, byte[] ask, int asked, [Out] byte[] answer, int room, out int got, IntPtr later);
    /// <summary>How the disk behind a letter is connected, see STORAGE_BUS_TYPE: 7 is USB, 12 a memory card. 0 when it does not say. A disk in a USB case calls itself a fixed one, only this tells.</summary>
    public static int BusOf(char letter) { using var h = CreateFileW(@"\\.\" + letter + ":", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); var a = new byte[1024]; return !h.IsInvalid && DeviceIoControl(h, 0x2D1400, new byte[12], 12, a, a.Length, out var n, IntPtr.Zero) && n >= 32 ? BitConverter.ToInt32(a, 28) : 0; }

    /// <summary>
    /// Creates a Windows object for the current thread alone. For some of them, like the drag pictures, Windows hands out one and the same
    /// object, and .NET would then reuse the wrapper made on another thread, on which every call fails.
    /// </summary>
    public static T Create<T>(string cls) where T : class
    {
        Guid c = new(cls), i = typeof(T).GUID; Marshal.ThrowExceptionForHR(CoCreateInstance(ref c, IntPtr.Zero, 1, ref i, out var p));
        try { return (T)Marshal.GetUniqueObjectForIUnknown(p); } finally { Marshal.Release(p); }
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap); }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemArray { [PreserveSig] int BindToHandler(IntPtr ctx, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object data); }

    [ComImport, Guid("00000121-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDropSource { [PreserveSig] int QueryContinueDrag(int escape, uint keys); [PreserveSig] int GiveFeedback(uint effect); }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDropTarget
    {
        [PreserveSig] int DragEnter(IDataObject data, uint keys, POINT p, ref uint effect);
        [PreserveSig] int DragOver(uint keys, POINT p, ref uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(IDataObject data, uint keys, POINT p, ref uint effect);
    }

    [ComImport, Guid("4657278B-411B-11D2-839A-00C04FD918D0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDropTargetHelper
    {
        [PreserveSig] int DragEnter(IntPtr h, IDataObject data, ref POINT p, uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int DragOver(ref POINT p, uint effect);
        [PreserveSig] int Drop(IDataObject data, ref POINT p, uint effect);
        [PreserveSig] int Show(bool show);
    }

    [ComImport, Guid("83E07D0D-0C5F-4163-BF1A-60B274051E40"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDragSourceHelper2
    {
        [PreserveSig] int InitializeFromBitmap(ref SHDRAGIMAGE image, IDataObject data);
        [PreserveSig] int InitializeFromWindow(IntPtr h, IntPtr p, IDataObject data);
        [PreserveSig] int SetFlags(uint flags);
    }

    [StructLayout(LayoutKind.Sequential)] public struct SHDRAGIMAGE { public SIZE Size; public POINT Offset; public IntPtr Bitmap; public uint ColorKey; }

    public const string DragPictures = "4657278A-411B-11d2-839A-00C04FD918D0";
    public static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
    public static readonly Guid Screenshots = new("B7BEDE81-DF94-4682-A7D8-57A52620B86F");
    public static readonly Guid Pictures = new("33E28130-4E1E-4676-835A-98395C3BC3BB");

    public const uint WM_CLIPBOARDUPDATE = 0x31D, WM_HOTKEY = 0x312, WM_SETTINGCHANGE = 0x1A, WM_DISPLAYCHANGE = 0x7E,
        WM_POWERBROADCAST = 0x218, WM_THEMECHANGED = 0x31A, WM_DPICHANGED = 0x2E0, WM_MOUSEMOVE = 0x200, WM_MOUSEWHEEL = 0x20A, WM_LBUTTONDOWN = 0x201,
        WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205, WM_MBUTTONUP = 0x208, WM_MOUSELEAVE = 0x2A3, WM_DESTROY = 2, WM_NCDESTROY = 0x82,
        WM_MOUSEACTIVATE = 0x21, WM_SETCURSOR = 0x20, WM_USER = 0x400, WM_APP = 0x8000, WM_SETTEXT = 0xC, WM_GETTEXT = 0xD, WM_COMMAND = 0x111,
        WM_CAPTURECHANGED = 0x215, WM_CLOSE = 0x10;

    public const uint WS_CHILD = 0x40000000, WS_POPUP = 0x80000000, WS_VISIBLE = 0x10000000, WS_CLIPSIBLINGS = 0x04000000;
    public const uint WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 8, WS_EX_TRANSPARENT = 0x20;
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_HIDEWINDOW = 0x80, SWP_NOOWNERZORDER = 0x200;
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;

    public static string ClassOf(IntPtr h) { var s = new StringBuilder(256); GetClassNameW(h, s, 256); return s.ToString(); }

    /// <summary>The window's own wish to be seen. Unlike IsWindowVisible, stays true while its parent is hidden, for example a taskbar that slides away.</summary>
    public static bool IsShown(IntPtr h) => (GetWindowLongPtr(h, GWL_STYLE).ToInt64() & WS_VISIBLE) != 0;

    public static uint ProcessOf(IntPtr h) { GetWindowThreadProcessId(h, out var pid); return pid; }

    /// <summary>Program name without path or extension, or "" when Windows will not tell.</summary>
    public static string ProcessName(IntPtr h)
    {
        if (h == IntPtr.Zero) return "";
        var p = OpenProcess(0x1000, false, ProcessOf(h));
        if (p == IntPtr.Zero) return "";
        try
        {
            var s = new StringBuilder(1024); var n = s.Capacity;
            return QueryFullProcessImageNameW(p, 0, s, ref n) ? System.IO.Path.GetFileNameWithoutExtension(s.ToString()) : "";
        }
        finally { CloseHandle(p); }
    }

    /// <summary>This very process.</summary>
    public static readonly uint Me = GetCurrentProcessId();

    /// <summary>True for a program running as administrator: Windows silently drops the keys we would send to it.</summary>
    public static bool IsElevated(IntPtr h)
    {
        var p = OpenProcess(0x1000, false, ProcessOf(h));
        if (p == IntPtr.Zero) return true;
        try
        {
            if (!OpenProcessToken(p, 8, out var token)) return true;
            try { return GetTokenInformation(token, 20, out var on, 4, out _) && on != 0; } finally { CloseHandle(token); }
        }
        finally { CloseHandle(p); }
    }

    /// <summary>Tells a folder apart from another one that took its name. Null when it is not there.</summary>
    public static string FolderIdentity(string path)
    {
        using var h = CreateFileW(path, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        var i = new uint[13];
        return !h.IsInvalid && GetFileInformationByHandle(h, i) ? $"{i[7]}-{i[11]}-{i[12]}" : null;
    }

    public static string KnownFolder(Guid id) => SHGetKnownFolderPath(id, 0x4000, IntPtr.Zero, out var p) == 0 ? p : null;

    /// <summary>
    /// The notification that Windows is showing, null for none. It lies over everything, in the bottom right corner of the main screen, with its margins 396 wide at 100 %.
    /// </summary>
    public static Func<RECT?> Toast = () =>
    {
        for (var h = IntPtr.Zero; (h = FindWindowExW(IntPtr.Zero, h, "Windows.UI.Core.CoreWindow", null)) != IntPtr.Zero;)
            if (IsWindowVisible(h) && DwmGetWindowAttribute(h, 14, out var hidden, 4) == 0 && hidden == 0 && GetWindowRect(h, out var r) && r.Height > 40 && r.Width is > 200 and < 1200 && ProcessName(h) == "ShellExperienceHost" && MonitorAt(r.Centre) is { } m && Math.Abs(m.Monitor.Right - r.Right) < 8) return r;
        return null;
    };

    public static MONITORINFO MonitorAt(POINT p)
    {
        var i = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfoW(MonitorFromPoint(p, 2), ref i);
        return i;
    }

    /// <summary>The screen a taskbar belongs to. Its largest part can lie outside of it while it hides.</summary>
    public static MONITORINFO HomeOf(IntPtr bar)
    {
        var main = MonitorAt(new(0, 0)); var m = main.Monitor;
        if (!GetWindowRect(bar, out var r) || r.Left < m.Right && r.Right > m.Left && r.Top < m.Bottom && r.Bottom > m.Top) return main;
        return MonitorAt(new((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2));
    }

    /// <summary>Every screen there is.</summary>
    public static List<MONITORINFO> Screens()
    {
        var all = new List<MONITORINFO>(); EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) => { var i = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() }; if (GetMonitorInfoW(m, ref i)) all.Add(i); return true; }, IntPtr.Zero); return all;
    }

    public static double ScaleAt(POINT p) => GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out var x, out _) == 0 ? x / 96.0 : 1.0;

    public static bool KeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static void SetFlag(IntPtr h, int index, long bits, bool on)
    {
        var v = GetWindowLongPtr(h, index).ToInt64();
        var n = on ? v | bits : v & ~bits;
        if (n != v) SetWindowLongPtr(h, index, new IntPtr(n));
    }
}
