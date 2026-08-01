# Knowledge Network - C# Backend Architecture Reference

## Document Purpose
This document serves as the **architectural blueprint** for implementing the Knowledge Network C# backend. It defines the complete system structure, component responsibilities, and extension points for future domain expansion (documents, presentations).

**Target Audience**: Claude Code or developers implementing the system  
**Scope**: Complete backend architecture with current focus on code domain  
**Status**: Implementation-ready architecture specification

---

## 📐 System Architecture Overview

```
┌────────────────────────────────────────────────────────────────────────────────┐
│                         KNOWLEDGE NETWORK BACKEND                              │
├────────────────────────────────────────────────────────────────────────────────┤
│                                                                                │
│  ┌──────────────────────────────────────────────────────────────────────┐     │
│  │                         API LAYER (Controllers)                       │     │
│  │  • UnifiedAnalysisController  • GraphController  • HealthController   │     │
│  └────────────────────┬─────────────────────────────────────────────────┘     │
│                       │                                                        │
│  ┌──────────────────────────────────────────────────────────────────────┐     │
│  │                      ORCHESTRATION LAYER                             │     │
│  │  • AnalysisOrchestrator  • DomainRegistry  • RequestRouter           │     │
│  └────────────────────┬─────────────────────────────────────────────────┘     │
│                       │                                                        │
│  ┌──────────────────────────────────────────────────────────────────────┐     │
│  │                         DOMAIN LAYER                                 │     │
│  │  ┌─────────────┐  ┌─────────────┐  ┌─────────────┐                 │     │
│  │  │    CODE     │  │  DOCUMENT   │  │PRESENTATION │                 │     │
│  │  │   DOMAIN    │  │   DOMAIN    │  │   DOMAIN    │                 │     │
│  │  │  (Active)   │  │  (Planned)  │  │  (Planned)  │                 │     │
│  │  └─────────────┘  └─────────────┘  └─────────────┘                 │     │
│  └────────────────────┬─────────────────────────────────────────────────┘     │
│                       │                                                        │
│  ┌──────────────────────────────────────────────────────────────────────┐     │
│  │                      INTELLIGENCE LAYER                              │     │
│  │  • SimilarityEngine  • RelationshipDiscovery  • QualityAssessment    │     │
│  └────────────────────┬─────────────────────────────────────────────────┘     │
│                       │                                                        │
│  ┌──────────────────────────────────────────────────────────────────────┐     │
│  │                    INFRASTRUCTURE LAYER                              │     │
│  │  • GraphStorage  • Caching  • ServiceCommunication  • Monitoring     │     │
│  └──────────────────────────────────────────────────────────────────────┘     │
│                                                                                │
└────────────────────────────────────────────────────────────────────────────────┘
                                      │
                    ┌─────────────────┼─────────────────┐
                    │                 │                 │
        ┌───────────────────┐ ┌───────────────┐ ┌───────────────┐
        │  C# LANGUAGE      │ │   TYPESCRIPT  │ │    PYTHON     │
        │    SERVICE        │ │    SERVICE    │ │   SERVICE     │
        │   (In-Process)    │ │  (JSON-RPC)   │ │  (JSON-RPC)   │
        └───────────────────┘ └───────────────┘ └───────────────┘
```

---

## 📁 Project Structure

