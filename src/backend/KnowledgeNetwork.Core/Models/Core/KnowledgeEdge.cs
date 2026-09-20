using System.Text.Json.Serialization;

namespace KnowledgeNetwork.Core.Models.Core;

/// <summary>
/// First-class edge entity representing relationships between nodes
/// </summary>
public class KnowledgeEdge
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("sourceNodeId")]
    public string SourceNodeId { get; set; } = string.Empty;

    [JsonPropertyName("targetNodeId")]
    public string TargetNodeId { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("properties")]
    public Dictionary<string, object?> Properties { get; set; } = new();

    [JsonPropertyName("metrics")]
    public EdgeMetrics Metrics { get; set; } = new();

    /// <summary>
    /// Strength of the relationship (0.0 to 1.0)
    /// </summary>
    [JsonPropertyName("strength")]
    public double Strength { get; set; } = 0.5;

    /// <summary>
    /// Confidence in the relationship (0.0 to 1.0)
    /// </summary>
    [JsonPropertyName("confidence")]
    public double Confidence { get; set; } = 1.0;

    [JsonPropertyName("temporal")]
    public TemporalData Temporal { get; set; } = new();

    [JsonPropertyName("visualizationHints")]
    public EdgeVisualizationHints VisualizationHints { get; set; } = new();
}