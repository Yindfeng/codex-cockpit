using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace CodexCockpit;

public sealed record SessionInfo(string Id, string Title, string Model, string Path, DateTime UpdatedUtc);
public sealed record Quota(double UsedPercent, DateTimeOffset? ResetsAt, int Minutes);
public sealed record Reading(long? Used, long? Window, Quota? Weekly, Quota? Short,
    DateTimeOffset? At, bool Busy, bool Compacting, string? Model)
{
    internal DateTimeOffset? CompactionCompleted { get; init; }
}

/// <summary>Single-reader, read-only view of local Codex rollout files.</summary>
public sealed class Telemetry
{
    private readonly string _root;
    private readonly FileInfo _index;
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Header> _headers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Snapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (long Size, DateTime Modified, DateTime Active)> _activity =
        new(StringComparer.OrdinalIgnoreCase);
    private (long, DateTime)? _indexStamp;
    private sealed record Header(string Id, string? Title, string? Model, bool Agent, DateTime CreatedUtc);
    private sealed record Snapshot(long Length, DateTime Updated, DateTime Created, bool Complete, Reading Data);

    public Telemetry(string home)
    {
        _root = Path.GetFullPath(Path.Combine(SessionPath(home), "sessions"));
        _index = new FileInfo(Path.Combine(home, "session_index.jsonl"));
    }