```
KnowledgeNetwork.Backend/
│
├── src/
│   ├── KnowledgeNetwork.Api/                 # ASP.NET Core Web API Project
│   │   ├── Controllers/
│   │   │   ├── UnifiedAnalysisController.cs  # Universal analysis endpoint for all domains
│   │   │   ├── GraphController.cs            # Knowledge graph query and manipulation
│   │   │   ├── IntelligenceController.cs     # ML/AI-powered features
│   │   │   ├── ServiceManagementController.cs # Service health and configuration
│   │   │   └── HealthController.cs           # System health and diagnostics
│   │   │
│   │   ├── Middleware/
│   │   │   ├── ErrorHandlingMiddleware.cs    # Global error handling and logging
│   │   │   ├── RequestLoggingMiddleware.cs   # Request/response logging
│   │   │   └── PerformanceMiddleware.cs      # Performance monitoring
│   │   │
│   │   ├── Program.cs                        # Application entry point
│   │   └── Startup.cs                        # Service configuration and DI setup
│   │
│   ├── KnowledgeNetwork.Core/                # Core Domain Logic Library
│   │   ├── Abstractions/
│   │   │   ├── IDomainAnalyzer.cs           # Base interface for all domain analyzers
│   │   │   ├── IAnalysisOrchestrator.cs     # Orchestration of analysis requests
│   │   │   ├── IDomainRegistry.cs           # Domain registration and discovery
│   │   │   ├── IKnowledgeNode.cs            # Universal node interface
│   │   │   └── IKnowledgeRelationship.cs    # Universal relationship interface
│   │   │
│   │   ├── Models/
│   │   │   ├── KnowledgeNode.cs             # Universal node implementation
│   │   │   ├── KnowledgeRelationship.cs     # Universal relationship implementation
│   │   │   ├── KnowledgeGraph.cs            # Graph structure model
│   │   │   ├── AnalysisRequest.cs           # Generic analysis request
│   │   │   ├── AnalysisResponse.cs          # Generic analysis response
│   │   │   ├── DomainCapabilities.cs        # Domain capability descriptor
│   │   │   └── VisualizationContext.cs      # Visualization context definitions
│   │   │
│   │   ├── Orchestration/
│   │   │   ├── AnalysisOrchestrator.cs      # Main orchestration logic
│   │   │   ├── DomainRegistry.cs            # Domain registration implementation
│   │   │   ├── RequestRouter.cs             # Routes requests to appropriate domains
│   │   │   └── ResultAggregator.cs          # Aggregates multi-domain results
│   │   │
│   │   └── Extensions/
│   │       ├── ServiceCollectionExtensions.cs # DI registration extensions
│   │       └── KnowledgeNodeExtensions.cs    # Node manipulation helpers
│   │
│   ├── KnowledgeNetwork.Domains.Code/        # Code Domain Implementation
│   │   ├── Abstractions/
│   │   │   ├── ILanguageAnalysisService.cs  # Language-specific analysis interface
│   │   │   ├── IServiceRegistry.cs          # Language service registry
│   │   │   ├── ICodeParser.cs               # Code parsing interface
│   │   │   └── IControlFlowAnalyzer.cs      # CFG analysis interface
│   │   │
│   │   ├── Analyzers/
│   │   │   ├── CodeDomainAnalyzer.cs        # Main code domain analyzer
│   │   │   ├── ControlFlowAnalyzer.cs       # CFG extraction
│   │   │   ├── CallGraphAnalyzer.cs         # Call graph extraction
│   │   │   ├── DependencyAnalyzer.cs        # Dependency analysis
│   │   │   └── ArchitecturalAnalyzer.cs     # Architectural pattern detection
│   │   │
│   │   ├── Services/
│   │   │   ├── LanguageServiceRegistry.cs   # Manages language services
│   │   │   ├── CSharpAnalysisService.cs     # C# analysis (local Roslyn)
│   │   │   ├── TypeScriptServiceClient.cs   # TypeScript service client
│   │   │   ├── PythonServiceClient.cs       # Python service client
│   │   │   └── ServiceHealthMonitor.cs      # Monitors service health
│   │   │
│   │   ├── Models/
│   │   │   ├── CodeNode.cs                  # Code-specific node type
│   │   │   ├── ControlFlowGraph.cs          # CFG model
│   │   │   ├── CallGraph.cs                 # Call graph model
│   │   │   ├── CodeAnalysisResult.cs        # Code analysis results
│   │   │   └── LanguageServiceConfig.cs     # Service configuration
│   │   │
│   │   └── Converters/
│   │       ├── RoslynToKnowledgeConverter.cs # Roslyn → Knowledge Node
│   │       ├── CFGToVisualizationConverter.cs # CFG → Visualization format
│   │       └── G6DataConverter.cs           # Convert to G6 format
│   │
│   ├── KnowledgeNetwork.Domains.Documents/   # Document Domain (Future)
│   │   ├── Abstractions/
│   │   │   ├── IDocumentProcessor.cs        # Document processing interface
│   │   │   ├── IClassificationService.cs    # Document classification
│   │   │   └── ISummarizationService.cs     # Document summarization
│   │   │
│   │   ├── Analyzers/
│   │   │   ├── DocumentDomainAnalyzer.cs    # Main document analyzer (stub)
│   │   │   └── README.md                    # "Implement in Phase 2"
│   │   │
│   │   └── Models/
│   │       └── DocumentNode.cs              # Document-specific node type (stub)
│   │
│   ├── KnowledgeNetwork.Domains.Presentations/ # Presentation Domain (Future)
│   │   ├── Abstractions/
│   │   │   └── IPresentationProcessor.cs    # Presentation processing interface
│   │   │
│   │   ├── Analyzers/
│   │   │   ├── PresentationDomainAnalyzer.cs # Main presentation analyzer (stub)
│   │   │   └── README.md                    # "Implement in Phase 3"
│   │   │
│   │   └── Models/
│   │       └── PresentationNode.cs          # Presentation-specific node (stub)
│   │
│   ├── KnowledgeNetwork.Intelligence/        # ML/AI Intelligence Layer
│   │   ├── Abstractions/
│   │   │   ├── IIntelligenceService.cs      # Main intelligence interface
│   │   │   ├── ISimilarityEngine.cs         # Similarity calculation
│   │   │   ├── IRelationshipDiscovery.cs    # Relationship detection
│   │   │   └── IQualityAssessment.cs        # Quality metrics
│   │   │
│   │   ├── Services/
│   │   │   ├── BasicIntelligenceService.cs  # Simple rule-based implementation
│   │   │   ├── SimilarityEngine.cs          # Basic similarity (upgrade to ML later)
│   │   │   ├── RelationshipDiscovery.cs     # Pattern-based relationships
│   │   │   └── QualityAssessment.cs         # Rule-based quality checks
│   │   │
│   │   └── Models/
│   │       ├── SimilarityResult.cs          # Similarity calculation results
│   │       ├── QualityMetrics.cs            # Quality assessment metrics
│   │       └── Recommendation.cs            # AI recommendations
│   │
│   └── KnowledgeNetwork.Infrastructure/      # Infrastructure Services
│       ├── Graph/
│       │   ├── IKnowledgeGraphService.cs    # Graph storage interface
│       │   ├── IEdgeService.cs              # Edge-specific operations
│       │   ├── KnowledgeGraphService.cs     # Graph implementation
│       │   ├── EdgeService.cs               # Edge implementation
│       │   ├── GraphQuery.cs                # Graph query builder
│       │   └── PostgreSQLGraphAdapter.cs    # PostgreSQL + Apache AGE adapter
│       │
│       ├── Caching/
│       │   ├── ICacheService.cs             # Caching interface
│       │   ├── MemoryCacheService.cs        # In-memory caching
│       │   ├── DistributedCacheService.cs   # Redis caching (future)
│       │   └── CacheKeyGenerator.cs         # Consistent cache key generation
│       │
│       ├── Communication/
│       │   ├── IServiceCommunication.cs     # Service communication interface
│       │   ├── JsonRpcClient.cs             # JSON-RPC client for services
│       │   ├── ServiceDiscovery.cs          # Service discovery mechanism
│       │   └── CircuitBreaker.cs            # Circuit breaker pattern
│       │
│       ├── Storage/
│       │   ├── IStorageService.cs           # Storage abstraction
│       │   ├── FileStorageService.cs        # Local file storage
│       │   └── BlobStorageService.cs        # Cloud blob storage (future)
│       │
│       └── Monitoring/
│           ├── IMetricsCollector.cs         # Metrics collection interface
│           ├── MetricsCollector.cs          # Metrics implementation
│           ├── HealthCheckService.cs        # System health monitoring
│           └── PerformanceMonitor.cs        # Performance tracking
│
├── tests/
│   ├── KnowledgeNetwork.Core.Tests/
│   ├── KnowledgeNetwork.Domains.Code.Tests/
│   └── KnowledgeNetwork.Infrastructure.Tests/
│
└── docs/
    ├── architecture/
    │   ├── README.md                         # Architecture overview
    │   ├── domain-design.md                  # Domain layer design
    │   └── service-communication.md          # Service communication patterns
    └── api/
        └── api-specification.yaml            # OpenAPI specification
```

