# Interactive Testing Environment Design

## Overview

The Interactive Testing Environment transforms the `KnowledgeNetwork.AnalysisTester` into a comprehensive testing laboratory that mirrors the production code structure 1:1. This system is designed for developers who need to see code execute with real inputs and outputs to build trust and understanding.

## Architecture Philosophy

### Core Principles
1. **Mirror Structure**: 1:1 mapping between production code and test harnesses
2. **Executable Documentation**: Every test shows real execution flow
3. **Interactive Discovery**: Navigate and search for components naturally
4. **Visual Feedback**: Rich console output with colors, tables, and diff views
5. **Scenario-Driven**: Predefined test cases with expected outputs

### Learning Style Accommodation
This system specifically addresses the learning style where developers need to:
- See actual code execution, not just descriptions
- Test components with real inputs and observe outputs
- Build confidence through hands-on experimentation
- Understand complex systems through focused, isolated testing

## Folder Structure Design

```
KnowledgeNetwork.AnalysisTester/
│
├── Program.cs                    # Interactive menu and navigation
├── Core/                         # Testing framework foundation
│   ├── CommandBase.cs           # Abstract base for all test commands
│   ├── TestRunner.cs            # Orchestrates execution with visuals
│   ├── OutputFormatter.cs       # Rich console formatting
│   └── NavigationEngine.cs      # Component search and browsing
│
├── TestHarnesses/               # 1:1 Mirror of src/backend/
│   │
│   ├── Api/                     # → KnowledgeNetwork.Api
│   │   ├── Controllers/
│   │   │   ├── CodeAnalysisController/
│   │   │   │   ├── CodeAnalysisCommand.cs
│   │   │   │   └── Scenarios/
│   │   │   │       ├── BasicAnalysis.json
│   │   │   │       ├── ComplexMethod.json
│   │   │   │       └── EdgeCases.json
│   │   │   └── GraphController/
│   │   │       ├── GraphCommand.cs
│   │   │       └── Scenarios/
│   │   │
│   │   └── Models/              # Test each model class
│   │       ├── AnalysisRequest/
│   │       ├── AnalysisResponse/
│   │       └── [etc...]
│   │
│   ├── Core/                    # → KnowledgeNetwork.Core
│   │   └── Models/
│   │       ├── KnowledgeNode/
│   │       │   ├── KnowledgeNodeCommand.cs
│   │       │   └── Scenarios/
│   │       │       ├── NodeCreation.json
│   │       │       ├── NodeOperations.json
│   │       │       └── ExpectedOutputs/
│   │       └── KnowledgeEdge/
│   │           ├── KnowledgeEdgeCommand.cs
│   │           └── Scenarios/
│   │
│   └── Domains.Code/           # → KnowledgeNetwork.Domains.Code
│       ├── Analyzers/
│       │   ├── Blocks/
│       │   │   ├── CSharpMethodBlockAnalyzer/     # PRIMARY EXAMPLE
│       │   │   │   ├── MethodBlockCommand.cs
│       │   │   │   └── Scenarios/
│       │   │   │       ├── SimpleMethod.cs
│       │   │   │       ├── LoopMethod.cs
│       │   │   │       ├── ConditionalMethod.cs
│       │   │   │       ├── AsyncMethod.cs
│       │   │   │       └── ExpectedOutputs/
│       │   │   │           ├── SimpleMethod.json
│       │   │   │           ├── LoopMethod.json
│       │   │   │           └── [etc...]
│       │   │   │
│       │   │   ├── RoslynCfgExtractor/
│       │   │   │   ├── CfgExtractorCommand.cs
│       │   │   │   └── Scenarios/
│       │   │   │
│       │   │   └── DomainModelConverter/
│       │   │       ├── ConverterCommand.cs
│       │   │       └── Scenarios/
│       │   │
│       │   ├── Classes/
│       │   │   └── CSharpClassRelationshipAnalyzer/
│       │   │       ├── ClassRelationshipCommand.cs
│       │   │       └── Scenarios/
│       │   │
│       │   ├── Files/
│       │   │   └── CSharpFileDependencyAnalyzer/
│       │   │       ├── FileDependencyCommand.cs
│       │   │       └── Scenarios/
│       │   │
│       │   └── Methods/
│       │       └── CSharpMethodRelationshipAnalyzer/
│       │           ├── MethodRelationshipCommand.cs
│       │           └── Scenarios/
│       │
│       └── Services/
│           └── CSharpAnalysisService/
│               ├── AnalysisServiceCommand.cs
│               └── Scenarios/
│                   ├── FullAnalysis.json
│                   ├── PerformanceTest.json
│                   └── RealWorldExamples/
│
└── TestData/                   # Shared test inputs
    ├── CodeSamples/
    │   ├── Simple/
    │   │   ├── HelloWorld.cs
    │   │   ├── BasicCalculator.cs
    │   │   └── SimpleProperty.cs
    │   ├── Intermediate/
    │   │   ├── ControlFlowMethods.cs
    │   │   ├── LinqExpressions.cs
    │   │   └── ErrorHandling.cs
    │   └── Complex/
    │       ├── RecursiveMethods.cs
    │       ├── GenericConstraints.cs
    │       └── AsyncPatterns.cs
    └── ExpectedResults/
        ├── CFG_Outputs/
        ├── Dependency_Graphs/
        └── Analysis_Reports/
```

