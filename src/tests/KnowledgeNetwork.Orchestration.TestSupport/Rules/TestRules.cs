using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using KnowledgeNetwork.Api.Controllers;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.TestSupport.Rules;

/// <summary>
/// The test rules in <c>CONTRIBUTING.md</c> (names, files, folders and helpers), checked rather
/// than only written down. Each test project runs them against itself, through a <c>TestRulesTests</c>
/// class built on this one.
/// </summary>
/// <remarks>
/// A written rule on its own drifts. These are patterns, so the suite can hold every test to them,
/// and a person, the tool's Check step and a coding agent all see the same failure. The project a
/// rule checks is the one that runs it: its assembly, its namespace (the assembly's name) and its
/// folder (the one holding a project file of that name). The class that runs them is the one
/// exception to its own rules: it tests the suite, not a class.
/// </remarks>
public abstract partial class TestRules
{
    /// <summary>The word a test uses for the member under test when that member is a constructor.</summary>
    private const string Constructor = "Constructor";

    /// <summary>How the base of a class's tests split into several classes ends its name.</summary>
    private const string SplitBase = "TestsBase";

    /// <summary>The namespace of the tool, which the test projects' namespaces mirror.</summary>
    protected const string ToolNamespace = "KnowledgeNetwork.Orchestration";

    private const string ApiNamespace = "KnowledgeNetwork.Api";

    /// <summary>The tool's assemblies, whose classes a test class may be named after.</summary>
    private static readonly Assembly[] ToolAssemblies = [typeof(Run).Assembly, typeof(BoardController).Assembly];

    /// <summary>
    /// The folders of <c>Support/</c> a helper type may sit in, named for its job. Listed once, here,
    /// for every check that needs them.
    /// </summary>
    private static readonly string[] SupportFolders = ["Builders", "Fakes", "Files", "Conditions"];

    /// <summary>The test project these rules check: the one that runs them.</summary>
    private Assembly Suite => GetType().Assembly;

    /// <summary>The test project's namespace, which is its assembly's name.</summary>
    private string TestsNamespace => Suite.GetName().Name!;

    [Fact]
    public void TestMethods_Always_NamedMemberContextExpectedResult()
    {
        // Theory and the Needs…Fact attributes derive from Fact, so asking for Fact with
        // inheritance finds every test the runner finds.
        var offenders = TestMethods()
            .Where(method => !ThreePascalCaseParts().IsMatch(method.Name))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}");

