using System.Windows.Input;
using Mavyex.Core;
using Xunit;

namespace Mavyex.Tests;

/// <summary>Keyboard shortcut parsing and the "keys" overrides from state.json. Touches the global Actions.Bindings,
/// so everything runs in one test and restores the defaults.</summary>
public sealed class KeysTests
{
    [Fact]
    public void ParseShortcut()
    {
        Assert.Equal((ModifierKeys.Control | ModifierKeys.Shift, Key.P), Actions.ParseShortcut("Ctrl+Shift+P"));
        Assert.Equal((ModifierKeys.Alt, Key.Enter), Actions.ParseShortcut("alt + enter"));
        Assert.Equal((ModifierKeys.None, Key.F1), Actions.ParseShortcut("F1"));
        Assert.Equal((ModifierKeys.Control, Key.D1), Actions.ParseShortcut("Ctrl+1"));
        Assert.Equal((ModifierKeys.Shift, Key.Delete), Actions.ParseShortcut("Shift+Del"));
        Assert.Equal((ModifierKeys.None, Key.Back), Actions.ParseShortcut("Backspace"));
        Assert.Null(Actions.ParseShortcut("Ctrl+"));
        Assert.Null(Actions.ParseShortcut("Ctrl+P+Q"));
        Assert.Null(Actions.ParseShortcut("Ctrl+Nope"));
        Assert.Null(Actions.ParseShortcut("42"));
    }

    /// <summary>Every label the app shows (palette, status bar) must parse back to the same key – the "keys" overrides
    /// are written in the same notation.</summary>
    [Fact]
    public void LabelsRoundTrip()
    {
        Actions.ApplyOverrides(null);
        foreach (var b in Actions.Bindings)
        {
            var label = Actions.ShortcutLabel(b.Action).Split(" / ");
            Assert.Contains(label, l => Actions.ParseShortcut(l) == (b.Mods, b.Key));
        }
        foreach (var k in new[] { Key.Back, Key.Up, Key.Down, Key.Left, Key.Right, Key.PageUp, Key.PageDown, Key.Enter, Key.Delete, Key.Insert, Key.Escape, Key.D7, Key.F12, Key.Space, Key.Tab, Key.OemPlus })
            Assert.Equal((ModifierKeys.Control, k), Actions.ParseShortcut(Actions.Label(ModifierKeys.Control, k)));
        Assert.Equal("Ctrl+Alt+Shift+F1", Actions.Label(ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt, Key.F1));
        Assert.Equal("Ctrl+1", Actions.Label(ModifierKeys.Control, Key.D1));
        Assert.Equal("Ctrl+Shift+P", Actions.PrimaryShortcut(Act.Palette));
        Assert.Equal("Ctrl+P", Actions.PrimaryShortcut(Act.FolderJump));
        Assert.Null(Actions.PrimaryShortcut(Act.ThemeLight)); // no key
        // aliases that are only accepted when parsing
        Assert.Equal((ModifierKeys.None, Key.PageUp), Actions.ParseShortcut("PgUp"));
        Assert.Equal((ModifierKeys.None, Key.Escape), Actions.ParseShortcut("esc"));
        Assert.Equal((ModifierKeys.Alt, Key.Up), Actions.ParseShortcut("Alt+Up"));
    }

    [Fact]
    public void ActNames()
    {
        Assert.Equal("folder_jump", Actions.ActName(Act.FolderJump));
        Assert.Equal(Act.FolderJump, Actions.ParseActName("folder_jump"));
        Assert.Equal(Act.Palette, Actions.ParseActName("Palette"));
        Assert.Null(Actions.ParseActName("nope"));
    }

    [Fact]
    public void Overrides()
    {
        try
        {
            Actions.ApplyOverrides(null);
            Assert.Equal("Ctrl+Shift+P", Actions.ShortcutLabel(Act.Palette));
            Assert.Equal("Ctrl+P / Ctrl+D", Actions.ShortcutLabel(Act.FolderJump));

            // F1 for the palette, Ctrl+P taken over from folder jump, refresh unbound, junk reported
            Actions.ApplyOverrides(new Dictionary<string, string>
            {
                ["palette"] = "F1, Ctrl+P",
                ["refresh"] = "",
                ["nope"] = "F2",
                ["quit"] = "Ctrl+Bogus",
            });
            Assert.Equal("F1 / Ctrl+P", Actions.ShortcutLabel(Act.Palette));
            Assert.Equal("Ctrl+D", Actions.ShortcutLabel(Act.FolderJump));
            Assert.Equal("", Actions.ShortcutLabel(Act.Refresh));
            Assert.Equal(Act.Palette, Actions.Bindings.First(b => b.Mods == ModifierKeys.Control && b.Key == Key.P).Action);
            Assert.Equal("Ctrl+Q", Actions.ShortcutLabel(Act.Quit)); // unparsable override keeps the default
            Assert.Equal(2, Actions.OverrideErrors.Count);
        }
        finally
        {
            Actions.ApplyOverrides(null);
        }
    }
}
