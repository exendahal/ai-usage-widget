using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Hosts;

/// <summary>
/// A newer release than the running build.
/// </summary>
/// <param name="Version">Release version without the leading "v", such as "1.3.0".</param>
/// <param name="Url">The release's page on GitHub.</param>
/// <param name="AssetUrl">Download for this platform, or null when the release has none.</param>
/// <param name="AssetDigest">GitHub's "sha256:…" checksum of that download, or null.</param>
public sealed record AvailableUpdate(string Version, string Url, string? AssetUrl = null, string? AssetDigest = null)
{
    /// <summary>
    /// Whether this copy can replace itself with the update: a published single-file build with a checked download.
    /// </summary>
    public bool CanInstall => (AssetUrl is not null) && (AssetDigest is not null) && UpdateCheck.IsSingleFileBuild();
}

/// <summary>
/// Asks GitHub for the releases of this app. Sends nothing about the user; GitHub sees only the request.
/// </summary>
public static class UpdateCheck
{
    #region Constants

    private const string APP_NAME = "AiUsageWidget";
    private const string RELEASES_URL = "https://api.github.com/repos/exendahal/ai-usage-widget/releases?per_page=20";

    // Release downloads are not under the API's 60-an-hour limit, which a shared office address runs out of.
    private const string LATEST_URL = "https://github.com/exendahal/ai-usage-widget/releases/latest/download/latest.json";
    private const string DOWNLOAD_URL = "https://github.com/exendahal/ai-usage-widget/releases/download/";

