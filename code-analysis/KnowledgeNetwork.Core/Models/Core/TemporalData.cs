using System.Text.Json.Serialization;

namespace KnowledgeNetwork.Core.Models.Core;

public class TemporalData
{
    [JsonPropertyName("created")]
    public DateTime Created { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("lastModified")]
    public DateTime LastModified { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("lastAccessed")]
    public DateTime? LastAccessed { get; set; }

    /// <summary>
    /// Time-to-live in seconds (optional)
    /// </summary>
    [JsonPropertyName("ttlSeconds")]
    public int? TtlSeconds { get; set; }
}