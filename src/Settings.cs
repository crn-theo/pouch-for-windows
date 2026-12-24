using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Input;

namespace Pouch;

enum HoverOpen { Never, Latest, Always }
enum FloatCorner { NearChip, BottomRight, BottomLeft, TopRight }
enum PathStyle { Windows, Slash, Wsl }

/// <summary>User settings, kept in a readable text file: one "Name = value" per line.</summary>
sealed class Settings
{
    // Opening
    public string Hotkey { get; set; } = "Win+Alt+V";
    /// <summary>What comes out when the pointer rests on the pocket: nothing, the latest file, or the whole panel.</summary>
    public HoverOpen Hover { get; set; } = HoverOpen.Latest;

    // Floating preview
    public bool FloatScreenshots { get; set; } = true;
    public bool FloatFiles { get; set; } = true;
    public int FloatSeconds { get; set; } = 6;
    public FloatCorner FloatCorner { get; set; } = FloatCorner.NearChip;

    // Taskbar chip
    public bool ShowChip { get; set; } = true;
    public bool ChipLabel { get; set; } = true;

    // What goes into the pocket
    public bool WatchScreenshots { get; set; } = true;
    public bool WatchDownloads { get; set; } = true;
    public bool WatchCopies { get; set; } = false;
    public string ScreenshotFolder { get; set; } = "";
    public string ExtraFolders { get; set; } = "";
    public int KeepCount { get; set; } = 300;

    // Copying
    public PathStyle PathStyle { get; set; } = PathStyle.Windows;
    public bool TerminalPaste { get; set; } = true;

    public bool FirstRun { get; set; } = true;

    static readonly PropertyInfo[] Props = typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite).ToArray();

    /// <summary>True when the file exists but could not be read: nothing is saved over it until the next start.</summary>
    bool unreadable;

    public static Settings Load(string file)
    {
        var s = new Settings();
        try { if (!s.Fill(Files.Read(file))) s.Fill(Files.Read(file + ".bak")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("reading settings", e); s.unreadable = true; s.FirstRun = false; }
        s.Clamp();
        return s;
    }

    /// <summary>False when there is not one line we understand, for example after a power cut.</summary>
    bool Fill(string text)
    {
        var any = false;
        foreach (var line in (text ?? "").Split('\n'))
        {
            var i = line.IndexOf('=');
            if (i <= 0) continue;
            var p = Props.FirstOrDefault(x => x.Name.Equals(line.Substring(0, i).Trim(), StringComparison.OrdinalIgnoreCase));
            if (p != null && TryParse(p.PropertyType, line.Substring(i + 1).Trim(), out var v)) { p.SetValue(this, v); any = true; }
        }
        return any;
    }

    static bool TryParse(Type t, string text, out object v)
    {
        v = null;
        if (t == typeof(string)) { v = text; return true; }
        if (t == typeof(bool)) { if (!bool.TryParse(text, out var b)) return false; v = b; return true; }
        if (t == typeof(int)) { if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return false; v = n; return true; }
        try { v = Enum.Parse(t, text, true); return Enum.IsDefined(t, v); }
        catch (Exception e) when (e is ArgumentException or OverflowException) { return false; }
    }

    /// <summary>A file edited by hand must never make the app unusable.</summary>
    public void Clamp()
    {
        FloatSeconds = Math.Max(2, Math.Min(120, FloatSeconds));
        KeepCount = Math.Max(10, Math.Min(500, KeepCount));
        if (Hotkey.Length > 0 && Shortcut.Parse(Hotkey) == null) Hotkey = "Win+Alt+V";
        ScreenshotFolder = Files.CleanFolder(ScreenshotFolder);
    }

    public void Save(string file)
    {
        if (unreadable) return;
        var b = new StringBuilder("# Pouch settings\r\n");
        foreach (var p in Props) b.Append(p.Name).Append(" = ").Append(Convert.ToString(p.GetValue(this), CultureInfo.InvariantCulture)).Append("\r\n");
        Files.WriteAtomic(file, b.ToString());
    }

    public IEnumerable<string> ExtraFolderList => ExtraFolders.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(Files.CleanFolder).Where(x => x.Length > 0);
}

/// <summary>A global keyboard shortcut written the way people say it: "Win+Alt+V".</summary>
sealed class Shortcut
{
    public const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

    public uint Mods { get; private set; }
    public uint Vk { get; private set; }

    /// <summary>Null when the combination cannot be a global shortcut.</summary>
    public static Shortcut From(uint mods, uint vk) => IsUsable(mods, vk) ? new Shortcut { Mods = mods, Vk = vk } : null;

