using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Pouch;

static class Program
{
#if !TEST
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains(Scribe.Flag)) return Scribe.Serve();
        var custom = args.SkipWhile(a => a != "--data").Skip(1).FirstOrDefault();
        var data = custom ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pouch");
        var name = "Pouch" + (custom == null ? "" : " " + custom.ToLowerInvariant().GetHashCode().ToString("X8"));
        if (args.Contains("--quit")) { Tell(name, Core.QuitMessage); return 0; }
        // Only one Pouch at a time. Starting it again simply opens the one already there, unless this one is newer: then it takes its place.
        using var one = new Mutex(true, @"Local\" + name + ".Running", out var first);
        var after = !first && Newer(name) && Replace(one, name); if (!first && !after) { Tell(name, Core.OpenMessage); return 0; }
        // Our windows are small: drawing them without the graphics card is just as smooth and halves the memory.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = MakeApp();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Release(); Log.Write("fatal", e.ExceptionObject as Exception); };
        app.DispatcherUnhandledException += (_, e) => { Log.Write("interface", e.Exception); e.Handled = true; };
        var core = new Core(data, name);
        var code = 0; app.Dispatcher.BeginInvoke(new Action(() =>
        {
            // Half started would be worse than not at all: running, invisible, and in the way of the next attempt.
            // Whoever starts a newer one sees what starting it always shows: the panel.
            try { core.Start(); if (after) Tell(name, Core.OpenMessage); }
            catch (Exception e) { Log.Release(); Log.Write("starting", e); MessageBox.Show("Pouch could not start. The reason is in " + Log.Target, "Pouch"); Core.EndLoop(code = 1); }
        }));
        // Not app.Run: with it, WPF closes the program as soon as Windows asks whether the session may end. Another program can still say no,
        // and Pouch would be gone. Core.OnHost waits for the decision.
        System.Windows.Threading.Dispatcher.Run(); return code;
    }

    /// <summary>True when the file of the one that runs says an older version. When it cannot be asked, it stays.</summary>
    static bool Newer(string name)
    {
        static Version Of(string file) { var v = FileVersionInfo.GetVersionInfo(file); return new(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart); }
        try { using var p = Process.GetProcessById((int)Native.ProcessOf(Native.FindWindowW("PouchHost", name))); return Of(Native.OwnPath()) > Of(p.MainModule.FileName); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { return false; }
    }

    /// <summary>Asks the older one to quit, and waits until it has saved its list and is gone.</summary>
    static bool Replace(Mutex one, string name) { Tell(name, Core.QuitMessage); try { return one.WaitOne(8000); } catch (AbandonedMutexException) { return true; } }

    static void Tell(string name, uint message)
    {
        var h = Native.FindWindowW("PouchHost", name); if (h == IntPtr.Zero) return;
        // We were just started by the user, so we may come to the front. We pass that right on.
        Native.AllowSetForegroundWindow(Native.ProcessOf(h)); Native.PostMessageW(h, message, IntPtr.Zero, IntPtr.Zero);
    }
#endif

    public static Application MakeApp(bool? dark = null)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Look.Apply(app.Resources, dark); app.Resources.MergedDictionaries.Add(Look.Load<ResourceDictionary>(Embedded.Look));
        return app;
    }
}
