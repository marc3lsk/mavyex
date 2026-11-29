using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Mavyex.Core;

namespace Mavyex.Services;

/// <summary>F4 external editor. One program (+ argument template) for every text file, per-extension overrides
/// checked first; files that are not text and have no override go to Windows' "Edit" action for their type.
/// A template looks like <c>-n{line} {file}</c>; it is joined with the program into one command line.</summary>
public static class Editor
{
    /// <summary>Program used for text files when nothing is configured.</summary>
    public const string DefaultProgram = "notepad";

    /// <summary>The command template for a file, or null when it is not a text file and no override matches (the
    /// caller then uses the shell's Edit verb).</summary>
    public static string? CommandFor(string program, string args, IEnumerable<EditorRule> overrides, string file, bool isText)
    {
        var ext = VPath.Extension(file);
        foreach (var r in overrides)
            if (r.Program.Trim().Length > 0 && MatchesExt(r.Exts, ext)) return Template(r.Program, r.Args);
        if (!isText) return null;
        return Template(program.Trim().Length == 0 ? DefaultProgram : program, args);
    }

    /// <summary>"md, txt" / "*.md;.log" contains the (lower-case, dot-less) extension; "*" matches every file.</summary>
    public static bool MatchesExt(string exts, string ext) =>
        exts.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Any(e => e == "*" || TrimPattern(e).Equals(ext, StringComparison.OrdinalIgnoreCase));

    /// <summary>Program + argument template → one command line (the program quoted when needed).</summary>
    public static string Template(string program, string args)
    {
        var p = program.Trim().Trim('"');
        var q = p.Contains(' ') || p.Contains('\t') ? $"\"{p}\"" : p;
        var a = args.Trim();
        return a.Length == 0 ? q : $"{q} {a}";
    }

    /// <summary>"*.md" / ".md" / "md" -> "md".</summary>
    private static string TrimPattern(string e)
    {
        while (e.StartsWith("*.", StringComparison.Ordinal)) e = e[2..];
        return e.TrimStart('.');
    }

