using System.Text.Json;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>Reads and writes the settings a person can change while the tool is running.</summary>
public interface ISettingsStore
{
    /// <summary>Where the settings file is, whether or not it exists yet. Shown on the settings page.</summary>
    string FilePath { get; }

    /// <summary>
    /// The settings actually in force — the shipped defaults with the user's file layered over
    /// them, which is not the same as the contents of the file.
    /// </summary>
    ToolSettings Read();

    /// <summary>Writes the settings and hands back exactly what was stored, tidied.</summary>
    Task<ToolSettings> SaveAsync(ToolSettings settings, CancellationToken cancellationToken = default);
}

/// <summary>
/// Keeps the settings file, which is also one of the application's configuration sources.
/// </summary>
/// <remarks>
/// Writing the file is how a setting takes effect: the file is registered with
/// <c>reloadOnChange</c>, so the options the rest of the application reads are updated by the
/// same act that persists them. There is no second copy in memory to keep in step.
/// <para>
/// The reload is not instant — the framework watches the file and rebinds shortly after the write
/// lands — so a caller that needs to show the new values immediately should use what it just sent
/// rather than reading back straight away.
/// </para>
/// </remarks>
public sealed class SettingsStore(
    ListedBoards boards,
    IOptionsMonitor<RunOptions> runs,
    IOptionsMonitor<JudgeOptions> judge,
    DataFolder data,
    ILogger<SettingsStore> logger) : ISettingsStore
{
    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
    };

    public string FilePath => data.SettingsFile;

    public ToolSettings Read() => new()
    {
        Boards = boards.All
            .Select(entry => new BoardEntry
            {
                Board = new BoardOptions
                {
                    Owner = entry.Board.Owner,
                    ProjectNumber = entry.Board.ProjectNumber,
                },
                StatusMapping = entry.StatusMapping.Clean(),
            })
            .ToList(),
        Runs = new RunOptions
        {
            RunsAtOnce = runs.CurrentValue.RunsAtOnce,
            SilenceNoteMinutes = runs.CurrentValue.SilenceNoteMinutes,
            SilenceStopMinutes = runs.CurrentValue.SilenceStopMinutes,
            ReviewRounds = runs.CurrentValue.ReviewRounds,
            Level = runs.CurrentValue.Level,
            CheckFixes = runs.CurrentValue.CheckFixes,
            ConflictRounds = runs.CurrentValue.ConflictRounds,
            PrepareLimitMinutes = runs.CurrentValue.PrepareLimitMinutes,
            LandLimitMinutes = runs.CurrentValue.LandLimitMinutes,
            AfterStepLimitMinutes = runs.CurrentValue.AfterStepLimitMinutes,
            StartupSweepLimitMinutes = runs.CurrentValue.StartupSweepLimitMinutes,
            CancelWaitSeconds = runs.CurrentValue.CancelWaitSeconds,
            CancelRecordLimitMinutes = runs.CurrentValue.CancelRecordLimitMinutes,
        },
        Judge = new JudgeOptions
        {
            Agent = judge.CurrentValue.Agent?.Trim(),
            Model = judge.CurrentValue.Model?.Trim(),
            Effort = judge.CurrentValue.Effort?.Trim(),
            TimeLimitMinutes = judge.CurrentValue.TimeLimitMinutes,
        },
    };

    public async Task<ToolSettings> SaveAsync(ToolSettings settings, CancellationToken cancellationToken = default)
    {
        var stored = Normalise(settings);
        var path = FilePath;
        var folder = Path.GetDirectoryName(path);

        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        // Written beside the real file and moved into place, so a failure halfway through leaves
        // the previous settings intact rather than a truncated file the tool cannot start from.
        var temporary = path + ".writing";

        await File.WriteAllTextAsync(
            temporary,
            JsonSerializer.Serialize(stored, Format),
            cancellationToken);

        File.Move(temporary, path, overwrite: true);

        logger.LogInformation("Settings saved to {Path}.", path);

        // Handed back rather than re-read: the configuration reload that makes this the
        // effective value is a file watcher and lands a moment later, so reading now would
        // show the caller what they just replaced.
        return stored;
    }

    private static ToolSettings Normalise(ToolSettings settings) => new()
    {
        Boards = settings.Boards
            .Select(entry => new BoardEntry
            {
                Board = new BoardOptions
                {
                    Owner = entry.Board.Owner.Trim(),
                    ProjectNumber = entry.Board.ProjectNumber,
                },
                StatusMapping = entry.StatusMapping.Clean(),
            })
            .ToList(),
        Runs = new RunOptions
        {
            RunsAtOnce = settings.Runs.RunsAtOnce,
            SilenceNoteMinutes = settings.Runs.SilenceNoteMinutes,
            SilenceStopMinutes = settings.Runs.SilenceStopMinutes,
            ReviewRounds = settings.Runs.ReviewRounds,
            Level = settings.Runs.Level,
            CheckFixes = settings.Runs.CheckFixes,
            ConflictRounds = settings.Runs.ConflictRounds,
            PrepareLimitMinutes = settings.Runs.PrepareLimitMinutes,
            LandLimitMinutes = settings.Runs.LandLimitMinutes,
            AfterStepLimitMinutes = settings.Runs.AfterStepLimitMinutes,
            StartupSweepLimitMinutes = settings.Runs.StartupSweepLimitMinutes,
            CancelWaitSeconds = settings.Runs.CancelWaitSeconds,
            CancelRecordLimitMinutes = settings.Runs.CancelRecordLimitMinutes,
        },
        Judge = new JudgeOptions
        {
            Agent = settings.Judge.Agent?.Trim(),
            Model = settings.Judge.Model?.Trim(),
            Effort = settings.Judge.Effort?.Trim(),
            TimeLimitMinutes = settings.Judge.TimeLimitMinutes,
        },
    };
}
