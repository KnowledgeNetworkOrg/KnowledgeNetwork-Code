namespace KnowledgeNetworkCode.Orchestration.Git;

/// <summary>Why a git command failed, in terms a person can act on.</summary>
public enum GitFailure
{
    /// <summary>Git failed, but not in a way we recognise. Show its own words.</summary>
    Unknown,

    /// <summary>Git had no credentials to offer, and was not allowed to ask for any.</summary>
    NoCredentials,

    /// <summary>Credentials were offered and GitHub refused them.</summary>
    CredentialsRejected,

    /// <summary>The remote repository does not exist, or this account cannot see it.</summary>
    RepositoryNotFound,

    /// <summary>GitHub could not be reached at all.</summary>
    NetworkUnreachable,

    /// <summary>The directory we ran in is not inside a git repository.</summary>
    NotARepository,

    /// <summary>Git could not be started, or ran past its time limit.</summary>
    CouldNotRunGit,
}

/// <summary>
/// Turns what git printed into a cause and a sentence worth showing someone.
/// </summary>
/// <remarks>
/// This matches on git's own English text, which is brittle by nature — so
/// <see cref="GitFailure.Unknown"/> is a normal outcome rather than a bug, and falls back to
/// showing what git actually said. Git is run with a fixed locale so the wording does not shift
/// under a translated install.
/// <para>
/// The list is short on purpose. These are the failures a run can plausibly hit while cloning,
/// fetching or pushing. More will be added as real runs produce them; guessing at the rest now
/// would be inventing messages for failures nobody has seen.
/// </para>
/// </remarks>
public static class GitFailures
{
    public static GitFailure Classify(string? standardError)
    {
        if (string.IsNullOrWhiteSpace(standardError))
        {
            return GitFailure.Unknown;
        }

        var text = standardError;

        // Order matters: a rejected credential also mentions authentication, so the more
        // specific "nothing to offer" case is tested first.
        if (Has(text, "terminal prompts disabled")
            || Has(text, "could not read Username")
            || Has(text, "could not read Password")
            || Has(text, "no credential backend")
            || Has(text, "credential.interactive"))
        {
            return GitFailure.NoCredentials;
        }

        if (Has(text, "Authentication failed")
            || Has(text, "Invalid username or password")
            || Has(text, "Permission denied (publickey)")
            || Has(text, "The requested URL returned error: 403")
            || Has(text, "remote: Permission to"))
        {
            return GitFailure.CredentialsRejected;
        }

        if (Has(text, "Repository not found")
            || Has(text, "remote: Not Found")
            || Has(text, "The requested URL returned error: 404")
            || Has(text, "does not appear to be a git repository"))
        {
            return GitFailure.RepositoryNotFound;
        }

        if (Has(text, "Could not resolve host")
            || Has(text, "Failed to connect to")
            || Has(text, "Connection timed out")
            || Has(text, "SSL certificate problem"))
        {
            return GitFailure.NetworkUnreachable;
        }

        // The local "you are not in a repository" message, as distinct from the remote one
        // caught above, which is about a URL rather than a directory.
        if (Has(text, "not a git repository"))
        {
            return GitFailure.NotARepository;
        }

        return GitFailure.Unknown;
    }

    /// <summary>
    /// A sentence to put in front of a person, saying what went wrong and what to do about it.
    /// Null for <see cref="GitFailure.Unknown"/>, where git's own words are the better answer.
    /// </summary>
    public static string? Explain(GitFailure failure) => failure switch
    {
        GitFailure.NoCredentials =>
            "This machine has no saved GitHub sign-in for that repository, and runs are never " +
            "allowed to stop and ask for one. Sign in once by running 'gh auth login', then try " +
            "the run again.",

        GitFailure.CredentialsRejected =>
            "GitHub refused the saved sign-in on this machine. It has most likely expired, or it " +
            "does not have permission to write to that repository. Run 'gh auth login' to sign in " +
            "again, then try the run again.",

        GitFailure.RepositoryNotFound =>
            "GitHub has no repository at that address, or the signed-in account cannot see it. " +
            "Check the name, and check the account has access if the repository is private.",

        GitFailure.NetworkUnreachable =>
            "GitHub could not be reached. Check the network connection and try again.",

        GitFailure.NotARepository =>
            "The folder the run was working in is not a git repository. This is a fault in the " +
            "tool rather than something to fix by hand.",

        GitFailure.CouldNotRunGit =>
            "Git could not be run, or took too long and was stopped. Check that git is installed " +
            "and on PATH.",

        _ => null,
    };

    private static bool Has(string text, string fragment) =>
        text.Contains(fragment, StringComparison.OrdinalIgnoreCase);
}