    /// <summary>Text = no NUL byte in the first 8 KiB (UTF-16 with a BOM counts as text, an empty file too). Unreadable
    /// files count as text so the editor can report the problem.</summary>
    public static bool LooksText(string file)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var b = new byte[8192];
            int n = fs.Read(b, 0, b.Length);
            if (n >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF))) return true;
            return Array.IndexOf(b, (byte)0, 0, n) < 0;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>Opens a file with the shell's "edit" verb (e.g. Paint for images). False when its type has none.</summary>
    public static bool TryShellEdit(string file)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = true, Verb = "edit" };
        if (!psi.Verbs.Contains("edit", StringComparer.OrdinalIgnoreCase)) return false;
        using var _ = Process.Start(psi);
        return true;
    }

    /// <summary>Settings ≤ 0.2.x: one command template (<c>editor</c>) and "ext1,ext2 = command" lines
    /// (<c>editor_rules</c>) → program / arguments / override list, same order. A "*" rule becomes the text-file
    /// program when there is no old default command, else it stays an override (it beat the default before too).</summary>
    public static void Migrate(Store st)
    {
        if (st.Editor is null && st.EditorRules is null) return;
        if (st.EditorProgram.Length == 0 && SplitTemplate(st.Editor ?? "") is { } main)
            (st.EditorProgram, st.EditorArgs) = main;
        foreach (var raw in (st.EditorRules ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int eq = line.IndexOf('=');
            if (eq < 0 || SplitTemplate(line[(eq + 1)..]) is not { } cmd) continue;
            var exts = string.Join(", ", line[..eq].Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(TrimPattern).Where(e => e.Length > 0));
            if (exts == "*" && st.EditorProgram.Length == 0) (st.EditorProgram, st.EditorArgs) = cmd;
            else if (exts.Length > 0) st.EditorOverrides.Add(new EditorRule { Exts = exts, Program = cmd.Program, Args = cmd.Args });
        }
        st.Editor = null;
        st.EditorRules = null;
    }

    /// <summary>"\"C:\x y\n.exe\" -n{line} {file}" → ("C:\x y\n.exe", "-n{line} {file}"); null when empty.</summary>
    public static (string Program, string Args)? SplitTemplate(string template)
    {
        var t = template.Trim();
        if (t.Length == 0) return null;
        if (t.StartsWith('"'))
        {
            int end = t.IndexOf('"', 1);
            if (end > 0) return (t[1..end], t[(end + 1)..].Trim());
            return (t.Trim('"'), "");
        }
        int sp = t.IndexOfAny([' ', '\t']);
        return sp < 0 ? (t, "") : (t[..sp], t[(sp + 1)..].Trim());
    }

    /// <summary>Splits a command line into arguments; double quotes group words ("" is an empty argument).</summary>
    public static List<string> SplitArgs(string s)
    {
        var outList = new List<string>();
        var cur = new StringBuilder();
        bool quoted = false, any = false;
        foreach (var c in s)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any || cur.Length > 0)
                {
                    outList.Add(cur.ToString());
                    cur.Clear();
                    any = false;
                }
            }
            else cur.Append(c);
        }
        if (any || cur.Length > 0) outList.Add(cur.ToString());
        return outList;
    }

    /// <summary>Program + arguments with {file}, {dir} and {line} filled in. The file is appended when the template
    /// does not mention it.</summary>
    public static List<string> Build(string template, string file)
    {
        var dir = VPath.Parent(file) ?? "";
        var parts = SplitArgs(template);
        bool usesFile = parts.Any(p => p.Contains("{file}"));
        for (int i = 0; i < parts.Count; i++)
            parts[i] = parts[i].Replace("{file}", file).Replace("{dir}", dir).Replace("{line}", "1");
        if (!usesFile) parts.Add(file);
        return parts;
    }

    /// <summary>Finds <paramref name="name"/> (+ "", .exe, .cmd, .bat, .com) on PATH, or as given when it has a
    /// directory; falls back to the bare name. Only candidates with an extension count (like Rust), so "code"
    /// resolves to code.cmd rather than a stray extension-less file.</summary>
    internal static string ResolveProgram(string name, string? pathVar = null)
    {
        string[] exts = ["", ".exe", ".cmd", ".bat", ".com"];
        bool hasDir = name.Contains('\\') || name.Contains('/');
        IEnumerable<string> dirs = hasDir
            ? [""]
            : (pathVar ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Select(d => d.Trim().Trim('"'));
        foreach (var d in dirs)
        {
            if (!hasDir && d.Length == 0) continue; // empty PATH entries
            foreach (var e in exts)
            {
                var cand = d.Length == 0 ? name + e : Path.Combine(d, name + e);
                if (File.Exists(cand) && VPath.Extension(cand).Length > 0) return cand;
            }
        }
        return name;
    }

    /// <summary>Starts the editor and returns immediately; throws InvalidOperationException with a readable message.</summary>
    public static void Launch(string template, string file)
    {
        var parts = Build(template, file);
        if (parts.Count == 0) throw new InvalidOperationException("empty editor command");
        var prog = ResolveProgram(parts[0]);
        var args = parts.Skip(1).ToList();
        bool batch = VPath.Extension(prog) is "cmd" or "bat";
        ProcessStartInfo psi;
        if (batch)
        {
            // Batch files need cmd.exe; /s makes cmd strip only the outer quotes so the inner quoting survives.
            // CreateNoWindow: no console flash for code.cmd and friends (Rust: CREATE_NO_WINDOW).
            var line = string.Join(' ', new[] { prog }.Concat(args).Select(QuoteForCmd));
            psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe", $"/d /s /c \"{line}\"")
            {
                CreateNoWindow = true,
            };
        }
        else
        {
            psi = new ProcessStartInfo(prog);
            foreach (var a in args) psi.ArgumentList.Add(a);
        }
        psi.UseShellExecute = false;
        var dir = VPath.Parent(file);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) psi.WorkingDirectory = dir;
        try
        {
            using var _ = Process.Start(psi);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            throw new InvalidOperationException($"could not start \"{prog}\": {e.Message}", e);
        }
    }

    /// <summary>Quotes one argument for a cmd.exe command line (spaces and cmd metacharacters).</summary>
    internal static string QuoteForCmd(string a)
    {
        if (a.Length > 0 && a.IndexOfAny([' ', '\t', '"', '&', '|', '<', '>', '^', '(', ')', '%', '!', ',', ';', '=']) < 0) return a;
        return "\"" + a.Replace("\"", "\"\"") + "\"";
    }
}