---

## 🔌 Core Interfaces

### Orchestration Layer Interfaces

```csharp
// IDomainAnalyzer.cs
public interface IDomainAnalyzer
{
    // Unique identifier for this domain (e.g., "code", "document", "presentation")
    string DomainId { get; }
    
    // Analyze content and produce knowledge nodes
    Task<KnowledgeNode> AnalyzeAsync(AnalysisRequest request);
    
    // Check if this domain can handle the given content type
    Task<bool> CanAnalyzeAsync(string contentType);
    
    // Get capabilities of this domain analyzer
    DomainCapabilities GetCapabilities();
}

// IAnalysisOrchestrator.cs
public interface IAnalysisOrchestrator
{
    // Orchestrate analysis across appropriate domains
    Task<AnalysisResponse> AnalyzeAsync(AnalysisRequest request);
    
    // Analyze multiple items in parallel
    Task<BatchAnalysisResponse> AnalyzeBatchAsync(BatchAnalysisRequest request);
    
    // Get visualization data for analyzed content
    Task<VisualizationData> GetVisualizationAsync(string analysisId, VisualizationContext context);
}

// IDomainRegistry.cs
public interface IDomainRegistry
{
    // Register a domain analyzer
    void RegisterDomain(string domainId, IDomainAnalyzer analyzer);
    
    // Get a specific domain analyzer
    IDomainAnalyzer GetDomain(string domainId);
    
    // Get all available domain IDs
    IEnumerable<string> GetAvailableDomains();
    
    // Get analyzer for specific content type
    IDomainAnalyzer GetAnalyzerForContent(string contentType);
}
```

