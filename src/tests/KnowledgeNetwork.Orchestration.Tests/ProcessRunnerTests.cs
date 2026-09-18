using KnowledgeNetwork.Orchestration.Processes;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Starting a program in another directory and collecting what it wrote.
/// </summary>
public sealed class ProcessRunnerTests
{
    [NeedsWindowsNodeFact]
    public async Task RunAsync_NpmBatchFileInAnotherDirectory_StartsIt()
    {
        // npm installs itself relative to the folder the batch file lives in, and a batch file
        // started by bare name reads the working directory as that folder instead — so npm goes
        // looking for its own modules under the directory it was about to install into, and a fresh
        // checkout never gets its browser-side dependencies. Asking npm for its version is the
        // cheapest proof it was started properly: no project, no network, and it fails loudly when
        // it was not.
        var directory = Directory.CreateTempSubdirectory("kn-npm-").FullName;

        try
        {
            var result = await new ProcessRunner().RunAsync(new ProcessRequest
            {
                FileName = "npm.cmd",
                Arguments = ["--version"],
                WorkingDirectory = directory,
            });

            Assert.True(
                result.Succeeded,
                $"npm did not start from {directory}.{Environment.NewLine}{result.StandardError}");

            Assert.Matches(@"^\d+\.\d+\.\d+", result.StandardOutput.Trim());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
