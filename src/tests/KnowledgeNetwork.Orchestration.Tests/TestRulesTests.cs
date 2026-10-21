using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using KnowledgeNetwork.Api.Controllers;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The test rules in <c>CONTRIBUTING.md</c> (names, files, folders and helpers), checked rather
/// than only written down.
/// </summary>
/// <remarks>
/// A written rule on its own drifts. These are patterns, so the suite can hold every test to them,
/// and a person, the tool's Check step and a coding agent all see the same failure. This class is
/// the one exception to its own rules: it tests the suite, not a class.
/// </remarks>
public sealed partial class TestRulesTests
{
    /// <summary>The word a test uses for the member under test when that member is a constructor.</summary>
    private const string Constructor = "Constructor";

    /// <summary>The namespace of the tool, which the test project's namespaces mirror.</summary>
    private const string ToolNamespace = "KnowledgeNetwork.Orchestration";

    private const string ApiNamespace = "KnowledgeNetwork.Api";

    private const string TestsNamespace = ToolNamespace + ".Tests";

    /// <summary>The tool's assemblies, whose classes a test class may be named after.</summary>
    private static readonly Assembly[] ToolAssemblies = [typeof(Run).Assembly, typeof(BoardController).Assembly];

    /// <summary>
    /// The folders of <c>Support/</c> a helper type may sit in, named for its job. Listed once, here,
    /// for every check that needs them.
    /// </summary>
    private static readonly string[] SupportFolders = ["Builders", "Fakes", "Files", "Conditions"];

    /// <summary>
    /// The areas of the suite that move to Shouldly, one entry for each card that converts one. The
    /// card switches its own entry on when its area is converted, and from then on no file there
    /// may use xUnit's plain check. Each entry sits on its own lines, a blank line apart, so cards
    /// that run side by side change only their own entry and their changes merge.
    /// </summary>
    private static readonly ConvertedArea[] ConvertedAreas =
    [
        new(
            Card: 458,
            Converted: true,
            Paths: ["Agents/", "Processes/", "Power/"]),

        new(
            Card: 459,
            Converted: true,
            Paths: [
                "Board/",
                "GitHub/",
                "Settings/",
                "Startup/",
                "Workspaces/",
                "ShorteningTests.cs",
                "DiskErrorsTests.cs",
                "Git/",
                "TestRulesTests*",
            ]),

        new(
            Card: 460,
            Converted: true,
            Paths: ["Runs/Coordination/RunCoordinatorTests*"]),

        new(
            Card: 251,
            Converted: true,
            Paths: ["Buttons/"]),

        new(
            Card: 467,
            Converted: true,
            Paths: ["Runs/StepRunning/AgentStepRunnerTests*"]),

        new(
            Card: 461,
            Converted: true,
            Paths: ["Runs/"],
            Except: ["Runs/Coordination/RunCoordinatorTests*", "Runs/StepRunning/AgentStepRunnerTests*"]),
    ];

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
        // Nested types are fine: they sit inside the class the file is named for.
        var offenders = SourceFiles()
            .Select(path => Offence(
                Path.GetFileNameWithoutExtension(path),
                TopLevelType().Matches(File.ReadAllText(path))
                    .Select(match => (Modifiers: match.Groups[1].Value, Name: match.Groups[2].Value))
                    .ToList()))
            .OfType<string>();

        AssertNone(offenders, "Each file holds one type, named after the file. These do not:");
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
        var offenders = SourceFiles()
            .Select(path => FolderOffence(
                RelativePath(path),
                DeclaredNamespace().Match(File.ReadAllText(path)) is { Success: true } declared
                    ? declared.Groups[1].Value
                    : null))
            .OfType<string>();

