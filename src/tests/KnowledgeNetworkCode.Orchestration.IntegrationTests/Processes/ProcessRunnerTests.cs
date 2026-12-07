using System.Diagnostics;
using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Processes;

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
        var folder = new TempFolder("kn-npm-");
        var directory = folder.Path;

        try
        {
            var result = await new ProcessRunner().RunAsync(new ProcessRequest
            {
                FileName = "npm.cmd",
                Arguments = ["--version"],
                WorkingDirectory = directory,
            });

            result.Succeeded.ShouldBeTrue(
                $"npm did not start from {directory}.{Environment.NewLine}{result.StandardError}");

            result.StandardOutput.Trim().ShouldMatch(@"^\d+\.\d+\.\d+");
        }
        finally
        {
            folder.Dispose();
        }
    }

    [NeedsNodeFact]
    public async Task RunAsync_CallerCancels_KillsTheProgramAndThrows()
    {
        // A caller that stops caring must not leave the program running. The program records its id
        // and then waits for ever, so cancelling the token is the only thing that can end it.
        using var folder = new TempFolder("kn-process-");
        var pidFile = Path.Combine(folder.Path, "pid.txt");

        using var cancelling = new CancellationTokenSource();

        var running = new ProcessRunner().RunAsync(
            new ProcessRequest
            {
                FileName = "node",
                Arguments =
                [
                    "-e",
                    "require('fs').writeFileSync(process.argv[1], String(process.pid)); " +
                    "setInterval(() => {}, 1000)",
                    pidFile,
                ],
                Timeout = TimeSpan.FromSeconds(60),
            },
            cancelling.Token);

        var processId = await ReadProcessIdAsync(pidFile);

        await cancelling.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => running);

        (await StoppedProcess.HasStopped(processId)).ShouldBeTrue("the cancelled program was still running");
    }

    [NeedsNodeFact]
    public async Task RunAsync_TimeLimitReached_KillsTheProgramAndSaysSo()
    {
        // The runner's own limit already ended the program before this behaviour existed; this pins
        // it so the caller's cancel is the only new ending.
        using var folder = new TempFolder("kn-process-");
        var pidFile = Path.Combine(folder.Path, "pid.txt");

        // The limit runs out only once the program has written its id, however slowly it starts.
        var clock = new FakeTimeProvider();
        var running = new ProcessRunner(clock).RunAsync(new ProcessRequest
        {
            FileName = "node",
            Arguments =
            [
                "-e",
                "require('fs').writeFileSync(process.argv[1], String(process.pid)); " +
                "setInterval(() => {}, 1000)",
                pidFile,
            ],
            Timeout = TimeSpan.FromSeconds(3),
        });

        var processId = await ReadProcessIdAsync(pidFile);

        clock.Advance(TimeSpan.FromSeconds(3));

        var thrown = await Should.ThrowAsync<ProcessRunException>(() => running);

        thrown.Message.ShouldContain("did not finish within 3 seconds", Case.Sensitive);
        (await StoppedProcess.HasStopped(processId)).ShouldBeTrue("the timed-out program was still running");
    }

    /// <summary>
    /// Waits for the program to write its id, then reads it. The runner gives nothing back until the
    /// program exits, so this file is the only way to learn the id while it still runs. A slow start
    /// is waited out: only a program stuck for <see cref="TestWaits.StuckAfter"/> fails the test.
    /// </summary>
    private static async Task<int> ReadProcessIdAsync(string path)
    {
        var givingUp = Stopwatch.StartNew();

        while (givingUp.Elapsed < TestWaits.StuckAfter)
        {
            try
            {
                // The file can exist before the id is in it, so an empty file means the program is
                // still writing, not that something is wrong.
                if (int.TryParse(await File.ReadAllTextAsync(path), out var processId))
                {
                    return processId;
                }
            }
            catch (IOException)
            {
                // Not written yet, or the program still has it open.
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"The program never wrote its id to {path}.");
    }
}
