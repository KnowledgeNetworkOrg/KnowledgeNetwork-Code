using KnowledgeNetworkCode.Orchestration.Git;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>Keeps a checkout's personal settings file out of git.</summary>
/// <remarks>
/// Found through <c>git rev-parse --git-path info/exclude</c> so that a checkout whose <c>.git</c>
/// is a file, as in a worktree, is covered too. Nothing else in the exclude file is touched, and
/// a checkout this cannot be done for is a warning rather than a failed start or save.
/// </remarks>
public sealed class PersonalFileExclusion(IGitRunner git, ILogger<PersonalFileExclusion> logger)
{
    /// <summary>The exclude line, as git writes paths: relative to the checkout, with a slash.</summary>
    public const string Line = ".kncode/settings.local.json";

    public async Task EnsureAsync(string checkout, CancellationToken cancellationToken = default)
    {
        try
        {
            var answer = await git.TryRunAsync(
                checkout,
                ["rev-parse", "--git-path", "info/exclude"],
                cancellationToken: cancellationToken);

            if (!answer.Succeeded || string.IsNullOrWhiteSpace(answer.StandardOutput))
            {
                logger.LogWarning(
                    "Could not find the exclude file in {Checkout}, so {Line} is not excluded.",
                    checkout,
                    Line);

                return;
            }

            var reported = answer.StandardOutput.Trim();
            var file = System.IO.Path.IsPathRooted(reported)
                ? reported
                : System.IO.Path.Combine(checkout, reported);

            var folder = System.IO.Path.GetDirectoryName(file);

            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            var text = File.Exists(file) ? await File.ReadAllTextAsync(file, cancellationToken) : "";

            if (text.Split('\n').Any(line => line.Trim() == Line))
            {
                return;
            }

            if (text.Length > 0 && !text.EndsWith('\n'))
            {
                text += "\n";
            }

            await File.WriteAllTextAsync(file, text + Line + "\n", cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or GitCommandException)
        {
            logger.LogWarning(ex, "Could not exclude {Line} in {Checkout}.", Line, checkout);
        }
    }
}
