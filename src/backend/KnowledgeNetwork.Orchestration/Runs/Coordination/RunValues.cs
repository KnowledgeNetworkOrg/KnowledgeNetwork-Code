using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Profiles;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>One value and where the run took it from.</summary>
public sealed record ResolvedValue<T>(T Value, ValueSource Source);

/// <summary>One role's pick and where it came from.</summary>
public sealed record ResolvedRole(AgentPick Pick, ValueSource Source);

/// <summary>
/// The order a run takes each of its values in: the Run choices, then the person's override, then
/// the profile, then the shipped default profile.
/// </summary>
/// <remarks>
/// A role is one value: a source that names its agent supplies its model and effort too, so a
/// person's model is never paired with a profile's agent. Pure, so a test can check the order with
/// no run.
/// </remarks>
public sealed class RunValues
{
    private readonly FoundProfile _profile;
    private readonly HowARunGoes _overrides;
    private readonly string _personalFile;

    public RunValues(FoundProfile profile, HowARunGoes overrides, string personalFile)
    {
        _profile = profile;
        _overrides = overrides;
        _personalFile = personalFile;
    }

    /// <summary>This run's profile.</summary>
    public ProfileUsed Profile => _profile.Used;

    /// <summary>The person's own values, as their file holds them.</summary>
    public HowARunGoes Overrides => _overrides;

    /// <summary>
    /// A role's value: the Run choices when this run named its agent, else the override, the
    /// profile, or the shipped default. <see cref="ValueSource.Automatic"/> means no source set it.
    /// </summary>
    public ResolvedRole Role(string role, string? agent, string? model, string? effort)
    {
        if (Named(agent) is { } chosen)
        {
            return new ResolvedRole(
                new AgentPick { Agent = chosen, Model = Named(model), Effort = Named(effort) },
                ValueSource.RunChoices);
        }

        foreach (var (source, values) in Sources())
        {
            if (values.PickFor(role) is { } pick && !string.IsNullOrWhiteSpace(pick.Agent))
            {
                return new ResolvedRole(
                    new AgentPick { Agent = pick.Agent.Trim(), Model = pick.Model, Effort = pick.Effort },
                    source);
            }
        }

        return new ResolvedRole(new AgentPick { Agent = "" }, ValueSource.Automatic);
    }

    /// <summary>The review level: this run's pick, else the override, the profile, or the default.</summary>
    public ResolvedValue<string> Level(string? level)
    {
        if (Named(level) is { } chosen)
        {
            return new ResolvedValue<string>(chosen, ValueSource.RunChoices);
        }

        if (Named(_overrides.Level) is { } mine)
        {
            return new ResolvedValue<string>(mine, ValueSource.Override);
        }

        if (Named(_profile.Values.Level) is { } profile)
        {
            return new ResolvedValue<string>(profile, ProfileSource);
        }

        return new ResolvedValue<string>(
            HowARunGoes.ShippedDefault.Level ?? ReviewLevels.DefaultName,
            ValueSource.ShippedProfile);
    }

    /// <summary>One loop limit: the override, the profile, or the shipped default.</summary>
    public ResolvedValue<int> Limit(string key)
    {
        if (LimitIn(_overrides, key) is { } mine)
        {
            return new ResolvedValue<int>(mine, ValueSource.Override);
        }

        if (LimitIn(_profile.Values, key) is { } profile)
        {
            return new ResolvedValue<int>(profile, ProfileSource);
        }

        return new ResolvedValue<int>(
            LimitIn(HowARunGoes.ShippedDefault, key) ?? LoopRules.DefaultLimit,
            ValueSource.ShippedProfile);
    }

    /// <summary>The words a refusal adds, saying where a resolved value came from.</summary>
    public string SourceWords(ValueSource source) => source switch
    {
        ValueSource.RunChoices => " (chosen for this run)",
        ValueSource.Override => $" (from your own setting in {_personalFile})",
        ValueSource.Profile => _profile.Used.Repository is { } repository
            ? $" (from the profile '{_profile.Used.Name}' in {repository} at {_profile.Used.Commit})"
            : $" (from the profile '{_profile.Used.Name}')",
        ValueSource.ShippedProfile => " (from the tool's default profile)",
        _ => "",
    };