## Component Architecture

### CommandBase Abstract Class
```csharp
public abstract class CommandBase
{
    public abstract string Name { get; }
    public abstract string Description { get; }
    public abstract string ComponentPath { get; }
    
    public abstract Task<TestResult> ExecuteAsync(TestScenario scenario);
    protected abstract void DisplayResults(TestResult result);
    protected abstract TestResult CompareWithExpected(TestResult actual, TestResult expected);
}
```

### Test Scenario Structure
```json
{
  "name": "Simple Method CFG Analysis",
  "description": "Tests CFG extraction for a simple linear method",
  "component": "CSharpMethodBlockAnalyzer",
  "input": {
    "codeFile": "SimpleMethod.cs",
    "methodName": "CalculateSum",
    "options": {
      "includeMetrics": true,
      "verboseOutput": true,
      "generateVisualization": false
    }
  },
  "expectedOutput": {
    "nodeCount": 3,
    "edgeCount": 2,
    "complexity": 1,
    "hasLoops": false,
    "hasConditionals": false
  },
  "validationRules": [
    "nodeCount > 0",
    "edgeCount == nodeCount - 1",
    "complexity >= 1"
  ]
}
```

## Interactive Features

### Navigation Commands
- `list` - Show all available test harnesses
- `search <term>` - Find components matching search term
- `navigate <path>` - Browse to specific component area
- `recent` - Show recently tested components
- `help` - Display available commands

### Execution Features  
- **Real-time Output**: See processing steps as they happen
- **Visual Diffs**: Side-by-side comparison of expected vs actual results
- **Error Highlighting**: Clear display of failures with context
- **Performance Metrics**: Execution time and resource usage
- **Debug Mode**: Step-through execution with state inspection

### Output Formatting
- **Color Coding**: Green for success, red for failures, yellow for warnings
- **Tables**: Structured display of results and comparisons
- **Trees**: Hierarchical display of component relationships
- **Progress Bars**: Long-running operation feedback

## Implementation Phases

### Phase 1: Core Infrastructure
1. Create design documentation ✓
2. Implement `CommandBase` abstract class
3. Build `TestRunner` with visual feedback
4. Create `OutputFormatter` using Spectre.Console
5. Develop `NavigationEngine` for component discovery

### Phase 2: Proof of Concept
1. Implement `CSharpMethodBlockAnalyzer` test harness
2. Create sample test scenarios (Simple, Loop, Conditional methods)
3. Test real execution with actual analyzer
4. Validate output comparison and diff display

### Phase 3: Interactive Menu System
1. Build main program navigation
2. Implement component browsing
3. Add search functionality
4. Create help and documentation system

### Phase 4: Expand Coverage
1. Add `RoslynCfgExtractor` harness
2. Add `DomainModelConverter` harness  
3. Add API Controller harnesses
4. Add Service layer harnesses

### Phase 5: Advanced Features
1. Batch testing capabilities
2. Test configuration management
3. Performance benchmarking
4. Debug and inspection modes
5. Test result history and comparison

## Benefits

### For Learning and Understanding
- **Immediate Feedback**: See code execute with real data instantly
- **Confidence Building**: Trust components through hands-on testing
- **Deep Understanding**: Learn how each component works in isolation
- **Debug Assistance**: Step through complex execution flows

### For Development Workflow
- **Component Testing**: Test individual pieces without full system setup
- **Regression Detection**: Quickly verify changes don't break existing functionality
- **Documentation**: Living examples of how components work
- **Onboarding**: New developers can explore the system interactively

### For Maintenance
- **Change Impact Analysis**: Test affected components after modifications
- **Performance Monitoring**: Track execution time and resource usage
- **Edge Case Testing**: Easily test unusual or problematic inputs
- **Validation**: Ensure components work as expected with various inputs

## Success Metrics

1. **Developer Confidence**: Can understand and trust any component after testing
2. **Discovery Speed**: Find and test relevant components quickly
3. **Execution Clarity**: Clear visibility into what each component does
4. **Debugging Efficiency**: Faster identification of issues and root causes
5. **Onboarding Time**: New developers become productive faster

---

*This design creates an "executable documentation" system where every component can be explored, tested, and understood through direct interaction and observation.*