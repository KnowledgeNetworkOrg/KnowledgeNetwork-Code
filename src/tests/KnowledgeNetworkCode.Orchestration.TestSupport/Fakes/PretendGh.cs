using KnowledgeNetworkCode.Orchestration.GitHub;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// A stand-in for the GitHub CLI that answers with whatever the test says, and reads the body file
/// it was pointed at before it disappears.
/// </summary>
internal sealed class PretendGh(string output) : IGhCliRunner
{
    public IReadOnlyList<string> Args { get; private set; } = [];

    /// <summary>What was actually in the file the CLI was told to read the body from.</summary>
    public string Body { get; private set; } = "";

    public async Task<string> RunAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken = default)
    {
        Args = args;

        var at = args.ToList().FindIndex(argument => argument is "--body-file" or "--input");

        if (at >= 0 && at + 1 < args.Count)
        {
            Body = await File.ReadAllTextAsync(args[at + 1], cancellationToken);
        }

        return output;
    }
}
