using System.Text.RegularExpressions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

public sealed partial class TestRulesTests
{
    [Fact]
    public void ChatFiles_Always_ShareNoNamespaceWithTheRunEngine()
    {
        // Epic #818, "The line between generic and this tool's own": chats and runs stay apart.
        var root = RepositoryRoot();
        var project = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration");

        // Built from two pieces so this file does not hold the text it searches for.
        var tool = "KnowledgeNetworkCode.Orchestration";
        var runsNamespace = tool + ".Runs";
        var chatsNamespace = tool + ".Chats";

        var offenders = RepositoryFiles(root, Path.Combine(project, "Chats"))
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(Path.Combine(root, path)).Contains(runsNamespace, StringComparison.Ordinal))
            .Select(path => $"{path} names {runsNamespace}")
            .Concat(RepositoryFiles(root, Path.Combine(project, "Runs"))
                .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
                .Where(path => File.ReadAllText(Path.Combine(root, path)).Contains(chatsNamespace, StringComparison.Ordinal))
                .Select(path => $"{path} names {chatsNamespace}"));

        AssertNone(offenders, "The chats and the run engine share no namespace. These do:");
    }

    [Fact]
    public void ChatFiles_Always_OnlyAddToFilesAndNeverUseADatabase()
    {
        // A chat file is only added to, and only the person removes one.
        var root = RepositoryRoot();
        var chats = Path.Combine(root, "src/backend/KnowledgeNetworkCode.Orchestration/Chats");

        // Built from two pieces so this file does not hold the text it searches for.
        string[] banned =
        [
            "Sql" + "ite",
            "File." + "Delete",
            "Directory." + "Delete",
            "File." + "Move",
            "File." + "Replace",
            "File." + "WriteAll",
            "File." + "Create",
            "FileMode." + "Truncate",
            "FileMode." + "OpenOrCreate",
            "FileMode." + "Append",
        ];

        var create = new Regex(@"FileMode\." + "Create(?!New)", RegexOptions.CultureInvariant);

        var offenders = RepositoryFiles(root, chats)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .SelectMany(path =>
            {
                var text = File.ReadAllText(Path.Combine(root, path));

                return banned
                    .Where(word => text.Contains(word, StringComparison.Ordinal))
                    .Select(word => $"{path} names {word}")
                    .Concat(create.IsMatch(text) ? [$"{path} uses FileMode.Create"] : []);
            });

        AssertNone(offenders, "A chat file is only added to. These files rewrite or remove one:");
    }
}