### Code Domain Interfaces

```csharp
// ILanguageAnalysisService.cs
public interface ILanguageAnalysisService
{
    // Language identifier (e.g., "csharp", "typescript", "python")
    string LanguageId { get; }
    
    // Analyze code and extract comprehensive information
    Task<CodeAnalysisResult> AnalyzeAsync(CodeAnalysisRequest request);
    
    // Extract control flow graph
    Task<ControlFlowGraph> ExtractControlFlowAsync(string code);
    
    // Extract call graph
    Task<CallGraph> ExtractCallGraphAsync(string code);
    
    // Check service health
    Task<bool> IsHealthyAsync();
}

// IServiceRegistry.cs
public interface IServiceRegistry
{
    // Get language service by language ID
    Task<ILanguageAnalysisService> GetServiceAsync(string languageId);
    
    // Register a new language service
    Task RegisterServiceAsync(string languageId, ServiceConfiguration config);
    
    // Get all available language IDs
    Task<IEnumerable<string>> GetAvailableLanguagesAsync();
    
    // Check health of a specific service
    Task<ServiceHealth> CheckServiceHealthAsync(string languageId);
}
```

### Intelligence Layer Interfaces

```csharp
// IIntelligenceService.cs
public interface IIntelligenceService
{
    // Find similar nodes using ML/pattern matching
    Task<IEnumerable<SimilarityResult>> FindSimilarAsync(KnowledgeNode node, int limit = 10);
    
    // Discover relationships between nodes
    Task<IEnumerable<KnowledgeRelationship>> DiscoverRelationshipsAsync(IEnumerable<KnowledgeNode> nodes);
    
    // Assess quality of knowledge nodes
    Task<QualityMetrics> AssessQualityAsync(KnowledgeNode node);
    
    // Get recommendations for improvements
    Task<IEnumerable<Recommendation>> GetRecommendationsAsync(AnalysisContext context);
}

// ISimilarityEngine.cs
public interface ISimilarityEngine
{
    // Calculate similarity between two nodes
    Task<double> CalculateSimilarityAsync(KnowledgeNode node1, KnowledgeNode node2);
    
    // Find nodes similar to target
    Task<IEnumerable<SimilarityResult>> FindSimilarNodesAsync(KnowledgeNode target, IEnumerable<KnowledgeNode> candidates);
    
    // Group nodes by similarity
    Task<IEnumerable<NodeCluster>> ClusterBySimilarityAsync(IEnumerable<KnowledgeNode> nodes);
}
```