        AssertNone(offenders, "Each file sits in the folder its namespace names. These do not:");
    }

    [Fact]
    public void HelperTypes_Always_SitInAFolderOfSupport()
    {
        // What the compiler and code generators make is skipped: it is not ours to place, and it
        // sits in a namespace of its own, or none, rather than in this project's.
        var offenders = typeof(TestRulesTests).Assembly
            .GetTypes()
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
        var offenders = typeof(TestRulesTests).Assembly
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
    public void ConvertedAreas_Always_UseNoPlainAssert()
    {
        var offenders = SourceFiles()
            .Select(path => (Full: path, Relative: RelativePath(path)))
            .SelectMany(file => ConvertedAreas
                .Where(area => area.Converted && area.Covers(file.Relative))
                .Where(_ => PlainAssert().IsMatch(File.ReadAllText(file.Full)))
                .Select(area => $"{file.Relative} (area of card #{area.Card})"));

        AssertNone(offenders, "These files are in an area already converted to Shouldly, yet still use xUnit's plain Assert:");
    }

    [Fact]
    public void StepRunners_Always_MadeByTheirBuilder()
    {
        // Built from two pieces so this file does not hold the text it searches for. A target-typed
        // new( is not seen here and is left to review.
        var handMade = "new " + nameof(AgentStepRunner) + "(";

        var offenders = SourceFiles()
            .Select(path => (Full: path, Relative: RelativePath(path)))
            .Where(file => !file.Relative.StartsWith("Support/Builders/", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file.Full).Contains(handMade, StringComparison.Ordinal))
            .Select(file => file.Relative);

        AssertNone(offenders, "These files make a step runner by hand, not with its builder in Support/Builders/:");
    }

    [Fact]
    public void Coordinators_Always_MadeByTheirBuilder()
    {
        // Built from two pieces so this file does not hold the text it searches for. A target-typed
        // new( is not seen here and is left to review.
        var handMade = "new " + nameof(RunCoordinator) + "(";

        var offenders = SourceFiles()
            .Select(path => (Full: path, Relative: RelativePath(path)))
            .Where(file => !file.Relative.StartsWith("Support/Builders/", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file.Full).Contains(handMade, StringComparison.Ordinal))
            .Select(file => file.Relative);

        AssertNone(offenders, "These files make a coordinator by hand, not with its builder in Support/Builders/:");
    }

    [Fact]
    public void LockedFilesList_EachEntry_NamesAFileInTheRepository()
    {
        // An entry that names no file matches nothing, so a moved or renamed file would quietly
        // stop being locked. The list file itself is left out: TierOf always calls it locked, so
        // every entry would match it and this test could never fail.
        var root = RepositoryRoot();
        var files = RepositoryFiles(root, root).Where(path => path != LockedFiles.ListPath).ToList();

        var offenders = File.ReadAllLines(Path.Combine(root, LockedFiles.ListPath))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#') && !(line.StartsWith('[') && line.EndsWith(']')))
            .Where(entry =>
            {
                // Parse ignores lines before a heading, so each entry is read under one.
                var list = LockedFiles.Parse($"[locked]\n{entry}");

                return !files.Any(path => list.TierOf(path) == FileTier.Locked);
            });

        AssertNone(offenders, $"These entries of {LockedFiles.ListPath} name no file:");
    }

    private static IEnumerable<MethodInfo> TestMethods() =>
        TestClasses()
            .SelectMany(type => type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true));

    private static IEnumerable<Type> TestClasses() =>
        typeof(TestRulesTests).Assembly
            .GetTypes()
            .Where(type => type != typeof(TestRulesTests))
            .Where(HoldsTest);

    private static bool HoldsTest(Type type) =>
        type
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Any(method => method.IsDefined(typeof(FactAttribute), inherit: true));

    /// <summary>
    /// xUnit runs a class's inherited tests in it, so a class whose tests are all inherited is a test
    /// class, not a helper.
    /// </summary>
    private static bool HoldsOrInheritsTest(Type type) =>
        BaseClassesInProject(type).Prepend(type).Any(HoldsTest);

    /// <summary>
    /// The classes in the tool with the name a test class is named for — usually one, but two
    /// namespaces may share a name — or none when the test class is misnamed.
    /// </summary>
    private static IReadOnlyList<Type> ClassesUnderTest(Type testClass)
    {
        if (!testClass.Name.EndsWith("Tests", StringComparison.Ordinal))
        {
            return [];
        }

        var name = testClass.Name[..^"Tests".Length];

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
    private static string? NamespaceOfTestsFor(Type classUnderTest) =>
        classUnderTest.Namespace switch
        {
            { } name when name.StartsWith(ToolNamespace, StringComparison.Ordinal) =>
                TestsNamespace + name[ToolNamespace.Length..],
            { } name when name.StartsWith(ApiNamespace, StringComparison.Ordinal) =>
                TestsNamespace + ".Api" + name[ApiNamespace.Length..],
            _ => null,
        };

    /// <summary>
    /// Why a file's namespace is not its folder, or null when it is. A file at the top of the project
    /// declares the project's own namespace, and each folder below it adds one segment.
    /// </summary>
    private static string? FolderOffence(string file, string? declared)
    {
        if (declared is null)
        {
            return $"{file} declares no namespace";
        }

        var expected = string.Join('.', file.Split('/')[..^1].Prepend(TestsNamespace));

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

    private static bool InTestProjectNamespace(Type type) =>
        type.Namespace is { } name
        && (name == TestsNamespace || name.StartsWith(TestsNamespace + ".", StringComparison.Ordinal));

    private static bool IsGenerated(Type type) =>
        type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) || !InTestProjectNamespace(type);

    private static bool InSupportFolder(Type type) =>
        SupportFolders.Any(folder => type.Namespace == $"{TestsNamespace}.Support.{folder}");

    private static IEnumerable<Type> BaseClassesInProject(Type type)
    {
        for (var next = type.BaseType; next is not null && next.Assembly == type.Assembly; next = next.BaseType)
        {
            yield return next;
        }
    }

    private static IEnumerable<string> BaseClassFaults(Type baseClass)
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

    /// <summary>This project's own folder, found by walking up from where the tests were built to.</summary>
    private static string ProjectFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "KnowledgeNetwork.Orchestration.Tests.csproj")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException(
            $"No KnowledgeNetwork.Orchestration.Tests.csproj above {AppContext.BaseDirectory}.");
    }

    /// <summary>The repository's root: the first folder above this project that holds the locked list.</summary>
    private static string RepositoryRoot()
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
    private static IEnumerable<string> RepositoryFiles(string root, string folder) =>
        Directory.EnumerateFiles(folder)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Concat(Directory.EnumerateDirectories(folder)
                .Where(child => Path.GetFileName(child) is not (".git" or "node_modules" or "bin" or "obj"))
                .SelectMany(child => RepositoryFiles(root, child)));

    private static IEnumerable<string> SourceFiles() =>
        Directory
            .EnumerateFiles(ProjectFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path));

    /// <summary>A file's path below the project, with <c>/</c> between folders on every machine.</summary>
    private static string RelativePath(string path) =>
        Path.GetRelativePath(ProjectFolder(), path).Replace('\\', '/');

    private static bool IsBuildOutput(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part is "bin" or "obj");

    private static void AssertNone(IEnumerable<string> offenders, string heading)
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
    private static partial Regex DeclaredNamespace();

    /// <summary>Written as a pattern, so a search for the plain text does not find this file.</summary>
    [GeneratedRegex(@"\bAssert\s*\.")]
    private static partial Regex PlainAssert();

    /// <param name="Card">The card that converts the area.</param>
    /// <param name="Converted">Switched on by that card once the area is converted.</param>
    /// <param name="Paths">
    /// Below the project: a trailing <c>/</c> is a folder, a trailing <c>*</c> any file whose path
    /// starts so (a partial class's files travel together), and anything else is one file.
    /// </param>
    /// <param name="Except">Paths within <paramref name="Paths"/> that another card converts.</param>
    private sealed record ConvertedArea(int Card, bool Converted, string[] Paths, string[]? Except = null)
    {
        public bool Covers(string path) =>
            Paths.Any(pattern => Matches(pattern, path))
            && (Except is null || !Except.Any(pattern => Matches(pattern, path)));

        private static bool Matches(string pattern, string path) =>
            pattern.EndsWith('*') ? path.StartsWith(pattern[..^1], StringComparison.Ordinal)
            : pattern.EndsWith('/') ? path.StartsWith(pattern, StringComparison.Ordinal)
            : path == pattern;
    }
}
