using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Startup;

public sealed class DataFolderTests
{
    [Fact]
    public void Resolve_FolderConfigured_UsesItsFullPath()
    {
        using var folder = new TempFolder();

        DataFolder.Resolve(Path.Combine(folder.Path, "data", "..", "data")).Path
            .ShouldBe(Path.Combine(folder.Path, "data"));
    }

    [Fact]
    public void Resolve_NothingConfigured_UsesTheToolsFolderInLocalAppData()
    {
        // The folder every earlier version used, so a person who never moved anything finds their
        // runs, settings and working copies where they were.
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        DataFolder.Resolve(null).Path.ShouldBe(Path.Combine(appData, "KnowledgeNetwork-Code"));
    }

    [Fact]
    public void Holds_EveryPlaceTheToolKeepsSomething_ReturnsTrue()
    {
        // The rule #538 makes: nothing the tool keeps can sit outside the one folder that is locked.
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data"));

        string[] kept =
            [data.RunsDatabase, data.SettingsFile, data.Logs, data.Workspaces, data.OpencodeHome, data.LockFile, data.SharedFileCopies, data.McpCallers, data.Chats];

        kept.ShouldAllBe(path => data.Holds(path));
    }

    [Fact]
    public void McpCallers_Always_IsInsideTheDataFolder()
    {
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data"));

        data.Holds(data.McpCallers).ShouldBeTrue();
        data.McpCallers.ShouldBe(Path.Combine(data.Path, "mcp-callers.json"));
    }

    [Fact]
    public void Chats_Always_IsInsideTheDataFolderAndApartFromTheRunsDatabase()
    {
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data"));

        data.Holds(data.Chats).ShouldBeTrue();
        data.Chats.ShouldBe(Path.Combine(data.Path, "chats"));
        data.Chats.ShouldNotBe(data.RunsDatabase);
        data.RunsDatabase.StartsWith(data.Chats, StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
    }

    [Fact]
    public void Holds_SiblingWhoseNameStartsTheSame_ReturnsFalse()
    {
        // A comparison of text alone would take KnowledgeNetwork-Code2 for a folder inside
        // KnowledgeNetwork-Code.
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "KnowledgeNetwork-Code"));

        data.Holds(Path.Combine(Path.GetTempPath(), "KnowledgeNetwork-Code2", "workspaces")).ShouldBeFalse();
    }

    [Fact]
    public void ChatFolder_Always_IsInsideTheDataFolder()
    {
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data"));

        data.Holds(data.ChatFolder).ShouldBeTrue();
        data.ChatFolder.ShouldBe(Path.Combine(data.Path, "chat"));
    }

    [Fact]
    public void Holds_SameFolderInOtherCaseWithTrailingSeparator_ReturnsTrue()
    {
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data"));

        data.Holds(data.Path.ToUpperInvariant() + Path.DirectorySeparatorChar).ShouldBeTrue();
    }

    [Fact]
    public void RunFoldersElsewhere_DatabaseCopiedFromAnotherFolder_NamesTheOtherFoldersCopies()
    {
        // A copied data folder brings a runs database whose rows name the original's working
        // copies; this copy's lock says nothing about them (#538).
        using var first = new TempFolder();
        using var second = new TempFolder();
        var mine = DataFolder.Resolve(first.Path);
        var theirs = DataFolder.Resolve(second.Path);
        var own = Directory.CreateDirectory(Path.Combine(mine.RunsFolder, "31-aaaaaaaa")).FullName;
        var foreign = Directory.CreateDirectory(Path.Combine(theirs.RunsFolder, "31-bbbbbbbb")).FullName;

        mine.RunFoldersElsewhere([own, foreign]).ShouldBe([foreign]);
    }

    [Fact]
    public void RunFoldersElsewhere_FolderNestedDeeperOrTheRunsFolderItself_NamesThem()
    {
        // Only a folder directly inside the runs folder is a working copy this tool made.
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);
        var nested = Directory.CreateDirectory(Path.Combine(data.RunsFolder, "31-aaaaaaaa", "inner")).FullName;

        data.RunFoldersElsewhere([nested, data.RunsFolder]).ShouldBe([nested, data.RunsFolder]);
    }

    [Fact]
    public void RunFoldersElsewhere_DataFolderMoved_NamesTheOldPlaces()
    {
        // A moved folder's rows name where it used to be, which is gone. Were they skipped, the start
        // would go on and sweep the moved working copies as unowned (#538).
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);
        var oldPlace = Path.Combine(folder.Path, "moved-from", "workspaces", "runs", "31-bbbbbbbb");
        Directory.CreateDirectory(Path.Combine(data.RunsFolder, "31-bbbbbbbb"));

        data.RunFoldersElsewhere([oldPlace]).ShouldBe([oldPlace]);
    }

    [Fact]
    public void RunFoldersElsewhereRefusal_OneFolder_NamesItAndSaysWhatToDo()
    {
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data"));
        var foreign = Path.Combine(Path.GetTempPath(), "kn-other", "workspaces", "runs", "31-bbbbbbbb");

        var sentence = data.RunFoldersElsewhereRefusal([foreign]);

        sentence.ShouldContain(foreign, Case.Sensitive);
        sentence.ShouldContain("copied or moved, or named by another path than before, or when the old Workspaces:Root setting", Case.Sensitive);
        sentence.ShouldContain($"start with none by moving runs.db, its runs.db-wal and runs.db-shm if they are there, and {data.RunsFolder} aside together", Case.Sensitive);
        sentence.ShouldContain("a start deletes every working copy no run names", Case.Sensitive);
        sentence.ShouldEndWith("The tool did not start.", Case.Sensitive);
    }

    [Fact]
    public void RetiredKeysSetIn_SomeGiven_ReturnsThoseAlone()
    {
        var configuration = Substitute.For<IConfiguration>();
        configuration["RunsDatabase"].Returns(@"C:\temp\kn251-runs.db");
        configuration["Workspaces:Root"].Returns("  ");

        DataFolder.RetiredKeysSetIn(configuration).ShouldBe(["RunsDatabase"]);
    }

    [Fact]
    public void RetiredKeysRefusal_OneKey_NamesItTheFolderAndTheWayToMoveIt()
    {
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data"));

        var sentence = data.RetiredKeysRefusal(["RunsDatabase"]);

        sentence.ShouldStartWith("This setting is no longer read: RunsDatabase.", Case.Sensitive);
        sentence.ShouldContain(data.Path, Case.Sensitive);
        sentence.ShouldContain("set DataFolder to keep everything in another folder, which starts empty", Case.Sensitive);
        sentence.ShouldEndWith("The tool did not start.", Case.Sensitive);
    }
}