### Infrastructure Interfaces

```csharp
// IKnowledgeGraphService.cs
public interface IKnowledgeGraphService
{
    // Node operations
    Task<KnowledgeNode> AddNodeAsync(KnowledgeNode node);
    Task<KnowledgeNode> GetNodeAsync(string nodeId);
    Task<IEnumerable<KnowledgeNode>> GetNodesAsync(NodeFilter filter);
    Task<KnowledgeNode> UpdateNodeAsync(string nodeId, KnowledgeNode node);
    Task DeleteNodeAsync(string nodeId);
    
    // Relationship operations
    Task<KnowledgeRelationship> AddRelationshipAsync(KnowledgeRelationship relationship);
    Task<IEnumerable<KnowledgeRelationship>> GetRelationshipsAsync(string nodeId);
    
    // Graph operations
    Task<KnowledgeGraph> GetSubgraphAsync(GraphQuery query);
    Task<IEnumerable<KnowledgeNode>> SearchAsync(SearchCriteria criteria);
    Task<GraphStatistics> GetStatisticsAsync();
}

// ICacheService.cs
public interface ICacheService
{
    // Get cached value
    Task<T> GetAsync<T>(string key) where T : class;
    
    // Set cached value with optional expiration
    Task SetAsync<T>(string key, T value, TimeSpan? expiration = null) where T : class;
    
    // Remove cached value
    Task RemoveAsync(string key);
    
    // Check if key exists
    Task<bool> ExistsAsync(string key);
    
    // Clear all cache entries matching pattern
    Task ClearAsync(string pattern = "*");
}
```

---

## 🔄 Data Flow

### Analysis Request Flow
```
1. HTTP Request → UnifiedAnalysisController
2. Controller → AnalysisOrchestrator
3. Orchestrator → DomainRegistry (determine appropriate domain)
4. DomainRegistry → CodeDomainAnalyzer (for code content)
5. CodeDomainAnalyzer → LanguageServiceRegistry (determine language)
6. LanguageServiceRegistry → Appropriate Language Service
7. Language Service → Analysis Results
8. Results → KnowledgeNode Conversion
9. KnowledgeNodes + KnowledgeEdges → KnowledgeGraphService (persistence)
10. KnowledgeNodes + KnowledgeEdges → Response to Client
11. Client processes nodes and edges separately for visualization
```

### Cross-Domain Query Flow
```
1. Search Request → GraphController
2. GraphController → KnowledgeGraphService
3. KnowledgeGraphService → Database Query
4. Results → IntelligenceService (enhancement)
5. IntelligenceService → Similarity/Relationship Analysis
6. Enhanced Results → Client
```

---

