# Knowledge Network - Hierarchical Control Flow Graph Design

## Vision: Multi-Level Code Understanding

**Target Experience**: Real-time hierarchical visualization where users can zoom from architectural flow → file flow → method flow:

1. **Project Level**: Click on project → see architectural component flow
2. **File Level**: Click on file → see that file's place within the project execution paths  
3. **Method Level**: Click on method → see control flow within method body (✅ already implemented)

**User Journey**: Personal → Professional → Hub progression

## Current State
- ✅ Method-level CFG extraction working (Roslyn `ControlFlowGraph.Create()`)
- ✅ API endpoints serving analysis data
- ✅ G6 visualization with 5 contexts
- 🎯 **Next**: File-level control flow analysis

## Hybrid Analysis Strategy

**Core Insight**: Progressive disclosure - give immediate feedback while building complete context in background.

### On Project Open
```
Background: Start building project-wide dependency graph
├── Find entry points (Program.cs, Controllers, etc.)
├── Map high-level component relationships
└── Cache architectural flow patterns
```

### On File Click  
```
Immediate: Forward tracing (what this file calls)
├── Analyze file's outgoing dependencies
├── Show immediate neighbors in visualization
└── Provide instant user feedback

Background: Backward tracing (how we got here)  
├── Trace execution paths from entry points to this file
├── Build complete "place in project" context
└── Update visualization when complete
```

## Algorithm Design by Level

### Method Level (✅ Implemented)
- Using Roslyn `ControlFlowGraph.Create()`
- Basic blocks with atomic operations
- Control flow edges (conditional, loops, exceptions)

### File Level (🎯 Next Priority)
**Forward Tracing Algorithm**:
```csharp
public async Task<FileControlFlowGraph> ExtractFileControlFlowAsync(
    SyntaxTree syntaxTree, 
    SemanticModel semanticModel)
{
    // 1. Find all methods in this file
    var methods = ExtractAllMethods(syntaxTree);
    
    // 2. For each method, find calls to other files
    foreach (var method in methods)
    {
        var controlFlow = ControlFlowGraph.Create(method);
        var externalCalls = FindCrossFileMethodCalls(controlFlow, semanticModel);
        // Build file-to-file edges
    }
}
```

### Project Level (📋 Future)
**Architectural Flow Algorithm**:
- Identify entry points (Program.cs, Controllers, endpoints)
- Classify components (Controller, Service, Repository patterns)
- Trace execution paths between architectural layers
- Build high-level component flow visualization

## Technical Approach

### Graph Data Structure
```csharp
// Discrete units approach
public class GraphNode 
{
    public string Id { get; set; }
    public NodeType Type { get; set; }  // File, Method, Class
    public AnalysisState State { get; set; }  // Partial, Complete
}

public class GraphEdge 
{
    public string SourceId { get; set; }
    public string TargetId { get; set; }
    public EdgeType Type { get; set; }  // Calls, References
}
```

### Event-Driven Processing
- Use internal queue for analysis events
- Parallel file analysis (with cap limit)
- Cache invalidation on successful compilation

### Visualization Integration
```typescript
interface HierarchicalCFGNode {
  id: string;
  level: 'project' | 'file' | 'method';
  nodeType: 'component' | 'file' | 'method' | 'basic-block';
  children?: string[];  // IDs of child nodes at next level
  analysisState: 'partial' | 'complete' | 'loading';
}
```

## Implementation Priority

### Phase 1: File-Level Forward Tracing (Next)
**Goal**: When user clicks file, immediately show what other files this file calls

**Why This First**:
- Extends existing Roslyn analyzer
- Tests "immediate response" requirement  
- Validates file-to-file relationship data structure
- Provides concrete foundation for iteration

**Success Criteria**:
- Sub-500ms response when clicking on file
- Clear visualization of file dependencies
- Real-time update in G6 interface

### Phase 2: Background Backward Tracing
- Complete "how we got here" analysis
- Merge with forward tracing results
- Progressive visualization updates

### Phase 3: Project-Level Architecture
- Entry point detection and classification
- Component-level flow visualization
- Full hierarchical zoom experience

## Key Decisions

1. **Start Simple**: Build file-level analysis first, validate performance and UX
2. **Hybrid Approach**: Immediate local analysis + background global analysis
3. **Progressive Disclosure**: Show partial results immediately, complete in background
4. **Event-Driven**: Use queues for managing concurrent analysis requests
5. **Cache Strategy**: Invalidate on successful compilation, not on every edit

## Success Metrics

- **Performance**: Sub-500ms file analysis response
- **User Experience**: Smooth zoom between hierarchy levels
- **Accuracy**: Correct file dependency relationships
- **Scalability**: Handle projects with 100+ files efficiently

---

**Next Action**: Implement file-level forward tracing using existing Roslyn infrastructure to find cross-file method calls.