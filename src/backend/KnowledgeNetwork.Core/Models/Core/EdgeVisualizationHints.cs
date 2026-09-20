using System.Text.Json.Serialization;

namespace KnowledgeNetwork.Core.Models.Core;

public class EdgeVisualizationHints
{
    [JsonPropertyName("lineStyle")]
    public string LineStyle { get; set; } = "solid"; // solid, dashed, dotted

    [JsonPropertyName("color")]
    public string? Color { get; set; }

    [JsonPropertyName("thickness")]
    public double Thickness { get; set; } = 1.0;

    /// <summary>
    /// Arrow style at the target end
    /// </summary>
    [JsonPropertyName("arrowStyle")]
    public string ArrowStyle { get; set; } = "triangle"; // triangle, circle, diamond, none

    [JsonPropertyName("curved")]
    public bool Curved { get; set; } = false;

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("labelPosition")]
    public string LabelPosition { get; set; } = "center"; // center, start, end, hidden

    [JsonPropertyName("animation")]
    public string? Animation { get; set; } // flow, pulse, none
}