    // Windows thread/read can return an extended drive or UNC path. Convert it
    // before resolving ".." and checking containment against the sessions root.
    private static string SessionPath(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path[8..];
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) && path.Length >= 7 &&
            char.IsAsciiLetter(path[4]) && path[5] == ':' && path[6] == '\\') return path[4..];
        return path;
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static JsonElement Get(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var v) ? v : default;

    private static string? Text(JsonElement obj, string key) =>
        Get(obj, key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    private static long? Number(JsonElement obj, string key) =>
        Get(obj, key) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out long n) ? n : null;

    private static string? Title(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim().Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
        return name.Length <= 120 ? name : name[..119] + "…";
    }

    private void RefreshIndex()
    {
        _index.Refresh();
        if (!_index.Exists) { _names.Clear(); _indexStamp = null; return; }
        var stamp = (_index.Length, _index.LastWriteTimeUtc);
        if (_indexStamp == stamp) return;
        using var stream = Open(_index.FullName);
        // A recent index entry supersedes previous names for the same thread.
        stream.Position = Math.Max(0, stream.Length - 8 * 1024 * 1024);
        using var reader = new StreamReader(stream);
        _names.Clear();
        while (reader.ReadLine() is string line)
        {
            try
            {
                using var row = JsonDocument.Parse(line);
                var r = row.RootElement;
                if (Text(r, "id") is string id && Title(Text(r, "thread_name")) is string title)
                    _names[id] = title;
            }
            catch (JsonException) { /* A concurrent append can end on a partial row. */ }
        }
        _indexStamp = stamp;
    }

    private Header? ReadHeader(FileInfo file)
    {
        if (_headers.TryGetValue(file.FullName, out var known) && known.CreatedUtc == file.CreationTimeUtc)
            return known;
        using var stream = Open(file.FullName);
        using var reader = new StreamReader(stream);
        if (reader.ReadLine() is not string line) return null;
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        var p = Get(root, "payload");
        if (Text(root, "type") != "session_meta" || Text(p, "id") is not { Length: > 0 } id) return null;
        bool agent = Text(p, "thread_source") is "subagent" or "guardian_review" ||
            Text(p, "source") is "subagent" or "guardian" ||
            Get(Get(p, "source"), "subagent").ValueKind != JsonValueKind.Undefined ||
            Text(p, "parent_thread_id") != null || Text(p, "agent_path") != null;
        // Avoid falling back to user messages, previews, cwd, or other personal content.
        var title = Title(Text(p, "thread_name") ?? Text(p, "name"));
        return _headers[file.FullName] = new Header(id, title, Text(p, "model"), agent, file.CreationTimeUtc);
    }

    private DateTime LastActivity(FileInfo file)
    {
        // On Windows Codex can hold a rollout open for an entire session. LastWriteTime
        // stays stale until close, even while the file is growing. Check the last event.
        _activity.TryGetValue(file.FullName, out var last);
        if (last.Size == file.Length && last.Modified == file.LastWriteTimeUtc) return last.Active;
        using var stream = Open(file.FullName);
        int size = (int)Math.Min(16384, file.Length);
        stream.Position = file.Length - size;
        var tail = _buffer.AsSpan(0, size);
        stream.ReadExactly(tail);
        DateTime active = file.LastWriteTimeUtc;
        while (tail.Length > 0)
        {
            int start = tail.LastIndexOf((byte)'\n') + 1;
            if (start == 0 && size < file.Length) break;
            var line = tail[start..];
            tail = tail[..Math.Max(0, start - 1)];
            if (line.IsEmpty) continue;
            try
            {
                var json = new Utf8JsonReader(line);
                if (json.Read() && json.TokenType == JsonTokenType.StartObject
                    && json.Read() && json.TokenType == JsonTokenType.PropertyName && json.ValueTextEquals("timestamp")
                    && json.Read() && json.TokenType == JsonTokenType.String && json.TryGetDateTimeOffset(out var stamp))
                {
                    if (stamp.UtcDateTime > active) active = stamp.UtcDateTime;
                    break;
                }
            }
            catch (JsonException) { }
        }
        if (last.Size > 0 && file.Length > last.Size && active <= last.Active)
            active = last.Active;
        _activity[file.FullName] = (file.Length, file.LastWriteTimeUtc, active);
        return active;
    }

    public IReadOnlyList<SessionInfo> Sessions(int limit = 80)
    {
        var result = new List<SessionInfo>();
        if (limit <= 0 || !Directory.Exists(_root)) return result;
        try
        {
            try { RefreshIndex(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var options = new EnumerationOptions { RecurseSubdirectories = true,
                IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in new DirectoryInfo(_root).EnumerateFiles("*.jsonl", options)
                .OrderByDescending(f => f.LastWriteTimeUtc))
            {
                try
                {
                    if (ReadHeader(file) is not { Agent: false } h || !ids.Add(h.Id)) continue;
                    var title = _names.GetValueOrDefault(h.Id) ?? h.Title ?? $"Codex · {h.Id[^Math.Min(h.Id.Length, 8)..]}";
                    string? model = _snapshots.GetValueOrDefault(file.FullName)?.Data.Model ?? h.Model;
                    result.Add(new SessionInfo(h.Id, title, model ?? "", file.FullName, LastActivity(file)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return result.OrderByDescending(s => s.UpdatedUtc).Take(limit).ToArray();
    }

    public Reading Read(SessionInfo session)
    {
        var empty = new Reading(null, null, null, null, null, false, false, null);
        try
        {
            var file = new FileInfo(SessionPath(session.Path));
            if (!file.FullName.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || !file.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase) || !file.Exists
                || file.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || ReadHeader(file) is not { Agent: false } header || header.Id != session.Id) return empty;
            var old = _snapshots.GetValueOrDefault(file.FullName);
            if (old?.Created != file.CreationTimeUtc) old = null;
            if (old?.Length == file.Length && old.Updated == file.LastWriteTimeUtc) return old.Data;
            using var stream = Open(file.FullName);
            var length = stream.Length;
            // Re-scan after truncations or a partially written tail. Normal polls read only new rows.
            if (old == null || !old.Complete || old.Length >= length) old = null;
            long from = Math.Max(old?.Length ?? 0, length - MaxTail);
            var search = new Search();
            bool complete = Scan(stream, from, length, search);
            var previous = old?.Length == from ? old.Data : null;
            var data = search.Finish(previous, header.Model, from > 0 && previous == null);
            _snapshots[file.FullName] = new Snapshot(length, file.LastWriteTimeUtc, file.CreationTimeUtc, complete, data);
            return data;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return empty;
        }
    }

    // Multimedia/tool output rows can be tens of MB. Walk backwards in fixed-size blocks,
    // and never materialize a large message or replacement_history in memory.
    private const int Block = 128 * 1024;
    private const long MaxTail = 96L * 1024 * 1024;
    private readonly byte[] _buffer = new byte[Block];
    private readonly byte[] _crossing = new byte[Block];

    private bool Scan(FileStream stream, long from, long length, Search search)
    {
        long end = length;
        bool complete = false;
        for (long pos = length; pos > from && !search.Done;)
        {
            long start = Math.Max(from, pos - Block);
            stream.Position = start;
            var block = _buffer.AsSpan(0, (int)(pos - start));
            stream.ReadExactly(block);
            if (pos == length) complete = block[^1] == '\n';
            int cursor = block.Length;
            while (cursor > 0 && !search.Done)
            {
                int newline = block[..cursor].LastIndexOf((byte)'\n');
                if (newline < 0 && start > from) break;
                long rowStart = start + newline + 1;
                int size = (int)Math.Min(Block, end - rowStart);
                if (size > 0)
                {
                    if (rowStart + size <= pos)
                        search.Accept(block.Slice(newline + 1, size));
                    else
                    {
                        stream.Position = rowStart;
                        stream.ReadExactly(_crossing.AsSpan(0, size));
                        search.Accept(_crossing.AsSpan(0, size));
                    }
                }
                cursor = newline;
                end = rowStart - 1;
            }
            pos = start;
        }
        return complete;
    }

    private sealed class Search
    {
        private long? _used, _window;
        private DateTimeOffset? _at, _completion;
        private string? _model;
        private Quota? _weekly, _short;
        private bool? _busy, _compacting;
        private bool _limits, _compacted;
        public bool Done => _used != null && _window != null && _model != null && _busy != null && _limits;

        public Reading Finish(Reading? prev, string? model, bool clipped) =>
            new(_used ?? (_compacted ? null : prev?.Used), _window ?? prev?.Window,
                _limits ? _weekly : prev?.Weekly, _limits ? _short : prev?.Short,
                _used.HasValue || _compacted ? _at : prev?.At,
                _busy ?? prev?.Busy ?? clipped, _compacting ?? prev?.Compacting ?? false, _model ?? prev?.Model ?? model)
            { CompactionCompleted = _completion ?? prev?.CompactionCompleted };

        public void Accept(ReadOnlySpan<byte> line)
        {
            var prefix = line[..Math.Min(line.Length, 256)];
            if (prefix.IndexOf("\"event_msg\""u8) < 0 && prefix.IndexOf("\"turn_context\""u8) < 0
                && prefix.IndexOf("\"token_usage_record\""u8) < 0 && prefix.IndexOf("\"compacted\""u8) < 0) return;
            try
            {
                // A compacted record often contains the whole retained conversation.
                // Read just its top-level type to recognize it, even for oversized rows.
                var reader = new Utf8JsonReader(line);
                while (reader.Read())
                {
                    if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName
                        || !reader.ValueTextEquals("type") || !reader.Read()) continue;
                    if (reader.TokenType == JsonTokenType.String && reader.ValueTextEquals("compacted"))
                    {
                        _compacted = true;
                        _compacting ??= false;
                        return;
                    }
                    break;
                }
                reader = new Utf8JsonReader(line);
                using var doc = JsonDocument.ParseValue(ref reader);
                var r = doc.RootElement;
                var p = Get(r, "payload");
                switch (Text(r, "type"))
                {
                    case "turn_context" or "token_usage_record": _model ??= Text(p, "model"); return;
                    case "event_msg": Event(r, p); return;
                }
            }
            catch (JsonException) { /* Incomplete, oversized or malformed JSONL row. */ }
        }

        private void Event(JsonElement r, JsonElement p)
        {
            string? kind = Text(p, "type");
            switch (kind)
            {
                case "task_started" or "turn_started":
                    _busy ??= true;
                    _compacting ??= false;
                    if (Number(p, "model_context_window") is > 0 and long w) _window ??= w;
                    break;
                case "task_complete" or "turn_complete" or "turn_completed" or "turn_aborted"
                    or "turn_failed" or "task_aborted" or "shutdown_complete":
                    _busy ??= false;
                    _compacting ??= false;
                    break;
                case "item_started" or "item_completed":
                    if (Text(Get(p, "item"), "type") is "ContextCompaction" or "contextCompaction" or "context_compaction")
                    {
                        _compacting ??= kind == "item_started";
                        if (kind == "item_completed" && DateTimeOffset.TryParse(Text(r, "timestamp"), out var end))
                            _completion ??= end;
                    }
                    break;
                case "compaction_started" or "context_compaction_started": _compacting ??= true; break;
                case "compaction_completed" or "context_compacted":
                    _compacting ??= false;
                    if (DateTimeOffset.TryParse(Text(r, "timestamp"), out var completed)) _completion ??= completed;
                    break;
                case "thread_settings_applied": _model ??= Text(Get(p, "thread_settings"), "model"); break;
                case "token_count":
                    var info = Get(p, "info");
                    // Total usage across all requests double-counts reused context.
                    if (!_compacted && _used == null && Number(Get(info, "last_token_usage"), "total_tokens") is >= 0 and long n)
                    {
                        _used = n;
                        if (Get(r, "timestamp") is { ValueKind: JsonValueKind.String } time
                            && time.TryGetDateTimeOffset(out var stamp)) _at = stamp;
                    }
                    if (Number(info, "model_context_window") is > 0 and long window) _window ??= window;
                    if (!_limits && Get(p, "rate_limits") is { ValueKind: JsonValueKind.Object } limits
                        && Text(limits, "limit_id") is null or "codex")
                    {
                        _limits = true;
                        ParseQuota(Get(limits, "primary"));
                        ParseQuota(Get(limits, "secondary"));
                    }
                    break;
            }
        }

        private void ParseQuota(JsonElement obj)
        {
            if (Number(obj, "window_minutes") is not (> 0 and <= int.MaxValue and long minutes)
                || Get(obj, "used_percent") is not { ValueKind: JsonValueKind.Number } percent
                || !percent.TryGetDouble(out double used) || !double.IsFinite(used) || used < 0) return;
            DateTimeOffset? reset = Number(obj, "resets_at") is > 0 and <= 253402300799 and long seconds
                ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
            var quota = new Quota(used, reset, (int)minutes);
            if (minutes == 10080) _weekly = quota;
            else if (minutes < 10080 && (_short == null || minutes < _short.Minutes)) _short = quota;
        }
    }
}
