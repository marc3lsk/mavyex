using System.IO;
using System.IO.Compression;
using System.Text;
using Mavyex.Core;
using Mavyex.Services;
using Xunit;
using Path = System.IO.Path;

namespace Mavyex.Tests;

public sealed class TextMergeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mavyex-merge-test-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static byte[] U(string s) => Encoding.UTF8.GetBytes(s);

    private static TextDoc Doc(byte[] b)
    {
        var d = TextDoc.Parse(b, out var err);
        Assert.Null(err);
        return d!;
    }

    private static byte[] Merge(byte[] existing, byte[] fresh, params Pick[] picks)
    {
        var (a, b) = (Doc(existing), Doc(fresh));
        var rows = TextDiff.DiffRows(a.Lines, b.Lines, false, false).Rows;
        var hunks = TextDiff.Hunks(rows);
        Assert.Equal(picks.Length, hunks.Count);
        return TextMerge.Compose(a, b, rows, hunks, picks);
    }

    private static readonly byte[] A = U("one\ntwo\nthree\nfour\n"), B = U("one\nTWO\nthree\nfour\nfive\n");

    [Fact]
    public void PicksPerDifference()
    {
        Assert.Equal(A, Merge(A, B, Pick.Existing, Pick.Existing));
        Assert.Equal(B, Merge(A, B, Pick.New, Pick.New));
        Assert.Equal(U("one\ntwo\nthree\nfour\nfive\n"), Merge(A, B, Pick.Existing, Pick.New));
        Assert.Equal(U("one\ntwo\nTWO\nthree\nfour\n"), Merge(A, B, Pick.Both, Pick.Existing));
    }

    [Fact]
    public void KeepsLineEndingsAndBomOfTheExistingFile()
    {
        byte[] ex = [0xEF, 0xBB, 0xBF, .. U("a\r\nb\r\nc")];
        Assert.Equal(ex, Merge(ex, U("a\nX\nc\n"), Pick.Existing)); // nothing taken: identical bytes
        Assert.Equal([0xEF, 0xBB, 0xBF, .. U("a\r\nX\r\nc")], Merge(ex, U("a\nX\nc\n"), Pick.New));
        Assert.Equal(U("a\r\nb\r\nnew"), Merge(U("a\r\nb"), U("a\nb\nnew"), Pick.New)); // a last line without an ending gets one
        Assert.Equal(U("a\nb\r\nc\n"), Merge(U("a\nb\r\nc\n"), U("a\nb\nd\n"), Pick.Existing)); // mixed endings stay
        Assert.Empty(Merge([], U("x\n"), Pick.Existing));
        Assert.Equal(U("x\n"), Merge([], U("x\n"), Pick.New));
    }

    [Fact]
    public void Utf16AndCodePagesSurvive()
    {
        byte[] u16 = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a\r\nž\r\n")];
        Assert.Equal([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a\r\nč\r\n")], Merge(u16, U("a\nč\n"), Pick.New));
        // bytes that are not valid UTF-8 come back unchanged, and a plain ASCII file takes over that encoding
        byte[] ansi = [(byte)'a', (byte)'\n', 0xE1, 0xE9, (byte)'\n'];
        Assert.Equal(ansi, Merge(ansi, U("a\nx\n"), Pick.Existing));
        Assert.Equal(ansi, Merge(U("a\nx\n"), ansi, Pick.New));
        // a character the code page can't hold: the whole file becomes UTF-8 instead of "?"
        Assert.Equal("a\n\u65E5\n", Encoding.UTF8.GetString(Merge(ansi, U("a\n\u65E5\n"), Pick.New)));
        Assert.Null(TextDoc.Parse([1, 0, 2], out var err));
        Assert.NotNull(err);
    }

    private (string Src, string Dest, string Target) Setup()
    {
        var dest = Path.Combine(_dir, "dest");
        Directory.CreateDirectory(dest);
        var src = Path.Combine(_dir, "f.txt");
        var target = Path.Combine(dest, "f.txt");
        File.WriteAllBytes(src, B);
        File.WriteAllBytes(target, A);
        return (src, dest, target);
    }

    private static MergedFile M(string s) => new(U(s), Doc(A).Hash, Doc(B).Hash);

    private static Job Run(OpKind kind, string src, string dest, MergedFile m)
    {
        var job = Ops.SpawnWith(kind, [src], dest, new() { [src] = Policy.Overwrite }, new Dictionary<string, MergedFile> { [src] = m });
        Assert.True(job.Wait(60_000));
        return job;
    }

    [Fact]
    public void JobWritesTheMergedContent()
    {
        var (src, dest, target) = Setup();
        Assert.Equal(JobState.Done, Run(OpKind.Copy, src, dest, M("m")).State);
        Assert.Equal("m", File.ReadAllText(target)); // shorter than before: no rest of the old file
        Assert.Equal(B, File.ReadAllBytes(src));
        File.WriteAllBytes(target, A);
        Assert.Equal(JobState.Done, Run(OpKind.Move, src, dest, M("merged")).State);
        Assert.Equal("merged", File.ReadAllText(target));
        Assert.False(File.Exists(src));
    }

    [Fact]
    public void JobRefusesFilesChangedSinceTheMerge()
    {
        var (src, dest, target) = Setup();
        File.WriteAllText(target, "edited meanwhile");
        Assert.Equal(JobState.Failed, Run(OpKind.Move, src, dest, M("m")).State);
        Assert.Equal("edited meanwhile", File.ReadAllText(target));
        File.WriteAllBytes(target, A);
        File.WriteAllText(src, "edited meanwhile");
        Assert.Equal(JobState.Failed, Run(OpKind.Move, src, dest, M("m")).State);
        Assert.Equal(A, File.ReadAllBytes(target));
        Assert.True(File.Exists(src));
    }

    [Fact]
    public void MergesIntoAnArchive()
    {
        var (src, _, _) = Setup();
        var zip = Path.Combine(_dir, "z.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var s = z.CreateEntry("f.txt").Open()) s.Write(A);
        try
        {
            Assert.Equal(JobState.Done, Run(OpKind.Copy, src, zip, M("merged")).State);
            Assert.Equal("merged", TextDiff.ReadText(Path.Combine(zip, "f.txt"), out _));
            Archive.Save(zip);
        }
        finally { Archive.Discard(zip); }
        Assert.Equal("merged", TextDiff.ReadText(Path.Combine(zip, "f.txt"), out _));
    }
}