    /// <summary>
    /// The shipped default is the profile when it came from no repository, so its values are
    /// recorded as the tool's own rather than as a team profile's.
    /// </summary>
    private ValueSource ProfileSource =>
        _profile.Used.Repository is null ? ValueSource.ShippedProfile : ValueSource.Profile;

    private IEnumerable<(ValueSource Source, HowARunGoes Values)> Sources()
    {
        yield return (ValueSource.Override, _overrides);
        yield return (ProfileSource, _profile.Values);
        yield return (ValueSource.ShippedProfile, HowARunGoes.ShippedDefault);
    }

    private static int? LimitIn(HowARunGoes values, string key) => key switch
    {
        "ReviewRounds" => values.ReviewRounds,
        "CheckFixes" => values.CheckFixes,
        "ConflictRounds" => values.ConflictRounds,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "No such loop limit."),
    };

    private static string? Named(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// The values the Run choices preselect, with where each came from, and a sentence about a role
    /// this computer cannot run rather than a refusal: the person can pick another agent here.
    /// </summary>
    public static async Task<PanelRunValues> ForPanelAsync(
        HowARunGoesFound found,
        IAgentModels models,
        CancellationToken cancellationToken = default)
    {
        var values = new RunValues(found.Profile, found.Overrides, found.PersonalFile ?? "");
        var listed = await models.ListAsync(cancellationToken);
        var warnings = new List<string>();

        var writer = values.Role("Writer", null, null, null);
        var reviewer = values.Role("Reviewer", null, null, null);
        var second = values.Role("SecondReviewer", null, null, null);
        var level = values.Level(null);

        var writing = Serve(writer, listed, values, warnings);

        var reviewing = reviewer.Source == ValueSource.Automatic
            ? AgentAndModelChoice.Chosen(
                AgentAndModelChoice.OtherThan(writing.Agent, listed), null, null, listed)
            : Serve(reviewer, listed, values, warnings);

        var secondReviewing = second.Source == ValueSource.Automatic
            ? AgentAndModelChoice.SecondReviewer(writing, reviewing, listed)
            : Serve(second, listed, values, warnings);

        var knownLevel = ReviewLevels.Named(level.Value)
            ?? throw new ArgumentException(
                $"Unknown review level '{level.Value}'. Known levels: "
                + string.Join(", ", ReviewLevels.All.Select(known => known.Name))
                + "."
                + values.SourceWords(level.Source));

        return new PanelRunValues(
            new PanelRole(writing.Agent, writing.Model, writing.Effort, writer.Source),
            new PanelRole(reviewing.Agent, reviewing.Model, reviewing.Effort, reviewer.Source),
            new PanelRole(secondReviewing.Agent, secondReviewing.Model, secondReviewing.Effort, second.Source),
            knownLevel.Name,
            level.Source,
            found,
            warnings.Count == 0 ? null : string.Join(" ", warnings));
    }

    private static AgentChoice Serve(
        ResolvedRole role,
        IReadOnlyList<AgentEntry> listed,
        RunValues values,
        List<string> warnings)
    {
        try
        {
            return AgentAndModelChoice.Chosen(role.Pick.Agent, role.Pick.Model, role.Pick.Effort, listed);
        }
        catch (ArgumentException ex)
        {
            warnings.Add(ex.Message + values.SourceWords(role.Source));

            return new AgentChoice(role.Pick.Agent, role.Pick.Model, role.Pick.Effort);
        }
    }
}

/// <summary>One role as the Run choices preselect it.</summary>
public sealed record PanelRole(string Agent, string? Model, string? Effort, ValueSource From);

/// <summary>
/// The values the Run choices preselect, each with its source.
/// <paramref name="Warning"/> is a role this computer cannot run, with where it came from; null when
/// all of them can run.
/// </summary>
public sealed record PanelRunValues(
    PanelRole Writer,
    PanelRole Reviewer,
    PanelRole SecondReviewer,
    string Level,
    ValueSource LevelFrom,
    HowARunGoesFound Found,
    string? Warning);
