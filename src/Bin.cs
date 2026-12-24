using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Pouch;

/// <summary>
/// Sends files to the Recycle Bin, and only there. Where there is no bin, on a server or a USB key, Windows would erase
/// them for good without a word. We look at what it is about to do and refuse.
/// </summary>
static class Bin
{
    const uint Recyclable = 0x80, Undo = 0x40, Silent = 0x614, RecycleOnly = 0x80000;
    const int Refused = unchecked((int)0x80004004);

    /// <summary>Call from a thread with a message loop. "allow" gets what Windows intends to do, for tests.</summary>
    public static void Send(IEnumerable<string> paths, Func<uint, bool> allow = null)
    {
        var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
        op.SetOperationFlags(Undo | Silent | RecycleOnly);
        var guard = new Guard { Allow = allow ?? (flags => (flags & Recyclable) != 0) };
        op.Advise(guard, out var cookie); var any = false;
        foreach (var p in paths) if (SHCreateItemFromParsingName(p, IntPtr.Zero, typeof(IShellItem).GUID, out var item) == 0) { op.DeleteItem(item, null); any = true; }
        if (any) op.PerformOperations();
        op.Unadvise(cookie); GC.KeepAlive(guard);
    }

    sealed class Guard : ISink
    {
        public Func<uint, bool> Allow;
        public int PreDeleteItem(uint flags, IntPtr item) => Allow(flags) ? 0 : Refused;
        public int StartOperations() => 0; public int FinishOperations(int r) => 0;
        public int PreRenameItem(uint f, IntPtr i, IntPtr n) => 0; public int PostRenameItem(uint f, IntPtr i, IntPtr n, int r, IntPtr c) => 0;
        public int PreMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n) => 0; public int PostMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n, int r, IntPtr c) => 0;
        public int PreCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n) => 0; public int PostCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n, int r, IntPtr c) => 0;
        public int PostDeleteItem(uint f, IntPtr i, int r, IntPtr c) => 0;
        public int PreNewItem(uint f, IntPtr d, IntPtr n) => 0; public int PostNewItem(uint f, IntPtr d, IntPtr n, IntPtr t, uint a, int r, IntPtr c) => 0;
        public int UpdateProgress(uint total, uint done) => 0; public int ResetTimer() => 0; public int PauseTimer() => 0; public int ResumeTimer() => 0;
    }

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem { }

    // Only the few methods we call have a real signature, the others keep the table in order.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(ISink sink, out uint cookie); void Unadvise(uint cookie); void SetOperationFlags(uint flags);
        void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void a10(); void a11(); void a12(); void a13(); void a14(); void a15();
        void DeleteItem(IShellItem item, ISink sink); void a17(); void a18();
        [PreserveSig] int PerformOperations();
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISink
    {
        [PreserveSig] int StartOperations(); [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint f, IntPtr i, IntPtr n); [PreserveSig] int PostRenameItem(uint f, IntPtr i, IntPtr n, int r, IntPtr c);
        [PreserveSig] int PreMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n); [PreserveSig] int PostMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n, int r, IntPtr c);
        [PreserveSig] int PreCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n); [PreserveSig] int PostCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n, int r, IntPtr c);
        [PreserveSig] int PreDeleteItem(uint f, IntPtr i); [PreserveSig] int PostDeleteItem(uint f, IntPtr i, int r, IntPtr c);
        [PreserveSig] int PreNewItem(uint f, IntPtr d, IntPtr n); [PreserveSig] int PostNewItem(uint f, IntPtr d, IntPtr n, IntPtr t, uint a, int r, IntPtr c);
        [PreserveSig] int UpdateProgress(uint total, uint done); [PreserveSig] int ResetTimer(); [PreserveSig] int PauseTimer(); [PreserveSig] int ResumeTimer();
    }
}
