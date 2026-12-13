using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Hosts;

/// <summary>
/// The card that opens from the pill or status icon: session and weekly limits per tool with reset times, or what to do
/// when usage can't be read. Closes on Esc, click-away or a second click on the pill.
/// </summary>
public sealed class UsageFlyout : Window
{
    #region Constants

    public const string NO_SESSION = "No active session";
    public static readonly IBrush UPDATE_BRUSH = new SolidColorBrush(Color.Parse("#2F7DE1"));
    private const double CARD_WIDTH = 300;
    private const int GAP_PX = 8;
    private const string REFRESH_ICON = "M21 12a9 9 0 1 1-3-6.7L21 8 M21 3v5h-5";

    #endregion

    #region Variables

    private readonly Func<Task> _Refresh;
    private readonly Func<Task> _InstallUpdate;
    private readonly Action _Quit;
    private readonly IReadOnlyList<UsageProvider> _All;
    private readonly Func<UsageProvider, Task> _ToggleShown;
    private DateTime _HiddenAt;
    private PixelRect _Anchor;

    #endregion

    #region Properties

    /// <summary>
    /// Newer release to mention at the bottom of the card, or null.
    /// </summary>
    public AvailableUpdate? AvailableUpdate { get; set; }

    /// <summary>
    /// True while the update is downloading and being swapped in.
    /// </summary>
    public bool Installing { get; set; }

    #endregion

    #region Constructors