    /// <summary>Needs a real key plus Ctrl, Alt or Win. Function keys may stand alone.</summary>
    static bool IsUsable(uint mods, uint vk)
    {
        if (vk is 0 or 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5)) return false;
        return vk is >= 0x70 and <= 0x87 || (mods & (Alt | Ctrl | Win)) != 0;
    }

    /// <summary>What people press all day in other programs, like Ctrl+C, F5 or Alt+F4: it would not reach them any more. Asked for new keys only, whoever wrote it in the file wants it.</summary>
    public bool IsNeeded => Mods switch
    {
        Ctrl => Vk is 0x08 or 0x09 or 0x0D or (>= 0x21 and <= 0x28) or 0x2D or 0x2E or (>= 0x30 and <= 0x5A),
        Alt => Vk is 0x09 or 0x0D or 0x1B or (>= 0x21 and <= 0x28) or 0x73,
        0 or Shift => Vk < 0x7C,
        _ => false,
    };

    public static Shortcut Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        uint mods = 0, vk = 0;
        foreach (var raw in text.Split('+'))
        {
            var t = raw.Trim();
            switch (t.ToLowerInvariant())
            {
                case "win": mods |= Win; continue;
                case "ctrl": mods |= Ctrl; continue;
                case "alt": mods |= Alt; continue;
                case "shift": mods |= Shift; continue;
                case "space": vk = 0x20; continue;
                case "enter": vk = 0x0D; continue;
            }
            if (t.Length == 1 && t[0] < 128 && char.IsLetterOrDigit(t[0])) { vk = char.ToUpperInvariant(t[0]); continue; }
            if (t.StartsWith("#", StringComparison.Ordinal) && uint.TryParse(t.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) && hex < 256) { vk = hex; continue; }
            if (t.Length > 1 && !char.IsDigit(t[0]) && Enum.TryParse<Key>(t, true, out var k)) { vk = (uint)KeyInterop.VirtualKeyFromKey(k); continue; }
            return null;
        }
        return From(mods, vk);
    }

    static string KeyName(uint vk)
    {
        if (vk == 0x20) return "Space";
        if (vk == 0x0D) return "Enter";
        if (vk is (>= 0x30 and <= 0x39) or (>= 0x41 and <= 0x5A)) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);
        return "#" + vk.ToString("X2", CultureInfo.InvariantCulture);
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if ((Mods & Win) != 0) parts.Add("Win");
        if ((Mods & Ctrl) != 0) parts.Add("Ctrl");
        if ((Mods & Alt) != 0) parts.Add("Alt");
        if ((Mods & Shift) != 0) parts.Add("Shift");
        parts.Add(KeyName(Vk));
        return string.Join("+", parts);
    }

    /// <summary>The keys that Windows names in its own language, and often after another one: Page Down after the 3 of the number pad, the one that mutes the sound after the D.</summary>
    static string Known(uint vk) => vk switch { 0x08 => "Backspace", 0x09 => "Tab", 0x13 => "Pause", 0x1B => "Esc", 0x21 => "Page Up", 0x22 => "Page Down", 0x23 => "End", 0x24 => "Home", 0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down", 0x2C => "Print Screen", 0x2D => "Insert", 0x2E => "Delete", 0x5D => "Menu", 0x6F => "/", 0x90 => "Num Lock", >= 0xA6 and <= 0xB7 => "Media key", _ => null };

    /// <summary>One label per key, as printed on this keyboard.</summary>
    public IEnumerable<string> Labels()
    {
        foreach (var p in ToString().Split('+'))
        {
            if (!p.StartsWith("#", StringComparison.Ordinal)) { yield return p; continue; }
            var s = new StringBuilder(64);
            yield return Known(Vk) ?? (Native.GetKeyNameTextW((int)(Native.MapVirtualKeyW(Vk, 0) << 16), s, 64) > 0 ? s.ToString() : p);
        }
    }
}

static class Files
{
    /// <summary>Reads a small file that an antivirus or a backup may hold for a moment. Null when there is none, throws when it stays out of reach.</summary>
    public static string Read(string file)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(s, Encoding.UTF8);
                return r.ReadToEnd();
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (tries == 12) throw; Thread.Sleep(80); }
        }
    }

    /// <summary>Writes next to the target, down to the disk, then swaps. A power cut never leaves half a file, and the previous version stays as ".bak".</summary>
    public static void WriteAtomic(string file, string text, int tries = 3)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        var tmp = file + ".tmp"; var bytes = new UTF8Encoding(false).GetBytes(text);
        using (var s = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { s.Write(bytes, 0, bytes.Length); s.Flush(true); }
        // A backup, an index or an antivirus may be reading the old one just now.
        for (; ; tries--) try { if (File.Exists(file)) File.Replace(tmp, file, file + ".bak", true); else File.Move(tmp, file); return; } catch (IOException) when (tries > 1) { Thread.Sleep(30); }
    }

    /// <summary>A folder typed by hand may come with quotes or with characters Windows refuses.</summary>
    public static string CleanFolder(string text)
    {
        var t = (text ?? "").Trim().Trim('"').Trim();
        return t.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ? "" : t;
    }

    /// <summary>On a server or a mapped drive, where a simple question can take many seconds to be answered.</summary>
    public static bool IsRemote(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        return path.Length > 2 && path[1] == ':' && Native.GetDriveTypeW(path.Substring(0, 2) + "\\") == 4;
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>Really gone, as opposed to a drive that is unplugged or a server that does not answer.</summary>
    public static bool IsGone(string path, bool pinned)
    {
        if (Exists(path)) return false;
        string root;
        try { root = Path.GetPathRoot(path); } catch (ArgumentException) { return true; }
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return false;
        // A letter can come back with another key behind it: what was pinned waits for its own.
        return !pinned || Native.GetDriveTypeW(root) == 3;
    }
}
