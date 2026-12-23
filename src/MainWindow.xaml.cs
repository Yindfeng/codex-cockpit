using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CodexCockpit;

public partial class MainWindow : Window
{
    private readonly Preferences _prefs;
    private readonly Telemetry _telemetry;
    private readonly CodexRpc _rpc = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _position = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };

    private IReadOnlyList<SessionInfo> _sessions = [];
    private SessionInfo? _session;
    private Reading? _reading;
    private string? _pin;
    private string _mode = "";
    private readonly string _codexHome = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } home ?
        home : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    private long? _limit;
    private bool _configKnown, _configPending, _refreshing, _reread, _quotaPending;
    private Quota? _weekly, _short;
    private DateTimeOffset? _quotaAt;
    private DateTimeOffset _quotaTried = DateTimeOffset.MinValue, _configTried = DateTimeOffset.MinValue;
    private string? _quotaError, _configError;
    private bool _fromAccount, _sessionError;
    private bool _dark;
    private readonly bool _preview;
    private bool Acting => _fillingCommand || _saving || _launchDialog;
    private static Brush Ink(string key) => (Brush)Application.Current.FindResource(key);
    private static Visibility ShowIf(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
    private static string Clean(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";
    private int? Pct => CardModel.Percent(_reading?.Used, _reading?.Window);
    internal MainWindow(string? pin = null, bool preview = false)
    {
        _preview = preview;
        _prefs = preview ? new Preferences() : Preferences.Load();
        _pin = pin;
        _telemetry = new Telemetry(_codexHome);
        ApplyTheme(true);
        InitializeComponent();
        InitialPosition();
        if (!preview)
        {
            _picker = new ModelPicker(open => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!_closed.IsCancellationRequested && _picker?.Open == open)
                    SetPickerOpen(open);
            }));
        }
        _armTimer.Tick += (_, _) => ShowArmTime();
        QuickCompact.IsVisibleChanged += (_, _) =>
        {
            if (!QuickCompact.IsVisible && _armTimer.IsEnabled) { CancelArm(); UpdateCompactButton(); }
        };
        _poll.Tick += (_, _) => { ApplyTheme(false); _ = Refresh(); };
        _position.Tick += (_, _) => _ = Locate();
        _toastTimer.Tick += (_, _) => { Toast.IsOpen = false; _toastTimer.Stop(); };
        SizeChanged += (_, _) => Paint();
        SourceInitialized += (_, _) => MarkToolWindow(this);
        Closing += (_, e) =>
        {
            if (Acting)
            {
                e.Cancel = true;
                Tell("正在等待 Codex 完成操作。可先隐藏状态条。");
            }
        };
        Closed += (_, _) =>
        {
            _picker?.Dispose();
            DisposeTray();
            _closed.Cancel();
            _poll.Stop();
            _position.Stop();
            _toastTimer.Stop();
            CancelArm();
            Flyout.IsOpen = Toast.IsOpen = false;
        };
    }

    internal void Start()
    {
        InitializeTray();
        _position.Start();
        _ = Locate();
    }

    private void ApplyTheme(bool force)
    {
        bool dark = _prefs.Theme == "深色" || _prefs.Theme != "浅色" && NativeDark();
        if (!force && dark == _dark) return;
        _dark = dark;
        Preferences.ApplyTheme(dark);
        if (IsInitialized) Paint();
    }

    internal void Preview(SessionInfo session, Reading sample, bool dark, long? threshold, string? quotaError = null, bool sessionError = false)
    {
        if (!_preview) throw new InvalidOperationException();
        _prefs.Theme = dark ? "深色" : "浅色";
        ApplyTheme(true);
        _sessions = [session];
        _session = session;
        _reading = sample;
        _quotaError = quotaError;
        _sessionError = sessionError;
        _weekly = sample.Weekly;
        _short = sample.Short;
        _quotaAt = sample.At;
        _mode = "窗口会话";
        _limit = threshold;
        _configKnown = true;
        Paint();
    }

    private async Task Refresh()
    {
        if (_preview || !Monitoring || _closed.IsCancellationRequested) return;
        if (_refreshing) { _reread = true; return; }
        _refreshing = true;
        string? pin = _pin, title = _target?.ThreadTitle;
        try
        {
            var result = await Task.Run(() =>
            {
                var list = _telemetry.Sessions();
                var (current, mode) = CardModel.Choose(list, pin, title);
                var sample = current == null ? null : _telemetry.Read(current);
                return (list, current, mode, sample);
            });
            if (_closed.IsCancellationRequested || !Monitoring || pin != _pin || title != _target?.ThreadTitle) return;
            (_sessions, _session, _mode, _reading) = result;
            _sessionError = false;
            var now = DateTimeOffset.UtcNow;
            if (_reading is { At: { } at } r && (r.Weekly != null || r.Short != null) &&
                (_quotaAt == null || at > _quotaAt) && at <= now.AddSeconds(30))
            {
                (_weekly, _short, _quotaAt, _fromAccount) = (r.Weekly, r.Short, at, false);
            }
            if ((now - _quotaTried).TotalMinutes >= 3 &&
                (_quotaAt == null || now - _quotaAt > TimeSpan.FromMinutes(10))) _ = ReadQuota();
            if (!_saving && now - _configTried > TimeSpan.FromMinutes(5)) _ = ReadConfig();
            Paint();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _sessionError = true;
            _session = null;
            _reading = null;
            Paint();
        }
        finally
        {
            _refreshing = false;
            if (_reread) { _reread = false; _ = Refresh(); }
        }
    }

    private async Task ReadQuota(bool show = false)
    {
        if (_quotaPending || _preview) return;
        _quotaPending = true;
        _quotaTried = DateTimeOffset.UtcNow;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            (_weekly, _short) = await _rpc.LimitsAsync(timeout.Token);
            _quotaAt = DateTimeOffset.UtcNow;
            _fromAccount = true;
            _quotaError = null;
            if (show) Tell("已更新账户额度");
        }
        catch (Exception ex)
        {
            _quotaError = ErrorText(ex);
            if (show) Tell("额度刷新失败 · " + _quotaError);
        }
        finally { _quotaPending = false; Paint(); }
    }

    private async Task ReadConfig()
    {
        if (_configPending || _preview || _saving) return;
        _configPending = true;
        _configTried = DateTimeOffset.UtcNow;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            _limit = await _rpc.ReadLimitAsync(timeout.Token);
            _configKnown = true;
            _configError = null;
        }
        catch (Exception ex) { _configError = ErrorText(ex); _configKnown = false; }
        finally
        {
            _configPending = false;
            Paint();
            if (Flyout.IsOpen && _page == "threshold") OpenThreshold(this, new());
            if (Flyout.IsOpen && _page == "windows") OpenWindowMenu(Threshold, new());
        }
    }

    private void Paint()
    {
        if (Band == null) return;
        var r = _reading;
        var pct = Pct;
        double? contextShare = pct.HasValue ? r!.Used!.Value / (double)r.Window!.Value : null;
        double? marker = _configKnown && _limit > 0 && r?.Window > _limit
            ? _limit.Value / (double)r.Window.Value : null;
        Percent.Text = pct.HasValue ? $"{pct}%" : _sessionError ? "异常" : "无数据";
        Used.Text = CardModel.Number(r?.Used) + " /";
        Capacity.Text = CardModel.Number(r?.Window);
        Threshold.ToolTip = $"模型窗口 {Capacity.Text} · 自动压缩阈值（配置） {LimitLabel()}";
        Rail.ToolTip = Threshold.ToolTip;
        bool busy = r?.Compacting == true;
        Percent.Foreground = Ink(pct switch { null => "Dim", >= 80 => "Critical", >= 60 => "Warning", _ => "Accent" });
        Rail.Foreground = Ink(busy ? "Muted" : pct switch { >= 80 => "HotFill", >= 60 => "WarnFill", _ => "Fill" });
        Rail.Set(contextShare);
        System.Windows.Automation.AutomationProperties.SetName(Context, $"上下文 {Percent.Text}，展开用量详情");
        UpdateCompactButton();

        var now = DateTimeOffset.UtcNow;
        var q = _weekly ?? _short;
        bool stale = _quotaAt is null || now - _quotaAt > TimeSpan.FromMinutes(15) || q?.ResetsAt <= now;
        int? share = q == null || q.ResetsAt <= now ? null : CardModel.Rounded(q.UsedPercent);
        UpdateTray(pct, q, share, stale);
        string quotaTitle = q == null ? "额度已用" : Interval(q) + "已用";
        bool wide = !_folded && Width >= CardBounds.FoldBelow;
        QuotaLabel.Text = wide && share.HasValue ? q!.Minutes switch
        {
            10080 => "weekly", var n when n % 60 == 0 => $"{n / 60}h", var n => $"{n}m"
        } : quotaTitle;
        QuotaValue.Text = QuotaText(q, now);
        QuotaValue.Foreground = Ink(stale || !share.HasValue ? "Dim" :
            share switch { >= 90 => "Critical", >= 75 => "Warning", _ => "Quota" });
        QuotaRail.Foreground = Ink(stale ? "Muted" :
            share switch { >= 90 => "HotFill", >= 75 => "WarnFill", _ => "QuotaArc" });
        double? elapsed = share.HasValue && q!.ResetsAt.HasValue ? CardModel.ElapsedShare(q, now) : null;
        QuotaRail.Set(share.HasValue ? q!.UsedPercent / 100 : null, elapsed);
        System.Windows.Automation.AutomationProperties.SetName(Limits, $"{quotaTitle} {QuotaValue.Text}，展开用量详情");

        Countdown.Text = share.HasValue ? CardModel.Countdown(q!.ResetsAt, now)
            .Replace("分钟", "m").Replace('天', 'd').Replace('时', 'h').Replace('分', 'm') : "";
        LayoutStrip(wide);
        if (_page == "overview")
            UpdateOverview(now, contextShare, marker, stale);
    }

    private void LayoutStrip(bool wide)
    {
        double width = Width;
        bool rows = !_folded && width < CardBounds.TwoRowsBelow;
        bool vertical = width < CardBounds.VerticalBelow;
        bool counts = wide && width >= 460 && Rail.Share.HasValue &&
            Used.Text.Length <= 8 && Capacity.Text.Length <= 6;
        double height = CardBounds.HeightFor(width, _folded);
        if (Height != height) Height = height;
        Band.CornerRadius = new CornerRadius(height == 40 ? 12 : 10);
        System.Windows.Documents.TextElement.SetFontSize(Strip, height == 40 ? 14 : 12.5);
        bool foldButton = !_folded && width >= 380;
        Strip.Margin = _folded ? default : wide ? new Thickness(15, 0, foldButton ? 5 : 11, 0) : new Thickness(4, 0, 4, 0);
        ContextSide.Visibility = Limits.Visibility = ShowIf(!_folded);
        Fold.Visibility = ShowIf(foldButton);
        ExpandTab.Visibility = ShowIf(_folded);
        TabValue.Text = Percent.Text;
        TabValue.Foreground = Percent.Foreground;
        System.Windows.Automation.AutomationProperties.SetName(ExpandTab, $"上下文 {Percent.Text}，展开状态条");
        Strip.RowDefinitions[1].Height = rows ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumnSpan(ContextSide, rows ? 3 : 1);
        Grid.SetColumnSpan(Limits, rows ? 3 : 1);
        Grid.SetColumn(Limits, rows ? 0 : 2);
        Grid.SetRow(Limits, rows ? 1 : 0);
        LeftColumn.Width = wide ? GridLength.Auto : new GridLength(46, GridUnitType.Star);
        RightColumn.Width = wide ? GridLength.Auto : new GridLength(54, GridUnitType.Star);
        CenterColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(14);
        ContextSide.HorizontalAlignment = HorizontalAlignment.Center;
        ContextGroup.Orientation = QuotaGroup.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        ContextLabel.Visibility = ShowIf(!counts);
        Percent.Width = counts ? double.NaN : 48;
        Percent.TextAlignment = vertical ? TextAlignment.Center : TextAlignment.Right;
        Used.Visibility = Threshold.Visibility = ShowIf(counts);
        Rail.Visibility = ShowIf(wide && Rail.Share.HasValue);
        // Reserve both margins in the slot. The rail can never grow underneath the button.
        double track = width >= 610 ? 120 : 72;
        TrackSlot.Width = new GridLength(Rail.Visibility == Visibility.Visible ?
            track + Rail.Margin.Left + Rail.Margin.Right : 0);
        QuickCompact.Visibility = Rail.Visibility;
        Grip.Visibility = ShowIf(!_folded && !rows);
        Divider.Visibility = ShowIf(!wide);
        Grip.Cursor = CanDrag ? Cursors.SizeAll : Cursors.Arrow;
        Grip.ToolTip = CanDrag ? "拖动可临时摆放 · 双击对齐输入框" : null;

        bool showQuota = wide && QuotaRail.Share.HasValue;
        QuotaRail.Visibility = ShowIf(showQuota);
        QuotaValue.Margin = showQuota ? new Thickness(6, 0, 0, 0) : default;
        QuotaValue.Width = showQuota ? double.NaN : 48;
        QuotaLabel.MinWidth = vertical || wide ? 0 : 72;
        QuotaLabel.TextWrapping = vertical ? TextWrapping.Wrap : TextWrapping.NoWrap;
        QuotaLabel.TextAlignment = QuotaValue.TextAlignment = vertical ? TextAlignment.Center : TextAlignment.Right;
        Reset.Visibility = ShowIf(showQuota && width >= 550 && Countdown.Text.Length is > 0 and <= 8);
    }

    private static string Interval(Quota q) => q.Minutes == 10080 ? "每周" :
        q.Minutes % 60 == 0 ? $"{q.Minutes / 60} 小时" : $"{q.Minutes} 分";

    private string QuotaText(Quota? q, DateTimeOffset now)
    {
        if (q != null) return q.ResetsAt <= now ? "待刷新" : $"{CardModel.Rounded(q.UsedPercent)}%";
        return QuotaFailure ?? "无数据";
    }

    // A missing sample or a generic account error alone does not establish an offline connection.
    private string? QuotaFailure => _quotaError switch
    {
        null => null,
        var error when error.Contains("离线") || error.Contains("连接中断") ||
            error.Contains("offline", StringComparison.OrdinalIgnoreCase) => "离线",
        _ => "异常"
    };
    private string LimitLabel() => !_configKnown ? (_configPending ? "读取中" : "未知") :
        _limit != null ? CardModel.Number(_limit) : "自动";
    private string QuotaSource() => _quotaAt is null ? "未取得额度数据" :
        $"{(_fromAccount ? "Codex 账户" : "会话记录")} · {_quotaAt.Value.LocalDateTime:MM-dd HH:mm:ss}";
    private static string ErrorText(Exception ex) => ex is OperationCanceledException or TimeoutException ?
        "请求超时，请稍后重试。" : Clean(ex.Message.Replace('\n', ' ').Replace('\r', ' '), 165);

    private void Tell(string message, double seconds = 4.5)
    {
        if (_closed.IsCancellationRequested || !IsVisible || !Monitoring) return;
        Flyout.IsOpen = false;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        Notice.Text = message;
        Toast.IsOpen = true;
        _toastTimer.Start();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Flyout.IsOpen = Toast.IsOpen = false;
        e.Handled = true;
    }
}
