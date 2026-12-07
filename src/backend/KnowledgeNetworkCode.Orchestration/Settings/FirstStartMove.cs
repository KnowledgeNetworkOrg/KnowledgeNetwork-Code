using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Startup;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>One board from the old settings file, ready to commit into a project's shared file.</summary>
public sealed record OldBoardEntry
{
    /// <summary>"Owner #Number", for the panel's heading.</summary>
    public required string Board { get; init; }

    /// <summary>The text of a <c>.kncode/settings.json</c> holding this board and its mapping.</summary>
    public required string SettingsText { get; init; }

    /// <summary>The listed project that should hold it, or null when none can.</summary>
    public string? ProjectPath { get; init; }

    /// <summary>What to do when there is no project to hold it.</summary>
    public string? Advice { get; init; }
}

/// <summary>
/// Moves the settings file from before settings moved to <see cref="UserFolder"/> into the computer
/// and user files, once, and shows its boards for a person to commit.
/// </summary>
/// <remarks>
/// Writing the computer file marks the move done. With no old file nothing is written, and the
/// check is made again at the next start, so a second copy started on an empty data folder cannot
/// write a computer file into the person's real <c>~/.kncode/</c> before the real first start.
/// The boards are never written anywhere: the tool never writes a shared file.
/// </remarks>
public sealed class FirstStartMove(DataFolder data, IListedProjects projects)
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
    };

    /// <summary>Whether the move still has an old board to show.</summary>
    public IReadOnlyList<OldBoardEntry> Panel() => Panel(projects.All);

    /// <summary>The panel as a candidate list of projects would leave it.</summary>
    public IReadOnlyList<OldBoardEntry> Panel(IReadOnlyList<ListedProject> listed)
    {
        var old = OldBoards();

        return
        [
            .. old
                .Where(entry => !listed.Any(project =>
                    project.Entry is not null
                    && project.Entry.Board.IsSameBoard(entry.Board.Owner, entry.Board.ProjectNumber))
                    && !listed.Any(project =>
                        project.EarlierBoard is { } earlier
                        && earlier.Number == entry.Board.ProjectNumber
                        && string.Equals(
                            earlier.Owner, entry.Board.Owner.Trim(), StringComparison.OrdinalIgnoreCase)))
                .Select(entry =>
                {
                    var holder = Holder(listed);

                    return new OldBoardEntry
                    {
                        Board = $"{entry.Board.Owner.Trim()} #{entry.Board.ProjectNumber}",
                        SettingsText = JsonSerializer.Serialize(
                            new BoardEntry
                            {
                                Board = new BoardOptions
                                {
                                    Owner = entry.Board.Owner.Trim(),
                                    ProjectNumber = entry.Board.ProjectNumber,
                                },
                                StatusMapping = entry.StatusMapping.Clean(),
                            },
                            Format),
                        ProjectPath = holder,
                        Advice = holder is null
                            ? "Add the checkout of the repository that should hold this board, then commit this file there."
                            : null,
                    };
                }),
        ];
    }

    /// <summary>Runs the move, if it has not run and the old file is there.</summary>
    public static void RunOnce(DataFolder data, UserFolder user)
    {
        if (File.Exists(user.ComputerFile) || !File.Exists(data.SettingsFile))
        {
            return;
        }

        var old = Read(data.SettingsFile) ?? new JsonObject();
        var oldRuns = Section(old, RunOptions.SectionName);
        var oldJudge = Section(old, JudgeOptions.SectionName);

        var runs = new RunOptions();
        var judge = new JudgeOptions();

        var computer = new JsonObject
        {
            [ComputerOptions.SectionName] = new JsonObject
            {
                [nameof(ComputerOptions.Name)] = Environment.MachineName,
                [nameof(ComputerOptions.HomeRepositories)] = new JsonArray(),
            },
            [RunOptions.SectionName] = new JsonObject
            {
                [nameof(RunOptions.RunsAtOnce)] = ReadInt(oldRuns, nameof(RunOptions.RunsAtOnce), runs.RunsAtOnce),
            },
        };

        // A user file that is there but cannot be read is not replaced: its values are the person's,
        // and the move is tried again at the next start, once the file reads.
        var userJson = File.Exists(user.SettingsFile)
            ? Read(user.SettingsFile)
                ?? throw new IOException($"{user.SettingsFile} could not be read as a JSON object, so it was left as it is. Fix or remove it, then start again.")
            : new JsonObject();
        var userRuns = Nested(userJson, RunOptions.SectionName);
        var userJudge = Nested(userJson, JudgeOptions.SectionName);

        MergeInt(userRuns, oldRuns, nameof(RunOptions.SilenceNoteMinutes), runs.SilenceNoteMinutes);
        MergeInt(userRuns, oldRuns, nameof(RunOptions.SilenceStopMinutes), runs.SilenceStopMinutes);
        MergeInt(userRuns, oldRuns, nameof(RunOptions.PrepareLimitMinutes), runs.PrepareLimitMinutes);
        MergeInt(userRuns, oldRuns, nameof(RunOptions.LandLimitMinutes), runs.LandLimitMinutes);
        MergeInt(userRuns, oldRuns, nameof(RunOptions.AfterStepLimitMinutes), runs.AfterStepLimitMinutes);
        MergeInt(userRuns, oldRuns, nameof(RunOptions.StartupSweepLimitMinutes), runs.StartupSweepLimitMinutes);
        MergeInt(userRuns, oldRuns, nameof(RunOptions.CancelWaitSeconds), runs.CancelWaitSeconds);
        MergeInt(userRuns, oldRuns, nameof(RunOptions.CancelRecordLimitMinutes), runs.CancelRecordLimitMinutes);
        var shipped = HowARunGoes.ShippedDefault;

        MergeString(userRuns, oldRuns, "Level", shipped.Level);
        MergeInt(userRuns, oldRuns, "ReviewRounds", shipped.ReviewRounds ?? Workflow.DefaultMaxFixes);
        MergeInt(userRuns, oldRuns, "CheckFixes", shipped.CheckFixes ?? LoopRules.DefaultLimit);
        MergeInt(userRuns, oldRuns, "ConflictRounds", shipped.ConflictRounds ?? LoopRules.DefaultLimit);

        var oldAgent = ReadString(oldJudge, "Agent", shipped.Judge?.Agent ?? "");
        var oldModel = ReadString(oldJudge, "Model", shipped.Judge?.Model ?? "");
        var oldEffort = ReadString(oldJudge, "Effort", shipped.Judge?.Effort ?? "");

        var agentOff = string.IsNullOrWhiteSpace(oldAgent);
        var judgeDiffers = agentOff
            || !string.Equals(oldAgent.Trim(), shipped.Judge?.Agent ?? "", StringComparison.Ordinal)
            || !string.Equals(oldModel.Trim(), shipped.Judge?.Model ?? "", StringComparison.Ordinal)
            || !string.Equals(oldEffort.Trim(), shipped.Judge?.Effort ?? "", StringComparison.Ordinal);

        if (judgeDiffers && Find(userJudge, "Agent") is null)
        {
            userJudge["Agent"] = agentOff ? "off" : oldAgent.Trim();
            userJudge["Model"] = oldModel.Trim();
            userJudge["Effort"] = oldEffort.Trim();
        }

        var oldLimit = ReadInt(oldJudge, nameof(JudgeOptions.TimeLimitMinutes), judge.TimeLimitMinutes);

        if (oldLimit != judge.TimeLimitMinutes && Find(userJudge, nameof(JudgeOptions.TimeLimitMinutes)) is null)
        {
            userJudge[nameof(JudgeOptions.TimeLimitMinutes)] = oldLimit;
        }

        if (userRuns.Count == 0)
        {
            userJson.Remove(RunOptions.SectionName);
        }

        if (userJudge.Count == 0)
        {
            userJson.Remove(JudgeOptions.SectionName);
        }

        Directory.CreateDirectory(user.Path);

        // The computer file is written last: its presence is what marks the move as done, so a
        // failure writing the user file leaves the move to be tried again.
        Write(user.SettingsFile, userJson);
        Write(user.ComputerFile, computer);
    }

    private string? Holder(IReadOnlyList<ListedProject> listed)
    {
        var clone = projects.ToolClone;

        return clone is not null && listed.Any(project => SamePath(project.Path, clone))
            ? clone
            : null;
    }

    private IReadOnlyList<BoardEntry> OldBoards()
    {
        var old = File.Exists(data.SettingsFile) ? Read(data.SettingsFile) : null;

        if (old is null)
        {
            return [];
        }

        if (Find(old, "Boards") is JsonArray { Count: > 0 } boards)
        {
            return [.. boards.OfType<JsonObject>().Select(EntryOf).OfType<BoardEntry>()];
        }

        return EntryOf(old) is { } entry ? [entry] : [];
    }

    private static BoardEntry? EntryOf(JsonObject section)
    {
        var board = Section(section, BoardOptions.SectionName);

        if (board is null)
        {
            return null;
        }

        var owner = ReadString(board, nameof(BoardOptions.Owner), "").Trim();
        var number = ReadInt(board, nameof(BoardOptions.ProjectNumber), 0);

        if (owner.Length == 0 || number <= 0)
        {
            return null;
        }

        var mapping = Section(section, StatusMappingOptions.SectionName);
        var status = new StatusMappingOptions
        {
            RunStarted = mapping is null ? null : ReadString(mapping, nameof(StatusMappingOptions.RunStarted), ""),
            PullRequestOpened = mapping is null ? null : ReadString(mapping, nameof(StatusMappingOptions.PullRequestOpened), ""),
            PullRequestMerged = mapping is null ? null : ReadString(mapping, nameof(StatusMappingOptions.PullRequestMerged), ""),
            RunFailed = mapping is null ? null : ReadString(mapping, nameof(StatusMappingOptions.RunFailed), ""),
        }.Clean();

        return new BoardEntry
        {
            Board = new BoardOptions { Owner = owner, ProjectNumber = number },
            StatusMapping = status,
        };
    }

    private static void MergeInt(JsonObject user, JsonObject? old, string name, int shipped)
    {
        var value = ReadInt(old, name, shipped);

        if (value == shipped || Find(user, name) is not null)
        {
            return;
        }

        user[name] = value;
    }

    private static void MergeString(JsonObject user, JsonObject? old, string name, string? shipped)
    {
        var value = ReadString(old, name, shipped ?? "");

        if (string.Equals(value, shipped, StringComparison.Ordinal) || Find(user, name) is not null)
        {
            return;
        }

        user[name] = value;
    }

    private static int ReadInt(JsonObject? section, string name, int fallback)
    {
        var node = Find(section, name);

        if (node is JsonValue value)
        {
            if (value.TryGetValue<int>(out var number))
            {
                return number;
            }

            if (value.TryGetValue<string>(out var text) && int.TryParse(text, out number))
            {
                return number;
            }
        }

        return fallback;
    }

    private static string ReadString(JsonObject? section, string name, string fallback)
    {
        var node = Find(section, name);

        return node is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;
    }

    private static JsonObject? Section(JsonObject root, string name) => Find(root, name) as JsonObject;

    private static JsonObject Nested(JsonObject root, string name)
    {
        if (Find(root, name) is JsonObject existing)
        {
            return existing;
        }

        var created = new JsonObject();
        root[name] = created;

        return created;
    }

    private static JsonNode? Find(JsonObject? root, string name)
    {
        if (root is null)
        {
            return null;
        }

        foreach (var property in root)
        {
            if (property.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static JsonObject? Read(string file)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(file), documentOptions: ParseOptions) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static void Write(string file, JsonObject json)
    {
        var temporary = file + ".writing";

        File.WriteAllText(temporary, json.ToJsonString(Format));
        File.Move(temporary, file, overwrite: true);
    }

    private static bool SamePath(string one, string other) =>
        System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(one))
            .Equals(
                System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(other)),
                StringComparison.OrdinalIgnoreCase);
}
