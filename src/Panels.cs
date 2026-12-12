using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CodexCockpit;

public partial class MainWindow
{
    private string _page = "";

    private static TextBlock Label(string text, string color = "Dim", double size = 12.5, bool bold = false) => new()
    {
        Text = text, Foreground = Ink(color), FontSize = size, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
    };

    private static Button ButtonRow(string label, Action action, string? detail = null, bool selected = false)
    {
        var content = new DockPanel();
        if (detail != null || selected)
        {
            var tail = Label((detail ?? "") + (selected ? "   ✓" : ""), selected ? "Iris" : "Dim", 12);
            tail.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(tail, Dock.Right);
            content.Children.Add(tail);
        }
        var caption = Label(label, "Text", 13);
        caption.TextWrapping = TextWrapping.NoWrap;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        content.Children.Add(caption);
        var button = new Button
        {
            Content = content, Padding = new Thickness(8, 7, 8, 7),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = selected ? Ink("Subtle") : Brushes.Transparent
        };
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private void Start(string page, FrameworkElement source, string heading, int width = 310)
    {
        _page = page;
        Toast.IsOpen = false;
        Body.Children.Clear();
        Sheet.Width = width;
        Flyout.PlacementTarget = _folded || source.Visibility != Visibility.Visible ? Band : source;
        var header = new DockPanel { Margin = new Thickness(8, 0, 0, 6) };
        var close = new Button { Content = "×", FontSize = 17, Foreground = Ink("Dim"),
            Padding = new Thickness(8, 0, 8, 2), ToolTip = "关闭 · Esc" };
        close.Click += (_, _) => Flyout.IsOpen = false;
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(Label(heading, "Text", 15, true));
        Body.Children.Add(header);
    }
    private void Present()
    {
        Flyout.IsOpen = true;
        if (Body.Children.OfType<Button>().FirstOrDefault(x => x.IsEnabled) is { } focus) focus.Focus();
    }
    private void Note(string text, string color = "Dim")
    {
        var tb = Label(text, color);
        tb.Margin = new Thickness(8, 2, 8, 6);
        tb.LineHeight = 19;
        Body.Children.Add(tb);
    }
    private void Line() => Body.Children.Add(new Border
    {
        Height = 1, Background = Ink("Edge"), Margin = new Thickness(7, 7, 7, 7)
    });

    private Button Row(string label, Action action, string? detail = null, bool selected = false, bool enabled = true)
    {
        var row = ButtonRow(label, action, detail, selected);
        row.IsEnabled = enabled;
        Body.Children.Add(row);
        return row;
    }

    private void OpenOptions(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Start("options", More, "Codex Cockpit", 292);
        Row("切换会话", () => OpenSessions(this, new()), _mode + "   ›");
        Row("自动压缩阈值", () => OpenThreshold(this, new()), LimitLabel() + "   ›");
        Row("账户用量", () => OpenLimits(this, new()), "›");
        Line();
        if (_dragContext != null) Row("一键对齐输入框", Follow, "恢复跟随");
        Row(_folded ? "展开状态条" : "收起为小标签", ToggleFold);
        Row("锁定位置", TogglePositionLock, _prefs.PositionLocked ? "已锁定" : "防止误拖", _prefs.PositionLocked);
        Row("始终置顶", () =>
        {
            Flyout.IsOpen = false;
            _prefs.AlwaysOnTop = !_prefs.AlwaysOnTop;
            _prefs.Save();
            _ = Locate();
        }, null, _prefs.AlwaysOnTop);
        Row("外观", () =>
        {
            Start("theme", More, "外观", 214);
            foreach (var theme in new[] { "跟随 Codex", "浅色", "深色" })
                Row(theme, () =>
                {
                    Flyout.IsOpen = false;
                    _prefs.Theme = theme;
                    _prefs.Save();
                    ApplyTheme(true);
                }, null, theme == _prefs.Theme);
            Present();
        }, _prefs.Theme + "   ›");
        Body.Children.Add(LaunchButton(() => Flyout.IsOpen = false));
        Line();
        Row("隐藏到托盘", HideBar);
        Row("退出程序", () => { Flyout.IsOpen = false; Close(); }, "Alt + F4");
        Present();
    }

    private void OpenSessions(object sender, RoutedEventArgs e)
    {
        Start("sessions", Context, "会话上下文", 364);
        if (_session != null)
        {
            Note($"{_mode} · {CurrentName}", "Text");
            var window = _reading?.Window;
            var used = _reading?.Used;
            string count = used.HasValue && window.HasValue ?
                $"{used:N0} / {window:N0} tokens · 剩余 {Math.Max(0, window.Value - used.Value):N0}" : "等待模型返回用量";
            Note(count);
            Note($"{_reading?.Model ?? _session.Model}  ·  {_session.Id[^Math.Min(8, _session.Id.Length)..]}  ·  " +
                 (_reading?.At is DateTimeOffset at ? at.LocalDateTime.ToString("MM-dd HH:mm:ss") : "暂无记录"));
            if (_mode == "最近活动") Note("暂时无法唯一匹配窗口标题。可从下方固定会话。", "Amber");
        }
        else if (_pin != null) Note("固定的会话不可用。可恢复自动跟随或重新选择。", "Amber");
        else Note("尚未发现本地会话。请在 Codex 发送一条消息后再查看。");
        Line();
        Row("自动跟随", () => SelectSession(null), "窗口标题优先", _pin == null, !Acting);
        var list = new StackPanel();
        foreach (var item in _sessions)
        {
            var row = ButtonRow(item.Title, () => SelectSession(item.Id),
                item.UpdatedUtc.ToLocalTime().ToString("MM-dd HH:mm"), _pin == item.Id);
            row.ToolTip = $"{item.Title}\n{item.Id}";
            row.IsEnabled = !Acting;
            list.Children.Add(row);
        }
        Body.Children.Add(new ScrollViewer
        {
            Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Min(235, SystemParameters.WorkArea.Height * .32), Margin = new Thickness(0, 4, 0, 0)
        });
        Present();
    }

    private void SelectSession(string? id)
    {
        if (Acting) return;
        Flyout.IsOpen = false;
        _pin = id;
        Disarm();
        _ = Refresh();
    }

    private void OpenLimits(object sender, RoutedEventArgs e)
    {
        Start("quota", Limits, "账户用量", 295);
        var now = DateTimeOffset.UtcNow;
        foreach (var q in new[] { _weekly, _short }.OfType<Quota>())
        {
            string amount = q.ResetsAt <= now ? "待刷新" : $"已用 {CardModel.Rounded(q.UsedPercent)}%";
            Note($"{Interval(q)}   ·   {amount}", "Text");
            if (q.ResetsAt is { } reset)
                Note($"重置时间   {reset.LocalDateTime:yyyy-MM-dd HH:mm}\n周期已过 {CardModel.Rounded(100 * CardModel.ElapsedShare(q, now))}%");
        }
        if (_weekly == null) Note("Codex 暂未返回每周额度。");
        if (_weekly != null || _short != null) Note("外环表示已用额度，内环表示周期已过时间。");
        Line();
        Note(QuotaSource());
        if (_quotaError != null) Note(_quotaError, "Amber");
        Row(_quotaPending ? "正在刷新…" : "刷新账户用量", () =>
        {
            Flyout.IsOpen = false;
            _ = ReadQuota(true);
        }, "↻", enabled: !_quotaPending);
        Present();
    }

    private void OpenThreshold(object sender, RoutedEventArgs e)
    {
        Start("threshold", Threshold, "自动压缩阈值", 293);
        Note($"模型窗口 {CardModel.Number(_reading?.Window)}  ·  当前设置 {LimitLabel()}");
        if (_configError != null) Note(_configError, "Amber");
        if (_configKnown)
        {
            Row("自动", () => ConfirmThreshold(null), "使用模型默认值", _limit == null, !Acting && _limit != null);
            var choices = CardModel.Presets(_reading?.Window);
            foreach (var n in choices)
                Row(CardModel.Number(n), () => ConfirmThreshold(n),
                    $"窗口的 {CardModel.Percent(n, _reading?.Window)}%", _limit == n, !Acting && n != _limit);
            if (choices.Count == 0) Note("等待会话上报模型窗口后显示可选阈值。");
            Line();
            Note("此设置会影响其他会话。进度条按模型窗口计算，竖线表示自定义阈值。");
        }
        if (!_configPending) Row("重新读取设置", () =>
        {
            Flyout.IsOpen = false;
            _ = ReadConfig();
            Tell("正在重新读取 Codex 配置");
        }, "↻", enabled: !Acting);
        Present();
    }

    private void ConfirmThreshold(long? value)
    {
        Start("confirm", Threshold, "更改 Codex 用户配置", 330);
        Note($"自动压缩阈值   {LimitLabel()}  →  {(value == null ? "自动" : CardModel.Number(value))}", "Text");
        Note(value == null ? "将从用户 config.toml 移除自定义阈值，恢复模型默认值。" :
            $"将向用户 config.toml 写入 {value:N0} tokens。其他模型也会使用此设置。");
        Note("已打开的会话可能要重新加载才能生效。实际压缩时机取决于 Codex 和模型。");
        Line();
        Row("取消", () => Flyout.IsOpen = false);
        Row("确认更改", () => _ = SaveLimit(value), "↵", enabled: !Acting);
        Present();
    }

    private bool _saving;
    private async System.Threading.Tasks.Task SaveLimit(long? value)
    {
        if (_preview || Acting || _configPending) return;
        _saving = true;
        Tell("正在更新 Codex 配置…");
        try
        {
            await _rpc.WriteLimitAsync(value, _closed.Token);
            _limit = value;
            _configKnown = true;
            _configError = null;
            Tell("已保存。新会话将使用更新后的设置。");
        }
        catch (Exception ex)
        {
            _configKnown = false;
            _configError = ErrorText(ex);
            Tell(_configError, 7);
        }
        finally { _saving = false; Paint(); }
    }
}
