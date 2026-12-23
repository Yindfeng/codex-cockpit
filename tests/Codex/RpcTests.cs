using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CodexCockpit;

/// <summary>In-memory protocol transcripts. No process, account, or session is used.</summary>
public static class RpcTests
{
    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception("RPC test failed: " + name);
    }

    private static CodexRpc Fixture(out StringWriter sent, params object[] replies)
    {
        sent = new StringWriter();
        var transcript = replies.Prepend(new { id = 1, result = new { } });
        return new CodexRpc(new StringReader(string.Join("\n", transcript.Select(r => JsonSerializer.Serialize(r)))), sent);
    }

    private static void Fails(Task task, string? expected = null)
    {
        try { task.GetAwaiter().GetResult(); }
        catch (InvalidOperationException e)
        {
            Check(!e.Message.Contains("raw_private_message"), "server diagnostics stay private");
            Check(expected == null || e.Message.Contains(expected), "actionable error");
            return;
        }
        throw new Exception("RPC unexpectedly succeeded");
    }

    public static void Run()
    {
        var weekly = new { usedPercent = 32.2, windowDurationMins = 10080, resetsAt = 1800000000 };
        var fiveHours = new { usedPercent = 6, windowDurationMins = 300 };
        var rpc = Fixture(out var sent, new { id = 2, result = new
        {
            rateLimits = new { limitId = "other", primary = weekly },
            rateLimitsByLimitId = new { codex = new { primary = fiveHours, secondary = weekly } }
        } });
        var limits = rpc.LimitsAsync(default).GetAwaiter().GetResult();
        Check(limits.Weekly?.ResetsAt?.ToUnixTimeSeconds() == weekly.resetsAt &&
              limits.Short is { Minutes: 300, UsedPercent: 6, ResetsAt: null }, "duration and bucket selection");
        rpc = Fixture(out _, new { id = 2, result = new { rateLimits = new { primary = weekly } } });
        limits = rpc.LimitsAsync(default).GetAwaiter().GetResult();
        Check(limits.Weekly?.UsedPercent == weekly.usedPercent && limits.Short == null, "primary weekly");
        rpc = Fixture(out _, new { id = 2, result = new { rateLimits = new { limitId = "other", primary = weekly } } });
        Check(rpc.LimitsAsync(default).GetAwaiter().GetResult() == (null, null), "unrelated limit ignored");

        var layer = new { id = 2, result = new { layers = new[] { new { name = new { type = "user" }, version = "v1" } } } };
        rpc = Fixture(out _, new { id = 2, result = new { config = new { model_auto_compact_token_limit = 89000 } } });
        Check(rpc.ReadLimitAsync(default).GetAwaiter().GetResult() == 89000, "read configured value");
        rpc = Fixture(out _, new { id = 2, result = new { } });
        Fails(rpc.ReadLimitAsync(default));
        foreach (long? limit in new long?[] { 200000, null })
        {
            rpc = Fixture(out sent, layer, new { id = 3, result = new { status = "ok" } },
                new { id = 4, result = new { config = new { model_auto_compact_token_limit = limit } } });
            rpc.WriteLimitAsync(limit, default).GetAwaiter().GetResult();
            string line = sent.ToString().Split('\n').Single(s => s.Contains("config/value/write"));
            var args = JsonSerializer.Deserialize<JsonElement>(line).GetProperty("params");
            Check(args.GetProperty("keyPath").GetString() == "model_auto_compact_token_limit"
                && args.GetProperty("expectedVersion").GetString() == "v1"
                && args.GetProperty("value").Deserialize<long?>() == limit
                && args.GetProperty("mergeStrategy").GetString() == "replace", "single versioned write/reset");
        }
        var rejection = new { id = 3, error = new { code = -32600, message = "raw_private_message" } };
        rpc = Fixture(out sent, layer, rejection);
        Fails(rpc.WriteLimitAsync(100000, default));
        Check(sent.ToString().Split('\n').Count(s => s.Contains("config/value/write")) == 1, "no write retry");
    }
}
