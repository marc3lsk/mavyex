using Mavyex.Core;
using Mavyex.Native;
using Mavyex.Services;
using Xunit;

namespace Mavyex.Tests;

/// <summary>Saving the FTP server list together with the passwords (in-memory credential store).</summary>
public sealed class FtpSettingsTests
{
    private sealed class MemCreds : ICredentialStore
    {
        // the Credential Manager compares target names case-insensitively
        public readonly Dictionary<string, (string User, string Pw)> Map = new(StringComparer.OrdinalIgnoreCase);
        public string? Read(string target) => Map.TryGetValue(target, out var v) ? v.Pw : null;
        public void Write(string target, string user, string password) => Map[target] = (user, password);
        public void Delete(string target) => Map.Remove(target);
        public string? Pw(string name) => Read(Credentials.FtpTarget(name));
    }

    private static FtpSite Site(string name, string url = "ftp://h", string user = "u") => new() { Name = name, Url = url, User = user };

    [Fact]
    public void NewServersAndKeptPasswords()
    {
        var creds = new MemCreds();
        var edits = new List<FtpSiteEdit>
        {
            new() { Name = " a ", Url = " ftp://a ", User = " me ", Password = "pa" },
            new() { Name = "b", Url = "ftp://b" },               // no password
            new() { Name = "", Url = "ftp://" },                 // blank template row: ignored
            new() { Name = "  ", Url = "" },                     // blank: ignored
        };
        var (sites, err) = FtpSettings.Save(edits, [], creds);
        Assert.Null(err);
        Assert.Equal([("a", "ftp://a", "me"), ("b", "ftp://b", "")], sites!.Select(s => (s.Name, s.Url, s.User)));
        Assert.Equal("pa", creds.Pw("a"));
        Assert.Equal("me", creds.Map[Credentials.FtpTarget("a")].User);
        Assert.Null(creds.Pw("b"));

        // reopening: HasPassword reflects the store; an empty password box keeps the password
        var again = FtpSettings.Edit(sites!, creds);
        Assert.Equal([true, false], again.Select(e => e.HasPassword));
        again[0].User = "other";
        Assert.Null(FtpSettings.Save(again, sites!, creds).Error);
        Assert.Equal(("other", "pa"), creds.Map[Credentials.FtpTarget("a")]);
    }

    [Fact]
    public void RenameRemoveAndSwap()
    {
        var creds = new MemCreds();
        creds.Write(Credentials.FtpTarget("a"), "u", "pa");
        creds.Write(Credentials.FtpTarget("b"), "u", "pb");
        creds.Write(Credentials.FtpTarget("c"), "u", "pc");
        var current = new List<FtpSite> { Site("a"), Site("b"), Site("c") };

        // swap a <-> b, remove c
        var edits = FtpSettings.Edit(current, creds);
        edits[0].Name = "b";
        edits[1].Name = "a";
        edits.RemoveAt(2);
        var (sites, err) = FtpSettings.Save(edits, current, creds);
        Assert.Null(err);
        Assert.Equal(["b", "a"], sites!.Select(s => s.Name));
        Assert.Equal("pa", creds.Pw("b"));
        Assert.Equal("pb", creds.Pw("a"));
        Assert.Null(creds.Pw("c"));

        // rename to a new name with a new password; the old name's password goes away
        edits = FtpSettings.Edit(sites!, creds);
        edits[0].Name = "web";
        edits[0].Password = "new";
        (sites, err) = FtpSettings.Save(edits, sites!, creds);
        Assert.Null(err);
        Assert.Equal("new", creds.Pw("web"));
        Assert.Null(creds.Pw("b"));
        Assert.Equal("pb", creds.Pw("a"));

        // a case-only rename keeps the password
        edits = FtpSettings.Edit(sites!, creds);
        edits[0].Name = "WEB";
        (sites, err) = FtpSettings.Save(edits, sites!, creds);
        Assert.Null(err);
        Assert.Equal("new", creds.Pw("WEB"));
        Assert.Equal(2, creds.Map.Count);
    }

    [Fact]
    public void RenameOntoARemovedServerDropsItsPassword()
    {
        var creds = new MemCreds();
        creds.Write(Credentials.FtpTarget("old"), "u", "stale");
        var current = new List<FtpSite> { Site("x"), Site("old") }; // x has no password
        var edits = FtpSettings.Edit(current, creds);
        edits.RemoveAt(1);
        edits[0].Name = "old"; // x is now called "old" – it must not inherit the removed server's password
        Assert.Null(FtpSettings.Save(edits, current, creds).Error);
        Assert.Null(creds.Pw("old"));
    }

    [Theory]
    [InlineData("a/b", "ftp://h", "a name is required")]
    [InlineData("", "ftp://h", "a name is required")]
    [InlineData("ok", "sftp://h", "invalid URL")]
    [InlineData("ok", "ftp://h:99999", "invalid URL")]
    public void ValidationErrorsChangeNothing(string name, string url, string error)
    {
        var creds = new MemCreds();
        creds.Write(Credentials.FtpTarget("keep"), "u", "pk");
        var current = new List<FtpSite> { Site("keep") };
        var edits = new List<FtpSiteEdit> { new() { Name = name, Url = url, Password = "x" } }; // "keep" removed
        var (sites, err) = FtpSettings.Save(edits, current, creds);
        Assert.Null(sites);
        Assert.Contains(error, err);
        Assert.Equal("pk", creds.Pw("keep"));
        Assert.Single(creds.Map);
    }

    [Fact]
    public void DuplicateNames()
    {
        var (sites, err) = FtpSettings.Save([new() { Name = "a", Url = "ftp://h" }, new() { Name = "A", Url = "ftp://h2" }], [], new MemCreds());
        Assert.Null(sites);
        Assert.Contains("used twice", err);
    }
}
