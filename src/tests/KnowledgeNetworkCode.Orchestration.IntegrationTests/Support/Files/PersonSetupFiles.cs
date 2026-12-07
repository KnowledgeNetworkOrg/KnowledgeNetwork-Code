using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// The person's own agent configuration on this machine, watched so a real-agent test can prove a
/// run wrote none of it.
/// </summary>
/// <remarks>
/// Only the files that already exist are watched; a machine without one has nothing to protect
/// there. A file the run creates would not be seen by a before-and-after check, which is why the
/// test also asserts the run reads only what it should.
/// </remarks>
internal static class PersonSetupFiles
{
    /// <summary>The last-write time, in UTC, of each of the person's setup files that exists.</summary>
    public static IReadOnlyDictionary<string, DateTime> LastWrites()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        return new[]
        {
            Path.Combine(profile, ".claude", "settings.json"),
            Path.Combine(profile, ".claude", "CLAUDE.md"),
            Path.Combine(profile, ".config", "opencode", "opencode.jsonc"),
            Path.Combine(profile, ".config", "opencode", "AGENTS.md"),
        }
            .Where(File.Exists)
            .ToDictionary(path => path, File.GetLastWriteTimeUtc);
    }

    /// <summary>Fails unless each watched file has the last-write time it had when read.</summary>
    public static void AssertUnchanged(IReadOnlyDictionary<string, DateTime> before)
    {
        foreach (var (path, written) in before)
        {
            File.GetLastWriteTimeUtc(path).ShouldBe(written, $"{path} was written during the run");
        }
    }
}