## 🚀 Implementation Phases

### Phase 1: Core Infrastructure (Current)
- ✅ Implement core abstractions and models
- ✅ Set up project structure
- ✅ Implement CodeDomainAnalyzer
- ✅ Integrate existing Roslyn analyzer
- ✅ Basic KnowledgeGraphService (in-memory)
- ✅ Simple caching with MemoryCache

### Phase 2: Multi-Language Support
- 🔄 Add TypeScript service client
- 🔄 Add Python service client
- 🔄 Implement service health monitoring
- 🔄 Add circuit breaker pattern
- 🔄 Implement PostgreSQL graph storage

### Phase 3: Intelligence Features
- 📋 Implement similarity engine
- 📋 Add relationship discovery
- 📋 Implement quality assessment
- 📋 Add recommendation engine

### Phase 4: Document Domain
- 📋 Implement DocumentDomainAnalyzer
- 📋 Add document processing services
- 📋 Integrate with existing graph

### Phase 5: Presentation Domain
- 📋 Implement PresentationDomainAnalyzer
- 📋 Add PowerPoint processing
- 📋 Complete multi-domain integration

---

## 🎯 Key Design Decisions

### 1. Domain Separation
**Decision**: Separate projects for each domain  
**Rationale**: Allows independent development and deployment of domains

### 2. Interface-First Design
**Decision**: Define all interfaces before implementation  
**Rationale**: Ensures clean contracts and testability

### 3. Orchestration Pattern
**Decision**: Central orchestrator coordinates all domains  
**Rationale**: Simplifies client interaction and enables cross-domain operations

### 4. Graph-Centric Storage
**Decision**: All domains produce nodes in unified graph  
**Rationale**: Enables powerful cross-domain queries and relationships

### 5. Progressive Enhancement
**Decision**: Start with basic features, add ML/AI later  
**Rationale**: Delivers value quickly while maintaining upgrade path

---

## 📝 Configuration

### appsettings.json Structure
```json
{
  "KnowledgeNetwork": {
    "Domains": {
      "Code": {
        "Enabled": true,
        "Languages": {
          "CSharp": {
            "ServiceType": "InProcess",
            "EnableCaching": true
          },
          "TypeScript": {
            "ServiceType": "JsonRpc",
            "Endpoint": "http://localhost:3001",
            "Timeout": 30
          },
          "Python": {
            "ServiceType": "JsonRpc",
            "Endpoint": "http://localhost:3002",
            "Timeout": 30
          }
        }
      },
      "Document": {
        "Enabled": false,
        "PlannedPhase": 2
      },
      "Presentation": {
        "Enabled": false,
        "PlannedPhase": 3
      }
    },
    "Intelligence": {
      "SimilarityEngine": "Basic",
      "EnableMLFeatures": false
    },
    "Infrastructure": {
      "GraphStorage": "InMemory",
      "CacheProvider": "Memory",
      "EnableMetrics": true,
      "EnableHealthChecks": true
    }
  }
}
```

---

## 🚀 Service Coordination and Performance Strategy

### **IDE-Style Analysis Architecture**

**Performance-First Design Philosophy:**
```
User Experience Priority:
┌─────────────────────────────────────────────────────────────────┐
│                    PERCEIVED PERFORMANCE                        │
├─────────────────────────────────────────────────────────────────┤
│                                                                 │
│  Immediate Response (< 100ms)     Background Processing         │
│  ┌─────────────────────────┐      ┌─────────────────────────┐   │
│  │ Current Viewport        │      │ Nearby Methods          │   │
│  │ Recently Edited         │      │ Full File Analysis      │   │
│  │ User Focus Area         │      │ Project Dependencies    │   │
│  └─────────────────────────┘      └─────────────────────────┘   │
│                                                                 │
│  Progressive Enhancement           Smart Caching                │
│  ┌─────────────────────────┐      ┌─────────────────────────┐   │
│  │ Simple → Complex        │      │ Compilation Reuse       │   │
│  │ Syntax → Semantic       │      │ Method-Level Cache      │   │
│  │ Structure → Intelligence│      │ Incremental Updates     │   │
│  └─────────────────────────┘      └─────────────────────────┘   │
└─────────────────────────────────────────────────────────────────┘
```

