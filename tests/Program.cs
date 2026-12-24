using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodexCockpit;

internal static class Program
{
    private static void Check(bool pass, string description)
    {
        if (!pass) throw new Exception(description);
    }

    [STAThread]
    private static void Main(string[] args)
    {
        QuestionOcclusionTests.Run(Check);
        if (args is ["--occlusion-test"])
        {
            var fixture = new App { ResourcesOnly = true, ShutdownMode = ShutdownMode.OnExplicitShutdown };
            fixture.InitializeComponent();
            PickerIntegrationTests.Run();
            return;
        }
        TelemetryTests.Run();
        Console.WriteLine("OK  Local session fixtures");
        RpcTests.Run();
        DesktopCompactTests.Run();
        Console.WriteLine("OK  Codex RPC fixtures");
        Check(CardModel.Number(null) == "—" && CardModel.Number(999) == "999" &&
            CardModel.Number(135200) == "135.2k" && CardModel.Number(999950) == "1M", "number display");
        Check(CardModel.Percent(119, 200) == 60 && CardModel.Percent(1, 0) == null &&
            CardModel.Percent(0, 400) == 0, "percent rounding");
        Check(CardModel.Presets(258400).SequenceEqual([129000L,180000L,219000L]) &&
            CardModel.Presets(1000000).SequenceEqual([400000L,500000L,600000L]), "presets");
        DateTimeOffset now = DateTimeOffset.Now;
        Check(CardModel.Countdown(now.AddHours(117), now) == "4天 21时" &&
            CardModel.Countdown(now.AddMinutes(61), now) == "1时 1分" &&
            CardModel.Countdown(now.AddMinutes(-1), now) == "待刷新", "countdown");
        Check(CardModel.ElapsedShare(new Quota(20, now.AddDays(3.5), 10080), now) == .5, "inner ring");
        var a = new SessionInfo("a", "Alpha", "sample", "", now.UtcDateTime);
        var b = a with { Id = "b", Title = "Beta" };
        Check(CardModel.Choose([a, b], null, "Beta").Session == b &&
            CardModel.Choose([a, b], "a", "Beta").Session == a &&
            CardModel.Choose([a, b], "missing", "Beta").Session == null &&
            CardModel.Choose([a, b, b with { Id = "c" }], null, "Beta").Mode == "最近活动", "session selection");
        Console.WriteLine("OK  Card metrics, time and session matching");
        // Pumping the dispatcher in tests must not launch or contact the real tray app.
        var app = new App { ResourcesOnly = true };
        app.InitializeComponent();
        if (args.Contains("--menu-test"))
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            DesktopMenuTests.Run();
            if (args.Length == 1) return;
        }
        MainWindow window = null!;
        int renderIndex = Array.IndexOf(args, "--render");
        string? outDir = renderIndex >= 0 && renderIndex + 1 < args.Length ? Path.GetFullPath(args[renderIndex + 1]) : null;
        if (outDir != null) Directory.CreateDirectory(outDir);
        var sample = new Reading(135200, 500000, new Quota(20, now.AddHours(117), 10080), null, now, false, false, "sample");
        var chat = new DockTarget((IntPtr)1, new Rect(0, 0, 2560, 1356), new Rect(664,1157,1289,172), "Example");
        void Render(string name, int width, Reading reading, bool dark, long? threshold = null,
            bool floating = false, bool folded = false)
        {
            window = new MainWindow(preview: true) { Width = width };
            window.Preview(a, reading, dark, threshold);
            if (floating) window.Detach(chat, 1.75);
            if (folded) window.ToggleFold();
            width = (int)window.Width;
            var root = (Border)window.Content;
            var size = new Size(width, window.Height);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            ProgressSpacingTests.Check(window, name);
            Check(!window.ShowInTaskbar && !window.IsVisible, "tray only on startup");
            if (outDir == null) return;
            var target = new RenderTargetBitmap(width * 2, (int)window.Height * 2, 192, 192, PixelFormats.Pbgra32);
            target.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var file = File.Create(Path.Combine(outDir, name + ".png"));
            encoder.Save(file);
        }
        Check(Preferences.ColorFor("Band", true) == Color.FromRgb(34, 34, 32) &&
            Preferences.ColorFor("Band", false) == Color.FromRgb(239, 238, 236), "warm gray themes");
        Render("wide-dark", 1062, sample, true);
        Render("wide-light", 1062, sample, false);
        Render("light", CardBounds.FullWidth, sample, false);
        Check(window.Percent.Text == "27%" && window.QuotaValue.Text == "20%" &&
            window.Compact.IsEnabled, "healthy state");
        var panel = window.TrayContent(() => {});
        panel.Measure(new Size(250, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 250, panel.DesiredSize.Height));
        panel.UpdateLayout();
        Check(panel.ActualHeight > 140 && panel.ActualHeight < 300, "tray panel geometry");
        if (outDir != null)
        {
            var target = new RenderTargetBitmap(502, (int)Math.Ceiling(panel.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            target.Render(panel);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var file = File.Create(Path.Combine(outDir, "menu.png"));
            encoder.Save(file);
        }
        foreach (int? n in new int?[] { null, 0, 8, 27, 80, 100 })
        {
            using var ico = Badge.Icon(n);
            Check(ico.Width == 64 && ico.Height == 64, "taskbar icon");
            using var badge = Badge.Draw(n, 64);
            if (outDir != null) badge.Save(Path.Combine(outDir, $"badge{n}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        Render("dark", CardBounds.FullWidth, sample, true);
        Render("composer", 736, sample with { Used = 133647, Window = 258400, Busy = true,
            Weekly = new Quota(6, now.AddHours(157), 10080) }, true, 129000);
        Button? Redock()
        {
            window.More.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return window.Body.Children.OfType<Button>().SingleOrDefault(x =>
                System.Windows.Automation.AutomationProperties.GetName(x) == "一键对齐输入框");
        }
        Render("dragged", 746, sample, true, floating: true);
        Check(Redock() != null, "redock appears after dragging");
        Redock()!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Redock() == null, "one click returns to following");
        window.TogglePositionLock();
        window.Detach(chat, 1.75);
        Check(!window.CanDrag && Redock() == null, "lock prevents accidental drag");
        window.TogglePositionLock();
        Check(window.CanDrag, "unlock permits dragging");
        window.Detach(chat, 1.75);
        window.TogglePositionLock();
        var split = chat with { Composer = new Rect(622, 1157, 578, 172) };
        window.CheckDragContext(split, 1.75);
        Check(!window.CanDrag && Redock() == null, "lock permits automatic redock");
        var dock = CardBounds.Fit(split.Window, split.Composer, 1.75);
        Check(dock.X == 622 && dock.Width == 578 && dock.Y + dock.Height == 1145, "split chat, 175% display");
        Render("tab", CardBounds.FullWidth, sample, true, folded: true);
        Check(!window.CanDrag && window.Width == CardBounds.TabWidth && window.Percent.Text == "27%" &&
            window.TabValue.Text == "27%" && window.Height == 26 && window.Width == 70, "video-sized context tab");
        window.ToggleFold();
        Check(window.CanDrag && window.Width == CardBounds.FullWidth && window.Height == 32, "restore regular strip");
        var fullReading = sample with { Used = 258400, Window = 258400, Weekly = sample.Weekly! with { UsedPercent = 100 } };
        Render("tabFull", 350, fullReading, false, folded: true);
        window.AdaptToWidth(330);
        window.AdaptToWidth(736);
        Check(window.ExpandTab.Visibility == Visibility.Visible, "resizing preserves manual fold");
        window.ToggleFold();
        window.AdaptToWidth(330);
        Check(window.ExpandTab.Visibility == Visibility.Visible, "auto fold at split width");
        window.AdaptToWidth(352);
        Check(window.ExpandTab.Visibility == Visibility.Visible, "no resize flicker");
        window.AdaptToWidth(736);
        Check(window.ExpandTab.Visibility == Visibility.Collapsed, "auto restore on widen");
        window.AdaptToWidth(330);
        window.ToggleFold();
        window.AdaptToWidth(330);
        Check(window.ExpandTab.Visibility == Visibility.Collapsed, "explicit expansion wins in narrow pane");
        foreach (int width in new[] { 90, 119, 145, 146, 160, 195, 255, 305, 330, 349, 350, 492, 608, 690, 710, 746 })
            Render($"dragged{width}", width, fullReading, true, floating: true);
        Console.WriteLine("OK  Tray menu and percentage icons");
        foreach (var n in new[] { 62, 108, 144, 145, 146, 175, 200, 222, 254, 255, 298, 310, 330, 349, 350, 390,
                                 491, 492, 607, 608, 689, 690, 709, 710, 722, 920, 1400 })
            Render($"width{n}", n, fullReading, false);
        ResizeTests.Run(Check);
        DragContextTests.Run();
        HostLifetimeTests.Run();
        Check(ModelPicker.IsModelLabel("选择 ChatGPT 模型") && ModelPicker.IsModelLabel("Select a model") &&
            !ModelPicker.IsModelLabel("添加文件") && !ModelPicker.IsModelLabel("Send"), "recognize only the model selector");
        var picker = new PickerTransition();
        Check(!picker.Sample(false, null, 0) && picker.Sample(false, true, 1), "immediate open");
        Check(picker.Sample(true, true, 50000), "no fixed timeout on an open picker");
        Check(picker.Sample(true, false, 50001) && picker.Sample(true, true, 50060), "avoid flicker between panels");
        Check(picker.Sample(true, null, 50100) && picker.Sample(true, null, 50600) &&
            picker.Sample(true, true, 50601), "tolerate temporary selector replacement");
        Check(picker.Sample(true, false, 50700) && !picker.Sample(true, false, 50800), "settled close");
        Check(picker.Sample(false, true, 51000) && picker.Sample(true, null, 52000) &&
            !picker.Sample(true, null, 52900), "recover after selector removal");
        Console.WriteLine("OK  Model picker identification, hold through submenu and temporary loss, restore");
        LaunchTests.Run(Check, args.Contains("--validate-launch"));
        JointLaunchTests.Run();
        Render("caution", 746, sample with { Used = 343000, Weekly = sample.Weekly! with { UsedPercent = 76 } }, true, 400000);
        Render("critical", 746, sample with { Used = 417000, Weekly = sample.Weekly! with { UsedPercent = 93 } }, false);
        Render("small", 380, sample with { Used = 182000, Window = 258400 }, true);
        Render("normal", 580, sample with { Used = 999000, Window = 1034000 }, true);
        Render("waiting", 746, sample with { Busy = true, Weekly = null, Used = null, Window = null }, false);
        Check(window.Compact.IsEnabled && window.Percent.Text == "无数据", "empty/busy");
        Render("working", 746, sample with { Compacting = true }, true);
        Check(!window.Compact.IsEnabled && !window.QuickCompact.IsEnabled, "already compacting");
        Render("markerEnd", 350, sample with { Used = 500000 }, false, 499999);
        Render("overLimit", 145, sample with { Used = 600000 }, true, 499999);
        Render("empty", 492, sample with { Used = 0 }, true, 1);
        Render("singleClick", 746, sample, true);
        window.Compact.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(window.Compact.ToolTip?.ToString()?.Contains("填入 /compact") == true && !window.Flyout.IsOpen &&
            !window.Toast.IsOpen, "preview never writes to a real editor");
        ProgressSpacingTests.Check(window, "one click");
        foreach (double scale in new[] { 1.0, 1.25, 1.5, 1.75, 2, 2.5, 3 })
        foreach (var width in new[] { 145, 175, 222, 255, 298, 350, 492, 608, 690, 710, 746 })
        {
            var card = new MainWindow(preview: true) { Width = width };
            var root = (Border)card.Content;
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            card.Preview(a, sample with { Used = 500000, Weekly = sample.Weekly! with { UsedPercent = 100 } },
                true, 499999);
            var size = new Size(width, card.Height);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            ProgressSpacingTests.Check(card, $"{width} DIPs at {scale:P0}");
        }
        Console.WriteLine("OK  Labeled readouts and progress layout at 7 DPI scales");
        ProgressSpacingTests.CheckDetails(a, sample, outDir);
        Console.WriteLine("OK  WPF light/dark, compact widths and disabled states");
        if (args.Contains("--picker-test"))
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            PickerIntegrationTests.Run();
        }
        if (args.Contains("--tray-test"))
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var tray = new MainWindow(preview: true) { ShowActivated = false, Left = -30000, Top = -30000 };
            tray.Start();
            tray.Preview(a, sample, true, null);
            Check(!tray.TrayVisible && !tray.IsVisible && !tray.ShowInTaskbar, "closed on startup");
            tray.Observe(HostState.Visible, true);
            Check(tray.IsVisible && tray.TrayVisible && !tray.ShowInTaskbar, "show without taskbar button");
            var handle = new System.Windows.Interop.WindowInteropHelper(tray).Handle;
            Check((GetWindowLongPtr(handle, -20).ToInt64() & 0x40080) == 0x80, "tool window without WS_EX_APPWINDOW");
            foreach (int width in new[] { 1062, 746, 690, 610, 609, 550, 492, 460, 350, 260, 175, 355, 715, 1080 })
            {
                tray.Width = width;
                var wait = System.Diagnostics.Stopwatch.StartNew();
                do
                {
                    tray.Dispatcher.Invoke(() => tray.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    if (Math.Abs(tray.ActualWidth - width) < 1) break;
                    System.Threading.Thread.Sleep(5);
                } while (wait.ElapsedMilliseconds < 800);
                Check(Math.Abs(tray.ActualWidth - width) < 1, $"resize frame {width}/{tray.ActualWidth}");
                ProgressSpacingTests.Check(tray, $"resize at {width} DIPs");
                Check(tray.Context.IsVisible && tray.Limits.IsVisible, "two metrics at every width");
            }
            tray.QuickCompact.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(tray.ArmedIcon.IsVisible, "armed button at low usage");
            tray.SetPickerOpen(true);
            tray.SetPickerOpen(false);
            Check(!tray.ArmedIcon.IsVisible, "hiding cancels confirmation");
            tray.Preview(a, sample with { Used = 300000 }, true, null);
            tray.QuickCompact.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!tray.ArmedIcon.IsVisible, "60 percent needs no second press");
            Console.WriteLine($"OK  Live WPF resize and progress spacing at {VisualTreeHelper.GetDpi(tray).DpiScaleX:P0}");
            tray.Preview(a, sample with { Short = new Quota(46, now.AddHours(2), 300) }, true, null);
            tray.Context.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            tray.Dispatcher.Invoke(() => tray.Sheet.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Check(tray.Flyout.IsOpen && tray.Overview.IsVisible && tray.WeekDetail.Value.Text == "20%" &&
                tray.ShortDetail.Value.Text == "46%" && tray.Compact.IsEnabled, "open native usage panel");
            tray.Compact.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(tray.Flyout.IsOpen && tray.Overview.IsVisible, "compact click keeps feedback visible");
            tray.Preview(a, sample with { Compacting = true }, true, null);
            Check(!tray.Compact.IsEnabled && tray.Compact.Content.Equals("正在压缩") &&
                tray.ContextDetail.Detail.Text.Contains("压缩中"), "in-place compact progress");
            tray.Preview(a, sample, true, null);
            tray.Preview(a, sample with { Busy = true }, true, null);
            Check(tray.Compact.IsEnabled && tray.Compact.Content.Equals("填入 /compact") &&
                !tray.Toast.IsOpen, "preparing a draft does not require an idle RPC session");
            tray.More.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            tray.Sheet.UpdateLayout();
            Check(tray.Flyout.IsOpen && tray.Body.IsVisible && !tray.Overview.IsVisible, "settings from panel");
            tray.Flyout.IsOpen = false;
            tray.Detach(chat, 1.75);
            tray.ToggleFold();
            tray.Dispatcher.Invoke(() => tray.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            double dpi = VisualTreeHelper.GetDpi(tray).DpiScaleX;
            Check(tray.TrayVisible && Math.Abs(tray.ActualWidth * dpi - CardBounds.TabWidth * dpi) <= 1 &&
                Math.Abs(tray.ActualHeight * dpi - CardBounds.TabHeight * dpi) <= 1 && tray.TabValue.Text == "27%" &&
                tray.ExpandTab.IsVisible && !tray.Limits.IsVisible && !tray.Context.IsVisible && !tray.ShowInTaskbar, "live compact tab");
            tray.SetPickerOpen(true);
            Check(!tray.IsVisible, "model picker also hides the tab");
            tray.SetPickerOpen(false);
            Check(tray.ExpandTab.IsVisible && !tray.Rail.IsVisible, "return to the tab after selecting a model");
            tray.SetQuestionOpen(true);
            tray.Reveal(null);
            Check(!tray.IsVisible && tray.TrayVisible, "question hides the tab despite force reveal");
            tray.SetQuestionOpen(false);
            Check(tray.ExpandTab.IsVisible, "restore the previous tab");
            tray.ExpandTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(tray.Context.IsVisible, "click the tab to expand");
            tray.Fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            tray.ToggleBar();
            Check(tray.Context.IsVisible && tray.Rail.IsVisible && tray.Width == 1080, "tray click expands the tab");
            Console.WriteLine("OK  Floating controls, lock, one-click alignment, tab and tray restore");
            tray.Context.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            tray.SetQuestionOpen(true);
            Check(!tray.IsVisible && !tray.Flyout.IsOpen && tray.TrayVisible, "question hides bar and details immediately");
            tray.SetPickerOpen(true);
            tray.SetQuestionOpen(false);
            Check(!tray.IsVisible, "question closing must respect an open picker");
            tray.SetPickerOpen(false);
            Check(tray.Context.IsVisible, "question and picker closed");
            tray.Preview(a, sample with { Compacting = true }, true, 499999);
            tray.UpdateLayout();
            ProgressSpacingTests.Check(tray, "working");
            tray.Preview(a, sample, true, null);
            tray.UpdateLayout();
            tray.SetPickerOpen(true);
            Check(!tray.IsVisible && tray.TrayVisible, "model picker leaves tray available");
            tray.Observe(HostState.Visible, true);
            tray.Reveal(null);
            Check(!tray.IsVisible && tray.TrayVisible, "model picker beats focus and force reveal");
            tray.SetPickerOpen(false);
            Check(tray.IsVisible && tray.TrayVisible, "restore on model selector close");
            tray.ToggleBar();
            Check(!tray.IsVisible && tray.TrayVisible, "hide");
            tray.SetPickerOpen(true);
            tray.SetPickerOpen(false);
            tray.SetQuestionOpen(true);
            tray.SetQuestionOpen(false);
            Check(!tray.IsVisible && tray.TrayVisible, "selection and questions respect manual hide");
            tray.Observe(HostState.Visible, true);
            Check(!tray.IsVisible && tray.TrayVisible, "manual hide remains");
            tray.Observe(HostState.Closed, false);
            tray.Reveal(null);
            Check(!tray.IsVisible && !tray.TrayVisible, "don't display without host");
            tray.Observe(HostState.Visible, true);
            Check(tray.IsVisible && tray.TrayVisible, "auto show on new open");
            tray.SetPickerOpen(true);
            tray.Observe(HostState.Minimized, false);
            Check(!tray.IsVisible && !tray.TrayVisible, "disappear on minimize");
            tray.Observe(HostState.Visible, true);
            Check(tray.IsVisible && tray.TrayVisible, "auto show on restore");
            var entries = ((StackPanel)tray.TrayContent(() => {}).Child).Children.OfType<Button>().ToArray();
            entries[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            tray.SetPickerOpen(true);
            tray.SetPickerOpen(false);
            Check(!tray.IsVisible && !tray.TrayVisible, "hide tray icon");
            tray.Observe(HostState.Visible, true);
            Check(!tray.IsVisible && !tray.TrayVisible, "no reappearing after user hide");
            tray.Reveal(null);
            Check(tray.IsVisible && tray.TrayVisible && !tray.ShowInTaskbar, "restore on second launch");
            tray.Observe(HostState.Closed, false);
            Check(!tray.IsVisible && !tray.TrayVisible, "disappear on close");
            tray.Observe(HostState.Visible, true);
            tray.Close();
            Check(!tray.TrayVisible, "remove on exit");
            Console.WriteLine("OK  Real Windows tray lifecycle, restore and native window flags");
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
}