    /// <summary>
    /// Creates the card, hidden.
    /// </summary>
    /// <param name="refresh">Called by the card's Refresh and Check now buttons.</param>
    /// <param name="installUpdate">Called by the card's Update button.</param>
    /// <param name="quit">Called by Quit in the card's ··· menu.</param>
    /// <param name="all">Every tool, for the Show choices in the ··· menu.</param>
    /// <param name="toggleShown">Called by a Show choice to show or hide that tool.</param>
    public UsageFlyout(Func<Task> refresh, Func<Task> installUpdate, Action quit, IReadOnlyList<UsageProvider> all, Func<UsageProvider, Task> toggleShown)
    {
        _All = all;
        _ToggleShown = toggleShown;
        _Refresh = refresh;
        _InstallUpdate = installUpdate;
        _Quit = quit;
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        Deactivated += (_, _) => HideCard();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                HideCard();
            }
        };
    }

    #endregion

    #region Methods

    /// <summary>
    /// Opens the card next to an anchor, or closes it if it is open.
    /// </summary>
    /// <param name="anchor">Screen rectangle of the pill or tray area, in physical pixels.</param>
    /// <param name="providers">Tools to show.</param>
    public void Toggle(PixelRect anchor, IReadOnlyList<UsageProvider> providers)
    {
        // The click that closed the card by deactivating it lands here too; don't reopen.
        if (IsVisible || ((DateTime.Now - _HiddenAt) < TimeSpan.FromMilliseconds(300)))
        {
            HideCard();
            return;
        }

        _Anchor = anchor;
        Update(providers);
        Show();
        Activate();
    }

    /// <summary>
    /// Rebuilds the card's content and places it again, for example when the figures or the countdown change.
    /// </summary>
    /// <param name="providers">Tools to show.</param>
    public void Update(IReadOnlyList<UsageProvider> providers)
    {
        Content = Build(providers);

        // The card grows or shrinks when a tool is shown or hidden; keep it beside the pill.
        Place(_Anchor);
    }

    /// <summary>
    /// When the oldest of the shown figures was read, so "Updated …" never overstates freshness.
    /// </summary>
    /// <param name="providers">Tools shown.</param>
    public static DateTime? LastUpdated(IEnumerable<UsageProvider> providers)
    {
        return providers.Where(p => p.Usage.Problem is null).Min(p => p.UpdatedAt);
    }

    /// <summary>
    /// Formats the "Updated …" line shared by the card and the tray menu.
    /// </summary>
    /// <param name="updatedAt">When the figures were last read successfully.</param>
    public static string FormatUpdated(DateTime? updatedAt)
    {
        if (updatedAt is not DateTime at)
        {
            return "Not updated yet";
        }

        int minutes = (int)(DateTime.Now - at).TotalMinutes;
        return minutes < 1 ? "Updated just now" : $"Updated {minutes} min ago";
    }

    /// <summary>
    /// Returns the heading and explanation for a problem the user must fix, or null for a wait such as loading.
    /// </summary>
    /// <param name="provider">Tool whose figures to check.</param>
    public static (string Title, string Detail)? Warning(UsageProvider provider)
    {
        UsageSnapshot usage = provider.Usage;
        if ((usage.Problem is null) || ReferenceEquals(usage, UsageSnapshot.Loading))
        {
            return null;
        }

        return usage.Problem switch
        {
            UsageSnapshot.NOT_SIGNED_IN => ("Not signed in", $"{provider.Tool} needs you to sign in before usage can be shown."),
            UsageSnapshot.NOT_INSTALLED => ($"{provider.Tool} not found", $"Install {provider.Tool}, sign in, then check again."),
            _ => (usage.Problem, $"{provider.Tool} didn't return usage figures. It will try again shortly."),
        };
    }

    /// <summary>
    /// Hides the card and remembers when, so the closing click doesn't reopen it.
    /// </summary>
    private void HideCard()
    {
        if (IsVisible)
        {
            Hide();
            _HiddenAt = DateTime.Now;
        }
    }

    /// <summary>
    /// Positions the card beside the anchor, right-aligned to it and kept fully on screen: above it for a bottom
    /// taskbar, below it for a top menu bar or panel.
    /// </summary>
    /// <param name="anchor">Screen rectangle of the pill or tray area, in physical pixels.</param>
    private void Place(PixelRect anchor)
    {
        Screen? screen = Screens.ScreenFromPoint(anchor.Center) ?? Screens.Primary;
        if (screen is null)
        {
            return;
        }

        // Sized here rather than by SizeToContent, which first shows the window at a default size and then grows it,
        // so the card appeared cut off for a moment. The templates must be applied first for the size to be exact.
        ApplyTemplate();
        Presenter?.UpdateChild();
        ((Control)Content!).Measure(Size.Infinity);
        Size size = ((Control)Content).DesiredSize;
        Width = size.Width;
        Height = size.Height;
        int width = (int)(size.Width * screen.Scaling);
        int height = (int)(size.Height * screen.Scaling);
        PixelRect work = screen.WorkingArea;

        int x = Math.Clamp(anchor.Right - width, work.X + GAP_PX, work.Right - width - GAP_PX);
        int y = Math.Min(anchor.Y, work.Bottom) - height - GAP_PX;
        if (y < work.Y)
        {
            y = Math.Max(anchor.Bottom, work.Y) + GAP_PX;
        }

        Position = new PixelPoint(x, y);
    }

    /// <summary>
    /// Builds the card for the current figures. With more than one tool, each gets its own heading.
    /// </summary>
    /// <param name="providers">Tools to show.</param>
    private Control Build(IReadOnlyList<UsageProvider> providers)
    {
        bool dark = ActualThemeVariant == ThemeVariant.Dark;
        IBrush foreground = dark ? Brushes.White : Brushes.Black;
        bool several = providers.Count > 1;
        bool allWarn = providers.All(p => Warning(p) is not null);

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        if (!allWarn)
        {
            Button refresh = IconButton("Refresh", Shape(REFRESH_ICON, foreground));
            refresh.Click += async (_, _) => await _Refresh();
            header.Children.Add(refresh);
        }

        var quit = new MenuItem { Header = "Quit" };
        quit.Click += (_, _) => _Quit();
        Button more = IconButton("More options", new TextBlock { Text = "···", FontWeight = FontWeight.Bold, Foreground = foreground });
        var options = new MenuFlyout { Items = { new MenuItem { Header = $"AI Usage Widget {UpdateCheck.CurrentVersion()}", IsEnabled = false }, new Separator() } };
        foreach (UsageProvider provider in _All)
        {
            var show = new MenuItem { Header = $"Show {provider.Name}", ToggleType = MenuItemToggleType.CheckBox, IsChecked = !provider.Hidden, IsEnabled = provider.Hidden || (_All.Count(p => !p.Hidden) > 1) };
            show.Click += async (_, _) => await _ToggleShown(provider);
            options.Items.Add(show);
        }

        options.Items.Add(new Separator());
        options.Items.Add(quit);
        more.Flyout = options;
        header.Children.Add(more);

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 28 };
        top.Children.Add(new TextBlock { Text = several ? "AI usage" : $"{providers[0].Name} usage", FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = foreground, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(header, 1);
        top.Children.Add(header);

        var body = new StackPanel { Spacing = 16, Children = { top } };

        foreach (UsageProvider provider in providers)
        {
            UsageSnapshot usage = provider.Usage;
            if (several)
            {
                var settings = new Button { Content = "Usage settings", Padding = new Thickness(8, 2), FontSize = 12 };
                settings.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri(provider.SettingsUrl));
                var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                heading.Children.Add(new TextBlock { Text = provider.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = foreground, VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(settings, 1);
                heading.Children.Add(settings);
                body.Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.Parse("#40808080")), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 0), Child = heading });
            }

            if (Warning(provider) is (string title, string detail))
            {
                body.Children.Add(WarningPanel(title, detail, dark, foreground));
                if (usage.Problem == UsageSnapshot.NOT_SIGNED_IN)
                {
                    body.Children.Add(SignInSteps(provider, dark, foreground));
                }
            }
            else if (usage.Problem is not null)
            {
                body.Children.Add(new TextBlock { Text = usage.Problem, FontSize = 13, Foreground = foreground });
            }
            else
            {
                string sessionReset = usage.SessionResetsAt == DateTime.MinValue
                    ? NO_SESSION
                    : $"Resets in {App.FormatLeft(usage.SessionResetsAt)} · {usage.SessionResetsAt:t}";
                body.Children.Add(Section("Current session", usage.SessionPercent, sessionReset, provider.Color, foreground));

                if (usage.WeeklyPercent is double weekly)
                {
                    string weeklyReset = usage.WeeklyResetsAt is DateTime wr
                        ? $"Resets {wr:ddd} {wr:t} · in {App.FormatLeft(wr)}"
                        : "";
                    body.Children.Add(Section(provider.WeeklyTitle, weekly, weeklyReset, provider.Color, foreground));
                }
            }
        }

        if (allWarn)
        {
            var check = new Button { Content = "Check now", Padding = new Thickness(14, 4), Classes = { "accent" } };
            check.Click += async (_, _) => await _Refresh();
            body.Children.Add(Footer($"Checks again every {(int)App.REFRESH_INTERVAL.TotalMinutes} min", check, foreground));
        }
        else if (several)
        {
            body.Children.Add(new TextBlock { Text = $"{FormatUpdated(LastUpdated(providers))} · v{UpdateCheck.CurrentVersion()}", FontSize = 12, Opacity = 0.7, Foreground = foreground });
        }
        else
        {
            var settings = new Button { Content = "Open usage settings", Padding = new Thickness(10, 4) };
            settings.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri(providers[0].SettingsUrl));
            body.Children.Add(Footer($"{FormatUpdated(LastUpdated(providers))} · v{UpdateCheck.CurrentVersion()}", settings, foreground));
        }

        if (AvailableUpdate is AvailableUpdate update)
        {
            var download = new Button
            {
                Content = Installing ? "Updating…" : update.CanInstall ? "Update" : "Download",
                IsEnabled = !Installing,
                Padding = new Thickness(10, 4),
            };
            download.Click += async (_, _) => await _InstallUpdate();
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Fill = UPDATE_BRUSH, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var text = new TextBlock { Text = $"Version {update.Version} is available", FontSize = 12, Foreground = foreground, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1);
            Grid.SetColumn(download, 2);
            row.Children.Add(dot);
            row.Children.Add(text);
            row.Children.Add(download);
            body.Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.Parse("#40808080")), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 0), Child = row });
        }

        return new Border
        {
            Width = CARD_WIDTH,
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(OperatingSystem.IsWindows() ? 8 : 12),
            Background = new SolidColorBrush(Color.Parse(dark ? "#2B2B2B" : "#F9F9F9")),
            BorderBrush = new SolidColorBrush(Color.Parse("#40808080")),
            BorderThickness = new Thickness(1),
            Child = body,
        };
    }

    /// <summary>
    /// Builds the amber box that names a problem and says what it means.
    /// </summary>
    /// <param name="title">Short heading, such as "Not signed in".</param>
    /// <param name="detail">One sentence of explanation.</param>
    /// <param name="dark">Whether the dark theme is active.</param>
    /// <param name="foreground">Text color.</param>
    private static Control WarningPanel(string title, string detail, bool dark, IBrush foreground)
    {
        Control badge = RingView.CreateWarning(22);
        badge.VerticalAlignment = VerticalAlignment.Top;
        return new Border
        {
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.Parse(dark ? "#3A3220" : "#FFF6DB")),
            BorderBrush = new SolidColorBrush(Color.Parse(dark ? "#7A6420" : "#EBCB6E")),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                Children =
                {
                    badge,
                    new StackPanel
                    {
                        Spacing = 4,
                        Width = CARD_WIDTH - 32 - 24 - 22 - 12 - 2,
                        Children =
                        {
                            new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = foreground },
                            new TextBlock { Text = detail, FontSize = 12, Opacity = 0.85, Foreground = foreground, TextWrapping = TextWrapping.Wrap },
                        },
                    },
                },
            },
        };
    }

    /// <summary>
    /// Builds the tool's sign-in line, such as "claude  then  /login", with a Copy button.
    /// </summary>
    /// <param name="provider">Tool to sign in to.</param>
    /// <param name="dark">Whether the dark theme is active.</param>
    /// <param name="foreground">Text color.</param>
    private Control SignInSteps(UsageProvider provider, bool dark, IBrush foreground)
    {
        var copy = new Button { Content = "Copy", Padding = new Thickness(10, 2), FontSize = 12 };
        copy.Click += async (_, _) =>
        {
            if (Clipboard is not null)
            {
                await Clipboard.SetTextAsync(provider.SignInCommand);
                copy.Content = "Copied";
            }
        };

        var command = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        command.Children.Add(new TextBlock { Text = provider.SignInSteps, FontFamily = new FontFamily("Menlo, Consolas, DejaVu Sans Mono, monospace"), FontSize = 13, Foreground = foreground, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(copy, 1);
        command.Children.Add(copy);

        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = OperatingSystem.IsMacOS() ? "In Terminal, run" : "In a terminal, run", FontSize = 12, Opacity = 0.7, Foreground = foreground },
                new Border
                {
                    Padding = new Thickness(10, 6, 6, 6),
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(Color.Parse(dark ? "#383838" : "#EEEEF1")),
                    Child = command,
                },
            },
        };
    }

    /// <summary>
    /// Builds a footer row: a small note on the left and a button on the right.
    /// </summary>
    /// <param name="note">Text on the left.</param>
    /// <param name="button">Button on the right.</param>
    /// <param name="foreground">Text color.</param>
    private static Control Footer(string note, Button button, IBrush foreground)
    {
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footer.Children.Add(new TextBlock { Text = note, FontSize = 12, Opacity = 0.7, Foreground = foreground, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(button, 1);
        footer.Children.Add(button);
        return footer;
    }

    /// <summary>
    /// Builds a borderless 28 px square button around an icon.
    /// </summary>
    /// <param name="label">Name read by screen readers and shown as a tooltip.</param>
    /// <param name="icon">Icon content.</param>
    private static Button IconButton(string label, Control icon)
    {
        var button = new Button
        {
            Content = icon,
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        return button;
    }

    /// <summary>
    /// Builds a 15 px stroked icon from SVG path data drawn on a 24 x 24 grid.
    /// </summary>
    /// <param name="data">Path data.</param>
    /// <param name="stroke">Line color.</param>
    private static Control Shape(string data, IBrush stroke)
    {
        return new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data),
            Stroke = stroke,
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = 15,
            Height = 15,
            Stretch = Stretch.Uniform,
        };
    }

    /// <summary>
    /// Builds one limit: title, big percentage, bar and reset line.
    /// </summary>
    /// <param name="title">Limit name.</param>
    /// <param name="percent">Usage from 0 to 100.</param>
    /// <param name="reset">Reset line, empty when unknown.</param>
    /// <param name="color">The tool's bar color.</param>
    /// <param name="foreground">Text color.</param>
    private static Control Section(string title, double percent, string reset, string color, IBrush foreground)
    {
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = title, FontSize = 12, Opacity = 0.7, Foreground = foreground },
                new TextBlock
                {
                    Inlines = new Avalonia.Controls.Documents.InlineCollection
                    {
                        new Avalonia.Controls.Documents.Run($"{percent:0}%") { FontSize = 26, FontWeight = FontWeight.SemiBold },
                        new Avalonia.Controls.Documents.Run(" used") { FontSize = 13 },
                    },
                    Foreground = foreground,
                },
                new ProgressBar { Minimum = 0, Maximum = 100, Value = percent, Height = 6, MinHeight = 6, CornerRadius = new CornerRadius(3), Foreground = RingView.AccentFor(percent, color) },
                new TextBlock { Text = reset, FontSize = 12, Opacity = 0.8, Foreground = foreground },
            },
        };
    }

    #endregion
}
