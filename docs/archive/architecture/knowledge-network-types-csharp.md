# Knowledge Network - Unified Node Types (C#)

## Overview
This document defines the C# type system for Knowledge Network's unified node-based visualization. These types mirror the TypeScript definitions to ensure seamless communication between backend and frontend.

## Core Node Structure

### KnowledgeNode
The fundamental unit of the knowledge graph. Everything is a node.

```csharp
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace KnowledgeNetwork.Core.Models
{
    /// <summary>
    /// Core node that represents everything in the knowledge graph
    /// </summary>
    public class KnowledgeNode
    {
        // Identity
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("type")]
        public NodeType Type { get; set; } = new();

        [JsonPropertyName("label")]
        public string Label { get; set; } = string.Empty;

        // Recursive structure - nodes contain references to other nodes
        [JsonPropertyName("contains")]
        public List<NodeReference> Contains { get; set; } = new();

        // Edge references
        [JsonPropertyName("incomingEdges")]
        public List<string> IncomingEdges { get; set; } = new();
        
        [JsonPropertyName("outgoingEdges")]
        public List<string> OutgoingEdges { get; set; } = new();

        // Flexible metadata
        [JsonPropertyName("properties")]
        public Dictionary<string, object?> Properties { get; set; } = new();

        [JsonPropertyName("metrics")]
        public NodeMetrics Metrics { get; set; } = new();

        // Visualization hints
        [JsonPropertyName("visualization")]
        public VisualizationHints Visualization { get; set; } = new();

        // Node characteristics
        [JsonPropertyName("isView")]
        public bool IsView { get; set; }

        [JsonPropertyName("isPersisted")]
        public bool IsPersisted { get; set; }

        [JsonPropertyName("sourceLanguage")]
        public string? SourceLanguage { get; set; }
    }
}
```

### NodeType
Hierarchical type system supporting universal concepts, language-specific details, and custom classifications.

```csharp
namespace KnowledgeNetwork.Core.Models
{
    public class NodeType
    {
        [JsonPropertyName("primary")]
        public string Primary { get; set; } = PrimaryNodeType.Unknown;

        [JsonPropertyName("secondary")]
        public string? Secondary { get; set; }

        [JsonPropertyName("custom")]
        public string? Custom { get; set; }
    }
}
```

### NodeReference
Reference to another node within the contains relationship.

```csharp
namespace KnowledgeNetwork.Core.Models
{
    public class NodeReference
    {
        [JsonPropertyName("nodeId")]
        public string NodeId { get; set; } = string.Empty;

        [JsonPropertyName("role")]
        public string? Role { get; set; }

        [JsonPropertyName("order")]
        public int? Order { get; set; }
    }
}
```

### KnowledgeEdge
First-class edge entity representing relationships between nodes.

```csharp
namespace KnowledgeNetwork.Core.Models
{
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

        [JsonPropertyName("properties")]
        public Dictionary<string, object?> Properties { get; set; } = new();

        [JsonPropertyName("metrics")]
        public EdgeMetrics Metrics { get; set; } = new();

        [JsonPropertyName("strength")]
        public double Strength { get; set; } = 0.5;

        [JsonPropertyName("confidence")]
        public double Confidence { get; set; } = 1.0;

        [JsonPropertyName("temporal")]
        public TemporalData Temporal { get; set; } = new();
    }

    public class EdgeMetrics
    {
        [JsonPropertyName("frequency")]
        public int? Frequency { get; set; }

        [JsonPropertyName("weight")]
        public double? Weight { get; set; }

        [JsonPropertyName("performance")]
        public int? Performance { get; set; }

        [JsonPropertyName("quality")]
        public double? Quality { get; set; }
    }

    public class TemporalData
    {
        [JsonPropertyName("created")]
        public string Created { get; set; } = DateTime.UtcNow.ToString("O");

        [JsonPropertyName("lastModified")]
        public string LastModified { get; set; } = DateTime.UtcNow.ToString("O");

        [JsonPropertyName("lastAccessed")]
        public string? LastAccessed { get; set; }

        [JsonPropertyName("ttl")]
        public int? TTL { get; set; }
    }

    public class RelationshipType
    {
        [JsonPropertyName("forward")]
        public string Forward { get; set; } = string.Empty;

        [JsonPropertyName("reverse")]
        public string Reverse { get; set; } = string.Empty;

        [JsonPropertyName("category")]
        public string Category { get; set; } = string.Empty;
    }
}
```

