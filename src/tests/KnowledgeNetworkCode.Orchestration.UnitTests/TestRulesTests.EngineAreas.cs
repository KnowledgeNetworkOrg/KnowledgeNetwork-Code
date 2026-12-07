using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

/// <summary>
/// The run engine's areas, and the orchestration project's namespaces, kept in the shape epic #484
/// laid out rather than only written down in a document.
/// </summary>
public sealed partial class TestRulesTests
{
    /// <summary>
    /// Each area of the engine and what it may use. Locked to the order epic #484 lays out, so the
    /// table a test reads is the table a person reads.
    /// </summary>
    private static readonly (string Area, string[] MayUse)[] EngineAreaRules =
    [
        ("RunModel", []),
        ("BranchRecord", ["RunModel"]),
        ("StepMoves", ["RunModel"]),
        ("Storage", ["RunModel", "StepMoves"]),
        ("LiveUpdates", ["RunModel"]),
        ("PullRequestText", ["RunModel", "BranchRecord"]),
        ("StepRunning", ["RunModel", "BranchRecord", "StepMoves", "Storage", "LiveUpdates", "PullRequestText"]),
        ("Coordination", ["RunModel", "BranchRecord", "StepMoves", "Storage", "LiveUpdates", "PullRequestText", "StepRunning"]),
    ];

    private static readonly string[] EngineAreas = EngineAreaRules.Select(rule => rule.Area).ToArray();

    [Fact]
    public void EngineTypes_Always_ReportAPersonsActionWithOneResultType()
    {
        var offenders = typeof(PersonActionResult).Assembly
            .GetTypes()
            .Where(type => type != typeof(PersonActionResult))
            .Where(IsAPersonsActionResult)
            .Select(type => type.FullName ?? type.Name);

        AssertNone(
            offenders,
            "A person's action on a run is reported by PersonActionResult alone. These types copy it:");
    }

    /// <summary>
    /// Whether a type is a record carrying exactly the shape the six old result records shared:
    /// Succeeded and Detail, with StillStopping only when Cancel's flag is on it.
    /// </summary>
    private static bool IsAPersonsActionResult(Type type)
    {
        if (type.GetProperty("EqualityContract", BindingFlags.Instance | BindingFlags.NonPublic) is null)
        {
            return false;
        }

        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);

        bool Has(string name, Type propertyType) =>
            properties.Any(property => property.Name == name && property.PropertyType == propertyType);

        var stillStopping = Has(nameof(PersonActionResult.StillStopping), typeof(bool));

