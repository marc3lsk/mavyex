using Mavyex.Core;
using Mavyex.Native;

namespace Mavyex.Services;

/// <summary>Where FTP passwords live (the Windows Credential Manager in the app, a dictionary in tests).</summary>
public interface ICredentialStore
{
    string? Read(string target);
    void Write(string target, string user, string password);
    void Delete(string target);
}

public sealed class WindowsCredentialStore : ICredentialStore
{
    public static readonly WindowsCredentialStore Instance = new();
    public string? Read(string target) => Credentials.Read(target);
    public void Write(string target, string user, string password) => Credentials.Write(target, user, password);
    public void Delete(string target) => Credentials.Delete(target);
}

/// <summary>One FTP server being edited in the settings dialog. <see cref="OrigName"/> = its name when the dialog
/// opened (null for a new row) to move / delete its password; <see cref="Password"/> = a newly typed password
/// (null = keep the stored one).</summary>
public sealed class FtpSiteEdit
{
    public string Name = "", Url = "", User = "";
    public string? OrigName;
    public string? Password;
    public bool HasPassword;
}

/// <summary>Loading / validating / saving the FTP server list together with the passwords.</summary>
public static class FtpSettings
{
    public static List<FtpSiteEdit> Edit(IEnumerable<FtpSite> sites, ICredentialStore creds) =>
        sites.Select(s => new FtpSiteEdit
        {
            Name = s.Name, Url = s.Url, User = s.User, OrigName = s.Name,
            HasPassword = creds.Read(Credentials.FtpTarget(s.Name)) != null,
        }).ToList();

    /// <summary>A row the user never filled in (name empty, URL empty or just the "ftp://" template) is ignored.</summary>
    private static bool IsBlank(FtpSiteEdit r) => r.Name.Trim().Length == 0 && r.Url.Trim() is "" or "ftp://";

    /// <summary>Validates the rows, stores / moves / deletes the passwords and returns the new server list, or an error
    /// message (a validation error changes nothing; a Credential Manager failure may leave some passwords updated).
    /// <paramref name="current"/> = the servers saved so far (their passwords are
    /// deleted when they are gone).</summary>
    public static (List<FtpSite>? Sites, string? Error) Save(IEnumerable<FtpSiteEdit> edits, IEnumerable<FtpSite> current, ICredentialStore creds)
    {
        var rows = edits.Where(r => !IsBlank(r)).Select(r => new FtpSiteEdit
        {
            Name = r.Name.Trim(), Url = r.Url.Trim(), User = r.User.Trim(), OrigName = r.OrigName, Password = r.Password, HasPassword = r.HasPassword,
        }).ToList();
        foreach (var r in rows)
        {
            if (!Ftp.ValidName(r.Name)) return (null, $"\"{r.Name}\": a name is required and can't contain \\ / : * ? \" < > |");
            if (Ftp.ParseUrl(r.Url) == null) return (null, $"{r.Name}: invalid URL \"{r.Url}\" – use ftp://host[:port][/folder] or ftps://…");
        }
        var dup = rows.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) return (null, $"the name \"{dup.Key}\" is used twice");
        try
        {
            // read every kept password first: renames may swap names (A→B, B→A)
            var kept = rows.ToDictionary(r => r, r => r.Password is { Length: > 0 } || r.OrigName == null ? null : creds.Read(Credentials.FtpTarget(r.OrigName)));
            var keep = new HashSet<string>(rows.Select(r => r.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var gone in current.Select(s => s.Name).Concat(rows.Select(r => r.OrigName ?? "")))
                if (gone.Length > 0 && !keep.Contains(gone)) creds.Delete(Credentials.FtpTarget(gone));
            foreach (var r in rows)
            {
                var target = Credentials.FtpTarget(r.Name);
                if (r.Password is { Length: > 0 } pw) creds.Write(target, r.User, pw);
                else if (kept[r] is { } old) creds.Write(target, r.User, old); // also refreshes the user name
                else if (r.OrigName != null && !string.Equals(r.OrigName, r.Name, StringComparison.OrdinalIgnoreCase)) creds.Delete(target);
            }
        }
        catch (IOException e)
        {
            return (null, e.Message);
        }
        return (rows.Select(r => new FtpSite { Name = r.Name, Url = r.Url, User = r.User }).ToList(), null);
    }
}
