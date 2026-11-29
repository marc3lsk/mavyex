using Mavyex.Core;

namespace Mavyex.Services;

/// <summary>Network locations: dispatches to <see cref="Sftp"/> (sftp:\…) or <see cref="Ftp"/> (ftp:\…). Code that
/// only needs "a remote path" uses this; SFTP-only features (chown, PuTTY, aliases, sha256sum) call Sftp directly.
/// Same contract as the two classes: blocking, thread-safe, IOException with a readable message.</summary>
public static class Remote
{
    public static bool IsRemote(string p) => Sftp.IsRemote(p) || Ftp.IsRemote(p);

    public static bool IsFtp(string p) => Ftp.IsRemote(p);

    /// <summary>"sftp:" / "ftp:" – the list of connections.</summary>
    public static bool IsRoot(string p) => Sftp.IsRoot(p) || Ftp.IsRoot(p);

    /// <summary>sftp://, ssh://, ftp://, ftps:// URL → virtual path, else null.</summary>
    public static string? FromUrl(string s) => Sftp.FromUrl(s) ?? Ftp.FromUrl(s);

    public static List<Entry> List(string p) => Ftp.IsRemote(p) ? Ftp.List(p) : Sftp.List(p);
    public static bool Exists(string p) => Ftp.IsRemote(p) ? Ftp.Exists(p) : Sftp.Exists(p);
    public static void Mkdir(string p) { if (Ftp.IsRemote(p)) Ftp.Mkdir(p); else Sftp.Mkdir(p); }
    public static void CreateFile(string p) { if (Ftp.IsRemote(p)) Ftp.CreateFile(p); else Sftp.CreateFile(p); }

    public static void Rename(string from, string to)
    {
        if (Ftp.IsRemote(from) != Ftp.IsRemote(to)) throw new IOException("can't rename across servers");
        if (Ftp.IsRemote(from)) Ftp.Rename(from, to);
        else Sftp.Rename(from, to);
    }

    public static void RemoveAll(string p) { if (Ftp.IsRemote(p)) Ftp.RemoveAll(p); else Sftp.RemoveAll(p); }
    public static long SizeOf(string p) => Ftp.IsRemote(p) ? Ftp.SizeOf(p) : Sftp.SizeOf(p);
    public static string UniqueRemote(string dir, string name) => Sftp.UniqueRemote(dir, name, Exists);

    public static void Download(string remote, string local, CancellationToken cancel, Action<long> progress)
    {
        if (Ftp.IsRemote(remote)) Ftp.Download(remote, local, cancel, progress);
        else Sftp.Download(remote, local, cancel, progress);
    }

    public static void Upload(string local, string remote, CancellationToken cancel, Action<long> progress)
    {
        if (Ftp.IsRemote(remote)) Ftp.Upload(local, remote, cancel, progress);
        else Sftp.Upload(local, remote, cancel, progress);
    }

    public static byte[] ReadHead(string p, int max) => Ftp.IsRemote(p) ? Ftp.ReadHead(p, max) : Sftp.ReadHead(p, max);
    public static string FetchTemp(string p) => Ftp.IsRemote(p) ? Ftp.FetchTemp(p) : Sftp.FetchTemp(p);

    public static string? Pretty(string p) => Sftp.Pretty(p) ?? Ftp.Pretty(p);
    public static string? Title(string p) => Sftp.Title(p) ?? Ftp.Title(p);
    public static string? CrumbLabel(string p) => Sftp.CrumbLabel(p) ?? Ftp.CrumbLabel(p);
    public static string? RootOf(string p) => Sftp.RootOf(p) ?? Ftp.RootOf(p);
    public static string? ConnKey(string p) => Sftp.ConnKey(p) ?? Ftp.ConnKey(p);

    public static List<(string Label, string Phase, DateTime Since)> ConnectingNow() => [.. Sftp.ConnectingNow(), .. Ftp.ConnectingNow()];
    public static (string Label, string Phase, DateTime Since)? ConnectingTo(string p) => Sftp.ConnectingTo(p) ?? Ftp.ConnectingTo(p);

    public static void DisconnectAll()
    {
        Sftp.DisconnectAll();
        Ftp.DisconnectAll();
    }
}
