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
        if (selected)
        {
            var check = Label("✓", "Accent", 14, true);
            check.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(check, Dock.Right);
            content.Children.Add(check);
        }
        if (detail != null)
        {
            var tail = Label(detail, "Dim", 12);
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

    private void PreparePage(string page, int width)
    {
        _page = page;
        Toast.IsOpen = false;
        Body.Children.Clear();
        Sheet.Width = width;
        Sheet.Padding = page == "windows" ? new Thickness(4) : new Thickness(12, 10, 12, 10);
        Overview.Visibility = ShowIf(page == "overview");
        Body.Visibility = ShowIf(page != "overview");
        PageScroll.MaxHeight = Math.Max(120, SystemParameters.WorkArea.Height * .8 - 30);
        PageScroll.ScrollToTop();
        // Keep direct strip actions near the clicked control. Subpages keep the same anchor.
        if (!Flyout.IsOpen) _popupAnchor = null;
        Flyout.HorizontalOffset = PopupOffset(width);
    }

    private FrameworkElement? _popupAnchor;

    private double PopupOffset(double width)
    {
        if (_page == "windows" && _popupAnchor == Threshold)
            return Math.Max(0, Threshold.TranslatePoint(new Point(Threshold.ActualWidth, 0), Band).X - width);
        if (_popupAnchor == null || Band.ActualWidth <= width) return Band.ActualWidth - width;
        var center = _popupAnchor.TranslatePoint(new Point(_popupAnchor.ActualWidth / 2, 0), Band);
        return Math.Clamp(center.X - width / 2, 0, Band.ActualWidth - width);
    }

    private void CloseSheet(object sender, RoutedEventArgs e) => Flyout.IsOpen = false;

    private void OpenOverview(object sender, RoutedEventArgs e)
    {
        _inputHint = null;
        PreparePage("overview", 356);
        Paint();
        Present(sender);
    }

    private void RefreshLimits(object sender, RoutedEventArgs e)
    {
        Flyout.IsOpen = false;
        _ = ReadQuota(true);
    }

    private void UpdateOverview(DateTimeOffset now, double? share, double? marker, bool stale)
    {
        string state = _inputHint ?? (_sessionError ? "读取异常" : _session == null ? "等待会话" :
            _reading?.Compacting == true ? "压缩中" : _reading?.Busy == true ? "运行中" : "");
        string detail = share == null ? state :
            $"{CardModel.Number(_reading!.Used)} / {CardModel.Number(_reading.Window)} tokens" +
            (state.Length == 0 ? "" : "  ·  " + state);
        ContextDetail.Update("上下文", Percent.Text, detail, share, marker);
        ContextDetail.ToolTip = $"自动压缩阈值（配置） {LimitLabel()}";
        UpdatePeriod(WeekDetail, _weekly, "每周已用", now);
        UpdatePeriod(ShortDetail, _short, "短周期已用", now);
        RefreshQuota.Content = _quotaPending ? "刷新中" : "刷新额度";
        RefreshQuota.IsEnabled = !_quotaPending;
        QuotaState.Text = QuotaFailure == "离线" ? "离线，暂时无法刷新额度" :
            QuotaFailure != null ? "额度刷新异常，请稍后重试" :
            stale && (_weekly != null || _short != null) ? "额度数据较早，请刷新" : "";
        QuotaState.ToolTip = _quotaError;
        QuotaState.Visibility = ShowIf(QuotaState.Text.Length > 0);
    }

    private void UpdatePeriod(UsageRow row, Quota? q, string fallback, DateTimeOffset now)
    {
        bool expired = q?.ResetsAt <= now;
        string reset = q?.ResetsAt is not { } end ? q == null ? "" : "暂无重置时间" :
            expired ? "已到重置时间" : $"{end.LocalDateTime:MM-dd HH:mm} 重置  ·  还有 {CardModel.Countdown(end, now)}";
        row.Update(q == null ? fallback : Interval(q) + "已用", QuotaText(q, now), reset,
            q == null || expired ? null : q.UsedPercent / 100);
    }

    private void Start(string page, string heading, int width = 310)
    {
        PreparePage(page, width);
        var header = new DockPanel { Margin = new Thickness(8, 0, 0, 6) };
        var close = new Button { Content = "×", FontSize = 17, Foreground = Ink("Dim"),
            Padding = new Thickness(8, 0, 8, 2), ToolTip = "关闭 · Esc" };
        close.Click += CloseSheet;
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(Label(heading, "Text", 15, true));
        Body.Children.Add(header);
    }
    private void Present(object? sender = null)
    {
        if (sender == Context || sender == Threshold || sender == Limits)
        {
            _popupAnchor = (FrameworkElement)sender;
            Flyout.HorizontalOffset = PopupOffset(Sheet.Width);
        }
        if (_preview && !IsVisible) return;
        Flyout.IsOpen = true;
        if (_page == "overview")
        {
            RefreshQuota.Focus();
            return;
        }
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
        Start("options", "设置", 306);
        Row("切换会话", () => OpenSessions(this, new()), "›");
        Row("自动压缩阈值", () => OpenThreshold(this, new()), LimitLabel() + "   ›");
        Row("额度来源与周期", () => OpenLimits(this, new()), "›");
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
            Start("theme", "外观", 214);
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
        Start("sessions", "会话上下文", 364);
        if (_session != null)
        {
            var window = _reading?.Window;
            var used = _reading?.Used;
            string count = used.HasValue && window.HasValue ?
                $"{used:N0} / {window:N0} tokens · 剩余 {Math.Max(0, window.Value - used.Value):N0}" : "等待模型返回用量";
            Note(count);
            Note($"{_reading?.Model ?? _session.Model}  ·  {_session.Id[^Math.Min(8, _session.Id.Length)..]}  ·  " +
                 (_reading?.At is DateTimeOffset at ? at.LocalDateTime.ToString("MM-dd HH:mm:ss") : "暂无记录"));
            if (_mode == "最近活动") Note("暂时无法唯一匹配窗口标题。可从下方固定会话。");
        }
        else if (_pin != null) Note("固定的会话不可用。可恢复自动跟随或重新选择。");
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
        Present(sender);
    }

    private void SelectSession(string? id)
    {
        if (Acting) return;
        Flyout.IsOpen = false;
        _pin = id;
        _ = Refresh();
    }

    private void OpenLimits(object sender, RoutedEventArgs e)
    {
        Start("quota", "额度来源与周期", 310);
        var now = DateTimeOffset.UtcNow;
        foreach (var q in new[] { _weekly, _short }.OfType<Quota>())
        {
            string amount = q.ResetsAt <= now ? "待刷新" : $"已用 {CardModel.Rounded(q.UsedPercent)}%";
            Note($"{Interval(q)}   ·   {amount}", "Text");
            if (q.ResetsAt is { } reset)
                Note($"重置时间   {reset.LocalDateTime:yyyy-MM-dd HH:mm}\n周期已过 {CardModel.Rounded(100 * CardModel.ElapsedShare(q, now))}%");
        }
        if (_weekly == null) Note("Codex 暂未返回每周额度。");
        Line();
        Note(QuotaSource());
        if (_quotaError != null) Note($"{QuotaFailure} · {_quotaError}");
        Row(_quotaPending ? "正在刷新…" : "刷新账户用量", () => RefreshLimits(this, new()), enabled: !_quotaPending);
        Present();
    }

    private void OpenWindowMenu(object sender, RoutedEventArgs e)
    {
        PreparePage("windows", 146);
        foreach (var n in CardModel.Presets(_reading?.Window))
            Row(CardModel.Number(n), () => ConfirmThreshold(n), selected: _configKnown && _limit == n,
                enabled: !Acting && !_configPending && _configKnown && _limit != n);
        Row("自动", () => ConfirmThreshold(null), selected: _configKnown && _limit == null,
            enabled: !Acting && !_configPending && _configKnown && _limit != null);
        Line();
        Row("阈值设置", () => OpenThreshold(this, new()), "›");
        Present(sender);
    }

    private void OpenThreshold(object sender, RoutedEventArgs e)
    {
        Start("threshold", "自动压缩阈值", 293);
        Note($"模型窗口 {CardModel.Number(_reading?.Window)}  ·  配置值 {LimitLabel()}");
        if (_configError != null) Note(_configError);
        if (_configKnown)
        {
            Row("自动", () => ConfirmThreshold(null), "使用模型默认值", _limit == null, !Acting && _limit != null);
            var choices = CardModel.Presets(_reading?.Window);
            foreach (var n in choices)
                Row(CardModel.Number(n), () => ConfirmThreshold(n),
                    $"窗口的 {CardModel.Percent(n, _reading?.Window)}%", _limit == n, !Acting && n != _limit);
            if (choices.Count == 0) Note("等待会话上报模型窗口后显示可选阈值。");
            Line();
            Note("竖线表示配置中保存的阈值。已打开的会话可能仍使用旧值，重新加载后再确认。");
        }
        if (!_configPending) Row("重新读取设置", () =>
        {
            Flyout.IsOpen = false;
            _ = ReadConfig();
            Tell("正在重新读取 Codex 配置");
        }, "↻", enabled: !Acting);
        Present(sender);
    }

    private void ConfirmThreshold(long? value)
    {
        Start("confirm", "更改 Codex 用户配置", 330);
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
            Tell("已保存配置。当前会话可能仍使用旧值。");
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
