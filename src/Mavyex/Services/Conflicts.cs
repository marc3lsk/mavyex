using Mavyex.Core;

namespace Mavyex.Services;

/// <summary>An item being copied / moved whose name already exists in the target folder. New / Existing: listing rows when
/// known (always inside folders and for remote / archive items).</summary>
public sealed record Conflict(string Src, string DestDir, Entry? New, Entry? Existing)
{
    public string Name => VPath.FileName(Src) ?? "";
    public string Target => VPath.Join(DestDir, Name);
    public bool BothFolders => IsDir(New, Src) && IsDir(Existing, Target);
    private static bool IsDir(Entry? e, string p) => e?.IsDir ?? (!Remote.IsRemote(p) && Directory.Exists(p));
}

/// <summary>Finds the files of a folder that already exist in the folder of the same name it is copied over.</summary>
public static class Conflicts
{
    /// <summary>Servers and devices are case-sensitive, local folders and archive working copies are not.</summary>
    internal static StringComparer NameComparer(string destDir) =>
        Remote.IsRemote(destDir) ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>A folder that is walked; a local link / junction counts as one item.</summary>
    internal static bool IsWalkable(string p, bool isDir)
    {
        if (!isDir || Remote.IsRemote(p) || Archive.SplitInner(p) != null) return isDir;
        return !File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint);
    }

    /// <summary>The items of a folder by name.</summary>
    internal static Dictionary<string, Entry> Names(string dir)
    {
        var map = new Dictionary<string, Entry>(NameComparer(dir));
        foreach (var e in Fs.ReadDir(dir)) map[e.Name] = e;
        return map;
    }

    /// <summary>Same size and time (±2 s, the resolution of FAT / zip): the same file, as in Compare panes.</summary>
    internal static bool LooksSame(Entry a, Entry b) =>
        !a.IsDir && !b.IsDir && a.Size == b.Size && a.Modified is { } x && b.Modified is { } y && Math.Abs((x - y).TotalSeconds) <= 2;

    /// <summary>Two local files are compared byte by byte (a script may write different files of the same size within a
    /// second); for servers and archives size and date have to do. Unreadable = ask.</summary>
    private static bool SameContent(string a, string b, CancellationToken cancel)
    {
        static bool Local(string p) => !Remote.IsRemote(p) && Archive.SplitInner(p) == null;
        if (!Local(a) || !Local(b)) return true;
        try
        {
            using FileStream fa = new(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), fb = new(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] ba = new byte[1 << 18], bb = new byte[1 << 18];
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                int n = fa.ReadAtLeast(ba, ba.Length, false), m = fb.ReadAtLeast(bb, bb.Length, false);
                if (!ba.AsSpan(0, n).SequenceEqual(bb.AsSpan(0, m))) return false;
                if (n == 0) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>"Overwrite if newer" for a file on a server or in an archive: the job can't see its date, the listing can.</summary>
    public static Policy Resolve(Policy chosen, Conflict c)
    {
        bool plainLocal = !Remote.IsRemote(c.Src) && Archive.SplitInner(c.Src) == null;
        if (chosen != Policy.Newer || plainLocal || c.New is not { IsDir: false, Modified: { } a }) return chosen;
        var b = c.Existing?.Modified ?? (!Remote.IsRemote(c.Target) && File.Exists(c.Target) ? File.GetLastWriteTimeUtc(c.Target) : null);
        return b is not { } old || a > old ? Policy.Overwrite : Policy.Skip;
    }

    /// <summary>Walks src and dest\name side by side (blocking; lists remote folders). Ask: items to decide; Same: files
    /// that look identical, so there is nothing to ask. Source paths are built with VPath.Join like in <see cref="Ops"/>.</summary>
    public static (List<Conflict> Ask, List<string> Same) Find(string src, string destDir, CancellationToken cancel)
    {
        List<Conflict> ask = [];
        List<string> same = [];
        void Walk(string s, string t, int depth)
        {
            cancel.ThrowIfCancellationRequested();
            if (depth > 100) throw new IOException($"{s}: folders nested too deep (a link to its own parent?)");
            var there = Names(t);
            foreach (var e in Fs.ReadDir(s).OrderBy(e => e.IsDir).ThenBy(e => e.Name, Text.Natural))
            {
                if (!there.TryGetValue(e.Name, out var old)) continue;
                var path = VPath.Join(s, e.Name);
                if (old.IsDir && IsWalkable(path, e.IsDir)) Walk(path, VPath.Join(t, e.Name), depth + 1);
                else if (LooksSame(e, old) && SameContent(path, VPath.Join(t, e.Name), cancel)) same.Add(path);
                else ask.Add(new Conflict(path, t, e, old));
            }
        }
        Walk(src, VPath.Join(destDir, VPath.FileName(src) ?? ""), 0);
        return (ask, same);
    }
}
