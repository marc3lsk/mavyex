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

            // a merged file replaces the one on the server; a move then removes the source
            var mine = Path.Combine(local, "a b.txt");
            File.WriteAllText(mine, "hello new");
            static byte[] Hash(string t) => System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(t));
            var merged = new Dictionary<string, MergedFile> { [mine] = new("merged"u8.ToArray(), Hash("hello ftp"), Hash("hello new")) };
            var job = Ops.SpawnWith(OpKind.Move, [mine], VPath.Join(dir, @"src\sub"), new() { [mine] = Policy.Overwrite }, merged);
            Assert.True(job.Wait(60_000));
            Assert.Null(job.Error);
            Assert.Equal("merged"u8.ToArray(), Remote.ReadHead(VPath.Join(dir, @"src\sub\a b.txt"), 1000));
            Assert.False(File.Exists(mine));
            Remote.RemoveAll(VPath.Join(dir, @"src\sub\a b.txt"));
            File.WriteAllText(mine, "hello ftp");
            Remote.Upload(mine, VPath.Join(dir, @"src\sub\a b.txt"), CancellationToken.None, _ => { });

            // folder onto a folder, file by file, both directions
            var tree = Directory.CreateDirectory(Path.Combine(local, "tree", "sub")).Parent!.FullName;
            foreach (var n in new[] { "a.txt", @"sub\b.txt", @"sub\c.txt", "new.txt" }) File.WriteAllText(Path.Combine(tree, n), "local " + n);
            Remote.Mkdir(VPath.Join(dir, "tree"));
            Remote.Mkdir(VPath.Join(dir, @"tree\sub"));
            foreach (var n in new[] { "a.txt", @"sub\b.txt", @"sub\c.txt", "srv.txt" })
            {
                File.WriteAllText(mine, "server");
                Remote.Upload(mine, VPath.Join(dir, VPath.Join("tree", n)), CancellationToken.None, _ => { });
            }
            string Srv(string n) => System.Text.Encoding.UTF8.GetString(Remote.ReadHead(VPath.Join(dir, VPath.Join("tree", n)), 100));
            Assert.Equal(3, Conflicts.Find(tree, dir, CancellationToken.None).Ask.Count);
            job = Ops.SpawnWith(OpKind.Copy, [tree], dir, new()
            {
                [tree] = Policy.Each, [Path.Combine(tree, "a.txt")] = Policy.Overwrite, [Path.Combine(tree, @"sub\b.txt")] = Policy.Skip,
                [Path.Combine(tree, @"sub\c.txt")] = Policy.Rename,
            });
            Assert.True(job.Wait(60_000));
            Assert.Null(job.Error);
            Assert.Equal(["local a.txt", "server", "server", @"local sub\c.txt", "local new.txt", "server"],
                new[] { "a.txt", @"sub\b.txt", @"sub\c.txt", @"sub\c (2).txt", "new.txt", "srv.txt" }.Select(Srv));
            var rtree = VPath.Join(dir, "tree");
            job = Ops.SpawnWith(OpKind.Move, [rtree], local, new()
            {
                [rtree] = Policy.Each, [VPath.Join(rtree, "a.txt")] = Policy.Overwrite, [VPath.Join(rtree, "new.txt")] = Policy.Overwrite,
                [VPath.Join(rtree, @"sub\b.txt")] = Policy.Skip, [VPath.Join(rtree, @"sub\c.txt")] = Policy.Overwrite,
            });
            Assert.True(job.Wait(60_000));
            Assert.Null(job.Error);
            Assert.Equal("server", File.ReadAllText(Path.Combine(tree, "sub", "c.txt")));
            Assert.Equal(@"local sub\b.txt", File.ReadAllText(Path.Combine(tree, "sub", "b.txt")));
            Assert.True(File.Exists(Path.Combine(tree, "srv.txt")));
            Assert.Equal("server", Srv(@"sub\b.txt")); // skipped: stays on the server, with its folders
            Assert.Equal(["sub"], Remote.List(rtree).Select(e => e.Name));
            Remote.RemoveAll(rtree);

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
