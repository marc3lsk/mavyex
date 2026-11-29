using System.IO;
using Mavyex.Core;
using Xunit;

namespace Mavyex.Tests;

/// <summary>Search results that were deleted (struck through) or renamed (italics) stay listed until the query changes.</summary>
public sealed class GhostTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"mavyex-ghost-test-{Guid.NewGuid():N}");

    public GhostTests()
    {
        Directory.CreateDirectory(root);
        foreach (var n in new[] { "report.txt", "report-old.txt", "other.md" }) File.WriteAllText(Path.Combine(root, n), n);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch { }
    }

    private static List<Entry> Shown(Tab t) => t.View.Select(i => t.Entries[i]).ToList();

    [Fact]
    public void DeletedResultStaysStruckThroughUntilQueryChanges()
    {
        var t = new Tab(root, false) { Filter = "report" };
        t.RebuildView();
        Assert.Equal(2, Shown(t).Count);
        var victim = Path.Combine(root, "report.txt");
        var before = t.Entries.Where(e => e.Path == victim).ToList();
        File.Delete(victim);
        t.Reload(null); // the folder watcher got there first
        Assert.DoesNotContain(Shown(t), e => e.Path == victim);

        t.NoteDeleted([victim], before);
        t.Reload(null);
        var ghost = Assert.Single(Shown(t), e => e.Path == victim);
        Assert.True(ghost.Gone);
        t.Selected.Add(victim); // a ghost is never an operation target
        Assert.DoesNotContain(victim, t.Targets());
        t.Selected.Clear();

        t.Filter = "";
        t.RebuildView();
        Assert.DoesNotContain(t.Entries, e => e.Path == victim);
    }

    [Fact]
    public void NotSearchingNoGhost()
    {
        var t = new Tab(root, false);
        var victim = Path.Combine(root, "other.md");
        File.Delete(victim);
        t.NoteDeleted([victim]);
        t.Reload(null);
        Assert.DoesNotContain(t.Entries, e => e.Path == victim);
    }

    [Fact]
    public void RenamedResultIsMarked()
    {
        var t = new Tab(root, false) { Filter = "report" };
        t.RebuildView();
        string old = Path.Combine(root, "report.txt"), @new = Path.Combine(root, "summary.txt");
        File.Move(old, @new);
        t.NoteRename(old, @new);
        t.Reload(null);
        var e = Assert.Single(Shown(t), e => e.Path == @new);
        Assert.True(e.Renamed);
        Assert.False(Shown(t).Single(x => x.Name == "report-old.txt").Renamed);

        t.Filter = "";
        t.RebuildView();
        Assert.False(t.Entries.Single(x => x.Path == @new).Renamed);
    }
}
