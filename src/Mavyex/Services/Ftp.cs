using System.Net.Security;
using System.Net.Sockets;
using FluentFTP;
using FluentFTP.Exceptions;
using Mavyex.Core;
using Mavyex.Native;

namespace Mavyex.Services;

// FTP / FTPS browsing and transfers (FluentFTP), modelled on Sftp.cs.
//
// Servers are configured by name (Store.FtpSites: name, URL, user; the password lives in the Windows Credential
// Manager). Virtual paths: ftp:\<name>\dir\file = "/dir/file" on that server; "ftp:" alone lists the configured
// servers. The API is blocking and thread-safe; call it from worker threads or short UI actions. Errors are thrown as
// IOException with a user-readable message, a cancelled transfer throws OperationCanceledException.
//
// FluentFTP's FtpClient runs one command at a time, so every server has a small pool of clients: a listing does not
// wait for a running transfer.

/// <summary>Connection details parsed from an <see cref="FtpSite"/> URL.</summary>
public sealed record FtpTarget(string Host, int Port, FtpEncryptionMode Tls, string StartDir);

public static class Ftp
{
    public const string Prefix = "ftp:";
    private const int Chunk = 256 * 1024;

    // ------------------------------------------------------------------ sites

    // Replaced as a whole (never mutated), so readers just take the current reference.
    private static volatile List<FtpSite> _sites = [];

    /// <summary>Replaces the configured servers; connections of changed / removed servers are closed.</summary>
    public static void SetSites(IEnumerable<FtpSite> sites)
    {
        _sites = sites.Select(s => new FtpSite { Name = s.Name, Url = s.Url, User = s.User }).ToList();
        DisconnectAll();
    }

    public static IReadOnlyList<FtpSite> Sites => _sites;

