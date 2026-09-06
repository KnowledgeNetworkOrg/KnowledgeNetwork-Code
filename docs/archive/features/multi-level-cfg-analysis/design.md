# Multi-Level CFG Analysis System - Design Document

**Feature**: Multi-Level Control Flow Graph Analysis System  
**Created**: 2025-08-22  
**Status**: In Development  

## Problem Statement

The current `CSharpControlFlowAnalyzer` has several architectural issues:

1. **Misleading Naming**: The class name suggests general control flow analysis, but it actually performs method-to-block level analysis
2. **Mixed Responsibilities**: Handles both methods and constructors in the same class
3. **Poor Debugging**: Contains commented debug statements instead of proper logging
4. **Single Level Only**: Only analyzes at one level (method blocks), but we need hierarchical analysis
5. **No Clear Separation**: Lacks clear separation between different levels of analysis

## Solution Architecture

### Core Principle: Single Responsibility
Each analyzer will have a single, clear responsibility at a specific abstraction level:

```
Project Level    → CSharpProjectStructureAnalyzer
File Level       → CSharpFileDependencyAnalyzer  
Class Level      → CSharpClassRelationshipAnalyzer
Method Level     → CSharpMethodRelationshipAnalyzer
Block Level      → CSharpMethodBlockAnalyzer (renamed from CSharpControlFlowAnalyzer)
```

### Hierarchical Analysis Levels

1. **Block Level**: Basic blocks within a method (current implementation)
   - Input: Single method
   - Output: Basic blocks and control flow edges
   - Responsibility: Method internal control flow

2. **Method Level**: Relationships between methods within a class
   - Input: Class declaration
   - Output: Method call graph, field access patterns
   - Responsibility: Method-to-method interactions

3. **Class Level**: Relationships between classes
   - Input: Compilation unit or namespace
   - Output: Inheritance, composition, dependency relationships
   - Responsibility: Class-to-class interactions

4. **File Level**: Dependencies between files
   - Input: Project or directory
   - Output: File dependency graph, using statements
   - Responsibility: File-to-file dependencies

5. **Project Level**: Overall architectural structure
   - Input: Solution or project
   - Output: Namespace hierarchy, entry points, architectural components
   - Responsibility: Project-wide architecture

## Implementation Plan

### Phase 1: Fix Current Analyzer
**Goal**: Clean up and rename existing analyzer to reflect its actual purpose

#### 1.1 Rename and Restructure
- `CSharpControlFlowAnalyzer.cs` → `CSharpMethodBlockAnalyzer.cs`
- `CSharpControlFlowGraph.cs` → `MethodBlockGraph.cs`
- Move to new folder structure: `Analyzers/Blocks/`

#### 1.2 Code Cleanup
- Remove commented debug statements
- Add proper ILogger<T> dependency injection
- Fix error handling and null checks
- Add comprehensive XML documentation

**✅ Checkpoint 1**: Review cleaned up block-level analyzer

### Phase 2: Method Relationship Analyzer
**Goal**: Create analyzer for method-to-method relationships within classes

#### 2.1 New Components
- `CSharpMethodRelationshipAnalyzer.cs`
- `MethodRelationshipGraph.cs`
- `MethodNode.cs`
- `MethodCallEdge.cs`

#### 2.2 Features
- Extract method call relationships
- Track field/property access patterns
- Identify constructor chains
- Calculate method coupling metrics

**✅ Checkpoint 2**: Review method relationship analyzer

### Phase 3: Class Relationship Analyzer
**Goal**: Create analyzer for class-to-class relationships

#### 3.1 New Components
- `CSharpClassRelationshipAnalyzer.cs`
- `ClassRelationshipGraph.cs`
- `ClassNode.cs`
- Various edge types for relationships

#### 3.2 Features
- Extract inheritance hierarchies
- Identify interface implementations
- Track composition relationships
- Detect dependency injection patterns

**✅ Checkpoint 3**: Review class relationship analyzer

### Phase 4: File Dependency Analyzer
**Goal**: Create analyzer for file-to-file dependencies

#### 4.1 New Components
- `CSharpFileDependencyAnalyzer.cs`
- `FileDependencyGraph.cs`
- `FileNode.cs`
- `FileDependencyEdge.cs`

#### 4.2 Features
- Extract using/import statements
- Track file-to-file dependencies
- Identify circular dependencies
- Calculate file coupling metrics

