using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace Hosts;

/// <summary>
/// A newer release than the running build.
/// </summary>
/// <param name="Version">Release version without the leading "v", such as "1.3.0".</param>
/// <param name="Url">The release's page on GitHub.</param>
public sealed record AvailableUpdate(string Version, string Url);

/// <summary>
/// Asks GitHub for the releases of this app. Sends nothing about the user; GitHub sees only the request.
/// </summary>
public static class UpdateCheck
{
    #region Constants

    private const string RELEASES_URL = "https://api.github.com/repos/exendahal/claude-usage-widget/releases?per_page=20";

    // GitHub's API rejects requests without a User-Agent.
    private static readonly HttpClient HTTP = new()
    {
        Timeout = TimeSpan.FromSeconds(15),
        DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue("ClaudeUsageWidget", "1") } },
    };

    #endregion

    #region Methods

    /// <summary>
    /// Returns the newest release that is newer than this build, else null. Pre-releases are offered only to
    /// users already running one. Never throws; offline means null.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    public static async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            string current = CurrentVersion();
            bool onPreRelease = current.Contains('-');
            AvailableUpdate? best = null;

            using JsonDocument doc = JsonDocument.Parse(await HTTP.GetStringAsync(RELEASES_URL, cancellationToken));
            foreach (JsonElement release in doc.RootElement.EnumerateArray())
            {
                if (release.GetProperty("draft").GetBoolean() || (release.GetProperty("prerelease").GetBoolean() && !onPreRelease))
                {
                    continue;
                }

                string version = (release.GetProperty("tag_name").GetString() ?? "").TrimStart('v');
                if (IsNewer(version, best?.Version ?? current))
                {
                    best = new AvailableUpdate(version, release.GetProperty("html_url").GetString() ?? "");
                }
            }

            return best;
        }
        catch (Exception ex) when ((ex is HttpRequestException) || (ex is TaskCanceledException) || (ex is JsonException) || (ex is KeyNotFoundException) || (ex is InvalidOperationException))
        {
            return null;
        }
    }

    /// <summary>
    /// Whether one version is newer than another, such as "1.0.0" over "1.0.0-beta". A pre-release ranks below its
    /// final release; two pre-releases of the same number compare by their suffix.
    /// </summary>
    /// <param name="candidate">Version that might be newer.</param>
    /// <param name="current">Version to compare against.</param>
    public static bool IsNewer(string candidate, string current)
    {
        if (!TryParse(candidate, out Version? a, out string preA) || !TryParse(current, out Version? b, out string preB))
        {
            return false;
        }

        if (a != b)
        {
            return a > b;
        }

        // Same number: a final release beats any pre-release of it.
        return (preB.Length > 0) && ((preA.Length == 0) || (string.CompareOrdinal(preA, preB) > 0));
    }

    /// <summary>
    /// The running build's version, such as "1.0.0-beta", from the version the build was given.
    /// </summary>
    private static string CurrentVersion()
    {
        string? informational = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return (informational ?? "0.0.0").Split('+')[0];
    }

    /// <summary>
    /// Splits "1.2.3-beta.1" into its number, as major.minor.patch, and its pre-release suffix.
    /// </summary>
    /// <param name="text">Version text, with or without a leading "v".</param>
    /// <param name="number">The number part.</param>
    /// <param name="preRelease">The part after "-", or empty.</param>
    private static bool TryParse(string text, out Version? number, out string preRelease)
    {
        string[] parts = text.TrimStart('v').Split('+')[0].Split('-', 2);
        preRelease = parts.Length > 1 ? parts[1] : "";
        if (!Version.TryParse(parts[0], out Version? parsed))
        {
            number = null;
            return false;
        }

        number = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0));
        return true;
    }

    /// <summary>
    /// Self-check for the version comparison: part of `--selftest`.
    /// </summary>
    public static void SelfTest()
    {
        (string Candidate, string Current, bool Expected)[] cases =
        {
            ("1.3.0", "1.2.3", true),
            ("1.2.3", "1.2.3", false),
            ("1.2.2", "1.2.3", false),
            ("1.0.0", "1.0.0-beta", true),
            ("1.0.0-beta.2", "1.0.0-beta.1", true),
            ("1.0.0-beta", "1.0.0", false),
            ("1.1.0-beta", "1.0.0", true),
            ("nightly", "1.0.0", false),
            ("1.0.0", "0.0.0-ci.12", true),
        };

        foreach ((string candidate, string current, bool expected) in cases)
        {
            if (IsNewer(candidate, current) != expected)
            {
                throw new InvalidOperationException($"Self-test failed: {candidate} newer than {current} should be {expected}");
            }
        }

        Console.WriteLine("UpdateCheck self-test passed");
    }

    #endregion
}
