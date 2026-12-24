using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;

namespace Pouch;

/// <summary>What one can do with files, on the wall and on a card. The words are the same everywhere, each place does it its own way.</summary>
static class Menus
{
    /// <summary>"keys" shows the shortcuts, where there is a keyboard to use them.</summary>
    public static ContextMenu Of(Core core, IReadOnlyList<Item> items, bool keys, Action copy, Action<PathStyle> copyPath, Action copyText, Action open, Action reveal, Action<bool> pin, Action remove, Action recycle, Action mark)
    {
        var many = items.Count > 1; var m = new ContextMenu();
        void Add(string text, Action go, string key = "") { var x = new MenuItem { Header = text, InputGestureText = keys ? key : "" }; x.Click += (_, _) => go(); m.Items.Add(x); }
        Add(many ? "Copy " + items.Count + " files" : "Copy", copy, "Ctrl+C"); Add(many ? "Copy " + items.Count + " paths" : "Copy path", () => copyPath(core.Settings.PathStyle), "Ctrl+Shift+C");
        if (core.HasWsl) Add(many ? "Copy WSL paths" : "Copy WSL path", () => copyPath(PathStyle.Wsl));
        if (items.Any(Core.HasWords)) Add("Copy text", copyText, "Ctrl+T");
        if (Core.CanMark(items)) Add("Mark a spot", mark, "Ctrl+M");
        m.Items.Add(new Separator());
        if (!many) { Add("Open", open, "Ctrl+O"); Add("Show in folder", reveal); }
        var on = items.Any(x => !x.Pinned); Add(on ? "Pin" : "Unpin", () => pin(on), "Ctrl+P"); m.Items.Add(new Separator());
        Add("Remove from list", remove, "Del"); Add("Move to Recycle Bin", recycle); return m;
    }
}