        return properties.Length == (stillStopping ? 3 : 2)
            && Has(nameof(PersonActionResult.Succeeded), typeof(bool))
            && Has(nameof(PersonActionResult.Detail), typeof(string));
    }

    [Fact]
    public void EngineFiles_Always_TakeTheWriterSlotOnlyInTheNamedPlaces()
    {
        var root = RepositoryRoot();
        var engine = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration/Runs");
        const string runs = "src/backend/KnowledgeNetworkCode.Orchestration/Runs/";

        // Built from two pieces so this file does not hold the text it searches for.
        var take = "TryHold" + "Writer(";
        var offenders = new List<string>();

        foreach (var path in RepositoryFiles(root, engine)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var count = File.ReadAllText(Path.Combine(root, path)).Split(take).Length - 1;

            if (count == 0)
            {
                continue;
            }

            var within = path[runs.Length..];

            if (within == "Coordination/LiveAttempts.cs")
            {
                if (count != 1)
                {
                    offenders.Add($"{path}: names the writer slot {count} times, but only its definition belongs there");
                }
            }
            else if (within == "Coordination/RunCoordinator.cs")
            {
                if (count != 3)
                {
                    offenders.Add($"{path}: takes the writer slot in {count} places, but three are named");
                }
            }
            else
            {
                offenders.Add($"{path}: takes the writer slot outside the named places");
            }
        }

        AssertNone(offenders, "The writer slot is taken only in the places named for it. These are not:");
    }

    [Fact]
    public void EngineFiles_Always_NameTheJudgeInterfaceOnlyWhereItIsWrapped()
    {
        var root = RepositoryRoot();
        var coordination = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration/Runs/Coordination");
        const string within = "src/backend/KnowledgeNetworkCode.Orchestration/Runs/Coordination/";

        string[] wrapped =
        [
            "ConflictJudge.cs",
            "JudgeAsking.cs",
            "CoordinatorParts.cs",
            "RunCoordinator.cs",
        ];

        var offenders = RepositoryFiles(root, coordination)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => !wrapped.Contains(path[within.Length..]))
            .Where(path => File.ReadAllText(Path.Combine(root, path))
                .Contains(nameof(IConflictJudge), StringComparison.Ordinal))
            .Select(path => $"{path}: names {nameof(IConflictJudge)} outside the places that wrap it");

        AssertNone(offenders, "The conflict judge is named only where it is wrapped. These files do not:");
    }

    [Fact]
    public void EngineFiles_Always_WriteARoundsPauseOnlyInRoundEnding()
    {
        var root = RepositoryRoot();
        var engine = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration/Runs");
        const string runs = "src/backend/KnowledgeNetworkCode.Orchestration/Runs/";

        string[] named =
        [
            "Coordination/JudgePauses.cs",
            "Coordination/RoundEnding.cs",
        ];

        // Built from two pieces so this file does not hold the text it searches for.
        var call = ".After" + "Round(";

        var offenders = RepositoryFiles(root, engine)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => !named.Contains(path[runs.Length..]))
            .Where(path => File.ReadAllText(Path.Combine(root, path)).Contains(call, StringComparison.Ordinal))
            .Select(path => $"{path}: writes a round's pause outside RoundEnding");

        AssertNone(offenders, "The end of a round has one home. These files write its pause elsewhere:");
    }

    [Fact]
    public void StepEndings_Always_SealedByStepSeal()
    {
        var root = RepositoryRoot();
        var engine = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration/Runs");
        const string runs = "src/backend/KnowledgeNetworkCode.Orchestration/Runs/";

        // The seal itself, and the three commits that are no step's ending: the run's own commit at
        // landing, a retry's go-back, and what a conflict judge's session left behind. Each writes
        // exactly one request; one more in any of them is a second writer inside a named place.
        string[] named =
        [
            "BranchRecord/StepSeal.cs",
            "StepRunning/LandingStep.cs",
            "Coordination/RetryCommits.cs",
            "Coordination/ConflictJudge.cs",
        ];

        // Built from two pieces so this file does not hold the text it searches for.
        var taken = "new " + "StepCommitRequest";

        var offenders = new List<string>();

        foreach (var path in RepositoryFiles(root, engine)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var within = path[runs.Length..];
            var count = File.ReadAllText(Path.Combine(root, path))
                .Split(taken, StringSplitOptions.None)
                .Length - 1;
            var commits = count == 1 ? "commit" : "commits";

            if (named.Contains(within) && count != 1)
            {
                offenders.Add($"{path}: writes {count} step {commits}, and its named place may write exactly one");
            }
            else if (!named.Contains(within) && count > 0)
            {
                offenders.Add($"{path}: writes {count} step {commits} outside StepSeal");
            }
        }

        AssertNone(offenders, "A step's ending is committed through StepSeal alone. These write one themselves:");
    }

    [Fact]
    public void StepEndings_Always_WrittenAndPushedOnlyWhereNamed()
    {
        var root = RepositoryRoot();
        var engine = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration/Runs");
        const string runs = "src/backend/KnowledgeNetworkCode.Orchestration/Runs/";

        // Every write and push call in the run engine, by file and receiver, with how many times
        // that file makes it. A call a file does not name, or one more than it names, fails. The
        // receiver is counted rather than skipped, so a renamed store cannot slip past: four
        // IStepCommits writes, two direct pushes, eight pushes through the seal, eight other writes.
        // The raw count below is the second net: it sees a call whatever its receiver, so a
        // `commits!.WriteAsync(` or a call through a cast cannot be missed by the receiver scan.
        (string File, string Call, int Count)[] named =
        [
            ("BranchRecord/StepSeal.cs", "commits.WriteAsync(", 1),
            ("BranchRecord/StepSeal.cs", "commits.PushAsync(", 1),
            ("Coordination/ConflictJudge.cs", "runRecord.WriteAsync(", 1),
            ("Coordination/ConflictJudge.cs", "commits.WriteAsync(", 1),
            ("Coordination/RetryCommits.cs", "commits.WriteAsync(", 1),
            ("Coordination/RetryCommits.cs", "seal.PushAsync(", 2),
            ("StepRunning/AgentStepRunner.cs", "record.WriteAsync(", 3),
            ("StepRunning/AgentStepRunner.cs", "seal.PushAsync(", 4),
            ("StepRunning/LandingStep.cs", "commits.WriteAsync(", 1),
            ("StepRunning/LandingStep.cs", "commits.PushAsync(", 1),
            ("StepRunning/PersonStepRunner.cs", "record.WriteAsync(", 2),
            ("StepRunning/PersonStepRunner.cs", "seal.PushAsync(", 1),
            ("StepRunning/PersonStepRunner.cs", "StepFiles.WriteAsync(", 1),
            ("StepRunning/ResolveStep.cs", "seal.PushAsync(", 1),
            ("StepRunning/ReviewerIsolation.cs", "record.WriteAsync(", 1),
            ("StepRunning/ReviewerIsolation.cs", "_record.WriteAsync(", 1),
        ];

        var call = new Regex(@"(\w+)\.(WriteAsync|PushAsync)\(", RegexOptions.CultureInvariant);
        var anyCall = new Regex(@"\.\s*(?:WriteAsync|PushAsync)\s*\(", RegexOptions.CultureInvariant);
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        var totals = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var path in RepositoryFiles(root, engine)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var within = path[runs.Length..];
            var text = File.ReadAllText(Path.Combine(root, path));

            totals[within] = anyCall.Matches(text).Count;

            foreach (Match match in call.Matches(text))
            {
                var key = $"{within}: {match.Groups[1].Value}.{match.Groups[2].Value}(";
                found[key] = found.GetValueOrDefault(key) + 1;
            }
        }

        var expected = named.ToDictionary(
            row => $"{row.File}: {row.Call}",
            row => row.Count,
            StringComparer.Ordinal);

        var expectedByFile = named
            .GroupBy(row => row.File, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Count), StringComparer.Ordinal);

        var offenders = expected
            .Where(row => found.GetValueOrDefault(row.Key) != row.Value)
            .Select(row => $"{row.Key} expected {row.Value}, found {found.GetValueOrDefault(row.Key)}")
            .Concat(found.Keys
                .Except(expected.Keys, StringComparer.Ordinal)
                .Select(key => $"{key} is not a named call"))
            .Concat(totals
                .Where(row => expectedByFile.GetValueOrDefault(row.Key) != row.Value)
                .Select(row => $"{row.Key} makes {row.Value} writes or pushes, and its named rows hold {expectedByFile.GetValueOrDefault(row.Key)}"))
            .ToList();

        AssertNone(offenders, "Only the named step-commit writes and pushes are made in the run engine. These differ:");
    }

    [Fact]
    public void EngineFiles_Always_UseOnlyTheAreasBelowTheirOwn()
    {
        var root = RepositoryRoot();
        var engine = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration/Runs");
        const string below = "src/backend/KnowledgeNetworkCode.Orchestration/Runs/";
        var offenders = new List<string>();

        foreach (var path in RepositoryFiles(root, engine)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var within = path[below.Length..];
            var folder = within.Contains('/') ? within[..within.IndexOf('/')] : null;

            if (folder is null)
            {
                offenders.Add($"{path}: sits directly in Runs/, outside every area");
                continue;
            }

            var rule = EngineAreaRules.FirstOrDefault(rule => rule.Area == folder);

            if (rule.Area is null)
            {
                offenders.Add($"{path}: sits in {folder}/, which is not an area");
                continue;
            }

            var mayUse = rule.MayUse.Append(rule.Area).ToList();

            offenders.AddRange(EngineAreasNamedIn(File.ReadAllText(Path.Combine(root, path)), mayUse)
                .Select(use => $"{path}:{use.Line}: uses {use.Area}"));
        }

        var project = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration");

        foreach (var path in RepositoryFiles(root, project)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var lines = File.ReadAllLines(Path.Combine(root, path));

            for (var line = 0; line < lines.Length; line++)
            {
                if (lines[line].TrimStart().StartsWith("global using", StringComparison.Ordinal)
                    && EngineAreasNamedIn(lines[line], []).Count > 0)
                {
                    offenders.Add($"{path}:{line + 1}: a global using names an engine area");
                }
            }
        }

        AssertNone(offenders, "A file of the run engine may use only the areas below its own. These do not:");
    }

    [Fact]
    public void ToolFiles_Always_SitInTheFolderOfTheirNamespace()
    {
        var root = RepositoryRoot();
        var project = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration");

        var offenders = RepositoryFiles(root, project)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Select(path => (
                Path: path,
                Declared: DeclaredNamespace().Match(File.ReadAllText(Path.Combine(root, path))) is { Success: true } declared
                    ? declared.Groups[1].Value
                    : null))
            .Where(found => found.Declared != ToolNamespaceFor(found.Path))
            .Select(found => $"{found.Path} declares {found.Declared ?? "no namespace"}, but its folder makes that {ToolNamespaceFor(found.Path)}");

        AssertNone(offenders, "Each file of the orchestration project declares the namespace its folder names. These do not:");
    }

    /// <summary>
    /// Every time the tool writes down comes from its one clock service, so a test can set the
    /// time. The startup's own reads are left out: they are not times the tool records.
    /// </summary>
    [Fact]
    public void OrchestrationFiles_Never_ReadTheMachineClock()
    {
        var root = RepositoryRoot();
        var project = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration");
        const string startup = "src/backend/KnowledgeNetworkCode.Orchestration/Startup/";

        string[] reads = ["DateTimeOffset.UtcNow", "DateTimeOffset.Now", "DateTime.UtcNow", "DateTime.Now"];
        var offenders = new List<string>();

        foreach (var path in RepositoryFiles(root, project)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => !path.StartsWith(startup, StringComparison.Ordinal)))
        {
            var lines = File.ReadAllLines(Path.Combine(root, path));

            for (var line = 0; line < lines.Length; line++)
            {
                var text = lines[line].TrimStart();

                if (text.StartsWith("//", StringComparison.Ordinal) || text.StartsWith('*'))
                {
                    continue;
                }

                if (reads.Any(read => text.Contains(read, StringComparison.Ordinal)))
                {
                    offenders.Add($"{path}:{line + 1}: reads the machine's clock");
                }
            }
        }

        AssertNone(
            offenders,
            "Every time the orchestration project records comes from its clock service. These read the machine's clock:");
    }

    [Fact]
    public void EngineAreas_UpwardUse_ReportsIt()
    {
        string[] lines =
        [
            "using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;",
            "using static KnowledgeNetworkCode.Orchestration.Runs.Storage;",
            "using Alias = KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;",
            "var a = KnowledgeNetworkCode.Orchestration.Runs.Coordination.RunCoordinator;",
            "var b = global::KnowledgeNetworkCode.Orchestration.Runs.BranchRecord.StepFiles;",
            "var c = Runs.StepMoves.MoveResult;",
            "var d = PullRequestText.PullRequestWords;",
        ];

        var uses = EngineAreasNamedIn(string.Join('\n', lines), ["RunModel"]);

        uses.ShouldContain((1, "StepRunning"));
        uses.ShouldContain((2, "Storage"));
        uses.ShouldContain((3, "LiveUpdates"));
        uses.ShouldContain((4, "Coordination"));
        uses.ShouldContain((5, "BranchRecord"));
        uses.ShouldContain((6, "StepMoves"));
        uses.ShouldContain((7, "PullRequestText"));
        uses.Count.ShouldBe(7);
    }

    [Fact]
    public void EngineAreas_UseInCommentsAndStrings_ReportsNothing()
    {
        string[] lines =
        [
            "// using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;",
            "/// <see cref=\"Runs.Storage.SqliteRunStore\"/>",
            "/* Runs.LiveUpdates.RunEventHub */",
            "var a = \"Runs.Coordination.RunCoordinator\";",
            "var b = @\"Runs.StepMoves.MoveResult\";",
            "var c = $\"Runs.PullRequestText.{Name}\";",
            "var d = \"\"\"Runs.BranchRecord.StepFiles\"\"\";",
            "var e = \"\"\"",
            "Runs.BranchRecord.StepFiles",
            "\"\"\";",
            "var f = 'R';",
        ];

        EngineAreasNamedIn(string.Join('\n', lines), []).ShouldBeEmpty();
    }

    [Fact]
    public void EngineAreas_UseAfterCommentOrString_ReportsIt()
    {
        string[] lines =
        [
            "var a = \"x\"; var b = StepRunning.AgentStepRunner.Card;",
            "var c = @\"\"\"quoted\"\" text\"; var d = Storage.SqliteRunStore.Open;",
            "var e = @\"\"\"\"; var f = LiveUpdates.RunEventHub;",
            "var g = $@\"\"\"{x}\"\" \"; var h = Coordination.RunCoordinator;",
            "#region Don't",
            "var i = BranchRecord.StepFiles;",
            "var j = \"\"\"",
            "text",
            "\"\"\"; var k = StepMoves.MoveResult;",
            "var l = '\"'; var m = PullRequestText.PullRequestWords;",
        ];

        var uses = EngineAreasNamedIn(string.Join('\n', lines), ["RunModel"]);

        uses.ShouldContain((1, "StepRunning"));
        uses.ShouldContain((2, "Storage"));
        uses.ShouldContain((3, "LiveUpdates"));
        uses.ShouldContain((4, "Coordination"));
        uses.ShouldContain((6, "BranchRecord"));
        uses.ShouldContain((9, "StepMoves"));
        uses.ShouldContain((10, "PullRequestText"));
        uses.Count.ShouldBe(7);
    }

    [Fact]
    public void EngineAreas_UseBelowTheArea_ReportsNothing()
    {
        EngineAreasNamedIn(
            "using KnowledgeNetworkCode.Orchestration.Runs.RunModel;",
            ["RunModel"]).ShouldBeEmpty();
    }

    /// <summary>
    /// The other areas a file's code names, each with the line it names it on. A file's own area and
    /// the areas in <paramref name="mayUse"/> are left out. Comments and strings are removed first,
    /// so a name a person reads but the compiler does not is not a use.
    /// </summary>
    private static IReadOnlyList<(int Line, string Area)> EngineAreasNamedIn(
        string text,
        IReadOnlyList<string> mayUse)
    {
        var lines = WithoutCommentsOrStrings(text).Split('\n');
        var used = new List<(int Line, string Area)>();

        foreach (var area in EngineAreas)
        {
            if (mayUse.Contains(area))
            {
                continue;
            }

            var written = new Regex($@"(?<!\w)Runs\.{area}(?![A-Za-z0-9_])", RegexOptions.CultureInvariant);
            var plain = new Regex($@"(?<![.\w]){area}\.", RegexOptions.CultureInvariant);

            for (var line = 0; line < lines.Length; line++)
            {
                if (written.IsMatch(lines[line]) || plain.IsMatch(lines[line]))
                {
                    used.Add((line + 1, area));
                }
            }
        }

        return used;
    }

    /// <summary>
    /// The namespace a file of the orchestration project declares: the project's own, then the
    /// folders below it. A file at the top of the project declares the project's own namespace.
    /// </summary>
    private static string ToolNamespaceFor(string relativePath)
    {
        const string project = "src/backend/KnowledgeNetworkCode.Orchestration/";
        var folders = relativePath[project.Length..].Split('/')[..^1];

        return folders.Length == 0 ? ToolNamespace : $"{ToolNamespace}.{string.Join('.', folders)}";
    }

    /// <summary>
    /// The text with its comments and its string, character and verbatim literals blanked out, and
    /// newlines kept, so a line number still names the same line. An interpolated string's holes go
    /// with it, nested strings and all.
    /// </summary>
    private static string WithoutCommentsOrStrings(string text)
    {
        var blanked = new StringBuilder(text.Length);
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                var end = i;
                while (end < text.Length && text[end] != '\n')
                {
                    end++;
                }

                Blank(blanked, text, i, end);
                i = end;
                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var end = close < 0 ? text.Length : close + 2;
                Blank(blanked, text, i, end);
                i = end;
                continue;
            }

            if (c == '\'')
            {
                var end = EndOfCharacter(text, i);
                Blank(blanked, text, i, end);
                i = end;
                continue;
            }

            if (TryEndOfString(text, i, out var stringEnd))
            {
                Blank(blanked, text, i, stringEnd);
                i = stringEnd;
                continue;
            }

            blanked.Append(c);
            i++;
        }

        return blanked.ToString();
    }

    private static void Blank(StringBuilder blanked, string text, int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            blanked.Append(text[i] is '\n' or '\r' ? text[i] : ' ');
        }
    }

    /// <summary>Whether a string literal starts at <paramref name="start"/>, and where it ends.</summary>
    private static bool TryEndOfString(string text, int start, out int end)
    {
        end = start;
        var i = start;
        var dollars = 0;

        while (i < text.Length && text[i] == '$')
        {
            dollars++;
            i++;
        }

        var verbatim = false;

        if (i < text.Length && text[i] == '@')
        {
            verbatim = true;
            i++;

            while (i < text.Length && text[i] == '$')
            {
                dollars++;
                i++;
            }
        }

        if (i >= text.Length || text[i] != '"')
        {
            return false;
        }

        var quotes = 0;
        while (i + quotes < text.Length && text[i + quotes] == '"')
        {
            quotes++;
        }

        // A verbatim string is never raw: @"""a"" b" opens with an escaped quote.
        end = quotes >= 3 && !verbatim
            ? EndOfRawString(text, i, quotes)
            : dollars > 0
                ? EndOfInterpolatedString(text, i, verbatim)
                : EndOfQuotedString(text, i, verbatim);

        return true;
    }

    private static int EndOfCharacter(string text, int quote)
    {
        for (var i = quote + 1; i < text.Length; i++)
        {
            // A character literal never spans a line, so a lone ' (as in #region Don't) ends here.
            if (text[i] == '\n')
            {
                return i;
            }

            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] == '\'')
            {
                return i + 1;
            }
        }

        return text.Length;
    }

    private static int EndOfRawString(string text, int openQuote, int quotes)
    {
        for (var i = openQuote + quotes; i < text.Length; i++)
        {
            if (text[i] != '"')
            {
                continue;
            }

            var run = 0;
            while (i + run < text.Length && text[i + run] == '"')
            {
                run++;
            }

            if (run >= quotes)
            {
                return i + run;
            }

            i += run - 1;
        }

        return text.Length;
    }

    private static int EndOfQuotedString(string text, int openQuote, bool verbatim)
    {
        for (var i = openQuote + 1; i < text.Length; i++)
        {
            if (!verbatim && text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] != '"')
            {
                continue;
            }

            if (verbatim && i + 1 < text.Length && text[i + 1] == '"')
            {
                i++;
                continue;
            }

            return i + 1;
        }

        return text.Length;
    }

    private static int EndOfInterpolatedString(string text, int openQuote, bool verbatim)
    {
        var depth = 0;

        for (var i = openQuote + 1; i < text.Length; i++)
        {
            var c = text[i];

            if (depth > 0)
            {
                if (TryEndOfString(text, i, out var nested))
                {
                    i = nested - 1;
                    continue;
                }

                if (c == '\'')
                {
                    i = EndOfCharacter(text, i) - 1;
                    continue;
                }

                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                }

                continue;
            }

            if (!verbatim && c == '\\')
            {
                i++;
                continue;
            }

            if (c == '"')
            {
                if (verbatim && i + 1 < text.Length && text[i + 1] == '"')
                {
                    i++;
                    continue;
                }

                return i + 1;
            }

            if (c == '{')
            {
                if (i + 1 < text.Length && text[i + 1] == '{')
                {
                    i++;
                    continue;
                }

                depth++;
            }
        }

        return text.Length;
    }
}
