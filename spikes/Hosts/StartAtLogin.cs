using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Hosts;

/// <summary>
/// Start at login on Windows through the current user's Run key.
/// macOS (SMAppService) and Linux (XDG autostart) come with their hosts.
/// </summary>
[SupportedOSPlatform("windows")]
public static class StartAtLogin
{
    #region Constants

    private const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string VALUE_NAME = "AiUsageWidget";
    private const string OLD_VALUE_NAME = "ClaudeUsageWidget";

    #endregion

    #region Methods

    /// <summary>
    /// True when the Run key points at this executable.
    /// </summary>
    public static bool IsEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RUN_KEY);
        return string.Equals(key?.GetValue(VALUE_NAME) as string, Command(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Adds or removes this executable from the Run key.
    /// </summary>
    /// <param name="enabled">True to start at login.</param>
    public static void Set(bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RUN_KEY);
        if (enabled)
        {
            key.SetValue(VALUE_NAME, Command());
        }
        else
        {
            key.DeleteValue(VALUE_NAME, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// If start at login is on, points it at this executable, so a copy installed in a new folder takes over.
    /// Moves an entry made under the app's old name to the new one.
    /// </summary>
    public static void FollowThisCopy()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RUN_KEY, writable: true);
        if (key?.GetValue(OLD_VALUE_NAME) is string)
        {
            key.DeleteValue(OLD_VALUE_NAME, throwOnMissingValue: false);
            key.SetValue(VALUE_NAME, Command());
        }
        else if (key?.GetValue(VALUE_NAME) is string current && !string.Equals(current, Command(), StringComparison.OrdinalIgnoreCase))
        {
            key.SetValue(VALUE_NAME, Command());
        }
    }

    /// <summary>
    /// Quoted path of the running executable, as stored in the Run key.
    /// </summary>
    private static string Command()
    {
        return $"\"{Environment.ProcessPath}\"";
    }

    #endregion
}
