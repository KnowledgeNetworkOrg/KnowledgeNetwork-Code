using System.Text.Json;
using System.Text.Json.Serialization;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>Writes the run's findings ledger into the judge's folder, beside the tool's numbers.</summary>
public static class JudgeFindingsFile
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static Task WriteFileAsync(Run run, string folder, CancellationToken cancellationToken = default) =>
        File.WriteAllTextAsync(Path.Combine(folder, "findings.json"), Serialize(run), cancellationToken);

    /// <summary>The order is the order the findings were first raised, which the judge reads as the run's.</summary>
    private static string Serialize(Run run)
    {
        var entries = FindingsLedger.Of(run)
            .Select(finding => new FindingEntry(
                finding.Id,
                finding.Bucket,
                finding.Status,
                finding.What,
                finding.File,
                finding.Line,
                finding.Breaks,
                finding.Failure,
                finding.DuplicateOf,
                StepNaming.Of(run, finding.RaisedBy),
                finding.History.Select(entry => HistoryOf(run, entry)).ToList()))
            .ToList();

        return JsonSerializer.Serialize(entries, JsonOptions);
    }

    private static HistoryEntry HistoryOf(Run run, FindingHistory history)
    {
        var step = StepNaming.Of(run, history.Step);

        return history.Report is { } report
            ? new HistoryEntry("report", step, null, report.Bucket, report.RaisedAgain, report.What, null, false)
            : new HistoryEntry(
                "answer",
                step,
                history.Answer?.Answer,
                null,
                null,
                history.Answer?.Because,
                history.Answer?.DuplicateOf,
                history.Missed);
    }

    private sealed record FindingEntry(
        string Id,
        FindingBucket Bucket,
        FindingStatus Status,
        string What,
        string? File,
        int? Line,
        string? Breaks,
        string? Failure,
        string? DuplicateOf,
        NamedStep? RaisedBy,
        IReadOnlyList<HistoryEntry> History);

    private sealed record HistoryEntry(
        string Kind,
        NamedStep? Step,
        FindingAnswerKind? Answer,
        FindingBucket? Bucket,
        bool? RaisedAgain,
        string? Reason,
        string? DuplicateOf,
        bool Missed);
}