### NodeMetrics
Quantitative measurements for nodes.

```csharp
namespace KnowledgeNetwork.Core.Models
{
    public class NodeMetrics
    {
        [JsonPropertyName("linesOfCode")]
        public int? LinesOfCode { get; set; }

        [JsonPropertyName("complexity")]
        public int? Complexity { get; set; }

        [JsonPropertyName("nodeCount")]
        public int? NodeCount { get; set; }

        [JsonPropertyName("edgeCount")]
        public int? EdgeCount { get; set; }

        [JsonPropertyName("depth")]
        public int? Depth { get; set; }

        [JsonPropertyName("customMetrics")]
        public Dictionary<string, object?>? CustomMetrics { get; set; }
    }
}
```

### VisualizationHints
Hints for rendering the node in visualizations.

```csharp
namespace KnowledgeNetwork.Core.Models
{
    public class VisualizationHints
    {
        [JsonPropertyName("preferredLayout")]
        public string PreferredLayout { get; set; } = "force-directed";

        [JsonPropertyName("collapsed")]
        public bool Collapsed { get; set; }

        [JsonPropertyName("color")]
        public string? Color { get; set; }

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        [JsonPropertyName("position")]
        public Position? Position { get; set; }

        [JsonPropertyName("size")]
        public Size? Size { get; set; }
    }

    public class Position
    {
        [JsonPropertyName("x")]
        public double X { get; set; }

        [JsonPropertyName("y")]
        public double Y { get; set; }

        [JsonPropertyName("z")]
        public double? Z { get; set; }
    }

    public class Size
    {
        [JsonPropertyName("width")]
        public double Width { get; set; }

        [JsonPropertyName("height")]
        public double Height { get; set; }
    }
}
```

## Primary Node Types

Universal node types that work across all programming languages and domains.

```csharp
namespace KnowledgeNetwork.Core.Models
{
    public static class PrimaryNodeType
    {
        // Code Entities
        public const string Namespace = "namespace";
        public const string Class = "class";
        public const string Interface = "interface";
        public const string Method = "method";
        public const string Function = "function";
        public const string Property = "property";
        public const string Field = "field";
        public const string Parameter = "parameter";
        public const string Variable = "variable";
        
        // Control Flow
        public const string BasicBlock = "basic-block";
        public const string Decision = "decision";
        public const string Loop = "loop";
        
        // Architectural
        public const string Module = "module";
        public const string Package = "package";
        public const string Component = "component";
        public const string Service = "service";
        
        // Documentation
        public const string Document = "document";
        public const string Section = "section";
        public const string Example = "example";
        
        // Views (Meta-nodes)
        public const string View = "view";
        public const string Filter = "filter";
        public const string Query = "query";
        public const string Snapshot = "snapshot";
        
        // Default
        public const string Unknown = "unknown";
    }
}
```

## Relationship Type Definitions

Predefined bidirectional relationship types with categories.

```csharp
namespace KnowledgeNetwork.Core.Models
{
    public static class RelationshipTypes
    {
        // Structural Relationships
        public static readonly RelationshipType Contains = new()
        {
            Forward = "contains",
            Reverse = "contained-by",
            Category = "structure"
        };

        public static readonly RelationshipType Inherits = new()
        {
            Forward = "inherits-from",
            Reverse = "inherited-by",
            Category = "structure"
        };

        public static readonly RelationshipType Implements = new()
        {
            Forward = "implements",
            Reverse = "implemented-by",
            Category = "structure"
        };

        // Execution Relationships
        public static readonly RelationshipType Calls = new()
        {
            Forward = "calls",
            Reverse = "called-by",
            Category = "execution"
        };

        public static readonly RelationshipType Creates = new()
        {
            Forward = "creates",
            Reverse = "created-by",
            Category = "execution"
        };

        public static readonly RelationshipType Throws = new()
        {
            Forward = "throws",
            Reverse = "thrown-by",
            Category = "execution"
        };

        // Dependency Relationships
        public static readonly RelationshipType DependsOn = new()
        {
            Forward = "depends-on",
            Reverse = "dependency-of",
            Category = "dependency"
        };

        public static readonly RelationshipType Imports = new()
        {
            Forward = "imports",
            Reverse = "imported-by",
            Category = "dependency"
        };

        public static readonly RelationshipType References = new()
        {
            Forward = "references",
            Reverse = "referenced-by",
            Category = "dependency"
        };

        // Documentation Relationships
        public static readonly RelationshipType Documents = new()
        {
            Forward = "documents",
            Reverse = "documented-by",
            Category = "documentation"
        };

        public static readonly RelationshipType Explains = new()
        {
            Forward = "explains",
            Reverse = "explained-by",
            Category = "documentation"
        };

        // View Relationships
        public static readonly RelationshipType Aggregates = new()
        {
            Forward = "aggregates",
            Reverse = "aggregated-by",
            Category = "view"
        };

        public static readonly RelationshipType FocusesOn = new()
        {
            Forward = "focuses-on",
            Reverse = "focused-by",
            Category = "view"
        };
    }
}
```

