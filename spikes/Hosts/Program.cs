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
            CodexUsageSource.SelfTest();
            UpdateCheck.SelfTest();
            return;
        }

        CloseOtherCopies();

        // Started as `dotnet AiUsageWidget.dll`, pointing start at login at dotnet.exe would run nothing useful.
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) != "dotnet")
        {
            UpdateCheck.RemoveReplacedCopy();
            if (OperatingSystem.IsWindows())
            {
                StartAtLogin.FollowThisCopy();
            }
        }

        AppBuilder.Configure<App>()
            .UsePlatformDetect()

            // Avalonia asks macOS for a Dock icon unless told otherwise, which the bundle's LSUIElement cannot undo.
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>
    /// Ends any other copy running for this user, so a newly installed version replaces the old one.
    /// </summary>
    private static void CloseOtherCopies()
    {
        using Process self = Process.GetCurrentProcess();
        // By the app's names, not this process's: started as `dotnet AiUsageWidget.dll` it is "dotnet", shared with
        // unrelated programs. ClaudeUsageWidget is the app's name before the rename.
        foreach (Process other in Process.GetProcessesByName(typeof(Program).Assembly.GetName().Name).Concat(Process.GetProcessesByName("ClaudeUsageWidget")))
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

/// <summary>
/// One tool whose usage is shown, with its latest figures and its rows in the tray menu.
/// </summary>
public sealed class UsageProvider
{
    /// <summary>
    /// Short name for headings, such as "Claude".
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The tool that is run to read usage, such as "Claude Code".
    /// </summary>
    public required string Tool { get; init; }

    /// <summary>
    /// Command the Copy buttons put on the clipboard.
    /// </summary>
    public required string SignInCommand { get; init; }

    /// <summary>
    /// Sign-in steps as shown in the card, such as "claude  then  /login".
    /// </summary>
    public required string SignInSteps { get; init; }

    /// <summary>
    /// Sign-in steps as a phrase for the tray menu, such as "run claude, then type /login".
    /// </summary>
    public required string SignInHint { get; init; }

    /// <summary>
    /// Heading of the weekly limit in the card.
    /// </summary>
    public required string WeeklyTitle { get; init; }

    /// <summary>
    /// The provider's usage page on the web.
    /// </summary>
    public required string SettingsUrl { get; init; }

    /// <summary>
    /// Ring and bar color below the 80% warning.
    /// </summary>
    public required string Color { get; init; }

    /// <summary>
    /// Reads fresh figures; never throws.
    /// </summary>
    public required Func<CancellationToken, Task<UsageSnapshot>> Read { get; init; }

    /// <summary>
    /// Latest figures, or the problem that stopped them being read.
    /// </summary>
    public UsageSnapshot Usage { get; set; } = UsageSnapshot.Loading;

    /// <summary>
    /// When the figures were last read successfully.
    /// </summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>
    /// True when the user chose not to show this tool; it is then not read either.
    /// </summary>
    public bool Hidden { get; set; }

    public NativeMenuItem HeaderItem { get; } = new() { IsEnabled = false };
    public NativeMenuItem SessionItem { get; } = new() { IsEnabled = false };
    public NativeMenuItem WeeklyItem { get; } = new() { IsEnabled = false };
    public NativeMenuItem CopyItem { get; } = new() { IsVisible = false };
    public NativeMenuItem SettingsItem { get; } = new();
    public NativeMenuItem ShowItem { get; } = new() { ToggleType = NativeMenuItemToggleType.CheckBox };
}

public sealed class App : Application
{
    #region Constants

    public static readonly TimeSpan REFRESH_INTERVAL = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RENDER_INTERVAL = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan UPDATE_CHECK_INTERVAL = TimeSpan.FromHours(12);
    private static readonly string HIDDEN_FILE = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AiUsageWidget", "hidden-tools.txt");
    private static readonly string SETTINGS_FILE = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AiUsageWidget", "settings.txt");
    private const string MENU_BAR_KEY = "menu-bar";
    private const string NOTCH_GAUGE_KEY = "notch-gauge";

    #endregion

    #region Variables

    private readonly TrayIcon _Tray = new();
    private readonly NativeMenuItem _UpdatedItem = new() { IsEnabled = false };
    private readonly NativeMenuItem _RefreshItem = new();
    private readonly NativeMenuItem _UpdateItem = new() { IsVisible = false };
    private readonly NativeMenuItem _CardItem = new("Open usage card");
    private readonly NativeMenuItem _GaugeItem = new("Show gauge under the notch") { ToggleType = NativeMenuItemToggleType.CheckBox, IsVisible = false };
    private readonly NativeMenuItem _MenuBarItem = new("Show in menu bar") { ToggleType = NativeMenuItemToggleType.CheckBox, IsVisible = false };

    private readonly UsageProvider[] _Providers =
    {
        new()
        {
            Name = "Claude",
            Tool = "Claude Code",
            SignInCommand = "claude",
            SignInSteps = "claude  then  /login",
            SignInHint = "run claude, then type /login",
            WeeklyTitle = "Weekly · all models",
            SettingsUrl = "https://claude.ai/settings/usage",
            Color = RingView.CLAUDE_COLOR,
            Read = ClaudeCodeUsageSource.ReadAsync,
        },
        new()
        {
            Name = "Codex",
            Tool = "Codex",
            SignInCommand = "codex login",
            SignInSteps = "codex login",
            SignInHint = "run codex login",
            WeeklyTitle = "Weekly",
            SettingsUrl = "https://chatgpt.com/codex/settings/usage",
            Color = RingView.CODEX_COLOR,
            Read = CodexUsageSource.ReadAsync,
        },
    };

    // Windows are created in OnFrameworkInitializationCompleted: one built in a field initializer exists before
    // Avalonia's input services and draws but never receives clicks.
    private Window _Pill = null!;
    private UsageFlyout _Flyout = null!;
    private MacNotchHost? _Notch;
    private NotchGeometry _NotchGeometry;
    private bool _Refreshing;
    private bool _PillInTaskbar;

    /// <summary>True when the user turned the status icon off; only offered where the notch widget replaces it.</summary>
    private bool _MenuBarHidden;

    /// <summary>True to keep the gauge under the notch at all times; off by default, so the notch stays bare.</summary>
    private bool _NotchGauge;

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
        LoadHidden();
        LoadSettings();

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
        _Flyout = new UsageFlyout(RefreshNowAsync, InstallUpdateAsync, () => lifetime.Shutdown(), _Providers, ToggleShownAsync);
        _Pill.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_Pill).Properties.IsLeftButtonPressed)
            {
                _Flyout.Toggle(PillRect(), Shown());
            }
        };

        var pillRefresh = new MenuItem { Header = "Refresh now" };
        var pillQuit = new MenuItem { Header = "Quit" };
        pillRefresh.Click += async (_, _) => await RefreshNowAsync();
        pillQuit.Click += (_, _) => lifetime.Shutdown();
        _Pill.ContextMenu = new ContextMenu { Items = { pillRefresh, pillQuit } };
        _Tray.Clicked += (_, _) => _Flyout.Toggle(_Pill.IsVisible ? PillRect() : TrayCorner(), Shown());

        bool trayOnly = lifetime.Args?.Contains("--tray-only") ?? false;
        _PillInTaskbar = !trayOnly && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

        // Both have to be settled before the first render: the pill decides what the tray icon shows, and the notch
        // decides whether there is a gauge to fill and which choices the menu offers.
        StartNotch();

        if (OperatingSystem.IsMacOS())
        {
            MacOSProperties.SetIsTemplateIcon(_Tray, true);
        }

        // A macOS status item with a menu reports no clicks, so the menu carries Open usage card rather than the
        // click doing it. Built after the notch, so it knows whether the notch widget is there to offer its choices.
        _Tray.Menu = BuildMenu(lifetime);
        TrayIcon.SetIcons(this, new TrayIcons { _Tray });

        Render();
        if (_PillInTaskbar && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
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
    /// Hangs the widget from the notch, on a Mac that has one. Macs without a notch, and every other platform, are
    /// left with the status icon alone.
    /// </summary>
    private void StartNotch()
    {
        if (!OperatingSystem.IsMacOS() || (MacNotchHost.Measure() is not NotchGeometry notch))
        {
            return;
        }

        _NotchGeometry = notch;
        var window = new Window
        {
            SystemDecorations = SystemDecorations.None,
            Background = Brushes.Transparent,
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            CanResize = false,
        };

        _Notch = new MacNotchHost(window, notch);
        _Notch.ExpandedChanged += (_, _) => Render();
        _Notch.Start();
    }

    /// <summary>
    /// Builds the status icon's menu for Windows and Linux. GNOME's AppIndicator only ever shows this menu, so it
    /// carries the figures and sign-in steps as rows, not just actions.
    /// </summary>
    /// <param name="lifetime">App lifetime, for Quit.</param>
    private NativeMenu BuildMenu(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        var quitItem = new NativeMenuItem("Quit");
        _RefreshItem.Click += async (_, _) => await RefreshNowAsync();
        quitItem.Click += (_, _) => lifetime.Shutdown();
        _UpdateItem.Click += async (_, _) => await InstallUpdateAsync();

        var menu = new NativeMenu();
        foreach (UsageProvider provider in _Providers)
        {
            provider.HeaderItem.Header = $"{provider.Name} usage";
            provider.CopyItem.Header = $"Copy \"{provider.SignInCommand}\" command";
            provider.CopyItem.Click += async (_, _) => await (_Flyout.Clipboard?.SetTextAsync(provider.SignInCommand) ?? Task.CompletedTask);
            provider.SettingsItem.Click += async (_, _) => await _Flyout.Launcher.LaunchUriAsync(new Uri(provider.SettingsUrl));
            provider.ShowItem.Header = $"Show {provider.Name}";
            provider.ShowItem.Click += async (_, _) => await ToggleShownAsync(provider);
            menu.Items.Add(provider.HeaderItem);
            menu.Items.Add(provider.SessionItem);
            menu.Items.Add(provider.WeeklyItem);
        }

        menu.Items.Add(_UpdatedItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(_RefreshItem);
        _CardItem.Click += (_, _) => _Flyout.Toggle(_Pill.IsVisible ? PillRect() : TrayCorner(), Shown());
        menu.Items.Add(_CardItem);
        foreach (UsageProvider provider in _Providers)
        {
            menu.Items.Add(provider.CopyItem);
        }

        foreach (UsageProvider provider in _Providers)
        {
            menu.Items.Add(provider.SettingsItem);
        }

        menu.Items.Add(_UpdateItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        foreach (UsageProvider provider in _Providers)
        {
            menu.Items.Add(provider.ShowItem);
        }

        // Only where the notch widget can stand in for the status icon may the status icon be turned off.
        _GaugeItem.IsVisible = _Notch is not null;
        _MenuBarItem.IsVisible = _Notch is not null;
        _GaugeItem.Click += (_, _) =>
        {
            _NotchGauge = !_NotchGauge;
            SaveSettings();
            Render();
        };
        _MenuBarItem.Click += (_, _) =>
        {
            _MenuBarHidden = !_MenuBarHidden;
            SaveSettings();
            Render();
        };
        menu.Items.Add(_GaugeItem);
        menu.Items.Add(_MenuBarItem);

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
        menu.Items.Add(new NativeMenuItem($"AI Usage Widget {UpdateCheck.CurrentVersion()}") { IsEnabled = false });
        menu.Items.Add(quitItem);
        return menu;
    }

    /// <summary>
    /// Builds the ··· button for the notch panel: the full card, a refresh, the same choices the status icon's menu
    /// offers elsewhere, and Quit. The notch panel is the only way in once the status icon is turned off, so
    /// everything needed to undo that lives here.
    /// </summary>
    private Control BuildNotchMenu()
    {
        var lifetime = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var menu = new MenuFlyout
        {
            Items =
            {
                new MenuItem { Header = $"AI Usage Widget {UpdateCheck.CurrentVersion()}", IsEnabled = false },
                new Separator(),
            },
        };

        var card = new MenuItem { Header = "Open usage card" };
        card.Click += (_, _) => _Flyout.Toggle(NotchAnchor(), Shown());
        menu.Items.Add(card);

        var refresh = new MenuItem { Header = "Refresh now" };
        refresh.Click += async (_, _) => await RefreshNowAsync();
        menu.Items.Add(refresh);
        menu.Items.Add(new Separator());

        foreach (UsageProvider provider in _Providers)
        {
            var show = new MenuItem
            {
                Header = $"Show {provider.Name}",
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = !provider.Hidden,
                IsEnabled = provider.Hidden || (_Providers.Count(p => !p.Hidden) > 1),
            };
            show.Click += async (_, _) => await ToggleShownAsync(provider);
            menu.Items.Add(show);
        }

        var gauge = new MenuItem { Header = "Show gauge under the notch", ToggleType = MenuItemToggleType.CheckBox, IsChecked = _NotchGauge };
        gauge.Click += (_, _) =>
        {
            _NotchGauge = !_NotchGauge;
            SaveSettings();
            Render();
        };
        menu.Items.Add(gauge);

        var statusIcon = new MenuItem { Header = "Show in menu bar", ToggleType = MenuItemToggleType.CheckBox, IsChecked = !_MenuBarHidden };
        statusIcon.Click += (_, _) =>
        {
            _MenuBarHidden = !_MenuBarHidden;
            SaveSettings();
            Render();
        };
        menu.Items.Add(statusIcon);

        menu.Items.Add(new Separator());
        var quit = new MenuItem { Header = "Quit" };
        quit.Click += (_, _) => lifetime.Shutdown();
        menu.Items.Add(quit);

        // The menu stands outside the panel, which would otherwise fold up underneath it.
        menu.Opened += (_, _) => HoldNotchOpen(true);
        menu.Closed += (_, _) => HoldNotchOpen(false);

        var button = new Button
        {
            Content = new TextBlock { Text = "···", FontWeight = FontWeight.Bold, Foreground = Brushes.White, Margin = new Thickness(0, -6, 0, 0) },
            Width = 24,
            Height = 18,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Flyout = menu,
        };
        Avalonia.Automation.AutomationProperties.SetName(button, "More options");
        return button;
    }

    /// <summary>
    /// Holds the notch panel open, or lets it fold up again.
    /// </summary>
    /// <param name="hold">True while the panel's menu is up.</param>
    private void HoldNotchOpen(bool hold)
    {
        if (!OperatingSystem.IsMacOS() || (_Notch is null))
        {
            return;
        }

        _Notch.KeepOpen = hold;
        if (hold)
        {
            // The menu's own window appears a moment after this, so it is lifted now and again once it is there.
            MacNotchHost.RaiseOwnWindows();
            DispatcherTimer.RunOnce(MacNotchHost.RaiseOwnWindows, TimeSpan.FromMilliseconds(60));
        }
    }

    /// <summary>
    /// The notch's rectangle, which the usage card opens beneath when it is asked for from there.
    /// </summary>
    private PixelRect NotchAnchor()
    {
        int menuBar = _Pill.Screens.Primary?.WorkingArea.Y ?? 39;
        return new PixelRect((int)_NotchGeometry.Left, 0, (int)_NotchGeometry.Width, menuBar);
    }

    /// <summary>
    /// Restores the choices kept outside the list of hidden tools.
    /// </summary>
    private void LoadSettings()
    {
        try
        {
            foreach (string line in File.ReadAllLines(SETTINGS_FILE))
            {
                string[] parts = line.Split('=', 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                bool on = parts[1].Trim() == "on";
                if (parts[0].Trim() == MENU_BAR_KEY)
                {
                    _MenuBarHidden = !on;
                }
                else if (parts[0].Trim() == NOTCH_GAUGE_KEY)
                {
                    _NotchGauge = on;
                }
            }
        }
        catch (Exception ex) when ((ex is IOException) || (ex is UnauthorizedAccessException))
        {
            // No saved choice yet: the status icon shows and the notch stays bare.
        }
    }

    /// <summary>
    /// Writes those choices back.
    /// </summary>
    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SETTINGS_FILE)!);
            File.WriteAllLines(SETTINGS_FILE, new[]
            {
                $"{MENU_BAR_KEY}={(_MenuBarHidden ? "off" : "on")}",
                $"{NOTCH_GAUGE_KEY}={(_NotchGauge ? "on" : "off")}",
            });
        }
        catch (Exception ex) when ((ex is IOException) || (ex is UnauthorizedAccessException))
        {
            // The choice still holds until the app closes.
        }
    }

    /// <summary>
    /// Refresh the user asked for: reads usage and also looks for a newer release, which the timer only does twice a day.
    /// </summary>
    private Task RefreshNowAsync() => Task.WhenAll(RefreshAsync(), CheckForUpdateAsync());

    /// <summary>
    /// Reads fresh figures from every tool at once and redraws. Skips if a read is already running.
    /// </summary>
    private async Task RefreshAsync()
    {
        if (_Refreshing)
        {
            return;
        }

        _Refreshing = true;
        double?[] before = _Providers.Select(p => p.Usage.Problem is null ? p.Usage.SessionPercent : (double?)null).ToArray();
        try
        {
            await Task.WhenAll(_Providers.Where(p => !p.Hidden).Select(async provider =>
            {
                provider.Usage = await provider.Read(CancellationToken.None);
                if (provider.Usage.Problem is null)
                {
                    provider.UpdatedAt = DateTime.Now;
                }
            }));

            NoticeChanges(before);
            Render();
        }
        finally
        {
            _Refreshing = false;
        }
    }

    /// <summary>
    /// Opens the notch panel for a moment when a figure has changed in a way worth seeing: a session that has just
    /// passed 80%, or one that has just reset. Ordinary creep is left to the hairline.
    /// </summary>
    /// <param name="before">Each tool's session percentage before this read, or null when it had none.</param>
    private void NoticeChanges(double?[] before)
    {
        // The analyzer needs the platform named here; _Notch only ever exists on macOS.
        if ((_Notch is null) || !OperatingSystem.IsMacOS())
        {
            return;
        }

        for (int i = 0; i < _Providers.Length; i++)
        {
            UsageSnapshot usage = _Providers[i].Usage;
            if ((before[i] is not double was) || (usage.Problem is not null))
            {
                continue;
            }

            bool passedWarning = (was < RingView.APPROACHING_PERCENT) && (usage.SessionPercent >= RingView.APPROACHING_PERCENT);

            // A session reset is the only thing that drops the figure sharply.
            bool justReset = usage.SessionPercent < (was - 20);
            if (passedWarning || justReset)
            {
                _Notch.Glance();
                return;
            }
        }
    }

    /// <summary>
    /// The tools to show: those the user chose that are installed, or the first chosen when none is, so its install
    /// hint appears.
    /// </summary>
    private UsageProvider[] Shown()
    {
        UsageProvider[] chosen = _Providers.Where(p => !p.Hidden).ToArray();
        UsageProvider[] installed = chosen.Where(p => p.Usage.Problem != UsageSnapshot.NOT_INSTALLED).ToArray();
        return installed.Length > 0 ? installed : chosen[..1];
    }

    /// <summary>
    /// Shows or hides a tool, remembers the choice and reads the tool if it is now shown. The last shown tool
    /// can't be hidden.
    /// </summary>
    /// <param name="provider">Tool to show or hide.</param>
    private async Task ToggleShownAsync(UsageProvider provider)
    {
        if (!provider.Hidden && (_Providers.Count(p => !p.Hidden) == 1))
        {
            Render();
            return;
        }

        provider.Hidden = !provider.Hidden;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HIDDEN_FILE)!);
            File.WriteAllLines(HIDDEN_FILE, _Providers.Where(p => p.Hidden).Select(p => p.Name));
        }
        catch (Exception ex) when ((ex is IOException) || (ex is UnauthorizedAccessException))
        {
            // The choice still holds until the app closes.
        }

        Render();
        if (!provider.Hidden)
        {
            provider.Usage = await provider.Read(CancellationToken.None);
            if (provider.Usage.Problem is null)
            {
                provider.UpdatedAt = DateTime.Now;
            }

            Render();
        }
    }

    /// <summary>
    /// Restores which tools the user chose to hide. Never hides them all.
    /// </summary>
    private void LoadHidden()
    {
        try
        {
            string[] hidden = File.ReadAllLines(HIDDEN_FILE);
            foreach (UsageProvider provider in _Providers)
            {
                provider.Hidden = hidden.Contains(provider.Name);
            }
        }
        catch (Exception ex) when ((ex is IOException) || (ex is UnauthorizedAccessException))
        {
            // No saved choice yet: show all.
        }

        if (_Providers.All(p => p.Hidden))
        {
            _Providers[0].Hidden = false;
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
    /// Redraws the pill, the tray icon and the tray menu from the current figures.
    /// </summary>
    private void Render()
    {
        IBrush foreground = ActualThemeVariant == ThemeVariant.Dark ? Brushes.White : Brushes.Black;
        UsageProvider[] shown = Shown();
        bool several = shown.Length > 1;
        bool allWarn = shown.All(p => UsageFlyout.Warning(p) is not null);
        AvailableUpdate? update = _Flyout?.AvailableUpdate;

        var groups = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var pillTips = new List<string>();
        var trayTips = new List<string>();
        double? highest = null;
        string highestColor = RingView.CLAUDE_COLOR;

        foreach (UsageProvider provider in _Providers)
        {
            bool isShown = shown.Contains(provider);
            provider.HeaderItem.IsVisible = isShown;
            provider.SessionItem.IsVisible = isShown;
            provider.WeeklyItem.IsVisible = isShown;
            provider.SettingsItem.IsVisible = isShown;
            provider.CopyItem.IsVisible = false;
            provider.ShowItem.IsChecked = !provider.Hidden;
            provider.ShowItem.IsEnabled = provider.Hidden || (_Providers.Count(p => !p.Hidden) > 1);
            if (!isShown)
            {
                continue;
            }

            UsageSnapshot usage = provider.Usage;
            string? problem = usage.Problem;

            // A session reset that has passed means the figure is stale until the next read; never show it as current.
            if ((problem is null) && (usage.SessionResetsAt != DateTime.MinValue) && (usage.SessionResetsAt < DateTime.Now))
            {
                problem = "Updating…";
                _ = RefreshAsync();
            }

            (string Title, string Detail)? warning = UsageFlyout.Warning(provider);
            bool signedOut = usage.Problem == UsageSnapshot.NOT_SIGNED_IN;
            double percent = problem is null ? usage.SessionPercent : 0;
            string percentText = problem is null ? $"{usage.SessionPercent:0}%" : "—";
            string resets = problem ?? (usage.SessionResetsAt == DateTime.MinValue ? UsageFlyout.NO_SESSION : $"Resets {FormatLeft(usage.SessionResetsAt)}");
            string weekly = (problem is null) && (usage.WeeklyPercent is double w)
                ? $"Week {w:0}%" + (usage.WeeklyResetsAt is DateTime wr ? $" · resets {FormatLeft(wr)}" : "")
                : "Week —";
            if ((problem is null) && (percent >= (highest ?? -1)))
            {
                highest = percent;
                highestColor = provider.Color;
            }

            trayTips.Add(warning is not null ? $"{provider.Name} usage: {problem}" : $"{provider.Name} usage {percentText}, {resets.ToLowerInvariant()}");
            pillTips.Add((several ? $"{provider.Name} · " : "") + $"Session {percentText} · {resets}\n{weekly}");
            provider.SessionItem.Header = signedOut ? $"⚠ Not signed in to {provider.Tool}" : warning is not null ? $"⚠ {problem}" : $"Session {percentText} · {resets}";
            provider.WeeklyItem.Header = signedOut ? $"In a terminal, {provider.SignInHint}" : warning is not null ? warning.Value.Detail : weekly;
            provider.CopyItem.IsVisible = signedOut;
            provider.SettingsItem.Header = several ? $"Open {provider.Name} usage settings" : "Open usage settings";

            groups.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    warning is not null ? RingView.CreateWarning(24) : RingView.Create(24, percent, false, foreground, RingView.AccentFor(percent, provider.Color)),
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
                                    new TextBlock { Text = several ? $"{provider.Name} {percentText}" : percentText, FontWeight = FontWeight.SemiBold, FontSize = 12, Foreground = foreground },
                                    new Avalonia.Controls.Shapes.Ellipse { Width = 6, Height = 6, Fill = UsageFlyout.UPDATE_BRUSH, VerticalAlignment = VerticalAlignment.Center, IsVisible = (update is not null) && (groups.Children.Count == 0) },
                                },
                            },
                            new TextBlock { Text = resets, FontSize = 11, Foreground = foreground, Opacity = 0.8 },
                        },
                    },
                },
            });
        }

        IBrush? mono = OperatingSystem.IsMacOS() ? Brushes.Black : null;
        Control trayIcon;
        if (_PillInTaskbar)
        {
            // The pill already shows each tool's usage beside the tray, so the tray icon is just the app's.
            trayIcon = RingView.CreateAppIcon();
        }
        else if (allWarn)
        {
            trayIcon = RingView.CreateWarning(RingView.ICON_PX, mono);
        }
        else if ((mono is not null) && (highest is not null))
        {
            // On a Mac without a notch the menu bar is the only place usage shows, so it carries the figure itself.
            trayIcon = RingView.CreateFigure(RingView.ICON_PX, highest.Value, mono, mono);
        }
        else
        {
            trayIcon = RingView.Create(RingView.ICON_PX, highest ?? 0, highest is not null, mono ?? foreground, mono ?? RingView.AccentFor(highest ?? 0, highestColor));
        }

        _Tray.Icon = RingView.RenderIcon(trayIcon);
        _Tray.ToolTipText = string.Join("\n", trayTips);
        _UpdatedItem.Header = UsageFlyout.FormatUpdated(UsageFlyout.LastUpdated(shown));
        _UpdatedItem.IsVisible = !allWarn;
        _RefreshItem.Header = allWarn ? "Check now" : "Refresh now";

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
            Child = groups,
        };
        string updateLine = update is null ? "" : $"\nVersion {update.Version} is available";
        ToolTip.SetTip(_Pill, string.Join("\n", pillTips) + updateLine);

        // Only a notch widget can stand in for the status icon, so only then may it be turned off.
        _Tray.IsVisible = (_Notch is null) || !_MenuBarHidden;

        // Rebuilding the panel under its own open menu would close it.
        _GaugeItem.IsChecked = _NotchGauge;
        _MenuBarItem.IsChecked = !_MenuBarHidden;

        // Rebuilding the panel under its own open menu would close it.
        if (OperatingSystem.IsMacOS() && (_Notch is not null) && !_Notch.KeepOpen)
        {
            _Notch.AlwaysShowGauge = _NotchGauge;
            _Notch.SetContent(NotchView.CreateHairline(shown, _NotchGeometry.Width), NotchView.CreatePanel(shown, BuildNotchMenu()));
        }

        if (_Flyout?.IsVisible == true)
        {
            _Flyout.Update(shown);
        }
    }

    #endregion
}

