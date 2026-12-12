using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace CodexCockpit;

internal sealed class ActiveWriterException : InvalidOperationException
{
    internal ActiveWriterException() : base("会话已由其他客户端打开。请在对应窗口选择 /compact 或 /压缩。") { }
}

/// <summary>Short-lived, serialized JSON-RPC conversations with the official Codex CLI.</summary>
public sealed class CodexRpc
{
    private const string Key = "model_auto_compact_token_limit";
    private static readonly string Home = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } home
        ? home : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    private readonly (TextReader Reader, TextWriter Writer)? _fixture;

    public CodexRpc() { }
    internal CodexRpc(TextReader reader, TextWriter writer) => _fixture = (reader, writer);

    private static JsonElement Field(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var v) ? v : default;

    private static string? Text(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    private static long? Number(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out long n) ? n : null;

    public Task<(Quota? Weekly, Quota? Short)> LimitsAsync(CancellationToken ct) =>
        RunAsync(async pipe =>
        {
            var reply = await pipe.Call("account/rateLimits/read", new { excludeResetCreditDetails = true });
            var bucket = Field(Field(reply, "rateLimitsByLimitId"), "codex");
            if (bucket.ValueKind != JsonValueKind.Object) bucket = Field(reply, "rateLimits");
            Quota? weekly = null, shorter = null;
            if (Text(bucket, "limitId") is null or "codex")
            {
                foreach (string key in new[] { "primary", "secondary" })
                {
                    var window = Field(bucket, key);
                    if (Number(window, "windowDurationMins") is not (> 0 and <= 10080 and long minutes)
                        || Field(window, "usedPercent") is not { ValueKind: JsonValueKind.Number } pct
                        || !pct.TryGetDouble(out var used) || !double.IsFinite(used) || used < 0) continue;
                    DateTimeOffset? reset = Number(window, "resetsAt") is > 0 and <= 253402300799 and long seconds
                        ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
                    var q = new Quota(used, reset, (int)minutes);
                    if (minutes == 10080) weekly = q;
                    else if (shorter == null || minutes < shorter.Minutes) shorter = q;
                }
            }
            return (weekly, shorter);
        }, 25, ct);

    private static async Task<long?> ReadLimit(Connection pipe)
    {
        var reply = await pipe.Call("config/read", new { includeLayers = false });
        var config = Field(reply, "config");
        if (config.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Codex 未返回有效配置。");
        if (Field(config, Key).ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        return Number(config, Key) ?? throw new InvalidOperationException("无法解析 Codex 自动压缩阈值。");
    }

    public Task<long?> ReadLimitAsync(CancellationToken ct) => RunAsync(ReadLimit, 15, ct);

    public Task WriteLimitAsync(long? value, CancellationToken ct) => RunAsync(async pipe =>
    {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
        var before = await pipe.Call("config/read", new { includeLayers = true });
        string? version = null;
        if (Field(before, "layers") is { ValueKind: JsonValueKind.Array } layers)
            foreach (var layer in layers.EnumerateArray())
            {
                var name = Field(layer, "name");
                if (Text(name, "type") == "user" && Text(name, "profile") == null)
                    version = Text(layer, "version");
            }
        if (string.IsNullOrEmpty(version))
            throw new InvalidOperationException("无法确认 Codex 用户配置版本，未写入。");
        // null + replace removes just this key. Version conflicts are never retried.
        var result = await pipe.Call("config/value/write",
            new { keyPath = Key, value, mergeStrategy = "replace", expectedVersion = version });
        if (Text(result, "status") != "ok")
            throw new InvalidOperationException("配置可能已写入，但有其他配置覆盖。请检查 Codex 设置。");
        if (await ReadLimit(pipe) != value)
            throw new InvalidOperationException("Codex 读回的阈值不同，请检查更高优先级的配置。");
        return true;
    }, 20, ct);

    public Task CompactAsync(string threadId, CancellationToken ct) => RunAsync(async pipe =>
    {
        if (!Guid.TryParseExact(threadId, "D", out _)) throw new ArgumentException("无效的会话 ID。");
        var read = await pipe.Call("thread/read", new { threadId, includeTurns = false });
        var thread = Field(read, "thread");
        const string busy = "会话正在运行或状态不明，请等当前任务结束后再压缩。";
        string? state = Text(Field(thread, "status"), "type");
        if (Text(thread, "id") != threadId || state is not ("idle" or "notLoaded"))
            throw new InvalidOperationException(busy);
        // A second server cannot see the desktop's active turn. Check its local log
        // and let Codex itself enforce exclusive ownership on resume.
        if (state == "notLoaded")
        {
            if (Text(thread, "path") is not { Length: > 0 } path) throw new InvalidOperationException(busy);
            var local = new Telemetry(Home).Read(new SessionInfo(threadId, "", "", path, DateTime.UtcNow));
            if (local is not { Busy: false, Compacting: false, Used: > 0 })
                throw new InvalidOperationException(busy);
        }
        var resumed = await pipe.Call("thread/resume", new { threadId, excludeTurns = true });
        thread = Field(resumed, "thread");
        if (Text(thread, "id") != threadId || Text(Field(thread, "status"), "type") != "idle")
            throw new InvalidOperationException(busy);

        // The start reply is only an acknowledgement. The matching compaction item
        // and successful turn must both arrive, even if they precede the reply.
        string? compactedTurn = null;
        bool done = false;
        void Observe(JsonElement notification)
        {
            var p = Field(notification, "params");
            if (Text(p, "threadId") != threadId) return;
            switch (Text(notification, "method"))
            {
                case "error" when Field(p, "willRetry").ValueKind != JsonValueKind.True:
                    throw new InvalidOperationException("Codex 压缩失败，请查看会话中的错误。");
                case "thread/compacted":
                case "item/completed" when Text(Field(p, "item"), "type") == "contextCompaction":
                    compactedTurn = Text(p, "turnId");
                    break;
                case "turn/completed":
                    var turn = Field(p, "turn");
                    if (compactedTurn == null || Text(turn, "id") != compactedTurn || Text(turn, "status") != "completed")
                        throw new InvalidOperationException("未确认压缩完成，请在 Codex 中查看会话。");
                    done = true;
                    break;
            }
        }
        await pipe.Call("thread/compact/start", new { threadId }, Observe);
        while (!done) Observe(await pipe.Receive());
        return true;
    }, 180, ct);

    // Keep process discovery, startup, and the pre-compaction disk check off the WPF thread.
    private Task<T> RunAsync<T>(Func<Connection, Task<T>> action, int seconds, CancellationToken ct) =>
        Task.Run(async () =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
            try
            {
                await using var pipe = _fixture is { } f
                    ? new Connection(f.Reader, f.Writer, timeout.Token)
                    : await OpenAsync(timeout.Token);
                if (_fixture != null) await pipe.Initialize();
                return await action(pipe);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("Codex 响应超时，请检查当前状态后再操作。");
            }
            catch (Exception e) when (e is IOException or JsonException or Win32Exception)
            {
                throw new InvalidOperationException("Codex 连接中断或版本不兼容，请确认 CLI 可用并检查会话状态。");
            }
        }, ct);

    private static string FindCli()
    {
        string? hint = Environment.GetEnvironmentVariable("CODEX_APP_RUNTIME_CLI_PATH");
        if (!string.IsNullOrEmpty(hint) && Path.IsPathFullyQualified(hint) && File.Exists(hint)) return hint;
        // Explorer doesn't inherit the desktop's private PATH. Resolve its registered
        // Windows package (including when the app isn't running) without invoking a shell.
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var packages = Registry.CurrentUser.OpenSubKey(
                    @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
                foreach (string name in packages?.GetSubKeyNames() ?? [])
                {
                    if (!name.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) ||
                        !name.EndsWith("__2p2nqsd0c76g0", StringComparison.OrdinalIgnoreCase)) continue;
                    using var app = packages!.OpenSubKey(name);
                    if (app?.GetValue("PackageRootFolder") is not string root || !Path.IsPathFullyQualified(root)) continue;
                    var exe = Path.Combine(root, "app", "resources", "codex.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string folder = dir.Trim('"');
            if (!Path.IsPathFullyQualified(folder)) continue;
            var candidate = Path.Combine(folder, "codex.exe");
            if (File.Exists(candidate)) return candidate;
        }
        throw new InvalidOperationException("未找到 codex.exe，请安装 Codex 桌面版或将 CLI 加入 PATH。");
    }

    private static async Task<Connection> OpenAsync(CancellationToken ct)
    {
        string exe = FindCli();
        // Only fall back during the handshake. Never replay a request on a second server.
        if (File.Exists(Path.Combine(Home, "app-server-control", "app-server-control.sock")))
        {
            try { return await Start(true); }
            catch (Exception e) when (e is IOException or InvalidOperationException or JsonException) { }
        }
        return await Start(false);

        async Task<Connection> Start(bool proxy)
        {
            ct.ThrowIfCancellationRequested();
            var utf8 = new UTF8Encoding(false);
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = utf8, StandardOutputEncoding = utf8,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            info.ArgumentList.Add("app-server");
            if (proxy) info.ArgumentList.Add("proxy");
            var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动 Codex CLI。");
            var pipe = new Connection(process.StandardOutput, process.StandardInput, ct, process);
            try
            {
                process.BeginErrorReadLine(); // Drain diagnostics without logging sensitive data.
                await pipe.Initialize();
                return pipe;
            }
            catch
            {
                await pipe.DisposeAsync();
                throw;
            }
        }
    }

    private sealed class Connection(TextReader reader, TextWriter writer, CancellationToken ct, Process? child = null)
        : IAsyncDisposable
    {
        private int _id;

        private async Task Send(object message)
        {
            ct.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), ct);
            await writer.FlushAsync(ct);
        }

        public async Task Initialize()
        {
            await Call("initialize", new
            {
                clientInfo = new { name = "codex_cockpit", title = "Codex Cockpit", version = "1.4.0" },
                capabilities = new { experimentalApi = false }
            });
            await Send(new { method = "initialized", @params = new { } });
        }

        public async Task<JsonElement> Receive()
        {
            string line = await reader.ReadLineAsync(ct).AsTask().WaitAsync(ct) ?? throw new EndOfStreamException();
            var msg = JsonSerializer.Deserialize<JsonElement>(line);
            if (Field(msg, "id").ValueKind != JsonValueKind.Undefined && Text(msg, "method") != null)
                throw new InvalidOperationException("Codex 需要交互，请在原会话中处理。");
            return msg;
        }

        public async Task<JsonElement> Call(string method, object args, Action<JsonElement>? observe = null)
        {
            var id = ++_id;
            await Send(new { id, method, @params = args });
            while (true)
            {
                var msg = await Receive();
                if (Number(msg, "id") != id) { observe?.Invoke(msg); continue; }
                if (Field(msg, "result") is { ValueKind: JsonValueKind.Object } result) return result;
                var error = Field(msg, "error");
                if (method == "thread/resume" && Number(error, "code") == -32600 &&
                    Text(error, "message")?.Contains("already has an active writer", StringComparison.OrdinalIgnoreCase) == true)
                    throw new ActiveWriterException();
                // Never display raw server errors. They can contain paths or config values.
                throw new InvalidOperationException(method switch
                {
                    "thread/resume" => "Codex 无法载入会话，未提交压缩。请检查会话状态或在原会话中使用 /compact。",
                    "thread/compact/start" => "Codex 未接受压缩请求，请在原会话中使用 /compact。",
                    "config/value/write" => "Codex 拒绝修改，配置可能已更新。请刷新后重试。",
                    "account/rateLimits/read" => "Codex 未返回额度，请检查登录状态与网络。",
                    _ => "Codex 请求失败，请确认版本、配置与会话状态。"
                });
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (child == null) return;
            using (child)
            {
                try { child.StandardInput.Close(); } catch (IOException) { }
                using var grace = new CancellationTokenSource(1500);
                try { await child.WaitForExitAsync(grace.Token); }
                catch (OperationCanceledException)
                {
                    try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
                    catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
                }
            }
        }
    }
}
