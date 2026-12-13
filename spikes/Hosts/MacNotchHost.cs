using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Hosts;

/// <summary>
/// The notch of a built-in display, in AppKit's screen coordinates: points, with the origin at the bottom left of the
/// primary screen. Everything in <see cref="MacNotchHost"/> stays in those coordinates, so no flipping is needed.
/// </summary>
/// <param name="Left">Left edge of the notch.</param>
/// <param name="Width">Width of the notch.</param>
/// <param name="Bottom">Bottom edge of the notch, where the widget hangs from.</param>
/// <param name="Height">Height of the notch, from its bottom edge to the top of the screen.</param>
/// <param name="ScreenLeft">Left edge of the screen holding the notch.</param>
/// <param name="ScreenWidth">Width of that screen.</param>
public readonly record struct NotchGeometry(double Left, double Width, double Bottom, double Height, double ScreenLeft, double ScreenWidth)
{
    /// <summary>
    /// Middle of the notch, which the widget is centred on.
    /// </summary>
    public double CentreX => Left + (Width / 2);
}

/// <summary>
/// Hangs the usage widget from the notch of a MacBook's built-in display: a hairline at rest, a panel while the
/// pointer is in the notch. The window sits at the status-bar level, above the menu bar, where Avalonia will not put
/// a window on its own, so its frame is set through AppKit directly.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacNotchHost
{
    #region Constants

    /// <summary>
    /// Height of the resting hairline. Anything above the notch's bottom edge is hidden behind the camera housing.
    /// </summary>
    public const double REST_HEIGHT = 8;

    private const double SIDE_MARGIN = 8;
    private const long STATUS_WINDOW_LEVEL = 25;

    // CanJoinAllSpaces | Stationary | IgnoresCycle: stays put, shows on every space, never in Cmd-Tab's window cycle.
    private const long COLLECTION_BEHAVIOR = 1 | 16 | 64;

    private static readonly TimeSpan POLL_INTERVAL = TimeSpan.FromMilliseconds(120);

    /// <summary>
    /// How long the pointer must rest in the notch before the panel opens, so sweeping past it does nothing.
    /// </summary>
    private static readonly TimeSpan HOVER_DWELL = TimeSpan.FromMilliseconds(180);

    /// <summary>
    /// How long the panel stays after the pointer leaves, so crossing a gap doesn't close it.
    /// </summary>
    private static readonly TimeSpan LEAVE_DELAY = TimeSpan.FromMilliseconds(280);

    /// <summary>
    /// How long an unprompted glance stays open before collapsing again.
    /// </summary>
    private static readonly TimeSpan GLANCE_DURATION = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// How far outside the panel the pointer may stray before it counts as having left.
    /// </summary>
    private const double LEAVE_MARGIN = 12;

    /// <summary>
    /// How far below the notch counts as being on the gauge. Wider than the gauge itself, which is only a few
    /// pixels tall and would be a cruel thing to ask anyone to hit.
    /// </summary>
    private const double LINE_REACH = 26;

    /// <summary>
    /// How long the pointer must be on the gauge before the panel opens.
    /// </summary>
    private static readonly TimeSpan LINE_DWELL = TimeSpan.FromMilliseconds(140);

    #endregion

    #region Variables

    private readonly Window _Window;
    private readonly Panel _Root = new();
    private readonly DispatcherTimer _Poll = new() { Interval = POLL_INTERVAL };

    private NotchGeometry _Notch;
    private Control? _Hairline;
    private Control? _PanelContent;
    private Stage _Stage;
    private DateTime? _InNotchSince;
    private DateTime? _OnLineSince;
    private DateTime? _LeftAt;
    private DateTime _GlanceUntil = DateTime.MinValue;
    private IntPtr _NsWindow;
    private NSRect _Applied;
    private int _Ticks;

    #endregion

    #region Constructors

    /// <summary>
    /// Creates the host for a borderless window that will hang from the notch.
    /// </summary>
    /// <param name="window">Window to place; its content is replaced by this host.</param>
    /// <param name="notch">Geometry from <see cref="Measure"/>.</param>
    public MacNotchHost(Window window, NotchGeometry notch)
    {
        _Window = window;
        _Notch = notch;
        _Window.Content = _Root;
    }

    #endregion

    #region Properties

    /// <summary>
    /// How much of the widget is showing.
    /// </summary>
    private enum Stage
    {
        /// <summary>Nothing drawn; the notch is left as it is.</summary>
        Hidden,

        /// <summary>The gauge hangs under the notch.</summary>
        Gauge,

        /// <summary>The panel is down.</summary>
        Panel,
    }

    /// <summary>
    /// True while the panel is open, whether from the pointer or from a glance.
    /// </summary>
    public bool IsExpanded => _Stage == Stage.Panel;

    /// <summary>
    /// True to keep the gauge under the notch at all times, instead of bringing it out only once the pointer
    /// reaches the notch.
    /// </summary>
    public bool AlwaysShowGauge { get; set; }

    /// <summary>
    /// What the widget falls back to once the pointer leaves.
    /// </summary>
    private Stage Resting => AlwaysShowGauge ? Stage.Gauge : Stage.Hidden;

    /// <summary>
    /// Holds the panel open regardless of where the pointer is, while something the panel owns is up, such as its
    /// menu. The menu sits outside the panel, so without this the panel would fold up underneath it.
    /// </summary>
    public bool KeepOpen { get; set; }

    /// <summary>
    /// Raised when the panel opens or closes, so the content can be rebuilt for the new state.
    /// </summary>
    public event EventHandler? ExpandedChanged;

    #endregion

    #region Methods

    /// <summary>
    /// Measures the notch of the first built-in display that has one, or returns null when no screen does. Only
    /// Apple silicon Macs have a notch, and only they return a struct the same way through objc_msgSend, so other
    /// architectures are left alone.
    /// </summary>
    public static NotchGeometry? Measure()
    {
        if (!OperatingSystem.IsMacOS() || (RuntimeInformation.OSArchitecture != Architecture.Arm64))
        {
            return null;
        }

        try
        {
            NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
            IntPtr screens = Send(GetClass("NSScreen"), Sel("screens"));
            long count = SendCount(screens, Sel("count")).ToInt64();

            for (long i = 0; i < count; i++)
            {
                IntPtr screen = SendIndex(screens, Sel("objectAtIndex:"), new IntPtr(i));
                NSEdgeInsets safe = SendInsets(screen, Sel("safeAreaInsets"));
                if (safe.Top <= 0)
                {
                    continue;
                }

                NSRect frame = SendRect(screen, Sel("frame"));
                NSRect left = SendRect(screen, Sel("auxiliaryTopLeftArea"));
                NSRect right = SendRect(screen, Sel("auxiliaryTopRightArea"));
                double notchLeft = left.Origin.X + left.Size.Width;
                double notchRight = right.Origin.X;
                if (notchRight <= notchLeft)
                {
                    continue;
                }

                return new NotchGeometry(notchLeft, notchRight - notchLeft, frame.Origin.Y + frame.Size.Height - safe.Top, safe.Top, frame.Origin.X, frame.Size.Width);
            }
        }
        catch (Exception ex) when ((ex is DllNotFoundException) || (ex is EntryPointNotFoundException))
        {
            // An AppKit without these calls; the status icon still works.
        }

        return null;
    }

    /// <summary>
    /// Shows the window under the notch and starts following the pointer.
    /// </summary>
    public void Start()
    {
        _Window.ShowActivated = false;
        _Window.SystemDecorations = SystemDecorations.None;
        _Window.CanResize = false;
        _Window.ShowInTaskbar = false;
        _Window.SizeToContent = SizeToContent.Manual;
        _Window.Width = _Notch.Width;
        _Window.Height = REST_HEIGHT;
        _Window.Show();

        IPlatformHandle? handle = _Window.TryGetPlatformHandle();
        if (handle is null)
        {
            return;
        }

        _NsWindow = handle.HandleDescriptor == "NSView" ? Send(handle.Handle, Sel("window")) : handle.Handle;
        SendLong(_NsWindow, Sel("setLevel:"), STATUS_WINDOW_LEVEL);
        SendLong(_NsWindow, Sel("setCollectionBehavior:"), COLLECTION_BEHAVIOR);
        SendBool(_NsWindow, Sel("setHasShadow:"), false);
        SetClickThrough(true);
        ApplyFrame();

        // Avalonia pulls the window back into the work area whenever it resizes it; put it back at once.
        _Window.PositionChanged += (_, _) => ApplyFrame();
        _Window.PropertyChanged += (_, e) =>
        {
            if (e.Property == TopLevel.ClientSizeProperty)
            {
                ApplyFrame();
            }
        };

        _Poll.Tick += (_, _) => Follow();
        _Poll.Start();
    }

    /// <summary>
    /// Replaces what the widget draws. The hairline shows at rest and the panel while open; both are measured here,
    /// so the window is only ever as big as what it draws.
    /// </summary>
    /// <param name="hairline">The gauge drawn flush under the notch.</param>
    /// <param name="panel">The panel shown once the pointer reaches the gauge.</param>
    public void SetContent(Control hairline, Control panel)
    {
        _Hairline = hairline;
        _PanelContent = panel;
        _Root.Children.Clear();
        _Root.Children.Add(hairline);
        _Root.Children.Add(panel);
        hairline.IsVisible = _Stage == Stage.Gauge;
        panel.IsVisible = _Stage == Stage.Panel;
        ApplyFrame();
    }

    /// <summary>
    /// Opens the panel on its own for a moment, for something worth noticing such as a limit passing 80%. Does
    /// nothing while the panel is already open.
    /// </summary>
    public void Glance()
    {
        _GlanceUntil = DateTime.UtcNow + GLANCE_DURATION;
        SetStage(Stage.Panel);
    }

    /// <summary>
    /// Hides or shows the whole widget, used while a full-screen app is in front.
    /// </summary>
    /// <param name="visible">True to draw it.</param>
    public void SetVisible(bool visible)
    {
        if (_Window.IsVisible != visible)
        {
            _Window.IsVisible = visible;
        }
    }

    /// <summary>
    /// Walks the widget through its stages as the pointer arrives and leaves: the notch brings out the gauge, the
    /// gauge brings down the panel, and leaving all of them folds it away again.
    /// </summary>
    private void Follow()
    {
        // The menu bar going away means a full-screen app, a game or a presentation; the widget gets out of the way
        // with it. Checked about once a second rather than on every tick.
        if ((++_Ticks % 8) == 0)
        {
            SetVisible(IsMenuBarVisible());
        }

        if (!_Window.IsVisible)
        {
            return;
        }

        if ((_Stage == Stage.Hidden) && AlwaysShowGauge)
        {
            SetStage(Stage.Gauge);
        }

        if ((_Stage == Stage.Panel) && KeepOpen)
        {
            _LeftAt = null;
            return;
        }

        DateTime now = DateTime.UtcNow;
        NSPoint mouse = MouseLocation();
        bool onNotch = NotchZone().Contains(mouse);
        bool onGauge = GaugeZone().Contains(mouse);

        if (_Stage == Stage.Panel)
        {
            // The notch and the gauge count as still being here. Leaving them out is what made the panel flicker:
            // the panel hangs below the notch, so a pointer parked on the notch itself read as having left.
            if (onNotch || onGauge || Grown(_Applied, LEAVE_MARGIN).Contains(mouse))
            {
                _LeftAt = null;
                return;
            }

            // A glance holds the panel open on its own until its moment is up, even with the pointer elsewhere.
            if (now < _GlanceUntil)
            {
                return;
            }

            _LeftAt ??= now;
            if ((now - _LeftAt.Value) >= LEAVE_DELAY)
            {
                SetStage(Resting);
            }

            return;
        }

        if (_Stage == Stage.Gauge)
        {
            if (onGauge)
            {
                _LeftAt = null;
                _OnLineSince ??= now;
                if ((now - _OnLineSince.Value) >= LINE_DWELL)
                {
                    SetStage(Stage.Panel);
                }

                return;
            }

            _OnLineSince = null;
            if (onNotch || (Resting == Stage.Gauge))
            {
                _LeftAt = null;
                return;
            }

            _LeftAt ??= now;
            if ((now - _LeftAt.Value) >= LEAVE_DELAY)
            {
                SetStage(Stage.Hidden);
            }

            return;
        }

        // Nothing showing: only the notch itself brings the gauge out, so walking the pointer up to the menu bar
        // passes through the gauge's strip without opening anything.
        if (!onNotch)
        {
            _InNotchSince = null;
            return;
        }

        _InNotchSince ??= now;
        if ((now - _InNotchSince.Value) >= HOVER_DWELL)
        {
            SetStage(Stage.Gauge);
        }
    }

    /// <summary>
    /// Moves to a stage, showing what belongs to it and resizing the window to match.
    /// </summary>
    /// <param name="stage">Stage to move to.</param>
    private void SetStage(Stage stage)
    {
        if (_Stage == stage)
        {
            return;
        }

        _Stage = stage;
        _LeftAt = null;
        _InNotchSince = null;
        _OnLineSince = null;
        if (stage != Stage.Panel)
        {
            _GlanceUntil = DateTime.MinValue;
        }

        if (_Hairline is not null)
        {
            _Hairline.IsVisible = stage == Stage.Gauge;
        }

        if (_PanelContent is not null)
        {
            _PanelContent.IsVisible = stage == Stage.Panel;
        }

        // Nothing but the open panel takes a click, so the gauge never gets in the way of what is under it.
        SetClickThrough(stage != Stage.Panel);
        ApplyFrame();
        ExpandedChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Sizes and places the window under the notch: the width of the notch at rest, the width of the panel when open,
    /// centred on the notch and kept on screen.
    /// </summary>
    private void ApplyFrame()
    {
        if (_NsWindow == IntPtr.Zero)
        {
            return;
        }

        double width = _Notch.Width;

        // Hidden, there is nothing to be seen, so the window shrinks to nothing.
        double height = _Stage == Stage.Hidden ? 1 : REST_HEIGHT;
        if ((_Stage == Stage.Panel) && (_PanelContent is not null))
        {
            _PanelContent.Measure(Size.Infinity);
            Size desired = _PanelContent.DesiredSize;
            width = Math.Max(_Notch.Width, Math.Ceiling(desired.Width));
            height = Math.Max(REST_HEIGHT, Math.Ceiling(desired.Height));
        }

        double left = Math.Clamp(
            _Notch.CentreX - (width / 2),
            _Notch.ScreenLeft + SIDE_MARGIN,
            _Notch.ScreenLeft + _Notch.ScreenWidth - width - SIDE_MARGIN);

        var target = new NSRect
        {
            Origin = new NSPoint { X = Math.Round(left), Y = Math.Round(_Notch.Bottom - height) },
            Size = new NSSize { Width = width, Height = height },
        };

        if (target.Equals(_Applied))
        {
            return;
        }

        _Applied = target;
        if ((_Window.Width != width) || (_Window.Height != height))
        {
            _Window.Width = width;
            _Window.Height = height;
        }

        SendRectBool(_NsWindow, Sel("setFrame:display:"), target, true);
    }

    /// <summary>
    /// Lets clicks pass straight through the window, or stop at it.
    /// </summary>
    /// <param name="through">True to ignore the pointer entirely.</param>
    private void SetClickThrough(bool through)
    {
        if (_NsWindow != IntPtr.Zero)
        {
            SendBool(_NsWindow, Sel("setIgnoresMouseEvents:"), through);
        }
    }

    /// <summary>
    /// The notch itself, which brings out the gauge.
    /// </summary>
    private NSRect NotchZone()
    {
        return new NSRect
        {
            Origin = new NSPoint { X = _Notch.Left, Y = _Notch.Bottom },
            Size = new NSSize { Width = _Notch.Width, Height = _Notch.Height },
        };
    }

    /// <summary>
    /// The strip just under the notch where the gauge hangs, which brings down the panel.
    /// </summary>
    private NSRect GaugeZone()
    {
        return new NSRect
        {
            Origin = new NSPoint { X = _Notch.Left, Y = _Notch.Bottom - LINE_REACH },
            Size = new NSSize { Width = _Notch.Width, Height = LINE_REACH },
        };
    }

    /// <summary>
    /// Lifts every window this app owns to the status level. A menu opened from the panel is a window of its own,
    /// which Avalonia leaves at the ordinary level, so it would otherwise open behind whatever the panel hangs over.
    /// </summary>
    public static void RaiseOwnWindows()
    {
        try
        {
            IntPtr app = Send(GetClass("NSApplication"), Sel("sharedApplication"));
            IntPtr windows = Send(app, Sel("windows"));
            long count = SendCount(windows, Sel("count")).ToInt64();
            for (long i = 0; i < count; i++)
            {
                SendLong(SendIndex(windows, Sel("objectAtIndex:"), new IntPtr(i)), Sel("setLevel:"), STATUS_WINDOW_LEVEL);
            }
        }
        catch (Exception ex) when ((ex is DllNotFoundException) || (ex is EntryPointNotFoundException))
        {
            // The menu still opens, just possibly behind something.
        }
    }

    /// <summary>
    /// True while the menu bar is on screen. A full-screen app hides it, and the widget hides with it.
    /// </summary>
    private static bool IsMenuBarVisible()
    {
        try
        {
            IntPtr screens = Send(GetClass("NSScreen"), Sel("screens"));
            long count = SendCount(screens, Sel("count")).ToInt64();
            for (long i = 0; i < count; i++)
            {
                IntPtr screen = SendIndex(screens, Sel("objectAtIndex:"), new IntPtr(i));
                if (SendInsets(screen, Sel("safeAreaInsets")).Top <= 0)
                {
                    continue;
                }

                NSRect frame = SendRect(screen, Sel("frame"));
                NSRect visible = SendRect(screen, Sel("visibleFrame"));
                return ((frame.Origin.Y + frame.Size.Height) - (visible.Origin.Y + visible.Size.Height)) > 1;
            }
        }
        catch (Exception ex) when ((ex is DllNotFoundException) || (ex is EntryPointNotFoundException))
        {
            // Keep drawing rather than disappear for good.
        }

        return true;
    }

    /// <summary>
    /// A rectangle widened on every side.
    /// </summary>
    /// <param name="rect">Rectangle to grow.</param>
    /// <param name="by">Points to add on each side.</param>
    private static NSRect Grown(NSRect rect, double by)
    {
        return new NSRect
        {
            Origin = new NSPoint { X = rect.Origin.X - by, Y = rect.Origin.Y - by },
            Size = new NSSize { Width = rect.Size.Width + (by * 2), Height = rect.Size.Height + (by * 2) },
        };
    }

    #endregion

    #region Native

    private const string OBJC = "/usr/lib/libobjc.A.dylib";

    [StructLayout(LayoutKind.Sequential)]
    private struct NSPoint
    {
        public double X;
        public double Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSSize
    {
        public double Width;
        public double Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSRect
    {
        public NSPoint Origin;
        public NSSize Size;

        /// <summary>
        /// True when a point falls inside this rectangle.
        /// </summary>
        /// <param name="point">Point in the same coordinates.</param>
        public bool Contains(NSPoint point)
        {
            return (point.X >= Origin.X) && (point.X <= (Origin.X + Size.Width))
                && (point.Y >= Origin.Y) && (point.Y <= (Origin.Y + Size.Height));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSEdgeInsets
    {
        public double Top;
        public double Left;
        public double Bottom;
        public double Right;
    }

    /// <summary>
    /// The pointer's position in screen coordinates, which needs no permission to read.
    /// </summary>
    private static NSPoint MouseLocation()
    {
        return SendPoint(GetClass("NSEvent"), Sel("mouseLocation"));
    }

    [DllImport(OBJC, EntryPoint = "objc_getClass", CharSet = CharSet.Ansi)]
    private static extern IntPtr GetClass(string name);

    [DllImport(OBJC, EntryPoint = "sel_registerName", CharSet = CharSet.Ansi)]
    private static extern IntPtr Sel(string name);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr self, IntPtr op);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendCount(IntPtr self, IntPtr op);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendIndex(IntPtr self, IntPtr op, IntPtr index);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern NSRect SendRect(IntPtr self, IntPtr op);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern NSPoint SendPoint(IntPtr self, IntPtr op);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern NSEdgeInsets SendInsets(IntPtr self, IntPtr op);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void SendLong(IntPtr self, IntPtr op, long value);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void SendBool(IntPtr self, IntPtr op, [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void SendRectBool(IntPtr self, IntPtr op, NSRect frame, [MarshalAs(UnmanagedType.I1)] bool display);

    #endregion
}
