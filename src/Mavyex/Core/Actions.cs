using System.Windows.Input;

namespace Mavyex.Core;

/// <summary>Every user-triggerable command (actions.rs).</summary>
public enum Act
{
    Palette, FolderJump, SwitchPane, SwapPanes, MirrorToOther, NewTab, CloseTab, CloseOtherTabs, CloseTabsLeft,
    CloseTabsRight, ReopenTab, NextTab, PrevTab, Up, Back, Forward, Open, OpenInNewTab, Refresh, EditPath, Filter, Copy,
    Move, NewFolder, NewFile, Delete, DeletePermanent, Rename, Zip, ClipCopy, ClipCut, ClipPaste, CopyPath,
    CopyFolderPath, SelectAll, SelectNone, InvertSelection, ToggleSelect, ToggleHidden, SortName, SortExt, SortSize,
    SortDate, ToggleFavorite, Reveal, Properties, FolderProperties, ShowInFolder, ConnectSftp, SftpAlias, SftpChown,
    SftpPutty, FavoriteItem, SftpRoot, FtpRoot, FtpSettings, AdbRoot, ViewCycle, ViewDetails, ViewCompact, ViewGrid, ColExt, ColSize, ColDate,
    QuickLook, CompareToggle, SelectDiff, SyncToOther, TextCompare, EditFile, EditorSettings, Root, ExplorerHere,
    PowerShellHere, CmdHere, Terminal, ThemeCycle, ThemeSystem, ThemeLight, ThemeDark, Quit,
}

public sealed record Binding(ModifierKeys Mods, Key Key, Act Action);

public static class Actions
{
    /// <summary>Actions listed in the command palette (in display order).</summary>
    public static readonly Act[] PaletteActions =
    [
        Act.FolderJump, Act.Copy, Act.Move, Act.Rename, Act.Zip, Act.Delete, Act.DeletePermanent, Act.NewFolder, Act.NewFile,
        Act.ClipCopy, Act.ClipCut, Act.ClipPaste, Act.CopyPath, Act.CopyFolderPath, Act.NewTab, Act.CloseTab,
        Act.CloseOtherTabs, Act.CloseTabsLeft, Act.CloseTabsRight, Act.ReopenTab, Act.NextTab, Act.PrevTab, Act.SwitchPane,
        Act.SwapPanes, Act.MirrorToOther, Act.Up, Act.Back, Act.Forward, Act.Open, Act.OpenInNewTab, Act.Refresh,
        Act.EditPath, Act.Filter, Act.SelectAll, Act.SelectNone, Act.InvertSelection, Act.ToggleSelect, Act.ToggleHidden,
        Act.SortName, Act.SortExt, Act.SortSize, Act.SortDate, Act.ToggleFavorite, Act.Reveal, Act.Properties,
        Act.FolderProperties, Act.ShowInFolder, Act.ConnectSftp, Act.SftpAlias, Act.SftpChown, Act.SftpPutty,
        Act.FavoriteItem, Act.SftpRoot, Act.FtpRoot, Act.FtpSettings, Act.AdbRoot, Act.ViewCycle, Act.ViewDetails, Act.ViewCompact, Act.ViewGrid, Act.ColExt,
        Act.ColSize, Act.ColDate, Act.QuickLook, Act.CompareToggle, Act.SelectDiff, Act.SyncToOther, Act.TextCompare,
        Act.EditFile, Act.EditorSettings, Act.Root, Act.ExplorerHere, Act.Terminal, Act.PowerShellHere, Act.CmdHere,
        Act.ThemeCycle, Act.ThemeSystem, Act.ThemeLight, Act.ThemeDark, Act.Quit,
    ];

