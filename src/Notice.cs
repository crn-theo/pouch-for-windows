using System;
using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace Pouch;

/// <summary>What Windows says by itself when a capture is made. Pouch looks at that choice and shows where it is made, it never makes it.</summary>
static class Notice
{
    const string Root = @"Software\Microsoft\Windows\CurrentVersion\", All = Root + "PushNotifications", Captures = Root + @"Notifications\Settings\Microsoft.ScreenSketch_8wekyb3d8bbwe!App";

    /// <summary>What is written there, null for nothing. Only ever read. Tests put their own.</summary>
    internal static Func<string, string, object> Read = (key, name) =>
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(key); return k?.GetValue(name); } catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return null; }
    };

    /// <summary>True when Windows shows a notification of its own for each capture. It does until somebody turns it off, there or for all programs.</summary>
    public static bool Announces => Read(Captures, "Enabled") is not 0 && Read(All, "ToastEnabled") is not 0;

    /// <summary>Opens the page of Windows where it is turned off. Tests put their own.</summary>
    internal static Action Open = () => { try { Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true })?.Dispose(); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { Log.Write("notifications page", e); } };
}
