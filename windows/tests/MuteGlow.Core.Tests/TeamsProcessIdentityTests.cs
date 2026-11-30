using MuteGlow.Core;

namespace MuteGlow.Core.Tests;

public class TeamsProcessIdentityTests
{
    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\MSTeams_25001.411.3407.4439_x64__8wekyb3d8bbwe\ms-teams.exe")]
    [InlineData(@"D:\Program Files\WindowsApps\MSTeams_25001.411.3407.4439_arm64__8wekyb3d8bbwe\MS-TEAMS.EXE")]
    [InlineData(@"C:\Program Files\WindowsApps\MicrosoftTeams_24295.605.3225.8804_x64__8wekyb3d8bbwe\ms-teams.exe")]
    [InlineData(@"C:\Users\someone\AppData\Local\Microsoft\Teams\current\Teams.exe")]
    [InlineData("C:/Users/someone/AppData/Local/Microsoft/Teams/current/Teams.exe")]
    public void AcceptsGenuineTeamsLocations(string path) => Assert.True(TeamsProcessIdentity.IsTeamsImagePath(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"C:\Users\someone\Downloads\ms-teams.exe")]
    [InlineData(@"C:\Temp\Teams.exe")]
    [InlineData(@"C:\Users\someone\AppData\Local\Temp\WindowsApps\MSTeams_1.0_x64__8wekyb3d8bbwe\ms-teams.exe.evil.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\MSTeams_1.0_x64__evilpublisher\ms-teams.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\NotTeams_1.0_x64__8wekyb3d8bbwe\ms-teams.exe")]
    [InlineData(@"\\server\share\Microsoft\Teams\current\Teams.exe")]
    [InlineData(@"C:\Users\someone\AppData\Local\Microsoft\Teams\current\Teams.exe.bak")]
    [InlineData(@"C:\Users\someone\Downloads\WindowsApps\MSTeams_1.0_x64__8wekyb3d8bbwe\ms-teams.exe")]
    [InlineData(@"C:\Users\someone\AppData\Local\WindowsApps\MSTeams_1.0_x64__8wekyb3d8bbwe\ms-teams.exe")]
    [InlineData(@"C:\Temp\Microsoft\Teams\current\Teams.exe")]
    [InlineData(@"C:\Users\someone\Desktop\Microsoft\Teams\current\Teams.exe")]
    public void RejectsLookAlikes(string? path) => Assert.False(TeamsProcessIdentity.IsTeamsImagePath(path));

    [Fact]
    public void WhenTheUsersLocalAppDataIsKnownClassicTeamsMustLiveExactlyThere()
    {
        const string mine = @"C:\Users\me\AppData\Local";
        Assert.True(TeamsProcessIdentity.IsTeamsImagePath(@"C:\Users\me\AppData\Local\Microsoft\Teams\current\Teams.exe", mine));
        Assert.True(TeamsProcessIdentity.IsTeamsImagePath(@"c:\users\ME\appdata\local\microsoft\teams\current\teams.exe", mine + @"\"));
        Assert.False(TeamsProcessIdentity.IsTeamsImagePath(@"C:\Users\other\AppData\Local\Microsoft\Teams\current\Teams.exe", mine));
        Assert.True(TeamsProcessIdentity.IsTeamsImagePath(@"C:\Program Files (x86)\Microsoft\Teams\current\Teams.exe", mine));
        Assert.True(TeamsProcessIdentity.IsTeamsImagePath(
            @"C:\Program Files\WindowsApps\MSTeams_25001.411.3407.4439_x64__8wekyb3d8bbwe\ms-teams.exe", mine));
    }

    [Fact]
    public void RejectsOverlongPaths() =>
        Assert.False(TeamsProcessIdentity.IsTeamsImagePath(@"C:\" + new string('a', 600) + @"\Microsoft\Teams\current\Teams.exe"));
}
