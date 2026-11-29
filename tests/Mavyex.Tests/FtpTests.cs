using System.IO;
using FluentFTP;
using Mavyex.Core;
using Mavyex.Services;
using Xunit;

namespace Mavyex.Tests;

/// <summary>Tests that change the global Ftp.Sites run one after another (xunit runs collections in parallel).</summary>
[CollectionDefinition(Name)]
public sealed class FtpSitesCollection
{
    public const string Name = "Ftp.Sites";
}

/// <summary>Pure parts of the FTP support (URLs, virtual paths).</summary>
[Collection(FtpSitesCollection.Name)]
public sealed class FtpTests
{
    [Fact]
    public void ParsesUrls()
    {
        Assert.Equal(new FtpTarget("example.com", 21, FtpEncryptionMode.None, "/"), Ftp.ParseUrl("ftp://example.com"));
        Assert.Equal(new FtpTarget("example.com", 2121, FtpEncryptionMode.None, "/www/site"), Ftp.ParseUrl("ftp://example.com:2121/www/site/"));
        Assert.Equal(new FtpTarget("h", 21, FtpEncryptionMode.Explicit, "/"), Ftp.ParseUrl("FTPS://h/"));
        Assert.Equal(new FtpTarget("h", 990, FtpEncryptionMode.Implicit, "/"), Ftp.ParseUrl("ftps://h:990"));
        Assert.Equal(new FtpTarget("h", 21, FtpEncryptionMode.None, "/a b"), Ftp.ParseUrl("h/a%20b")); // no scheme = ftp
        Assert.Equal(new FtpTarget("::1", 2121, FtpEncryptionMode.None, "/"), Ftp.ParseUrl("ftp://[::1]:2121"));
        Assert.Equal("h", Ftp.ParseUrl("ftp://me@h")!.Host); // a user in the URL is ignored
        Assert.Null(Ftp.ParseUrl("sftp://h"));
        Assert.Null(Ftp.ParseUrl("ftp://h:99999"));
        Assert.Null(Ftp.ParseUrl("ftp://"));
        Assert.Null(Ftp.ParseUrl("ftp://a b"));
    }

    [Fact]
    public void VirtualPaths()
    {
        Ftp.SetSites(
        [
            new FtpSite { Name = "web", Url = "ftp://example.com/www", User = "me" },
            new FtpSite { Name = "Backup", Url = "ftps://backup.example.com:2121", User = "bk" },
        ]);
        try
        {
            Assert.True(Ftp.IsRemote(@"ftp:\web\www") && Remote.IsRemote(@"ftp:\web") && Ftp.IsRoot("ftp:") && Remote.IsRoot("ftp:"));
            Assert.False(Ftp.IsRemote(@"sftp:\u@h\~") || Sftp.IsRemote(@"ftp:\web"));
            Assert.Equal(("web", "/www/a b"), Ftp.Split(@"ftp:\web\www\a b"));
            Assert.Equal(("web", "/"), Ftp.Split(@"ftp:\web"));
            Assert.Null(Ftp.Split("ftp:"));
            Assert.Equal(@"web:\www\x", Remote.Pretty(@"ftp:\web\www\x"));
            Assert.Equal("web", Remote.Title(@"ftp:\web"));
            Assert.Equal("web (example.com)", Remote.CrumbLabel(@"ftp:\web\www"));
            Assert.Equal(@"ftp:\web", Remote.RootOf(@"ftp:\web\www\x"));
            Assert.Equal("ftp:", VPath.Parent(@"ftp:\web"));
            Assert.Equal(@"ftp:\web\www", Ftp.StartPath(Ftp.Site("WEB")!));

            // URLs typed into the path bar: by name (start folder when no path), or by host / user
            Assert.Equal(@"ftp:\web\www", Remote.FromUrl("ftp://web"));
            Assert.Equal(@"ftp:\web\logs\x 1", Remote.FromUrl("ftp://web/logs/x%201"));
            Assert.Equal(@"ftp:\Backup\d", Remote.FromUrl("ftps://bk@backup.example.com:2121/d"));
            Assert.Null(Remote.FromUrl("ftp://backup.example.com/d")); // port 21 ≠ 2121
            Assert.Null(Remote.FromUrl("ftp://other.example.com/"));
            Assert.Equal(@"ftp:\web\www", VPath.ParseUserPath("ftp://web", @"C:\"));

            // the "ftp:" listing opens every server at its start folder
            var root = Ftp.List("ftp:");
            Assert.Equal([@"ftp:\web\www", @"ftp:\Backup"], root.Select(e => e.Path));
            Assert.All(root, e => Assert.True(e.IsDir));
            Assert.Equal([], Fs.WithUp([], "ftp:").Select(e => e.Path)); // no ".." above the server list
        }
        finally
        {
            Ftp.SetSites([]);
        }
    }

    [Fact]
    public void NamesAndErrors()
    {
        Assert.True(Ftp.ValidName("my server"));
        Assert.False(Ftp.ValidName(""));
        Assert.False(Ftp.ValidName(" x"));
        Assert.False(Ftp.ValidName("a/b"));
        Assert.False(Ftp.ValidName("a:b"));
        var ex = Assert.Throws<IOException>(() => Ftp.List(@"ftp:\nope\x"));
        Assert.Contains("no FTP server called \"nope\"", ex.Message);
    }
}
