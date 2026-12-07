namespace KnowledgeNetworkCode.Orchestration.Git;

/// <summary>
/// A path as git writes it, turned into a path on this computer.
/// </summary>
/// <remarks>
/// Git always separates folders with <c>/</c>; Windows uses <c>\</c>. One place converts, so the
/// two spellings cannot drift apart.
/// </remarks>
public static class GitPaths
{
    /// <summary>
    /// The path, as git writes it, inside the working copy at <paramref name="directory"/>, as the
    /// computer writes it.
    /// </summary>
    public static string OnDisk(string directory, string path) =>
        Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar));
}
