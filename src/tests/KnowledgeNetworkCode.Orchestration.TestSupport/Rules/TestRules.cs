using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Api.Controllers;
using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Rules;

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
    protected const string ToolNamespace = "KnowledgeNetworkCode.Orchestration";

    private const string ApiNamespace = "KnowledgeNetworkCode.Api";

    private const string CapabilitiesNamespace = "KnowledgeNetworkCode.Capabilities";

    /// <summary>The tool's assemblies, whose classes a test class may be named after.</summary>
    private static readonly Assembly[] ToolAssemblies =
        [typeof(Run).Assembly, typeof(BoardController).Assembly, typeof(CommandCatalogue).Assembly];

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
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .Concat(StartMemberOffences(ProjectFolder()));

        AssertNone(offenders, "These tests do not start with a member of the class they test, or reach it through another:");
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

        return ClassesUnderTestNamed(name);
    }

    /// <summary>The same, for a test class read from source rather than through reflection.</summary>
    private static IReadOnlyList<Type> ClassesUnderTest(string testClass, string? baseClass)
    {
        if (!testClass.EndsWith("Tests", StringComparison.Ordinal))
        {
            return [];
        }

        var name = testClass[..^"Tests".Length];
        var split = baseClass?.Split('.').LastOrDefault();

        if (split is { } splitName
            && splitName.EndsWith(SplitBase, StringComparison.Ordinal)
            && splitName[..^SplitBase.Length] is { Length: > 0 } splitClass
            && name.Length > splitClass.Length
            && name.StartsWith(splitClass, StringComparison.Ordinal))
        {
            name = splitClass;
        }

        return ClassesUnderTestNamed(name);
    }

    private static IReadOnlyList<Type> ClassesUnderTestNamed(string name) =>
        ToolAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Name.Split('`')[0] == name)
            .ToList();

    private static bool IsMember(Type type, string name) =>
        name == Constructor
            ? type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Length > 0
            : type.GetMember(
                    name,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                .Any(member => member.DeclaringType != typeof(object));

    /// <summary>
    /// The tests in <paramref name="folder"/> whose first part is a member of the class they test,
    /// but whose body reaches that class through a different member, as "file: test".
    /// </summary>
    /// <remarks>
    /// A test that reaches its member through another class, or through code this cannot read, is
    /// left alone: only a call to another member of the tested class, or a mention of one by its
    /// exact name, is evidence enough. Calls are followed into helpers on the test class, its
    /// partial files and its base classes in the same project, as <see cref="RealGitOffences"/>
    /// follows them.
    /// </remarks>
    protected IEnumerable<string> StartMemberOffences(string folder)
    {
        var methods = SourceMethods(folder);
        var methodsByType = methods
            .GroupBy(method => method.Type, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var baseByType = methods
            .Where(method => method.Base is not null)
            .GroupBy(method => method.Type, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Base, StringComparer.Ordinal);

        var offenders = new List<string>();

        foreach (var test in methods.Where(method => method.IsTest))
        {
            // The class that runs these rules is the one exception, as it is to every rule.
            if (test.Type == GetType().Name)
            {
                continue;
            }

            var tested = ClassesUnderTest(test.Type, test.Base);

            if (tested.Count == 0)
            {
                continue;
            }

            var first = test.Name.Split('_')[0];

            if (!tested.Any(type => IsMember(type, first)))
            {
                continue;
            }

            var memberMethods = tested
                .SelectMany(type => type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
                .Where(method => method.DeclaringType != typeof(object))
                .Select(method => method.Name)
                .ToHashSet(StringComparer.Ordinal);
            var publicMethods = tested
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                .Select(method => method.Name)
                .ToHashSet(StringComparer.Ordinal);

            // A property or field cannot be seen in a body, so only a method or constructor is
            // checked there; a private method is reached through another by necessity.
            if (first != Constructor && !publicMethods.Contains(first))
            {
                continue;
            }

            var reached = ReachedCalls(test, methodsByType, baseByType);
            var reachesFirst = reached.Calls.Contains(first) || reached.Names.Contains(first);

            // A target-typed new cannot be tied to its type from the text, so a constructor test is
            // left to the reflection check rather than guessed at.
            if (first != Constructor && !reachesFirst && reached.Calls.Any(memberMethods.Contains))
            {
                offenders.Add($"{test.File}: {test.Name}");
            }
        }

        return offenders;
    }

    /// <summary>
    /// Every method call and constructor call reachable from a test: its own body, then the same
    /// class's helpers, partial files and base classes in this project, transitively.
    /// </summary>
    private static (HashSet<string> Calls, HashSet<string> Names) ReachedCalls(
        (string File, string Type, string? Base, string Name, string Body, bool IsTest) test,
        IReadOnlyDictionary<string, List<(string File, string Type, string? Base, string Name, string Body, bool IsTest)>> methodsByType,
        IReadOnlyDictionary<string, string?> baseByType)
    {
        var calls = new Regex(@"\b(?<name>[A-Za-z_]\w*)\s*\(", RegexOptions.CultureInvariant);
        var names = new Regex(@"\b(?<name>[A-Za-z_]\w*)\b", RegexOptions.CultureInvariant);
        var constructors = new Regex(
            @"\bnew\s+(?:[\w]+\.)*(?<name>\w+)\s*(?:<[^>]*>)?\s*\(",
            RegexOptions.CultureInvariant);

        string[] keywords =
        [
            "await", "using", "var", "return", "if", "for", "foreach", "while", "switch", "catch",
            "throw", "yield", "lock", "fixed", "checked", "unchecked", "nameof", "typeof", "sizeof",
            "new", "default", "when", "with", "is", "as", "in", "out", "ref", "params",
        ];

        var reached = new HashSet<string>(StringComparer.Ordinal);
        var identifiers = new HashSet<string>(StringComparer.Ordinal);
        var seenBodies = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<(string Type, string Body, string Name)>();
        pending.Enqueue((test.Type, test.Body, test.Name));

        while (pending.Count > 0)
        {
            var (type, body, currentName) = pending.Dequeue();

            foreach (Match match in constructors.Matches(body))
            {
                reached.Add(match.Groups["name"].Value);
            }

            foreach (Match match in names.Matches(body))
            {
                if (match.Groups["name"].Value != currentName)
                {
                    identifiers.Add(match.Groups["name"].Value);
                }
            }

            foreach (Match match in calls.Matches(body))
            {
                var name = match.Groups["name"].Value;

                if (keywords.Contains(name))
                {
                    continue;
                }

                reached.Add(name);

                var chain = new List<string>();
                var seenTypes = new HashSet<string>(StringComparer.Ordinal);

                for (string? next = type; next is not null && seenTypes.Add(next); next = baseByType.GetValueOrDefault(next))
                {
                    chain.Add(next);
                }

                foreach (var helper in chain
                    .Where(methodsByType.ContainsKey)
                    .SelectMany(declared => methodsByType[declared])
                    .Where(method => !method.IsTest && method.Name == name))
                {
                    if (seenBodies.Add($"{helper.Type}\n{helper.Name}\n{helper.Body.GetHashCode()}"))
                    {
                        pending.Enqueue((helper.Type, helper.Body, helper.Name));
                    }
                }
            }
        }

        return (reached, identifiers);
    }

    /// <summary>
    /// Every method of every file below <paramref name="folder"/>, with its type, whether it carries
    /// a test attribute, and its body.
    /// </summary>
    private static List<(string File, string Type, string? Base, string Name, string Body, bool IsTest)> SourceMethods(
        string folder)
    {
        var declaration = new Regex(
            @"^(?<indent>[ \t]+)(?:(?:public|private|protected|internal|static|async|sealed|override|virtual|abstract|partial|unsafe|extern|new)\s+)*(?:[\w<>\[\],\?\.\(\)]+\s+)+(?<name>\w+)\s*\(",
            RegexOptions.CultureInvariant);

        var typeDeclaration = new Regex(
            @"^(?<indent>[ \t]*)(?:(?:public|internal|private|protected|sealed|static|abstract|partial|file)\s+)*(?:class|record|struct)\s+(?<name>\w+)(?:\s*<[^>]*>)?(?:\s*\([^)]*\))?\s*(?::\s*(?<base>[\w.]+))?",
            RegexOptions.CultureInvariant);

        var testAttribute = new Regex(
            @"^\[(?:Fact|Theory|Needs\w*Fact|Needs\w*Theory)\b",
            RegexOptions.CultureInvariant);

        var found = new List<(string File, string Type, string? Base, string Name, string Body, bool IsTest)>();

        foreach (var path in SourceFiles(folder))
        {
            var lines = File.ReadAllLines(path);
            var file = RelativePath(folder, path);

            Match? type = null;
            var typeIndent = int.MaxValue;

            foreach (var line in lines)
            {
                var candidate = typeDeclaration.Match(line);

                if (candidate.Success && candidate.Groups["indent"].Length < typeIndent)
                {
                    type = candidate;
                    typeIndent = candidate.Groups["indent"].Length;
                }
            }

            if (type is null)
            {
                continue;
            }

            var classIndent = type.Groups["indent"].Value;
            var typeName = type.Groups["name"].Value;
            var baseName = type.Groups["base"].Success ? type.Groups["base"].Value : null;

            var methodIndent = lines
                .Where(line => declaration.IsMatch(line))
                .Select(line => line[..(line.Length - line.TrimStart().Length)])
                .Where(indent => indent.Length > classIndent.Length)
                .OrderBy(indent => indent.Length)
                .FirstOrDefault() ?? classIndent + "    ";

            for (var line = 0; line < lines.Length; line++)
            {
                if (!lines[line].StartsWith(methodIndent, StringComparison.Ordinal)
                    || (lines[line].Length > methodIndent.Length && lines[line][methodIndent.Length] is ' ' or '\t'))
                {
                    continue;
                }

                var candidate = declaration.Match(lines[line]);

                if (!candidate.Success)
                {
                    continue;
                }

                var attributes = new List<string>();

                for (var above = line - 1; above >= 0 && lines[above].TrimStart().StartsWith('['); above--)
                {
                    attributes.Add(lines[above].Trim());
                }

                var end = line;
                var closing = methodIndent + "}";

                for (var next = line + 1; next < lines.Length; next++)
                {
                    if (lines[next] == closing)
                    {
                        end = next;
                        break;
                    }

                    if (lines[next].StartsWith(methodIndent, StringComparison.Ordinal)
                        && (lines[next].Length == methodIndent.Length
                            || lines[next][methodIndent.Length] is not (' ' or '\t'))
                        && (declaration.IsMatch(lines[next]) || lines[next].StartsWith('[')))
                    {
                        end = next - 1;
                        break;
                    }

                    end = next;
                }

                found.Add((
                    file,
                    typeName,
                    baseName,
                    candidate.Groups["name"].Value,
                    string.Join('\n', lines[line..(end + 1)]),
                    attributes.Any(attribute => testAttribute.IsMatch(attribute))));
            }
        }

        return found;
    }

    /// <summary>The namespace the tests of a class in the tool are in: the same, below the test project's.</summary>
    private string? NamespaceOfTestsFor(Type classUnderTest) =>
        classUnderTest.Namespace switch
        {
            { } name when name.StartsWith(ToolNamespace, StringComparison.Ordinal) =>
                TestsNamespace + name[ToolNamespace.Length..],
            { } name when name.StartsWith(ApiNamespace, StringComparison.Ordinal) =>
                TestsNamespace + ".Api" + name[ApiNamespace.Length..],
            { } name when name.StartsWith(CapabilitiesNamespace, StringComparison.Ordinal) =>
                TestsNamespace + ".Capabilities" + name[CapabilitiesNamespace.Length..],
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
            .Any(part => part is "bin" or "obj" or "TestResults");

    protected static void AssertNone(IEnumerable<string> offenders, string heading)
    {
        var listed = offenders.Order().ToList();

        listed.Count.ShouldBe(
            0,
            $"{heading} (see CONTRIBUTING.md){Environment.NewLine}{string.Join(Environment.NewLine, listed)}");
    }

    /// <summary>
    /// The integration tests that write real git but do not say so, as "file: method".
    /// </summary>
    /// <remarks>
    /// A test says so with <c>[NeedsGitFact]</c> or <c>[NeedsGitFactTheory]</c>, or is named in
    /// <paramref name="kept"/> with a reason. A test that reaches git through a helper in its own
    /// file or in a base class is found too: a helper that starts a repository, or calls one that
    /// does, counts.
    /// <para>
    /// The shared <c>StepCommitsContract</c> is exempt as a class. It runs against real git and
    /// against the store in memory, and the class built on it supplies the repository, so its own
    /// facts cannot carry a git marker.
    /// </para>
    /// </remarks>
    protected static IEnumerable<string> RealGitOffences(
        string root,
        IReadOnlyCollection<(string File, string Method, string Reason)> kept)
    {
        const string integration = "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests";
        const string contract = "src/tests/KnowledgeNetworkCode.Orchestration.TestSupport/Rules/StepCommitsContract.cs";

        string[] markers =
        [
            "TempRepository.NewAsync",
            "TempOriginRepository.NewAsync",
            "TemplateRepository.NewAsync",
            "PreparedOriginRepository.NewAsync",
            "new TempRepository",
            "new TempOriginRepository",
            "new TemplateRepository",
            "new PreparedOriginRepository",
        ];

        // The indentation is captured rather than fixed, so a file with a block-scoped namespace is
        // read too: the class's own indentation sets where its methods start.
        var declaration = new Regex(
            @"^(?<indent>[ \t]+)(?:(?:public|private|protected|internal|static|async|sealed|override|virtual|abstract|partial|unsafe|extern|new)\s+)*(?:[\w<>\[\],\?\.\(\)]+\s+)+(?<name>\w+)\s*\(",
            RegexOptions.CultureInvariant);

        var typeDeclaration = new Regex(
            @"^(?<indent>[ \t]*)(?:(?:public|internal|private|protected|sealed|static|abstract|partial|file)\s+)*(?:class|record|struct)\s+(?<name>\w+)(?:\s*<[^>]*>)?(?:\s*\([^)]*\))?\s*(?::\s*(?<base>[\w.]+))?",
            RegexOptions.CultureInvariant);

        var testAttribute = new Regex(
            @"^\[(?:Fact|Theory|Needs\w*Fact|Needs\w*Theory)\b",
            RegexOptions.CultureInvariant);

        var offenders = new List<string>();

        if (!File.ReadAllText(Path.Combine(root, contract)).Contains("NewRepositoryAsync", StringComparison.Ordinal))
        {
            offenders.Add($"{contract}: the contract exemption is stale, because it starts no repository");
        }

        var methodsByFile = new Dictionary<string, List<(string Name, string Body, bool IsTest, bool Git)>>(StringComparer.Ordinal);
        var typeByFile = new Dictionary<string, string>(StringComparer.Ordinal);
        var baseByType = new Dictionary<string, string>(StringComparer.Ordinal);
        var filesByType = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var path in RepositoryFiles(root, Path.Combine(root, integration))
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Append(contract))
        {
            // The contract is the one named exemption; its own facts run against both stores.
            if (path == contract)
            {
                continue;
            }

            var lines = File.ReadAllLines(Path.Combine(root, path));

            Match? type = null;
            var typeIndent = int.MaxValue;

            foreach (var line in lines)
            {
                var foundType = typeDeclaration.Match(line);

                if (foundType.Success && foundType.Groups["indent"].Length < typeIndent)
                {
                    type = foundType;
                    typeIndent = foundType.Groups["indent"].Length;
                }
            }

            if (type is null)
            {
                continue;
            }

            var classIndent = type.Groups["indent"].Value;

            // The file's own indentation, not a fixed four spaces: a two-space or tab-indented
            // class is read too, and the shallowest method declaration is used as the class's own.
            var methodIndent = lines
                .Where(line => declaration.IsMatch(line))
                .Select(line => line[..(line.Length - line.TrimStart().Length)])
                .Where(indent => indent.Length > classIndent.Length)
                .OrderBy(indent => indent.Length)
                .FirstOrDefault() ?? classIndent + "    ";

            var methods = new List<(string Name, string Body, bool IsTest, bool Git)>();

            for (var line = 0; line < lines.Length; line++)
            {
                if (!lines[line].StartsWith(methodIndent, StringComparison.Ordinal)
                    || (lines[line].Length > methodIndent.Length && lines[line][methodIndent.Length] is ' ' or '\t'))
                {
                    continue;
                }

                var found = declaration.Match(lines[line]);

                if (!found.Success)
                {
                    continue;
                }

                var attributes = new List<string>();

                for (var above = line - 1; above >= 0 && lines[above].TrimStart().StartsWith('['); above--)
                {
                    attributes.Add(lines[above].Trim());
                }

                var end = line;
                var closing = methodIndent + "}";

                for (var next = line + 1; next < lines.Length; next++)
                {
                    if (lines[next] == closing)
                    {
                        end = next;
                        break;
                    }

                    // An expression-bodied member has no closing brace: its body ends at the next
                    // attribute or declaration at the class's method indentation.
                    if (lines[next].StartsWith(methodIndent, StringComparison.Ordinal)
                        && (lines[next].Length == methodIndent.Length
                            || lines[next][methodIndent.Length] is not (' ' or '\t'))
                        && (declaration.IsMatch(lines[next]) || lines[next].StartsWith('[')))
                    {
                        end = next - 1;
                        break;
                    }

                    end = next;
                }

                var body = string.Join('\n', lines[line..(end + 1)]);
                var isTest = attributes.Any(attribute => testAttribute.IsMatch(attribute));
                var git = attributes.Any(attribute => attribute is "[NeedsGitFact]" or "[NeedsGitFactTheory]");

                methods.Add((found.Groups["name"].Value, body, isTest, git));
            }

            var typeName = type.Groups["name"].Value;

            methodsByFile[path] = methods;
            typeByFile[path] = typeName;

            // A partial type has more than one file; a derived test must see every part.
            if (!filesByType.TryGetValue(typeName, out var parts))
            {
                parts = new List<string>();
                filesByType[typeName] = parts;
            }

            parts.Add(path);

            if (type.Groups["base"].Success)
            {
                baseByType[typeName] = type.Groups["base"].Value;
            }
        }

        foreach (var path in methodsByFile.Keys)
        {
            var chain = new List<string>();
            var seenTypes = new HashSet<string>(StringComparer.Ordinal);
            var seenFiles = new HashSet<string>(StringComparer.Ordinal);

            for (string? name = typeByFile[path]; name is not null && seenTypes.Add(name);)
            {
                if (!filesByType.TryGetValue(name, out var declaredIn))
                {
                    break;
                }

                foreach (var file in declaredIn)
                {
                    if (seenFiles.Add(file))
                    {
                        chain.Add(file);
                    }
                }

                name = baseByType.GetValueOrDefault(name);
            }

            var methods = chain.SelectMany(item => methodsByFile[item]).ToList();

            var helpers = new HashSet<string>(
                methods
                    .Where(method => !method.IsTest
                        && markers.Any(marker => method.Body.Contains(marker, StringComparison.Ordinal)))
                    .Select(method => method.Name),
                StringComparer.Ordinal);

            var calls = new Dictionary<string, Regex>(StringComparer.Ordinal);

            Regex Call(string member)
            {
                if (!calls.TryGetValue(member, out var pattern))
                {
                    pattern = new Regex($@"\b{Regex.Escape(member)}\s*\(", RegexOptions.CultureInvariant);
                    calls[member] = pattern;
                }

                return pattern;
            }

            bool grew;

            do
            {
                grew = false;

                foreach (var method in methods.Where(method => !method.IsTest && !helpers.Contains(method.Name)))
                {
                    if (helpers.Any(helper => Call(helper).IsMatch(method.Body)))
                    {
                        helpers.Add(method.Name);
                        grew = true;
                    }
                }
            }
            while (grew);

            foreach (var method in methodsByFile[path].Where(method => method.IsTest && !method.Git))
            {
                var uses =
                    markers.Any(marker => method.Body.Contains(marker, StringComparison.Ordinal))
                    || helpers.Any(helper => Call(helper).IsMatch(method.Body));

                if (uses && !kept.Any(row => row.File == path && row.Method == method.Name))
                {
                    offenders.Add($"{path}: {method.Name}");
                }
            }
        }

        return offenders;
    }

    /// <summary>
    /// The raw clock waits in the test source below <paramref name="folder"/> that have no named
    /// row, as "file: member: the line".
    /// </summary>
    /// <remarks>
    /// A kept wait names the member it sits in and why it is kept, never a line number, so a moved
    /// line is a finding and a new wait in an already-kept member is still covered by that reason.
    /// </remarks>
    protected static IEnumerable<string> RawWaitOffences(
        string folder,
        IReadOnlyCollection<(string File, string Member, string Reason)> kept)
    {
        // Built from two pieces so this file does not hold the text it searches for.
        string[] waits =
        [
            "Task." + "Delay(",
            "Thread." + "Sleep(",
            "SpinWait." + "SpinUntil(",
            "new " + "SpinWait(",
        ];

        // A method declaration is the strongest name for a wait inside its body, including a
        // nested class's own helper.
        var methodDeclaration = new Regex(
            @"^\s*(?!(?:await|using|var|return|if|for|foreach|while|switch|catch|throw|new|yield|lock|fixed|checked|unchecked|class|record|struct|interface|enum)\b)(?:(?:public|private|protected|internal|static|async|sealed|override|virtual|abstract|partial|unsafe|extern|new)\s+)*(?:[\w<>\[\],\?\.]+\s+)+(?<name>\w+)\s*\(",
            RegexOptions.CultureInvariant);

        // A nested stand-in's type, so a kept wait can name the class it is in when the member
        // name alone would excuse every stand-in with that name.
        var typeDeclaration = new Regex(
            @"^(?<indent>[ \t]*)(?:(?:public|internal|private|protected|sealed|static|abstract|partial|file)\s+)*(?:class|record|struct)\s+(?<name>\w+)",
            RegexOptions.CultureInvariant);

        // A property or field, for a wait in an expression-bodied member or its initializer. A
        // typed local variable and a lambda parameter list also look like this, so the member
        // modifier (or the wait's own line) separates a declaration from a statement.
        var declaration = new Regex(
            @"^\s*(?!(?:await|using|var|return|if|for|foreach|while|switch|catch|throw|new|yield|lock|fixed|checked|unchecked|class|record|struct|interface|enum)\b)(?:(?:public|private|protected|internal|static|async|sealed|override|virtual|abstract|partial|unsafe|extern|readonly|const|required|volatile)\s+)*(?!(?:class|record|struct|interface|enum)\b)(?:[\w<>\[\],\?\.]+\s+)+(\w+)\s*(?:\(|=>|=|\{)",
            RegexOptions.CultureInvariant);

        // A block-bodied property or field: the declaration ends at the name, and the brace is on
        // the next line. It must carry a member modifier; a bare typed local does not.
        var bareDeclaration = new Regex(
            @"^\s*(?!(?:await|using|var|return|if|for|foreach|while|switch|catch|throw|new|yield|lock|fixed|checked|unchecked|class|record|struct|interface|enum)\b)(?:(?:public|private|protected|internal|static|async|sealed|override|virtual|abstract|partial|unsafe|extern|readonly|const|required|volatile)\s+)*(?!(?:class|record|struct|interface|enum)\b)(?:[\w<>\[\],\?\.]+\s+)+(\w+)\s*$",
            RegexOptions.CultureInvariant);

        var memberModifier = new Regex(
            @"^\s*(?:public|private|protected|internal|static|readonly|const|required|volatile)\b",
            RegexOptions.CultureInvariant);

        // A nested class's primary constructor looks like a member; it is not the member a wait
        // inside that class belongs to.
        var typeKeyword = new Regex(
            @"\b(?:class|record|struct|interface|enum)\b",
            RegexOptions.CultureInvariant);

        var offenders = new List<string>();

        foreach (var path in SourceFiles(folder))
        {
            var lines = File.ReadAllLines(path);
            var file = RelativePath(folder, path);

            for (var line = 0; line < lines.Length; line++)
            {
                if (!waits.Any(wait => lines[line].Contains(wait, StringComparison.Ordinal)))
                {
                    continue;
                }

                var member = "";
                var memberLine = line;

                // The line itself is read too, so a wait in an expression-bodied member belongs to
                // that member. A method above wins over a property or field, which is what keeps a
                // wait inside a helper local to its helper rather than to the test that calls it.
                for (var above = line; above >= 0; above--)
                {
                    if (typeKeyword.IsMatch(lines[above]))
                    {
                        continue;
                    }

                    if (methodDeclaration.Match(lines[above]) is { Success: true } method)
                    {
                        member = method.Groups["name"].Value;
                        memberLine = above;
                        break;
                    }

                    if (declaration.Match(lines[above]) is { Success: true } field
                        && (above == line || memberModifier.IsMatch(lines[above])))
                    {
                        member = field.Groups[1].Value;
                        memberLine = above;
                        break;
                    }

                    if (bareDeclaration.Match(lines[above]) is { Success: true } bare
                        && memberModifier.IsMatch(lines[above]))
                    {
                        member = bare.Groups[1].Value;
                        memberLine = above;
                        break;
                    }
                }

                var type = "";
                var memberIndent = lines[memberLine].Length - lines[memberLine].TrimStart().Length;

                for (var above = memberLine - 1; above >= 0; above--)
                {
                    if (typeDeclaration.Match(lines[above]) is { Success: true } declared
                        && declared.Groups["indent"].Length < memberIndent)
                    {
                        type = declared.Groups["name"].Value;
                        break;
                    }
                }

                var qualified = $"{type}.{member}";

                if (!kept.Any(row => row.File == file && (row.Member == member || row.Member == qualified)))
                {
                    offenders.Add($"{file}: {member}: {lines[line].Trim()}");
                }
            }
        }

        return offenders;
    }

    /// <summary>
    /// The files below <paramref name="folder"/> that type their own give-up time, as "file: line".
    /// </summary>
    /// <remarks>
    /// A shared wait may take a give-up time, and a harness may type its own process timeout, so
    /// only waits, sources and cancellations are read. A time typed in one is a <see cref="TimeSpan"/>
    /// made there, a <see cref="TimeSpan"/> field or <c>var</c> local declared in the same file, or
    /// a count of milliseconds. A source made with a target-typed <c>new(…)</c> counts too, since
    /// its type is on its left, and an argument that wraps onto the next line is read there. A
    /// <c>new TimeSpan(…)</c> outside them, such as a harness timeout or a measured duration, is
    /// not a give-up time.
    /// </remarks>
    protected static IEnumerable<string> GiveUpTimeOffences(string folder)
    {
        var timeSpanField = new Regex(
            @"\bTimeSpan\s+(?<name>\w+)\s*(?:=|;|\{)",
            RegexOptions.CultureInvariant);

        var timeSpanLocal = new Regex(
            @"\bvar\s+(?<name>\w+)\s*=\s*(?:new\s+TimeSpan\s*\(|TimeSpan\.From)",
            RegexOptions.CultureInvariant);

        var oldWait = new Regex(
            @"\.(?:Wait|WaitAsync|WaitOne)\s*\(\s*(?<time>[^)]*)",
            RegexOptions.CultureInvariant);

        // The argument is read on its own: `new(…)` carries its type on the left, and a source that
        // takes a token rather than a time is no give-up time of its own.
        var source = new Regex(
            @"(?:new\s+CancellationTokenSource|CancellationTokenSource\s+\w+\s*=\s*new)\s*\(\s*(?<time>[^)]*)",
            RegexOptions.CultureInvariant);

        var cancelAfter = new Regex(
            @"\.CancelAfter\s*\(\s*(?<time>[^)]*)",
            RegexOptions.CultureInvariant);

        var offenders = new List<string>();

        foreach (var path in SourceFiles(folder))
        {
            var lines = File.ReadAllLines(path);
            var file = RelativePath(folder, path);
            var fields = lines
                .SelectMany(line => timeSpanField.Matches(line)
                    .Concat(timeSpanLocal.Matches(line))
                    .Select(match => match.Groups["name"].Value))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            for (var line = 0; line < lines.Length; line++)
            {
                var next = line + 1 < lines.Length ? lines[line + 1] : "";
                var typed = TypedIn(oldWait, lines[line], next, fields)
                    || TypedIn(source, lines[line], next, fields)
                    || TypedIn(cancelAfter, lines[line], next, fields);

                if (typed)
                {
                    offenders.Add($"{file}:{line + 1}");
                }
            }
        }

        return offenders;
    }

    /// <summary>Whether <paramref name="call"/> takes a time typed at this call or the one below.</summary>
    private static bool TypedIn(Regex call, string line, string nextLine, IReadOnlyCollection<string> fields)
    {
        var match = call.Match(line);

        if (!match.Success)
        {
            return false;
        }

        var time = match.Groups["time"].Value.TrimStart();

        // A `(` that ends the line holds its argument on the next one.
        if (time.Length == 0 && line[(match.Index + match.Length)..].Trim().Length == 0)
        {
            time = nextLine.TrimStart();
        }

        return Regex.IsMatch(
                time,
                @"^(?:new\s+TimeSpan\s*\(|TimeSpan\.From|\d)",
                RegexOptions.CultureInvariant)
            || fields.Any(field => Regex.IsMatch(time, $@"^{Regex.Escape(field)}\b", RegexOptions.CultureInvariant));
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
