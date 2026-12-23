using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace CodexCockpit;

public partial class MainWindow
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);

    private DockTarget? _target;
    private DragContext? _dragContext;
    private bool _folded, _narrow, _autoFolded;
    private double _expandedWidth;
    internal bool CanDrag => !_prefs.PositionLocked && !_folded;
    private readonly ModelPicker? _picker;
    private bool _pickerOpen, _questionOpen;
    private bool _locating, _dragging, _hideBar, _hideTray;
    private long _showUntil, _nextProbe, _lastMeasured;
    private double _measuredScale = 1;
    private DockTarget? _frame;
    private HostState _host = HostState.Closed;
    private readonly HostLifetime _lifetime = new(Environment.TickCount64);
    private bool Monitoring => _host == HostState.Visible && !_hideTray;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int key, out int value, int size);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeBounds rect);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBounds { public int Left, Top, Right, Bottom; }

    private bool NativeDark()
    {
        var handle = _frame?.Handle ?? IntPtr.Zero;
        if (handle != IntPtr.Zero && (DwmGetWindowAttribute(handle, 20, out int dark, 4) == 0 ||
                                      DwmGetWindowAttribute(handle, 19, out dark, 4) == 0)) return dark != 0;
        return Preferences.SystemDark();
    }

    internal string Status()
    {
        var handle = new WindowInteropHelper(this).Handle;
        NativeBounds box = default;
        if (handle != IntPtr.Zero) GetWindowRect(handle, out box);
        var input = _target?.Composer;
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            version = App.ProductVersion, host = _host.ToString(), tray = TrayVisible, bar = IsVisible && Opacity > 0,
            taskbar = ShowInTaskbar, theme = _dark ? "dark" : "light", mode = _prefs.Theme,
            follows = _dragContext == null, locked = _prefs.PositionLocked, folded = _folded,
            withCodex = CodexLaunch.Enabled, telemetry = _reading?.Used.HasValue == true,
            questionOpen = _questionOpen, autoFolded = _autoFolded,
            pickerDetected = _picker?.Attached == true, pickerOpen = _pickerOpen,
            foreground = _frame?.Handle == GetForegroundWindow(), scale = _measuredScale,
            barRect = new[] { box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top },
            inputRect = input is { } c ? new[] { c.Left, c.Top, c.Width, c.Height } : null
        });
    }

    private void InitialPosition()
    {
        var screen = SystemParameters.WorkArea;
        Width = Math.Clamp(CardBounds.FullWidth, MinWidth, Math.Max(MinWidth, Math.Min(1080, screen.Width - 20)));
        Left = screen.Left + (screen.Width - Width) / 2;
        Top = Math.Max(screen.Top, screen.Bottom - 185);
        Topmost = _prefs.AlwaysOnTop;
    }

    internal void Reveal(string? thread)
    {
        if (thread != null && !Acting) _pin = thread;
        _hideTray = _hideBar = false;
        _showUntil = Environment.TickCount64 + 3500;
        if (_preview) { Observe(_host, true); return; }
        _nextProbe = 0;
        _ = Locate();
        _ = Refresh();
    }

    internal void SetPickerOpen(bool open)
    {
        if (_pickerOpen == open || !Monitoring) return;
        _pickerOpen = open;
        if (open)
        {
            if (IsVisible) Conceal();
            return;
        }
        // Let the usual focus, manual hide and layout rules decide whether to show again.
        if (_preview) Observe(_host, true);
        else { _nextProbe = 0; _ = Locate(); }
    }

    internal void SetQuestionOpen(bool open)
    {
        if (_questionOpen == open || !Monitoring) return;
        _questionOpen = open;
        if (open)
        {
            Flyout.IsOpen = Toast.IsOpen = false;
            if (IsVisible) Conceal();
        }
        else if (_preview) Observe(_host, true);
    }

    private void ClearPicker()
    {
        _picker?.Track(null);
        _pickerOpen = false;
    }

    // A user can hide the bar until the next Codex launch. Minimizing never
    // converts that choice into a permanent preference.
    internal void Observe(HostState state, bool foreground)
    {
        bool transition = state != _host;
        _host = state;
        bool present = state == HostState.Visible;
        if (!present)
        {
            if (state == HostState.Closed && transition)
            {
                _hideTray = _hideBar = false;
                _pin = null;
                _reading = null;
                _session = null;
                _sessions = [];
                _weekly = _short = null;
                _quotaAt = null;
                _quotaError = null;
                _sessionError = false;
            }
            _questionOpen = false;
            _frame = _target = null;
            _showUntil = _nextProbe = _lastMeasured = 0;
        }
        bool tray = present && !_hideTray;
        _position.Interval = TimeSpan.FromMilliseconds(present && (foreground || _prefs.AlwaysOnTop) && tray
            ? 120 : present ? 420 : _lifetime.NextCheck(Environment.TickCount64));
        if (!tray)
        {
            ClearPicker();
            _poll.Stop();
            _trayPanel?.Close();
            Flyout.IsOpen = Toast.IsOpen = false;
        }
        if (_tray != null && _tray.Visible != tray) _tray.Visible = tray;
        if (tray && !_poll.IsEnabled)
        {
            ApplyTheme(false);
            _poll.Start();
            _ = Refresh();
        }
        bool show = tray && !_hideBar && !_pickerOpen && !_questionOpen &&
            (foreground || _prefs.AlwaysOnTop || Environment.TickCount64 < _showUntil);
        if (!show)
        {
            if (IsVisible) Conceal();
            return;
        }
        if (!IsVisible)
        {
            Opacity = _preview ? 1 : 0;
            Topmost = true;
            Show();
            Paint();
        }
    }

    private async Task Locate()
    {
        if (_preview || _closed.IsCancellationRequested) return;
        var (state, frame) = Anchor.Snapshot();
        bool changedFrame = frame?.Window != _frame?.Window || frame?.Handle != _frame?.Handle;
        if (frame?.Handle != _frame?.Handle) { ClearPicker(); _questionOpen = false; }
        if (changedFrame && Flyout.IsOpen) Flyout.IsOpen = false;
        _frame = frame;
        var active = GetForegroundWindow();
        bool foreground = frame != null && (active == frame.Handle || IsActive || Flyout.IsOpen || _trayPanel?.IsActive == true);
        bool exit = _lifetime.ShouldExit(state, Environment.TickCount64,
            Acting || _dragging || ComponentDispatcher.IsThreadModal);
        Observe(state, foreground);
        if (exit) { Close(); return; }
        if (frame == null || !Monitoring || _dragging) return;
        double scale = Math.Clamp(GetDpiForWindow(frame.Handle) / 96d, 1, 5);
        if (changedFrame) { _nextProbe = 0; ApplyTheme(false); }
        CheckDragContext(frame, scale);
        if (IsVisible && !Flyout.IsOpen) Align(frame, scale);
        if (_locating || Environment.TickCount64 < _nextProbe) return;
        _locating = true;
        _nextProbe = Environment.TickCount64 + (foreground ? 290 : 2200);
        try
        {
            var host = await Task.Run(Anchor.Locate);
            if (host == null || !Monitoring || _closed.IsCancellationRequested || _dragging ||
                _frame?.Handle != host.Handle || _frame.Window != host.Window) return;
            // An unavailable probe does not mean the card has closed.
            if (host.Composer != null) SetQuestionOpen(host.QuestionOpen);
            if (Flyout.IsOpen) return;
            if (host.Composer == null && _target?.Handle == host.Handle && Environment.TickCount64 - _lastMeasured < 850)
                return;
            // Keep a valid selector across short layout stalls, including the opening animation.
            if (host.ComposerControls != null) _picker?.Track(host.ComposerControls);
            else if (Environment.TickCount64 - _lastMeasured > 2500 && !_pickerOpen) ClearPicker();
            bool changed = host.ThreadTitle != _target?.ThreadTitle;
            _target = host;
            if (host.Composer != null)
            {
                _measuredScale = scale;
                _lastMeasured = Environment.TickCount64;
            }
            if (changed && _pin == null) _ = Refresh();
            CheckDragContext(host, scale);
            if (IsVisible && !Flyout.IsOpen) Align(host, scale);
        }
        catch (Exception ex) when (ex is InvalidOperationException or AggregateException or ExternalException)
        {
            // The native window can disappear during an accessibility query.
        }
        finally { _locating = false; }
    }

    // Check even while hidden, so a later reveal never reuses a different chat's screen position.
    internal void CheckDragContext(DockTarget frame, double scale)
    {
        if (_dragContext?.ShouldRedock(frame, scale) != true) return;
        _dragContext = null;
        Paint();
    }

    private void Align(DockTarget frame, double scale)
    {
        if (_dragContext != null) { Opacity = 1; return; }
        var editor = _target?.Handle == frame.Handle && _target.Window == frame.Window ? _target.Composer : null;
        if (editor == null && _target?.Handle == frame.Handle && Environment.TickCount64 - _lastMeasured < 850)
            editor = CardBounds.Project(_target, frame.Window, scale, _measuredScale);
        if (editor == null && (_target == null || _target.Handle != frame.Handle))
        {
            Opacity = 0; // Wait for the first measurement instead of flashing at an old position.
            return;
        }
        if (editor is { } measured) AdaptToWidth(measured.Width / scale);
        var desired = CardBounds.Fit(frame.Window, editor, scale, _folded);
        if (desired.Width == 0) { Opacity = 0; return; }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        double width = desired.Width / scale;
        if (Math.Abs(Width - width) > .1) { Width = width; Paint(); }
        if (!GetWindowRect(hwnd, out var actual) || actual.Left != desired.X || actual.Top != desired.Y ||
            actual.Right - actual.Left != desired.Width || actual.Bottom - actual.Top != desired.Height)
            SetWindowPos(hwnd, IntPtr.Zero, desired.X, desired.Y, desired.Width, desired.Height, 0x0004 | 0x0010);
        if (Opacity != 1) Opacity = 1;
    }

    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        if (_preview || e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
        if (!CanDrag) return;
        if (e.ClickCount == 2) { Follow(); return; }
        _dragging = true;
        double x = Left, y = Top;
        try { DragMove(); }
        catch (InvalidOperationException) { }
        finally { _dragging = false; }
        if (Math.Abs(Left - x) < 2 && Math.Abs(Top - y) < 2) return;
        if ((_target ?? _frame) is { } host) Detach(host, Math.Clamp(GetDpiForWindow(host.Handle) / 96d, 1, 5));
    }

    // A drag is temporary. Never save a screen rectangle for some future conversation.
    internal void Detach(DockTarget host, double scale)
    {
        if (!CanDrag) return;
        _dragContext = new DragContext(host, scale);
        Paint();
    }

    private void Follow()
    {
        Flyout.IsOpen = false;
        _dragContext = null;
        Paint();
        _nextProbe = 0;
        _ = Locate();
    }

    // Use the composer width, never the width of the little tab itself. Manual choices
    // survive polling and take precedence until the next width transition.
    internal void AdaptToWidth(double available)
    {
        // A small dead band keeps changes of one or two physical pixels from toggling the mode.
        bool narrow = available < CardBounds.FoldBelow + (_narrow ? 12 : 0);
        if (_folded) _expandedWidth = available;
        if (_narrow == narrow) return;
        _narrow = narrow;
        if (narrow && !_folded)
        {
            _expandedWidth = available;
            _autoFolded = _folded = true;
        }
        else if (!narrow && _autoFolded) _autoFolded = _folded = false;
        else return;
        Toast.IsOpen = false;
        Width = Math.Max(MinWidth, _folded ? Math.Min(available, CardBounds.TabWidth) : available);
        Paint();
    }

    private void FoldClick(object sender, RoutedEventArgs e) => ToggleFold();

    internal void ToggleFold()
    {
        _autoFolded = false;
        Flyout.IsOpen = Toast.IsOpen = false;
        if (!_folded) _expandedWidth = Width;
        _folded = !_folded;
        Width = _folded ? Math.Min(Width, CardBounds.TabWidth) : Math.Max(MinWidth, _expandedWidth);
        Follow();
    }

    internal void TogglePositionLock()
    {
        Flyout.IsOpen = false;
        _prefs.PositionLocked = !_prefs.PositionLocked;
        if (!_preview) _prefs.Save();
        Paint();
    }
}