### **Smart Coordination Service Pattern**

**Focus-Driven Analysis:**
```csharp
public class SmartAnalysisCoordinator
{
    // User-centric analysis prioritization
    public async Task<AnalysisResult> AnalyzeUserFocusAsync(UserContext context)
    {
        // 1. Create focused compilation (NOT full solution)
        var focusedCompilation = CreateViewportCompilation(
            primaryFile: context.CurrentFile,
            dependencies: GetEssentialDependencies(context.CurrentFile),
            optimizeFor: AnalysisSpeed.Interactive  // < 100ms target
        );
        
        // 2. Prioritize immediate needs
        var immediateMethods = GetMethodsInViewport(context.VisibleLines);
        var immediateResults = await AnalyzeMethodsBatch(focusedCompilation, immediateMethods);
        
        // 3. Background processing for context
        _ = Task.Run(() => AnalyzeNearbyCodeAsync(context));
        
        return immediateResults;
    }
}
```

### **Optimal Interface Design for Worker Services**

**Why Compilation + MethodDeclarationSyntax is Correct:**

**✅ Resource Efficiency:**
```csharp
// Single compilation shared across method analysis - very efficient
var compilation = CreateFocusedCompilation(relevantFiles);

await Parallel.ForEachAsync(methodsOfInterest, async method => 
    await analyzer.ExtractControlFlowAsync(compilation, method));
```

**✅ Clean Separation of Concerns:**
- **Coordinator:** Codebase parsing, compilation creation, work distribution
- **Worker:** Focused CFG extraction from pre-processed inputs
- **No Resource Waste:** Compilation context reused efficiently

**✅ Performance Benefits:**
- Parallel method analysis with shared semantic context
- No repeated parsing/compilation overhead  
- Smart caching at compilation level

### **Analysis Complexity Management**

**Performance Reality Check:**
```
Complexity Analysis:
Per Method: O(B + E) where B = blocks, E = edges
Per File:   O(M × (B + E)) where M = methods  
Large App:  10,000+ files × 50+ methods × 10+ blocks = Millions of operations

Strategy: Focus + Background + Cache
```

**Smart Batching Strategy:**
```csharp
public class PerformanceOptimizedAnalysis
{
    // Viewport-based analysis (immediate)
    public async Task<CFGResult[]> AnalyzeViewportAsync(
        Compilation focusedCompilation,      // Pre-created, scoped compilation
        MethodDeclarationSyntax[] methods)   // Methods visible to user
    {
        // Parallel analysis of user's immediate focus
        return await Parallel.ForEachAsync(methods, async method =>
            await _analyzer.ExtractControlFlowAsync(focusedCompilation, method));
    }
    
    // Background analysis (progressive)  
    public async Task EnhanceAnalysisAsync(
        Compilation compilation,
        CancellationToken backgroundToken)
    {
        // Lower priority, cancellable when user focus changes
        await AnalyzeRemainingMethods(compilation, backgroundToken);
    }
}
```

### **Internal Worker Architecture**

**Clean Separation Within CSharpMethodBlockAnalyzer:**
```csharp
public class CSharpMethodBlockAnalyzer : ICSharpMethodBlockAnalyzer
{
    // Interface optimized for coordination service
    public async Task<MethodBlockGraph?> ExtractControlFlowAsync(
        Compilation compilation,           // Efficient resource sharing
        MethodDeclarationSyntax method)    // Specific work unit
    {
        // Internal clean architecture
        var operation = await _operationExtractor.ExtractAsync(compilation, method);
        var cfgStructure = _cfgBuilder.BuildStructure(operation);
        return _domainConverter.ConvertToDomainModel(cfgStructure);
    }
    
    // Internal components (clean separation of concerns)
    private readonly IRoslynOperationExtractor _operationExtractor;
    private readonly ICfgStructureBuilder _cfgBuilder;
    private readonly IDomainModelConverter _domainConverter;
}
```

