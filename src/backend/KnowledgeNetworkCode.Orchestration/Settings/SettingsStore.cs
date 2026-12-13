using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>Raised when a settings file could not be written, naming the file that failed.</summary>
public sealed class SettingsWriteException(string path, Exception inner)
    : Exception(inner.Message, inner)
{
    public string FilePath { get; } = path;
}

/// <summary>Reads and writes the settings a person can change while the tool is running.</summary>
public interface ISettingsStore
{
    /// <summary>Where the user file is, whether or not it exists yet. Shown on the settings page.</summary>
    string UserFilePath { get; }

    /// <summary>Where the computer file is, whether or not it exists yet. Shown on the settings page.</summary>
    string ComputerFilePath { get; }

    /// <summary>
    /// The settings actually in force — the shipped defaults with the user and computer files
    /// layered over them, which is not the same as the contents of either file.
    /// </summary>
    ToolSettings Read();

    /// <summary>
    /// The computer's section as its file holds it now, which is ahead of the configuration reload
    /// that follows a save; null when the file holds none.
    /// </summary>
    ComputerOptions? ReadComputerFile();

    /// <summary>Writes the settings and hands back exactly what was stored, tidied.</summary>
    Task<ToolSettings> SaveAsync(ToolSettings settings, CancellationToken cancellationToken = default);
}

