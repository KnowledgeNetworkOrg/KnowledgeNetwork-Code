using System.Text.Json;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Profiles;

/// <summary>One role's agent, model and effort, taken as one value.</summary>
public sealed record RolePick
{
    public required string Agent { get; init; }

    public string? Model { get; init; }

    public string? Effort { get; init; }

    /// <summary>Whether the judge is turned off by this pick.</summary>
    public bool IsOff => string.Equals(Agent?.Trim(), "off", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// One profile's or one override's values: the four roles, the review level and the three loop
/// limits. Every key is optional; a role with no agent is not set here.
/// </summary>
public sealed record HowARunGoes
{
    public static readonly string[] RoleKeys = ["Writer", "Reviewer", "SecondReviewer", "Judge"];

    public RolePick? Writer { get; init; }

    public RolePick? Reviewer { get; init; }

    public RolePick? SecondReviewer { get; init; }

    public RolePick? Judge { get; init; }

    public string? Level { get; init; }

    public int? ReviewRounds { get; init; }

    public int? CheckFixes { get; init; }

    public int? ConflictRounds { get; init; }

    /// <summary>A profile or override that was not a JSON object, or that was not JSON at all.</summary>
    internal string? ShapeProblem { get; init; }

    /// <summary>Values of the wrong kind, each already a sentence naming its key.</summary>
    internal IReadOnlyList<string> Malformed { get; init; } = [];

    /// <summary>The tool's own behaviour, for a repository that commits no profile of its own.</summary>
    public static HowARunGoes ShippedDefault { get; } = new()
    {
        Writer = new RolePick { Agent = "claude" },
        Judge = new RolePick
        {
            Agent = "opencode",
            Model = "opencode-go/deepseek-v4.1-flash",
        },
        Level = ReviewLevels.DefaultName,
        ReviewRounds = Workflow.DefaultMaxFixes,
        CheckFixes = LoopRules.DefaultLimit,
        ConflictRounds = LoopRules.DefaultLimit,
    };

    /// <summary>The role's pick, or null when this profile does not set that role.</summary>
    public RolePick? PickFor(string role) => role switch
    {
        "Writer" => Writer,
        "Reviewer" => Reviewer,
        "SecondReviewer" => SecondReviewer,
        "Judge" => Judge,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "No such role."),
    };

    /// <summary>
    /// Reads a profile or an override from its JSON text, giving the values and the keys it did
    /// not read. Key names are matched without regard to case.
    /// </summary>
    public static (HowARunGoes Value, IReadOnlyList<string> Unread) Parse(string text)
    {
        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            return (new HowARunGoes { ShapeProblem = $"It is not valid JSON: {ex.Message}" }, []);
        }

        using (document)
        {
            return Parse(document.RootElement);
        }
    }

