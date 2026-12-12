using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CodexCockpit;

/// <summary>In-memory protocol transcripts. No process, account, or session is used.</summary>
public static class RpcTests
{
    private const string Id = "01910c36-5669-71f8-8f25-dd4fc4f05c87";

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

        static object Thread(int id, string type) => new { id, result = new { thread = new { id = Id, status = new { type } } } };
        var read = Thread(2, "idle");
        var resume = Thread(3, "idle");
        var ack = new { id = 4, result = new { } };
        var item = new { method = "item/completed", @params = new { threadId = Id, turnId = "turn", item = new { type = "contextCompaction" } } };
        static object End(string status) => new { method = "turn/completed", @params = new { threadId = Id, turn = new { id = "turn", status } } };
        foreach (var script in new[] { new[] { Thread(2, "active") }, new[] { read, Thread(3, "active") } })
        {
            rpc = Fixture(out sent, script);
            Fails(rpc.CompactAsync(Id, default));
            Check(!sent.ToString().Contains("thread/compact/start"), "busy thread");
        }
        rpc = Fixture(out sent, read, rejection);
        Fails(rpc.CompactAsync(Id, default), "/compact");
        Check(sent.ToString().Split('\n').Count(s => s.Contains("thread/resume")) == 1 &&
              !sent.ToString().Contains("thread/compact/start"), "respect writer lock");
        foreach (bool locked in new[] { false, true })
        {
            var reason = locked ? $"thread {Id} already has an active writer" : "unrelated error";
            rpc = Fixture(out sent, read, new { id = 3, error = new { code = -32600, message = reason } });
            try { rpc.CompactAsync(Id, default).GetAwaiter().GetResult(); throw new Exception("expected refusal"); }
            catch (InvalidOperationException ex)
            {
                Check((ex is ActiveWriterException) == locked, "desktop fallback only on explicit writer rejection");
                Check(!sent.ToString().Contains("thread/compact/start"), "no duplicate request after resume refusal");
            }
        }
        rpc = Fixture(out _, read, resume, ack);
        Fails(rpc.CompactAsync(Id, default)); // acknowledgement only
        rpc = Fixture(out _, read, resume, ack, End("completed"));
        Fails(rpc.CompactAsync(Id, default)); // no compaction item
        rpc = Fixture(out _, read, resume, ack, item, End("failed"));
        Fails(rpc.CompactAsync(Id, default));
        rpc = Fixture(out sent, read, resume, item, ack,
            new { method = "error", @params = new { threadId = "other", willRetry = false } },
            new { method = "error", @params = new { threadId = Id, willRetry = true } }, End("completed"));
        rpc.CompactAsync(Id, default).GetAwaiter().GetResult();
        Check(sent.ToString().Split('\n').Count(s => s.Contains("thread/compact/start")) == 1 &&
              !sent.ToString().Contains("approvalPolicy"), "one compact request with no approval override");
    }
}