    // GitHub's API rejects requests without a User-Agent.
    private static readonly HttpClient HTTP = new()
    {
        Timeout = TimeSpan.FromSeconds(15),
        DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue(APP_NAME, "1") } },
    };

    private static readonly HttpClient DOWNLOAD = new()
    {
        Timeout = TimeSpan.FromMinutes(10),
        DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue(APP_NAME, "1") } },
    };

    private const string OLD_SUFFIX = ".old";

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

            // The latest.json link skips pre-releases, and releases before 1.3.0 have no latest.json: both use the API.
            if (!onPreRelease)
            {
                try
                {
                    return ParseLatest(await HTTP.GetStringAsync(LATEST_URL, cancellationToken), current);
                }
                catch (Exception ex) when (IsCheckFailure(ex))
                {
                }
            }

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
                    (string? assetUrl, string? digest) = FindAsset(release);
                    best = new AvailableUpdate(version, release.GetProperty("html_url").GetString() ?? "", assetUrl, digest);
                }
            }

            return best;
        }
        catch (Exception ex) when (IsCheckFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the latest.json a release carries: the update it offers, or null when this build is as new.
    /// </summary>
    /// <param name="json">The file, as {"version", "url", "assets": {name: "sha256:…"}}.</param>
    /// <param name="current">The running build's version.</param>
    private static AvailableUpdate? ParseLatest(string json, string current)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        string version = (root.GetProperty("version").GetString() ?? "").TrimStart('v');
        if (!IsNewer(version, current))
        {
            return null;
        }

        string url = root.GetProperty("url").GetString() ?? "";
        string? prefix = AssetPrefix();
        foreach (JsonProperty asset in root.GetProperty("assets").EnumerateObject())
        {
            if ((prefix is not null) && asset.Name.StartsWith(prefix, StringComparison.Ordinal))
            {
                return new AvailableUpdate(version, url, $"{DOWNLOAD_URL}v{version}/{asset.Name}", asset.Value.GetString());
            }
        }

        return new AvailableUpdate(version, url);
    }

    /// <summary>
    /// Failures that mean "no answer", such as offline, refused or a malformed reply.
    /// </summary>
    /// <param name="ex">The exception thrown while checking.</param>
    private static bool IsCheckFailure(Exception ex)
    {
        return (ex is HttpRequestException) || (ex is TaskCanceledException) || (ex is JsonException) || (ex is KeyNotFoundException) || (ex is InvalidOperationException);
    }

    /// <summary>
    /// Downloads the update, checks it against GitHub's checksum, swaps it in for the running program and starts it;
    /// the new copy then closes this one. Returns false, with nothing changed, if any step fails.
    /// </summary>
    /// <param name="update">The update to install; must have <see cref="AvailableUpdate.CanInstall"/>.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    public static async Task<bool> InstallAsync(AvailableUpdate update, CancellationToken cancellationToken)
    {
        string? exe = Environment.ProcessPath;
        if (!update.CanInstall || (exe is null))
        {
            return false;
        }

        string work = Path.Combine(Path.GetTempPath(), $"{APP_NAME}-update");
        string old = exe + OLD_SUFFIX;
        try
        {
            if (Directory.Exists(work))
            {
                Directory.Delete(work, true);
            }

            Directory.CreateDirectory(work);
            string archive = Path.Combine(work, "download");
            await using (Stream body = await DOWNLOAD.GetStreamAsync(update.AssetUrl, cancellationToken))
            await using (FileStream file = File.Create(archive))
            {
                await body.CopyToAsync(file, cancellationToken);
            }

            await using (FileStream file = File.OpenRead(archive))
            {
                string hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken));
                if (!string.Equals(update.AssetDigest, $"sha256:{hash}", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            string extracted = Path.Combine(work, "extracted");
            if (update.AssetUrl!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                ZipFile.ExtractToDirectory(archive, extracted);
            }
            else
            {
                Directory.CreateDirectory(extracted);
                await using FileStream file = File.OpenRead(archive);
                await using var gzip = new GZipStream(file, CompressionMode.Decompress);
                await TarFile.ExtractToDirectoryAsync(gzip, extracted, true, cancellationToken);
            }

            // Copies installed before the rename are still called ClaudeUsageWidget; the update keeps that file name.
            // On macOS the release holds an .app bundle, and only the program inside it is swapped.
            string fresh = OperatingSystem.IsMacOS()
                ? Path.Combine(extracted, APP_NAME + ".app", "Contents", "MacOS", APP_NAME)
                : Path.Combine(extracted, APP_NAME, APP_NAME + (OperatingSystem.IsWindows() ? ".exe" : ""));
            if (!File.Exists(fresh))
            {
                return false;
            }

            // A running program can be renamed but not overwritten on Windows.
            File.Delete(old);
            File.Move(exe, old);
            try
            {
                File.Move(fresh, exe);
            }
            catch (Exception)
            {
                File.Move(old, exe);
                throw;
            }

            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
            return true;
        }
        catch (Exception ex) when ((ex is IOException) || (ex is UnauthorizedAccessException) || (ex is HttpRequestException) || (ex is TaskCanceledException) || (ex is InvalidDataException) || (ex is System.ComponentModel.Win32Exception))
        {
            return false;
        }
    }

    /// <summary>
    /// Deletes the copy an update set aside. Called at start-up, once the old copy has exited.
    /// </summary>
    public static void RemoveReplacedCopy()
    {
        try
        {
            if (Environment.ProcessPath is string exe)
            {
                File.Delete(exe + OLD_SUFFIX);
            }
        }
        catch (Exception ex) when ((ex is IOException) || (ex is UnauthorizedAccessException))
        {
            // Still locked; the next start tries again.
        }
    }

    /// <summary>
    /// A published build is one file with no separate .dll; a dev build swapped for it would lose its .dll.
    /// </summary>
    public static bool IsSingleFileBuild()
    {
        return string.IsNullOrEmpty(Assembly.GetEntryAssembly()?.Location);
    }

    /// <summary>
    /// Finds this platform's download in a release, such as "AiUsageWidget-windows-x64-1.3.0.zip".
    /// </summary>
    /// <param name="release">One release from GitHub's API.</param>
    private static (string? Url, string? Digest) FindAsset(JsonElement release)
    {
        string? prefix = AssetPrefix();
        if ((prefix is null) || !release.TryGetProperty("assets", out JsonElement assets))
        {
            return (null, null);
        }

        foreach (JsonElement asset in assets.EnumerateArray())
        {
            if ((asset.GetProperty("name").GetString() ?? "").StartsWith(prefix, StringComparison.Ordinal))
            {
                string? digest = asset.TryGetProperty("digest", out JsonElement d) && (d.ValueKind == JsonValueKind.String) ? d.GetString() : null;
                return (asset.GetProperty("browser_download_url").GetString(), digest);
            }
        }

        return (null, null);
    }

    /// <summary>
    /// Start of this platform's download name, such as "AiUsageWidget-windows-x64-", or null on one with no build.
    /// </summary>
    private static string? AssetPrefix()
    {
        string? os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsLinux() ? "linux" : null;
        string? arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => null,
        };
        return (os is null) || (arch is null) ? null : $"{APP_NAME}-{os}-{arch}-";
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
    public static string CurrentVersion()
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

        string latest = $$$"""{"version":"1.3.0","url":"u","assets":{"{{{AssetPrefix()}}}1.3.0.zip":"sha256:ab"}}""";
        AvailableUpdate? update = ParseLatest(latest, "1.2.0");
        if ((update?.AssetUrl != $"{DOWNLOAD_URL}v1.3.0/{AssetPrefix()}1.3.0.zip") || (update.AssetDigest != "sha256:ab") || (ParseLatest(latest, "1.3.0") is not null))
        {
            throw new InvalidOperationException("Self-test failed: latest.json not read as expected");
        }

        Console.WriteLine("UpdateCheck self-test passed");
    }

    #endregion
}