## Request/Response Types

API communication types for graph operations.

```csharp
namespace KnowledgeNetwork.Core.Models
{
    public class UnifiedGraphRequest
    {
        [JsonPropertyName("analysisId")]
        public string AnalysisId { get; set; } = string.Empty;

        [JsonPropertyName("context")]
        public string? Context { get; set; }

        [JsonPropertyName("filters")]
        public List<NodeFilter>? Filters { get; set; }

        [JsonPropertyName("depth")]
        public int? Depth { get; set; }
    }

    public class UnifiedGraphResponse
    {
        [JsonPropertyName("nodes")]
        public List<KnowledgeNode> Nodes { get; set; } = new();

        [JsonPropertyName("edges")]
        public List<KnowledgeEdge> Edges { get; set; } = new();  // First-class edge entities

        [JsonPropertyName("metadata")]
        public GraphMetadata Metadata { get; set; } = new();
    }

    public class GraphMetadata
    {
        [JsonPropertyName("totalNodes")]
        public int TotalNodes { get; set; }

        [JsonPropertyName("languages")]
        public List<string> Languages { get; set; } = new();

        [JsonPropertyName("timestamp")]
        public string Timestamp { get; set; } = DateTime.UtcNow.ToString("O");

        [JsonPropertyName("viewCount")]
        public int ViewCount { get; set; }
    }

    public class NodeFilter
    {
        [JsonPropertyName("field")]
        public string Field { get; set; } = string.Empty;

        [JsonPropertyName("operator")]
        public string Operator { get; set; } = "equals";

        [JsonPropertyName("value")]
        public object? Value { get; set; }
    }

    public class ViewCreationRequest
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("nodeIds")]
        public List<string>? NodeIds { get; set; }

        [JsonPropertyName("filter")]
        public NodeFilter? Filter { get; set; }

        [JsonPropertyName("aggregationType")]
        public string? AggregationType { get; set; }
    }

    public class ExpandNodeRequest
    {
        [JsonPropertyName("nodeId")]
        public string NodeId { get; set; } = string.Empty;

        [JsonPropertyName("depth")]
        public int Depth { get; set; } = 1;

        [JsonPropertyName("includeRelationships")]
        public bool? IncludeRelationships { get; set; }
    }

    public class ExpandedNode
    {
        [JsonPropertyName("node")]
        public KnowledgeNode Node { get; set; } = new();

        [JsonPropertyName("children")]
        public List<KnowledgeNode> Children { get; set; } = new();

        [JsonPropertyName("edges")]
        public List<KnowledgeEdge>? Edges { get; set; }  // Related edges instead of embedded relationships
    }

    public class CreateEdgeRequest
    {
        [JsonPropertyName("sourceNodeId")]
        public string SourceNodeId { get; set; } = string.Empty;

        [JsonPropertyName("targetNodeId")]
        public string TargetNodeId { get; set; } = string.Empty;

        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("properties")]
        public Dictionary<string, object?>? Properties { get; set; }

        [JsonPropertyName("strength")]
        public double? Strength { get; set; }
    }

    public class EdgeQuery
    {
        [JsonPropertyName("types")]
        public List<string>? Types { get; set; }

        [JsonPropertyName("minStrength")]
        public double? MinStrength { get; set; }

        [JsonPropertyName("maxAge")]
        public int? MaxAge { get; set; }

        [JsonPropertyName("properties")]
        public Dictionary<string, object?>? Properties { get; set; }

        [JsonPropertyName("metrics")]
        public EdgeQueryMetrics? Metrics { get; set; }
    }

    public class EdgeQueryMetrics
    {
        [JsonPropertyName("minFrequency")]
        public int? MinFrequency { get; set; }

        [JsonPropertyName("minWeight")]
        public double? MinWeight { get; set; }
    }
}
```

