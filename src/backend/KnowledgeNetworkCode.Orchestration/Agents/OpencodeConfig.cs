using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// The opencode configuration this tool runs opencode under, handed over as text.
/// </summary>
/// <remarks>
/// opencode turns a run into this project's central rule through a permission ruleset carried by an
/// agent, not through a CLI flag the way Claude Code takes <c>--disallowedTools</c>. So the harness
/// defines that agent and hands it over in <c>OPENCODE_CONFIG_CONTENT</c>.
/// <para>
/// That variable, rather than a config file somewhere, for two reasons. opencode layers its configs
/// and applies this one after the others — after any config the repository being worked on carries
/// — so a repository cannot redefine the agent and loosen the rule. And nothing is written into the
/// working copy, where a stray file would be swept into the next commit.
/// </para>
/// <para>
/// The person's global configuration folder does not load underneath: a run points opencode at a
/// configuration home of the tool's own. Only their provider settings are copied in, so the model
/// providers they set up (a local model server, say) stay reachable and nothing else from that
/// folder, an MCP server included, loads (ADR-010 §6). opencode's other personal sources, a
/// <c>.opencode</c> folder in the home folder and a file named by <c>OPENCODE_CONFIG</c>, are not
/// kept out.
/// </para>
/// <para>
/// opencode's default permissions are permissive, so the deny list is what makes the rule hold —
/// everything else is allowed on purpose, because the agent needs its file tools and a shell to
/// build and test. opencode checks each command of a chain on its own, so <c>cd x &amp;&amp; git
/// status</c> is refused too; that was confirmed against opencode 1.18.31 on 2026-09-18 and
/// against 2.1.4 on 2026-10-27.
/// </para>
/// <para>
/// The skills are denied too. opencode 2 reads the person's skills from the <c>.agents</c> folder
/// in their home folder and has no switch to turn that off, so the agent may use none (ADR-010 §6).
/// The skills of Claude Code are kept out by <c>OPENCODE_DISABLE_CLAUDE_CODE_SKILLS</c>.
/// </para>
/// </remarks>
public static class OpencodeConfig
{
    /// <summary>The environment variable opencode reads the configuration from.</summary>
    public const string Variable = "OPENCODE_CONFIG_CONTENT";

    /// <summary>
    /// The configuration files a person's own opencode settings may live in, lowest precedence
    /// first, as opencode reads them.
    /// </summary>
    private static readonly string[] Files = ["config.json", "opencode.json", "opencode.jsonc"];

    /// <summary>The parts of a person's opencode configuration a run keeps.</summary>
    private static readonly string[] ProviderKeys =
        ["provider", "providers", "enabled_providers", "disabled_providers"];

    /// <summary>
    /// The settings a run keeps from the person's own opencode configuration: the model providers
    /// they set up.
    /// </summary>
    /// <remarks>
    /// A run points opencode at a configuration home of the tool's own, which would otherwise hide
    /// the person's providers and fail every run whose model comes from one they set up. Only the
    /// provider keys are copied; everything else of theirs stays out (ADR-010 §6). A file
    /// that cannot be read or does not parse is skipped rather than failing the run.
    /// </remarks>
    public static JsonObject PersonalProviders(string folder, ILogger? logger = null)
    {
        var providers = new JsonObject();

        foreach (var name in Files)
        {
            var path = Path.Combine(folder, name);

            if (!File.Exists(path))
            {
                continue;
            }

            JsonObject? parsed;

            try
            {
                parsed = JsonNode.Parse(
                    File.ReadAllText(path),
                    documentOptions: new JsonDocumentOptions
                    {
                        CommentHandling = JsonCommentHandling.Skip,
                        AllowTrailingCommas = true,
                    }) as JsonObject;
            }
            catch (JsonException ex)
            {
                logger?.LogWarning(ex, "Ignoring {Path}: it does not parse as opencode configuration.", path);

                continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger?.LogWarning(ex, "Ignoring {Path}: it could not be read.", path);

                continue;
            }

            if (parsed is null)
            {
                continue;
            }

            foreach (var key in ProviderKeys)
            {
                if (parsed.TryGetPropertyValue(key, out var value))
                {
                    providers[key] = value?.DeepClone();
                }
            }
        }

        return providers;
    }

