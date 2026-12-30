using System.Reflection;

namespace Optimizer.Core;

public static class AppVersion
{
    public const string GitHubOwner = "joengs";
    public const string GitHubRepo = "Optimizer";
    public static string LatestReleaseApiUrl => $"https://api.github.com/repos/{GitHubOwner}/{GitHubRepo}/releases/latest";
    public static string ReleasesPageUrl => $"https://github.com/{GitHubOwner}/{GitHubRepo}/releases/latest";

    public static Version Current
    {
        get
        {
            var version = Assembly.GetEntryAssembly()?.GetName().Version
                          ?? Assembly.GetExecutingAssembly().GetName().Version
                          ?? new Version(1, 0, 0);
            return Normalize(version);
        }
    }

    public static string CurrentText => Current.ToString(3);

    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = text.Trim();
        if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[1..];
        }

        var plus = cleaned.IndexOf('+');
        if (plus >= 0)
        {
            cleaned = cleaned[..plus];
        }

        if (!Version.TryParse(cleaned, out var parsed))
        {
            return false;
        }

        version = Normalize(parsed);
        return true;
    }

    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);

    public static Version Normalize(Version version)
        => new(version.Major, version.Minor, Math.Max(version.Build, 0));
}
