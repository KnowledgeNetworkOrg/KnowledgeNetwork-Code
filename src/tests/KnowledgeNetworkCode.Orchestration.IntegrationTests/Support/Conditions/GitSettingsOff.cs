using System.Runtime.CompilerServices;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// Gives every git program the tests start a configuration of this process's own, and turns off
/// the settings that would cost the suite work or break a commit on someone else's machine.
/// </summary>
/// <remarks>
/// Git otherwise reads the machine's system config and the person's own global config: a
/// <c>commit.gpgsign</c>, a credential helper, a <c>core.hooksPath</c>, <c>core.autocrlf</c> or a
/// maintenance setting there can make a test fail on one machine and pass on another. The process
/// points git at a global file of its own and turns the system file off, then sets what the suite
/// needs. A test repository still sets its name, email and line endings locally, which these
/// overrides leave alone.
/// <para>
/// After a commit, merge, fetch or clone, git otherwise starts a second program to see whether it
/// should tidy up. <c>gc.auto=0</c> is not enough: the second program still starts with it. A
/// local push is received by a git program that is not given the <c>GIT_CONFIG_*</c> settings, so
/// its own autogc is turned off in the global file instead.
/// </para>
/// <para>
/// <c>core.longpaths</c> stays on because Windows' system config usually sets it and the suite's
/// temporary paths sit close to the 260-character limit.
/// </para>
/// </remarks>
internal static class GitSettingsOff
{
    /// <summary>The variable that gives a run a root of its own, which <c>five-at-once.ps1</c> sets.</summary>
    private const string RootVariable = "KN_TEST_TEMP_ROOT";

    [ModuleInitializer]
    internal static void Off()
    {
        var folder = OwnFolder();
        var global = Path.Combine(folder, "gitconfig");
        var hooks = Path.Combine(folder, "hooks");

        try
        {
            Directory.CreateDirectory(hooks);
            File.WriteAllText(global, "[receive]\n\tautogc = false\n");

            Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", global);

            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch
                {
                    // A folder that cannot be removed is left for the suite's leftover report.
                }
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No global file of our own; the system config is still turned off and the overrides
            // below still apply.
        }

        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");

        (string Key, string Value)[] settings =
        [
            ("maintenance.auto", "false"),
            ("gc.auto", "0"),
            ("commit.gpgsign", "false"),
            ("tag.gpgsign", "false"),
            ("credential.helper", ""),
            ("core.hooksPath", hooks),
            ("init.defaultBranch", "main"),
            ("core.autocrlf", "false"),
            ("core.longpaths", "true"),
            ("fetch.writeCommitGraph", "false"),
        ];

        for (var index = 0; index < settings.Length; index++)
        {
            Environment.SetEnvironmentVariable($"GIT_CONFIG_KEY_{index}", settings[index].Key);
            Environment.SetEnvironmentVariable($"GIT_CONFIG_VALUE_{index}", settings[index].Value);
        }

        Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", settings.Length.ToString());
    }

    private static string OwnFolder()
    {
        var named = Environment.GetEnvironmentVariable(RootVariable);
        var root = string.IsNullOrWhiteSpace(named)
            ? Path.Combine(Path.GetTempPath(), "kn-tests")
            : named;

        return Path.Combine(root, "kn-git-config-" + Guid.NewGuid().ToString("N"));
    }
}
