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
    private readonly DispatcherTimer _animation = new() { Interval = TimeSpan.FromMilliseconds(65) };
    private readonly DispatcherTimer _position = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };

    private IReadOnlyList<SessionInfo> _sessions = [];
    private SessionInfo? _session;
    private Reading? _reading;
    private string? _pin;
    private string _mode = "";
    private string? _armed;
    private long _until;
    private string? _compacting;
    private long? _limit;
    private bool _configKnown, _configPending, _refreshing, _reread, _quotaPending;
    private Quota? _weekly, _short;
    private DateTimeOffset? _quotaAt;
    private DateTimeOffset _quotaTried = DateTimeOffset.MinValue, _configTried = DateTimeOffset.MinValue;
    private string? _quotaError, _configError;
    private bool _fromAccount;
    private bool _dark;
    private readonly bool _preview;
    private bool Acting => _compacting != null || _saving || _launchDialog;
    private static Brush Ink(string key) => (Brush)Application.Current.FindResource(key);
    private static Visibility ShowIf(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
    private static string Clean(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";
    private int? Pct => CardModel.Percent(_reading?.Used, _reading?.Window);
    private string CurrentName => _session == null ? "未选择会话" : Clean(_session.Title, 50);
    private bool Working => _compacting == _session?.Id && _compacting != null || _reading?.Compacting == true;

    internal MainWindow(string? pin = null, bool preview = false)
    {
        _preview = preview;
        _prefs = preview ? new Preferences() : Preferences.Load();
        _pin = pin;
        _telemetry = new Telemetry(Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } root ?
            root : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"));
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
        _poll.Tick += (_, _) => { ApplyTheme(false); _ = Refresh(); };
        _animation.Tick += (_, _) => DrawKnob();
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
            _animation.Stop();
            _toastTimer.Stop();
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

    internal void Preview(SessionInfo session, Reading sample, bool dark, long? threshold)
    {
        if (!_preview) throw new InvalidOperationException();
        _prefs.Theme = dark ? "深色" : "浅色";
        ApplyTheme(true);
        _sessions = [session];
        _session = session;
        _reading = sample;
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
            if (_session?.Id != result.current?.Id) Disarm();
            (_sessions, _session, _mode, _reading) = result;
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
        }
    }

    private void Paint()
    {
        if (Band == null) return;
        double outer = Math.Round(Width);
        bool foldButton = !_folded && outer >= 90;
        bool alignButton = !_folded && _dragContext != null && outer >= 146;
        // Reserve the tool buttons before picking which measurements still fit.
        double width = outer - (foldButton ? Fold.Width : 0) - (alignButton ? Redock.Width : 0);
        Strip.Margin = _folded ? new Thickness(0) : new Thickness(7, 0, 6, 0);
        ExpandTab.Visibility = ShowIf(_folded);
        Redock.Visibility = ShowIf(alignButton);
        Fold.Visibility = ShowIf(foldButton);
        Context.Visibility = Grip.Visibility = ShowIf(!_folded);
        Grip.Cursor = CanDrag ? Cursors.SizeAll : Cursors.Arrow;
        Grip.ToolTip = CanDrag ? "拖动可临时摆放 · 双击对齐输入框" : "位置已锁定 · 可在更多菜单解锁";
        bool narrow = width < 608;
        bool tiny = width < 492;
        Threshold.Visibility = ShowIf(outer >= 350);
        ProgressGroup.Visibility = ShowIf(width >= 145);
        Limits.Visibility = ShowIf(width >= 255);
        More.Visibility = ShowIf(width >= 94);
        Context.Padding = width < 110 ? new Thickness(0, 4, 0, 4) : new Thickness(7, 4, 4, 4);
        var r = _reading;
        var now = DateTimeOffset.UtcNow;
        var pct = Pct;
        var tone = CardModel.ContextTone(pct);
        var label = _session == null ? (_pin == null ? "等待会话" : "固定会话不可用") :
            (_mode == "已固定" ? "已固定 · " + CurrentName :
             _mode == "窗口会话" ? (_reading?.Busy == true ? "运行中" : "窗口会话") : "最近活动");
        Current.Visibility = ShowIf(outer >= 690);
        SessionLabel.Text = label;
        StatusDot.Fill = Ink(_session == null ? "Dim" : _mode == "最近活动" ? "Amber" : r?.Busy == true ? "Active" : "Iris");
        Context.ToolTip = Current.ToolTip = _session == null ? "选择一个本地 Codex 会话" :
            $"{_mode} · {CurrentName}\n{r?.Model ?? _session.Model}   {r?.Used:N0} / {r?.Window:N0} tokens\n点击查看详情或固定会话";
        Percent.Text = TabValue.Text = pct.HasValue ? $"{pct}%" : "—";
        Percent.Foreground = TabValue.Foreground = Ink(tone);
        Used.Text = CardModel.Number(r?.Used) + " /";
        Used.Visibility = ShowIf(!tiny);
        Capacity.Text = CardModel.Number(r?.Window);
        Threshold.ToolTip = $"模型窗口 {CardModel.Number(r?.Window)} · 自动压缩阈值 {LimitLabel()}\n点击设置 Codex 用户配置";
        // Leave room for both button hit boxes even with a three-digit percentage.
        Rail.Width = width < 255 ? Math.Clamp(width - 134, 11, 88)
            : outer < 350 ? Math.Clamp(width - 214, 25, 84)
            : tiny ? Math.Clamp(width - 283, 16, 48)
            : narrow || (outer >= 690 && width < 665) ? 72 : width < 710 ? 96 : 120;
        ProgressGroup.Margin = new Thickness(narrow ? 6 : 14, 0, 0, 0);
        Rail.ToolTip = Threshold.ToolTip;
        Fill.Width = r?.Used > 0 && r.Window > 0 ? Math.Max(2, Rail.Width * Math.Min(1, r.Used.Value / (double)r.Window.Value)) : 0;
        Fill.Background = Ink(Working ? "Knob" : tone == "Accent" ? "Bar" : tone);
        bool marked = _configKnown && _limit > 0 && r?.Window > 0 && _limit < r.Window;
        Marker.Visibility = ShowIf(marked);
        if (marked)
        {
            double center = Rail.Width * _limit!.Value / r!.Window!.Value;
            // Position from the nearer edge so independent DPI rounding cannot push the
            // marker beyond the track at either end.
            bool fromLeft = center <= Rail.Width / 2;
            double inset = Math.Max(0, Math.Min(center, Rail.Width - center) - Marker.Width / 2);
            Marker.HorizontalAlignment = fromLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            Marker.Margin = fromLeft ? new Thickness(inset, 0, 0, 0) : new Thickness(0, 0, inset, 0);
        }
        DrawKnob();

        var q = _weekly ?? _short;
        bool stale = _quotaAt is null || now - _quotaAt > TimeSpan.FromMinutes(15) || q?.ResetsAt <= now;
        int? share = q == null || q.ResetsAt <= now ? null : CardModel.Rounded(q.UsedPercent);
        UpdateTray(pct, q, share, stale);
        var quotaTone = stale ? "Dim" : CardModel.LimitTone(share);
        QuotaLabel.Text = _weekly != null || q == null ? "每周" : Interval(q);
        QuotaLabel.Visibility = ShowIf(!tiny);
        QuotaValue.Text = share.HasValue ? $"{share}%" : "—";
        QuotaValue.Foreground = Ink(quotaTone);
        Ring.Set(Dial.Face.Weekly, Ink(quotaTone == "Iris" ? "Ring" : quotaTone),
            share.HasValue ? q!.UsedPercent / 100 : 0, q == null ? 0 : CardModel.ElapsedShare(q, now));
        Countdown.Text = CardModel.Countdown(q?.ResetsAt, now);
        Reset.Visibility = ShowIf(!narrow && Countdown.Text.Length > 0);
        Limits.ToolTip = q == null ? "额度暂不可用，点击查看详情" :
            $"外环是已用额度，内环是已过时间\n{QuotaSource()}\n{(stale ? "数据较早，点击刷新" : "点击查看账户额度")}";
    }

    private static string Interval(Quota q) => q.Minutes == 10080 ? "每周" :
        q.Minutes % 60 == 0 ? $"{q.Minutes / 60}小时" : $"{q.Minutes}分";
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
        Disarm();
        DrawKnob();
        e.Handled = true;
    }
}
