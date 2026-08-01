# Knowledge Network - Unified Node Types (TypeScript)

## Overview
This document defines the TypeScript type system for Knowledge Network's unified node-based visualization. All entities in the system (code, documents, presentations, views) are represented as nodes with recursive references.

## Core Node Structure

### KnowledgeNode
The fundamental unit of the knowledge graph. Everything is a node.

```typescript
export interface KnowledgeNode {
  // Identity
  id: string;
  type: NodeType;
  label: string;
  
  // Recursive structure - nodes contain references to other nodes
  contains: NodeReference[];
  
  // Edge references
  incomingEdges: string[];   // Edge IDs pointing to this node
  outgoingEdges: string[];   // Edge IDs from this node
  
  // Flexible metadata
  properties: Record<string, any>;
  metrics: NodeMetrics;
  
  // Visualization hints
  visualization: VisualizationHints;
  
  // Node characteristics
  isView: boolean;
  isPersisted: boolean;
  sourceLanguage?: string;
}
```

### NodeType
Hierarchical type system supporting universal concepts, language-specific details, and custom classifications.

```typescript
export interface NodeType {
  primary: PrimaryNodeType;    // Universal concept (class, method, etc.)
  secondary?: string;           // Language-specific (react-component, async-method)
  custom?: string;             // User-defined (payment-handler, legacy-code)
}
```

### NodeReference
Reference to another node within the contains relationship.

```typescript
export interface NodeReference {
  nodeId: string;
  role?: string;        // Role in this context (parameter, return-type, etc.)
  order?: number;       // Display order within container
}
```

### KnowledgeEdge
First-class edge entity representing relationships between nodes.

```typescript
export interface KnowledgeEdge {
  id: string;
  sourceNodeId: string;
  targetNodeId: string;
  type: string;
  properties: Record<string, any>;
  metrics: EdgeMetrics;
  strength: number;
  confidence: number;
  temporal: TemporalData;
}

export interface EdgeMetrics {
  frequency?: number;
  weight?: number;
  performance?: number;
  quality?: number;
}

export interface TemporalData {
  created: string;
  lastModified: string;
  lastAccessed?: string;
  ttl?: number;
}

export interface RelationshipType {
  forward: string;      // e.g., "calls"
  reverse: string;      // e.g., "called-by"
  category: string;     // e.g., "execution"
}
```

### NodeMetrics
Quantitative measurements for nodes.

```typescript
export interface NodeMetrics {
  linesOfCode?: number;
  complexity?: number;
  nodeCount?: number;
  edgeCount?: number;
  depth?: number;
  customMetrics?: Record<string, any>;
}
```

### VisualizationHints
Hints for rendering the node in visualizations.

```typescript
export interface VisualizationHints {
  preferredLayout: string;      // force-directed, hierarchical, etc.
  collapsed: boolean;
  color?: string;
  icon?: string;
  position?: Position;
  size?: Size;
}

export interface Position {
  x: number;
  y: number;
  z?: number;
}

export interface Size {
  width: number;
  height: number;
}
```

## Primary Node Types

Universal node types that work across all programming languages and domains.

```typescript
export enum PrimaryNodeType {
  // Code Entities
  NAMESPACE = 'namespace',
  CLASS = 'class',
  INTERFACE = 'interface',
  METHOD = 'method',
  FUNCTION = 'function',
  PROPERTY = 'property',
  FIELD = 'field',
  PARAMETER = 'parameter',
  VARIABLE = 'variable',
  
  // Control Flow
  BASIC_BLOCK = 'basic-block',
  DECISION = 'decision',
  LOOP = 'loop',
  
  // Architectural
  MODULE = 'module',
  PACKAGE = 'package',
  COMPONENT = 'component',
  SERVICE = 'service',
  
  // Documentation
  DOCUMENT = 'document',
  SECTION = 'section',
  EXAMPLE = 'example',
  
  // Views (Meta-nodes)
  VIEW = 'view',
  FILTER = 'filter',
  QUERY = 'query',
  SNAPSHOT = 'snapshot',
  
  // Default
  UNKNOWN = 'unknown'
}
```

## Relationship Type Definitions

Predefined bidirectional relationship types with categories.