    public static string Name(Act a) => a switch
    {
        Act.Palette => "Command palette",
        Act.FolderJump => "Go to folder / path (favorites, frequent, recent)",
        Act.SwitchPane => "Switch active pane",
        Act.SwapPanes => "Swap left and right panes",
        Act.MirrorToOther => "Open this folder in the other pane",
        Act.NewTab => "New tab (duplicate current)",
        Act.CloseTab => "Close tab",
        Act.CloseOtherTabs => "Close other tabs",
        Act.CloseTabsLeft => "Close tabs to the left",
        Act.CloseTabsRight => "Close tabs to the right",
        Act.ReopenTab => "Reopen closed tab",
        Act.NextTab => "Next tab",
        Act.PrevTab => "Previous tab",
        Act.Up => "Go to parent folder",
        Act.Root => "Go to root of this drive",
        Act.ConnectSftp => "Connect to SFTP server (Pageant)…",
        Act.SftpRoot => "SFTP: known connections",
        Act.SftpAlias => "SFTP: set alias for this connection…",
        Act.SftpChown => "SFTP: change Linux owner (chown)…",
        Act.SftpPutty => "SFTP: open this server in PuTTY (SSH)",
        Act.FtpRoot => "FTP: servers",
        Act.FtpSettings => "Settings: FTP servers (name, URL, user, password)…",
        Act.AdbRoot => "Android: devices (adb – browse, copy, edit files)",
        Act.FavoriteItem => "Add / remove the selected folder to favorites",
        Act.ViewCycle => "View: cycle Details / Compact / Grid",
        Act.ViewDetails => "View: details",
        Act.ViewCompact => "View: compact list",
        Act.ViewGrid => "View: grid with thumbnails",
        Act.ColExt => "Columns: show / hide extension",
        Act.ColSize => "Columns: show / hide size",
        Act.ColDate => "Columns: show / hide date modified",
        Act.QuickLook => "Quick Look: preview the selected item",
        Act.CompareToggle => "Compare panes: mark differences",
        Act.SelectDiff => "Select items that differ from the other pane",
        Act.SyncToOther => "Sync: copy differing items to the other pane",
        Act.TextCompare => "Compare files: text diff (2 selected, or cursor in both panes)",
        Act.EditFile => "Edit file in the external editor (F4)",
        Act.EditorSettings => "Settings: editor for F4 (command, per-extension rules)…",
        Act.Back => "Back",
        Act.Forward => "Forward",
        Act.Open => "Open",
        Act.OpenInNewTab => "Open folder in new tab",
        Act.Refresh => "Refresh",
        Act.EditPath => "Edit path",
        Act.Filter => "Filter this folder",
        Act.Copy => "Copy to other pane",
        Act.Move => "Move to other pane",
        Act.NewFolder => "New folder",
        Act.NewFile => "New file",
        Act.Delete => "Delete (Recycle Bin)",
        Act.DeletePermanent => "Delete permanently",
        Act.Rename => "Rename",
        Act.Zip => "Zip the selected files / folders…",
        Act.ClipCopy => "Copy",
        Act.ClipCut => "Cut",
        Act.ClipPaste => "Paste",
        Act.CopyPath => "Copy full path as text",
        Act.CopyFolderPath => "Copy current folder path",
        Act.SelectAll => "Select all",
        Act.SelectNone => "Clear selection",
        Act.InvertSelection => "Invert selection",
        Act.ToggleSelect => "Toggle selection and move down",
        Act.ToggleHidden => "Show / hide hidden files",
        Act.SortName => "Sort by name",
        Act.SortExt => "Sort by extension",
        Act.SortSize => "Sort by size",
        Act.SortDate => "Sort by date modified",
        Act.ToggleFavorite => "Add / remove folder from favorites",
        Act.Reveal => "Show in Windows Explorer",
        Act.Properties => "Properties (Windows dialog)",
        Act.FolderProperties => "Properties of this folder (Windows dialog)",
        Act.ShowInFolder => "Open containing folder (focus this item)",
        Act.ExplorerHere => "Open this folder in Windows Explorer",
        Act.Terminal => "Open terminal here (Windows Terminal)",
        Act.PowerShellHere => "Open PowerShell here",
        Act.CmdHere => "Open Command Prompt (cmd) here",
        Act.ThemeCycle => "Theme: cycle System / Light / Dark",
        Act.ThemeSystem => "Theme: follow system",
        Act.ThemeLight => "Theme: light",
        Act.ThemeDark => "Theme: dark",
        Act.Quit => "Quit",
        _ => a.ToString(),
    };

    /// <summary>Total Commander + Explorer hybrid, with the user's overrides (<see cref="ApplyOverrides"/>) on top.
    /// Lookup matches modifiers exactly; the first matching entry wins.</summary>
    public static IReadOnlyList<Binding> Bindings { get; private set; } = Defaults();

    /// <summary>Errors from the last <see cref="ApplyOverrides"/> (unknown action / unparsable key), for the status bar.</summary>
    public static List<string> OverrideErrors { get; } = [];

