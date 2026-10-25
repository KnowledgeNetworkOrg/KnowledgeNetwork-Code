using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.TestSupport.Rules;
using Shouldly;
using System.Text.RegularExpressions;

namespace KnowledgeNetwork.Orchestration.UnitTests;

/// <summary>
/// The test rules, run against the unit tests; and, run once from here, the rules that are not about
/// one test project: the shared helpers' files, the engine's areas and the locked list.
/// </summary>
public sealed partial class TestRulesTests : TestRules
{
    /// <summary>The folders of the shared helpers, named for their jobs as a test project's Support/ is.</summary>
    private static readonly string[] SharedHelperFolders = ["Builders", "Conditions", "Fakes", "Files", "Rules"];

    private const string IntegrationProject = "KnowledgeNetwork.Orchestration.IntegrationTests";

    private const string UnitProject = "KnowledgeNetwork.Orchestration.UnitTests";

    [Fact]
    public void SupportFiles_Always_KeepTheFileRules()
    {
        // The shared helpers make no step runner or coordinator at all: those builders, and the
        // runs they start, belong to the integration project.
        var folder = SupportFolder();
        var library = Path.GetFileName(folder);

        AssertNone(
            OneTypeOffences(folder)
                .Concat(FolderOffences(folder, library))
                .Concat(PlainAssertOffences(folder))
                .Concat(HandMade(folder, HandMadeStepRunner).Select(file => $"{file} makes a step runner"))
                .Concat(HandMade(folder, HandMadeCoordinator).Select(file => $"{file} makes a coordinator"))
                .Concat(SourceFilesBelow(folder)
                    .Where(file => !SharedHelperFolders.Contains(file.Split('/')[0]))
                    .Select(file => $"{file} is outside {string.Join(", ", SharedHelperFolders.Select(name => $"{name}/"))}")),
            $"The files of {library} keep the same file rules as the tests. These do not:");
    }

    [Fact]
    public void UnitTests_Never_ReachARealWorldHelper()
    {
        // The compiler already refuses the integration project's helpers here, since this project
        // does not reference it; this checks it never starts to, and that none of those helpers is
        // copied into the shared ones under the same name. The names are read from the integration
        // project's Support/, so a new helper there is covered without a list to keep.
        var integrationSupport = Path.Combine(Path.GetDirectoryName(ProjectFolder())!, IntegrationProject, "Support");
        var realWorld = SourceFilesBelow(integrationSupport)
            .Select(file => Path.GetFileNameWithoutExtension(file).Split('.')[0])
            .ToHashSet();
        var shared = typeof(TestRules).Assembly.GetTypes().Select(type => type.Name).ToHashSet();
        var project = File.ReadAllText(Path.Combine(ProjectFolder(), $"{GetType().Assembly.GetName().Name}.csproj"));

        realWorld.ShouldNotBeEmpty($"No helpers found in {integrationSupport}.");

        AssertNone(
            realWorld.Where(shared.Contains)
                .Select(name => $"{name} is in the shared helpers")
                .Concat(project.Contains(IntegrationProject, StringComparison.Ordinal)
                    ? [$"this project references {IntegrationProject}"]
                    : []),
            "The real-world helpers belong in the integration project's Support/, out of the unit tests' reach. These are not:");
    }

    [Fact]
    public void Tests_Never_TypeTheirOwnGiveUpTime()
    {
        // A guard catches a stuck test, never a slow one, so it belongs in one place rather than
        // being retyped, and retuned, at every wait.
        var tests = Path.GetDirectoryName(ProjectFolder())!;
        var projects = new[]
        {
            Path.Combine(tests, IntegrationProject),
            Path.Combine(tests, UnitProject),
            SupportFolder(),
        };
        var offenders = projects
            .SelectMany(project => SourceFilesBelow(project)
                .SelectMany(file => File.ReadLines(Path.Combine(project, file))
                    .Select((line, index) => (Line: line, Number: index + 1))
                    .Where(found => TypedGiveUpTime().IsMatch(found.Line))
                    .Select(found => $"{file}:{found.Number}")));

        AssertNone(
            offenders,
            "These tests type their own give-up time instead of using TestWaits.StuckAfter:");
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

    /// <summary>The shared helpers' folder, beside this project's.</summary>
    private string SupportFolder() =>
        Path.Combine(Path.GetDirectoryName(ProjectFolder())!, typeof(TestRules).Assembly.GetName().Name!);

    /// <summary>Written as a pattern, so a search for the plain text does not find this file.</summary>
    [GeneratedRegex(@"\.(Wait|WaitAsync|WaitOne)\(TimeSpan\.From")]
    private static partial Regex TypedGiveUpTime();
}
