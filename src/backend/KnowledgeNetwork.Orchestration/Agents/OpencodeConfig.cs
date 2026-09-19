using System.Text.Json;

namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// The opencode configuration this tool runs opencode under, handed over as text.
/// </summary>
/// <remarks>
/// opencode turns a run into this project's central rule through a permission ruleset carried by an
/// agent, not through a CLI flag the way Claude Code takes <c>--disallowedTools</c>. So the harness
/// defines that agent and hands it over in <c>OPENCODE_CONFIG_CONTENT</c>.
/// <para>
/// That variable, rather than a config file somewhere, for two reasons. opencode layers its configs
/// and applies this one after the others — after the person's own and after any config the
/// repository being worked on carries — so a repository cannot redefine the agent and loosen the
/// rule. And the person's own config still loads underneath, so the model providers they set up
/// (a local model server, say) stay reachable; pointing opencode at a config folder of this tool's
/// own hid them. Nothing is written into the working copy either, where a stray file would be swept
/// into the next commit.
/// </para>
/// <para>
/// opencode's default permissions are permissive, so the deny list is what makes the rule hold —
/// everything else is allowed on purpose, because the agent needs its file tools and a shell to
/// build and test. opencode checks each command of a chain on its own, so <c>cd x &amp;&amp; git
/// status</c> is refused too; that was confirmed against opencode 1.18.31 on 2026-09-18.
/// </para>
/// </remarks>
public static class OpencodeConfig
{
    /// <summary>The environment variable opencode reads the configuration from.</summary>
    public const string Variable = "OPENCODE_CONFIG_CONTENT";

    /// <summary>The configuration defining <paramref name="agentName"/> with the given model.</summary>
    public static string Content(string agentName, string model)
    {
        var config = new Dictionary<string, object?>
        {
            ["$schema"] = "https://opencode.ai/config.json",
            ["agent"] = new Dictionary<string, object?>
            {
                [agentName] = new Dictionary<string, object?>
                {
                    ["model"] = model,
                    ["permission"] = new Dictionary<string, object?>
                    {
                        // opencode lets the last matching rule win, so the catch-all comes first.
                        ["bash"] = new Dictionary<string, string>
                        {
                            ["*"] = "allow",
                            ["git *"] = "deny",
                            ["gh *"] = "deny",
                            ["docker *"] = "deny",
                        },
                        ["question"] = "deny",
                    },
                },
            },
        };

        return JsonSerializer.Serialize(config);
    }
}
