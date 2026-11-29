using Mavyex.Core;
using Mavyex.Services;
using Xunit;

namespace Mavyex.Tests;

/// <summary>Listing rows, times and connect progress shared by SFTP and FTP.</summary>
public sealed class RemoteCommonTests
{
    [Fact]
    public void EntriesLikeRust()
    {
        // Rust: name.rsplit_once('.') – ".bashrc" has the extension "bashrc"; dot files are hidden
        var e = RemoteCommon.MakeEntry(".bashrc", @"sftp:\u@h\~\.bashrc", false, 12, null);
        Assert.Equal(("bashrc", true, 12L), (e.Ext, e.Hidden, e.Size));
        Assert.Equal("gz", RemoteCommon.MakeEntry("a.tar.GZ", "x", false, 1, null).Ext);
        Assert.Equal("", RemoteCommon.MakeEntry("noext", "x", false, 1, null).Ext);
        Assert.Equal("", RemoteCommon.MakeEntry("dir.d", "x", true, 0, null).Ext);
        Assert.Equal(0, RemoteCommon.MakeEntry("f", "x", false, -1, null).Size); // FTP "unknown size"
    }

    [Fact]
    public void TimesAreUtc()
    {
        Assert.Null(RemoteCommon.ToTime(DateTime.MinValue));
        var u = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Unspecified);
        Assert.Equal(DateTimeKind.Utc, RemoteCommon.ToTime(u)!.Value.Kind);
        Assert.Equal(u.Ticks, RemoteCommon.ToTime(u)!.Value.Ticks);
        var l = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Local);
        Assert.Equal(l.ToUniversalTime(), RemoteCommon.ToTime(l));
    }

    [Fact]
    public void ConnectProgress()
    {
        var p = new ConnectProgress(StringComparer.OrdinalIgnoreCase);
        p.Set("web", "web", "connecting");
        var since = p.Get("WEB")!.Value.Since;
        p.Set("web", "web", "logging in"); // phase changes keep the start time
        Assert.Equal(("web", "logging in", since), p.Get("web"));
        Assert.Single(p.Snapshot());
        p.Set("web", "web", null);
        Assert.Null(p.Get("web"));
        Assert.Empty(p.Snapshot());
    }
}
