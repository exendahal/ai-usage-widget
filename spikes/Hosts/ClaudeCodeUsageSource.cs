using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hosts;

/// <summary>
/// Usage figures at one moment. Problem is set instead of figures when they can't be read.
/// </summary>
public sealed record UsageSnapshot(double SessionPercent, DateTime SessionResetsAt, double? WeeklyPercent, DateTime? WeeklyResetsAt, string? Problem)
{
    /// <summary>
    /// Creates a snapshot that carries only a problem to show.
    /// </summary>
    /// <param name="problem">Short text for the pill, such as "Not signed in".</param>
    public static UsageSnapshot Failed(string problem) => new(0, DateTime.MinValue, null, null, problem);

    public const string NOT_SIGNED_IN = "Not signed in";
    public const string NOT_INSTALLED = "Not installed";
    public const string CANT_READ = "Can't read usage";

    /// <summary>
    /// Placeholder before the first read. Compared by reference: it is a wait, not a problem to warn about.
    /// </summary>
    public static readonly UsageSnapshot Loading = Failed("Loading…");
}

/// <summary>
/// Reads usage by running Claude Code's local /usage command. Claude Code owns sign-in and tokens; this app never sees them.
/// </summary>
public static class ClaudeCodeUsageSource
{
    #region Constants

    private const int TIMEOUT_SECONDS = 30;

    private static readonly Regex LIMIT_LINE = new(
        @"^Current (?<name>session|week \((?<scope>[^)]+)\)): (?<pct>\d+(?:\.\d+)?)% used(?:.*? · resets(?<when>.+?) \((?<tz>[^)]+)\))?\s*$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly string[] WHEN_FORMATS = { "MMM d, h:mmtt", "MMM d, htt", "h:mmtt", "htt" };

    // Claude Code has written the date and time apart as both "Nov 30, 9:34pm" and "Dec 11 at 1:35am".
    private static readonly Regex DATE_SEPARATOR = new(@"\s+at\s+", RegexOptions.CultureInvariant);

    #endregion

    #region Methods

    /// <summary>
    /// Runs `claude -p /usage` and parses its output. Never throws; failures come back as a snapshot with a Problem.
    /// </summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    public static async Task<UsageSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(FindTool("claude", out string? path))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,

            // A GUI app has no console, so the default would be the system code page and "·" would not match.
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };

        // No saved session per refresh, and skip MCP servers to start faster. --bare is not usable: it drops plan limits.
        foreach (string arg in new[] { "-p", "/usage", "--output-format", "json", "--no-session-persistence", "--strict-mcp-config" })
        {
            info.ArgumentList.Add(arg);
        }

        if (path is not null)
        {
            // An npm-installed claude starts node through env, so node's folder must be on the child's PATH too.
            info.Environment["PATH"] = path;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(TIMEOUT_SECONDS));
        Process? process = null;

