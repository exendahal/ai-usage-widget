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
    public static Control Create(double size, double percent, bool showNumber, IBrush foreground)
    {
        double thickness = Math.Max(2, size / 8);
        IBrush accent = AccentFor(percent);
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
    /// Creates the warning badge shown when the user must act, such as signing in: an amber ring with "!".
    /// </summary>
    /// <param name="size">Diameter in device-independent pixels.</param>
    public static Control CreateWarning(double size)
    {
        double thickness = Math.Max(2, size / 8);
        IBrush amber = new SolidColorBrush(Color.Parse(WARNING_COLOR));
        return new Grid
        {
            Width = size,
            Height = size,
            Children =
            {
                new Ellipse { Stroke = amber, StrokeThickness = thickness, Margin = new Thickness(thickness / 2) },
                new TextBlock
                {
                    Text = "!",
                    FontSize = size * 0.6,
                    FontWeight = FontWeight.Bold,
                    Foreground = amber,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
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
