using System.Reflection;
using System.Text.RegularExpressions;
using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The test-naming rules in <c>CONTRIBUTING.md</c>, checked rather than only written down.
/// </summary>
/// <remarks>
/// A written rule on its own drifts. These are patterns, so the suite can hold every test to them,
/// and a person, the tool's Check step and a coding agent all see the same failure. This class is
/// the one exception to its own rules: it tests the suite, not a class.
/// </remarks>
public sealed partial class TestNamingTests
{
    /// <summary>The word a test uses for the member under test when that member is a constructor.</summary>
    private const string Constructor = "Constructor";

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
        var offenders = Directory
            .EnumerateFiles(ProjectFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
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
        Assert.NotNull(Offence("Thing.Subject", [("sealed", "Thing")]));
        Assert.Null(Offence("Thing.Subject", [("sealed partial", "Thing")]));
    }

    [Fact]
    public void TestFiles_DottedFileHoldsTypeOfAnotherName_ReportsIt()
    {
        Assert.NotNull(Offence("Thing.Subject", [("sealed partial", "Other")]));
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

    private static IEnumerable<MethodInfo> TestMethods() =>
        TestClasses()
            .SelectMany(type => type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true));

    private static IEnumerable<Type> TestClasses() =>
        typeof(TestNamingTests).Assembly
            .GetTypes()
            .Where(type => type != typeof(TestNamingTests))
            .Where(type => type
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Any(method => method.IsDefined(typeof(FactAttribute), inherit: true)));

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

        return typeof(Run).Assembly
            .GetTypes()
            .Where(type => type.Name.Split('`')[0] == name)
            .ToList();
    }

    private static bool IsMember(Type type, string name) =>
        name == Constructor
            ? type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Length > 0
            : type.GetMember(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Length > 0;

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

    private static bool IsBuildOutput(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part is "bin" or "obj");

    private static void AssertNone(IEnumerable<string> offenders, string heading)
    {
        var listed = offenders.Order().ToList();

        Assert.True(
            listed.Count == 0,
            $"{heading} (see CONTRIBUTING.md){Environment.NewLine}{string.Join(Environment.NewLine, listed)}");
    }

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*_[A-Z][A-Za-z0-9]*_[A-Z][A-Za-z0-9]*$")]
    private static partial Regex ThreePascalCaseParts();

    /// <summary>A type declared at the top of a file, which in a file-scoped namespace starts the line.</summary>
    [GeneratedRegex(@"^(?:public|internal)\s+((?:(?:sealed|static|abstract|partial)\s+)*)(?:class|record|struct|interface|enum)\s+(\w+)", RegexOptions.Multiline)]
    private static partial Regex TopLevelType();
}
