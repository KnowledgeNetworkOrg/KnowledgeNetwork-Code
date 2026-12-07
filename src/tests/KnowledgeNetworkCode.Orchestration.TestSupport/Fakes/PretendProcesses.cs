using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// A stand-in for starting programs: each one answers with whatever the test says, or is not there.
/// </summary>
/// <remarks>
/// Keyed by the program's name as the code under test asks for it. A program the test said nothing
/// about is not installed, so a test cannot pass by reaching a real program on the machine that runs it.
/// </remarks>
internal sealed class PretendProcesses : IProcessRunner
{
    private readonly Dictionary<string, ProcessResult?> _answers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every request made, so a test can check what was actually asked.</summary>
    public List<ProcessRequest> Requests { get; } = [];

    public PretendProcesses Answers(string program, ProcessResult result)
    {
        _answers[program] = result;
        return this;
    }

    public PretendProcesses CannotStart(string program)
    {
        _answers[program] = null;
        return this;
    }

    public Task<ProcessResult> RunAsync(
        ProcessRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);

        if (!_answers.TryGetValue(request.FileName, out var result) || result is null)
        {
            // Exactly what the real runner does for a program that is not installed.
            throw new ProcessRunException(
                $"Could not start '{request.FileName}'. Is it installed and on PATH?");
        }

        return Task.FromResult(result);
    }
}
