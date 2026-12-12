using System.Globalization;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;

namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>The one line a card chat starts with, built only from what this computer holds.</summary>
/// <remarks>
/// Nothing is fetched: a run of the card is read from the run list, and a card with none is named
/// by the repository and number in its place key plus the title the page sent.
/// </remarks>
public sealed partial class ChatPlaceLine(IRunCoordinator runs)
{
    [GeneratedRegex(@"[\p{Cc}\u2028\u2029]+")]
    private static partial Regex ControlRuns();

    public string? Build(ChatPlace place, string? pageTitle)
    {
        if (!string.Equals(place.Kind, ChatPlaces.CardKind, StringComparison.Ordinal))
        {
            return null;
        }

        var parts = place.Key.Split('/');

        if (parts.Length != 3
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number <= 0)
        {
            return null;
        }

        var keyRepository = $"{parts[0]}/{parts[1]}";
        var run = runs.All().FirstOrDefault(candidate =>
            string.Equals(candidate.Repository, keyRepository, StringComparison.OrdinalIgnoreCase)
            && candidate.CardNumber == number);

        var title = run is null
            ? Plain(pageTitle)
            : Plain(run.CardTitle) ?? Plain(pageTitle);
        var titleClause = title is null ? "" : $", titled \"{title}\"";
        var repository = run?.Repository ?? keyRepository;
        var tail = run is null
            ? " This computer holds no run for it."
            : $" Its latest run is {run.Id}, which is {run.State.ToString().ToLowerInvariant()}.";

        return $"This chat is about card {repository}#{number}{titleClause}.{tail}";
    }

    private static string? Plain(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var oneLine = ControlRuns().Replace(title, " ").Replace('"', '\'').Trim();

        return oneLine.Length == 0 ? null : oneLine.Shortened();
    }
}
