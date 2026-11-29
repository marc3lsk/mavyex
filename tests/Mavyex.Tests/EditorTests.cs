using System.IO;
using Mavyex.Core;
using Mavyex.Services;
using Xunit;

namespace Mavyex.Tests;

public class EditorTests
{
    private static readonly List<EditorRule> Rules =
    [
        new() { Exts = "rs, toml", Program = "code", Args = "{file}" },
        new() { Exts = "*.md", Program = "typora" },
        new() { Exts = ".log;svg", Program = @"C:\Tools\log viewer.exe", Args = "-n{line} {file}" },
        new() { Exts = "txt", Program = "" }, // incomplete row: ignored
    ];

    [Fact]
    public void OverridesThenTextProgramThenShell()
    {
        Assert.Equal("code {file}", Editor.CommandFor("", "", Rules, "a.RS", true));
        Assert.Equal("typora", Editor.CommandFor("", "", Rules, "a.md", true));
        Assert.Equal("\"C:\\Tools\\log viewer.exe\" -n{line} {file}", Editor.CommandFor("", "", Rules, "x.log", true));
        // overrides also apply to non-text files
        Assert.Equal("\"C:\\Tools\\log viewer.exe\" -n{line} {file}", Editor.CommandFor("", "", Rules, "x.svg", false));
        // text files without an override: the text program (default Notepad), with its arguments
        Assert.Equal("vim", Editor.CommandFor(" vim ", "", Rules, "a.txt", true));
        Assert.Equal("\"C:\\Program Files\\Notepad++\\notepad++.exe\" -n{line}", Editor.CommandFor("C:\\Program Files\\Notepad++\\notepad++.exe", " -n{line} ", Rules, @"C:\.bashrc", true));
        Assert.Equal(Editor.DefaultProgram, Editor.CommandFor("  ", "", Rules, "a.txt", true));
        // non-text without an override: null = Windows "Edit" verb
        Assert.Null(Editor.CommandFor("vim", "", Rules, "a.png", false));
        Assert.Equal("hexed", Editor.CommandFor("vim", "", [new EditorRule { Exts = "*", Program = "hexed" }], "a.png", false));
    }

    [Fact]
    public void DetectsTextFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mavyex-editor-text-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string F(string n, byte[] b) { var p = Path.Combine(dir, n); File.WriteAllBytes(p, b); return p; }
            Assert.True(Editor.LooksText(F("a.txt", "hello\r\nworld"u8.ToArray())));
            Assert.True(Editor.LooksText(F("empty", [])));
            Assert.True(Editor.LooksText(F("u16.txt", [0xFF, 0xFE, (byte)'a', 0])));
            Assert.False(Editor.LooksText(F("b.bin", [1, 2, 0, 3])));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void MigratesOldSettings()
    {
        var st = new Store
        {
            Editor = "\"C:\\Program Files\\Notepad++\\notepad++.exe\" -n{line} {file}",
            EditorRules = "# comment\r\nrs, *.toml = code {file}\r\nbroken\r\nmd =\r\n* = vim",
        };
        Editor.Migrate(st);
        Assert.Equal(@"C:\Program Files\Notepad++\notepad++.exe", st.EditorProgram);
        Assert.Equal("-n{line} {file}", st.EditorArgs);
        // "*" stays an override (it beat the default command before too), after the more specific rule
        Assert.Equal(2, st.EditorOverrides.Count);
        var r = st.EditorOverrides[0];
        Assert.Equal(("rs, toml", "code", "{file}"), (r.Exts, r.Program, r.Args));
        Assert.Equal(("*", "vim"), (st.EditorOverrides[1].Exts, st.EditorOverrides[1].Program));
        Assert.Null(st.Editor);
        Assert.Null(st.EditorRules);

        // legacy fields are not written back; "+" stays readable for hand editing (Notepad++, "keys": Ctrl+P)
        var json = System.Text.Json.JsonSerializer.Serialize(st, Store.Json);
        Assert.DoesNotContain("\"editor\":", json);
        Assert.DoesNotContain("editor_rules", json);
        Assert.Contains("notepad++.exe", json);

        var st2 = new Store { Editor = "", EditorRules = "* = code" };
        Editor.Migrate(st2);
        Assert.Equal(("code", ""), (st2.EditorProgram, st2.EditorArgs));
        Assert.Empty(st2.EditorOverrides);
    }

    [Fact]
    public void BuildsArgumentsWithPlaceholders()
    {
        var f = "C:\\my dir\\a b.txt";
        Assert.Equal(["C:\\Program Files\\N\\n.exe", "-n1", "C:\\my dir\\a b.txt"], Editor.Build("\"C:\\Program Files\\N\\n.exe\" -n{line} {file}", f));
        Assert.Equal(["code", "C:\\my dir\\a b.txt"], Editor.Build("code", f)); // file appended
        Assert.Equal("--dir=C:\\my dir", Editor.Build("ed --dir={dir} {file}", f)[1]);
        Assert.Equal(["a", "", "b"], Editor.SplitArgs("a \"\" b"));
        Assert.Empty(Editor.SplitArgs("   "));
        Assert.Equal(["a b", "c"], Editor.SplitArgs("a\" \"b  c"));
    }

    [Fact]
    public void ResolvesProgramsOnPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mavyex-editor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "myed.cmd"), "@echo off");
            File.WriteAllText(Path.Combine(dir, "bare"), ""); // no extension: ignored like in Rust
            var path = $"C:\\nonexistent-mavyex;;{dir}";
            Assert.Equal(Path.Combine(dir, "myed.cmd"), Editor.ResolveProgram("myed", path));
            Assert.Equal("bare", Editor.ResolveProgram("bare", path));
            Assert.Equal("nothing-here", Editor.ResolveProgram("nothing-here", path));
            // with a directory the PATH is not searched, extensions are still tried
            Assert.Equal(Path.Combine(dir, "myed") + ".cmd", Editor.ResolveProgram(Path.Combine(dir, "myed"), ""));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void QuotesForCmd()
    {
        Assert.Equal("plain", Editor.QuoteForCmd("plain"));
        Assert.Equal("\"C:\\a b\\c.txt\"", Editor.QuoteForCmd("C:\\a b\\c.txt"));
        Assert.Equal("\"a&b\"", Editor.QuoteForCmd("a&b"));
        Assert.Equal("\"\"", Editor.QuoteForCmd(""));
    }

    [Fact]
    public void LaunchReportsMissingProgram()
    {
        var e = Assert.Throws<InvalidOperationException>(() => Editor.Launch("mavyex-no-such-editor-xyz {file}", @"C:\nope\a.txt"));
        Assert.StartsWith("could not start \"mavyex-no-such-editor-xyz\": ", e.Message);
    }
}

public class PropsTests
{
    [Fact]
    public void BareDriveGetsBackslash()
    {
        Assert.Equal(@"C:\", Props.WidePath("C:"));
        Assert.Equal(@"C:\a", Props.WidePath(@"C:\a"));
    }

    [Fact]
    public void RemotePathsAreRejected()
    {
        var e = Assert.Throws<InvalidOperationException>(() => Props.Show([@"C:\", @"sftp:\u@h\~\x"]));
        Assert.Equal("Properties work on local files only", e.Message);
        Props.Show([]); // nothing to show, no dialog
    }
}
