using System.IO;
using System.IO.Compression;
using Mavyex.Core;
using Mavyex.Services;
using Xunit;
using Path = System.IO.Path;

namespace Mavyex.Tests;

/// <summary>Copying a folder onto an existing one file by file (<see cref="Policy.Each"/>).</summary>
public sealed class ConflictTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mavyex-conflict-test-").FullName;
    private string Src => Path.Combine(_dir, "from", "tree");
    private string Dest => Path.Combine(_dir, "to");

    public ConflictTests()
    {
        Put(Src, "a.txt", @"sub\b.txt", @"sub\c.txt", @"sub\deep\d.txt", "new.txt", @"newdir\x.txt", "same.txt");
        Put(Path.Combine(Dest, "tree"), "A.TXT", @"sub\b.txt", @"sub\c.txt", @"sub\deep\d.txt", "only-there.txt");
        File.Copy(Path.Combine(Src, "same.txt"), Path.Combine(Dest, "tree", "same.txt")); // keeps the date
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static void Put(string root, params string[] names)
    {
        foreach (var n in names)
        {
            var p = Path.Combine(root, n);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, $"{root}|{n}");
        }
    }

    private string To(string n) => File.ReadAllText(Path.Combine(Dest, "tree", n));
    private string Old(string n) => $"{Path.Combine(Dest, "tree")}|{n}";
    private string New(string n) => $"{Src}|{n}";

    private Dictionary<string, Policy> Choices() => new(StringComparer.Ordinal)
    {
        [Src] = Policy.Each,
        [Path.Combine(Src, "a.txt")] = Policy.Overwrite,
        [Path.Combine(Src, @"sub\b.txt")] = Policy.Skip,
        [Path.Combine(Src, @"sub\c.txt")] = Policy.Rename,
        [Path.Combine(Src, "same.txt")] = Policy.Overwrite,
        // sub\deep\d.txt has no answer: both are kept
    };

    [Fact]
    public void FindsFilesThatExistInBothFolders()
    {
        var (ask, same) = Conflicts.Find(Src, Dest, CancellationToken.None);
        Assert.Equal(["a.txt", @"sub\b.txt", @"sub\c.txt", @"sub\deep\d.txt"], ask.Select(c => Path.GetRelativePath(Src, c.Src)).Order());
        Assert.Equal([Path.Combine(Src, "same.txt")], same);
        // same size and date, other content: not the same file
        var (a, b) = (Path.Combine(Src, "same.txt"), Path.Combine(Dest, "tree", "same.txt"));
        File.WriteAllText(b, new string('x', (int)new FileInfo(a).Length));
        File.SetLastWriteTimeUtc(b, File.GetLastWriteTimeUtc(a));
        Assert.Contains(Conflicts.Find(Src, Dest, CancellationToken.None).Ask, c => c.Src == a);
        Assert.All(ask, c => Assert.True(File.Exists(c.Target)));
        Assert.True(new Conflict(Src, Dest, null, null).BothFolders);
    }

    private void CheckResult()
    {
        Assert.Equal(New("a.txt"), To("a.txt"));
        Assert.Equal(Old(@"sub\b.txt"), To(@"sub\b.txt"));
        Assert.Equal(Old(@"sub\c.txt"), To(@"sub\c.txt"));
        Assert.Equal(New(@"sub\c.txt"), To(@"sub\c (2).txt"));
        Assert.Equal(Old(@"sub\deep\d.txt"), To(@"sub\deep\d.txt"));
        Assert.Equal(New(@"sub\deep\d.txt"), To(@"sub\deep\d (2).txt"));
        Assert.Equal(New("new.txt"), To("new.txt"));
        Assert.Equal(New(@"newdir\x.txt"), To(@"newdir\x.txt"));
        Assert.True(File.Exists(Path.Combine(Dest, "tree", "only-there.txt")));
    }

    private static void Ok(Job job)
    {
        Assert.True(job.Wait(60_000));
        Assert.Null(job.Error);
        Assert.Equal(JobState.Done, job.State);
    }

    [Fact]
    public void CopiesWithAPolicyPerFile()
    {
        Ok(Ops.SpawnWith(OpKind.Copy, [Src], Dest, Choices()));
        CheckResult();
        Assert.Equal(7, Directory.GetFiles(Src, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void MoveLeavesOnlySkippedFilesBehind()
    {
        Ok(Ops.SpawnWith(OpKind.Move, [Src], Dest, Choices()));
        CheckResult();
        Assert.Equal([Path.Combine(Src, @"sub\b.txt")], Directory.GetFiles(Src, "*", SearchOption.AllDirectories));
        Assert.Equal([Path.Combine(Src, "sub")], Directory.GetDirectories(Src)); // emptied folders are gone
        var choices = new Dictionary<string, Policy> { [Src] = Policy.Each, [Path.Combine(Src, @"sub\b.txt")] = Policy.Overwrite };
        Ok(Ops.SpawnWith(OpKind.Move, [Src], Dest, choices));
        Assert.False(Directory.Exists(Src));
    }

    [Fact]
    public void WorksOutOfAndIntoAnArchive()
    {
        var zip = Path.Combine(_dir, "z.zip");
        ZipFile.CreateFromDirectory(Path.Combine(_dir, "from"), zip); // contains tree\…
        var inner = VPath.Join(zip, "tree");
        var ask = Conflicts.Find(inner, Dest, CancellationToken.None).Ask;
        Assert.Contains(ask, c => c.Src == VPath.Join(inner, @"sub\b.txt") || c.Src == VPath.Join(VPath.Join(inner, "sub"), "b.txt"));
        var choices = ask.ToDictionary(c => c.Src, _ => Policy.Skip);
        choices[inner] = Policy.Each;
        Ok(Ops.SpawnWith(OpKind.Copy, [inner], Dest, choices));
        Assert.Equal(Old(@"sub\b.txt"), To(@"sub\b.txt"));
        Assert.Equal(New(@"newdir\x.txt"), To(@"newdir\x.txt"));
        try
        {
            File.WriteAllText(Path.Combine(Src, "a.txt"), "changed");
            Ok(Ops.SpawnWith(OpKind.Copy, [Src], zip, Choices()));
            Assert.Equal("changed", TextDiff.ReadText(VPath.Join(inner, "a.txt"), out _));
        }
        finally { Archive.Discard(zip); }
    }

    [Fact]
    public void NewerIsDecidedFromTheListingForArchiveAndRemoteFiles()
    {
        Entry E(int day) => new() { Name = "f", Modified = new DateTime(2025, 1, day, 0, 0, 0, DateTimeKind.Utc) };
        Assert.Equal(Policy.Skip, Conflicts.Resolve(Policy.Newer, new(@"ftp:\s\f", Dest, E(1), E(2))));
        Assert.Equal(Policy.Overwrite, Conflicts.Resolve(Policy.Newer, new(@"ftp:\s\f", Dest, E(2), E(1))));
        Assert.Equal(Policy.Newer, Conflicts.Resolve(Policy.Newer, new(@"C:\f", Dest, E(1), E(2)))); // the job compares local files
        Assert.Equal(Policy.Skip, Conflicts.Resolve(Policy.Skip, new(@"ftp:\s\f", Dest, E(2), E(1))));
    }
}
