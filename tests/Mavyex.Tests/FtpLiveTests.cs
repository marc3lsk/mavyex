using System.IO;
using Mavyex.Core;
using Mavyex.Native;
using Mavyex.Services;
using Xunit;

namespace Mavyex.Tests;

/// <summary>
/// Round trip against a real FTP server; does nothing unless MAVYEX_FTP_TEST_URL is set, e.g. with pyftpdlib:
/// <c>python -m pyftpdlib -p 2121 -u tester -P secret -w</c>, then MAVYEX_FTP_TEST_URL=ftp://127.0.0.1:2121,
/// MAVYEX_FTP_TEST_USER=tester, MAVYEX_FTP_TEST_PASS=secret. Writes a temporary credential (removed afterwards) and
/// works in a fresh folder on the server.
/// </summary>
[Collection(FtpSitesCollection.Name)]
public sealed class FtpLiveTests
{
    [Fact]
    public void RoundTrip()
    {
        var url = Environment.GetEnvironmentVariable("MAVYEX_FTP_TEST_URL");
        if (string.IsNullOrEmpty(url)) return;
        var name = $"mavyex-test-{Guid.NewGuid():N}"[..20];
        var local = Path.Combine(Path.GetTempPath(), name);
        Directory.CreateDirectory(Path.Combine(local, "src", "sub"));
        Credentials.Write(Credentials.FtpTarget(name), Environment.GetEnvironmentVariable("MAVYEX_FTP_TEST_USER") ?? "",
            Environment.GetEnvironmentVariable("MAVYEX_FTP_TEST_PASS") ?? "");
        Ftp.SetSites([new FtpSite { Name = name, Url = url, User = Environment.GetEnvironmentVariable("MAVYEX_FTP_TEST_USER") ?? "" }]);
        var dir = $@"ftp:\{name}\{name}";
        try
        {
            Assert.Equal(Environment.GetEnvironmentVariable("MAVYEX_FTP_TEST_PASS") ?? "", Credentials.Read(Credentials.FtpTarget(name)));
            var big = new byte[700_000]; // more than one transfer chunk
            new Random(1).NextBytes(big);
            File.WriteAllBytes(Path.Combine(local, "src", "big.bin"), big);
            File.WriteAllText(Path.Combine(local, "src", "sub", "a b.txt"), "hello ftp");
            File.SetLastWriteTimeUtc(Path.Combine(local, "src", "big.bin"), new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc));

            Remote.Mkdir(dir);
            Assert.True(Remote.Exists(dir));
            Assert.Throws<IOException>(() => Remote.Mkdir(dir)); // already exists

            long up = 0;
            Remote.Upload(Path.Combine(local, "src"), VPath.Join(dir, "src"), CancellationToken.None, n => up += n);
            Assert.Equal(big.Length + 9, up);

            var list = Remote.List(VPath.Join(dir, "src")).OrderBy(e => e.Name).ToList();
            Assert.Equal(["big.bin", "sub"], list.Select(e => e.Name));
            Assert.Equal(big.Length, list[0].Size);
            Assert.True(list[1].IsDir);
            Assert.Equal(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc), list[0].Modified); // MFMT
            Assert.Equal(big.Length + 9, Remote.SizeOf(VPath.Join(dir, "src")));

            // partial read, then the pool must still work
            Assert.Equal(big.AsSpan(0, 1000).ToArray(), Remote.ReadHead(VPath.Join(dir, @"src\big.bin"), 1000));
            Assert.Equal("hello ftp"u8.ToArray(), Remote.ReadHead(VPath.Join(dir, @"src\sub\a b.txt"), 1000));

            Remote.Rename(VPath.Join(dir, "src"), VPath.Join(dir, "moved"));
            Remote.CreateFile(VPath.Join(dir, @"moved\new.txt"));
            Assert.Throws<IOException>(() => Remote.CreateFile(VPath.Join(dir, @"moved\new.txt")));
            Assert.Equal(VPath.Join(dir, @"moved\new (2).txt"), Remote.UniqueRemote(VPath.Join(dir, "moved"), "new.txt"));

            var back = Path.Combine(local, "back");
            Remote.Download(VPath.Join(dir, "moved"), back, CancellationToken.None, _ => { });
            Assert.Equal(big, File.ReadAllBytes(Path.Combine(back, "big.bin")));
            Assert.Equal("hello ftp", File.ReadAllText(Path.Combine(back, "sub", "a b.txt")));
            Assert.Equal(0, new FileInfo(Path.Combine(back, "new.txt")).Length);

            // a cancelled upload leaves no partial file behind
            var cts = new CancellationTokenSource();
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Remote.Upload(Path.Combine(local, "src", "big.bin"), VPath.Join(dir, "cancelled.bin"), cts.Token, _ => cts.Cancel()));
            Assert.False(Remote.Exists(VPath.Join(dir, "cancelled.bin")));

            Remote.RemoveAll(dir);
            Assert.False(Remote.Exists(dir));
            Assert.Throws<IOException>(() => Remote.RemoveAll($@"ftp:\{name}"));
        }
        finally
        {
            try { Remote.RemoveAll(dir); } catch { }
            Ftp.SetSites([]);
            Credentials.Delete(Credentials.FtpTarget(name));
            try { Directory.Delete(local, true); } catch { }
        }
        Assert.Null(Credentials.Read(Credentials.FtpTarget(name)));
    }
}
