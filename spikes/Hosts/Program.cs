using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Hosts;

public static class Program
{
    /// <summary>
    /// Starts the Avalonia app without a main window, or runs the parser self-check.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--selftest"))
        {
            ClaudeCodeUsageSource.SelfTest();
            UpdateCheck.SelfTest();
            return;
        }

        CloseOtherCopies();
        UpdateCheck.RemoveReplacedCopy();
        if (OperatingSystem.IsWindows())
        {
            StartAtLogin.FollowThisCopy();
        }

        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>
    /// Ends any other copy running for this user, so a newly installed version replaces the old one.
    /// </summary>
    private static void CloseOtherCopies()
    {
        using Process self = Process.GetCurrentProcess();
        // ClaudeUsageWidget is the app's name before the rename.
        foreach (Process other in Process.GetProcessesByName(self.ProcessName).Concat(Process.GetProcessesByName("ClaudeUsageWidget")).DistinctBy(p => p.Id))
        {
            using (other)
            {
                if ((other.Id == self.Id) || (other.SessionId != self.SessionId))
                {
                    continue;
                }

                try
                {
                    other.Kill();
                    other.WaitForExit(2000);
                }
                catch (Exception)
                {
                    // Already gone or not ours to end; starting anyway is still right.
                }
            }
        }
    }
}

public sealed class App : Application
{
    #region Constants

    public static readonly TimeSpan REFRESH_INTERVAL = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RENDER_INTERVAL = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan UPDATE_CHECK_INTERVAL = TimeSpan.FromHours(12);

    #endregion

    #region Variables

    private readonly TrayIcon _Tray = new();
    private readonly NativeMenuItem _SessionItem = new() { IsEnabled = false };
    private readonly NativeMenuItem _WeeklyItem = new() { IsEnabled = false };
    private readonly NativeMenuItem _UpdatedItem = new() { IsEnabled = false };
    private readonly NativeMenuItem _RefreshItem = new();
    private readonly NativeMenuItem _CopyItem = new($"Copy \"{UsageFlyout.SIGN_IN_COMMAND}\" command") { IsVisible = false };
    private readonly NativeMenuItem _UpdateItem = new() { IsVisible = false };
    private UsageSnapshot _Usage = UsageSnapshot.Loading;
    private DateTime? _UpdatedAt;

    // Windows are created in OnFrameworkInitializationCompleted: one built in a field initializer exists before
    // Avalonia's input services and draws but never receives clicks.
    private Window _Pill = null!;
    private UsageFlyout _Flyout = null!;
    private bool _Refreshing;

    #endregion

    #region Methods

