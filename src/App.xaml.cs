using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CodexCockpit;

public partial class App : Application
{
    internal static readonly string ProductVersion = typeof(App).Assembly.GetName().Version!.ToString(3);
    private const string Instance = "CodexCockpit.v1";
    private Mutex? _mutex;
    private readonly CancellationTokenSource _exit = new();
    internal bool ResourcesOnly { get; init; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (ResourcesOnly) return;
        base.OnStartup(e);
        string? thread = e.Args.Length == 2 && e.Args[0] == "--thread" &&
                         Guid.TryParse(e.Args[1], out var guid) ? guid.ToString() : null;
        string? command = e.Args.Length == 1 ? e.Args[0] : null;
        bool hook = command is "--from-hook" or CodexLaunch.Argument;
        if (command == "--open-codex")
        {
            try { JointLaunch.OpenCodex(); }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开 Codex。\n" + ex.Message, "Codex Cockpit", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(1);
                return;
            }
        }
        else if (e.Args.Length != 0 && !hook && thread == null && command is not ("--status" or "--quit"))
        {
            // Older releases installed a login shortcut with an obsolete argument.
            Shutdown(2);
            return;
        }
        _mutex = new Mutex(true, @"Local\" + Instance, out bool first);
        if (first && command is "--status" or "--quit") { Shutdown(2); return; }
        if (!first)
        {
            if (!hook)
            {
                try
                {
                    bool query = command is "--status" or "--quit";
                    using var client = new NamedPipeClientStream(".", Instance, query ? PipeDirection.InOut : PipeDirection.Out,
                        PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                    client.Connect(1500);
                    using var writer = new StreamWriter(client) { AutoFlush = true };
                    writer.WriteLine(query ? command : thread ?? "show");
                    if (query)
                    {
                        using var timeout = new CancellationTokenSource(2500);
                        using var reader = new StreamReader(client, leaveOpen: true);
                        Console.WriteLine(reader.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult());
                    }
                }
                catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException) { }
            }
            _mutex.Dispose();
            _mutex = null;
            Shutdown();
            return;
        }
        var window = new MainWindow(thread);
        MainWindow = window;
        window.Start();
        _ = Listen(window, _exit.Token);
    }

    private static async Task Listen(MainWindow window, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Instance, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(2000);
                using var reader = new StreamReader(pipe);
                string? message = await reader.ReadLineAsync(timeout.Token);
                if (message == "show") window.Reveal(null);
                else if (Guid.TryParse(message, out var id)) window.Reveal(id.ToString());
                else if (message is "--status" or "--quit")
                {
                    using var writer = new StreamWriter(pipe, leaveOpen: true);
                    await writer.WriteLineAsync(message == "--status" ? window.Status() : "closing");
                    await writer.FlushAsync(timeout.Token);
                    if (message == "--quit") window.Close();
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { await Task.Delay(300); }
            catch (UnauthorizedAccessException) { break; }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exit.Cancel();
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
