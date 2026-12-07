using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>One of the person's own run profiles, as the user file holds it.</summary>
public sealed record OwnRunProfile(string Name, HowARunGoes Values, IReadOnlyList<string> Unread);

/// <summary>The person's own run profiles, the one marked as their default, and why none could be read.</summary>
public sealed record OwnRunProfiles(
    string File,
    IReadOnlyList<OwnRunProfile> Profiles,
    string? DefaultName,
    string? Problem)
{
    /// <summary>The default's profile, or null when none is marked or the name matches no profile.</summary>
    public OwnRunProfile? Default => Find(DefaultName);

    public OwnRunProfile? Find(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? null
            : Profiles.FirstOrDefault(profile =>
                string.Equals(profile.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Raised when a profile a person named is not among their own.</summary>
public sealed class RunProfileMissingException(string name)
    : Exception($"You have no run profile named '{name}'.");

/// <summary>Raised when the name a profile is to take is another of their own profiles'.</summary>
public sealed class RunProfileNameTakenException(string name)
    : InvalidOperationException($"You already have a run profile named '{name}'.");

/// <summary>Keeps the person's own run profiles in their user file, which is never committed.</summary>
public interface IRunProfileStore
{
    /// <summary>The profiles and the default as the file holds them now. Never throws for a bad file.</summary>
    OwnRunProfiles Read();

    /// <summary>
    /// Makes the profile, or replaces the values of the one that has the name, keeping every other
    /// key of the file. Throws <see cref="ArgumentException"/> with a sentence for a bad name or a
    /// value the tool cannot run with, or when the file cannot be read.
    /// </summary>
    Task SaveProfileAsync(string name, HowARunGoes values, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives a profile another name. The default follows it, and so does every listed project's
    /// <c>ActiveProfile</c> that names it.
    /// </summary>
    Task RenameAsync(string name, string newName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a profile. The default is cleared when it was this one, and so is every listed
    /// project's <c>ActiveProfile</c> that names it, except where <paramref name="teamHasIt"/> says
    /// that project's team has a profile of the same name.
    /// </summary>
    Task DeleteAsync(
        string name,
        Func<ListedProject, CancellationToken, Task<bool>>? teamHasIt = null,
        CancellationToken cancellationToken = default);

    /// <summary>Marks the default; <c>null</c> clears it.</summary>
    Task SetDefaultAsync(string? name, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads and writes <c>RunProfiles</c> and <c>DefaultRunProfile</c> in the user file.
/// </summary>
/// <remarks>
/// A write is made on the file as it is, so every key this store does not know survives it. A file
/// that cannot be parsed is never written: reading it as empty would wipe it.
/// </remarks>
public sealed class RunProfileStore(
    UserFolder folder,
    IListedProjects projects,
    IAgentHarnessRegistry agents,
    ILogger<RunProfileStore> logger) : IRunProfileStore
{
    public const string ProfilesKey = "RunProfiles";

    public const string DefaultKey = "DefaultRunProfile";

    private const int LongestName = 40;

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
    };

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>The sentence a name is refused with, or null when it can be used.</summary>
    public static string? WhyBadName(string? name)
    {
        var trimmed = name?.Trim() ?? "";

        if (trimmed.Length == 0)
        {
            return "A profile needs a name.";
        }

        if (trimmed.Length > LongestName)
        {
            return $"A profile's name can be {LongestName} characters at most.";
        }

        if (trimmed.Any(character => character is '/' or '\\' || char.IsControl(character)))
        {
            return "A profile's name cannot hold a / or a \\ or a control character.";
        }

        if (trimmed is "." or "..")
        {
            return $"'{trimmed}' cannot be a profile's name; pick another.";
        }

        return string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase)
            ? "'default' is the shipped profile's name; pick another."
            : null;
    }

    public OwnRunProfiles Read()
    {
        var file = folder.SettingsFile;
        var (root, problem) = Load();

        if (root is null)
        {
            return new OwnRunProfiles(file, [], null, problem);
        }

        var profiles = new List<OwnRunProfile>();

        if (Find(root, ProfilesKey) is JsonObject section)
        {
            foreach (var (name, node) in section)
            {
                if (profiles.Any(profile => Same(profile.Name, name)))
                {
                    continue;
                }

                var (values, unread) = HowARunGoes.Parse(node?.ToJsonString() ?? "null");

                profiles.Add(new OwnRunProfile(name, values, unread));
            }
        }

        return new OwnRunProfiles(file, profiles, MarkedIn(root), null);
    }

    public async Task SaveProfileAsync(
        string name,
        HowARunGoes values,
        CancellationToken cancellationToken = default)
    {
        var wanted = name.Trim();

        if (WhyBadName(wanted) is { } why)
        {
            throw new ArgumentException(why);
        }

        values.Check(agents.Names);

        using var held = await UserFileLock.HoldAsync(folder.SettingsFile, cancellationToken);

        var root = Open();
        var section = Section(root);
        var existing = KeyOf(section, wanted);

        section[existing ?? wanted] = ToJson(values);

        await WriteAsync(root, cancellationToken);
    }

    public async Task RenameAsync(
        string name,
        string newName,
        CancellationToken cancellationToken = default)
    {
        var wanted = newName.Trim();

        if (WhyBadName(wanted) is { } why)
        {
            throw new ArgumentException(why);
        }

        using (await UserFileLock.HoldAsync(folder.SettingsFile, cancellationToken))
        {
            var root = Open();
            var section = Section(root);
            var existing = KeyOf(section, name) ?? throw new RunProfileMissingException(name.Trim());

            if (section.Any(property => Same(property.Key, wanted) && !Same(property.Key, existing)))
            {
                throw new RunProfileNameTakenException(wanted);
            }

            // Rebuilt rather than renamed in place, which a JsonObject cannot do, so the profiles
            // keep the order the file gave them. A later profile alike ignoring case was never
            // used, so it goes with the one renamed.
            var rebuilt = new JsonObject();
            var renamed = false;

            foreach (var (key, node) in section)
            {
                if (!Same(key, existing))
                {
                    rebuilt[key] = node?.DeepClone();
                }
                else if (!renamed)
                {
                    rebuilt[wanted] = node?.DeepClone();
                    renamed = true;
                }
            }

            Replace(root, ProfilesKey, rebuilt);

            if (MarkedIn(root) is { } marked && Same(marked, existing))
            {
                Replace(root, DefaultKey, JsonValue.Create(wanted));
            }

            await WriteAsync(root, cancellationToken);
        }

        foreach (var project in projects.All.Where(project => NamesIt(project, name)))
        {
            await projects.SetActiveProfileAsync(project, wanted, cancellationToken);
        }
    }

    public async Task DeleteAsync(
        string name,
        Func<ListedProject, CancellationToken, Task<bool>>? teamHasIt = null,
        CancellationToken cancellationToken = default)
    {
        using (await UserFileLock.HoldAsync(folder.SettingsFile, cancellationToken))
        {
            var root = Open();
            var section = Section(root);

            if (KeyOf(section, name) is null)
            {
                throw new RunProfileMissingException(name.Trim());
            }

            foreach (var key in section.Select(property => property.Key).Where(key => Same(key, name)).ToList())
            {
                section.Remove(key);
            }

            if (MarkedIn(root) is { } marked && Same(marked, name))
            {
                Remove(root, DefaultKey);
            }

            await WriteAsync(root, cancellationToken);
        }

        foreach (var project in projects.All.Where(project => NamesIt(project, name)))
        {
            // The pick then names the team's profile of that name, which is still there.
            if (teamHasIt is not null && await teamHasIt(project, cancellationToken))
            {
                continue;
            }

            await projects.SetActiveProfileAsync(project, null, cancellationToken);
        }
    }

    public async Task SetDefaultAsync(string? name, CancellationToken cancellationToken = default)
    {
        using var held = await UserFileLock.HoldAsync(folder.SettingsFile, cancellationToken);

        var root = Open();

        if (string.IsNullOrWhiteSpace(name))
        {
            Remove(root, DefaultKey);
        }
        else
        {
            var section = Section(root);
            var stored = KeyOf(section, name)
                ?? throw new ArgumentException($"You have no run profile named '{name.Trim()}'.");

            Replace(root, DefaultKey, JsonValue.Create(stored));
        }

        await WriteAsync(root, cancellationToken);
    }

    private static bool NamesIt(ListedProject project, string name) =>
        project.ActiveProfile is { } active && Same(active, name);

    private JsonObject Open()
    {
        var (root, problem) = Load();

        return root ?? throw new ArgumentException(problem);
    }

    private (JsonObject? Root, string? Problem) Load()
    {
        var file = folder.SettingsFile;
        var problem = $"{file} could not be read, so your run profiles cannot be used. Fix or remove it.";

        if (!File.Exists(file))
        {
            return (new JsonObject(), null);
        }

        try
        {
            var text = File.ReadAllText(file);

            if (string.IsNullOrWhiteSpace(text))
            {
                return (new JsonObject(), null);
            }

            if (JsonNode.Parse(text, documentOptions: ParseOptions) is not JsonObject root)
            {
                return (null, problem);
            }

            // A section of another shape cannot be written over without losing what is in it.
            return Find(root, ProfilesKey) is { } and not JsonObject
                ? (null, problem)
                : (root, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return (null, problem);
        }
    }

    private static JsonObject Section(JsonObject root)
    {
        if (Find(root, ProfilesKey) is JsonObject existing)
        {
            return existing;
        }

        var created = new JsonObject();

        Replace(root, ProfilesKey, created);

        return created;
    }

    private static JsonObject ToJson(HowARunGoes values)
    {
        var json = new JsonObject();

        foreach (var role in HowARunGoes.RoleKeys)
        {
            if (values.PickFor(role) is not { } pick || string.IsNullOrWhiteSpace(pick.Agent))
            {
                continue;
            }

            var written = new JsonObject { ["Agent"] = pick.Agent.Trim() };

            if (Blank(pick.Model) is { } model)
            {
                written["Model"] = model;
            }

            if (Blank(pick.Effort) is { } effort)
            {
                written["Effort"] = effort;
            }

            json[role] = written;
        }

        if (Blank(values.Level) is { } level)
        {
            json["Level"] = level;
        }

        if (values.ReviewRounds is { } reviewRounds)
        {
            json["ReviewRounds"] = reviewRounds;
        }

        if (values.CheckFixes is { } checkFixes)
        {
            json["CheckFixes"] = checkFixes;
        }

        if (values.ConflictRounds is { } conflictRounds)
        {
            json["ConflictRounds"] = conflictRounds;
        }

        return json;
    }

    private async Task WriteAsync(JsonObject root, CancellationToken cancellationToken)
    {
        var path = folder.SettingsFile;
        var directory = Path.GetDirectoryName(path);

        try
        {
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Written beside the real file and moved into place, so a failure halfway through
            // leaves the previous settings intact rather than a truncated file.
            var temporary = path + ".writing";

            await File.WriteAllTextAsync(temporary, root.ToJsonString(Format), cancellationToken);
            File.Move(temporary, path, overwrite: true);

            logger.LogInformation("Run profiles saved to {Path}.", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsWriteException(path, ex);
        }
    }

    private static string? KeyOf(JsonObject section, string name)
    {
        foreach (var property in section)
        {
            if (Same(property.Key, name))
            {
                return property.Key;
            }
        }

        return null;
    }

    private static string? MarkedIn(JsonObject root) =>
        Find(root, DefaultKey) is JsonValue value
        && value.TryGetValue<string>(out var text)
        && !string.IsNullOrWhiteSpace(text)
            ? text.Trim()
            : null;

    // Kept where the file had it, in the spelling it used.
    private static void Replace(JsonObject root, string key, JsonNode value) =>
        root[KeyOf(root, key) ?? key] = value;

    private static void Remove(JsonObject root, string key)
    {
        foreach (var existing in root.Select(property => property.Key).Where(one => Same(one, key)).ToList())
        {
            root.Remove(existing);
        }
    }

    private static JsonNode? Find(JsonObject root, string key)
    {
        foreach (var property in root)
        {
            if (Same(property.Key, key))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool Same(string one, string other) =>
        string.Equals(one.Trim(), other.Trim(), StringComparison.OrdinalIgnoreCase);
}