## Usage Examples

### Creating a C# Method Node
```csharp
var methodNode = new KnowledgeNode
{
    Id = "method-OrderService-ProcessOrder",
    Type = new NodeType
    {
        Primary = PrimaryNodeType.Method,
        Secondary = "async-method",
        Custom = "order-processor"
    },
    Label = "ProcessOrder",
    SourceLanguage = "csharp",
    Contains = new List<NodeReference>
    {
        new() { NodeId = "param-orderId", Role = "parameter", Order = 0 },
        new() { NodeId = "param-userId", Role = "parameter", Order = 1 }
    },
    OutgoingEdges = new List<string> { "edge-ProcessOrder-calls-ValidateOrder" }, // Reference to edge
    IncomingEdges = new List<string>(),
    Properties = new Dictionary<string, object?>
    {
        ["returnType"] = "Task<OrderResult>",
        ["accessibility"] = "public",
        ["isAsync"] = true
    },
    Metrics = new NodeMetrics
    {
        LinesOfCode = 45,
        Complexity = 6
    },
    Visualization = new VisualizationHints
    {
        PreferredLayout = "hierarchical",
        Collapsed = false,
        Color = "#0078D4"
    },
    IsView = false,
    IsPersisted = true
};

// ✅ NEW example - Separate edge entity
var callEdge = new KnowledgeEdge
{
    Id = "edge-ProcessOrder-calls-ValidateOrder",
    SourceNodeId = "method-ProcessOrder",
    TargetNodeId = "method-ValidateOrder",
    Type = "CALLS",
    Properties = new Dictionary<string, object?>
    {
        ["callType"] = "synchronous",
        ["parameters"] = new[] { "orderId", "userId" }
    },
    Metrics = new EdgeMetrics
    {
        Frequency = 1247,
        Performance = 45
    },
    Strength = 0.9,
    Confidence = 1.0,
    Temporal = new TemporalData
    {
        Created = "2025-08-18T10:00:00Z",
        LastModified = "2025-08-18T15:30:00Z"
    }
};
```

### Creating a View Node
```csharp
var componentView = new KnowledgeNode
{
    Id = "view-order-component",
    Type = new NodeType
    {
        Primary = PrimaryNodeType.View,
        Secondary = "component-view"
    },
    Label = "Order Management Component",
    IsView = true,
    IsPersisted = false,
    Contains = new List<NodeReference>
    {
        new() { NodeId = "class-OrderController", Role = "controller" },
        new() { NodeId = "class-OrderService", Role = "service" },
        new() { NodeId = "class-OrderRepository", Role = "repository" }
    },
    OutgoingEdges = new List<string> { "edge-order-depends-payment" },
    IncomingEdges = new List<string>(),
    Properties = new Dictionary<string, object?>
    {
        ["viewType"] = "architectural",
        ["createdBy"] = "user",
        ["timestamp"] = DateTime.UtcNow.ToString("O")
    },
    Metrics = new NodeMetrics
    {
        NodeCount = 3
    },
    Visualization = new VisualizationHints
    {
        PreferredLayout = "force-directed",
        Collapsed = false
    }
};
```

## Key Design Principles

1. **Everything is a Node**: Views, filters, and queries are nodes themselves
2. **Recursive Structure**: Nodes contain references to other nodes
3. **Bidirectional Relationships**: Every relationship has both forward and reverse directions
4. **Hierarchical Types**: Three-level type system for flexibility
5. **Language Agnostic**: Primary types work across all programming languages
6. **View Composition**: Views can contain other views for hierarchical organization
7. **JSON Serialization**: All properties use JsonPropertyName to match TypeScript exactly
8. **Null Safety**: C# nullable reference types enabled for clarity

## Implementation Notes

- All JSON property names match TypeScript interface exactly (camelCase)
- Use `System.Text.Json` for serialization (not Newtonsoft)
- Dictionary<string, object?> provides flexibility for properties
- All collections initialized to prevent null reference exceptions
- DateTime values serialized as ISO 8601 strings for JavaScript compatibility