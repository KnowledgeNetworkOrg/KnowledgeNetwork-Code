using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Git;

/// <summary>Raised when a git command fails, or when git could not be run at all.</summary>
public sealed class GitCommandException : Exception
{
    public GitCommandException(
        string message,
        GitFailure failure = GitFailure.Unknown,
        int? exitCode = null,
        string? standardError = null,
        Exception? inner = null)
        : base(message, inner)
    {
        Failure = failure;
        ExitCode = exitCode;
        StandardError = standardError?.Trim() ?? "";
    }

    /// <summary>Why it failed, in terms something above this can act on.</summary>
    public GitFailure Failure { get; }

    /// <summary>The code git exited with, or null when git never ran.</summary>
    public int? ExitCode { get; }

    /// <summary>What git wrote to its error stream, trimmed. Empty when git never ran.</summary>
    public string StandardError { get; }

    /// <summary>
    /// What to put in front of a person: a sentence saying what went wrong and what to do about
    /// it. Falls back to git's own words when the failure is one we do not recognise.
    /// </summary>
    /// <remarks>
    /// A run that fails is going to be read by someone looking at a board, not at a terminal.
    /// "fatal: could not read Username for 'https://github.com': terminal prompts disabled" is
    /// accurate and useless to them.
    /// </remarks>
    public string Explanation =>
        GitFailures.Explain(Failure)
        ?? (StandardError.Length > 0 ? StandardError : Message);
}

/// <summary>
/// Runs git in a chosen directory and reports what happened.
/// </summary>
/// <remarks>
/// Deliberately thin, and deliberately the same shape as the GitHub CLI client next door:
/// arguments as a list, a typed exception on failure. It is a separate module from workspace
/// provisioning because landing a finished run needs git too, and a thin process wrapper is
/// worth exercising on its own.
/// <para>
/// Every git operation in this tool goes through here. The agent is never given git — that rule
/// only means something if there is one place where git actually happens.
/// </para>
/// </remarks>
public interface IGitRunner
{
    /// <summary>
    /// Runs git and returns what it wrote, throwing <see cref="GitCommandException"/> if it fails.
    /// Use this for commands where a non-zero exit means something went wrong.
    /// </summary>
    /// <param name="workingDirectory">The repository, or any directory inside it.</param>
    /// <param name="args">Arguments after the word <c>git</c>, one per element.</param>
    /// <param name="timeout">
    /// Overrides the default. Worth raising for a clone or a fetch of a large repository, which
    /// are the only git commands here that take real time.
    /// </param>
    Task<ProcessResult> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs git and returns the result whatever the exit code, throwing only if git could not be
    /// run at all.
    /// </summary>
    /// <remarks>
    /// Several git commands answer a question by exiting non-zero rather than by failing:
    /// <c>diff --quiet</c> exits 1 to say there are changes, <c>rev-parse --verify</c> exits
    /// non-zero to say a branch does not exist. Treating those as errors would mean catching an
    /// exception to read a boolean.
    /// </remarks>
    Task<ProcessResult> TryRunAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);
}

public sealed class GitRunner(IProcessRunner processes, ILogger<GitRunner> logger) : IGitRunner
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Forces git to fail rather than block, and to fail in words we can recognise.
    /// </summary>
    /// <remarks>
    /// A run that stops dead waiting for someone to type a password is the worst outcome this
    /// tool has: the board still says "In progress", so it cannot be told apart from working.
    /// Failing in a second, with something readable to show, is strictly better — the run can be
    /// retried once the sign-in is fixed.
    /// <para>
    /// <c>LC_ALL</c> pins git to English so that reading its messages does not depend on the
    /// machine's language.
    /// </para>
    /// </remarks>
    private static readonly Dictionary<string, string> NonInteractive = new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GIT_PAGER"] = "cat",
        ["GIT_EDITOR"] = "true",
        ["LC_ALL"] = "C",
    };

    /// <summary>
    /// Settings applied to every git command, before the subcommand.
    /// </summary>
    /// <remarks>
    /// <c>GIT_TERMINAL_PROMPT</c> above only stops git's own text prompt. On Windows the sign-in
    /// is handled by Git Credential Manager, a separate program that opens its own window — which
    /// on a machine nobody is watching is a window nobody closes. Turning its interactive mode
    /// off is what actually guarantees a run cannot hang.
    /// <para>
    /// This does not disable the credential manager, only its ability to ask. A sign-in already
    /// saved on the machine is still used, and that is how pushing works without a secret living
    /// in this codebase.
    /// </para>
    /// </remarks>
    private static readonly string[] GlobalConfig = ["-c", "credential.interactive=false"];

    public async Task<ProcessResult> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var result = await TryRunAsync(workingDirectory, args, timeout, cancellationToken);

        if (!result.Succeeded)
        {
            var command = Describe(args);
            var failure = GitFailures.Classify(result.StandardError);

            logger.LogWarning(
                "git {Command} exited with {ExitCode} in {Directory} ({Failure}): {Stderr}",
                command, result.ExitCode, workingDirectory, failure, result.StandardError.Trim());

            throw new GitCommandException(
                $"git {command} exited with code {result.ExitCode}: {result.StandardError.Trim()}",
                failure,
                result.ExitCode,
                result.StandardError);
        }

        return result;
    }

    public async Task<ProcessResult> TryRunAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var request = new ProcessRequest
        {
            FileName = "git",
            Arguments = [.. GlobalConfig, .. args],
            WorkingDirectory = workingDirectory,
            Timeout = timeout ?? DefaultTimeout,
            Environment = NonInteractive,
        };

        logger.LogDebug("Running git {Command} in {Directory}", Describe(args), workingDirectory);

        try
        {
            return await processes.RunAsync(request, cancellationToken);
        }
        catch (ProcessRunException ex)
        {
            // Could not start, or ran past its timeout. Either way git produced no exit code, so
            // there is nothing to inspect and this is always a failure.
            throw new GitCommandException(ex.Message, GitFailure.CouldNotRunGit, inner: ex);
        }
    }

    /// <summary>
    /// The command as a readable line, for logs and error messages. Anything containing a space
    /// is quoted so a commit message does not read as several arguments.
    /// </summary>
    private static string Describe(IReadOnlyList<string> args) =>
        string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
}
