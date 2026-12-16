using Xunit;
using Mavyex.Core;
using Mavyex.UI;

namespace Mavyex.Tests;

public class PathSuggestionsTests
{
    [Fact]
    public void UntouchedPathListsEveryFavorite()
    {
        var st = new Store();
        for (int i = 0; i < 60; i++) st.Favorites.Add($@"C:\no-such-folder\{i}");
        st.Favorites.Add(@"adb:\emulator-5554\sdcard");
        st.Favorites.Add(@"C:\Windows"); // the open folder is listed too
        st.RecordVisit(@"C:\Windows\System32");
        st.RecordVisit(@"adb:\emulator-5554\sdcard"); // already there as a favorite
        var s = PathSuggestions.Compute(@"C:\Windows", @"C:\Windows", @"C:\Windows", st);
        Assert.Equal(st.Favorites, s.Where(x => x.Tag == "★ favorite").Select(x => x.Path));
        Assert.Equal([@"C:\Windows\System32"], s.Where(x => x.Tag == "recent").Select(x => x.Path));
    }
}
