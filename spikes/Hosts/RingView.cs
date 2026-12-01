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
    private const double APPROACHING_PERCENT = 80;
    private const string WARNING_COLOR = "#E0A100";

    #endregion

    #region Methods

    /// <summary>
    /// Returns the state color: clay below 80%, amber from 80% (Approaching state).
    /// </summary>
    /// <param name="percent">Usage from 0 to 100.</param>
    public static IBrush AccentFor(double percent)
    {
        return new SolidColorBrush(Color.Parse(percent >= APPROACHING_PERCENT ? WARNING_COLOR : "#D97757"));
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
        double thickness = Math.Max(2, size / 8);
        accent ??= AccentFor(percent);
        var grid = new Grid { Width = size, Height = size };

        grid.Children.Add(new Ellipse { Stroke = new SolidColorBrush(Color.Parse("#66808080")), StrokeThickness = thickness, Margin = new Thickness(thickness / 2) });
        grid.Children.Add(new Arc
        {
            Stroke = accent,
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            Margin = new Thickness(thickness / 2),
            StartAngle = -90,
            SweepAngle = 360 * Math.Clamp(percent, 0, 100) / 100,
        });

        if (showNumber)
        {
            grid.Children.Add(new TextBlock
            {
                Text = $"{percent:0}",
                FontSize = size * 0.42,
                FontWeight = FontWeight.Bold,
                Foreground = foreground,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        return grid;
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

        // Drawn on a 20 x 20 grid, then scaled to the requested size.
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
