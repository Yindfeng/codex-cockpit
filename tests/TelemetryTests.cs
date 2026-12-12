using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace CodexCockpit;

public static class TelemetryTests
{
    private static void Check(bool condition, string explanation)
    {
        if (!condition) throw new InvalidOperationException("Telemetry: " + explanation);
    }

    private static string Row(string type, object payload) =>
        JsonSerializer.Serialize(new { timestamp = "2026-01-02T03:04:05Z", type, payload }) + "\n";

    private static string Count(long used, object? limits = null) => Row("event_msg", new
    {
        type = "token_count",
        info = new
        {
            last_token_usage = new { total_tokens = used, input_tokens = 99 },
            total_token_usage = new { total_tokens = 123456789 },
            model_context_window = 258400
        },
        rate_limits = limits
    });

    public static void Run()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("CodexCockpitTests-");
        try
        {
            var reader = new Telemetry(temp.FullName);
            Check(reader.Sessions().Count == 0, "absent home");
            string folder = temp.CreateSubdirectory("sessions/2026/01/02").FullName;
            string path = Path.Combine(folder, "rollout-a.jsonl");
            string index = Path.Combine(temp.FullName, "session_index.jsonl");
            string header = Row("session_meta", new { id = "a", source = "vscode", thread_source = "user" });
            var week = new { used_percent = 31.5, window_minutes = 10080, resets_at = 1800000000 };
            var five = new { used_percent = 12, window_minutes = 300, resets_at = 1799413200 };
            File.WriteAllText(path, header + Row("event_msg", new { type = "task_started" })
                + Row("turn_context", new { model = "test-model" })
                + Count(14200, new { limit_id = "codex", primary = five, secondary = week }));
            File.WriteAllText(index, """
                {"id":"a","thread_name":"Old"}
                {"id":"a","thread_name":"新名称"}
                {"id":
                """);
            File.WriteAllText(Path.Combine(folder, "agent.jsonl"),
                Row("session_meta", new { id = "b", source = new { subagent = new { } } }));
            File.WriteAllText(Path.Combine(folder, "review.jsonl"),
                Row("session_meta", new { id = "c", thread_source = "guardian_review" }));
            File.WriteAllText(Path.Combine(folder, "partial.jsonl"), "{");
            File.WriteAllText(Path.Combine(folder, "archive.jsonl.zst"), header);
            var session = reader.Sessions().Single();
            Check(session.Id == "a" && session.Title == "新名称", "latest indexed title and agent exclusion");
            string active = Path.Combine(folder, "recent.jsonl");
            File.WriteAllText(active, Row("session_meta", new { id = "recent", source = "cli" })
                + Count(400).Replace("2026-01-02", "2026-01-03"));
            File.SetLastWriteTimeUtc(active, DateTime.UnixEpoch.AddDays(5));
            File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch.AddDays(7));
            Check(reader.Sessions(1).Single().Id == "recent", "event timestamps take precedence over stale NTFS times");
            File.Delete(active);
            var r = reader.Read(session);
            Check(r.Used == 14200 && r.Window == 258400 && r.Model == "test-model",
                "last request usage, not cumulative or input-only usage");
            Check(r.Busy && !r.Compacting && r.At == DateTimeOffset.Parse("2026-01-02T03:04:05Z"), "busy and timestamp");
            Check(r.Weekly?.UsedPercent == 31.5 && r.Weekly.ResetsAt?.ToUnixTimeSeconds() == 1800000000
                && r.Short?.Minutes == 300, "secondary weekly plus short window");
            File.AppendAllText(path, Row("event_msg", new { type = "item_started", item = new { type = "ContextCompaction" } }));
            Check(reader.Read(session).Compacting, "started compaction");
            File.AppendAllText(path, Row("compacted", new { replacement_history = new string('x', 500000) }));
            Check(reader.Read(session) is { Used: null, Compacting: false, Busy: true }, "no stale usage after compaction");
            File.AppendAllText(path, Count(3800, new { primary = week }) +
                Row("event_msg", new { type = "item_completed", item = new { type = "ContextCompaction" } }) +
                Row("event_msg", new { type = "task_complete" }));
            r = reader.Read(session);
            Check(r.CompactionCompleted == DateTimeOffset.Parse("2026-01-02T03:04:05Z"), "desktop compaction receipt");
            Check(r is { Used: 3800, Busy: false, Compacting: false, Short: null, Weekly.Minutes: 10080 },
                "updated usage and primary weekly window");
            Check(new Telemetry(temp.FullName).Read(session) == r, "cold reverse scan and incremental scan agree");
            var rpcSession = session with { Path = @"\\?\" + path };
            Check(new Telemetry(temp.FullName).Read(rpcSession) == r, "extended Windows path from thread/read");
            Check(reader.Read(rpcSession with { Id = "different" }).Used == null, "extended path still verifies thread id");
            string outside = Path.Combine(temp.FullName, "outside.jsonl");
            File.Copy(path, outside);
            Check(reader.Read(session with { Path = @"\\?\" + Path.Combine(temp.FullName, "sessions", "..", "outside.jsonl") })
                .Used == null, "extended path cannot escape sessions");
            string next = Count(4300, new { limit_id = "other", primary = five });
            File.AppendAllText(path, "{junk}\n" + next[..80]);
            Check(reader.Read(session).Used == 3800, "partial line");
            File.AppendAllText(path, next[80..]);
            Check(reader.Read(session) is { Used: 4300, Short: null, Weekly.Minutes: 10080 },
                "completed line, unrelated limit ignored");
            File.AppendAllText(path, Row("event_msg", new { type = "task_started" })
                + Row("event_msg", new { type = "turn_aborted" }));
            Check(!reader.Read(session).Busy, "aborted turn");
            File.WriteAllText(path, header + Row("event_msg", new { type = "user_message", message = "private prompt" })
                + Count(0, new { primary = five }));
            File.Delete(index);
            r = reader.Read(session);
            Check(r is { Used: 0, Weekly: null, Short.Minutes: 300, Model: null }, "file truncation, short only");
            Check(!reader.Sessions().Single().Title.Contains("private"), "no user prompt fallback");
            Check(reader.Read(session with { Id = "different" }).Used == null, "mismatched identity");
            // Put the usage row across a block boundary, behind a large tool result.
            File.AppendAllText(path, new string(' ', 128 * 1024 - 64) + "\n"
                + Row("response_item", new { output = new string('x', 512 * 1024 - 56) }));
            Check(new Telemetry(temp.FullName).Read(session).Used == 0, "bounded large-row scan");
            File.Delete(path);
            Check(reader.Read(session).Used == null, "removed session");
        }
        finally { temp.Delete(recursive: true); }
    }
}
