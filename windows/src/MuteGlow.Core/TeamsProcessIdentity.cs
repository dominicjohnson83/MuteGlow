using System.Text.RegularExpressions;

namespace MuteGlow.Core;

/// <summary>
/// Decides whether a running executable looks like Microsoft Teams, so MuteGlow does not read the
/// UI of (or draw a glow over) a look-alike process that merely shares the name <c>ms-teams.exe</c>.
/// <para>
/// The check is on the executable's full path. The packaged app lives under the ACL-protected
/// <c>WindowsApps</c> folder at the root of a drive (usually <c>C:\Program Files\WindowsApps</c>) with
/// Microsoft's publisher id; classic Teams lives under the signed-in user's local app data or Program
/// Files. This is a best-effort path check, not a signature check: it cannot defend against code that
/// can already write to those locations.
/// </para>
/// </summary>
public static partial class TeamsProcessIdentity
{
    /// <summary>Process names (without .exe) to look at before the path check.</summary>
    public static readonly IReadOnlyList<string> ProcessNames = ["ms-teams", "Teams"];

    private const string ClassicTail = @"\Microsoft\Teams\current\Teams.exe";

    /// <param name="path">The process's full image path.</param>
    /// <param name="localAppData">
    /// The current user's local app data folder. When given, classic per-user Teams is accepted only
    /// from exactly this folder; when null, any <c>X:\Users\name\AppData\Local</c> is accepted.
    /// </param>
    public static bool IsTeamsImagePath(string? path, string? localAppData = null)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 520) return false;
        var normalized = path.Replace('/', '\\');
        if (PackagedTeams().IsMatch(normalized) || MachineWideClassicTeams().IsMatch(normalized)) return true;

        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var expected = localAppData.Replace('/', '\\').TrimEnd('\\') + ClassicTail;
            return string.Equals(normalized, expected, StringComparison.OrdinalIgnoreCase);
        }
        return PerUserClassicTeams().IsMatch(normalized);
    }

    [GeneratedRegex(@"^[A-Za-z]:\\(Program Files\\)?WindowsApps\\(MSTeams|MicrosoftTeams)_[0-9][^\\]*__8wekyb3d8bbwe\\ms-teams\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PackagedTeams();

    [GeneratedRegex(@"^[A-Za-z]:\\Program Files( \(x86\))?\\Microsoft\\Teams\\current\\Teams\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MachineWideClassicTeams();

    [GeneratedRegex(@"^[A-Za-z]:\\Users\\[^\\]+\\AppData\\Local\\Microsoft\\Teams\\current\\Teams\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PerUserClassicTeams();
}