### **Caching Strategy for Performance**

**Multi-Level Caching:**
```csharp
public class AnalysisCacheStrategy
{
    // L1: Compilation cache (expensive to create)
    private readonly IMemoryCache _compilationCache;
    
    // L2: Method CFG cache (frequent access)  
    private readonly IMemoryCache _cfgCache;
    
    // L3: Viewport analysis cache (user focus)
    private readonly IMemoryCache _viewportCache;
    
    public async Task<MethodBlockGraph?> GetOrAnalyzeAsync(
        string fileHash, 
        string methodSignature)
    {
        // Check cache hierarchy before expensive analysis
        return await _cfgCache.GetOrCreateAsync(
            $"{fileHash}:{methodSignature}",
            factory: () => PerformAnalysis());
    }
}
```

### **Real-World Performance Targets**

**Based on IDE User Experience Research:**
- **Immediate Response:** < 100ms for viewport methods
- **File Analysis:** < 2s for typical files (< 1000 lines)  
- **Background Enhancement:** < 30s for project context
- **Memory Efficiency:** Focused compilations vs. full solution loading

**Key Architectural Decisions:**
1. **Interface Design:** Compilation + Method syntax optimizes for real-world coordination
2. **Resource Sharing:** Single compilation context for parallel method analysis
3. **Progressive Enhancement:** Immediate + background analysis strategy
4. **Smart Caching:** Multi-level cache hierarchy for performance
5. **Separation of Concerns:** Clean internal architecture within optimized external interface

---

## 🔧 Development Guidelines

### Naming Conventions
- **Interfaces**: Prefix with `I` (e.g., `IAnalysisOrchestrator`)
- **Abstract Classes**: Suffix with `Base` (e.g., `DomainAnalyzerBase`)
- **Services**: Suffix with `Service` (e.g., `CacheService`)
- **Models**: No prefix/suffix (e.g., `KnowledgeNode`)

### Project Dependencies
```
KnowledgeNetwork.Api
  → KnowledgeNetwork.Core
  → KnowledgeNetwork.Domains.Code
  → KnowledgeNetwork.Intelligence
  → KnowledgeNetwork.Infrastructure

KnowledgeNetwork.Domains.Code
  → KnowledgeNetwork.Core
  → KnowledgeNetwork.Infrastructure

KnowledgeNetwork.Intelligence
  → KnowledgeNetwork.Core
  → KnowledgeNetwork.Infrastructure
```

### Testing Strategy
- **Unit Tests**: Test individual components in isolation
- **Integration Tests**: Test component interactions
- **E2E Tests**: Test complete analysis workflows
- **Performance Tests**: Ensure response time requirements

---

## 🎯 Success Criteria

### Functional Requirements
- ✅ Support C#, TypeScript, Python code analysis
- ✅ Unified API for all domains
- ✅ Knowledge graph with cross-domain queries
- ✅ Extensible architecture for new domains

### Performance Requirements
- 🎯 Single file analysis: <2 seconds
- 🎯 Project analysis: <30 seconds for 100 files
- 🎯 Graph queries: <100ms for typical queries
- 🎯 Concurrent requests: Support 10+ simultaneous analyses

### Quality Requirements
- 🎯 95%+ test coverage for core components
- 🎯 Zero critical security vulnerabilities
- 🎯 Comprehensive error handling
- 🎯 Full API documentation

---

**This architecture provides a solid foundation for Knowledge Network's backend, supporting current code analysis needs while maintaining clear paths for future document and presentation domain expansion.**