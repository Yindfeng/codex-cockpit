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
        TelemetryTests.Run();
        Console.WriteLine("OK  Local session fixtures");
        RpcTests.Run();
        Console.WriteLine("OK  Codex RPC fixtures");
        Check(CardModel.Number(null) == "—" && CardModel.Number(999) == "999" &&
            CardModel.Number(135200) == "135.2k" && CardModel.Number(999950) == "1M", "number display");
        Check(CardModel.Percent(119, 200) == 60 && CardModel.Percent(1, 0) == null &&
            CardModel.Percent(0, 400) == 0, "percent rounding");
        Check(CardModel.ContextTone(59) == "Accent" && CardModel.ContextTone(60) == "Amber" &&
            CardModel.ContextTone(80) == "Red" && CardModel.LimitTone(75) == "Amber" &&
            CardModel.LimitTone(90) == "Red", "status colors");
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
        Console.WriteLine("OK  Card metrics, time, colors and session matching");
        var app = new App();
        app.InitializeComponent();
        MainWindow window = null!;
        string? outDir = args.Length == 2 && args[0] == "--render" ? Path.GetFullPath(args[1]) : null;
        if (outDir != null) Directory.CreateDirectory(outDir);
        var sample = new Reading(135200, 500000, new Quota(20, now.AddHours(117), 10080), null, now, false, false, "sample");
        void Render(string name, int width, Reading reading, bool dark, long? threshold = null)
        {
            window = new MainWindow(preview: true) { Width = width };
            window.Preview(a, reading, dark, threshold);
            var root = (Border)window.Content;
            var size = new Size(width, 44);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            Check(!window.ShowInTaskbar && !window.IsVisible, "tray only on startup");
            Check(window.Context.ActualWidth > 0 && window.More.TranslatePoint(new Point(0,0), root).X +
                window.More.ActualWidth <= width, "UI overflow " + name);
            if (outDir == null) return;
            var target = new RenderTargetBitmap(width * 2, 88, 192, 192, PixelFormats.Pbgra32);
            target.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var file = File.Create(Path.Combine(outDir, name + ".png"));
            encoder.Save(file);
        }
        Render("light", 746, sample, false);
        Check(window.Percent.Text == "27%" && window.QuotaValue.Text == "20%" &&
            window.Compact.IsEnabled, "healthy state");
        Render("dark", 746, sample, true);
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
        Console.WriteLine("OK  Tray-only startup, menu and percentage icons");
        Render("caution", 746, sample with { Used = 343000, Weekly = sample.Weekly! with { UsedPercent = 76 } }, true, 400000);
        Render("critical", 746, sample with { Used = 417000, Weekly = sample.Weekly! with { UsedPercent = 93 } }, false);
        Render("small", 380, sample with { Used = 182000, Window = 258400 }, true);
        Render("normal", 580, sample with { Used = 999000, Window = 1034000 }, true);
        Render("waiting", 746, sample with { Busy = true, Weekly = null, Used = null, Window = null }, false);
        Check(!window.Compact.IsEnabled && window.Percent.Text == "—", "empty/busy");
        Render("working", 746, sample with { Compacting = true }, true);
        Check(!window.Compact.IsEnabled, "already compacting");
        Console.WriteLine("OK  WPF light/dark, compact widths and disabled states");
        if (args.Contains("--tray-test"))
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var tray = new MainWindow(preview: true) { ShowActivated = false, Left = -30000, Top = -30000 };
            tray.Start();
            tray.Preview(a, sample, true, null);
            Check(tray.TrayVisible && !tray.IsVisible && !tray.ShowInTaskbar, "hidden on startup");
            tray.ToggleBar();
            Check(tray.IsVisible && tray.TrayVisible && !tray.ShowInTaskbar, "show without taskbar button");
            var handle = new System.Windows.Interop.WindowInteropHelper(tray).Handle;
            Check((GetWindowLongPtr(handle, -20).ToInt64() & 0x40080) == 0x80, "tool window without WS_EX_APPWINDOW");
            tray.ToggleBar();
            Check(!tray.IsVisible && tray.TrayVisible, "hide");
            var entries = ((StackPanel)tray.TrayContent(() => {}).Child).Children.OfType<Button>().ToArray();
            entries[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!tray.IsVisible && !tray.TrayVisible, "hide tray icon");
            tray.Reveal(null);
            Check(tray.IsVisible && tray.TrayVisible && !tray.ShowInTaskbar, "restore on second launch");
            tray.Close();
            Check(!tray.TrayVisible, "remove on exit");
            Console.WriteLine("OK  Real Windows tray lifecycle, restore and native window flags");
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
}
