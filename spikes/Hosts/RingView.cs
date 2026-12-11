using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Hosts;

/// <summary>
/// Builds the session ring used by the pill and renders it into tray icon bitmaps.
/// </summary>
public static class RingView
{
    #region Constants

    public const int ICON_PX = 32;
    public const double APPROACHING_PERCENT = 80;
    private const string WARNING_COLOR = "#E0A100";
    private const double FIGURE_SCALE = 0.72;
    private const double FIGURE_WIDE_SCALE = 0.5;
    private const double FIGURE_BAR_HEIGHT = 3;
    public const string CLAUDE_COLOR = "#D97757";
    public const string CODEX_COLOR = "#7B6CF6";

    #endregion

    #region Methods

    /// <summary>
    /// Returns the state color: the tool's own color below 80%, amber from 80% (Approaching state).
    /// </summary>
    /// <param name="percent">Usage from 0 to 100.</param>
    /// <param name="color">The tool's color, such as Claude's clay.</param>
    public static IBrush AccentFor(double percent, string color = CLAUDE_COLOR)
    {
        return new SolidColorBrush(Color.Parse(percent >= APPROACHING_PERCENT ? WARNING_COLOR : color));
    }

    /// <summary>
    /// Creates a ring control showing the session percentage.
    /// </summary>
    /// <param name="size">Diameter in device-independent pixels.</param>
    /// <param name="percent">Session usage from 0 to 100.</param>
    /// <param name="showNumber">Whether to draw the number inside the ring.</param>
    /// <param name="foreground">Color for the number.</param>
    /// <param name="accent">Arc color; null picks it from the percentage. The macOS menu bar passes black for a template icon.</param>
    public static Control Create(double size, double percent, bool showNumber, IBrush foreground, IBrush? accent = null)
    {
        // The numbered ring is the tray icon: Windows shrinks it to 16–24 px, so it needs a heavier ring to match
        // the solid icons beside it.
        double thickness = showNumber ? size / 6 : Math.Max(2, size / 8);
        accent ??= AccentFor(percent);
        var grid = new Grid { Width = size, Height = size };

        // Shapes already keep their stroke inside their bounds; the pill's extra inset is its look, the tray icon fills its slot.
        double inset = showNumber ? 0 : thickness / 2;

        // ClearType leaves colored fringes when text is drawn onto a transparent bitmap.
        RenderOptions.SetTextRenderingMode(grid, TextRenderingMode.Antialias);
        grid.Children.Add(new Ellipse { Stroke = new SolidColorBrush(Color.Parse(showNumber ? "#A0808080" : "#66808080")), StrokeThickness = thickness, Margin = new Thickness(inset) });
        grid.Children.Add(new Arc
        {
            Stroke = accent,
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            Margin = new Thickness(inset),
            StartAngle = -90,
            SweepAngle = 360 * Math.Clamp(percent, 0, 100) / 100,
        });

        if (showNumber)
        {
            string number = $"{percent:0}";
            grid.Children.Add(new TextBlock
            {
                Text = number,
                FontSize = size * (number.Length > 2 ? 0.34 : 0.48),
                FontWeight = FontWeight.Bold,
                Foreground = foreground,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        return grid;
    }

    /// <summary>
    /// Creates the app's own icon, a ring split between Claude's and Codex's colors, for when the figures are shown
    /// elsewhere.
    /// </summary>
    public static Control CreateAppIcon()
    {
        double thickness = ICON_PX / 6.0;
        Arc Half(double start, string color) => new()
        {
            Stroke = new SolidColorBrush(Color.Parse(color)),
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StartAngle = start,
            SweepAngle = 140,
        };

        return new Grid { Width = ICON_PX, Height = ICON_PX, Children = { Half(-70, CLAUDE_COLOR), Half(110, CODEX_COLOR) } };
    }

    /// <summary>
    /// Creates the warning badge shown when the user must act, such as signing in: an amber triangle with "!".
    /// </summary>
    /// <param name="size">Width and height in device-independent pixels.</param>
    /// <param name="mono">One color for an outlined badge (macOS template icon); null for the filled amber badge.</param>
    public static Control CreateWarning(double size, IBrush? mono = null)
    {
        IBrush mark = mono ?? new SolidColorBrush(Color.Parse("#1D1D1F"));
        var triangle = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M10 2.5 L18 17 L2 17 Z"),
            Stroke = mono ?? new SolidColorBrush(Color.Parse(WARNING_COLOR)),
            Fill = mono is null ? new SolidColorBrush(Color.Parse(WARNING_COLOR)) : null,
            StrokeThickness = mono is null ? 1.5 : 2,
            StrokeJoin = PenLineJoin.Round,
        };

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = new Canvas
            {
                Width = 20,
                Height = 20,
                Children =
                {
                    triangle,
                    new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M10 8 L10 12"), Stroke = mark, StrokeThickness = 2, StrokeLineCap = PenLineCap.Round },
                    new Ellipse { Width = 2.2, Height = 2.2, Fill = mark, [Canvas.LeftProperty] = 8.9, [Canvas.TopProperty] = 13.4 },
                },
            },
        };
    }

    /// <summary>
    /// Builds the macOS menu bar icon: the figure big enough to read, over a thin bar for the fraction. Avalonia gives
    /// a status item a square slot and scales the icon to fit it, so a figure inside the ring comes out too small to
    /// read, and there is no room beside the ring to write it out.
    /// </summary>
    /// <param name="size">Side of the square, in pixels.</param>
    /// <param name="percent">The figure to show.</param>
    /// <param name="foreground">Brush for the figure; black for a template icon.</param>
    /// <param name="accent">Brush for the filled part of the bar.</param>
    public static Control CreateFigure(double size, double percent, IBrush foreground, IBrush? accent = null)
    {
        accent ??= AccentFor(percent);
        string number = $"{percent:0}";
        var grid = new Grid { Width = size, Height = size };

        // ClearType leaves colored fringes when text is drawn onto a transparent bitmap.
        RenderOptions.SetTextRenderingMode(grid, TextRenderingMode.Antialias);
        grid.Children.Add(new TextBlock
        {
            Text = number,
            FontSize = size * (number.Length > 2 ? FIGURE_WIDE_SCALE : FIGURE_SCALE),
            FontWeight = FontWeight.Bold,
            Foreground = foreground,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        });

        grid.Children.Add(new Rectangle
        {
            Height = FIGURE_BAR_HEIGHT,
            Fill = new SolidColorBrush(Color.Parse("#66808080")),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Bottom,
        });

        grid.Children.Add(new Rectangle
        {
            Height = FIGURE_BAR_HEIGHT,
            Width = size * Math.Clamp(percent, 0, 100) / 100,
            Fill = accent,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
        });

        return grid;
    }

    /// <summary>
    /// Renders a ring or badge built at ICON_PX into a tray icon.
    /// </summary>
    /// <param name="ring">Control from Create or CreateWarning.</param>
    public static WindowIcon RenderIcon(Control ring)
    {
        ring.Measure(new Size(ICON_PX, ICON_PX));
        ring.Arrange(new Rect(0, 0, ICON_PX, ICON_PX));

        using var bitmap = new RenderTargetBitmap(new PixelSize(ICON_PX, ICON_PX));
        bitmap.Render(ring);
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        stream.Position = 0;
        return new WindowIcon(stream);
    }

    #endregion
}
