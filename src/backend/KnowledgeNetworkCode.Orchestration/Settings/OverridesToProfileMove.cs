using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>
/// Turns the <c>Overrides</c> in each listed project's personal file into the person's own run
/// profiles, once.
/// </summary>
/// <remarks>
/// The user file is written before any personal file, and a personal file is done when its
/// <c>Overrides</c> key is gone, so an interrupted move repeats and never loses a value.
/// </remarks>
public sealed class OverridesToProfileMove(
    IListedProjects projects,
    UserFolder folder,
    ILogger<OverridesToProfileMove> logger)
{
    private const string OverridesKey = "Overrides";

    private const string ActiveKey = "ActiveProfile";

    private const string SharedName = "My settings";

    private const int LongestName = 40;

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
    };

    private static readonly string[] KnownKeys =
    [
        .. HowARunGoes.RoleKeys,
        "Level",
        "ReviewRounds",
        "CheckFixes",
        "ConflictRounds",
    ];

    public async Task RunOnceAsync(CancellationToken cancellationToken = default)
    {
        var moving = new List<Moving>();

        foreach (var project in projects.All)
        {
            if (Scan(project) is { } found)
            {
                moving.Add(found);
            }
        }

        if (moving.Count == 0)
        {
            return;
        }

        using var held = await UserFileLock.HoldAsync(folder.SettingsFile, cancellationToken);

        var user = ReadUser();

        if (user is null)
        {
            logger.LogWarning(
                "{Path} could not be read, so the overrides in the projects' personal files cannot be moved into run profiles.",
                folder.SettingsFile);

            return;
        }

        if (Find(user, RunProfileStore.ProfilesKey) is { } and not JsonObject)
        {
            logger.LogWarning(
                "{Path} holds RunProfiles that is not an object, so the overrides cannot be moved into run profiles.",
                folder.SettingsFile);

            return;
        }

        var existing = Find(user, RunProfileStore.ProfilesKey) as JsonObject;
        var section = existing ?? new JsonObject();
        var names = section
            .Select(property => new Taken(property.Key, Canonical(property.Value)))
            .ToList();

        var made = new List<(string Name, JsonObject Values)>();
        var groups = moving
            .Where(one => one.Built is not null)
            .GroupBy(one => Canonical(one.Built))
            .ToList();

        foreach (var group in groups)
        {
            var members = group.ToList();
            // Any profile with these values is reused, whatever it is called: a move interrupted
            // after one of two projects sharing them is done now sees a group of one, which would
            // otherwise be named after its repository.
            var name = names.FirstOrDefault(taken => taken.Values == group.Key)?.Name
                ?? await NameAsync(members, names, cancellationToken);

            if (!names.Any(taken => Same(taken.Name, name)))
            {
                names.Add(new Taken(name, group.Key));
                made.Add((name, members[0].Built!));
            }

            foreach (var member in members)
            {
                member.ProfileName = name;
            }
        }

        var used = groups
            .SelectMany(group => group)
            .Select(one => one.ProfileName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var marked = Find(user, RunProfileStore.DefaultKey) is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : null;

        // A default the person already has stays the default, and a pick of a team profile would
        // outrank a new one, so a lone profile is made the default and no project is pinned to it.
        var becomesDefault = used.Count == 1
            && (string.IsNullOrWhiteSpace(marked) || Same(marked, used[0]));

        if (made.Count > 0 || (becomesDefault && string.IsNullOrWhiteSpace(marked)))
        {
            foreach (var (name, values) in made)
            {
                section[name] = values.DeepClone();
            }

            if (existing is null)
            {
                Replace(user, RunProfileStore.ProfilesKey, section);
            }

            if (becomesDefault && string.IsNullOrWhiteSpace(marked))
            {
                Replace(user, RunProfileStore.DefaultKey, JsonValue.Create(used[0]));
            }

            await SaveAsync(folder.SettingsFile, user, cancellationToken);
        }

        foreach (var one in moving)
        {
            Remove(one.Personal, OverridesKey);

            if (one.ProfileName is { } profile)
            {
                Remove(one.Personal, ActiveKey);

                if (!becomesDefault)
                {
                    one.Personal[ActiveKey] = profile;
                }
            }

            await SaveAsync(one.Project.PersonalFile, one.Personal, cancellationToken);
        }
    }

    private Moving? Scan(ListedProject project)
    {
        if (!Directory.Exists(project.Path))
        {
            logger.LogInformation(
                "{Path} is missing, so the overrides in its personal file cannot be moved into a run profile.",
                project.Path);

            return null;
        }

        if (!IsCheckout(project.Path))
        {
            logger.LogInformation(
                "{Path} is not a git checkout, so the overrides in its personal file cannot be moved into a run profile.",
                project.Path);

            return null;
        }

        if (!File.Exists(project.PersonalFile))
        {
            return null;
        }

        var personal = ReadObject(project.PersonalFile);

        if (personal is null)
        {
            logger.LogWarning(
                "{Path} could not be read, so its overrides cannot be moved into a run profile.",
                project.PersonalFile);

            return null;
        }

        if (KeyOf(personal, OverridesKey) is not { } key)
        {
            return null;
        }

        if (personal[key] is not null and not JsonObject)
        {
            logger.LogWarning(
                "{Path} holds Overrides that is not an object, so it is left as it is.",
                project.PersonalFile);

            return null;
        }

        var built = personal[key] is JsonObject overrides ? Build(project, overrides) : null;

        return new Moving(project, personal, built);
    }

    private JsonObject? Build(ListedProject project, JsonObject overrides)
    {
        var layered = new JsonObject();

        foreach (var property in overrides)
        {
            if (KnownKeys.FirstOrDefault(known => Same(known, property.Key)) is not { } key
                || !Sets(key, property.Value))
            {
                continue;
            }

            layered[key] = property.Value?.DeepClone();
        }

        if (layered.Count == 0)
        {
            return null;
        }

        var built = Committed(project) ?? new JsonObject();

        foreach (var (key, value) in layered)
        {
            Remove(built, key);
            built[key] = value?.DeepClone();
        }

        return built;
    }

    // A value that leaves a role's agent blank, or leaves the key null, set nothing before, so the
    // profile below it still decided.
    private static bool Sets(string key, JsonNode? value)
    {
        if (value is null)
        {
            return false;
        }

        if (!HowARunGoes.RoleKeys.Contains(key) || value is not JsonObject role)
        {
            return true;
        }

        return Find(role, "Agent") switch
        {
            null => false,
            JsonValue agent when agent.TryGetValue<string>(out var text) => !string.IsNullOrWhiteSpace(text),
            _ => true,
        };
    }

    private JsonObject? Committed(ListedProject project)
    {
        var named = new[] { project.ActiveProfile, project.DefaultProfile }
            .Select(name => name?.Trim())
            .FirstOrDefault(name => !string.IsNullOrEmpty(name));

        // The shipped profile fills any gap at run time, so a project that names it lacks no copy.
        if (named is not null && Same(named, "default"))
        {
            named = null;
        }

        foreach (var name in new[] { project.ActiveProfile, project.DefaultProfile, "default" })
        {
            var file = CopyOf(project, name);

            if (file is null || !File.Exists(file))
            {
                continue;
            }

            if (ReadObject(file) is { } copy)
            {
                if (named is not null && !Same(named, name!))
                {
                    WarnMissing(project, named);
                }

                return copy;
            }
        }

        if (named is not null)
        {
            WarnMissing(project, named);
        }

        return null;
    }

    private void WarnMissing(ListedProject project, string name) =>
        logger.LogWarning(
            "The profile {Profile} that {Path} uses has no copy in its checkout, so the run profile made from its overrides lacks that profile's values.",
            name,
            project.Path);

    private static string? CopyOf(ListedProject project, string? name)
    {
        var trimmed = name?.Trim();

        // The name becomes a folder under the checkout, so only a folder name a profile can have is used.
        return string.IsNullOrEmpty(trimmed)
            || !trimmed.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-')
                ? null
                : Path.Combine(project.Path, ".kncode", "profiles", trimmed, "profile.json");
    }

    private async Task<string> NameAsync(
        List<Moving> members,
        List<Taken> names,
        CancellationToken cancellationToken)
    {
        var baseName = members.Count > 1
            ? SharedName
            : await NamedAfterAsync(members[0].Project, cancellationToken);
        var candidate = baseName;

        for (var number = 2; ; number++)
        {
            if (RunProfileStore.WhyBadName(candidate) is null
                && !names.Any(one => Same(one.Name, candidate)))
            {
                return candidate;
            }

            var suffix = $" {number}";

            candidate = Cut(baseName, LongestName - suffix.Length) + suffix;
        }
    }

    private async Task<string> NamedAfterAsync(ListedProject project, CancellationToken cancellationToken)
    {
        var repository = (await projects.RepositoryAsync(project, cancellationToken)).Repository;
        var named = repository is null
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(project.Path))
            : repository[(repository.LastIndexOf('/') + 1)..];

        var clean = new StringBuilder();

        foreach (var character in named.Trim())
        {
            clean.Append(character is '/' or '\\' || char.IsControl(character) ? '-' : character);
        }

        var cut = Cut(clean.ToString(), LongestName);

        return cut is "" or "." or ".." ? SharedName : cut;
    }

    private static string Cut(string name, int length) =>
        name.Length <= length ? name : name[..length].TrimEnd();

    // The same values written in any order or case of key read as the same profile.
    private static string Canonical(JsonNode? node) => node switch
    {
        JsonObject one => "{"
            + string.Join(
                ",",
                one.OrderBy(property => property.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(property => $"{KnownName(property.Key).ToLowerInvariant()}:{Canonical(property.Value)}"))
            + "}",
        JsonArray many => "[" + string.Join(",", many.Select(Canonical)) + "]",
        null => "null",
        _ => node.ToJsonString(),
    };

    private static string KnownName(string key) =>
        KnownKeys.FirstOrDefault(known => Same(known, key)) ?? key;

    private JsonObject? ReadUser()
    {
        if (!File.Exists(folder.SettingsFile))
        {
            return new JsonObject();
        }

        return ReadObject(folder.SettingsFile);
    }

    private static JsonObject? ReadObject(string file)
    {
        try
        {
            var text = File.ReadAllText(file);

            return string.IsNullOrWhiteSpace(text)
                ? new JsonObject()
                : JsonNode.Parse(text, documentOptions: ParseOptions) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static async Task SaveAsync(string file, JsonObject json, CancellationToken cancellationToken)
    {
        try
        {
            var directory = Path.GetDirectoryName(file);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = file + ".writing";

            await File.WriteAllTextAsync(temporary, json.ToJsonString(Format), cancellationToken);
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsWriteException(file, ex);
        }
    }

    private static bool IsCheckout(string path)
    {
        var git = Path.Combine(path, ".git");

        return Directory.Exists(git) || File.Exists(git);
    }

    private static string? KeyOf(JsonObject root, string name) =>
        root.Select(property => property.Key).FirstOrDefault(key => Same(key, name));

    private static JsonNode? Find(JsonObject root, string name) =>
        KeyOf(root, name) is { } key ? root[key] : null;

    private static void Replace(JsonObject root, string name, JsonNode value) =>
        root[KeyOf(root, name) ?? name] = value;

    private static void Remove(JsonObject root, string name)
    {
        foreach (var key in root.Select(property => property.Key).Where(key => Same(key, name)).ToList())
        {
            root.Remove(key);
        }
    }

    private static bool Same(string one, string other) =>
        string.Equals(one.Trim(), other.Trim(), StringComparison.OrdinalIgnoreCase);

    private sealed record Taken(string Name, string Values);

    private sealed class Moving(ListedProject project, JsonObject personal, JsonObject? built)
    {
        public ListedProject Project { get; } = project;

        public JsonObject Personal { get; } = personal;

        /// <summary>The profile the overrides make, or null when they set nothing.</summary>
        public JsonObject? Built { get; } = built;

        public string? ProfileName { get; set; }
    }
}
