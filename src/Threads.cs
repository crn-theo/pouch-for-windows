using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pouch;

/// <summary>A bare Win32 window that hands its messages to a function. Return null to let Windows handle the message.</summary>
sealed class RawWindow
{
    public delegate IntPtr? Handler(uint msg, IntPtr w, IntPtr l);

    // One shared procedure, kept alive for the whole life of the program.
    static readonly Native.WndProc Shared = Dispatch;
    static readonly ConcurrentDictionary<IntPtr, RawWindow> Live = new();
    static readonly HashSet<string> Classes = new();
    [ThreadStatic] static RawWindow creating;

    public static readonly IntPtr MessageOnly = new(-3);
    readonly Handler handler;
    public IntPtr Handle { get; private set; }

    public RawWindow(string cls, IntPtr parent, uint style, uint ex, Handler handler, string title = "Pouch")
    {
        this.handler = handler;
        lock (Classes)
        {
            if (Classes.Add(cls))
            {
                var c = new Native.WNDCLASSEX { Size = Marshal.SizeOf<Native.WNDCLASSEX>(), Proc = Shared, ClassName = cls };
                Native.RegisterClassExW(ref c);
            }
        }
        creating = this;
        try { Handle = Native.CreateWindowExW(ex, cls, title, style, 0, 0, 1, 1, parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); }
        finally { creating = null; }
    }

    static IntPtr Dispatch(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        if (!Live.TryGetValue(h, out var win) && (win = creating) != null) { win.Handle = h; Live[h] = win; }
        IntPtr? r = null;
        try { r = win?.handler(m, w, l); }
        catch (Exception e) { Log.Write("window message 0x" + m.ToString("X"), e); }
        // A window whose parent process died gets this message and not WM_DESTROY.
        if (m == Native.WM_NCDESTROY && win != null) { Live.TryRemove(h, out _); win.Handle = IntPtr.Zero; }
        return r ?? Native.DefWindowProcW(h, m, w, l);
    }

    public void Destroy() { if (Handle != IntPtr.Zero) Native.DestroyWindow(Handle); }
}

/// <summary>A thread with its own message loop. Posting work to it never waits, and work still runs while a drag is in progress.</summary>
sealed class MessageThread : IDisposable
{
    readonly ConcurrentQueue<Action> queue = new();
    readonly Thread thread;
    RawWindow box;
    uint id;

    /// <summary>Hidden window of the thread, usable as an owner or a listener.</summary>
    public IntPtr Window => box.Handle;

    public MessageThread(string name, RawWindow.Handler handler = null)
    {
        using var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            Native.OleInitialize(IntPtr.Zero);
            id = Native.GetCurrentThreadId();
            box = new RawWindow("Pouch.Box", RawWindow.MessageOnly, 0, 0, (m, w, l) =>
            {
                if (m != Native.WM_APP) return handler?.Invoke(m, w, l);
                while (queue.TryDequeue(out var job)) try { job(); } catch (Exception e) { Log.Write("work on " + name, e); }
                return IntPtr.Zero;
            });
            ready.Set();
            while (Native.GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) { Native.TranslateMessage(ref m); Native.DispatchMessageW(ref m); }
            box.Destroy(); Native.OleUninitialize();
        }) { IsBackground = true, Name = name };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); ready.Wait();
    }

    public void Post(Action job) { queue.Enqueue(job); Native.PostMessageW(box.Handle, Native.WM_APP, IntPtr.Zero, IntPtr.Zero); }

    public void Dispose() => Native.PostThreadMessageW(id, 0x12 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
}