    /// <summary>
    /// The configuration defining <paramref name="agentName"/> with the given model, and this
    /// step's buttons when it has any.
    /// </summary>
    public static string Content(
        string agentName,
        string model,
        JsonObject personal,
        string? buttonsAddress = null,
        int compactAt = 0,
        ILogger? logger = null)
    {
        var config = new JsonObject
        {
            ["$schema"] = "https://opencode.ai/config.json",
            ["agent"] = new JsonObject
            {
                [agentName] = new JsonObject
                {
                    ["model"] = model,
                    ["permission"] = new JsonObject
                    {
                        // opencode lets the last matching rule win, so the catch-all comes first.
                        ["bash"] = new JsonObject
                        {
                            ["*"] = "allow",
                            ["git *"] = "deny",
                            ["gh *"] = "deny",
                            ["docker *"] = "deny",
                        },
                        ["question"] = "deny",
                        ["skill"] = new JsonObject { ["*"] = "deny" },
                    },
                },
            },
        };

        if (buttonsAddress is { Length: > 0 })
        {
            config["mcp"] = new JsonObject
            {
                ["kncode"] = new JsonObject
                {
                    ["type"] = "remote",
                    ["url"] = buttonsAddress,
                    ["enabled"] = true,
                },
            };
        }

        foreach (var (key, value) in personal)
        {
            config[key] = value?.DeepClone();
        }

        if (compactAt > 0 && ApplyCompaction(config, model, compactAt, logger))
        {
            var compaction = config["compaction"] as JsonObject ?? new JsonObject();
            compaction["auto"] = true;
            config["compaction"] = compaction;
        }

        return config.ToJsonString();
    }

    /// <summary>
    /// The configuration a chat runs opencode under: one remote server of the tool's own, and
    /// nothing else a tool could reach.
    /// </summary>
    public static string ChatContent(string address, string secret, JsonObject personal)
    {
        var config = new JsonObject
        {
            ["$schema"] = "https://opencode.ai/config.json",
            ["mcp"] = new JsonObject
            {
                ["servers"] = new JsonObject
                {
                    [ChatTurn.ServerName] = new JsonObject
                    {
                        ["type"] = "remote",
                        ["url"] = address,
                        ["headers"] = new JsonObject
                        {
                            ["Authorization"] = $"Bearer {secret}",
                        },
                    },
                },
            },
            ["permissions"] = new JsonArray
            {
                // The last matching rule wins, so the catch-all deny comes first.
                Rule("*", "*", "deny"),
                Rule("execute", "*", "allow"),
                Rule($"{ChatTurn.ServerName}*", "*", "allow"),
            },
        };

        foreach (var (key, value) in personal)
        {
            config[key] = value?.DeepClone();
        }

        return config.ToJsonString();
    }

    private static JsonObject Rule(string action, string resource, string effect) =>
        new()
        {
            ["action"] = action,
            ["resource"] = resource,
            ["effect"] = effect,
        };

    /// <summary>
    /// Sets the model's context to the chosen point, so opencode compacts there. The person's
    /// provider and model settings stay; only <c>limit.context</c> changes. Says whether a
    /// provider map defined the model, so the limit was written.
    /// </summary>
    private static bool ApplyCompaction(
        JsonObject config,
        string model,
        int compactAt,
        ILogger? logger)
    {
        var slash = model.IndexOf('/');

        // opencode's catalog names a model as provider/model; without that there is no model entry
        // to change, so the agent keeps its own point rather than failing the launch.
        if (slash <= 0 || slash == model.Length - 1)
        {
            logger?.LogWarning(
                "The compaction point {Point} was not applied because the model {Model} is not in provider/model form.",
                compactAt, model);

            return false;
        }

        var providerName = model[..slash];
        var modelName = model[(slash + 1)..];
        var variant = modelName.IndexOf('#');

        if (variant >= 0)
        {
            modelName = modelName[..variant];
        }

        if (modelName.Length == 0)
        {
            logger?.LogWarning(
                "The compaction point {Point} was not applied because the model {Model} has no model name after its provider.",
                compactAt, model);

            return false;
        }

        // A bare entry under the new key would shadow a provider the person defined under the old
        // one, dropping its package and options. Write into each map that already defines this
        // provider, and only create a new entry when neither does.
        var inProviders = AddLimit(config["providers"] as JsonObject, providerName, modelName, compactAt);
        var inProvider = AddLimit(config["provider"] as JsonObject, providerName, modelName, compactAt);

        if (inProviders || inProvider)
        {
            return true;
        }

        var providers = config["providers"] as JsonObject ?? new JsonObject();
        var provider = new JsonObject();
        SetLimit(provider, modelName, compactAt);
        providers[providerName] = provider;
        config["providers"] = providers;
        return true;
    }

    /// <summary>Adds the limit to a provider that already exists, and says whether it did.</summary>
    private static bool AddLimit(JsonObject? providers, string providerName, string modelName, int compactAt)
    {
        if (providers is null || providers[providerName] is not JsonObject provider)
        {
            return false;
        }

        SetLimit(provider, modelName, compactAt);
        return true;
    }

    private static void SetLimit(JsonObject provider, string modelName, int compactAt)
    {
        var models = provider["models"] as JsonObject ?? new JsonObject();
        var entry = models[modelName] as JsonObject ?? new JsonObject();
        var limit = entry["limit"] as JsonObject ?? new JsonObject();

        limit["context"] = compactAt;
        entry["limit"] = limit;
        models[modelName] = entry;
        provider["models"] = models;
    }
}