        AssertNone(offenders, "These tests are not named Member_Context_ExpectedResult:");
    }

    [Fact]
    public void TestClasses_Always_NamedAfterClassUnderTest()
    {
        var offenders = TestClasses()
            .Where(testClass => !IsContractTest(testClass))
            .Where(testClass => ClassesUnderTest(testClass).Count == 0)
            .Select(testClass => testClass.Name);

        AssertNone(offenders, "These test classes are not named after a class in the tool, plus Tests:");
    }

    [Fact]
    public void TestMethods_Always_StartWithMemberOfClassUnderTest()
    {
        var offenders = TestMethods()
            .Where(method => ClassesUnderTest(method.DeclaringType!) is { Count: > 0 } tested
                && !tested.Any(type => IsMember(type, method.Name.Split('_')[0])))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}");

        AssertNone(offenders, "These tests do not start with a member of the class they test:");
    }

    [Fact]
    public void TestFiles_Always_HoldOneTypeNamedAfterTheFile()
    {
        AssertNone(OneTypeOffences(ProjectFolder()), "Each file holds one type, named after the file. These do not:");
    }

    [Fact]
    public void TestFiles_DottedFileHoldsNonPartialType_ReportsIt()
    {
        Offence("Thing.Subject", [("sealed", "Thing")]).ShouldNotBeNull();
        Offence("Thing.Subject", [("sealed partial", "Thing")]).ShouldBeNull();
    }

    [Fact]
    public void TestFiles_DottedFileHoldsTypeOfAnotherName_ReportsIt()
    {
        Offence("Thing.Subject", [("sealed partial", "Other")]).ShouldNotBeNull();
    }

    /// <summary>The files below <paramref name="folder"/> that break the one-type rule, and why.</summary>
    protected static IEnumerable<string> OneTypeOffences(string folder) =>
        SourceFiles(folder)
            .Select(path => Offence(
                Path.GetFileNameWithoutExtension(path),
                TopLevelType().Matches(File.ReadAllText(path))
                    .Select(match => (Modifiers: match.Groups[1].Value, Name: match.Groups[2].Value))
                    .ToList()))
            .OfType<string>();

    /// <summary>
    /// Why a file breaks the one-type rule, or null when it keeps it. A dotted file names its type
    /// up to its first dot and may hold only a part of it, so that type has to be <c>partial</c>.
    /// </summary>
    private static string? Offence(
        string file,
        IReadOnlyList<(string Modifiers, string Name)> types)
    {
        var type = file.Split('.')[0];

        if (types.Count != 1)
        {
            return $"{file}.cs holds {(types.Count == 0 ? "no type" : string.Join(", ", types.Select(t => t.Name)))}";
        }

        if (types[0].Name != type)
        {
            return $"{file}.cs holds {types[0].Name}";
        }

        if (file.Contains('.')
            && !types[0].Modifiers.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("partial"))
        {
            return $"{file}.cs holds {type}, which is not partial";
        }

        return null;
    }

    [Fact]
    public void TestClasses_Always_MirrorTheNamespaceOfTheirClass()
    {
        var offenders = TestClasses()
            .Select(testClass => (TestClass: testClass, Tested: ClassesUnderTest(testClass)))
            .Where(found => found.Tested.Count > 0
                && !found.Tested.Any(type => NamespaceOfTestsFor(type) == found.TestClass.Namespace))
            .Select(found => $"{found.TestClass.FullName} (tests {string.Join(" or ", found.Tested.Select(type => type.FullName))})");

        AssertNone(offenders, "These test classes are not in the namespace that mirrors the class they test:");
    }

    [Fact]
    public void TestFiles_Always_SitInTheFolderOfTheirNamespace()
    {
        AssertNone(
            FolderOffences(ProjectFolder(), TestsNamespace),
            "Each file sits in the folder its namespace names. These do not:");
    }

    /// <summary>
    /// The files below <paramref name="folder"/> whose namespace is not their folder, and why. A file
    /// at the top declares <paramref name="rootNamespace"/>, and each folder below adds one segment.
    /// </summary>
    protected static IEnumerable<string> FolderOffences(string folder, string rootNamespace) =>
        SourceFiles(folder)
            .Select(path => FolderOffence(
                RelativePath(folder, path),
                rootNamespace,
                DeclaredNamespace().Match(File.ReadAllText(path)) is { Success: true } declared
                    ? declared.Groups[1].Value
                    : null))
            .OfType<string>();

    [Fact]
    public void HelperTypes_Always_SitInAFolderOfSupport()
    {
        // What the compiler and code generators make is skipped: it is not ours to place, and it
        // sits in a namespace of its own, or none, rather than in this project's. So is the class
        // that runs these rules, whose tests are all inherited from a class of another project.
        var offenders = Suite
            .GetTypes()
            .Where(type => type != GetType())
            .Where(type => !IsGenerated(type) && !HoldsOrInheritsTest(Outermost(type)) && !InSupportFolder(type))
            .Select(type => type.FullName ?? type.Name);

        AssertNone(
            offenders,
            $"These types hold no test and sit outside {string.Join(", ", SupportFolders.Select(folder => $"Support/{folder}/"))}"
                + " (types the compiler makes and every type outside the test project's namespace, where code generators put theirs, are skipped):");
    }

    [Fact]
    public void BaseClassesOfTests_Always_SitInSupportHoldNoTestsAndStandAlone()
    {
        var offenders = Suite
            .GetTypes()
            .Where(type => !IsGenerated(type) && HoldsOrInheritsTest(type))
            .SelectMany(BaseClassesInProject)
            .Distinct()
            .Select(baseClass => (BaseClass: baseClass, Faults: BaseClassFaults(baseClass).ToList()))
            .Where(found => found.Faults.Count > 0)
            .Select(found => $"{found.BaseClass.FullName}: {string.Join(", ", found.Faults)}");

        AssertNone(
            offenders,
            "A base class of test classes sits in a folder of Support, holds no test and is built on no other class of the test project. These do not:");
    }

    [Fact]
    public void TestFiles_Never_UsePlainAssert()
    {
        AssertNone(PlainAssertOffences(ProjectFolder()), "These files use xUnit's plain Assert, not Shouldly:");
    }

    /// <summary>The files below <paramref name="folder"/> that use xUnit's plain check.</summary>
    protected static IEnumerable<string> PlainAssertOffences(string folder) =>
        SourceFiles(folder)
            .Where(path => PlainAssert().IsMatch(File.ReadAllText(path)))
            .Select(path => RelativePath(folder, path));

    [Fact]
    public void StepRunners_Always_MadeByTheirBuilder()
    {
        // Built from two pieces so this file does not hold the text it searches for. A target-typed
        // new( is not seen here and is left to review.
        AssertNone(
            HandMade(ProjectFolder(), HandMadeStepRunner),
            "These files make a step runner by hand, not with its builder in its Builders/ folder:");
    }

    [Fact]
    public void Coordinators_Always_MadeByTheirBuilder()
    {
        AssertNone(
            HandMade(ProjectFolder(), HandMadeCoordinator),
            "These files make a coordinator by hand, not with its builder in its Builders/ folder:");
    }

    /// <summary>A step runner made by hand, in two pieces so this file does not hold the text.</summary>
    protected static readonly string HandMadeStepRunner = "new " + nameof(AgentStepRunner) + "(";

    /// <summary>A coordinator made by hand, in two pieces so this file does not hold the text.</summary>
    protected static readonly string HandMadeCoordinator = "new " + nameof(RunCoordinator) + "(";

    /// <summary>The folders a builder may sit in: a test project's <c>Support/</c>, or the shared helpers' own.</summary>
    private static readonly string[] BuilderFolders = ["Support/Builders/", "Builders/"];

    /// <summary>The files below <paramref name="folder"/>, outside its builders, that hold <paramref name="handMade"/>.</summary>
    protected static IEnumerable<string> HandMade(string folder, string handMade) =>
        SourceFiles(folder)
            .Select(path => (Full: path, Relative: RelativePath(folder, path)))
            .Where(file => !BuilderFolders.Any(found => file.Relative.StartsWith(found, StringComparison.Ordinal)))
            .Where(file => File.ReadAllText(file.Full).Contains(handMade, StringComparison.Ordinal))
            .Select(file => file.Relative);

    /// <summary>The C# files below <paramref name="folder"/>, relative to it, outside build output.</summary>
    protected static IEnumerable<string> SourceFilesBelow(string folder) =>
        SourceFiles(folder).Select(path => RelativePath(folder, path));

    private IEnumerable<MethodInfo> TestMethods() =>
        TestClasses()
            .SelectMany(type => type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true));

    private IEnumerable<Type> TestClasses() =>
        Suite
            .GetTypes()
            .Where(type => type != GetType())
            .Where(type => HoldsTest(type) || IsContractTest(type));

    private static bool HoldsTest(Type type) =>
        type
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Any(method => method.IsDefined(typeof(FactAttribute), inherit: true));

    /// <summary>
    /// xUnit runs a class's inherited tests in it, so a class whose tests are all inherited is a test
    /// class, not a helper.
    /// </summary>
    private static bool HoldsOrInheritsTest(Type type) =>
        IsContractTest(type) || BaseClassesInProject(type).Prepend(type).Any(HoldsTest);

    /// <summary>
    /// A class built on a <c>*Contract</c> in this library runs that contract's facts in its own
    /// project, so it is a test class even though every fact it runs is declared elsewhere.
    /// </summary>
    private static bool IsContractTest(Type type)
    {
        for (var next = type.BaseType; next is not null; next = next.BaseType)
        {
            if (next.Assembly == typeof(TestRules).Assembly
                && next.Name.EndsWith("Contract", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The classes in the tool with the name a test class is named for — usually one, but two
    /// namespaces may share a name — or none when the test class is misnamed.
    /// </summary>
    /// <remarks>
    /// A class's tests split into several classes, so they run side by side, are each built on a
    /// base named <c>&lt;Class&gt;TestsBase</c> and named <c>&lt;Class&gt;&lt;Subject&gt;Tests</c>:
    /// such a class tests the class its base names.
    /// </remarks>
    private static IReadOnlyList<Type> ClassesUnderTest(Type testClass)
    {
        if (!testClass.Name.EndsWith("Tests", StringComparison.Ordinal))
        {
            return [];
        }

        var name = testClass.Name[..^"Tests".Length];

        if (testClass.BaseType is { } split
            && split.Assembly == testClass.Assembly
            && split.Name.EndsWith(SplitBase, StringComparison.Ordinal)
            && split.Name[..^SplitBase.Length] is { Length: > 0 } splitClass
            && name.Length > splitClass.Length
            && name.StartsWith(splitClass, StringComparison.Ordinal))
        {
            name = splitClass;
        }

        return ToolAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Name.Split('`')[0] == name)
            .ToList();
    }

    private static bool IsMember(Type type, string name) =>
        name == Constructor
            ? type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Length > 0
            : type.GetMember(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Length > 0;

    /// <summary>The namespace the tests of a class in the tool are in: the same, below the test project's.</summary>
    private string? NamespaceOfTestsFor(Type classUnderTest) =>
        classUnderTest.Namespace switch
        {
            { } name when name.StartsWith(ToolNamespace, StringComparison.Ordinal) =>
                TestsNamespace + name[ToolNamespace.Length..],
            { } name when name.StartsWith(ApiNamespace, StringComparison.Ordinal) =>
                TestsNamespace + ".Api" + name[ApiNamespace.Length..],
            _ => null,
        };

    /// <summary>Why a file's namespace is not its folder, or null when it is.</summary>
    private static string? FolderOffence(string file, string rootNamespace, string? declared)
    {
        if (declared is null)
        {
            return $"{file} declares no namespace";
        }

        var expected = string.Join('.', file.Split('/')[..^1].Prepend(rootNamespace));

        return declared == expected
            ? null
            : $"{file} declares {declared}, but its folder makes that {expected}";
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type;
    }

    private bool InTestProjectNamespace(Type type) =>
        type.Namespace is { } name
        && (name == TestsNamespace || name.StartsWith(TestsNamespace + ".", StringComparison.Ordinal));

    private bool IsGenerated(Type type) =>
        type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) || !InTestProjectNamespace(type);

    private bool InSupportFolder(Type type) =>
        SupportFolders.Any(folder => type.Namespace == $"{TestsNamespace}.Support.{folder}");

    private static IEnumerable<Type> BaseClassesInProject(Type type)
    {
        for (var next = type.BaseType; next is not null && next.Assembly == type.Assembly; next = next.BaseType)
        {
            yield return next;
        }
    }

    private IEnumerable<string> BaseClassFaults(Type baseClass)
    {
        if (!InSupportFolder(baseClass))
        {
            yield return "it is not in a folder of Support";
        }

        if (HoldsTest(baseClass))
        {
            yield return "it holds a test";
        }

        if (baseClass.BaseType is { } above && above.Assembly == baseClass.Assembly)
        {
            yield return $"it is built on {above.Name}";
        }
    }

    /// <summary>
    /// The test project's own folder, found by walking up from where its tests were built to until a
    /// folder holds its project file.
    /// </summary>
    protected string ProjectFolder()
    {
        var projectFile = $"{TestsNamespace}.csproj";

        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, projectFile)))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException($"No {projectFile} above {AppContext.BaseDirectory}.");
    }

    /// <summary>The repository's root: the first folder above this project that holds the locked list.</summary>
    protected string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(ProjectFolder()); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, LockedFiles.ListPath)))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException($"No {LockedFiles.ListPath} above {ProjectFolder()}.");
    }

    /// <summary>
    /// Every file below <paramref name="folder"/>, relative to <paramref name="root"/> with <c>/</c>
    /// between folders, as <see cref="LockedFiles.TierOf"/> expects.
    /// </summary>
    /// <remarks>
    /// Walked by hand so it never enters git's folder, installed packages or build output, which
    /// hold many files and none the list means.
    /// </remarks>
    protected static IEnumerable<string> RepositoryFiles(string root, string folder) =>
        Directory.EnumerateFiles(folder)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Concat(Directory.EnumerateDirectories(folder)
                .Where(child => Path.GetFileName(child) is not (".git" or "node_modules" or "bin" or "obj"))
                .SelectMany(child => RepositoryFiles(root, child)));

    private static IEnumerable<string> SourceFiles(string folder) =>
        Directory
            .EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(folder, path)));

    /// <summary>A file's path below <paramref name="folder"/>, with <c>/</c> between folders on every machine.</summary>
    private static string RelativePath(string folder, string path) =>
        Path.GetRelativePath(folder, path).Replace('\\', '/');

    private static bool IsBuildOutput(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part is "bin" or "obj");

    protected static void AssertNone(IEnumerable<string> offenders, string heading)
    {
        var listed = offenders.Order().ToList();

        listed.Count.ShouldBe(
            0,
            $"{heading} (see CONTRIBUTING.md){Environment.NewLine}{string.Join(Environment.NewLine, listed)}");
    }

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*_[A-Z][A-Za-z0-9]*_[A-Z][A-Za-z0-9]*$")]
    private static partial Regex ThreePascalCaseParts();

    /// <summary>A type declared at the top of a file, which in a file-scoped namespace starts the line.</summary>
    [GeneratedRegex(@"^(?:public|internal)\s+((?:(?:sealed|static|abstract|partial)\s+)*)(?:class|record|struct|interface|enum)\s+(\w+)", RegexOptions.Multiline)]
    private static partial Regex TopLevelType();

    /// <summary>A file-scoped namespace declaration, which starts the line.</summary>
    [GeneratedRegex(@"^namespace\s+([\w.]+)\s*;", RegexOptions.Multiline)]
    protected static partial Regex DeclaredNamespace();

    /// <summary>Written as a pattern, so a search for the plain text does not find this file.</summary>
    [GeneratedRegex(@"\bAssert\s*\.")]
    private static partial Regex PlainAssert();
}
