using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodexCockpit;

internal static class ProgressSpacingTests
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static Rect Bounds(FrameworkElement part, UIElement root) =>
        new(part.TranslatePoint(new Point(), root), part.RenderSize);

    internal static void Check(MainWindow card, string description)
    {
        var root = card.Band;
        if (card.ExpandTab.Visibility == Visibility.Visible)
        {
            var label = Bounds(card.TabValue, root);
            Require(card.ContextSide.Visibility == Visibility.Collapsed && card.Limits.Visibility == Visibility.Collapsed &&
                card.Fold.Visibility == Visibility.Collapsed && card.TabValue.Text == card.Percent.Text &&
                root.ActualWidth <= CardBounds.TabWidth + 1 && Math.Abs(root.ActualHeight - CardBounds.TabHeight) <= 1 &&
                label.Left >= 0 && label.Right <= root.ActualWidth && label.Top >= 0 && label.Bottom <= root.ActualHeight,
                $"single percentage and caret only: {description}");
            CheckText(card.TabValue, description);
            return;
        }
        var a = Bounds(card.Context, root);
        var b = Bounds(card.Limits, root);
        Require(a.Right <= b.Left || a.Bottom <= b.Top, $"overlap {description}");
        var pieces = new FrameworkElement[] { card.Context, card.Threshold, card.Rail, card.QuickCompact, card.Limits, card.Fold }.Where(x => x.Visibility == Visibility.Visible).ToArray();
        Rect? previous = null;
        foreach (var item in pieces)
        {
            var box = Bounds(item, root);
            Require(box.Left >= -.5 && box.Right <= root.ActualWidth + .5 && box.Width > 0 &&
                (previous is not Rect prev || prev.Right <= box.Left + .5 || prev.Bottom <= box.Top),
                $"{description}: strip overlap or clipping at {item.Name} {box} after {previous}");
            previous = box;
        }
        if (card.QuickCompact.Visibility == Visibility.Visible && card.Rail.Visibility == Visibility.Visible)
            Require(Bounds(card.QuickCompact, root).Left - Bounds(card.Rail, root).Right >= -.5,
                $"{description}: no gap after track");
        foreach (var label in new[] { card.Used, card.Capacity, card.Countdown })
        {
            DependencyObject? parent = label;
            while (parent is UIElement { Visibility: Visibility.Visible } && parent != root)
                parent = VisualTreeHelper.GetParent(parent);
            if (parent == root) CheckText(label, description);
        }
        foreach (var part in new FrameworkElement[] {card.ContextLabel, card.Percent, card.QuotaLabel, card.QuotaValue,
                     card.Rail, card.QuotaRail})
        {
            if (part.Visibility != Visibility.Visible) continue;
            var rect = Bounds(part, root);
            Require(rect.X >= -.5 && rect.Y >= -.5 && rect.Width > 0 && rect.Right <= root.ActualWidth + .5 &&
                rect.Bottom <= root.ActualHeight + .5, $"{description}: {part.Name} outside strip {rect}");
            if (part is TextBlock label)
            {
                var area = part == card.Percent || part == card.ContextLabel ? a : b;
                Require(area.Contains(rect), $"{description}: {part.Name} {rect} outside button {area}");
                CheckText(label, description);
            }
        }
    }

    private static void CheckText(TextBlock label, string description)
    {
        if (label.Text.Length == 0 || label.TextTrimming != TextTrimming.None) return;
        var copy = new TextBlock
        {
            Text = label.Text, FontFamily = label.FontFamily, FontWeight = label.FontWeight,
            FontSize = label.FontSize, TextWrapping = label.TextWrapping, LineHeight = label.LineHeight
        };
        VisualTreeHelper.SetRootDpi(copy, VisualTreeHelper.GetDpi(label));
        TextOptions.SetTextFormattingMode(copy, TextOptions.GetTextFormattingMode(label));
        copy.Measure(new Size(label.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : label.ActualWidth + .5,
            double.PositiveInfinity));
        Require(copy.DesiredSize.Width <= label.ActualWidth + 1 && copy.DesiredSize.Height <= label.ActualHeight + 1,
            $"{description}: {label.Text} needs {copy.DesiredSize} but got {label.RenderSize}");
    }

    private static void CheckPanel(DependencyObject parent, Border sheet, string description)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { Visibility: Visibility.Collapsed }) continue;
            if (child is TextBlock label)
            {
                CheckText(label, description);
                var box = Bounds(label, sheet);
                Require(box.X >= -1 && box.Right <= sheet.ActualWidth + 1 && box.Bottom <= sheet.ActualHeight + 1,
                    $"panel overflow: {description}, {label.Text}, {box}");
            }
            CheckPanel(child, sheet, description);
        }
    }

    private static void Arrange(Border root, double width, double height = double.PositiveInfinity)
    {
        // Detached visuals have no presentation source to propagate a changed child's
        // desired size up through an already measured ContentPresenter.
        static void Remeasure(DependencyObject node)
        {
            if (node is UIElement ui) ui.InvalidateMeasure();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                Remeasure(VisualTreeHelper.GetChild(node, i));
        }
        Remeasure(root);
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, double.IsInfinity(height) ? root.DesiredSize.Height : height));
        root.UpdateLayout();
    }

    private static void Capture(Border root, double scale, string? directory, string name)
    {
        if (directory == null) return;
        var target = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * scale),
            (int)Math.Ceiling((root.ActualHeight + root.Margin.Top + root.Margin.Bottom) * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var file = File.Create(Path.Combine(directory, $"{name}-{100 * scale}.png"));
        encoder.Save(file);
    }

    internal static void CheckDetails(SessionInfo session, Reading sample, string? directory)
    {
        var now = DateTimeOffset.Now;
        var shortQuota = new Quota(46, now.AddMinutes(132), 300);
        var both = sample with { Short = shortQuota };
        foreach (double scale in new[] { 1.25, 1.5, 1.75 })
        {
            var card = new MainWindow(preview: true);
            var dpi = new DpiScale(scale, scale);
            VisualTreeHelper.SetRootDpi(card.Band, dpi);
            VisualTreeHelper.SetRootDpi(card.Sheet, dpi);
            void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Detail(string name)
            {
                Arrange(card.Sheet, card.Sheet.Width);
                CheckPanel(card.Sheet, card.Sheet, name);
                Capture(card.Sheet, scale, directory, name);
            }
            void Bar(string name)
            {
                Arrange(card.Band, card.Width, card.Height);
                Check(card, name);
                Capture(card.Band, scale, directory, name);
            }

            card.Preview(session, both, true, 400000);
            Bar("strip");
            Require(card.Used.Text == "135.2k /" && card.Capacity.Text == "500k" &&
                card.Rail.Threshold == null && Math.Abs(card.Rail.ActualWidth - 120) < 1 && card.QuotaRail.Elapsed is > .29 and < .31 && card.QuotaRail.Share == .2 && card.Reset.Visibility == Visibility.Visible &&
                card.Grip.ActualWidth >= 200 && card.QuickCompact.IsEnabled, "long strip");
            card.Preview(session, both with { Used = 133647, Window = 258400 }, true, 129000);
            card.Width = 736;
            Bar("composer-strip");
            Click(card.Threshold);
            Detail("window-menu");
            Require(card.Sheet.Width == 146 && card.Flyout.HorizontalOffset >= 0, "dropdown under capacity");
            Click(card.Body.Children.OfType<Button>().Last());
            Detail("threshold");
            card.Width = CardBounds.FullWidth;
            card.Preview(session, both, true, 400000);
            Click(card.QuickCompact);
            Bar("armed");
            Require(card.ArmedIcon.Visibility == Visibility.Visible, "low usage arms the knob");
            Click(card.QuickCompact);
            Require(card.ArmedIcon.Visibility == Visibility.Collapsed, "second press clears the check");
            Click(card.More);
            Detail("strip-options");
            Click(card.Context);
            Require(card.Flyout.HorizontalOffset == 0 && card.Sheet.Width == 356, "compact overview on the left");
            Click(card.Limits);
            Require(card.Flyout.HorizontalOffset == card.Band.ActualWidth - card.Sheet.Width, "quota on the right");
            Detail("expanded");
            card.Preview(session, both with { Compacting = true }, true, 400000);
            Detail("compacting");
            card.Preview(session, both, true, 400000);
            Require(card.WeekDetail.Value.Text == "20%" && card.ShortDetail.Value.Text == "46%" &&
                card.WeekDetail.Detail.Text.Contains("重置") && card.ShortDetail.Detail.Text.Contains("重置") &&
                card.ContextDetail.Track.Threshold == .8, "two quotas, reset times and custom marker");
            Click(card.Fold);
            Bar("folded");
            card.Preview(session, both with { Used = null }, true, null);
            Bar("folded-missing");
            card.Preview(session, both with { Used = 500000 }, true, null);
            Bar("folded-full");
            Click(card.ExpandTab);
            card.Width = 268;
            card.Preview(session, both, true, null);
            Bar("narrow");
            var x = Bounds(card.Percent, card.Band).Right;
            var y = Bounds(card.QuotaValue, card.Band).Right;
            card.Preview(session, both with { Used = 0, Weekly = sample.Weekly! with { UsedPercent = 0 } }, true, null);
            Bar("zero");
            Require(card.Percent.Text == "0%" && card.QuotaValue.Text == "0%" && card.WeekDetail.Track.Share == 0,
                "real zero must be preserved");
            card.Preview(session, both with { Used = 500000, Weekly = sample.Weekly! with { UsedPercent = 100 } }, true, 499999);
            Bar("full");
            Require(x == Bounds(card.Percent, card.Band).Right && y == Bounds(card.QuotaValue, card.Band).Right,
                "fixed digit positions");
            var missing = sample with { Used = null, Window = null, Weekly = null, Short = null };
            card.Preview(session, missing, true, null);
            Bar("empty-strip");
            Click(card.Limits);
            Detail("empty-panel");
            Require(card.Compact.IsEnabled && card.Compact.Content.Equals("填入 /compact"), "no data button");
            Require(card.QuotaLabel.Text == "额度已用" && card.Percent.Text == "无数据" &&
                card.QuotaValue.Text == "无数据" && card.WeekDetail.Track.Share == null &&
                card.ShortDetail.Track.Share == null && card.Rail.Share == null, "unknown is not zero");
            card.Preview(session, missing, true, null, "连接中断", true);
            Bar("offline");
            Detail("offline-panel");
            Require(card.Percent.Text == "异常" && card.QuotaValue.Text == "离线", "failure states");
            card.Preview(session, missing, true, null, "未返回额度");
            Require(card.QuotaValue.Text == "异常", "generic errors are not connectivity evidence");
            card.Preview(session, sample with { Weekly = sample.Weekly! with { ResetsAt = now.AddMinutes(-2) } }, true, null);
            Require(card.QuotaValue.Text == "待刷新" && card.QuotaRail.Share == null, "expired period");
            var longName = string.Concat(Enumerable.Repeat("长会话 · CodexCockpit.ReleaseCandidate_1234567890 ", 8));
            card.Preview(session with { Title = longName }, both with { Model = longName, Weekly = null }, true, null);
            Bar("short-only");
            Click(card.Limits);
            Detail("short-panel");
            Require(card.QuotaLabel.Text == "5 小时已用" && card.QuotaValue.Text == "46%" &&
                y == Bounds(card.QuotaValue, card.Band).Right && card.QuotaLabel.ActualWidth >= 71,
                "short window has a reserved label slot and aligned digits");
            card.Preview(session, both, false, null);
            Bar("light-strip");
            Detail("light-panel");
            card.Preview(session with { Title = longName }, both with { Model = longName.Replace("长会话", "长模型") }, true, null);
            Click(card.More);
            Detail("options");
            Click(card.Body.Children.OfType<Button>().First());
            Detail("long-session");
            Require(!card.Body.Children.OfType<TextBlock>().Any(b => b.Text.Contains("窗口会话") || b.Text.Contains("长会话")),
                "session picker has no duplicate title line");
            Click(card.Context);
            Require(!card.ContextDetail.Detail.Text.Contains("窗口会话") &&
                !card.ContextDetail.ToolTip.ToString()!.Contains("长会话") && !card.Compact.ToolTip.ToString()!.Contains("长会话"),
                "no title or match source in overview and tooltips");
            foreach (int w in new[] { 60, 90, 145, 151, 152, 200, 265, 266, 268, 350, 356, 379, 380, 410, 460, 510, 550, 609, 610, 690, 736, 760, 900, 1062, 610, 609, 460, 350, 268 })
            {
                card.Width = w;
                card.Preview(session, both with { Weekly = null, Short = shortQuota with { Minutes = 10079 } }, false, null);
                Arrange(card.Band, w, card.Height);
                Check(card, $"long period {w} at {scale:P0}");
            }
        }
        Console.WriteLine("OK  WPF 125%, 150% and 175%: labels, stable digits, reset, offline, missing, long text and panels");
    }
}
