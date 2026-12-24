using System;
using System.Collections.Generic;
using System.Linq;

namespace Pouch;

/// <summary>Turns a file path into the text people paste into a terminal, an editor or a chat with an AI.</summary>
static class PathText
{
    public static string Convert(string path, PathStyle style) => style switch
    {
        PathStyle.Slash => path.Replace('\\', '/'),
        PathStyle.Wsl => ToWsl(path),
        _ => path,
    };

    static string ToWsl(string path)
    {
        if (path.Length >= 3 && path[1] == ':' && char.IsLetter(path[0])) return "/mnt/" + char.ToLowerInvariant(path[0]) + path.Substring(2).Replace('\\', '/');
        foreach (var root in new[] { @"\\wsl.localhost\", @"\\wsl$\" })
        {
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            var i = path.IndexOf('\\', root.Length);
            return i < 0 ? "/" : path.Substring(i).Replace('\\', '/');
        }
        return path.Replace('\\', '/');
    }

    /// <summary>Quotes only when a shell would cut the path in two or read a character as a command.</summary>
    public static string Quote(string p)
    {
        if (p.All(c => char.IsLetterOrDigit(c) || "\\/:._-~+@".IndexOf(c) >= 0)) return p;
        // Inside double quotes, $ and ` are still read by PowerShell and bash. A Windows name never holds a double quote.
        return (p.IndexOf('$') >= 0 || p.IndexOf('`') >= 0) && p.IndexOf('\'') < 0 ? "'" + p + "'" : "\"" + p + "\"";
    }

    /// <summary>What the File name box of an Open window takes: every path between double quotes, even a single one.</summary>
    public static string ForPicker(IEnumerable<string> paths) => string.Join(" ", paths.Select(p => "\"" + p + "\""));

    public static string Join(IEnumerable<string> paths, PathStyle style) => string.Join(" ", paths.Select(p => Quote(Convert(p, style))));
}
