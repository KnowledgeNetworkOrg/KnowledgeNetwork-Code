using KnowledgeNetwork.Domains.Code.Analyzers.Files;
using KnowledgeNetwork.Domains.Code.Analyzers.Files.Abstractions;
using KnowledgeNetwork.Domains.Code.Analyzers.Files.DependencyAnalyzers;
using KnowledgeNetwork.Domains.Code.Analyzers.Files.Extractors;
using KnowledgeNetwork.Domains.Code.Analyzers.Files.Utilities;
using KnowledgeNetwork.Domains.Code.Tests.Unit.Analyzers.Files.TestInfrastructure;
using KnowledgeNetwork.Domains.Code.Models.Files;
using KnowledgeNetwork.Domains.Code.Models.Common;
using KnowledgeNetwork.Tests.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.CodeAnalysis;
using Shouldly;
using Xunit;

namespace KnowledgeNetwork.Domains.Code.Tests.Service.Analyzers.Files;

/// <summary>
/// Service tests for CSharpFileDependencyAnalyzer orchestrator.
/// Tests that the main analyzer correctly coordinates all 15 specialized components
/// using REAL analysis logic + TEST DOUBLES for I/O operations.
/// This validates our core analysis behavior without external dependencies.
/// </summary>
public class CSharpFileDependencyAnalyzerTests
{
    private readonly ICSharpFileDependencyAnalyzer _analyzer;
    private readonly ILogger<CSharpFileDependencyAnalyzer> _logger;

    public CSharpFileDependencyAnalyzerTests()
    {
        _logger = new TestLogger<CSharpFileDependencyAnalyzer>();
        _analyzer = CreateAnalyzerWithTestDoubles();
    }

    /// <summary>
    /// 🔴 RED PHASE: This test validates basic file dependency analysis works.
    ///
    /// BEHAVIOR STORY: When analyzing a simple project with basic C# files,
    /// the analyzer should coordinate all components to produce a complete
    /// dependency graph showing files and their relationships.
    ///
    /// USER VALUE: Users need to see how their files connect to each other
    /// for architecture understanding and refactoring decisions.
    /// </summary>
    [Fact]
    public async Task AnalyzeProjectAsync_WithSimpleProject_ShouldReturnValidGraph()
    {
        // Arrange - Using superior FileAnalysisTestDataBuilder
        var (compilation, syntaxTrees) = FileAnalysisTestDataBuilder.Create()
            .WithAssemblyName("SimpleProject")
            .WithSimpleClass("UserService.cs", "UserService", "Services")
            .WithSimpleClass("User.cs", "User", "Models")
            .Build();

        // Act - Test the orchestrator coordinates all 15 components
        var result = await _analyzer.AnalyzeProjectAsync(compilation, "SimpleProject", "TestPath");

        // Assert - Expected behavior validation
        result.ShouldNotBeNull("Analyzer should return a valid dependency graph");
        result.ScopeName.ShouldBe("SimpleProject");
        result.Files.ShouldNotBeEmpty("Should detect files in the project");
        result.Files.Count.ShouldBe(2, "Should find both UserService.cs and User.cs");

        // Verify each specialized analyzer contributed
        result.UsingDependencies.ShouldNotBeNull("Using dependency analyzer should run");
        result.NamespaceDependencies.ShouldNotBeNull("Namespace dependency analyzer should run");
        result.TypeReferenceDependencies.ShouldNotBeNull("Type reference analyzer should run");
        result.AssemblyDependencies.ShouldNotBeNull("Assembly dependency analyzer should run");
    }

    /// <summary>
    /// 🔴 RED PHASE: This test validates cross-file dependency detection.
    ///
    /// BEHAVIOR STORY: When files reference each other through types or namespaces,
    /// the analyzer should detect these relationships and create appropriate edges.
    ///
    /// USER VALUE: Users need to understand coupling between files to make
    /// informed architectural decisions and identify refactoring opportunities.
    /// </summary>
    [Fact]
    public async Task AnalyzeProjectAsync_WithCrossDependentFiles_ShouldCreateDependencyEdges()
    {
        // Arrange - Using domain-specific test builder for complex scenario
        var (compilation, syntaxTrees) = FileAnalysisTestDataBuilder.Create()
            .WithAssemblyName("CrossDependentProject")
            .WithCrossDependentFiles() // ServiceA depends on User model
            .Build();

        // Act - Test cross-file dependency detection
        var result = await _analyzer.AnalyzeProjectAsync(compilation, "CrossDependentProject", "TestPath");

        // Assert - Cross-dependency validation
        result.ShouldNotBeNull();
        result.Files.Count.ShouldBe(2, "Should detect ServiceA.cs and User.cs");

        // Verify dependency edges were created between files
        var serviceFile = result.Files.FirstOrDefault(f => f.FileName.Contains("ServiceA"));
        var userFile = result.Files.FirstOrDefault(f => f.FileName.Contains("User"));

        serviceFile.ShouldNotBeNull("Should find ServiceA.cs file");
        userFile.ShouldNotBeNull("Should find User.cs file");

        // Validate that dependency analyzers detected the relationship
        // ServiceA uses TestProject.Models namespace (where User is defined)
        result.NamespaceDependencies.ShouldNotBeEmpty("Should detect namespace dependency");
        result.TypeReferenceDependencies.ShouldNotBeEmpty("Should detect type reference from ServiceA to User");
    }

