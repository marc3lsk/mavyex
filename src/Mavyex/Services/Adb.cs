using System.Diagnostics;
using System.Text;
using Mavyex.Core;

namespace Mavyex.Services;

// Android devices over adb.exe (like Android Studio's Device Explorer), modelled on Ftp.cs.
//
// Virtual paths: adb:\<serial>\sdcard\Download = "/sdcard/Download" on that device; "adb:" alone lists the attached
// devices. Everything runs through the adb.exe command line (Android SDK platform-tools): listings and file operations
// as `adb -s <serial> shell <sh command>` (toybox find / stat / mv / rm, Android 6+), transfers as `adb pull` /
// `adb push` per file. The API is blocking and thread-safe; call it from worker threads or short UI actions. Errors
// are thrown as IOException with a user-readable message, a cancelled transfer throws OperationCanceledException.
//
// App-private folders (/data/data/<pkg>, /data/user/<n>/<pkg>) of debuggable apps work like in Android Studio: every
// command runs as the app (`run-as <pkg> sh -c '…'`); pull / push can't reach those folders, so files go through a temp
// file in /data/local/tmp (`run-as <pkg> cat src > tmp` + pull, push + `run-as <pkg> sh -c 'cat > dest' < tmp`; the
// redirections are done by the outer shell user). `adb shell` / exec-in / exec-out can't carry the data directly: on
// Windows they are not binary-safe, and exec-* report neither exit codes nor stderr. /data, /data/data and /data/user
// can't be listed by the shell user: they get synthetic listings (the debuggable apps).
//
// Not done: root (adb root / su), installing APKs, logcat.

/// <summary>One attached device (`adb devices -l`).</summary>
public sealed record AdbDevice(string Serial, string State, string Model);

/// <summary>Where a device command runs: as the shell user, or (<see cref="Pkg"/> set) as a debuggable app via run-as
/// (<see cref="User"/> = Android user id, <see cref="Root"/> = the app's data folder).</summary>
internal readonly record struct AdbCtx(string Serial, string? Pkg = null, string User = "0", string Root = "");

public static class Adb
{
    public const string Prefix = "adb:";

    /// <summary>Where a device opens: the shared storage (/sdcard).</summary>
    public const string StartDir = "/sdcard";

    // ---------------------------------------------------------------- adb.exe

    private static string? _exe;
    private static readonly object ExeLock = new();

    /// <summary>adb.exe: ANDROID_HOME / ANDROID_SDK_ROOT, the default Android Studio SDK folder, then PATH; null when
    /// none is found.</summary>
    public static string? FindExe()
    {
        lock (ExeLock)
        {
            if (_exe != null && File.Exists(_exe)) return _exe;
            var candidates = new List<string>();
            foreach (var env in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
                if (Environment.GetEnvironmentVariable(env) is { Length: > 0 } sdk) candidates.Add(Path.Combine(sdk, "platform-tools", "adb.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe"));
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try { candidates.Add(Path.Combine(dir.Trim().Trim('"'), "adb.exe")); } catch (ArgumentException) { }
            }
            _exe = candidates.FirstOrDefault(File.Exists);
            return _exe;
        }
    }

    private static string Exe() => FindExe() ??
        throw new IOException("adb.exe not found – install the Android SDK Platform-Tools (or Android Studio) or add adb to PATH");

