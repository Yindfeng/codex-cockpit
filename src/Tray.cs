using System;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace CodexCockpit;

internal static class Badge
{
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);

    public static Drawing.Bitmap Draw(int? percent, int size, bool dark = false)
    {
        // Keep the center readable at 16 logical pixels. The outer ring replaces a
        // percent sign, and the system tooltip gives the full label and exact tokens.
        var bitmap = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Drawing.Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(size / 64f, size / 64f);
        Drawing.Color Tone(string key)
        {
            var color = Preferences.ColorFor(key, dark);
            return Drawing.Color.FromArgb(color.R, color.G, color.B);
        }
        using var bg = new Drawing.SolidBrush(Tone("Band"));
        using var track = new Drawing.Pen(Tone("Track"), 5f);
        using var arc = new Drawing.Drawing2D.LinearGradientBrush(new Drawing.Point(0, 0), new Drawing.Point(64, 0),
            Tone("ArcStart"), Tone("Accent"));
        using var line = new Drawing.Pen(arc, 5.5f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.FillEllipse(bg, 0, 0, 64, 64);
        g.DrawEllipse(track, 3.5f, 3.5f, 57, 57);
        if (percent > 0) g.DrawArc(line, 3.5f, 3.5f, 57, 57, -90, Math.Min(100, percent.Value) * 3.6f);
        using var path = new GraphicsPath();
        using var font = new Drawing.FontFamily("Segoe UI");
        string label = percent == null ? "–" : Math.Min(100, percent.Value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        path.AddString(label, font, (int)Drawing.FontStyle.Bold, 38, Drawing.PointF.Empty,
            Drawing.StringFormat.GenericTypographic);
        var box = path.GetBounds();
        float scale = Math.Min((percent == null ? 23 : 41) / box.Width, 28 / box.Height);
        using var transform = new Drawing.Drawing2D.Matrix(scale, 0, 0, scale, 32 - scale * (box.X + box.Width / 2),
            32 - scale * (box.Y + box.Height / 2));
        path.Transform(transform);
        using var ink = new Drawing.SolidBrush(Tone("Text"));
        g.FillPath(ink, path);
        return bitmap;
    }

    public static Drawing.Icon Icon(int? percent, bool dark = false)
    {
        using var bitmap = Draw(percent, 64, dark);
        IntPtr native = bitmap.GetHicon();
        try
        {
            using var temp = Drawing.Icon.FromHandle(native);
            return (Drawing.Icon)temp.Clone();
        }
        finally { DestroyIcon(native); }
    }
}

public partial class MainWindow
{
    private Forms.NotifyIcon? _tray;
    private Drawing.Icon? _icon;
    private int? _badgeValue;
    private bool _badgeDark;
    private Window? _trayPanel;
    private string _trayDetail = "等待读取 Codex 用量";

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    private static void MarkToolWindow(Window window)
    {
        const int GwlExStyle = -20;
        const long ToolWindow = 0x80, AppWindow = 0x40000;
        var hwnd = new WindowInteropHelper(window).Handle;
        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        SetWindowLongPtr(hwnd, GwlExStyle, (IntPtr)((style | ToolWindow) & ~AppWindow));
    }

    private void InitializeTray()
    {
        _icon = Badge.Icon(null, _badgeDark = _dark);
        _tray = new Forms.NotifyIcon { Text = "Codex Cockpit · 正在读取会话", Icon = _icon, Visible = false };
        _tray.MouseUp += (_, e) =>
        {
            if (_closed.IsCancellationRequested) return;
            if (e.Button == Forms.MouseButtons.Left) ToggleBar();
            if (e.Button == Forms.MouseButtons.Right) OpenTrayMenu();
        };
    }

    private void UpdateTray(int? pct, Quota? quota, int? share, bool stale)
    {
        if (_tray != null && (_badgeValue != pct || _badgeDark != _dark))
        {
            _badgeValue = pct;
            var next = Badge.Icon(pct, _badgeDark = _dark);
            _tray.Icon = next;
            _icon?.Dispose();
            _icon = next;
        }
        string context = pct != null ? $"上下文 {pct}%   {CardModel.Number(_reading?.Used)} / {CardModel.Number(_reading?.Window)}" :
            _session == null ? "等待本地 Codex 会话" : "等待上下文数据";
        string weekly = share != null && quota != null
            ? $"{Interval(quota)}已用 {share}%   {CardModel.Countdown(quota.ResetsAt, DateTimeOffset.Now)}" +
                (quota.ResetsAt == null ? "" : "后重置") + (stale ? " · 旧数据" : "")
            : "暂无额度数据";
        _trayDetail = context + "\n" + weekly;
        if (_tray == null) return;
        string text = $"Codex Cockpit\n{_trayDetail}\n单击{(IsVisible && !_folded ? "隐藏" : "显示")}状态条 · 右键菜单";
        text = Clean(text, 125);
        if (_tray.Text != text) _tray.Text = text;
    }

    private void DisposeTray()
    {
        _trayPanel?.Close();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }
        _icon?.Dispose();
        _icon = null;
    }

    private void HideBar()
    {
        _hideBar = true;
        Conceal();
    }

    private void Conceal()
    {
        Flyout.IsOpen = Toast.IsOpen = false;
        Hide();
        Paint();
    }

    internal bool TrayVisible => _tray?.Visible == true;
    internal void ToggleBar()
    {
        _trayPanel?.Close();
        if (_folded)
        {
            ToggleFold();
            Reveal(null);
        }
        else if (IsVisible && Opacity > 0) HideBar();
        else
        {
            Reveal(null);
            Paint();
            _ = Refresh();
        }
    }

    internal Border TrayContent(Action dismiss)
    {
        var panel = new StackPanel();
        var header = Label("Codex Cockpit", "Text", 14, true);
        header.Margin = new Thickness(9, 4, 8, 6);
        panel.Children.Add(header);
        var lines = Label(_trayDetail, "Dim", 12.5);
        lines.LineHeight = 20;
        lines.Margin = new Thickness(9, 0, 8, 7);
        panel.Children.Add(lines);
        panel.Children.Add(new Border { Height = 1, Background = Ink("Edge"), Margin = new Thickness(8, 4, 8, 5) });
        panel.Children.Add(ButtonRow(IsVisible && !_folded ? "隐藏状态条" : "显示状态条", () => { dismiss(); ToggleBar(); }, "单击图标"));
        panel.Children.Add(ButtonRow("本次隐藏图标", () =>
        {
            dismiss();
            _hideTray = true;
            HideBar();
            Observe(_host, false);
        }, "再运行程序恢复"));
        panel.Children.Add(LaunchButton(dismiss));
        panel.Children.Add(ButtonRow("退出", () => { dismiss(); Close(); }));
        return new Border
        {
            CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1),
            BorderBrush = Ink("Edge"), Background = Ink("Surface"), Padding = new Thickness(8),
            Child = panel
        };
    }

    private bool _launchDialog;

    private Button LaunchButton(Action dismiss)
    {
        bool enabled = !_preview && CodexLaunch.Enabled;
        var button = ButtonRow("随 Codex 启动", () =>
        {
            dismiss();
            if (_preview || Acting) return;
            _launchDialog = true;
            try
            {
                CodexLaunch.Set(!enabled);
                string result = enabled ? "已关闭随 Codex 启动" : "下次打开 Codex 时自动启动";
                if (IsVisible) Tell(result);
                else _tray?.ShowBalloonTip(2800, "Codex Cockpit", result, Forms.ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                if (enabled)
                {
                    MessageBox.Show("未能移除 Codex 启动任务。\n" + ErrorText(ex),
                        "Codex Cockpit", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var answer = MessageBox.Show("无法设置随 Codex 启动。\n" + ErrorText(ex) +
                    "\n\n要在桌面创建「Codex + Cockpit」快捷方式吗？以后用它可同时打开两个程序。",
                    "Codex Cockpit", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return;
                try { JointLaunch.CreateShortcut(); }
                catch (Exception error)
                {
                    MessageBox.Show("快捷方式创建失败。\n" + ErrorText(error),
                        "Codex Cockpit", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            finally { _launchDialog = false; }
        }, enabled ? "已开启" : "已关闭", enabled);
        button.ToolTip = "只在打开 Codex 时启动。关闭所有 Codex 窗口后自动退出。";
        return button;
    }

    private void OpenTrayMenu()
    {
        _trayPanel?.Close();
        var cursor = Forms.Cursor.Position;
        var area = Forms.Screen.FromPoint(cursor).WorkingArea;
        var panel = new Window
        {
            Title = "Codex Cockpit · 托盘", WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Background = Brushes.Transparent, AllowsTransparency = true, Topmost = true, Width = 250,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, FontFamily = FontFamily,
            UseLayoutRounding = true, WindowStartupLocation = WindowStartupLocation.Manual,
            Opacity = 0
        };
        _trayPanel = panel;
        panel.Content = TrayContent(panel.Close);
        panel.SourceInitialized += (_, _) => MarkToolWindow(panel);
        panel.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) panel.Close(); };
        panel.Closed += (_, _) => { if (_trayPanel == panel) _trayPanel = null; };
        panel.Show();
        var hwnd = new WindowInteropHelper(panel).Handle;
        void Place()
        {
            var scale = Math.Max(1d, GetDpiForWindow(hwnd) / 96d);
            int w = (int)Math.Ceiling(panel.ActualWidth * scale);
            int h = (int)Math.Ceiling(panel.ActualHeight * scale);
            int x = Math.Clamp(cursor.X - w + 18, area.Left + 5, Math.Max(area.Left + 5, area.Right - w - 5));
            int y = cursor.Y - h - 10 < area.Top ? cursor.Y + 10 : cursor.Y - h - 10;
            y = Math.Clamp(y, area.Top + 5, Math.Max(area.Top + 5, area.Bottom - h - 5));
            SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }
        panel.UpdateLayout();
        Place();
        panel.UpdateLayout();
        Place();
        panel.Opacity = 1;
        SetForegroundWindow(hwnd);
        panel.Activate();
        panel.Deactivated += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (!panel.IsActive && panel.IsVisible && _trayPanel == panel) panel.Close();
        });
    }
}