    /// <summary>Reads a profile or an override from an element already parsed.</summary>
    public static (HowARunGoes Value, IReadOnlyList<string> Unread) Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return (new HowARunGoes { ShapeProblem = "It is not a JSON object." }, []);
        }

        var malformed = new List<string>();
        var unread = new List<string>();
        RolePick? writer = null;
        RolePick? reviewer = null;
        RolePick? secondReviewer = null;
        RolePick? judge = null;
        string? level = null;
        int? reviewRounds = null;
        int? checkFixes = null;
        int? conflictRounds = null;

        foreach (var property in root.EnumerateObject())
        {
            switch (property.Name)
            {
                case var name when Same(name, "Writer"):
                    writer = Role(property, "Writer", malformed, unread);
                    break;
                case var name when Same(name, "Reviewer"):
                    reviewer = Role(property, "Reviewer", malformed, unread);
                    break;
                case var name when Same(name, "SecondReviewer"):
                    secondReviewer = Role(property, "SecondReviewer", malformed, unread);
                    break;
                case var name when Same(name, "Judge"):
                    judge = Role(property, "Judge", malformed, unread);
                    break;
                case var name when Same(name, "Level"):
                    level = Text(property, "Level", malformed);
                    break;
                case var name when Same(name, "ReviewRounds"):
                    reviewRounds = Whole(property, "ReviewRounds", malformed);
                    break;
                case var name when Same(name, "CheckFixes"):
                    checkFixes = Whole(property, "CheckFixes", malformed);
                    break;
                case var name when Same(name, "ConflictRounds"):
                    conflictRounds = Whole(property, "ConflictRounds", malformed);
                    break;
                default:
                    unread.Add(property.Name);
                    break;
            }
        }

        return (
            new HowARunGoes
            {
                Writer = writer,
                Reviewer = reviewer,
                SecondReviewer = secondReviewer,
                Judge = judge,
                Level = level,
                ReviewRounds = reviewRounds,
                CheckFixes = checkFixes,
                ConflictRounds = conflictRounds,
                Malformed = malformed,
            },
            unread);
    }

    /// <summary>
    /// Refuses values this tool cannot run with, each sentence naming the key. The judge keeps its
    /// own rule: an agent the tool does not have, or <c>off</c>, never refuses a run.
    /// </summary>
    /// <param name="knownAgents">The names of the connectors this tool has.</param>
    public void Check(IReadOnlyList<string> knownAgents)
    {
        if (ShapeProblem is { } shape)
        {
            throw new ArgumentException(shape);
        }

        if (Malformed.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", Malformed));
        }

        foreach (var (key, pick) in new[]
                 {
                     ("Writer", Writer),
                     ("Reviewer", Reviewer),
                     ("SecondReviewer", SecondReviewer),
                 })
        {
            if (pick is null || string.IsNullOrWhiteSpace(pick.Agent))
            {
                continue;
            }

            if (pick.IsOff)
            {
                throw new ArgumentException($"Only the judge may be off, so {key} cannot be 'off'.");
            }

            if (!knownAgents.Any(name => string.Equals(name, pick.Agent.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException(
                    $"The agent '{pick.Agent.Trim()}' in {key} is not an agent this tool has. "
                    + $"Known agents: {string.Join(", ", knownAgents)}.");
            }
        }

        if (Level is { Length: > 0 } level && ReviewLevels.Named(level) is null)
        {
            throw new ArgumentException(
                $"The review level '{level}' in Level is not a level this tool knows. Known levels: "
                + string.Join(", ", ReviewLevels.All.Select(known => known.Name))
                + ".");
        }

        if (ReviewRounds is < 1)
        {
            throw new ArgumentException("ReviewRounds must be a whole number of 1 or more.");
        }

        if (CheckFixes is < 1)
        {
            throw new ArgumentException("CheckFixes must be a whole number of 1 or more.");
        }

        if (ConflictRounds is < 1)
        {
            throw new ArgumentException("ConflictRounds must be a whole number of 1 or more.");
        }
    }

    private static RolePick? Role(
        JsonProperty property, string key, List<string> malformed, List<string> unread)
    {
        if (property.Value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.Value.ValueKind != JsonValueKind.Object)
        {
            malformed.Add($"{key} must be an object.");

            return null;
        }

        var agent = TextIn(property.Value, "Agent", key, malformed);
        var model = TextIn(property.Value, "Model", key, malformed);
        var effort = TextIn(property.Value, "Effort", key, malformed);

        foreach (var ignored in property.Value.EnumerateObject()
                     .Select(inner => inner.Name)
                     .Where(name => !Same(name, "Agent") && !Same(name, "Model") && !Same(name, "Effort")))
        {
            unread.Add($"{key}.{ignored}");
        }

        return string.IsNullOrWhiteSpace(agent)
            ? null
            : new RolePick { Agent = agent.Trim(), Model = Blank(model), Effort = Blank(effort) };
    }

    private static string? Text(JsonProperty property, string key, List<string> malformed)
    {
        if (property.Value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.Value.ValueKind != JsonValueKind.String)
        {
            malformed.Add($"{key} must be a string.");

            return null;
        }

        return Blank(property.Value.GetString());
    }

    private static int? Whole(JsonProperty property, string key, List<string> malformed)
    {
        if (property.Value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var number))
        {
            malformed.Add($"{key} must be a whole number.");

            return null;
        }

        return number;
    }

    private static string? TextIn(JsonElement role, string name, string key, List<string> malformed)
    {
        foreach (var property in role.EnumerateObject())
        {
            if (!Same(property.Name, name))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (property.Value.ValueKind != JsonValueKind.String)
            {
                malformed.Add($"{key}.{name} must be a string.");

                return null;
            }

            return property.Value.GetString();
        }

        return null;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool Same(string one, string other) =>
        string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
