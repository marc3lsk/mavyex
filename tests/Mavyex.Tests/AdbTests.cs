using System.IO;
using System.Text;
using Mavyex.Core;
using Mavyex.Services;
using Xunit;

namespace Mavyex.Tests;

/// <summary>Pure parts of the Android (adb) support: paths, `adb devices -l` and `stat` parsing, quoting, run-as.</summary>
public sealed class AdbTests
{
    [Fact]
    public void VirtualPaths()
    {
        Assert.True(Adb.IsRoot("adb:"));
        Assert.True(Adb.IsRemote(@"adb:\R52N\sdcard"));
        Assert.True(Remote.IsRemote(@"adb:\R52N\sdcard"));
        Assert.False(Adb.IsRemote(@"C:\adb"));
        Assert.Equal(("R52N", "/sdcard/Download/a b.txt"), Adb.Split(@"adb:\R52N\sdcard\Download\a b.txt"));
        Assert.Equal(("192.168.1.5:5555", "/"), Adb.Split(@"adb:\192.168.1.5:5555"));
        Assert.Equal(@"adb:\R52N", Adb.RootOf(@"adb:\R52N\sdcard\x"));
        Assert.Equal(@"adb:\R52N", Remote.RootOf(@"adb:\R52N\sdcard\x"));
        Assert.Equal("adb:R52N", Remote.ConnKey(@"adb:\R52N\sdcard"));
        Assert.Equal(@"adb:\R52N\sdcard", VPath.Parent(@"adb:\R52N\sdcard\x"));
        Assert.Equal("adb:", VPath.Parent(@"adb:\R52N"));
        Assert.Equal(@"adb:\R52N\sdcard\DCIM", VPath.ParseUserPath("adb:/R52N/sdcard/DCIM", @"C:\"));
    }

    [Fact]
    public void Urls()
    {
        Assert.Equal(@"adb:\R52N\sdcard", Adb.FromUrl("adb://R52N"));
        Assert.Equal(@"adb:\R52N", Adb.FromUrl("adb://R52N/"));
        Assert.Equal(@"adb:\R52N\sdcard\My Files", Adb.FromUrl("adb://R52N/sdcard/My%20Files"));
        Assert.Equal("adb:", Adb.FromUrl("adb://"));
        Assert.Null(Adb.FromUrl("ftp://R52N"));
        Assert.Equal(@"adb:\emulator-5554\data\local\tmp", VPath.ParseUserPath("adb://emulator-5554/data/local/tmp", @"C:\"));
    }

    [Fact]
    public void ParsesDevices()
    {
        var d = Adb.ParseDevices(
            "* daemon not running; starting now at tcp:5037\r\n* daemon started successfully\r\n" +
            "List of devices attached\r\n" +
            "R52NA0B59FJ            device product:gts7lwifieea model:SM_T870 device:gts7lwifi transport_id:1\r\n" +
            "emulator-5554          unauthorized transport_id:2\r\n" +
            "192.168.1.5:5555       offline\r\n\r\n");
        Assert.Equal(
            [new AdbDevice("R52NA0B59FJ", "device", "SM T870"), new AdbDevice("emulator-5554", "unauthorized", ""), new AdbDevice("192.168.1.5:5555", "offline", "")],
            d);
    }

    [Fact]
    public void ParsesStat()
    {
        var n = Adb.ParseStat(
            "41f8|3488|1620361364|/sdcard/Samsung\n" +
            "81b0|1234|1700000000|/sdcard/a|b c.txt\r\n" +
            "garbage\n" +
            "81b0|0|0|/sdcard/empty\n");
        Assert.Equal(3, n.Count);
        Assert.True(n[0].IsDir);
        Assert.Equal(0, n[0].Size); // folders have no size
        Assert.Equal(new DateTime(2021, 5, 7, 4, 22, 44, DateTimeKind.Utc), n[0].Mtime);
        Assert.False(n[1].IsDir);
        Assert.Equal("/sdcard/a|b c.txt", n[1].Path); // the name is the last field: '|' in it is fine
        Assert.Equal(1234, n[1].Size);
        Assert.Null(n[2].Mtime);
    }

    [Fact]
    public void QuotesForShell()
    {
        Assert.Equal("'/sdcard/a b'", Adb.Q("/sdcard/a b"));
        Assert.Equal(@"'it'\''s $HOME'", Adb.Q("it's $HOME"));
    }

    [Fact]
    public void CleansErrors()
    {
        Assert.Equal("device 'X' not found", Adb.Clean("adb.exe: device 'X' not found\r\n", "fallback"));
        Assert.Equal("find: /data/: Permission denied", Adb.Clean("find: /data/: Permission denied\n", "fallback"));
        Assert.Equal("fallback", Adb.Clean("* daemon started successfully\n", "fallback"));
    }

    [Fact]
    public void AppFolders()
    {
        Assert.Equal(("com.x.app", "0", "/data/data/com.x.app"), Adb.AppOf("/data/data/com.x.app/files/a"));
        Assert.Equal(("com.x.app", "0", "/data/data/com.x.app"), Adb.AppOf("/data/data/com.x.app"));
        Assert.Equal(("com.x.app", "10", "/data/user/10/com.x.app"), Adb.AppOf("/data/user/10/com.x.app/db"));
        Assert.Null(Adb.AppOf("/data/data"));
        Assert.Null(Adb.AppOf("/data/user/0"));
        Assert.Null(Adb.AppOf("/data/user/x/com.x.app"));
        Assert.Null(Adb.AppOf("/sdcard/data/data/x"));
        Assert.Null(Adb.CtxOf("S", "/sdcard").Pkg);
        Assert.Equal("com.x.app", Adb.CtxOf("S", "/data/user/0/com.x.app/f").Pkg);
    }

    [Fact]
    public void WrapsCommandsInRunAs()
    {
        Assert.Equal("ls '/sdcard'", Adb.Sh(new AdbCtx("S"), "ls '/sdcard'"));
        Assert.Equal(@"run-as 'com.x' sh -c 'ls '\''/data/data/com.x/a b'\'''",
            Adb.Sh(new AdbCtx("S", "com.x", "0", "/data/data/com.x"), "ls '/data/data/com.x/a b'"));
        Assert.Equal("run-as 'com.x' --user 10 sh -c 'true'", Adb.Sh(new AdbCtx("S", "com.x", "10", "/data/user/10/com.x"), "true"));
        Assert.Contains("pm list packages -3 --user 10", Adb.DebuggableAppsCommand("10"));
        Assert.DoesNotContain("--user", Adb.DebuggableAppsCommand("0"));
    }
}

/// <summary>A full round trip on a real device / emulator, only when MAVYEX_ADB_TEST_SERIAL is set. Works in
/// /data/local/tmp/mavyex-test (writable by the shell user, invisible to apps) and, with MAVYEX_ADB_TEST_PKG (a
/// debuggable app), in that app's files/mavyex-test through run-as; both are removed afterwards.</summary>
public sealed class AdbLiveTests
{
    private static string? Serial()
    {
        var serial = Environment.GetEnvironmentVariable("MAVYEX_ADB_TEST_SERIAL");
        return string.IsNullOrEmpty(serial) || Adb.FindExe() == null ? null : serial;
    }

    [Fact]
    public void RoundTrip()
    {
        if (Serial() is not { } serial) return;
        Assert.Contains(Adb.Devices(), d => d.Serial == serial);
        RoundTripIn($@"adb:\{serial}\data\local\tmp\mavyex-test");
        Assert.Throws<IOException>(() => Adb.List($@"adb:\{serial}\data\nope-{Guid.NewGuid():N}"));
    }

    [Fact]
    public void RoundTripRunAs()
    {
        if (Serial() is not { } serial || Environment.GetEnvironmentVariable("MAVYEX_ADB_TEST_PKG") is not { Length: > 0 } pkg) return;
        // /data and /data/data can't be listed by the shell user: synthetic listings
        Assert.Contains(Adb.List($@"adb:\{serial}\data"), e => e.Name == "data" && e.IsDir);
        Assert.Contains(Adb.List($@"adb:\{serial}\data\data"), e => e.Name == pkg && e.IsDir);
        Assert.Contains(Adb.List($@"adb:\{serial}\data\data\{pkg}"), e => e.Name == "files" && e.IsDir);
        Assert.Throws<IOException>(() => Adb.RemoveAll($@"adb:\{serial}\data\data\{pkg}"));
        RoundTripIn($@"adb:\{serial}\data\data\{pkg}\files\mavyex-test");
        RoundTripIn($@"adb:\{serial}\data\user\0\{pkg}\files\mavyex-test");
    }

    private static readonly byte[] Bin = [0, 1, 2, 255, 13, 10, 10, 13, 26, 0];

    private static void RoundTripIn(string root)
    {
        var local = Path.Combine(Path.GetTempPath(), "mavyex-adb-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            if (Adb.Exists(root)) Adb.RemoveAll(root);
            Adb.Mkdir(root);
            Assert.True(Adb.Exists(root));
            Assert.Throws<IOException>(() => Adb.Mkdir(root));

            // upload a small tree with awkward names and binary content
            var src = Path.Combine(local, "src");
            Directory.CreateDirectory(Path.Combine(src, "sub dir"));
            File.WriteAllText(Path.Combine(src, "it's ž.txt"), "hello ž", new UTF8Encoding(false));
            File.WriteAllBytes(Path.Combine(src, "sub dir", "bin.dat"), Bin);
            File.SetLastWriteTimeUtc(Path.Combine(src, "it's ž.txt"), new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
            long total = new FileInfo(Path.Combine(src, "it's ž.txt")).Length + Bin.Length;
            long done = 0;
            Adb.Upload(src, $@"{root}\up", CancellationToken.None, n => done += n);
            Assert.Equal(total, done);

            var list = Adb.List($@"{root}\up").OrderBy(e => e.Name).ToList();
            Assert.Equal(["it's ž.txt", "sub dir"], list.Select(e => e.Name));
            Assert.False(list[0].IsDir);
            Assert.True(list[1].IsDir);
            Assert.Equal(new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc), list[0].Modified); // the mtime is kept
            Assert.Equal("hello ž", Encoding.UTF8.GetString(Adb.ReadHead($@"{root}\up\it's ž.txt", 100)));
            Assert.Equal("hel", Encoding.UTF8.GetString(Adb.ReadHead($@"{root}\up\it's ž.txt", 3)));
            Assert.Equal(Bin, Adb.ReadHead($@"{root}\up\sub dir\bin.dat", 100));
            Assert.Equal(total, Adb.SizeOf($@"{root}\up"));

            // new file, rename, exists
            Adb.CreateFile($@"{root}\up\new.txt");
            Assert.Throws<IOException>(() => Adb.CreateFile($@"{root}\up\new.txt"));
            Adb.Rename($@"{root}\up\new.txt", $@"{root}\up\renamed.txt");
            Assert.False(Adb.Exists($@"{root}\up\new.txt"));
            Assert.True(Adb.Exists($@"{root}\up\renamed.txt"));
            Assert.Throws<IOException>(() => Adb.Rename($@"{root}\up\renamed.txt", $@"{root}\up\sub dir"));

            // hashes
            var sums = Adb.Sha256Many([$@"{root}\up\sub dir\bin.dat"]);
            Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Bin)), sums[$@"{root}\up\sub dir\bin.dat"]);

            // download the tree back
            var back = Path.Combine(local, "back");
            Adb.Download($@"{root}\up", back, CancellationToken.None, _ => { });
            Assert.Equal("hello ž", File.ReadAllText(Path.Combine(back, "it's ž.txt"), Encoding.UTF8));
            Assert.Equal(Bin, File.ReadAllBytes(Path.Combine(back, "sub dir", "bin.dat")));
            Assert.True(File.Exists(Path.Combine(back, "renamed.txt")));
            Assert.Equal(new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc), File.GetLastWriteTimeUtc(Path.Combine(back, "it's ž.txt")));
        }
        finally
        {
            try { Adb.RemoveAll(root); } catch { }
            try { Directory.Delete(local, true); } catch { }
        }
        Assert.False(Adb.Exists(root));
    }
}
