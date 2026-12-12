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
    private bool _locating, _dragging, _seen;
    private long _showUntil;
    private int _misses;

    private void InitialPosition()
    {
        var screen = SystemParameters.WorkArea;
        Width = Math.Clamp(_prefs.Width, MinWidth, Math.Max(MinWidth, Math.Min(1080, screen.Width - 20)));
        Left = screen.Left + (screen.Width - Width) / 2;
        Top = Math.Max(screen.Top, screen.Bottom - 185);
        if (!_prefs.Follow && _prefs.Left + Width >= SystemParameters.VirtualScreenLeft + 60 &&
            _prefs.Top >= SystemParameters.VirtualScreenTop &&
            _prefs.Left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60 &&
            _prefs.Top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height)
        {
            Left = _prefs.Left;
            Top = _prefs.Top;
        }
        Topmost = _prefs.AlwaysOnTop;
    }

    internal void Reveal(string? thread)
    {
        if (thread != null && !Acting)
        {
            _pin = thread;
            Disarm();
            _ = Refresh();
        }
        if (_tray != null) _tray.Visible = true;
        if (!IsVisible) Show();
        WindowState = WindowState.Normal;
        Opacity = 1;
        IsHitTestVisible = true;
        _showUntil = Environment.TickCount64 + 4000;
        Activate();
        _ = Locate();
    }

    private async Task Locate()
    {
        if (_locating || _preview || _closed.IsCancellationRequested || WindowState == WindowState.Minimized ||
            _dragging || Flyout.IsOpen) return;
        _locating = true;
        try
        {
            var focused = GetForegroundWindow();
            if (_seen && _target != null && _prefs.Follow && !_prefs.AlwaysOnTop &&
                !IsActive && focused != _target.Handle && Environment.TickCount64 >= _showUntil &&
                (!IsHitTestVisible || !IsVisible) && Environment.TickCount64 - _backgroundCheck < 4500) return;
            _backgroundCheck = Environment.TickCount64;
            var host = await Task.Run(Anchor.Locate);
            if (_closed.IsCancellationRequested || _dragging || Flyout.IsOpen || WindowState == WindowState.Minimized) return;
            // Avoid jumping to a guessed position during a transient inaccessible frame.
            if (_target?.Composer != null && host?.Composer == null && _misses++ < 2) return;
            if (host?.Composer != null) _misses = 0;
            bool changed = host?.ThreadTitle != _target?.ThreadTitle;
            _target = host;
            if (host != null) _seen = true;
            if (changed && _pin == null)
            {
                Disarm();
                _ = Refresh();
            }

            if (!IsVisible) return;
            var handle = new WindowInteropHelper(this).Handle;
            var active = GetForegroundWindow();
            bool foreground = host?.Handle == active || active == handle || IsActive;
            bool visible = foreground || _prefs.AlwaysOnTop || !_prefs.Follow || !_seen ||
                Environment.TickCount64 < _showUntil;
            if (IsHitTestVisible != visible) IsHitTestVisible = visible;
            if (Opacity != (visible ? 1 : 0)) Opacity = visible ? 1 : 0;
            bool top = _prefs.AlwaysOnTop || (visible && host != null && foreground);
            if (top != Topmost) Topmost = top;
            if (!_prefs.Follow || host == null || !visible) return;

            double scale = Math.Clamp(GetDpiForWindow(host.Handle) / 96d, 1, 5);
            var rect = host.Window;
            var input = host.Composer;
            double match = input?.Width / scale ?? Math.Min(760, rect.Width / scale - 32);
            double w = Math.Clamp(Math.Round(match), MinWidth, 1090);
            double cx = input?.Left + input?.Width / 2 ?? rect.Left + rect.Width / 2;
            double y = input?.Top - (Height + 7) * scale ?? rect.Bottom - 182 * scale;
            int px = (int)Math.Round(Math.Clamp(cx - w * scale / 2, rect.Left, Math.Max(rect.Left, rect.Right - w * scale)));
            int py = (int)Math.Round(Math.Max(rect.Top + 10 * scale, y));
            var origin = PointToScreen(new Point());
            if (Math.Abs(Width - w) > .4) Width = w;
            if (Math.Abs(origin.X - px) > 1 || Math.Abs(origin.Y - py) > 1)
                SetWindowPos(handle, IntPtr.Zero, px, py, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }
        catch (Exception ex) when (ex is InvalidOperationException or AggregateException or ExternalException)
        {
            // Desktop may be closing or refreshing its accessibility tree.
        }
        finally { _locating = false; }
    }

    private long _backgroundCheck;
    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        if (_preview || e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2) { Follow(); return; }
        _dragging = true;
        double x = Left, y = Top;
        try { DragMove(); }
        catch (InvalidOperationException) { }
        finally { _dragging = false; }
        if (Math.Abs(Left - x) < 2 && Math.Abs(Top - y) < 2) return;
        Detach();
    }

    private void Detach()
    {
        _prefs.Follow = false;
        (_prefs.Left, _prefs.Top, _prefs.Width) = (Left, Top, Width);
        _prefs.Save();
    }

    private void Follow()
    {
        _prefs.Follow = true;
        _prefs.Save();
        _ = Locate();
        if (_target == null) Tell("等待可见的 Codex 窗口");
    }
}
