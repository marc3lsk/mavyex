using Mavyex.Core;

namespace Mavyex.Services;

/// <summary>Network / device locations: dispatches to <see cref="Sftp"/> (sftp:\…), <see cref="Ftp"/> (ftp:\…) or
/// <see cref="Adb"/> (adb:\…, Android devices). Code that only needs "a remote path" uses this; SFTP-only features
/// (chown, PuTTY, aliases) call Sftp directly.
/// Same contract as the three classes: blocking, thread-safe, IOException with a readable message.</summary>
public static class Remote
{
    private enum Kind { Sftp, Ftp, Adb }

    private static Kind Of(string p) => Ftp.IsRemote(p) ? Kind.Ftp : Adb.IsRemote(p) ? Kind.Adb : Kind.Sftp;

    public static bool IsRemote(string p) => Sftp.IsRemote(p) || Ftp.IsRemote(p) || Adb.IsRemote(p);

    public static bool IsFtp(string p) => Ftp.IsRemote(p);

    /// <summary>"sftp:" / "ftp:" / "adb:" – the list of connections / devices.</summary>
    public static bool IsRoot(string p) => Sftp.IsRoot(p) || Ftp.IsRoot(p) || Adb.IsRoot(p);

    /// <summary>sftp://, ssh://, ftp://, ftps://, adb:// URL → virtual path, else null.</summary>
    public static string? FromUrl(string s) => Sftp.FromUrl(s) ?? Ftp.FromUrl(s) ?? Adb.FromUrl(s);

    public static List<Entry> List(string p) => Of(p) switch { Kind.Ftp => Ftp.List(p), Kind.Adb => Adb.List(p), _ => Sftp.List(p) };
    public static bool Exists(string p) => Of(p) switch { Kind.Ftp => Ftp.Exists(p), Kind.Adb => Adb.Exists(p), _ => Sftp.Exists(p) };

    public static void Mkdir(string p)
    {
        switch (Of(p))
        {
            case Kind.Ftp: Ftp.Mkdir(p); break;
            case Kind.Adb: Adb.Mkdir(p); break;
            default: Sftp.Mkdir(p); break;
        }
    }

    public static void CreateFile(string p)
    {
        switch (Of(p))
        {
            case Kind.Ftp: Ftp.CreateFile(p); break;
            case Kind.Adb: Adb.CreateFile(p); break;
            default: Sftp.CreateFile(p); break;
        }
    }

    public static void Rename(string from, string to)
    {
        if (Of(from) != Of(to)) throw new IOException("can't rename across servers");
        switch (Of(from))
        {
            case Kind.Ftp: Ftp.Rename(from, to); break;
            case Kind.Adb: Adb.Rename(from, to); break;
            default: Sftp.Rename(from, to); break;
        }
    }

    public static void RemoveAll(string p)
    {
        switch (Of(p))
        {
            case Kind.Ftp: Ftp.RemoveAll(p); break;
            case Kind.Adb: Adb.RemoveAll(p); break;
            default: Sftp.RemoveAll(p); break;
        }
    }

    public static long SizeOf(string p) => Of(p) switch { Kind.Ftp => Ftp.SizeOf(p), Kind.Adb => Adb.SizeOf(p), _ => Sftp.SizeOf(p) };
    public static string UniqueRemote(string dir, string name) => Sftp.UniqueRemote(dir, name, Exists);

    public static void Download(string remote, string local, CancellationToken cancel, Action<long> progress)
    {
        switch (Of(remote))
        {
            case Kind.Ftp: Ftp.Download(remote, local, cancel, progress); break;
            case Kind.Adb: Adb.Download(remote, local, cancel, progress); break;
            default: Sftp.Download(remote, local, cancel, progress); break;
        }
    }

    public static void Upload(string local, string remote, CancellationToken cancel, Action<long> progress)
    {
        switch (Of(remote))
        {
            case Kind.Ftp: Ftp.Upload(local, remote, cancel, progress); break;
            case Kind.Adb: Adb.Upload(local, remote, cancel, progress); break;
            default: Sftp.Upload(local, remote, cancel, progress); break;
        }
    }

    public static byte[] ReadHead(string p, int max) =>
        Of(p) switch { Kind.Ftp => Ftp.ReadHead(p, max), Kind.Adb => Adb.ReadHead(p, max), _ => Sftp.ReadHead(p, max) };

    public static string FetchTemp(string p) => Of(p) switch { Kind.Ftp => Ftp.FetchTemp(p), Kind.Adb => Adb.FetchTemp(p), _ => Sftp.FetchTemp(p) };

    public static string? Pretty(string p) => Sftp.Pretty(p) ?? Ftp.Pretty(p) ?? Adb.Pretty(p);
    public static string? Title(string p) => Sftp.Title(p) ?? Ftp.Title(p) ?? Adb.Title(p);
    public static string? CrumbLabel(string p) => Sftp.CrumbLabel(p) ?? Ftp.CrumbLabel(p) ?? Adb.CrumbLabel(p);
    public static string? RootOf(string p) => Sftp.RootOf(p) ?? Ftp.RootOf(p) ?? Adb.RootOf(p);
    public static string? ConnKey(string p) => Sftp.ConnKey(p) ?? Ftp.ConnKey(p) ?? Adb.ConnKey(p);

    public static List<(string Label, string Phase, DateTime Since)> ConnectingNow() =>
        [.. Sftp.ConnectingNow(), .. Ftp.ConnectingNow(), .. Adb.ConnectingNow()];

    public static (string Label, string Phase, DateTime Since)? ConnectingTo(string p) =>
        Sftp.ConnectingTo(p) ?? Ftp.ConnectingTo(p) ?? Adb.ConnectingTo(p);

    public static void DisconnectAll()
    {
        Sftp.DisconnectAll();
        Ftp.DisconnectAll();
        Adb.DisconnectAll();
    }
}
