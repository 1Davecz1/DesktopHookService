using System.Text.Json.Serialization;

namespace DesktopHookService;

// ---- What the app keeps in memory and in saved_chats\*.json ---------------------------------------

public class ChatMessage
{
    [JsonPropertyName("message_id")] public string Id { get; set; } = Guid.NewGuid().ToString();
    [JsonPropertyName("role")] public string Role { get; set; } = "user";        // "user" or "assistant"
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("model")] public string? Model { get; set; }               // "claude" or "codex"
    [JsonPropertyName("images")] public List<string> Images { get; set; } = new(); // file names in Data\in
    [JsonPropertyName("file_attachments")] public List<FileAttachment> Files { get; set; } = new();
    [JsonPropertyName("relay_reply_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RelayReplyId { get; set; }
    [JsonPropertyName("model_used")] public string? ModelUsed { get; set; }
    [JsonPropertyName("duration_ms")] public long? DurationMs { get; set; }
    [JsonPropertyName("starts_fresh_context")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StartsFreshContext { get; set; }
    [JsonPropertyName("is_error")] public bool IsError { get; set; }             // shown, but not sent back as context
    [JsonPropertyName("usage")] public RelayUsage? Usage { get; set; }           // exact token counts of an answer
    [JsonPropertyName("time")] public DateTime Time { get; set; } = DateTime.Now;
}

// A text or code file attached to a message. The content travels with it, so follow-up questions still see it.
public class FileAttachment
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("size_bytes")] public long SizeBytes { get; set; }
    [JsonPropertyName("metadata_only")] public bool MetadataOnly { get; set; }
    [JsonPropertyName("path")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FilePath { get; set; }
}

public class ChatSession
{
    [JsonPropertyName("project_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProjectId { get; set; }
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString();
    [JsonPropertyName("title")] public string Title { get; set; } = "New chat";
    [JsonPropertyName("is_pinned")] public bool IsPinned { get; set; }
    [JsonPropertyName("created_at")] public DateTime CreatedAt { get; set; } = DateTime.Now;
    [JsonPropertyName("updated_at")] public DateTime UpdatedAt { get; set; } = DateTime.Now; // last message
    [JsonPropertyName("model")] public string Model { get; set; } = "claude";
    [JsonPropertyName("model_id")] public string? ModelId { get; set; }          // exact model, e.g. "sonnet-5.5"
    [JsonPropertyName("effort")] public string? Effort { get; set; }             // "low", "medium" or "high"
    [JsonPropertyName("max_tokens")] public int MaxTokens { get; set; } = 300;   // 300 concise, 2000 detailed
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = new();

    [JsonPropertyName("pending_title_request")] public string? PendingTitleRequest { get; set; }
    [JsonPropertyName("message_nodes")] public List<MessageNode> MessageNodes { get; set; } = [];
    [JsonIgnore] public bool IsTemporary { get; set; }
    [JsonIgnore] public string? SearchSnippet { get; set; } // why the sidebar search matched
    [JsonIgnore] public string DisplayTitle => IsTemporary ? $"{Title} · Temporary" : Title;
    // Used by the sidebar.
    [JsonIgnore] public string Subtitle => SearchSnippet ?? (IsTemporary ? $"Temporary · {UpdatedAt:dd.MM HH:mm}" : $"{EngineNames.Label(Model)} · {UpdatedAt:dd.MM HH:mm}");
    [JsonIgnore] public string PinMark => IsPinned ? "📌 " : "";
    [JsonIgnore] public string PinMenuText => IsPinned ? "Unpin" : "Pin to Top";
}

// ---- Files exchanged with HomeServer (snake_case JSON) --------------------------------------------

public class RelayMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("images")] public List<string> Images { get; set; } = new();
    [JsonPropertyName("file_attachments")] public List<FileAttachment> Files { get; set; } = new();
}

public class RelayRequest
{
    [JsonPropertyName("auto_title")] public bool AutoTitle { get; set; }
    [JsonPropertyName("image_data")] public Dictionary<string, string> ImageData { get; } = new();
    [JsonPropertyName("allow_fallback")] public bool AllowFallback { get; set; }
    [JsonPropertyName("fallback_provider")] public string? FallbackProvider { get; set; }
    [JsonPropertyName("temporary")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Temporary { get; set; }
    [JsonPropertyName("app_context")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AppContext { get; set; }
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("requestId")] public string RequestId => Id;
    [JsonPropertyName("provider")] public string Provider { get; set; } = "claude"; // engine: "claude" or "codex"
    [JsonPropertyName("model")] public string Model { get; set; } = "";             // model tag, e.g. "sonnet-5.5"
    [JsonPropertyName("effort")] public string Effort { get; set; } = "medium";
    [JsonPropertyName("maxTokens")] public int MaxTokens { get; set; } = 300;
    [JsonPropertyName("timestamp")] public string Timestamp => DateTimeOffset.FromUnixTimeMilliseconds(Created).ToString("o");
    [JsonPropertyName("conversation_id")] public string ConversationId { get; set; } = "";
    // Same id for the whole chat: HomeServer keeps the conversation under Data\history\<sessionId>.json.
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = "";
    [JsonPropertyName("is_continuation")] public bool IsContinuation { get; set; }
    [JsonPropertyName("previous_reply_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousReplyId { get; set; }
    [JsonPropertyName("system_directive")] public string SystemDirective =>
        "System Directive: Output minimal, direct code and concise answers only. Exclude greetings, conversational pleasantries, preamble filler, and closing summaries.";
    [JsonPropertyName("messages")] public List<RelayMessage> Messages { get; set; } = new();
    [JsonPropertyName("images")] public List<string> Images { get; set; } = new();
    [JsonPropertyName("created")] public long Created { get; set; } // unix ms, so old requests can't be replayed
}

internal static class EngineNames
{
    public static string Label(string? model) => model switch
    {
        "devrelay" => "DesktopHookService Help",
        "codex" => "ChatGPT Codex",
        "basic" => "ChatGPT (Basic)",
        "gemini" => "Gemini",
        "groq" => "Groq",
        _ => "Claude Code"
    };
}

public class RelayUsage
{
    [JsonPropertyName("totalTokens")] public long? TotalTokens { get; set; }
    [JsonPropertyName("input_tokens")] public long InputTokens { get; set; }
    [JsonPropertyName("output_tokens")] public long OutputTokens { get; set; }
    [JsonPropertyName("cached_input_tokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? CachedInputTokens { get; set; }
    [JsonPropertyName("cost_usd")] public double CostUsd { get; set; }
}

public class RelayResponse
{
    [JsonPropertyName("images")] public List<ReplyImage>? Images { get; set; }
    [JsonIgnore] public List<string> SavedImages { get; } = new();
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";   // "done" or "error"
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("engine_status")] public string? EngineStatus { get; set; }
    [JsonPropertyName("usage")] public RelayUsage? Usage { get; set; }
    [JsonPropertyName("modelUsed")] public string? ModelUsed { get; set; }
    [JsonPropertyName("duration_ms")] public long DurationMs { get; set; }
}

public class ReplyImage
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("data")] public string Data { get; set; } = "";
}

public class ProcessStatus
{
    [JsonPropertyName("claude_active")] public bool ClaudeActive { get; set; }
    [JsonPropertyName("codex_active")] public bool CodexActive { get; set; }
    [JsonPropertyName("claude_jobs")] public int ClaudeJobs { get; set; }
    [JsonPropertyName("codex_jobs")] public int CodexJobs { get; set; }
    [JsonPropertyName("check_ok")] public bool CheckOk { get; set; } = true; // false = the process list couldn't be read
}

public class Heartbeat
{
    [JsonPropertyName("engines")] public EngineAvailability? Engines { get; set; }
    [JsonPropertyName("server_host")] public string? ServerHost { get; set; }
    [JsonPropertyName("activePid")] public int? ActivePid { get; set; }
    [JsonPropertyName("cpuUsage")] public double? CpuUsage { get; set; }
    [JsonPropertyName("memoryMb")] public double? MemoryMb { get; set; }
    [JsonPropertyName("queueLatencyMs")] public long? QueueLatencyMs { get; set; }
    [JsonPropertyName("activeRequestId")] public string? ActiveRequestId { get; set; }
    [JsonPropertyName("server_pid")] public int? ServerPid { get; set; }
    [JsonPropertyName("server_started")] public long? ServerStarted { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
    [JsonPropertyName("processes")] public ProcessStatus Processes { get; set; } = new();
    [JsonPropertyName("is_processing")] public bool IsProcessing { get; set; }
    [JsonPropertyName("encrypted")] public bool? Encrypted { get; set; }
    [JsonPropertyName("temporary_chats")] public bool TemporaryChats { get; set; }
    [JsonPropertyName("key_id")] public string? KeyId { get; set; }
    [JsonPropertyName("diagnostics")] public ServerDiagnostics? Diagnostics { get; set; }
}

public class EngineAvailability
{
    [JsonPropertyName("gemini")] public bool Gemini { get; set; }
    [JsonPropertyName("groq")] public bool Groq { get; set; }
}

public class EngineDiagnostic
{
    [JsonPropertyName("ok")] public bool Ok { get; set; } = true;
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public class ServerDiagnostics
{
    [JsonPropertyName("claude")] public EngineDiagnostic? Claude { get; set; }
    [JsonPropertyName("codex")] public EngineDiagnostic? Codex { get; set; }
}

public class EngineUsage
{
    [JsonPropertyName("usage_today")] public string UsageToday { get; set; } = "-";
    [JsonPropertyName("status")] public string Status { get; set; } = "Unknown";
    [JsonPropertyName("requests")] public int Requests { get; set; }
    [JsonPropertyName("errors")] public int Errors { get; set; }
    [JsonPropertyName("input_tokens")] public long InputTokens { get; set; }
    [JsonPropertyName("output_tokens")] public long OutputTokens { get; set; }
    [JsonPropertyName("cost_usd")] public double CostUsd { get; set; }
    [JsonPropertyName("last_used")] public long? LastUsed { get; set; }
    [JsonPropertyName("last_error")] public string? LastError { get; set; }
    [JsonPropertyName("cli_found")] public bool CliFound { get; set; }
}

public class UsageFile
{
    [JsonPropertyName("date")] public string Date { get; set; } = "";
    [JsonPropertyName("claude")] public EngineUsage Claude { get; set; } = new();
    [JsonPropertyName("codex")] public EngineUsage Codex { get; set; } = new();
}
