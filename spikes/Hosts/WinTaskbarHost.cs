using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Win32;

namespace Hosts;

/// <summary>
/// Places the pill window in the empty corner of the Windows 11 taskbar.
/// Run with --parent to make it a child of the taskbar instead of a separate top-most window.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class WinTaskbarHost
{
    #region Constants

    private const uint ABM_GETTASKBARPOS = 5;
    private const int GWL_STYLE = -16;
    private const long WS_CHILD = 0x40000000;
    private const long WS_POPUP = 0x80000000;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const int MARGIN_PX = 8;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;

    #endregion

    #region Variables

    private readonly Window _Pill;
    private readonly bool _ParentToTaskbar;
    private IntPtr _Hwnd;
    private IntPtr _Taskbar;
    private WinEventProc? _OnWinEvent;
    private readonly DispatcherTimer _RaiseTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private DateTime _RaiseUntil;

    #endregion

    #region Constructors

    /// <summary>
    /// Creates the host for a pill window.
    /// </summary>
    /// <param name="pill">Borderless window holding the pill.</param>
    /// <param name="parentToTaskbar">True to reparent into the taskbar window.</param>
    public WinTaskbarHost(Window pill, bool parentToTaskbar)
    {
        _Pill = pill;
        _ParentToTaskbar = parentToTaskbar;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Shows the pill and keeps it positioned.
    /// </summary>
    public void Start()
    {
        _Taskbar = FindWindow("Shell_TrayWnd", null);
        if (!_ParentToTaskbar)
        {
            // Placed before it is first shown, or it flashes at the default window position.
            Update();
        }

        _Pill.Show();
        _Hwnd = _Pill.TryGetPlatformHandle()!.Handle;

        if (_ParentToTaskbar)
        {
            long style = GetWindowLongPtr(_Hwnd, GWL_STYLE).ToInt64();
            SetWindowLongPtr(_Hwnd, GWL_STYLE, new IntPtr((style & ~WS_POPUP) | WS_CHILD));
            SetParent(_Hwnd, _Taskbar);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Update();
        timer.Start();
        Update();

        // When the pill's content changes size, Avalonia keeps the window inside the work area, which lifts it above
        // the taskbar; put it back at once instead of on the next tick.
        _Pill.PositionChanged += (_, _) => Update();
        _Pill.PropertyChanged += (_, e) =>
        {
            if (e.Property == TopLevel.ClientSizeProperty)
            {
                Update();
            }
        };

        if (!_ParentToTaskbar)
        {
            // The taskbar lifts itself above us a moment after focus changes or a window minimizes or restores, so re-raise for a short burst.
            _OnWinEvent = (_, winEvent, _, _, _, _, _) =>
            {
                if (winEvent is EVENT_SYSTEM_FOREGROUND or EVENT_SYSTEM_MINIMIZESTART or EVENT_SYSTEM_MINIMIZEEND)
                {
                    _RaiseUntil = DateTime.UtcNow.AddSeconds(1);
                    _RaiseTimer.Start();
                }
            };
            _RaiseTimer.Tick += (_, _) =>
            {
                RaiseAboveTaskbar();
                if (DateTime.UtcNow > _RaiseUntil)
                {
                    _RaiseTimer.Stop();
                }
            };
            SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, _OnWinEvent, 0, 0, WINEVENT_OUTOFCONTEXT);
        }
    }

    /// <summary>
    /// Puts the pill back above the taskbar, which raises itself when clicked or when windows change state.
    /// </summary>
    private void RaiseAboveTaskbar()
    {
        SetWindowPos(_Hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>
    /// Recomputes the pill position from the taskbar and hides it during full-screen apps.
    /// </summary>
    private void Update()
    {
        var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>() };
        if (SHAppBarMessage(ABM_GETTASKBARPOS, ref data) == UIntPtr.Zero)
        {
            return;
        }

        // Explorer restarted: the taskbar has a new handle.
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        if (_ParentToTaskbar && (taskbar != _Taskbar))
        {
            _Taskbar = taskbar;
            SetParent(_Hwnd, _Taskbar);
        }

        RECT bar = data.rc;
        double scale = _Pill.RenderScaling;
        int width = (int)(_Pill.ClientSize.Width * scale);
        int height = (int)(_Pill.ClientSize.Height * scale);
        int x = IsTaskbarCentered() ? bar.Left + MARGIN_PX : TrayLeft(taskbar, bar) - width - MARGIN_PX;
        int y = bar.Top + ((bar.Bottom - bar.Top - height) / 2);

        if (_ParentToTaskbar)
        {
            SetWindowPos(_Hwnd, HWND_TOP, x - bar.Left, y - bar.Top, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
            return;
        }

        if (_Pill.Position != new PixelPoint(x, y))
        {
            _Pill.Position = new PixelPoint(x, y);
        }

        _Pill.IsVisible = !IsFullScreenAppRunning();
        RaiseAboveTaskbar();
    }

    /// <summary>
    /// Reads the taskbar alignment; Windows 11 defaults to centered when the value is missing.
    /// </summary>
    private static bool IsTaskbarCentered()
    {
        object? value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl", 1);
        return (value as int? ?? 1) != 0;
    }

    /// <summary>
    /// Returns the left edge of the notification area, used when the taskbar is left-aligned.
    /// </summary>
    /// <param name="taskbar">Taskbar window handle.</param>
    /// <param name="bar">Taskbar rectangle, used as a fallback.</param>
    private static int TrayLeft(IntPtr taskbar, RECT bar)
    {
        IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        return (tray != IntPtr.Zero) && GetWindowRect(tray, out RECT rect) ? rect.Left : bar.Right - 300;
    }

    /// <summary>
    /// True when a full-screen app, game or presentation is in front.
    /// </summary>
    private static bool IsFullScreenAppRunning()
    {
        // QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4.
        return (SHQueryUserNotificationState(out int state) == 0) && (state is >= 2 and <= 4);
    }

    #endregion

    #region Native

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    private delegate void WinEventProc(IntPtr hook, uint winEvent, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref APPBARDATA data);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string? windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr SetParent(IntPtr child, IntPtr parent);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    #endregion
}