    /// <summary>
    /// <c>"keys"</c> in state.json: action name (snake_case, e.g. <c>palette</c>, <c>folder_jump</c>) → shortcuts
    /// separated by commas (<c>"Ctrl+Shift+P, F1"</c>); an empty string unbinds the action. An overridden action loses
    /// its default keys, and a default binding of another action on the same key is dropped so the user's key wins.
    /// </summary>
    public static void ApplyOverrides(IReadOnlyDictionary<string, string>? overrides)
    {
        OverrideErrors.Clear();
        var defaults = Defaults();
        if (overrides is not { Count: > 0 })
        {
            Bindings = defaults;
            return;
        }
        var user = new List<Binding>();
        var overridden = new HashSet<Act>();
        foreach (var (name, keys) in overrides)
        {
            if (ParseActName(name) is not { } act)
            {
                OverrideErrors.Add($"unknown action \"{name}\"");
                continue;
            }
            var parts = (keys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int ok = 0;
            foreach (var part in parts)
            {
                if (ParseShortcut(part) is { } k) { user.Add(new Binding(k.Mods, k.Key, act)); ok++; }
                else OverrideErrors.Add($"bad shortcut \"{part}\" for {name}");
            }
            // "" unbinds; only unparsable keys keep the defaults instead of leaving the action without a shortcut
            if (parts.Length == 0 || ok > 0) overridden.Add(act);
        }
        Bindings = [.. user, .. defaults.Where(d => !overridden.Contains(d.Action) && !user.Any(u => u.Mods == d.Mods && u.Key == d.Key))];
    }

    /// <summary>snake_case name of an action as used in state.json (<c>FolderJump</c> → <c>folder_jump</c>).</summary>
    public static string ActName(Act a) => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(a.ToString());

    public static Act? ParseActName(string name)
    {
        var flat = name.Replace("_", "").Replace("-", "").Trim();
        return Enum.TryParse<Act>(flat, ignoreCase: true, out var a) && Enum.IsDefined(a) ? a : null;
    }

    /// <summary>"Ctrl+Shift+P", "Alt+Enter", "F1", "Ctrl+1", "Shift+Del" → modifiers + key (null if unparsable).</summary>
    public static (ModifierKeys Mods, Key Key)? ParseShortcut(string s)
    {
        var mods = ModifierKeys.None;
        Key? key = null;
        foreach (var raw in s.Split('+', StringSplitOptions.TrimEntries))
        {
            var t = raw.ToLowerInvariant();
            switch (t)
            {
                case "ctrl" or "control": mods |= ModifierKeys.Control; continue;
                case "shift": mods |= ModifierKeys.Shift; continue;
                case "alt": mods |= ModifierKeys.Alt; continue;
            }
            if (key != null) return null; // two non-modifier keys
            key = ParseKey(raw);
            if (key == null) return null;
        }
        return key is { } kk ? (mods, kk) : null;
    }

    private static List<Binding> Defaults()
    {
        const ModifierKeys n = ModifierKeys.None, c = ModifierKeys.Control, s = ModifierKeys.Shift, a = ModifierKeys.Alt;
        const ModifierKeys cs = c | s, al = a | s;
        static Binding B(ModifierKeys m, Key k, Act x) => new(m, k, x);
        return
        [
            B(cs, Key.P, Act.Palette),
            B(cs, Key.D, Act.TextCompare),
            B(cs, Key.T, Act.ReopenTab),
            B(cs, Key.Tab, Act.PrevTab),
            B(cs, Key.C, Act.CopyPath),
            B(cs, Key.E, Act.Reveal),
            B(cs, Key.O, Act.Terminal),
            B(cs, Key.N, Act.NewFolder),
            B(cs, Key.A, Act.SelectNone),
            B(cs, Key.L, Act.ThemeCycle),
            B(c, Key.P, Act.FolderJump),
            B(c, Key.D, Act.FolderJump),
            B(c, Key.B, Act.ToggleFavorite),
            B(c, Key.T, Act.NewTab),
            B(c, Key.W, Act.CloseTab),
            B(c, Key.Tab, Act.NextTab),
            B(c, Key.PageDown, Act.NextTab),
            B(c, Key.PageUp, Act.PrevTab),
            B(c, Key.U, Act.SwapPanes),
            B(c, Key.R, Act.Refresh),
            B(c, Key.L, Act.EditPath),
            B(c, Key.F, Act.Filter),
            B(c, Key.A, Act.SelectAll),
            B(c, Key.I, Act.InvertSelection),
            B(c, Key.H, Act.ToggleHidden),
            B(c, Key.Q, Act.Quit),
            B(c, Key.Back, Act.Root),
            B(al, Key.P, Act.PowerShellHere),
            B(al, Key.C, Act.CmdHere),
            B(al, Key.E, Act.ExplorerHere),
            B(al, Key.S, Act.SyncToOther),
            B(al, Key.F5, Act.Zip),
            B(cs, Key.M, Act.SelectDiff),
            B(c, Key.M, Act.CompareToggle),
            B(n, Key.F3, Act.QuickLook),
            B(a, Key.V, Act.ViewCycle),
            B(cs, Key.K, Act.ConnectSftp),
            B(al, Key.Enter, Act.Properties),
            B(a, Key.Enter, Act.ShowInFolder),
            B(c, Key.Enter, Act.OpenInNewTab),
            B(c, Key.F3, Act.SortName),
            B(c, Key.F4, Act.SortExt),
            B(c, Key.F5, Act.SortDate),
            B(c, Key.F6, Act.SortSize),
            B(s, Key.F4, Act.NewFile),
            B(s, Key.F6, Act.Rename),
            B(a, Key.D, Act.EditPath),
            B(a, Key.Up, Act.Up),
            B(a, Key.Left, Act.Back),
            B(a, Key.Right, Act.Forward),
            B(n, Key.Tab, Act.SwitchPane),
            B(n, Key.Enter, Act.Open),
            B(n, Key.Back, Act.Up),
            B(n, Key.F2, Act.Rename),
            B(n, Key.F4, Act.EditFile),
            B(n, Key.F5, Act.Copy),
            B(n, Key.F6, Act.Move),
            B(n, Key.F7, Act.NewFolder),
            B(n, Key.F8, Act.Delete),
            B(n, Key.Delete, Act.Delete),
            B(n, Key.Space, Act.ToggleSelect),
            B(n, Key.Insert, Act.ToggleSelect),
        ];
    }

    /// <summary>Display names that differ from the Key enum name; ParseShortcut accepts them too (one table for both
    /// directions). Key.Next / Prior / Return are the same values as PageDown / PageUp / Enter.</summary>
    private static readonly (Key Key, string Name)[] KeyNames =
    [
        (Key.Back, "Backspace"), (Key.Up, "ArrowUp"), (Key.Down, "ArrowDown"), (Key.Left, "ArrowLeft"),
        (Key.Right, "ArrowRight"), (Key.PageDown, "PageDown"), (Key.PageUp, "PageUp"), (Key.Enter, "Enter"),
    ];

    /// <summary>Extra spellings accepted when parsing only.</summary>
    private static readonly Dictionary<string, Key> KeyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Del"] = Key.Delete, ["Ins"] = Key.Insert, ["Esc"] = Key.Escape, ["PgUp"] = Key.PageUp, ["PgDn"] = Key.PageDown,
    };