        try
        {
            process = Process.Start(info)!;
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            string stdout = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            await stderr;
            return Parse(stdout, DateTime.UtcNow);
        }
        catch (Win32Exception)
        {
            return UsageSnapshot.Failed(UsageSnapshot.NOT_INSTALLED);
        }
        catch (OperationCanceledException)
        {
            process?.Kill(entireProcessTree: true);
            return UsageSnapshot.Failed(UsageSnapshot.CANT_READ);
        }
        finally
        {
            process?.Dispose();
        }
    }

    /// <summary>
    /// Finds a command-line tool such as claude or codex. Apps started from the macOS Dock or a Linux launcher get a short system PATH
    /// without the folders these tools install into, so those are searched as well.
    /// </summary>
    /// <param name="name">Executable name.</param>
    /// <param name="path">PATH for the child process with those folders added; null on Windows.</param>
    public static string FindTool(string name, out string? path)
    {
        path = null;
        if (OperatingSystem.IsWindows())
        {
            return name;
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] extra = { $"{home}/.local/bin", $"{home}/.claude/local", "/opt/homebrew/bin", "/usr/local/bin" };
        path = string.Join(':', extra.Append(Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin"));
        return path.Split(':').Select(dir => Path.Combine(dir, name)).FirstOrDefault(File.Exists) ?? name;
    }

    /// <summary>
    /// Parses the JSON that `claude -p /usage --output-format json` prints.
    /// </summary>
    /// <param name="json">Standard output of the command.</param>
    /// <param name="utcNow">Current time, used to pick the year of reset dates.</param>
    public static UsageSnapshot Parse(string json, DateTime utcNow)
    {
        string text;
        try
        {
            using var doc = JsonDocument.Parse(json);
            text = doc.RootElement.TryGetProperty("result", out JsonElement result) ? result.GetString() ?? "" : "";
        }
        catch (JsonException)
        {
            text = json;
        }

        double? sessionPercent = null;
        DateTime sessionResets = DateTime.MinValue;
        double? weeklyPercent = null;
        DateTime? weeklyResets = null;

        foreach (Match match in LIMIT_LINE.Matches(text))
        {
            double percent = double.Parse(match.Groups["pct"].Value, CultureInfo.InvariantCulture);
            DateTime? resets = match.Groups["when"].Success ? ParseWhen(match.Groups["when"].Value, match.Groups["tz"].Value, utcNow) : null;

            if (match.Groups["name"].Value == "session")
            {
                sessionPercent = percent;
                sessionResets = resets ?? DateTime.MinValue;
            }
            else if (match.Groups["scope"].Value == "all models")
            {
                weeklyPercent = percent;
                weeklyResets = resets;
            }
        }

        if (sessionPercent is null)
        {
            bool signedOut = Regex.IsMatch(text, @"log ?in|sign ?in|not logged|authenticat", RegexOptions.IgnoreCase);
            return UsageSnapshot.Failed(signedOut ? UsageSnapshot.NOT_SIGNED_IN : UsageSnapshot.CANT_READ);
        }

        return new UsageSnapshot(sessionPercent.Value, sessionResets, weeklyPercent, weeklyResets, null);
    }

    /// <summary>
    /// Turns "Nov 30, 9:34pm" in a named time zone into local time. The year is not printed, so a date already
    /// more than a day past is taken to be next year.
    /// </summary>
    /// <param name="when">Reset time as printed.</param>
    /// <param name="timeZone">IANA zone name printed beside it, such as "Asia/Kathmandu".</param>
    /// <param name="utcNow">Current time.</param>
    private static DateTime? ParseWhen(string when, string timeZone, DateTime utcNow)
    {
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        }
        catch (Exception ex) when ((ex is TimeZoneNotFoundException) || (ex is InvalidTimeZoneException))
        {
            zone = TimeZoneInfo.Local;
        }

        DateTime zoneNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);
        string text = DATE_SEPARATOR.Replace(when.Trim(), ", ");
        if (!DateTime.TryParseExact(text, WHEN_FORMATS, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed))
        {
            return null;
        }

        // TryParseExact fills a missing date with today and a missing year with this year; use the zone's today and year.
        bool hasDate = text.Contains(',');
        var local = new DateTime(zoneNow.Year, hasDate ? parsed.Month : zoneNow.Month, hasDate ? parsed.Day : zoneNow.Day, parsed.Hour, parsed.Minute, 0, DateTimeKind.Unspecified);
        if (local < zoneNow.AddDays(-1))
        {
            local = hasDate ? local.AddYears(1) : local.AddDays(1);
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, zone).ToLocalTime();
    }

    /// <summary>
    /// Self-check for the parser: run `Hosts --selftest`.
    /// </summary>
    public static void SelfTest()
    {
        var now = new DateTime(2026, 11, 30, 11, 0, 0, DateTimeKind.Utc);
        string sample = JsonSerializer.Serialize(new
        {
            result = "You are currently using your subscription to power your Claude Code usage\n\n"
                + "Current session: 14% used · 2h 3m of 5h · resets Nov 30, 9:34pm (Asia/Kathmandu)\n"
                + "Current week (all models): 59% used · resets Dec 4, 3:44pm (Asia/Kathmandu)\n",
        });

        UsageSnapshot s = Parse(sample, now);
        Check(s.Problem is null, "no problem");
        Check(s.SessionPercent == 14, "session %");
        Check(s.SessionResetsAt.ToUniversalTime() == new DateTime(2026, 11, 30, 15, 49, 0, DateTimeKind.Utc), $"session reset {s.SessionResetsAt.ToUniversalTime():o}");
        Check(s.WeeklyPercent == 59, "weekly %");
        Check(s.WeeklyResetsAt!.Value.ToUniversalTime() == new DateTime(2026, 12, 4, 9, 59, 0, DateTimeKind.Utc), "weekly reset");

        // The same figures with the wording Claude Code uses now must land on the same moment.
        UsageSnapshot spelled = Parse(sample.Replace("Nov 30, 9:34pm", "Nov 30 at 9:34pm").Replace("Dec 4, 3:44pm", "Dec 4 at 3:44pm"), now);
        Check(spelled.SessionResetsAt == s.SessionResetsAt, $"session reset with \"at\" {spelled.SessionResetsAt:o}");
        Check(spelled.WeeklyResetsAt == s.WeeklyResetsAt, "weekly reset with \"at\"");

        UsageSnapshot rollover = Parse(sample.Replace("Dec 4", "Jan 2"), new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc));
        Check(rollover.WeeklyResetsAt!.Value.ToUniversalTime().Year == 2027, "year rollover");

        Check(Parse("{\"is_error\":true,\"result\":\"Not logged in · Please run /login\"}", now).Problem == UsageSnapshot.NOT_SIGNED_IN, "signed out");
        Check(Parse("{\"result\":\"Something new\"}", now).Problem == UsageSnapshot.CANT_READ, "unknown text");
        Console.WriteLine("ClaudeCodeUsageSource self-test passed");
    }

    /// <summary>
    /// Throws when a self-test condition fails.
    /// </summary>
    /// <param name="condition">Condition that must hold.</param>
    /// <param name="what">Name of the check.</param>
    public static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Self-test failed: {what}");
        }
    }

    #endregion
}