    private static ProcessStartInfo Psi(IEnumerable<string> args, bool binary = false)
    {
        var psi = new ProcessStartInfo(Exe())
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, StandardErrorEncoding = Encoding.UTF8,
        };
        if (!binary) psi.StandardOutputEncoding = Encoding.UTF8;
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    private static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(true); } catch { }
    }

    /// <summary>Runs adb.exe and returns (exit code, stdout, stderr). <paramref name="tick"/> is called about every
    /// 300 ms while it runs (transfer progress).</summary>
    internal static (int Exit, string Out, string Err) Run(IEnumerable<string> args, CancellationToken cancel = default,
        int timeoutMs = 120_000, Action? tick = null)
    {
        using var p = Process.Start(Psi(args)) ?? throw new IOException("can't start adb.exe");
        p.StandardInput.Close();
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        Wait(p, cancel, timeoutMs, tick);
        return (p.ExitCode, outTask.Result, errTask.Result);
    }

    /// <summary>Runs adb.exe and returns its raw stdout (exec-out).</summary>
    private static (int Exit, byte[] Out, string Err) RunBinary(IEnumerable<string> args, int timeoutMs = 120_000)
    {
        using var p = Process.Start(Psi(args, true)) ?? throw new IOException("can't start adb.exe");
        p.StandardInput.Close();
        var ms = new MemoryStream();
        var outTask = p.StandardOutput.BaseStream.CopyToAsync(ms);
        var errTask = p.StandardError.ReadToEndAsync();
        Wait(p, default, timeoutMs, null);
        outTask.Wait();
        return (p.ExitCode, ms.ToArray(), errTask.Result);
    }

    private static void Wait(Process p, CancellationToken cancel, int timeoutMs, Action? tick)
    {
        var sw = Stopwatch.StartNew();
        while (!p.WaitForExit(tick == null ? 100 : 300))
        {
            if (cancel.IsCancellationRequested)
            {
                Kill(p);
                p.WaitForExit();
                cancel.ThrowIfCancellationRequested();
            }
            if (timeoutMs > 0 && sw.ElapsedMilliseconds > timeoutMs)
            {
                Kill(p);
                throw new IOException("adb did not answer in time");
            }
            tick?.Invoke();
        }
        p.WaitForExit(); // flushes the redirected streams
    }

    /// <summary>adb's stderr → one readable line ("adb.exe: device 'x' not found" → "device 'x' not found").</summary>
    internal static string Clean(string err, string fallback)
    {
        var line = err.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && !l.StartsWith('*')) ?? "";
        foreach (var pre in new[] { "adb.exe: error: ", "adb: error: ", "adb.exe: ", "adb: ", "error: " })
            if (line.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) line = line[pre.Length..];
        return line.Length == 0 ? fallback : line;
    }

    /// <summary>Single-quotes a string for the device's sh.</summary>
    internal static string Q(string s) => $"'{s.Replace("'", "'\\''")}'";

    /// <summary>Runs a sh command on the device (as the shell user); throws IOException (stderr) when it fails.</summary>
    private static string Shell(string serial, string command, int timeoutMs = 120_000)
    {
        var (exit, output, err) = Run(["-s", serial, "shell", command], default, timeoutMs);
        if (exit != 0) throw new IOException(Clean(err.Length > 0 ? err : output, $"adb shell failed ({exit})"));
        return output;
    }

    /// <summary>Runs a sh command in the context (as the app for an app folder).</summary>
    private static string Shell(AdbCtx c, string command, int timeoutMs = 120_000) => Shell(c.Serial, Sh(c, command), timeoutMs);

    /// <summary>The device command that runs <paramref name="command"/> in the context: as is, or wrapped in run-as.</summary>
    internal static string Sh(AdbCtx c, string command) => c.Pkg == null
        ? command
        : $"run-as {Q(c.Pkg)}{(c.User == "0" ? "" : $" --user {c.User}")} sh -c {Q(command)}";

    /// <summary>A debuggable app's folder: /data/data/&lt;pkg&gt;[/…] or /data/user/&lt;n&gt;/&lt;pkg&gt;[/…] →
    /// (package, user, its data folder); else null.</summary>
    internal static (string Pkg, string User, string Root)? AppOf(string remote)
    {
        var s = remote.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (s.Length >= 3 && s[0] == "data" && s[1] == "data") return (s[2], "0", $"/data/data/{s[2]}");
        if (s.Length >= 4 && s[0] == "data" && s[1] == "user" && s[2].All(char.IsAsciiDigit)) return (s[3], s[2], $"/data/user/{s[2]}/{s[3]}");
        return null;
    }

    internal static AdbCtx CtxOf(string serial, string remote) =>
        AppOf(remote) is { } a ? new AdbCtx(serial, a.Pkg, a.User, a.Root) : new AdbCtx(serial);

    /// <summary>A unique temp file on the device, readable / writable by the shell user.</summary>
    private static string DeviceTemp() => $"/data/local/tmp/mavyex-{Guid.NewGuid():N}";

    // ----------------------------------------------------------------- devices

    private static readonly object DevLock = new();
    private static Dictionary<string, AdbDevice> _devices = new(StringComparer.Ordinal);

    private static readonly ConnectProgress _connecting = new(StringComparer.Ordinal);

    public static List<(string Label, string Phase, DateTime Since)> ConnectingNow() => _connecting.Snapshot();

    public static (string Label, string Phase, DateTime Since)? ConnectingTo(string p) => IsRemote(p) ? _connecting.Get("adb") : null;

    /// <summary>Parses `adb devices -l`.</summary>
    internal static List<AdbDevice> ParseDevices(string output)
    {
        var list = new List<AdbDevice>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("List of devices") || line.StartsWith('*')) continue;
            var f = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 2) continue;
            var model = f.Skip(2).FirstOrDefault(x => x.StartsWith("model:"))?[6..].Replace('_', ' ') ?? "";
            var state = f[1] == "no" && f.Length > 2 && f[2] == "permissions" ? "no permissions" : f[1];
            list.Add(new AdbDevice(f[0], state, model));
        }
        return list;
    }

    /// <summary>Attached devices (starts the adb server when needed); also refreshes the cache used for labels.</summary>
    public static List<AdbDevice> Devices()
    {
        _connecting.Set("adb", "adb", "listing devices");
        try
        {
            var (exit, output, err) = Run(["devices", "-l"], default, 30_000);
            if (exit != 0) throw new IOException(Clean(err, "adb devices failed"));
            var list = ParseDevices(output);
            lock (DevLock) _devices = list.ToDictionary(d => d.Serial, StringComparer.Ordinal);
            return list;
        }
        finally
        {
            _connecting.Set("adb", "adb", null);
        }
    }

    private static AdbDevice? Cached(string serial)
    {
        lock (DevLock) return _devices.GetValueOrDefault(serial);
    }

    private static string Label(string serial) => Cached(serial) is { Model.Length: > 0 } d ? d.Model : serial;

    // ------------------------------------------------------------------- paths

    internal static List<string>? Parts(string p)
    {
        var s = p.Replace('/', '\\');
        if (!s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return s[Prefix.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    public static bool IsRemote(string p) => Parts(p) != null;

    /// <summary>"adb:" itself – the list of devices.</summary>
    public static bool IsRoot(string p) => Parts(p) is { Count: 0 };

    /// <summary>(serial, absolute device path) of a virtual path.</summary>
    internal static (string Serial, string Remote)? Split(string p)
    {
        var v = Parts(p);
        if (v == null || v.Count == 0) return null;
        return (v[0], "/" + string.Join('/', v.Skip(1)));
    }

    /// <summary>(command context, absolute device path) of a virtual path.</summary>
    private static (AdbCtx Ctx, string Remote) Resolve(string p)
    {
        var (serial, remote) = Split(p) ?? throw new IOException($"not a valid Android device location: {p}");
        return (CtxOf(serial, remote), remote);
    }

    internal static string DevicePath(string serial, string remote)
    {
        var segs = remote.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segs.Length == 0 ? $"{Prefix}\\{serial}" : $"{Prefix}\\{serial}\\{string.Join('\\', segs)}";
    }

    /// <summary>adb://serial/dir → virtual path (adb://serial alone opens /sdcard).</summary>
    public static string? FromUrl(string s)
    {
        if (!s.StartsWith("adb://", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = s[6..];
        int slash = rest.IndexOf('/');
        string serial = slash < 0 ? rest : rest[..slash], path = slash < 0 ? "" : rest[slash..];
        if (serial.Length == 0) return Prefix;
        if (path.Trim('/').Length == 0) path = slash < 0 ? StartDir : "/";
        return DevicePath(serial, string.Join('/', path.Split('/').Select(Uri.UnescapeDataString)));
    }

    public static string? ConnKey(string p) => Split(p) is { } x ? $"adb:{x.Serial}" : null;

    public static string? RootOf(string p) => Split(p) is { } x ? DevicePath(x.Serial, "/") : null;

    /// <summary>Tab title of a device root.</summary>
    public static string? Title(string p) => Parts(p) is { Count: 1 } v ? Label(v[0]) : null;

    /// <summary>Model:\sdcard\dir</summary>
    public static string? Pretty(string p)
    {
        var v = Parts(p);
        if (v == null || v.Count == 0) return null;
        return v.Count == 1 ? Label(v[0]) : $"{Label(v[0])}:\\{string.Join('\\', v.Skip(1))}";
    }

    /// <summary>Breadcrumb label of the device segment: "Model (serial)".</summary>
    public static string? CrumbLabel(string p) =>
        Split(p) is { } x ? (Cached(x.Serial) is { Model.Length: > 0 } d ? $"{d.Model} ({x.Serial})" : x.Serial) : null;

    /// <summary>Nothing is kept open (every call is its own adb.exe); forgets the cached adb.exe location.</summary>
    public static void DisconnectAll()
    {
        lock (ExeLock) _exe = null;
    }

    // ----------------------------------------------------------------- listing

    /// <summary>The "adb:" listing: one folder per attached device (opening at /sdcard).</summary>
    internal static List<Entry> RootEntries() => Devices().Select(d =>
    {
        var name = d.State switch
        {
            "device" => d.Model.Length > 0 ? $"{d.Model}  —  {d.Serial}" : d.Serial,
            "unauthorized" => $"{d.Serial}  —  unauthorized: allow USB debugging on the device",
            _ => $"{(d.Model.Length > 0 ? d.Model : d.Serial)}  —  {d.State}",
        };
        return RemoteCommon.MakeEntry(name, DevicePath(d.Serial, StartDir), true, 0, null);
    }).ToList();

    /// <summary>One `stat -c '%f|%s|%Y|%n'` line (mode in hex, size, mtime, path).</summary>
    internal readonly record struct Node(string Path, bool IsDir, long Size, DateTime? Mtime);

    private const string StatFmt = "'%f|%s|%Y|%n'";

    internal static List<Node> ParseStat(string output)
    {
        var nodes = new List<Node>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var f = line.Split('|', 4);
            if (f.Length < 4 || f[3].Length == 0) continue;
            if (!uint.TryParse(f[0], System.Globalization.NumberStyles.HexNumber, null, out var mode)) continue;
            long.TryParse(f[1], out var size);
            DateTime? mt = long.TryParse(f[2], out var secs) && secs > 0 ? DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime : null;
            bool isDir = (mode & 0xF000) == 0x4000;
            nodes.Add(new Node(f[3], isDir, isDir ? 0 : size, mt));
        }
        return nodes;
    }

    /// <summary>stat of the path itself (depth 0) or of everything below it; links are followed (-L) but find does
    /// not descend into linked folders (no cycles). -H: a start path that is a link (/sdcard) is followed.</summary>
    private static List<Node> Find(AdbCtx c, string remote, string depth, string filter = "")
    {
        var cmd = Sh(c, $"find -H {Q(remote)} {depth} {filter} -exec stat -L -c {StatFmt} {{}} +");
        var (exit, output, err) = Run(["-s", c.Serial, "shell", cmd], default, 600_000);
        var nodes = ParseStat(output);
        // partial errors (an unreadable subfolder, a broken link) keep the rest; nothing at all = the error
        if (exit != 0 && nodes.Count == 0) throw new IOException(Clean(err.Length > 0 ? err : output, $"can't read {remote}"));
        return nodes;
    }

    private static string NameOf(string devicePath) => devicePath[(devicePath.TrimEnd('/').LastIndexOf('/') + 1)..].TrimEnd('/');

    /// <summary>The shell command printing the debuggable third-party apps of an Android user, one per line.</summary>
    internal static string DebuggableAppsCommand(string user)
    {
        var u = user == "0" ? "" : $" --user {user}";
        return $"for p in $(pm list packages -3{u} | cut -d: -f2); do run-as \"$p\"{u} true >/dev/null 2>&1 && echo \"$p\"; done; true"; // (the loop's status is the last run-as)
    }

    /// <summary>Folders the shell user can't list: what to show instead (null = nothing, show the error).</summary>
    private static List<string>? Synthetic(string serial, string remote)
    {
        var s = remote.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (s is ["data"]) return ["data", "local", "user"];
        if (s is ["data", "local"]) return ["tmp"];
        if (s is ["data", "user"]) return ["0"];
        if (s is ["data", "data"] || (s is ["data", "user", var n] && n.All(char.IsAsciiDigit)))
        {
            var apps = Shell(serial, DebuggableAppsCommand(s.Length == 3 ? s[2] : "0"), 120_000)
                .Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (apps.Count == 0) throw new IOException("no debuggable apps on this device – only their folders can be opened (run-as)");
            return apps;
        }
        return null;
    }

    public static List<Entry> List(string p)
    {
        if (IsRoot(p)) return RootEntries();
        var (c, remote) = Resolve(p);
        if (Cached(c.Serial) == null)
        {
            try { Devices(); } catch { } // only for the labels
        }
        List<Node> nodes;
        try
        {
            nodes = Find(c, remote, "-mindepth 1 -maxdepth 1");
        }
        catch (IOException) when (c.Pkg == null)
        {
            var names = Synthetic(c.Serial, remote);
            if (names == null) throw;
            return names.Select(n => RemoteCommon.MakeEntry(n, VPath.Join(p, n), true, 0, null)).ToList();
        }
        return nodes
            .Select(n => (n, name: NameOf(n.Path)))
            .Where(x => x.name.Length > 0)
            .Select(x => RemoteCommon.MakeEntry(x.name, VPath.Join(p, x.name), x.n.IsDir, x.n.Size, x.n.Mtime))
            .ToList();
    }

    public static bool Exists(string p)
    {
        if (IsRoot(p)) return true;
        try
        {
            var (c, remote) = Resolve(p);
            return Shell(c, $"if [ -e {Q(remote)} ] || [ -L {Q(remote)} ]; then echo 1; else echo 0; fi", 30_000).Trim() == "1";
        }
        catch
        {
            return false;
        }
    }

    // ----------------------------------------------------------- modifications

    private static string FailIfExists(string remote, string name) =>
        $"if [ -e {Q(remote)} ] || [ -L {Q(remote)} ]; then echo {Q(name + " already exists")} >&2; exit 1; fi; ";

    public static void Mkdir(string p)
    {
        var (c, remote) = Resolve(p);
        Shell(c, FailIfExists(remote, VPath.FileName(p) ?? remote) + $"mkdir -- {Q(remote)}");
    }

    public static void CreateFile(string p)
    {
        var (c, remote) = Resolve(p);
        Shell(c, FailIfExists(remote, VPath.FileName(p) ?? remote) + $": > {Q(remote)}");
    }

    public static void Rename(string from, string to)
    {
        var (a, ra) = Resolve(from);
        var (b, rb) = Resolve(to);
        if (a.Serial != b.Serial) throw new IOException("can't rename across devices");
        if (a.Pkg != b.Pkg || a.User != b.User) throw new IOException("can't move files out of an app's folder by renaming – copy them");
        Shell(a, FailIfExists(rb, VPath.FileName(to) ?? rb) + $"mv -- {Q(ra)} {Q(rb)}");
    }

    /// <summary>Deletes a file or a whole folder tree (permanently).</summary>
    public static void RemoveAll(string p)
    {
        var (c, remote) = Resolve(p);
        if (remote.Trim('/').Length == 0) throw new IOException("refusing to delete the root folder of the device");
        // rm -rf of the app folder itself would empty it (the folder stays: its parent belongs to the system)
        if (c.Pkg != null && remote.TrimEnd('/') == c.Root) throw new IOException($"refusing to delete the data folder of {c.Pkg}");
        Shell(c, $"rm -rf -- {Q(remote)}", 0);
    }

    public static long SizeOf(string p)
    {
        try
        {
            var (c, remote) = Resolve(p);
            return Find(c, remote, "", "-type f").Sum(n => n.Size);
        }
        catch
        {
            return 0;
        }
    }

    // --------------------------------------------------------------- transfers

    private static string RelPath(string root, string path)
    {
        var r = root.TrimEnd('/');
        return path.Length > r.Length ? path[(r.Length + 1)..] : "";
    }

    /// <summary>adb pull of one file to <paramref name="dest"/>; progress comes from the growing local file.</summary>
    private static void Pull(string serial, string devicePath, string dest, long size, CancellationToken cancel, Action<long> progress)
    {
        long reported = 0;
        void Probe()
        {
            try
            {
                var len = new FileInfo(dest).Length;
                if (len > reported && len <= size)
                {
                    progress(len - reported);
                    reported = len;
                }
            }
            catch { }
        }
        try
        {
            if (File.Exists(dest)) File.Delete(dest); // so the probe doesn't count the old file
            var (exit, output, err) = Run(["-s", serial, "pull", "-a", devicePath, dest], cancel, 0, Probe);
            if (exit != 0) throw new IOException($"{devicePath}: {Clean(err.Length > 0 ? err : output, "adb pull failed")}");
        }
        catch (OperationCanceledException)
        {
            try { File.Delete(dest); } catch { }
            throw;
        }
        if (size > reported) progress(size - reported);
    }

    /// <summary>adb push of one file; progress is polled from the device while a big file goes up.</summary>
    private static void Push(string serial, string local, string devicePath, long size, CancellationToken cancel, Action<long> progress)
    {
        long reported = 0;
        var sw = Stopwatch.StartNew();
        void Probe()
        {
            if (size < 8 << 20 || sw.ElapsedMilliseconds < 1000) return; // small files: not worth an extra adb call
            sw.Restart();
            try
            {
                var (_, o, _) = Run(["-s", serial, "shell", $"stat -c %s {Q(devicePath)} 2>/dev/null"], default, 5_000);
                if (long.TryParse(o.Trim(), out var len) && len > reported && len <= size)
                {
                    progress(len - reported);
                    reported = len;
                }
            }
            catch { }
        }
        try
        {
            var (exit, output, err) = Run(["-s", serial, "push", local, devicePath], cancel, 0, Probe);
            if (exit != 0) throw new IOException($"{devicePath}: {Clean(err.Length > 0 ? err : output, "adb push failed")}");
        }
        catch (OperationCanceledException)
        {
            try { Run(["-s", serial, "shell", $"rm -f -- {Q(devicePath)}"], default, 10_000); } catch { }
            throw;
        }
        if (size > reported) progress(size - reported);
    }

    /// <summary>Copies a device file / folder to <paramref name="local"/> (the full target path), file by file with
    /// `adb pull -a` (keeps the modification time). App files are first copied to a device temp file.</summary>
    public static void Download(string remote, string local, CancellationToken cancel, Action<long> progress)
    {
        var (c, rp) = Resolve(remote);
        var nodes = Find(c, rp, "");
        if (nodes.Count == 0) throw new IOException($"{rp}: not found");
        foreach (var n in nodes)
        {
            cancel.ThrowIfCancellationRequested();
            var dest = local;
            foreach (var seg in RelPath(rp, n.Path).Split('/', StringSplitOptions.RemoveEmptyEntries)) dest = Path.Combine(dest, seg);
            if (n.IsDir)
            {
                Directory.CreateDirectory(dest);
                continue;
            }
            if (c.Pkg == null)
            {
                Pull(c.Serial, n.Path, dest, n.Size, cancel, progress);
                continue;
            }
            var tmp = DeviceTemp();
            try
            {
                Shell(c.Serial, $"{Sh(c, $"cat -- {Q(n.Path)}")} > {Q(tmp)}", 0);
                Pull(c.Serial, tmp, dest, n.Size, cancel, progress);
            }
            finally
            {
                try { Run(["-s", c.Serial, "shell", $"rm -f -- {Q(tmp)}"], default, 10_000); } catch { }
            }
            if (n.Mtime is { } t)
            {
                try { File.SetLastWriteTimeUtc(dest, t); } catch { }
            }
        }
    }

    /// <summary>Copies a local file / folder to <paramref name="remote"/> (the full target path): folders with one
    /// `mkdir -p`, files one by one with `adb push`. App files go through a device temp file and keep their mtime
    /// with `touch -d @seconds`.</summary>
    public static void Upload(string local, string remote, CancellationToken cancel, Action<long> progress)
    {
        var (c, rp) = Resolve(remote);
        var dirs = new List<string>();
        var files = new List<(string Local, string Remote, long Size)>();
        void Add(string l, string r)
        {
            if (Directory.Exists(l))
            {
                dirs.Add(r);
                foreach (var child in Directory.EnumerateFileSystemEntries(l)) Add(child, $"{r.TrimEnd('/')}/{Path.GetFileName(child)}");
            }
            else if (File.Exists(l)) files.Add((l, r, new FileInfo(l).Length));
            else throw new FileNotFoundException($"{l}: not found", l);
        }
        Add(local, rp);
        foreach (var chunk in dirs.Chunk(100))
            Shell(c, "mkdir -p -- " + string.Join(' ', chunk.Select(Q)));
        foreach (var (lp, rpath, size) in files)
        {
            cancel.ThrowIfCancellationRequested();
            if (c.Pkg == null)
            {
                Push(c.Serial, lp, rpath, size, cancel, progress);
                continue;
            }
            var tmp = DeviceTemp();
            try
            {
                Push(c.Serial, lp, tmp, size, cancel, progress);
                var secs = new DateTimeOffset(File.GetLastWriteTimeUtc(lp)).ToUnixTimeSeconds();
                Shell(c.Serial, $"{Sh(c, $"cat > {Q(rpath)} && touch -m -d @{secs} {Q(rpath)}")} < {Q(tmp)}", 0);
            }
            finally
            {
                try { Run(["-s", c.Serial, "shell", $"rm -f -- {Q(tmp)}"], default, 10_000); } catch { }
            }
        }
    }

    /// <summary>Reads at most <paramref name="max"/> bytes from the start of a device file (exec-out: binary-safe,
    /// but without exit code / stderr – an empty result is checked separately).</summary>
    public static byte[] ReadHead(string p, int max)
    {
        var (c, remote) = Resolve(p);
        var (exit, bytes, err) = RunBinary(["-s", c.Serial, "exec-out", Sh(c, $"head -c {Math.Max(max, 0)} {Q(remote)} 2>/dev/null")]);
        if (exit != 0 && bytes.Length == 0) throw new IOException(Clean(err, $"can't read {remote}"));
        if (bytes.Length == 0)
            Shell(c, $"if [ ! -r {Q(remote)} ]; then echo {Q(remote + ": permission denied")} >&2; exit 1; fi");
        return bytes;
    }

    /// <summary>Downloads to a temp file (to open / edit it) and returns its path.</summary>
    public static string FetchTemp(string p) =>
        RemoteCommon.FetchTemp(p, "mavyex-adb", (remote, local) => Download(remote, local, CancellationToken.None, _ => { }));

    /// <summary>SHA-256 of device files (one `sha256sum` per 200 files and context, nothing is downloaded): virtual
    /// path → hex. Files that can't be hashed are left out.</summary>
    public static Dictionary<string, string> Sha256Many(IReadOnlyList<string> paths)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var items = paths.Where(p => Split(p) != null).Select(p => (Virtual: p, R: Resolve(p))).ToList();
        foreach (var group in items.GroupBy(x => x.R.Ctx))
        {
            foreach (var chunk in group.Chunk(200))
            {
                var cmd = Sh(group.Key, "sha256sum -- " + string.Join(' ', chunk.Select(x => Q(x.R.Remote))));
                var (exit, output, _) = Run(["-s", group.Key.Serial, "shell", cmd], default, 600_000);
                if (exit == 127) throw new IOException("sha256sum is not available on the device");
                var sums = Sftp.ParseSums(output);
                foreach (var x in chunk)
                    if (sums.TryGetValue(x.R.Remote, out var h)) result[x.Virtual] = h;
            }
        }
        return result;
    }
}