**✅ Checkpoint 4**: Review file dependency analyzer

### Phase 5: Project Structure Analyzer
**Goal**: Create analyzer for project-wide architectural analysis

#### 5.1 New Components
- `CSharpProjectStructureAnalyzer.cs`
- `ProjectStructureGraph.cs`
- `NamespaceNode.cs`
- `ArchitecturalComponent.cs`

#### 5.2 Features
- Extract namespace hierarchy
- Identify architectural layers (Controller, Service, Repository)
- Detect entry points (Program.cs, Controllers)
- Map project references

**✅ Checkpoint 5**: Review project structure analyzer

### Phase 6: Integration and Orchestration
**Goal**: Connect all analyzers and update API layer

#### 6.1 New Components
- `CSharpMultiLevelAnalyzer.cs` - Orchestrates all analyzers
- Updated API controllers with new endpoints
- Enhanced converters for all levels

#### 6.2 Features
- Coordinate analysis at multiple levels
- Handle caching and performance optimization
- Support progressive loading
- Maintain backward compatibility

**✅ Final Checkpoint**: Complete system review

## File Structure

### Before Refactoring
```
KnowledgeNetwork.Domains.Code/
├── Services/
│   └── CSharpControlFlowAnalyzer.cs (misleading name)
└── Models/
    └── CSharpControlFlowGraph.cs (actually method block graph)
```

### After Refactoring
```
KnowledgeNetwork.Domains.Code/
├── Analyzers/
│   ├── Blocks/
│   │   └── CSharpMethodBlockAnalyzer.cs (renamed + cleaned)
│   ├── Methods/
│   │   └── CSharpMethodRelationshipAnalyzer.cs (new)
│   ├── Classes/
│   │   └── CSharpClassRelationshipAnalyzer.cs (new)
│   ├── Files/
│   │   └── CSharpFileDependencyAnalyzer.cs (new)
│   ├── Project/
│   │   └── CSharpProjectStructureAnalyzer.cs (new)
│   └── CSharpMultiLevelAnalyzer.cs (orchestrator)
├── Models/
│   ├── Blocks/
│   │   ├── MethodBlockGraph.cs (renamed)
│   │   └── BasicBlock.cs (existing)
│   ├── Methods/
│   │   ├── MethodRelationshipGraph.cs (new)
│   │   └── MethodNode.cs (new)
│   ├── Classes/
│   │   ├── ClassRelationshipGraph.cs (new)
│   │   └── ClassNode.cs (new)
│   ├── Files/
│   │   ├── FileDependencyGraph.cs (new)
│   │   └── FileNode.cs (new)
│   └── Project/
│       ├── ProjectStructureGraph.cs (new)
│       └── NamespaceNode.cs (new)
```

## Technical Principles

1. **Single Responsibility**: Each analyzer has one clear purpose
2. **Clear Contracts**: Well-defined input/output types
3. **Composability**: Analyzers can be combined for multi-level analysis
4. **Error Resilience**: Graceful handling of malformed code
5. **Performance**: Lazy loading and caching where appropriate
6. **Proper Logging**: Use ILogger<T> instead of debug statements

## Integration with Existing System

### API Changes
- New endpoints for each analysis level
- Backward compatibility maintained for existing endpoints
- Enhanced response models supporting hierarchical data

### Converter Updates
- Update `CfgToKnowledgeNodeConverter` to handle all levels
- Maintain edge-centric design philosophy
- Support navigation between levels

### Database Considerations
- New edge types for hierarchical relationships
- Support for level-aware queries
- Efficient storage of multi-level graphs

## Success Criteria

1. ✅ Each analyzer has a single, clear responsibility
2. ✅ No commented debug statements - proper logging throughout
3. ✅ Clear separation between analysis levels
4. ✅ Each level can be analyzed independently
5. ✅ Results can be composed for hierarchical views
6. ✅ Backward compatibility maintained
7. ✅ Performance meets or exceeds current implementation

## References

- [Current Reality Document](../CURRENT_REALITY.md) - Current system status
- [Backend Architecture](../kn-backend-architecture.md) - Overall architectural patterns
- [Hierarchical CFG Design](../hierarchical_cfg_design.md) - Original hierarchical vision
- [Implementation Roadmap](../kn-implementation-roadmap.md) - Project roadmap context

---

**Next Steps**: Begin Phase 1 implementation with checkpoint reviews after each phase.