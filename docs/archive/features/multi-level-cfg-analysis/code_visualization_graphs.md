# Knowledge Network - Code Visualization Graph Strategy

## Introduction

The core challenge in Knowledge Network is representing code graphically to understand execution flow, relationships, and changes made by AI assistants (Claude Code, GitHub Copilot). The intuitive starting point is understanding **order of execution** - entry points, exit points, and branches along the way.

## Control Flow Graph (CFG) - Timeline Visualization

### Compiler Definition
A Control Flow Graph represents program execution paths where:
- **Nodes**: Basic blocks (sequential code with single entry/exit)
- **Edges**: Possible execution paths between blocks
- **Entry block**: Where execution begins
- **Exit block**: Where execution terminates

### Visualization Strategy: Git-Style Timeline
**Rationale**: Timeline metaphor makes complex control flow intuitive
- **Linear flow**: Sequential basic blocks flow left-to-right
- **Branches**: Decision points (if/switch) split into parallel paths
- **Merges**: Paths converge back to main timeline
- **Loops**: Arrows curve back to earlier nodes

### Implementation Approach
```tsx
const nodeTypes = {
  'basic-block': BasicBlockNode,     // Sequential code
  'decision': DecisionNode,          // if/switch/while conditions  
  'merge': MergeNode,               // Where branches rejoin
  'loop-back': LoopBackNode         // Loop iteration edges
};

const timelineLayout = {
  direction: 'LR',  // Left-to-right flow
  spacing: { x: 150, y: 100 },
  branchOffset: 50  // Vertical separation for branches
};
```

## Call Graph - Neighbor-Limited Interactive Exploration

### Purpose
- Architecture understanding across codebase
- Impact analysis for changes
- Dead code detection
- AI assistant change tracking

### Visualization Strategy: Expandable Bubbles
**Rationale**: Prevent overwhelming complexity while enabling exploration
- **Starting node**: Function user selects (current focus)
- **Depth control**: Show 1-2 levels of callers/callees
- **Interactive expansion**: Click nodes to re-center and load neighbors
- **Breadcrumb trail**: Track navigation path

### Animation Requirements
- **Call direction flow**: Animated particles along edges
- **Highlight on hover**: Light up call paths from/to selected function
- **Expand animations**: Smooth node appearance when loading neighbors
- **Pulse on activity**: Highlight recently changed functions

## Abstract Syntax Tree (AST) - Foundation Layer

### Role in Knowledge Network
**Not the end visualization** - serves as preprocessing step:
- **Code relationship extraction**: Identifies function calls, imports, inheritance
- **Metadata extraction**: Function signatures, parameter types, return values
- **Change impact analysis**: Compare ASTs to detect AI modifications
- **Cross-language support**: Unified relationship extraction from C# and TypeScript

### Integration
AST provides raw data that feeds CFG and Call Graph generation through Roslyn (C#) and TypeScript Compiler API.

## Data Flow Graph (DFG) - Step-by-Step Debugging

### Purpose
Track specific data objects through execution for debugging AI-generated changes.

### Visualization Strategy: Animated Execution Trace
**Rationale**: Essential for understanding how data transforms through operations
- **Nodes**: Operations (addition, multiplication, function calls)
- **Edges**: Data flow between operations
- **Animation**: Step-by-step execution with highlighted data paths
- **Controls**: Play, pause, step forward/backward through execution

### Implementation Complexity
**High complexity** - requires:
- Runtime instrumentation or symbolic execution
- Execution trace recording and replay
- Visual highlighting of data flow paths
- State management for each execution step

## Program Dependence Graph (PDG) - Migration Analysis

### Purpose
Analyze feature upgrades, migrations, and scope of planned work.

### Visualization Strategy: 3D Overview Map
**Rationale**: Bird's-eye view reveals dependency clusters and cross-cutting concerns
- **Combined view**: Merges control flow and data dependencies
- **Cluster identification**: Groups related functionality
- **Impact zones**: Visualizes change propagation
- **Scope assessment**: Shows migration boundaries

### Use Cases
- Feature impact assessment before implementation
- Migration scope visualization
- Architectural debt identification
- Cross-cutting concern analysis

## Static Single Assignment (SSA) - Search and Refactoring

### Purpose
Precise code navigation, search, and renaming operations.

### Visualization Strategy: Dual View System
**Rationale**: Different views serve different workflows

#### View 1: File Tree Structure
- **Hierarchy**: Folder-tree displaying SSA variable occurrences
- **Search integration**: Precise variable lookup across versions
- **File navigation**: Quick jump to specific definitions/uses

#### View 2: Variable Usage Graph  
- **Network visualization**: Variable usage relationships
- **Def-use chains**: Clear definition to usage connections
- **Scope visualization**: Variable lifetime and scope boundaries
- **Rename preview**: Show impact of proposed variable renames

### Implementation Benefits
- **Precise operations**: No false positives in rename/search
- **Clean dependency tracking**: Each variable assigned only once
- **Cross-file analysis**: Track variables across module boundaries

## Implementation Priority and Integration

### Phase 1: Foundation
1. **CFG Timeline**: Core execution flow understanding
2. **Call Graph**: Interactive exploration of function relationships

### Phase 2: Advanced Analysis
3. **SSA Dual View**: Search and refactoring support
4. **PDG 3D Overview**: Migration and architectural analysis

### Phase 3: Dynamic Analysis
5. **DFG Animation**: Runtime debugging and trace visualization

### Technology Integration
- **Backend**: ASP.NET Core with Roslyn (C#) and TypeScript Compiler API
- **Frontend**: React Flow for 2D graphs, Three.js for 3D PDG visualization
- **Database**: PostgreSQL storing graph structures as nodes/edges
- **Animation**: Framer Motion for smooth transitions and particle effects

## Success Criteria

**Intuitive Understanding**: Developers quickly grasp code execution flow and relationships
**AI Change Tracking**: Clear visualization of modifications made by AI assistants
**Navigation Efficiency**: Rapid exploration of large codebases without overwhelming complexity
**Analysis Depth**: Support for both surface-level browsing and deep architectural analysis
**Performance**: Smooth interaction with 10,000+ node graphs

This comprehensive graph strategy transforms complex compiler concepts into intuitive visual tools for modern software development workflows.