/// <summary>
/// Keeps the user file and the computer file, which are also two of the application's configuration
/// sources.
/// </summary>
/// <remarks>
/// Writing a file is how a setting takes effect: both are registered with <c>reloadOnChange</c>,
/// so the options the rest of the application reads are updated by the same act that persists them.
/// There is no second copy in memory to keep in step.
/// <para>
/// The computer file owns <c>Computer</c> and <c>Runs:RunsAtOnce</c>; the user file owns the rest.
/// Each is merged into what is already there, so keys this store does not know survive a save.
/// </para>
/// </remarks>
public sealed class SettingsStore(
    IOptionsMonitor<RunOptions> runs,
    IOptionsMonitor<JudgeOptions> judge,
    IOptionsMonitor<HarnessOptions> harnesses,
    IOptionsMonitor<ComputerOptions> computer,
    UserFolder folder,
    ILogger<SettingsStore> logger,
    IOptionsMonitor<ChatOptions>? chat = null) : ISettingsStore
{
    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
    };

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public string UserFilePath => folder.SettingsFile;

    public string ComputerFilePath => folder.ComputerFile;

    public ToolSettings Read() => new()
    {
        Computer = new ComputerOptions
        {
            Name = computer.CurrentValue.Name,
            HomeRepositories = [.. computer.CurrentValue.HomeRepositories],
            PickedBranches =
            [
                .. computer.CurrentValue.PickedBranches.Select(pick => new PickedBranch
                {
                    Path = pick.Path,
                    Branch = pick.Branch,
                }),
            ],
        },
        Runs = new RunOptions
        {
            RunsAtOnce = runs.CurrentValue.RunsAtOnce,
            SilenceNoteMinutes = runs.CurrentValue.SilenceNoteMinutes,
            SilenceStopMinutes = runs.CurrentValue.SilenceStopMinutes,
            ReleaseEndedRunsAfterDays = runs.CurrentValue.ReleaseEndedRunsAfterDays,
            PrepareLimitMinutes = runs.CurrentValue.PrepareLimitMinutes,
            LandLimitMinutes = runs.CurrentValue.LandLimitMinutes,
            AfterStepLimitMinutes = runs.CurrentValue.AfterStepLimitMinutes,
            StartupSweepLimitMinutes = runs.CurrentValue.StartupSweepLimitMinutes,
            CancelWaitSeconds = runs.CurrentValue.CancelWaitSeconds,
            CancelRecordLimitMinutes = runs.CurrentValue.CancelRecordLimitMinutes,
        },
        Judge = new JudgeOptions
        {
            TimeLimitMinutes = judge.CurrentValue.TimeLimitMinutes,
        },
        Harnesses = new HarnessOptions
        {
            CompactAt = ReadPoints(harnesses.CurrentValue.CompactAt),
        },
        Chat = new ChatOptions
        {
            Agent = Tidy(chat?.CurrentValue.Agent),
            Model = Tidy(chat?.CurrentValue.Model),
            Effort = Tidy(chat?.CurrentValue.Effort),
        },
    };

    public ComputerOptions? ReadComputerFile()
    {
        if (Find(ReadObject(folder.ComputerFile), ComputerOptions.SectionName) is not JsonObject section)
        {
            return null;
        }

        var computer = new ComputerOptions();

        if (Text(section, nameof(ComputerOptions.Name)) is { } name)
        {
            computer.Name = name;
        }

        if (Find(section, nameof(ComputerOptions.HomeRepositories)) is JsonArray repositories)
        {
            computer.HomeRepositories = [.. repositories.Select(TextOf).OfType<string>()];
        }

        if (Find(section, nameof(ComputerOptions.PickedBranches)) is JsonArray picks)
        {
            computer.PickedBranches =
            [
                .. picks.OfType<JsonObject>().Select(pick => new PickedBranch
                {
                    Path = Text(pick, nameof(PickedBranch.Path)) ?? "",
                    Branch = Text(pick, nameof(PickedBranch.Branch)) ?? "",
                }),
            ];
        }

        return computer;
    }

    private static string? Text(JsonObject section, string name) => Find(section, name) switch
    {
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        _ => null,
    };

    private static string? TextOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public async Task<ToolSettings> SaveAsync(ToolSettings settings, CancellationToken cancellationToken = default)
    {
        var stored = Normalise(settings);

        using var held = await UserFileLock.HoldAsync(folder.SettingsFile, cancellationToken);

        // Read before either file is written, so a refusal leaves both as they were.
        var userJson = ReadUserObjectToWrite();
        var computerJson = ReadObject(folder.ComputerFile);

        WriteComputer(computerJson, stored);
        WriteUser(userJson, stored);

        await WriteAsync(folder.ComputerFile, computerJson, cancellationToken);
        await WriteAsync(folder.SettingsFile, userJson, cancellationToken);

        // Handed back rather than re-read: the configuration reload that makes this the effective
        // value is a file watcher and lands a moment later.
        return stored;
    }

    private static void WriteComputer(JsonObject root, ToolSettings settings)
    {
        var section = Nested(root, ComputerOptions.SectionName);
        Set(section, nameof(ComputerOptions.Name), settings.Computer.Name);
        Set(
            section,
            nameof(ComputerOptions.HomeRepositories),
            new JsonArray([.. settings.Computer.HomeRepositories.Select(path => JsonValue.Create(path))]));
        Set(
            section,
            nameof(ComputerOptions.PickedBranches),
            new JsonArray([.. settings.Computer.PickedBranches.Select(pick => (JsonNode)new JsonObject
            {
                [nameof(PickedBranch.Path)] = JsonValue.Create(pick.Path),
                [nameof(PickedBranch.Branch)] = JsonValue.Create(pick.Branch),
            })]));

        var runSection = Nested(root, RunOptions.SectionName);
        Set(runSection, nameof(RunOptions.RunsAtOnce), settings.Runs.RunsAtOnce);
    }

    private static void WriteUser(JsonObject root, ToolSettings settings)
    {
        var runSection = Nested(root, RunOptions.SectionName);

        Set(runSection, nameof(RunOptions.SilenceNoteMinutes), settings.Runs.SilenceNoteMinutes);
        Set(runSection, nameof(RunOptions.SilenceStopMinutes), settings.Runs.SilenceStopMinutes);
        Set(runSection, nameof(RunOptions.ReleaseEndedRunsAfterDays), settings.Runs.ReleaseEndedRunsAfterDays);
        Set(runSection, nameof(RunOptions.PrepareLimitMinutes), settings.Runs.PrepareLimitMinutes);
        Set(runSection, nameof(RunOptions.LandLimitMinutes), settings.Runs.LandLimitMinutes);
        Set(runSection, nameof(RunOptions.AfterStepLimitMinutes), settings.Runs.AfterStepLimitMinutes);
        Set(runSection, nameof(RunOptions.StartupSweepLimitMinutes), settings.Runs.StartupSweepLimitMinutes);
        Set(runSection, nameof(RunOptions.CancelWaitSeconds), settings.Runs.CancelWaitSeconds);
        Set(runSection, nameof(RunOptions.CancelRecordLimitMinutes), settings.Runs.CancelRecordLimitMinutes);

        var harnessSection = Nested(root, HarnessOptions.SectionName);
        var compactAt = new JsonObject();

        foreach (var (name, point) in (settings.Harnesses?.CompactAt ?? new Dictionary<string, int>())
                     .Where(pair => pair.Value != 0 && !string.IsNullOrWhiteSpace(pair.Key))
                     .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            compactAt[name.Trim()] = point;
        }

        if (compactAt.Count == 0)
        {
            Remove(harnessSection, nameof(HarnessOptions.CompactAt));

            // The section is kept when it still holds a key this version does not know.
            if (harnessSection.Count == 0)
            {
                Remove(root, HarnessOptions.SectionName);
            }
        }
        else
        {
            Set(harnessSection, nameof(HarnessOptions.CompactAt), compactAt);
        }

        var judgeSection = Nested(root, JudgeOptions.SectionName);
        Set(judgeSection, nameof(JudgeOptions.TimeLimitMinutes), settings.Judge.TimeLimitMinutes);

        var chatSection = Nested(root, ChatOptions.SectionName);

        if (settings.Chat?.Agent is { } agent)
        {
            Set(chatSection, nameof(ChatOptions.Agent), agent);
        }
        else
        {
            Remove(chatSection, nameof(ChatOptions.Agent));
        }

        if (settings.Chat?.Model is { } model)
        {
            Set(chatSection, nameof(ChatOptions.Model), model);
        }
        else
        {
            Remove(chatSection, nameof(ChatOptions.Model));
        }

        if (settings.Chat?.Effort is { } effort)
        {
            Set(chatSection, nameof(ChatOptions.Effort), effort);
        }
        else
        {
            Remove(chatSection, nameof(ChatOptions.Effort));
        }

        // The section is kept when it still holds a key this version does not know.
        if (chatSection.Count == 0)
        {
            Remove(root, ChatOptions.SectionName);
        }
    }

    private static void Held<T>(JsonObject section, string name, T value, T shipped)
    {
        if (EqualityComparer<T>.Default.Equals(value, shipped))
        {
            Remove(section, name);
        }
        else
        {
            Set(section, name, value);
        }
    }

    private async Task WriteAsync(string path, JsonObject json, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(path);

        try
        {
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            // Written beside the real file and moved into place, so a failure halfway through
            // leaves the previous settings intact rather than a truncated file.
            var temporary = path + ".writing";

            await File.WriteAllTextAsync(temporary, json.ToJsonString(Format), cancellationToken);
            File.Move(temporary, path, overwrite: true);

            logger.LogInformation("Settings saved to {Path}.", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsWriteException(path, ex);
        }
    }

    private static ToolSettings Normalise(ToolSettings settings) => new()
    {
        Computer = new ComputerOptions
        {
            Name = string.IsNullOrWhiteSpace(settings.Computer.Name)
                ? Environment.MachineName
                : settings.Computer.Name.Trim(),
            HomeRepositories = [.. settings.Computer.HomeRepositories.Select(path => path.Trim())],
            PickedBranches =
            [
                .. settings.Computer.PickedBranches.Select(pick => new PickedBranch
                {
                    Path = string.IsNullOrWhiteSpace(pick.Path)
                        ? (pick.Path ?? "").Trim()
                        : Path.GetFullPath(pick.Path.Trim()),
                    Branch = (pick.Branch ?? "").Trim(),
                }),
            ],
        },
        Runs = new RunOptions
        {
            RunsAtOnce = settings.Runs.RunsAtOnce,
            SilenceNoteMinutes = settings.Runs.SilenceNoteMinutes,
            SilenceStopMinutes = settings.Runs.SilenceStopMinutes,
            ReleaseEndedRunsAfterDays = settings.Runs.ReleaseEndedRunsAfterDays,
            PrepareLimitMinutes = settings.Runs.PrepareLimitMinutes,
            LandLimitMinutes = settings.Runs.LandLimitMinutes,
            AfterStepLimitMinutes = settings.Runs.AfterStepLimitMinutes,
            StartupSweepLimitMinutes = settings.Runs.StartupSweepLimitMinutes,
            CancelWaitSeconds = settings.Runs.CancelWaitSeconds,
            CancelRecordLimitMinutes = settings.Runs.CancelRecordLimitMinutes,
        },
        Judge = new JudgeOptions
        {
            TimeLimitMinutes = settings.Judge.TimeLimitMinutes,
        },
        Harnesses = new HarnessOptions
        {
            CompactAt = settings.Harnesses?.CompactAt is { } points
                ? points
                    .Where(pair => !string.IsNullOrWhiteSpace(pair.Key))
                    .GroupBy(pair => pair.Key.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => HarnessOptions.Normalise(group.Last().Value),
                        StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
        },
        Chat = new ChatOptions
        {
            Agent = Tidy(settings.Chat?.Agent),
            Model = Tidy(settings.Chat?.Model),
            Effort = Tidy(settings.Chat?.Effort),
        },
    };

    private static string? Tidy(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The points as launches read them, with a hand-edited number brought into range.</summary>
    private static Dictionary<string, int> ReadPoints(Dictionary<string, int>? points)
    {
        var compactAt = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (points is null)
        {
            return compactAt;
        }

        foreach (var (name, point) in points)
        {
            compactAt[name] = HarnessOptions.Normalise(point);
        }

        return compactAt;
    }

    private static JsonObject ReadObject(string path)
    {
        if (!File.Exists(path))
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(path), documentOptions: ParseOptions) as JsonObject
                ?? new JsonObject();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new JsonObject();
        }
    }

    /// <summary>
    /// The user file for a write to build on. <see cref="ReadObject"/> answers an empty object for
    /// a file it cannot parse, and a write over that would drop the person's run profiles.
    /// </summary>
    private JsonObject ReadUserObjectToWrite()
    {
        var path = folder.SettingsFile;

        if (!File.Exists(path))
        {
            return new JsonObject();
        }

        try
        {
            var text = File.ReadAllText(path);

            if (string.IsNullOrWhiteSpace(text))
            {
                return new JsonObject();
            }

            return JsonNode.Parse(text, documentOptions: ParseOptions) as JsonObject
                ?? throw new IOException("It could not be read as a JSON object, so it was left as it is. Fix or remove it.");
        }
        catch (JsonException ex)
        {
            throw new SettingsWriteException(
                path,
                new IOException("It could not be read, so it was left as it is. Fix or remove it.", ex));
        }
        catch (IOException ex)
        {
            throw new SettingsWriteException(path, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new SettingsWriteException(path, ex);
        }
    }

    private static JsonObject Nested(JsonObject root, string name)
    {
        if (Find(root, name) is JsonObject existing)
        {
            return existing;
        }

        root[name] = new JsonObject();

        return (JsonObject)root[name]!;
    }

    private static void Set(JsonObject section, string name, object? value)
    {
        Remove(section, name);

        // Typed, so the node carries its own value rather than an object the serializer has to
        // resolve again on every later write.
        section[name] = value switch
        {
            null => null,
            string text => JsonValue.Create(text),
            int number => JsonValue.Create(number),
            bool flag => JsonValue.Create(flag),
            _ => JsonValue.Create(value.ToString()),
        };
    }

    private static void Set(JsonObject section, string name, JsonNode value)
    {
        Remove(section, name);
        section[name] = value;
    }

    private static void Remove(JsonObject section, string name)
    {
        foreach (var key in section.Select(property => property.Key).ToList())
        {
            if (key.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                section.Remove(key);
            }
        }
    }

    private static JsonNode? Find(JsonObject root, string name)
    {
        foreach (var property in root)
        {
            if (property.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }
}