    public static FtpSite? Site(string name) => _sites.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A server name usable as a path segment (no separators, not empty, no ':').</summary>
    public static bool ValidName(string n) =>
        n.Trim().Length > 0 && n == n.Trim() && n.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) < 0;

    /// <summary>"ftp://host:21/dir", "ftps://host", "host" → target; null when it can't be parsed.</summary>
    public static FtpTarget? ParseUrl(string url)
    {
        var s = url.Trim();
        var tls = FtpEncryptionMode.None;
        int defPort = 21;
        if (s.StartsWith("ftps://", StringComparison.OrdinalIgnoreCase)) { tls = FtpEncryptionMode.Explicit; s = s[7..]; }
        else if (s.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)) s = s[6..];
        else if (s.Contains("://")) return null;
        int slash = s.IndexOf('/');
        string hostport = slash < 0 ? s : s[..slash], dir = slash < 0 ? "" : s[slash..];
        int at = hostport.LastIndexOf('@'); // a user in the URL is ignored (the site has its own)
        if (at >= 0) hostport = hostport[(at + 1)..];
        string host = hostport;
        int port = defPort;
        int colon = hostport.LastIndexOf(':');
        if (colon >= 0 && !hostport.StartsWith('['))
        {
            if (!ushort.TryParse(hostport[(colon + 1)..], out var p) || p == 0) return null;
            host = hostport[..colon];
            port = p;
        }
        else if (hostport.StartsWith('[') && hostport.IndexOf("]:", StringComparison.Ordinal) is var b and > 0)
        {
            if (!ushort.TryParse(hostport[(b + 2)..], out var p) || p == 0) return null;
            host = hostport[1..b];
            port = p;
        }
        host = host.Trim('[', ']');
        if (host.Length == 0 || host.Any(char.IsWhiteSpace)) return null;
        if (tls == FtpEncryptionMode.Explicit && port == 990) tls = FtpEncryptionMode.Implicit;
        var start = "/" + string.Join('/', dir.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString));
        return new FtpTarget(host, port, tls, start);
    }

    // ------------------------------------------------------------------ paths

    internal static List<string>? Parts(string p)
    {
        var s = p.Replace('/', '\\');
        if (!s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return s[Prefix.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    public static bool IsRemote(string p) => Parts(p) != null;

    /// <summary>"ftp:" itself – the list of configured servers.</summary>
    public static bool IsRoot(string p) => Parts(p) is { Count: 0 };

    /// <summary>(server name, remote absolute path) of a virtual path.</summary>
    internal static (string Name, string Remote)? Split(string p)
    {
        var v = Parts(p);
        if (v == null || v.Count == 0) return null;
        return (v[0], "/" + string.Join('/', v.Skip(1)));
    }

    private static (FtpSite Site, string Remote) Resolve(string p)
    {
        var (name, remote) = Split(p) ?? throw new IOException($"not a valid FTP location: {p}");
        var site = Site(name) ?? throw new IOException($"no FTP server called \"{name}\" – add it in the FTP connections settings");
        return (site, remote);
    }

    /// <summary>ftp://name/dir (a configured server name) or ftp://host/dir / ftps://user@host/dir (matched against
    /// the configured servers' host, port and user) → virtual path; null when nothing matches.</summary>
    public static string? FromUrl(string s)
    {
        string rest;
        if (s.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)) rest = s[6..];
        else if (s.StartsWith("ftps://", StringComparison.OrdinalIgnoreCase)) rest = s[7..];
        else return null;
        int slash = rest.IndexOf('/');
        string auth = slash < 0 ? rest : rest[..slash], path = slash < 0 ? "" : rest[(slash + 1)..];
        var site = Site(auth);
        if (site == null && ParseUrl(s) is { } t)
        {
            int at = auth.LastIndexOf('@');
            var user = at > 0 ? auth[..at] : null;
            site = _sites.FirstOrDefault(x => ParseUrl(x.Url) is { } u &&
                string.Equals(u.Host, t.Host, StringComparison.OrdinalIgnoreCase) && u.Port == t.Port &&
                (user == null || string.Equals(x.User, user, StringComparison.Ordinal)));
        }
        if (site == null) return null;
        var segs = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        if (slash < 0 && ParseUrl(site.Url) is { } st) segs = st.StartDir.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        return segs.Count == 0 ? SitePath(site.Name) : $"{SitePath(site.Name)}\\{string.Join('\\', segs)}";
    }

    private static string SitePath(string name) => $"{Prefix}\\{name}";

    /// <summary>Where a server opens: its URL's start folder.</summary>
    public static string StartPath(FtpSite s)
    {
        var dir = ParseUrl(s.Url)?.StartDir ?? "/";
        var segs = dir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segs.Length == 0 ? SitePath(s.Name) : $"{SitePath(s.Name)}\\{string.Join('\\', segs)}";
    }

    public static string? ConnKey(string p) => Split(p) is { } x ? $"ftp:{x.Name.ToLowerInvariant()}" : null;

    public static string? RootOf(string p) => Split(p) is { } x ? SitePath(x.Name) : null;

    /// <summary>Tab title of a server root.</summary>
    public static string? Title(string p) => Parts(p) is { Count: 1 } v ? v[0] : null;

    /// <summary>name:\dir\sub</summary>
    public static string? Pretty(string p)
    {
        var v = Parts(p);
        if (v == null || v.Count == 0) return null;
        return v.Count == 1 ? v[0] : $"{v[0]}:\\{string.Join('\\', v.Skip(1))}";
    }

    /// <summary>Breadcrumb label of the server segment: "name (host)".</summary>
    public static string? CrumbLabel(string p)
    {
        if (Split(p) is not { } x) return null;
        return Site(x.Name) is { } s && ParseUrl(s.Url) is { } t ? $"{s.Name} ({t.Host})" : x.Name;
    }

    // ------------------------------------------------------------- connections

    // Idle connections per server name. DisconnectAll bumps the generation: connections handed out before that are
    // closed when they come back instead of returning to the pool (their settings may have changed).
    private static readonly object PoolLock = new();
    private static readonly Dictionary<string, Stack<FtpClient>> Idle = new(StringComparer.OrdinalIgnoreCase);
    private static int _generation;
    private const int MaxIdle = 4;

    private static readonly ConnectProgress _connecting = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Connections being opened right now: (label, phase, started). Thread-safe snapshot for the UI.</summary>
    public static List<(string Label, string Phase, DateTime Since)> ConnectingNow() => _connecting.Snapshot();

    public static (string Label, string Phase, DateTime Since)? ConnectingTo(string p) =>
        Split(p) is { } x ? _connecting.Get(x.Name) : null;

    private static void Phase(string name, string? phase) => _connecting.Set(name, name, phase);

    private static FtpClient Connect(FtpSite site)
    {
        var t = ParseUrl(site.Url) ?? throw new IOException($"{site.Name}: invalid URL \"{site.Url}\" (expected ftp://host[:port] or ftps://…)");
        var password = Credentials.Read(Credentials.FtpTarget(site.Name)) ?? "";
        var user = site.User.Trim().Length == 0 ? "anonymous" : site.User.Trim();
        var c = new FtpClient(t.Host, user, password, t.Port);
        c.Config.EncryptionMode = t.Tls;
        c.Config.ConnectTimeout = 15_000;
        c.Config.ReadTimeout = 60_000;
        c.Config.DataConnectionConnectTimeout = 15_000;
        c.Config.DataConnectionReadTimeout = 60_000;
        c.Config.TimeConversion = FtpDate.UTC;
        // only certificates Windows trusts (no "accept anything")
        c.ValidateCertificate += (_, e) => e.Accept = e.PolicyErrors == SslPolicyErrors.None;
        try
        {
            Phase(site.Name, $"connecting to {t.Host}:{t.Port}");
            c.Connect();
            return c;
        }
        catch (Exception e)
        {
            c.Dispose();
            var hostport = $"{t.Host}:{t.Port}";
            throw e switch
            {
                FtpAuthenticationException => new IOException($"{site.Name}: login failed for \"{user}\" – check the user name and password", e),
                TimeoutException or SocketException { SocketErrorCode: SocketError.TimedOut } => new IOException($"timeout connecting to {hostport}", e),
                System.Security.Authentication.AuthenticationException => new IOException($"{hostport}: TLS failed – {e.Message}", e),
                FtpInvalidCertificateException => new IOException($"{hostport}: the server's TLS certificate is not trusted", e),
                _ => new IOException($"can't connect to {hostport}: {e.Message}", e),
            };
        }
        finally
        {
            Phase(site.Name, null);
        }
    }

    /// <summary>An idle connection of the server, else a new one (connected outside the lock: other operations and
    /// servers stay usable meanwhile).</summary>
    private static (FtpClient Client, int Generation) Acquire(FtpSite site)
    {
        int gen;
        var stale = new List<FtpClient>();
        try
        {
            lock (PoolLock)
            {
                gen = _generation;
                if (Idle.TryGetValue(site.Name, out var idle))
                    while (idle.Count > 0)
                    {
                        var c = idle.Pop();
                        if (c.IsConnected) return (c, gen);
                        stale.Add(c);
                    }
            }
        }
        finally
        {
            foreach (var c in stale) Dispose(c);
        }
        return (Connect(site), gen);
    }

    /// <summary>Returns a connection to the pool, or closes it (broken, settings changed since, pool full).</summary>
    private static void Release(FtpSite site, FtpClient c, int gen, bool healthy)
    {
        lock (PoolLock)
        {
            if (healthy && gen == _generation && c.IsConnected)
            {
                if (!Idle.TryGetValue(site.Name, out var idle)) Idle[site.Name] = idle = new Stack<FtpClient>();
                if (idle.Count < MaxIdle)
                {
                    idle.Push(c);
                    return;
                }
            }
        }
        Dispose(c);
    }

    private static void Dispose(FtpClient c)
    {
        try { c.Dispose(); } catch { }
    }

    /// <summary>Closes all idle connections; busy ones are closed when their operation ends.</summary>
    public static void DisconnectAll()
    {
        List<FtpClient> idle;
        lock (PoolLock)
        {
            _generation++;
            idle = Idle.Values.SelectMany(s => s).ToList();
            Idle.Clear();
        }
        foreach (var c in idle) Dispose(c);
    }

    private static bool LooksDead(FtpClient c, Exception e)
    {
        if (e is SocketException or TimeoutException or ObjectDisposedException || e.InnerException is SocketException) return true;
        try { return !c.IsConnected; }
        catch { return true; }
    }

    /// <summary>Runs an operation on a pooled connection; reconnects once if the connection died.</summary>
    private static T RunOn<T>(string p, bool retry, Func<FtpClient, string, T> op)
    {
        var (site, remote) = Resolve(p);
        for (int attempt = 0; ; attempt++)
        {
            var (c, gen) = Acquire(site);
            bool healthy = true;
            try
            {
                return op(c, remote);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                bool dead = LooksDead(c, e);
                healthy = !dead;
                if (retry && attempt == 0 && dead) continue;
                throw e as IOException ?? new IOException(Message(e), e);
            }
            catch
            {
                healthy = false; // a cancelled transfer leaves the connection in an unknown state
                throw;
            }
            finally
            {
                Release(site, c, gen, healthy);
            }
        }
    }

    private static string Message(Exception e) => e is FtpCommandException fc ? $"{fc.Message} ({fc.CompletionCode})" : e.Message;

    // ---------------------------------------------------------------- listing

    private static DateTime? ToTime(DateTime t) => RemoteCommon.ToTime(t);

    private static Entry MakeEntry(string name, string path, bool isDir, long size, DateTime? modified) =>
        RemoteCommon.MakeEntry(name, path, isDir, size, modified);

    /// <summary>The "ftp:" listing: one folder per configured server (opening at its URL's start folder).</summary>
    internal static List<Entry> RootEntries() =>
        _sites.Select(s => MakeEntry(ParseUrl(s.Url) is { } t ? $"{s.Name}  —  {t.Host}" : s.Name, StartPath(s), true, 0, null)).ToList();

    private static bool IsDirItem(FtpClient c, FtpListItem e)
    {
        if (e.Type == FtpObjectType.Directory) return true;
        if (e.Type != FtpObjectType.Link) return false;
        if (e.LinkObject is { } lo) return lo.Type == FtpObjectType.Directory;
        try { return c.DirectoryExists(e.FullName); }
        catch (FtpCommandException) { return false; }
    }

    private static string RemoteJoin(string dir, string name) => dir == "/" ? "/" + name : $"{dir.TrimEnd('/')}/{name}";

    // AllFiles: without MLSD, FluentFTP sends a plain LIST and Unix servers (vsftpd, ProFTPD, ...) leave out dot files
    // such as .htaccess – also from recursive copies/deletes. AllFiles sends "LIST -a" (like Total Commander); a server
    // that rejects the flag gets the plain LIST.
    private static List<FtpListItem> ListRaw(FtpClient c, string dir)
    {
        FtpListItem[] all;
        try { all = c.GetListing(dir, FtpListOption.AllFiles); }
        catch (FtpCommandException) { all = c.GetListing(dir); }
        return all.Where(e => e.Name is not ("." or "..") && e.Name.Length > 0).ToList();
    }

    public static List<Entry> List(string p)
    {
        if (IsRoot(p)) return RootEntries();
        return RunOn(p, true, (c, rp) =>
        {
            var items = new List<Entry>();
            foreach (var e in ListRaw(c, rp))
                items.Add(MakeEntry(e.Name, VPath.Join(p, e.Name), IsDirItem(c, e), e.Type == FtpObjectType.File ? e.Size : 0, ToTime(e.Modified)));
            return items;
        });
    }

    public static bool Exists(string p)
    {
        if (IsRoot(p)) return true;
        try { return RunOn(p, true, (c, rp) => rp == "/" || c.FileExists(rp) || c.DirectoryExists(rp)); }
        catch { return false; }
    }

    // ----------------------------------------------------------- modifications

    public static void Mkdir(string p) => RunOn(p, true, (c, rp) =>
    {
        if (c.DirectoryExists(rp) || c.FileExists(rp)) throw new IOException($"{VPath.FileName(p)} already exists");
        c.CreateDirectory(rp, false);
        return 0;
    });

    public static void CreateFile(string p) => RunOn(p, true, (c, rp) =>
    {
        if (c.FileExists(rp) || c.DirectoryExists(rp)) throw new IOException($"{VPath.FileName(p)} already exists");
        c.UploadBytes([], rp, FtpRemoteExists.NoCheck, false);
        return 0;
    });

    public static void Rename(string from, string to)
    {
        var a = Split(from);
        var b = Split(to);
        if (a == null || b == null || !string.Equals(a.Value.Name, b.Value.Name, StringComparison.OrdinalIgnoreCase))
            throw new IOException("can't rename across servers");
        RunOn(from, true, (c, rp) =>
        {
            c.Rename(rp, b.Value.Remote);
            return 0;
        });
    }

    /// <summary>One item of a remote tree (parents before their children).</summary>
    private readonly record struct Node(string Path, bool IsDir, long Size, DateTime? Mtime);

    /// <summary>The tree below <paramref name="root"/> (links to folders are not followed: no cycles).</summary>
    private static List<Node> Walk(FtpClient c, string root)
    {
        var nodes = new List<Node>();
        if (root != "/" && !c.DirectoryExists(root))
        {
            if (!c.FileExists(root)) throw new IOException($"{root}: not found");
            long size = c.GetFileSize(root, 0);
            DateTime? mt = null;
            try { mt = ToTime(c.GetModifiedTime(root)); } catch (FtpCommandException) { }
            nodes.Add(new Node(root, false, Math.Max(0, size), mt));
            return nodes;
        }
        nodes.Add(new Node(root, true, 0, null));
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var e in ListRaw(c, dir))
            {
                var child = RemoteJoin(dir, e.Name);
                if (e.Type == FtpObjectType.Directory)
                {
                    nodes.Add(new Node(child, true, 0, ToTime(e.Modified)));
                    stack.Push(child);
                }
                else if (e.Type == FtpObjectType.File || (e.Type == FtpObjectType.Link && !IsDirItem(c, e)))
                    nodes.Add(new Node(child, false, Math.Max(0, e.Size), ToTime(e.Modified)));
            }
        }
        return nodes;
    }

    /// <summary>Deletes a file or a whole folder tree (permanently).</summary>
    public static void RemoveAll(string p)
    {
        if (Split(p) is not { Remote: not "/" }) throw new IOException("refusing to delete the root folder of the server");
        RunOn(p, false, (c, rp) =>
        {
            if (c.DirectoryExists(rp)) c.DeleteDirectory(rp);
            else c.DeleteFile(rp);
            return 0;
        });
    }

    public static long SizeOf(string p)
    {
        try { return RunOn(p, true, (c, rp) => Walk(c, rp).Sum(n => n.Size)); }
        catch { return 0; }
    }

    // ---------------------------------------------------------------- transfers

    private static void Pump(Stream src, Stream dst, CancellationToken cancel, Action<long> progress)
    {
        var buf = new byte[Chunk];
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            int r = src.Read(buf, 0, buf.Length);
            if (r == 0) break;
            dst.Write(buf, 0, r);
            progress(r);
        }
    }

    /// <summary>Copies a remote file / folder to <paramref name="local"/> (the full target path).</summary>
    public static void Download(string remote, string local, CancellationToken cancel, Action<long> progress)
    {
        RunOn(remote, false, (c, rp) =>
        {
            foreach (var n in Walk(c, rp))
            {
                var dest = local;
                foreach (var seg in n.Path[(rp == "/" ? 0 : rp.Length)..].Split('/', StringSplitOptions.RemoveEmptyEntries)) dest = Path.Combine(dest, seg);
                if (n.IsDir)
                {
                    Directory.CreateDirectory(dest);
                    continue;
                }
                try
                {
                    using var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.Read);
                    using var src = c.OpenRead(n.Path, FtpDataType.Binary, 0, false);
                    Pump(src, dst, cancel, progress);
                }
                catch (OperationCanceledException)
                {
                    try { File.Delete(dest); } catch { }
                    throw;
                }
                if (n.Mtime is { } t)
                {
                    try { File.SetLastWriteTimeUtc(dest, t); } catch { }
                }
            }
            return 0;
        });
    }

    /// <summary>Copies a local file / folder to <paramref name="remote"/> (the full target path).</summary>
    public static void Upload(string local, string remote, CancellationToken cancel, Action<long> progress)
    {
        RunOn(remote, false, (c, rp) =>
        {
            var tree = new List<(string Local, string Remote, bool IsDir)>();
            void Add(string l, string r)
            {
                if (Directory.Exists(l))
                {
                    tree.Add((l, r, true));
                    foreach (var child in Directory.EnumerateFileSystemEntries(l)) Add(child, RemoteJoin(r, Path.GetFileName(child)));
                }
                else if (File.Exists(l)) tree.Add((l, r, false));
                else throw new FileNotFoundException($"{l}: not found", l);
            }
            Add(local, rp);
            foreach (var (lp, rpath, isDir) in tree)
            {
                if (isDir)
                {
                    if (!c.DirectoryExists(rpath)) c.CreateDirectory(rpath, true);
                    continue;
                }
                try
                {
                    using var src = new FileStream(lp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var dst = c.OpenWrite(rpath, FtpDataType.Binary, false);
                    Pump(src, dst, cancel, progress);
                }
                catch (OperationCanceledException)
                {
                    try { if (c.IsConnected) c.DeleteFile(rpath); } catch { }
                    throw;
                }
                catch (FtpCommandException e)
                {
                    throw new IOException($"{rpath}: {Message(e)}", e);
                }
                try
                {
                    var m = File.GetLastWriteTimeUtc(lp);
                    c.SetModifiedTime(rpath, new DateTime(m.Ticks - m.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc));
                }
                catch (FtpCommandException) { } // MFMT not supported: the server's upload time stays
            }
            return 0;
        });
    }

    /// <summary>Reads at most <paramref name="max"/> bytes from the start of a remote file.</summary>
    public static byte[] ReadHead(string p, int max) => RunOn(p, true, (c, rp) =>
    {
        var all = new MemoryStream();
        bool partial;
        using (var f = c.OpenRead(rp, FtpDataType.Binary, 0, false))
        {
            var chunk = new byte[Math.Min(Chunk, Math.Max(max, 1))];
            while (all.Length < max)
            {
                int n = f.Read(chunk, 0, chunk.Length);
                if (n == 0) break;
                all.Write(chunk, 0, (int)Math.Min(n, max - all.Length));
            }
            partial = all.Length >= max; // (the data stream's Length is often unknown)
        }
        // an aborted transfer leaves the control connection in doubt: drop it (Release disposes it)
        if (partial)
        {
            try { c.Disconnect(); } catch { }
        }
        return all.ToArray();
    });

    /// <summary>Downloads to a temp file (to open / edit it) and returns its path.</summary>
    public static string FetchTemp(string p) =>
        RemoteCommon.FetchTemp(p, "mavyex-ftp", (remote, local) => Download(remote, local, CancellationToken.None, _ => { }));
}
