using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>
/// Moves the level, the loop limits and the judge's pick out of the user file and into each listed
/// project's personal file, once.
/// </summary>
/// <remarks>
/// A value is removed from the user file only once it has been written, or was already set, in at
/// least one project. Its absence there is what marks the move done, so a start with no project to
/// write to leaves the values and tries again next time.
/// </remarks>
public sealed class HowARunGoesMove(
    IListedProjects projects,
    UserFolder folder,
    ILogger<HowARunGoesMove> logger)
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

    private static readonly string[] Limits = ["ReviewRounds", "CheckFixes", "ConflictRounds"];

    public void RunOnce()
    {
        var user = Read(folder.SettingsFile);

        if (user is null)
        {
            return;
        }

        var shipped = HowARunGoes.ShippedDefault;
        var runs = Section(user, RunOptions.SectionName);
        var judge = Section(user, JudgeOptions.SectionName);

        var values = new List<MovedValue>();

        if (runs is not null)
        {
            if (Value(runs, "Level") is { } level)
            {
                values.Add(new MovedValue("Level", level, SameText(level, shipped.Level), RunOptions.SectionName));
            }

            foreach (var key in Limits)
            {
                if (Value(runs, key) is { } limit)
                {
                    values.Add(new MovedValue(key, limit, Same(limit, ShippedLimit(shipped, key)), RunOptions.SectionName));
                }
            }
        }

        if (judge is not null && JudgeNamed(judge))
        {
            values.Add(new MovedValue("Judge", JudgeNode(judge, shipped), JudgeIsDefault(judge, shipped), JudgeOptions.SectionName));
        }

        if (values.Count == 0)
        {
            return;
        }

        var holder = false;

        foreach (var project in projects.All)
        {
            if (!Directory.Exists(project.Path))
            {
                logger.LogInformation(
                    "{Path} is missing, so today's values cannot be moved into its personal file.",
                    project.Path);

                continue;
            }

            if (!IsCheckout(project.Path))
            {
                logger.LogInformation(
                    "{Path} is not a git checkout, so today's values cannot be moved into its personal file.",
                    project.Path);

                continue;
            }

            var personal = Read(project.PersonalFile);

            if (personal is null)
            {
                logger.LogWarning(
                    "{Path} could not be read, so today's values cannot be moved into it.",
                    project.PersonalFile);

                continue;
            }

            var overrides = Nested(personal, "Overrides");
            var changed = false;

            foreach (var value in values)
            {
                if (AlreadySet(overrides, value))
                {
                    holder = true;

                    continue;
                }

                if (value.IsShippedDefault)
                {
                    holder = true;

                    continue;
                }

                Write(overrides, value);
                holder = true;
                changed = true;
            }

            if (changed)
            {
                Save(project.PersonalFile, personal);
            }
        }

        if (!holder)
        {
            logger.LogInformation("No project could take today's values, so they stay in the user file.");

            return;
        }

        foreach (var value in values)
        {
            var section = Section(user, value.Section);

            if (section is null)
            {
                continue;
            }

            foreach (var key in value.Key == "Judge" ? new[] { "Agent", "Model", "Effort" } : [value.Key])
            {
                Remove(section, key);
            }
        }

        Save(folder.SettingsFile, user);
    }

    private static JsonNode JudgeNode(JsonObject judge, HowARunGoes shipped)
    {
        // A hand-edited section may name only one of the three; the rest are what the options
        // bound before this card, so the judge still moves whole.
        var agent = Text(judge, "Agent") ?? shipped.Judge?.Agent ?? "";
        var model = Text(judge, "Model") ?? shipped.Judge?.Model ?? "";
        var effort = Text(judge, "Effort") ?? shipped.Judge?.Effort ?? "";

        return new JsonObject
        {
            ["Agent"] = string.Equals(agent.Trim(), "off", StringComparison.OrdinalIgnoreCase) || agent.Length == 0
                ? "off"
                : agent.Trim(),
            ["Model"] = model.Trim(),
            ["Effort"] = effort.Trim(),
        };
    }

    private static bool JudgeNamed(JsonObject judge) =>
        Find(judge, "Agent") is not null
        || Find(judge, "Model") is not null
        || Find(judge, "Effort") is not null;

    private static bool JudgeIsDefault(JsonObject judge, HowARunGoes shipped)
    {
        var agent = (Text(judge, "Agent") ?? shipped.Judge?.Agent ?? "").Trim();
        var model = (Text(judge, "Model") ?? shipped.Judge?.Model ?? "").Trim();
        var effort = (Text(judge, "Effort") ?? shipped.Judge?.Effort ?? "").Trim();

        return string.Equals(agent, shipped.Judge?.Agent, StringComparison.Ordinal)
            && string.Equals(model, shipped.Judge?.Model ?? "", StringComparison.Ordinal)
            && string.Equals(effort, shipped.Judge?.Effort ?? "", StringComparison.Ordinal);
    }

    private static bool AlreadySet(JsonObject overrides, MovedValue value) =>
        Find(overrides, value.Key) is not null;

    private static void Write(JsonObject overrides, MovedValue value) =>
        Set(overrides, value.Key, value.Value.DeepClone()!);

    private static bool SameText(JsonNode node, string? text) =>
        node is JsonValue value
        && value.TryGetValue<string>(out var found)
        && string.Equals(found, text, StringComparison.Ordinal);

    private static int ShippedLimit(HowARunGoes shipped, string key) => key switch
    {
        "ReviewRounds" => shipped.ReviewRounds ?? Workflow.DefaultMaxFixes,
        "CheckFixes" => shipped.CheckFixes ?? LoopRules.DefaultLimit,
        _ => shipped.ConflictRounds ?? LoopRules.DefaultLimit,
    };

    private static bool Same(JsonNode node, int number) =>
        node is JsonValue value
        && ((value.TryGetValue<int>(out var found) && found == number)
            || (value.TryGetValue<string>(out var text) && int.TryParse(text, out found) && found == number));

    private static JsonNode? Value(JsonObject section, string key) => Find(section, key);

    private static JsonObject? Read(string file)
    {
        if (!File.Exists(file))
        {
            return file.EndsWith("settings.local.json", StringComparison.OrdinalIgnoreCase)
                ? new JsonObject()
                : null;
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(file), documentOptions: ParseOptions) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static void Save(string file, JsonObject json)
    {
        var folder = Path.GetDirectoryName(file);

        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var temporary = file + ".writing";

        File.WriteAllText(temporary, json.ToJsonString(Format));
        File.Move(temporary, file, overwrite: true);
    }

    private static bool IsCheckout(string path)
    {
        var git = Path.Combine(path, ".git");

        return Directory.Exists(git) || File.Exists(git);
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

    private static string? Text(JsonObject section, string name) =>
        Find(section, name) is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private sealed record MovedValue(string Key, JsonNode Value, bool IsShippedDefault, string Section);
}