    private static string KeyName(Key k) =>
        k is >= Key.D0 and <= Key.D9 ? ((char)('0' + (k - Key.D0))).ToString()
        : KeyNames.FirstOrDefault(x => x.Key == k).Name ?? k.ToString();

    /// <summary>Key token of a shortcut ("P", "F5", "Backspace", "Del", "1") → key, or null.</summary>
    private static Key? ParseKey(string t)
    {
        if (t.Length == 0) return null;
        if (t.Length == 1 && char.IsAsciiDigit(t[0])) return Key.D0 + (t[0] - '0');
        foreach (var (k, n) in KeyNames)
            if (n.Equals(t, StringComparison.OrdinalIgnoreCase)) return k;
        if (KeyAliases.TryGetValue(t, out var a)) return a;
        // Enum.TryParse also accepts numbers ("42") – not a key name
        return !int.TryParse(t, out _) && Enum.TryParse<Key>(t, ignoreCase: true, out var e) && Enum.IsDefined(e) ? e : null;
    }

    /// <summary>"Ctrl+Alt+Shift+Key" – the notation of the palette, status bar and the "keys" setting.</summary>
    public static string Label(ModifierKeys mods, Key key)
    {
        var s = "";
        if (mods.HasFlag(ModifierKeys.Control)) s += "Ctrl+";
        if (mods.HasFlag(ModifierKeys.Alt)) s += "Alt+";
        if (mods.HasFlag(ModifierKeys.Shift)) s += "Shift+";
        return s + KeyName(key);
    }

    /// <summary>The first shortcut of an action ("Ctrl+Shift+P"), or null when it has none.</summary>
    public static string? PrimaryShortcut(Act a) => ShortcutLabel(a).Split(" / ")[0] is { Length: > 0 } s ? s : null;

    public static string ShortcutLabel(Act a)
    {
        var labels = Bindings.Where(b => b.Action == a).Select(b => Label(b.Mods, b.Key)).ToList();
        // fixed extras handled outside the table
        switch (a)
        {
            case Act.ClipCopy: labels.Add("Ctrl+C"); break;
            case Act.ClipCut: labels.Add("Ctrl+X"); break;
            case Act.ClipPaste: labels.Add("Ctrl+V"); break;
            case Act.DeletePermanent: labels.Add("Shift+Delete"); break;
        }
        return string.Join(" / ", labels);
    }
}