    /// <summary>
    /// 🔴 RED PHASE: This test validates edge case handling.
    ///
    /// BEHAVIOR STORY: When analyzing an empty project, the analyzer should
    /// handle gracefully and return an empty but valid dependency graph.
    ///
    /// USER VALUE: Users should get consistent behavior even with edge cases,
    /// ensuring the tool is robust for various project states.
    /// </summary>
    [Fact]
    public async Task AnalyzeProjectAsync_WithEmptyProject_ShouldReturnEmptyGraph()
    {
        // Arrange - Edge case: empty project
        var emptyCompilation = CompilationFactory.CreateBasic("", "EmptyProject").compilation;

        // Act - Test edge case handling
        var result = await _analyzer.AnalyzeProjectAsync(emptyCompilation, "EmptyProject", "TestPath");

        // Assert - Graceful handling validation
        result.ShouldNotBeNull("Should handle empty projects gracefully");
        result.ScopeName.ShouldBe("EmptyProject");
        result.Files.ShouldBeEmpty("Empty project should have no files");
        result.UsingDependencies.ShouldBeEmpty("Empty project should have no using dependencies");
        result.NamespaceDependencies.ShouldBeEmpty("Empty project should have no namespace dependencies");
    }

    /// <summary>
    /// 🔴 RED PHASE: This test validates complex using directive analysis.
    ///
    /// BEHAVIOR STORY: When files contain global usings, static usings, and aliases,
    /// the analyzer should detect all these different using directive types.
    ///
    /// USER VALUE: Users need comprehensive dependency analysis to understand
    /// all the ways their files connect to external code.
    /// </summary>
    [Fact]
    public async Task AnalyzeProjectAsync_WithComplexUsingDirectives_ShouldDetectAllUsingTypes()
    {
        // Arrange - Complex using directive scenario
        var (compilation, syntaxTrees) = FileAnalysisTestDataBuilder.Create()
            .WithAssemblyName("ComplexUsingsProject")
            .WithComplexUsingDirectives() // Contains global, static, and alias usings
            .Build();

        // Act - Test complex using directive detection
        var result = await _analyzer.AnalyzeProjectAsync(compilation, "ComplexUsingsProject", "TestPath");

        // Assert - Complex using validation
        result.ShouldNotBeNull();
        result.Files.ShouldNotBeEmpty();

        var complexFile = result.Files.First();
        complexFile.UsingDirectives.ShouldNotBeEmpty("Should detect using directives");

        // Verify using dependency analyzer processed different directive types
        result.UsingDependencies.ShouldNotBeEmpty("Should create using dependency edges");

        // Should detect different types of using directives
        complexFile.UsingDirectives.ShouldContain("System.Collections.Generic", "Should detect standard collection usings");
        complexFile.UsingDirectives.ShouldContain("System.Linq", "Should detect LINQ usings");

        // Should detect global usings separately
        complexFile.GlobalUsings.ShouldContain("System", "Should detect global using directives");
    }

    /// <summary>
    /// 🔴 RED PHASE: This test validates error handling and logging.
    ///
    /// BEHAVIOR STORY: When the analyzer encounters issues, it should
    /// log appropriate messages and handle errors gracefully.
    ///
    /// USER VALUE: Users need reliable analysis even when code has issues,
    /// with clear feedback about what went wrong.
    /// </summary>
    [Fact]
    public async Task AnalyzeProjectAsync_ShouldLogAnalysisProgress()
    {
        // Arrange
        var (compilation, syntaxTrees) = FileAnalysisTestDataBuilder.Create()
            .WithSimpleClass()
            .Build();

        // Act
        var result = await _analyzer.AnalyzeProjectAsync(compilation, "TestProject", "TestPath");

        // Assert - Verify logging behavior
        var testLogger = _logger as TestLogger<CSharpFileDependencyAnalyzer>;
        testLogger.ShouldNotBeNull();
        testLogger.LogMessages.ShouldNotBeEmpty("Should log analysis progress");
        testLogger.LogMessages.ShouldContain(m => m.Contains("Starting file dependency analysis"),
            "Should log analysis start");
    }