```typescript
export const RELATIONSHIP_TYPES = {
  // Structural Relationships
  CONTAINS: {
    forward: 'contains',
    reverse: 'contained-by',
    category: 'structure'
  },
  INHERITS: {
    forward: 'inherits-from',
    reverse: 'inherited-by',
    category: 'structure'
  },
  IMPLEMENTS: {
    forward: 'implements',
    reverse: 'implemented-by',
    category: 'structure'
  },
  
  // Execution Relationships
  CALLS: {
    forward: 'calls',
    reverse: 'called-by',
    category: 'execution'
  },
  CREATES: {
    forward: 'creates',
    reverse: 'created-by',
    category: 'execution'
  },
  THROWS: {
    forward: 'throws',
    reverse: 'thrown-by',
    category: 'execution'
  },
  
  // Dependency Relationships
  DEPENDS_ON: {
    forward: 'depends-on',
    reverse: 'dependency-of',
    category: 'dependency'
  },
  IMPORTS: {
    forward: 'imports',
    reverse: 'imported-by',
    category: 'dependency'
  },
  REFERENCES: {
    forward: 'references',
    reverse: 'referenced-by',
    category: 'dependency'
  },
  
  // Documentation Relationships
  DOCUMENTS: {
    forward: 'documents',
    reverse: 'documented-by',
    category: 'documentation'
  },
  EXPLAINS: {
    forward: 'explains',
    reverse: 'explained-by',
    category: 'documentation'
  },
  
  // View Relationships
  AGGREGATES: {
    forward: 'aggregates',
    reverse: 'aggregated-by',
    category: 'view'
  },
  FOCUSES_ON: {
    forward: 'focuses-on',
    reverse: 'focused-by',
    category: 'view'
  }
} as const;
```

## Request/Response Types

API communication types for graph operations.

```typescript
export interface UnifiedGraphRequest {
  analysisId: string;
  context?: string;
  filters?: NodeFilter[];
  depth?: number;
}

export interface UnifiedGraphResponse {
  nodes: KnowledgeNode[];
  edges: KnowledgeEdge[];    // First-class edge entities
  metadata: GraphMetadata;
}

export interface GraphMetadata {
  totalNodes: number;
  languages: string[];
  timestamp: string;
  viewCount: number;
}

export interface NodeFilter {
  field: string;
  operator: 'equals' | 'contains' | 'startsWith' | 'endsWith';
  value: any;
}

export interface ViewCreationRequest {
  name: string;
  nodeIds?: string[];
  filter?: NodeFilter;
  aggregationType?: 'component' | 'module' | 'custom';
}

export interface ExpandNodeRequest {
  nodeId: string;
  depth: number;
  includeRelationships?: boolean;
}

export interface ExpandedNode {
  node: KnowledgeNode;
  children: KnowledgeNode[];
  edges?: KnowledgeEdge[];  // Related edges instead of embedded relationships
}

export interface CreateEdgeRequest {
  sourceNodeId: string;
  targetNodeId: string;
  type: string;
  properties?: Record<string, any>;
  strength?: number;
}

export interface EdgeQuery {
  types?: string[];
  minStrength?: number;
  maxAge?: number;
  properties?: Record<string, any>;
  metrics?: {
    minFrequency?: number;
    minWeight?: number;
  };
}
```

## Usage Examples

### Creating a C# Method Node
```typescript
const methodNode: KnowledgeNode = {
  id: 'method-OrderService-ProcessOrder',
  type: {
    primary: PrimaryNodeType.METHOD,
    secondary: 'async-method',
    custom: 'order-processor'
  },
  label: 'ProcessOrder',
  sourceLanguage: 'csharp',
  contains: [
    { nodeId: 'param-orderId', role: 'parameter', order: 0 },
    { nodeId: 'param-userId', role: 'parameter', order: 1 }
  ],
  outgoingEdges: ['edge-ProcessOrder-calls-ValidateOrder'], // Reference to edge
  incomingEdges: [],
  properties: {
    returnType: 'Task<OrderResult>',
    accessibility: 'public',
    isAsync: true
  },
  metrics: {
    linesOfCode: 45,
    complexity: 6
  },
  visualization: {
    preferredLayout: 'hierarchical',
    collapsed: false,
    color: '#0078D4'
  },
  isView: false,
  isPersisted: true
};

// ✅ NEW example - Separate edge entity
const callEdge: KnowledgeEdge = {
  id: 'edge-ProcessOrder-calls-ValidateOrder',
  sourceNodeId: 'method-ProcessOrder',
  targetNodeId: 'method-ValidateOrder',
  type: 'CALLS',
  properties: {
    callType: 'synchronous',
    parameters: ['orderId', 'userId']
  },
  metrics: {
    frequency: 1247,
    performance: 45
  },
  strength: 0.9,
  confidence: 1.0,
  temporal: {
    created: '2025-08-18T10:00:00Z',
    lastModified: '2025-08-18T15:30:00Z'
  }
};
```

### Creating a View Node
```typescript
const componentView: KnowledgeNode = {
  id: 'view-order-component',
  type: {
    primary: PrimaryNodeType.VIEW,
    secondary: 'component-view'
  },
  label: 'Order Management Component',
  isView: true,
  isPersisted: false,
  contains: [
    { nodeId: 'class-OrderController', role: 'controller' },
    { nodeId: 'class-OrderService', role: 'service' },
    { nodeId: 'class-OrderRepository', role: 'repository' }
  ],
  outgoingEdges: ['edge-order-depends-payment'],
  incomingEdges: [],
  properties: {
    viewType: 'architectural',
    createdBy: 'user',
    timestamp: new Date().toISOString()
  },
  metrics: {
    nodeCount: 3
  },
  visualization: {
    preferredLayout: 'force-directed',
    collapsed: false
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
7. **Flexible Properties**: Extensible metadata through properties dictionary