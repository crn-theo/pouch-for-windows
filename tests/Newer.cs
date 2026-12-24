using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Pouch;

/// <summary>A newer Pouch.exe takes the place of the one that runs. An older one, or the same, only opens its panel.</summary>
static partial class Live
{
    /// <summary>The same program, whose file says it is version 0.9.</summary>
    static string Aged(string exe, string to)
    {
        var b = File.ReadAllBytes(exe); var at = Enumerable.Range(0, b.Length - 16).Single(i => b[i] == 0xBD && b[i + 1] == 0x04 && b[i + 2] == 0xEF && b[i + 3] == 0xFE);
        BitConverter.GetBytes(9).CopyTo(b, at + 8); BitConverter.GetBytes(0).CopyTo(b, at + 12); File.WriteAllBytes(to, b); return to;
    }

    static void Newer(string exe)
    {
        Process Start(string file) => Process.Start(new ProcessStartInfo(file, "--data \"" + data + "\"") { UseShellExecute = false });
        var aged = Aged(exe, Path.Combine(Path.GetDirectoryName(data), "Aged.exe")); var old = app = Start(aged); Tests.Check(Until(() => Chip.Width > 0, 5000), "an older one runs"); File.WriteAllText(Path.Combine(inbox, "last.txt"), "x"); Tests.Check(Until(() => List.Contains("last.txt"), 4000), "with its list");
        File.Delete(Path.Combine(data, "items.tsv")); app = Start(exe); Tests.Check(old.WaitForExit(6000) && old.ExitCode == 0, "asked by a newer one, it quits"); Tests.Check(Until(() => Chip.Width > 0 && Windows() > 0, 6000), "the newer one takes its place and opens its panel"); Tests.Check(!app.HasExited && List.Contains("last.txt"), "with the list the older one saved on its way out");
        Tests.Check(Until(() => Windows() == 0, 6000), "the panel leaves"); using var again = Start(aged); Tests.Check(again.WaitForExit(4000) && Until(() => Windows() > 0, 3000) && !app.HasExited, "started again, the older one only opens the panel of the newer");
        Start(exe).WaitForExit(4000); Tests.Check(!app.HasExited, "and so does the same one"); Process.Start(new ProcessStartInfo(exe, "--quit --data \"" + data + "\"") { UseShellExecute = false })?.WaitForExit(3000); Tests.Check(app.WaitForExit(4000), "which quits like any other"); Tests.Check(!File.Exists(Path.Combine(data, "log.txt")), "and nothing is in the log");
    }
}
