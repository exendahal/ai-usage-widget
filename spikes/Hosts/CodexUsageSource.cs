using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hosts;

/// <summary>
/// Reads usage by asking Codex's local app server for the account's rate limits. Codex owns sign-in and tokens;
/// this app never sees them.
/// </summary>
public static class CodexUsageSource
{
    #region Constants

    private const int TIMEOUT_SECONDS = 30;
    private const int RATE_LIMITS_ID = 2;

    private static readonly string[] REQUESTS =
    {
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"clientInfo":{"name":"AiUsageWidget","version":"1"}}}""",
        """{"jsonrpc":"2.0","method":"initialized"}""",
        """{"jsonrpc":"2.0","id":2,"method":"account/rateLimits/read"}""",
    };

    #endregion

    #region Methods

    /// <summary>
    /// Runs `codex app-server`, asks for the rate limits and parses the answer. Never throws; failures come back as a
    /// snapshot with a Problem.
    /// </summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    public static async Task<UsageSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(ClaudeCodeUsageSource.FindTool("codex", out string? path))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        info.ArgumentList.Add("app-server");
        if (path is not null)
        {
            info.Environment["PATH"] = path;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(TIMEOUT_SECONDS));
        Process? process = null;

        try
        {
            process = Process.Start(info)!;
            foreach (string request in REQUESTS)
            {
                await process.StandardInput.WriteLineAsync(request);
            }

            await process.StandardInput.FlushAsync(timeout.Token);
            while (await process.StandardOutput.ReadLineAsync(timeout.Token) is string line)
            {
                if (ParseResponse(line) is UsageSnapshot snapshot)
                {
                    return snapshot;
                }
            }

            return UsageSnapshot.Failed(UsageSnapshot.CANT_READ);
        }
        catch (Win32Exception)
        {
            return UsageSnapshot.Failed(UsageSnapshot.NOT_INSTALLED);
        }
        catch (Exception ex) when ((ex is OperationCanceledException) || (ex is IOException))
        {
            return UsageSnapshot.Failed(UsageSnapshot.CANT_READ);
        }
        finally
        {
            // The app server keeps running until stopped; it is only needed for this one answer.
            try
            {
                process?.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            process?.Dispose();
        }
    }

    /// <summary>
    /// Parses one line from the app server. Returns null for lines other than the rate-limit answer.
    /// </summary>
    /// <param name="line">One JSON-RPC message.</param>
    public static UsageSnapshot? ParseResponse(string line)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return null;
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if ((root.ValueKind != JsonValueKind.Object) || !root.TryGetProperty("id", out JsonElement id) || (id.ValueKind != JsonValueKind.Number) || (id.GetInt32() != RATE_LIMITS_ID))
            {
                return null;
            }

            try
            {
                if (root.TryGetProperty("error", out JsonElement error))
                {
                    string message = error.TryGetProperty("message", out JsonElement m) ? m.GetString() ?? "" : "";
                    bool signedOut = Regex.IsMatch(message, @"authenticat|log ?in|sign ?in", RegexOptions.IgnoreCase);
                    return UsageSnapshot.Failed(signedOut ? UsageSnapshot.NOT_SIGNED_IN : UsageSnapshot.CANT_READ);
                }

                JsonElement limits = root.GetProperty("result").GetProperty("rateLimits");
                if (!limits.TryGetProperty("primary", out JsonElement session) || (session.ValueKind != JsonValueKind.Object))
                {
                    return UsageSnapshot.Failed(UsageSnapshot.CANT_READ);
                }

                bool hasWeekly = limits.TryGetProperty("secondary", out JsonElement weekly) && (weekly.ValueKind == JsonValueKind.Object);
                return new UsageSnapshot(
                    session.GetProperty("usedPercent").GetDouble(),
                    ResetsAt(session) ?? DateTime.MinValue,
                    hasWeekly ? weekly.GetProperty("usedPercent").GetDouble() : null,
                    hasWeekly ? ResetsAt(weekly) : null,
                    null);
            }
            catch (Exception ex) when ((ex is KeyNotFoundException) || (ex is InvalidOperationException) || (ex is FormatException))
            {
                return UsageSnapshot.Failed(UsageSnapshot.CANT_READ);
            }
        }
    }

    /// <summary>
    /// Local reset time of one limit window, from its Unix "resetsAt" seconds, or null when not given.
    /// </summary>
    /// <param name="window">A primary or secondary window.</param>
    private static DateTime? ResetsAt(JsonElement window)
    {
        return window.TryGetProperty("resetsAt", out JsonElement at) && (at.ValueKind == JsonValueKind.Number)
            ? DateTimeOffset.FromUnixTimeSeconds(at.GetInt64()).LocalDateTime
            : null;
    }

    /// <summary>
    /// Self-check for the parser: part of `--selftest`.
    /// </summary>
    public static void SelfTest()
    {
        const string ANSWER = """{"id":2,"result":{"rateLimits":{"limitId":"codex","primary":{"usedPercent":6,"windowDurationMins":300,"resetsAt":1796895187},"secondary":{"usedPercent":3.5,"windowDurationMins":10080,"resetsAt":1797143241},"planType":"plus"}}}""";
        UsageSnapshot s = ParseResponse(ANSWER)!;
        ClaudeCodeUsageSource.Check(s.Problem is null, "codex no problem");
        ClaudeCodeUsageSource.Check(s.SessionPercent == 6, "codex session %");
        ClaudeCodeUsageSource.Check(s.SessionResetsAt.ToUniversalTime() == DateTimeOffset.FromUnixTimeSeconds(1796895187).UtcDateTime, "codex session reset");
        ClaudeCodeUsageSource.Check(s.WeeklyPercent == 3.5, "codex weekly %");

        ClaudeCodeUsageSource.Check(ParseResponse("""{"id":1,"result":{}}""") is null, "codex other id");
        ClaudeCodeUsageSource.Check(ParseResponse("""{"method":"account/updated","params":{}}""") is null, "codex notification");
        ClaudeCodeUsageSource.Check(ParseResponse("not json") is null, "codex not json");
        ClaudeCodeUsageSource.Check(ParseResponse("""{"error":{"code":-32600,"message":"codex account authentication required to read rate limits"},"id":2}""")!.Problem == UsageSnapshot.NOT_SIGNED_IN, "codex signed out");
        ClaudeCodeUsageSource.Check(ParseResponse("""{"id":2,"result":{"rateLimits":{"primary":null}}}""")!.Problem == UsageSnapshot.CANT_READ, "codex no limits");
        Console.WriteLine("CodexUsageSource self-test passed");
    }

    #endregion
}