    /// <summary>
    /// 🟢 GREEN PHASE: Creates analyzer with OPTIMAL service test configuration.
    /// Uses REAL analysis components + TEST DOUBLES for I/O operations.
    /// This validates our analysis logic without filesystem dependencies.
    /// </summary>
    private ICSharpFileDependencyAnalyzer CreateAnalyzerWithTestDoubles()
    {
        // STRATEGY: Real analysis components + Test doubles for I/O
        // This gives us fast tests that validate actual analysis behavior

        // 1. Create I/O test doubles (fast, no external dependencies)
        var filePathResolver = new TestFilePathResolver();
        var fileMetricsCalculator = new TestFileMetricsCalculator();

        // 2. Create REAL analysis utilities (our core value)
        var fileSyntaxUtilities = new FileSyntaxUtilities();

        // 3. Create REAL extractor components (content extraction layer)
        var usingDirectiveExtractor = new UsingDirectiveExtractor();
        var namespaceExtractor = new NamespaceExtractor();
        var typeExtractor = new TypeExtractor(fileSyntaxUtilities);

        // 4. Create file node factory with mixed real/test components
        var fileNodeFactory = new FileNodeFactory(
            new TestLogger<FileNodeFactory>(),
            filePathResolver,              // TEST DOUBLE
            fileSyntaxUtilities,           // REAL
            usingDirectiveExtractor,       // REAL
            namespaceExtractor,            // REAL
            typeExtractor,                 // REAL
            fileMetricsCalculator);        // TEST DOUBLE

        // 5. Create REAL dependency analyzer components (analysis layer)
        var usingDependencyAnalyzer = new UsingDependencyAnalyzer(
            new TestLogger<UsingDependencyAnalyzer>(),
            fileSyntaxUtilities);
        var namespaceDependencyAnalyzer = new NamespaceDependencyAnalyzer(
            new TestLogger<NamespaceDependencyAnalyzer>());
        var typeReferenceDependencyAnalyzer = new TypeReferenceDependencyAnalyzer(
            new TestLogger<TypeReferenceDependencyAnalyzer>());
        var assemblyDependencyAnalyzer = new AssemblyDependencyAnalyzer(
            new TestLogger<AssemblyDependencyAnalyzer>());

        // 6. Create main orchestrator (coordinates all components)
        return new CSharpFileDependencyAnalyzer(
            _logger,
            fileNodeFactory,
            usingDependencyAnalyzer,
            namespaceDependencyAnalyzer,
            typeReferenceDependencyAnalyzer,
            assemblyDependencyAnalyzer);
    }
}

/// <summary>
/// Test double for FilePathResolver - handles test file paths without filesystem operations
/// </summary>
public class TestFilePathResolver : IFilePathResolver
{
    public string GetRelativePath(string filePath)
    {
        // For test scenarios: return just the filename as relative path
        return Path.GetFileName(filePath);
    }

    public FileType DetermineFileType(string fileName, string filePath)
    {
        var lowerFileName = fileName.ToLowerInvariant();

        if (lowerFileName.Contains("test"))
            return FileType.Test;

        if (lowerFileName.EndsWith(".designer.cs"))
            return FileType.Designer;

        if (lowerFileName.EndsWith(".g.cs") || lowerFileName.EndsWith(".generated.cs"))
            return FileType.Generated;

        return FileType.Source;
    }
}

/// <summary>
/// Test double for FileMetricsCalculator - provides test metrics without file I/O
/// </summary>
public class TestFileMetricsCalculator : IFileMetricsCalculator
{
    public FileMetrics CalculateFileMetrics(FileNode fileNode, SyntaxNode root)
    {
        return new FileMetrics
        {
            TotalLines = 50,  // Test values
            LinesOfCode = 35,
            CommentLines = 10,
            BlankLines = 5,
            UsingDirectiveCount = 3,
            DeclaredTypeCount = 1
        };
    }
}

/// <summary>
/// Test logger implementation for capturing log messages during testing.
/// Enables validation of logging behavior in file dependency analysis.
/// </summary>
public class TestLogger<T> : ILogger<T>
{
    public List<string> LogMessages { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var message = $"[{logLevel}] {formatter(state, exception)}";
        if (exception != null)
        {
            message += $" Exception: {exception}";
        }
        LogMessages.Add(message);
    }
}