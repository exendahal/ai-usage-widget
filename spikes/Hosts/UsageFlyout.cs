using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Hosts;

/// <summary>
/// The card that opens from the pill: session and weekly limits with reset times (design A flyout).
/// Closes on Esc, click-away or a second click on the pill.
/// </summary>
public sealed class UsageFlyout : Window
{
    #region Constants

    private const double CARD_WIDTH = 300;
    private const int GAP_PX = 8;
    private const string SETTINGS_URL = "https://claude.ai/settings/usage";

    #endregion

    #region Variables

    private readonly Func<Task> _Refresh;
    private DateTime _HiddenAt;

    #endregion

    #region Constructors

    /// <summary>
    /// Creates the card, hidden.
    /// </summary>
    /// <param name="refresh">Called by the card's Refresh button.</param>
    public UsageFlyout(Func<Task> refresh)
    {
        _Refresh = refresh;
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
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
    /// <param name="usage">Figures to show.</param>
    /// <param name="updatedAt">When the figures were last read successfully.</param>
    public void Toggle(PixelRect anchor, UsageSnapshot usage, DateTime? updatedAt)
    {
        // The click that closed the card by deactivating it lands here too; don't reopen.
        if (IsVisible || ((DateTime.Now - _HiddenAt) < TimeSpan.FromMilliseconds(300)))
        {
            HideCard();
            return;
        }

        Update(usage, updatedAt);
        Place(anchor);
        Show();
        Activate();
    }

    /// <summary>
    /// Rebuilds the card's content, for example when the figures or the countdown change.
    /// </summary>
    /// <param name="usage">Figures to show.</param>
    /// <param name="updatedAt">When the figures were last read successfully.</param>
    public void Update(UsageSnapshot usage, DateTime? updatedAt)
    {
        Content = Build(usage, updatedAt);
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
    /// Positions the card above the anchor, right-aligned to it and kept fully on screen.
    /// </summary>
    /// <param name="anchor">Screen rectangle of the pill or tray area, in physical pixels.</param>
    private void Place(PixelRect anchor)
    {
        Screen? screen = Screens.ScreenFromPoint(anchor.Center) ?? Screens.Primary;
        if (screen is null)
        {
            return;
        }

        ((Control)Content!).Measure(Size.Infinity);
        Size size = ((Control)Content).DesiredSize;
        int width = (int)(size.Width * screen.Scaling);
        int height = (int)(size.Height * screen.Scaling);
        PixelRect work = screen.WorkingArea;

        int x = Math.Clamp(anchor.Right - width, work.X + GAP_PX, work.Right - width - GAP_PX);
        int y = Math.Min(anchor.Y, work.Bottom) - height - GAP_PX;
        if (y < work.Y)
        {
            // Taskbar at the top: open below the anchor instead.
            y = anchor.Bottom + GAP_PX;
        }

        Position = new PixelPoint(x, y);
    }

    /// <summary>
    /// Builds the card for the current figures.
    /// </summary>
    /// <param name="usage">Figures to show.</param>
    /// <param name="updatedAt">When the figures were last read successfully.</param>
    private Control Build(UsageSnapshot usage, DateTime? updatedAt)
    {
        bool dark = ActualThemeVariant == ThemeVariant.Dark;
        IBrush foreground = dark ? Brushes.White : Brushes.Black;
        var refreshButton = new Button { Content = "Refresh", Padding = new Thickness(10, 4), HorizontalAlignment = HorizontalAlignment.Right };
        var settingsButton = new Button { Content = "Open usage settings", Padding = new Thickness(10, 4), HorizontalAlignment = HorizontalAlignment.Right };
        refreshButton.Click += async (_, _) => await _Refresh();
        settingsButton.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri(SETTINGS_URL));

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new TextBlock { Text = "Claude usage", FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = foreground, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(refreshButton, 1);
        header.Children.Add(refreshButton);

        var body = new StackPanel { Spacing = 16, Children = { header } };

        if (usage.Problem is not null)
        {
            body.Children.Add(new TextBlock { Text = usage.Problem, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = foreground, TextWrapping = TextWrapping.Wrap });
            if (usage.Problem == ClaudeCodeUsageSource.NOT_SIGNED_IN)
            {
                body.Children.Add(new TextBlock { Text = "Open a terminal, run claude, then type /login. Press Refresh when done.", FontSize = 12, Opacity = 0.8, Foreground = foreground, TextWrapping = TextWrapping.Wrap });
            }
        }
        else
        {
            string sessionReset = usage.SessionResetsAt == DateTime.MinValue
                ? ""
                : $"Resets in {App.FormatLeft(usage.SessionResetsAt)} · {usage.SessionResetsAt:t}";
            body.Children.Add(Section("Current session", usage.SessionPercent, sessionReset, foreground));

            if (usage.WeeklyPercent is double weekly)
            {
                string weeklyReset = usage.WeeklyResetsAt is DateTime wr
                    ? $"Resets {wr:ddd} {wr:t} · in {App.FormatLeft(wr)}"
                    : "";
                body.Children.Add(Section("Weekly · all models", weekly, weeklyReset, foreground));
            }
        }

        string updated = updatedAt is DateTime at ? $"Updated {FormatAgo(at)}" : "Not updated yet";
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footer.Children.Add(new TextBlock { Text = updated, FontSize = 12, Opacity = 0.7, Foreground = foreground, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(settingsButton, 1);
        footer.Children.Add(settingsButton);
        body.Children.Add(footer);

        return new Border
        {
            Width = CARD_WIDTH,
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.Parse(dark ? "#2B2B2B" : "#F9F9F9")),
            BorderBrush = new SolidColorBrush(Color.Parse("#40808080")),
            BorderThickness = new Thickness(1),
            Child = body,
        };
    }

    /// <summary>
    /// Builds one limit: title, big percentage, bar and reset line.
    /// </summary>
    /// <param name="title">Limit name.</param>
    /// <param name="percent">Usage from 0 to 100.</param>
    /// <param name="reset">Reset line, empty when unknown.</param>
    /// <param name="foreground">Text color.</param>
    private static Control Section(string title, double percent, string reset, IBrush foreground)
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
                new ProgressBar { Minimum = 0, Maximum = 100, Value = percent, Height = 6, MinHeight = 6, CornerRadius = new CornerRadius(3), Foreground = RingView.AccentFor(percent) },
                new TextBlock { Text = reset, FontSize = 12, Opacity = 0.8, Foreground = foreground },
            },
        };
    }

    /// <summary>
    /// Formats how long ago a time was, such as "just now" or "3 min ago".
    /// </summary>
    /// <param name="at">Past local time.</param>
    private static string FormatAgo(DateTime at)
    {
        int minutes = (int)(DateTime.Now - at).TotalMinutes;
        return minutes < 1 ? "just now" : $"{minutes} min ago";
    }

    #endregion
}