    /// <summary>
    /// Loads the Fluent theme, following the system light/dark setting.
    /// </summary>
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Default;
    }

    /// <summary>
    /// Creates the tray icon, the taskbar pill and the refresh timers.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        var lifetime = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;

        if (OperatingSystem.IsMacOS())
        {
            // A macOS status item with a menu never reports clicks, so it gets no menu and opens the card instead.
            MacOSProperties.SetIsTemplateIcon(_Tray, true);
        }
        else
        {
            _Tray.Menu = BuildMenu(lifetime);
        }

        TrayIcon.SetIcons(this, new TrayIcons { _Tray });

        _Pill = new Window
        {
            SystemDecorations = SystemDecorations.None,
            Background = Brushes.Transparent,
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            CanResize = false,
            SizeToContent = SizeToContent.WidthAndHeight,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        _Flyout = new UsageFlyout(RefreshAsync, InstallUpdateAsync, () => lifetime.Shutdown());
        _Pill.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_Pill).Properties.IsLeftButtonPressed)
            {
                _Flyout.Toggle(PillRect(), _Usage, _UpdatedAt);
            }
        };

        var pillRefresh = new MenuItem { Header = "Refresh now" };
        var pillQuit = new MenuItem { Header = "Quit" };
        pillRefresh.Click += async (_, _) => await RefreshAsync();
        pillQuit.Click += (_, _) => lifetime.Shutdown();
        _Pill.ContextMenu = new ContextMenu { Items = { pillRefresh, pillQuit } };
        _Tray.Clicked += (_, _) => _Flyout.Toggle(_Pill.IsVisible ? PillRect() : TrayCorner(), _Usage, _UpdatedAt);

        Render();

        bool trayOnly = lifetime.Args?.Contains("--tray-only") ?? false;
        if (!trayOnly && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            new WinTaskbarHost(_Pill, lifetime.Args?.Contains("--parent") ?? false).Start();
        }

        DispatcherTimer.Run(() => { Render(); return true; }, RENDER_INTERVAL);
        DispatcherTimer.Run(() => { _ = RefreshAsync(); return true; }, REFRESH_INTERVAL);
        DispatcherTimer.Run(() => { _ = CheckForUpdateAsync(); return true; }, UPDATE_CHECK_INTERVAL);
        _ = RefreshAsync();
        _ = CheckForUpdateAsync();

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Builds the status icon's menu for Windows and Linux. GNOME's AppIndicator only ever shows this menu, so it
    /// carries the figures and sign-in steps as rows, not just actions.
    /// </summary>
    /// <param name="lifetime">App lifetime, for Quit.</param>
    private NativeMenu BuildMenu(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        var settingsItem = new NativeMenuItem("Open usage settings");
        var quitItem = new NativeMenuItem("Quit");
        _RefreshItem.Click += async (_, _) => await RefreshAsync();
        _CopyItem.Click += async (_, _) => await (_Flyout.Clipboard?.SetTextAsync(UsageFlyout.SIGN_IN_COMMAND) ?? Task.CompletedTask);
        settingsItem.Click += async (_, _) => await _Flyout.Launcher.LaunchUriAsync(new Uri(UsageFlyout.SETTINGS_URL));
        quitItem.Click += (_, _) => lifetime.Shutdown();
        _UpdateItem.Click += async (_, _) => await InstallUpdateAsync();

        var menu = new NativeMenu
        {
            Items =
            {
                new NativeMenuItem("Claude usage") { IsEnabled = false },
                _SessionItem,
                _WeeklyItem,
                _UpdatedItem,
                new NativeMenuItemSeparator(),
                _RefreshItem,
                _CopyItem,
                settingsItem,
                _UpdateItem,
            },
        };

        if (OperatingSystem.IsWindows())
        {
            var loginItem = new NativeMenuItem("Start at login") { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = StartAtLogin.IsEnabled() };
            loginItem.Click += (_, _) =>
            {
                // The analyzer does not carry the outer platform check into a lambda.
                if (OperatingSystem.IsWindows())
                {
                    StartAtLogin.Set(!StartAtLogin.IsEnabled());
                    loginItem.IsChecked = StartAtLogin.IsEnabled();
                }
            };
            menu.Items.Add(loginItem);
        }

        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(quitItem);
        return menu;
    }

    /// <summary>
    /// Reads fresh figures from Claude Code and redraws. Skips if a read is already running.
    /// </summary>
    private async Task RefreshAsync()
    {
        if (_Refreshing)
        {
            return;
        }

        _Refreshing = true;
        try
        {
            _Usage = await ClaudeCodeUsageSource.ReadAsync(CancellationToken.None);
            if (_Usage.Problem is null)
            {
                _UpdatedAt = DateTime.Now;
            }

            Render();
        }
        finally
        {
            _Refreshing = false;
        }
    }

    /// <summary>
    /// Looks for a newer release on GitHub and redraws if the answer changed.
    /// </summary>
    private async Task CheckForUpdateAsync()
    {
        AvailableUpdate? update = await UpdateCheck.CheckAsync(CancellationToken.None);
        if (update != _Flyout.AvailableUpdate)
        {
            _Flyout.AvailableUpdate = update;
            Render();
        }
    }

    /// <summary>
    /// Installs the available update and restarts into it, or opens its release page when it can't be installed here.
    /// </summary>
    private async Task InstallUpdateAsync()
    {
        if ((_Flyout.AvailableUpdate is not AvailableUpdate update) || _Flyout.Installing)
        {
            return;
        }

        _Flyout.Installing = update.CanInstall;
        Render();
        if (!update.CanInstall || !await UpdateCheck.InstallAsync(update, CancellationToken.None))
        {
            _Flyout.Installing = false;
            Render();
            await _Flyout.Launcher.LaunchUriAsync(new Uri(update.Url));
        }
    }

    /// <summary>
    /// Returns the pill's screen rectangle in physical pixels, used to anchor the card.
    /// </summary>
    private PixelRect PillRect()
    {
        return new PixelRect(_Pill.Position, PixelSize.FromSize(_Pill.ClientSize, _Pill.RenderScaling));
    }

    /// <summary>
    /// Returns the right-hand corner of the primary screen's work area next to the menu bar, panel or taskbar,
    /// where the status icon sits on most setups. The tray doesn't report the icon's own position.
    /// </summary>
    private PixelRect TrayCorner()
    {
        Screen? screen = _Pill.Screens.Primary;
        PixelRect work = screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1040);
        bool barOnTop = (screen is not null) && (work.Y > screen.Bounds.Y);
        return new PixelRect(work.Right - 1, barOnTop ? work.Y - 1 : work.Bottom, 1, 1);
    }

    /// <summary>
    /// Formats the time left until a reset, such as "2h 14m".
    /// </summary>
    /// <param name="resetsAt">Local reset time.</param>
    public static string FormatLeft(DateTime resetsAt)
    {
        TimeSpan left = resetsAt - DateTime.Now;
        if (left < TimeSpan.Zero)
        {
            return "now";
        }

        return left.TotalDays >= 1 ? $"{(int)left.TotalDays}d {left.Hours}h" : $"{(int)left.TotalHours}h {left.Minutes:00}m";
    }

    /// <summary>
    /// Redraws the pill and the tray icon from the current figures.
    /// </summary>
    private void Render()
    {
        IBrush foreground = ActualThemeVariant == ThemeVariant.Dark ? Brushes.White : Brushes.Black;
        string? problem = _Usage.Problem;

        // A session reset that has passed means the figure is stale until the next read; never show it as current.
        if ((problem is null) && (_Usage.SessionResetsAt != DateTime.MinValue) && (_Usage.SessionResetsAt < DateTime.Now))
        {
            problem = "Updating…";
            _ = RefreshAsync();
        }

        (string Title, string Detail)? warning = UsageFlyout.Warning(_Usage);
        bool signedOut = _Usage.Problem == ClaudeCodeUsageSource.NOT_SIGNED_IN;
        double percent = problem is null ? _Usage.SessionPercent : 0;
        string percentText = problem is null ? $"{_Usage.SessionPercent:0}%" : "—";
        string resets = problem ?? (_Usage.SessionResetsAt == DateTime.MinValue ? UsageFlyout.NO_SESSION : $"Resets {FormatLeft(_Usage.SessionResetsAt)}");
        string weekly = (problem is null) && (_Usage.WeeklyPercent is double w)
            ? $"Week {w:0}%" + (_Usage.WeeklyResetsAt is DateTime wr ? $" · resets {FormatLeft(wr)}" : "")
            : "Week —";

        IBrush? mono = OperatingSystem.IsMacOS() ? Brushes.Black : null;
        _Tray.Icon = RingView.RenderIcon(warning is not null
            ? RingView.CreateWarning(RingView.ICON_PX, mono)
            : RingView.Create(RingView.ICON_PX, percent, problem is null, mono ?? foreground, mono));
        _Tray.ToolTipText = warning is not null ? $"Claude usage: {problem}" : $"Claude usage {percentText}, {resets.ToLowerInvariant()}";
        _SessionItem.Header = signedOut ? "⚠ Not signed in to Claude Code" : warning is not null ? $"⚠ {problem}" : $"Session {percentText} · {resets}";
        _WeeklyItem.Header = signedOut ? $"In a terminal, run {UsageFlyout.SIGN_IN_COMMAND}, then type /login" : warning is not null ? warning.Value.Detail : weekly;
        _UpdatedItem.Header = UsageFlyout.FormatUpdated(_UpdatedAt);
        _UpdatedItem.IsVisible = warning is null;
        _RefreshItem.Header = warning is not null ? "Check now" : "Refresh now";
        _CopyItem.IsVisible = signedOut;

        AvailableUpdate? update = _Flyout?.AvailableUpdate;
        _UpdateItem.IsVisible = update is not null;
        bool installing = _Flyout?.Installing == true;
        _UpdateItem.IsEnabled = !installing;
        _UpdateItem.Header = installing ? $"Updating to version {update?.Version}…"
            : update?.CanInstall == true ? $"Update to version {update.Version}"
            : $"Update available: version {update?.Version}";

        _Pill.Content = new Border
        {
            Padding = new Thickness(6, 2),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse("#01000000")),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    warning is not null ? RingView.CreateWarning(24) : RingView.Create(24, percent, false, foreground),
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new StackPanel
                            {
                                Orientation = Orientation.Horizontal,
                                Spacing = 4,
                                Children =
                                {
                                    new TextBlock { Text = percentText, FontWeight = FontWeight.SemiBold, FontSize = 12, Foreground = foreground },
                                    new Avalonia.Controls.Shapes.Ellipse { Width = 6, Height = 6, Fill = UsageFlyout.UPDATE_BRUSH, VerticalAlignment = VerticalAlignment.Center, IsVisible = update is not null },
                                },
                            },
                            new TextBlock { Text = resets, FontSize = 11, Foreground = foreground, Opacity = 0.8 },
                        },
                    },
                },
            },
        };
        string updateLine = update is null ? "" : $"\nVersion {update.Version} is available";
        ToolTip.SetTip(_Pill, $"Session {percentText} · {resets}\n{weekly}{updateLine}");

        if (_Flyout?.IsVisible == true)
        {
            _Flyout.Update(_Usage, _UpdatedAt);
        }
    }

    #endregion
}

