using System.Text.Json.Serialization;

namespace DesktopHookService;

public sealed class MessageNode
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString();
    [JsonPropertyName("parent_id")] public string? ParentId { get; set; }
    [JsonPropertyName("children_ids")] public List<string> ChildrenIds { get; set; } = [];
    [JsonPropertyName("active_child_index")] public int ActiveChildIndex { get; set; }
    [JsonPropertyName("message")] public ChatMessage? Message { get; set; }
}
