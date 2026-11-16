using System.Text.RegularExpressions;

namespace ZapretAU.Core.Utils;

public static class VersionComparer
{
    private static readonly Regex VersionRegex = new(
        @"^v?(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:\.(\d+))?(?:-(.+))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string NormalizeVersion(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(1).Trim();
        }
        return trimmed;
    }

    public static bool TryParse(string raw, out Version parsed)
    {
        parsed = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var match = VersionRegex.Match(raw.Trim());
        if (!match.Success) return false;

        var major = int.Parse(match.Groups[1].Value);
        var minor = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 0;
        var build = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0;
        var revision = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 0;

        parsed = new Version(major, minor, build, revision);
        return true;
    }

    public static int Compare(string? versionA, string? versionB)
    {
        if (string.IsNullOrWhiteSpace(versionA) && string.IsNullOrWhiteSpace(versionB)) return 0;
        if (string.IsNullOrWhiteSpace(versionA)) return -1;
        if (string.IsNullOrWhiteSpace(versionB)) return 1;

        if (TryParse(versionA, out var vA) && TryParse(versionB, out var vB))
        {
            return vA.CompareTo(vB);
        }

        // Fallback to normalized string compare
        return string.Compare(NormalizeVersion(versionA), NormalizeVersion(versionB), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsNewer(string remoteVersion, string localVersion)
    {
        if (string.IsNullOrWhiteSpace(remoteVersion)) return false;
        if (string.IsNullOrWhiteSpace(localVersion) || localVersion.Contains("Не удалось", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return Compare(remoteVersion, localVersion) > 0;
    }
}
