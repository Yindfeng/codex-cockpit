using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CodexCockpit;

public partial class App : Application
{
    private const string Instance = "CodexCockpit.v1";
    private Mutex? _mutex;
    private readonly CancellationTokenSource _exit = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? thread = e.Args.Length == 2 && e.Args[0] == "--thread" &&
                         Guid.TryParse(e.Args[1], out var guid) ? guid.ToString() : null;
        bool hook = Array.IndexOf(e.Args, "--from-hook") >= 0;
        _mutex = new Mutex(true, @"Local\" + Instance, out bool first);
        if (!first)
        {
            if (!hook)
            {
                try
                {
                    using var client = new NamedPipeClientStream(".", Instance, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                    client.Connect(1500);
                    using var writer = new StreamWriter(client);
                    writer.WriteLine(thread ?? "show");
                }
                catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { }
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
                using var pipe = new NamedPipeServerStream(Instance, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(2000);
                using var reader = new StreamReader(pipe);
                string? message = await reader.ReadLineAsync(timeout.Token);
                if (message == "show") window.Reveal(null);
                else if (Guid.TryParse(message, out var id)) window.Reveal(id.ToString());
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
