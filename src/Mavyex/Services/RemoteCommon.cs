using System.Security.Cryptography;
using System.Text;
using Mavyex.Core;

namespace Mavyex.Services;

/// <summary>Pieces shared by <see cref="Sftp"/> and <see cref="Ftp"/>.</summary>
internal static class RemoteCommon
{
    /// <summary>Server time → UTC; DateTime.MinValue (the libraries' "no time") → null.</summary>
    public static DateTime? ToTime(DateTime t) =>
        t == DateTime.MinValue ? null : DateTime.SpecifyKind(t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : t, DateTimeKind.Utc);

    /// <summary>A listing row. Extension like Rust's name.rsplit_once('.') (".bashrc" → "bashrc"); dot files are
    /// hidden; a negative size (FTP: unknown) becomes 0.</summary>
    public static Entry MakeEntry(string name, string path, bool isDir, long size, DateTime? modified)
    {
        int dot = name.LastIndexOf('.');
        var ext = isDir || dot < 0 ? "" : name[(dot + 1)..].ToLowerInvariant();
        return new Entry
        {
            Name = name, Path = path, IsDir = isDir, Size = Math.Max(0, size), Modified = modified, Hidden = name.StartsWith('.'), Ext = ext,
        };
    }

    /// <summary>Downloads a remote file into a stable per-path temp folder (%TEMP%\<paramref name="folder"/>\hash) so
    /// opening the same file again reuses it; returns the local path.</summary>
    public static string FetchTemp(string p, string folder, Action<string, string> download)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(p)), 0, 8);
        var dir = Path.Combine(Path.GetTempPath(), folder, hash);
        Directory.CreateDirectory(dir);
        var name = VPath.FileName(p) ?? throw new IOException("no file name");
        var target = Path.Combine(dir, name);
        download(p, target);
        return target;
    }
}

/// <summary>Connections being opened right now (shown by the UI while a folder loads). Thread-safe.</summary>
internal sealed class ConnectProgress(IEqualityComparer<string> keys)
{
    private readonly Dictionary<string, (string Label, string Phase, DateTime Since)> map = new(keys);

    /// <summary>Sets the phase of a connection (keeping its start time); null = done.</summary>
    public void Set(string key, string label, string? phase)
    {
        lock (map)
        {
            if (phase == null) map.Remove(key);
            else map[key] = (label, phase, map.TryGetValue(key, out var old) ? old.Since : DateTime.Now);
        }
    }

    public List<(string Label, string Phase, DateTime Since)> Snapshot()
    {
        lock (map) return map.Values.ToList();
    }

    public (string Label, string Phase, DateTime Since)? Get(string key)
    {
        lock (map) return map.TryGetValue(key, out var v) ? v : null;
    }
}
