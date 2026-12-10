using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Hosts;

/// <summary>
/// What the notch widget draws: a hairline gauge that hangs under the notch at rest, and the panel that drops from it
/// while the pointer is there. Both are always dark, whatever the system theme, because they hang off the black
/// camera housing and should read as part of it.
/// </summary>
public static class NotchView
{
    #region Constants

    private const double PANEL_WIDTH = 288;
    private const double GAUGE_HEIGHT = 3;
    private const double GAUGE_GAP = 8;
    private const string PANEL_BACKGROUND = "#1C1C1E";
    private const string TRACK_COLOR = "#38FFFFFF";
    private const string WARNING_COLOR = "#E0A100";

    private static readonly IBrush TEXT = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush DIM_TEXT = new SolidColorBrush(Color.Parse("#A6FFFFFF"));

    #endregion

    #region Methods

    /// <summary>
    /// Builds the resting hairline: one slim gauge per tool, side by side, spanning the notch.
    /// </summary>
    /// <param name="providers">Tools to show.</param>
    /// <param name="width">Width of the notch, which the hairline fills.</param>
    public static Control CreateHairline(IReadOnlyList<UsageProvider> providers, double width)
    {
        double available = width - (2 * GAUGE_GAP) - ((providers.Count - 1) * GAUGE_GAP);
        double each = Math.Max(12, available / Math.Max(1, providers.Count));

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = GAUGE_GAP,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0),
        };

        foreach (UsageProvider provider in providers)
        {
            row.Children.Add(Gauge(provider, each));
        }

        return new Panel { Background = Brushes.Transparent, Children = { row } };
    }

    /// <summary>
    /// Builds the panel that drops from the notch: each tool's session and weekly figures, or what to do when they
    /// can't be read.
    /// </summary>
    /// <param name="providers">Tools to show.</param>
    /// <param name="options">The panel's menu button, shown in the footer, or null for no menu.</param>
    public static Control CreatePanel(IReadOnlyList<UsageProvider> providers, Control? options)
    {
        var body = new StackPanel { Spacing = 14 };

        foreach (UsageProvider provider in providers)
        {
            if (UsageFlyout.Warning(provider) is (string title, string detail))
            {
                body.Children.Add(new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        Line($"{provider.Name} · {title}", 13, FontWeight.SemiBold, new SolidColorBrush(Color.Parse(WARNING_COLOR))),
                        Wrapped(detail, 11, DIM_TEXT),
                    },
                });

                continue;
            }

            UsageSnapshot usage = provider.Usage;
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            heading.Children.Add(Line(provider.Name, 13, FontWeight.SemiBold, TEXT));
            TextBlock percent = Line($"{usage.SessionPercent:0}%", 13, FontWeight.SemiBold, TEXT);
            Grid.SetColumn(percent, 1);
            heading.Children.Add(percent);

            string session = usage.SessionResetsAt == DateTime.MinValue
                ? UsageFlyout.NO_SESSION
                : $"Session · resets in {App.FormatLeft(usage.SessionResetsAt)}";
            string weekly = usage.WeeklyPercent is double week
                ? $"Week {week:0}%" + (usage.WeeklyResetsAt is DateTime at ? $" · resets in {App.FormatLeft(at)}" : "")
                : "";

            var rows = new StackPanel
            {
                Spacing = 5,
                Children =
                {
                    heading,
                    Bar(usage.SessionPercent, provider.Color, PANEL_WIDTH - 32),
                    Line(session, 11, FontWeight.Normal, DIM_TEXT),
                },
            };

            if (weekly.Length > 0)
            {
                rows.Children.Add(Line(weekly, 11, FontWeight.Normal, DIM_TEXT));
            }

            body.Children.Add(rows);
        }

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footer.Children.Add(Line(UsageFlyout.FormatUpdated(UsageFlyout.LastUpdated(providers)), 10, FontWeight.Normal, DIM_TEXT));
        if (options is not null)
        {
            Grid.SetColumn(options, 1);
            footer.Children.Add(options);
        }

        body.Children.Add(footer);

        return new Border
        {
            Width = PANEL_WIDTH,
            Padding = new Thickness(16, 12, 16, 14),
            Background = new SolidColorBrush(Color.Parse(PANEL_BACKGROUND)),

            // Square at the top so it meets the notch, rounded below so it reads as hanging from it.
            CornerRadius = new CornerRadius(0, 0, 16, 16),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Child = body,
        };
    }

    /// <summary>
    /// Builds one tool's resting gauge: its session usage, or a solid amber bar when it needs attention.
    /// </summary>
    /// <param name="provider">Tool to draw.</param>
    /// <param name="width">Width of the gauge.</param>
    private static Control Gauge(UsageProvider provider, double width)
    {
        if (UsageFlyout.Warning(provider) is not null)
        {
            return new Border
            {
                Width = width,
                Height = GAUGE_HEIGHT,
                CornerRadius = new CornerRadius(GAUGE_HEIGHT / 2),
                Background = new SolidColorBrush(Color.Parse(WARNING_COLOR)),
            };
        }

        return Bar(provider.Usage.SessionPercent, provider.Color, width);
    }

    /// <summary>
    /// Builds a rounded track with the used part filled in.
    /// </summary>
    /// <param name="percent">Usage from 0 to 100.</param>
    /// <param name="color">The tool's colour, below the 80% warning.</param>
    /// <param name="width">Width of the track.</param>
    private static Control Bar(double percent, string color, double width)
    {
        double used = width * Math.Clamp(percent, 0, 100) / 100;
        return new Border
        {
            Width = width,
            Height = GAUGE_HEIGHT,
            CornerRadius = new CornerRadius(GAUGE_HEIGHT / 2),
            Background = new SolidColorBrush(Color.Parse(TRACK_COLOR)),
            Child = new Border
            {
                Width = Math.Max(0, used),
                Height = GAUGE_HEIGHT,
                CornerRadius = new CornerRadius(GAUGE_HEIGHT / 2),
                Background = RingView.AccentFor(percent, color),
                HorizontalAlignment = HorizontalAlignment.Left,
            },
        };
    }

    /// <summary>
    /// Builds one line of text in the panel.
    /// </summary>
    /// <param name="text">What it says.</param>
    /// <param name="size">Font size.</param>
    /// <param name="weight">Font weight.</param>
    /// <param name="brush">Text colour.</param>
    private static TextBlock Line(string text, double size, FontWeight weight, IBrush brush)
    {
        return new TextBlock { Text = text, FontSize = size, FontWeight = weight, Foreground = brush, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>
    /// Builds a line of text that wraps inside the panel.
    /// </summary>
    /// <param name="text">What it says.</param>
    /// <param name="size">Font size.</param>
    /// <param name="brush">Text colour.</param>
    private static TextBlock Wrapped(string text, double size, IBrush brush)
    {
        return new TextBlock { Text = text, FontSize = size, Foreground = brush, TextWrapping = TextWrapping.Wrap, MaxWidth = PANEL_WIDTH - 32 };
    }

    #endregion
}
