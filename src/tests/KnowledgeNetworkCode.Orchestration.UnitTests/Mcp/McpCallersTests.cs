using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Mcp;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Mcp;

public sealed class McpCallersTests
{
    private static readonly DateTimeOffset When =
        new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Make_NewName_GivesASecretThatFindsTheCaller()
    {
        using var folder = new TempFolder();
        var callers = New(folder);

        var made = callers.Make("Claude Code");

        callers.Find(made.Secret).ShouldNotBeNull().Name.ShouldBe("Claude Code");
    }

    [Fact]
    public void Make_NewName_WritesTheFingerprintAndNeverTheSecret()
    {
        using var folder = new TempFolder();
        var callers = New(folder);

        var made = callers.Make("Claude Code");

        var text = File.ReadAllText(DataFolder.Resolve(folder.Path).McpCallers);

        text.ShouldContain(made.Caller.Fingerprint, Case.Sensitive);
        text.ShouldNotContain(made.Secret, Case.Sensitive);
    }

    [Fact]
    public void Make_TwoCallers_GivesEachItsOwnSecretAndId()
    {
        using var folder = new TempFolder();
        var callers = New(folder);

        var first = callers.Make("Claude Code");
        var second = callers.Make("opencode");

        first.Secret.ShouldNotBe(second.Secret);
        first.Caller.Id.ShouldNotBe(second.Caller.Id);
        callers.Find(first.Secret)!.Id.ShouldBe(first.Caller.Id);
        callers.Find(second.Secret)!.Id.ShouldBe(second.Caller.Id);
    }

    [Fact]
    public void Make_RefusedName_Throws()
    {
        using var folder = new TempFolder();
        var callers = New(folder);

        var thrown = Should.Throw<ArgumentException>(() => callers.Make("   "));

        thrown.Message.ShouldBe("A name is needed, so you can tell your AI applications apart.");
        callers.All.ShouldBeEmpty();
    }

    public static TheoryData<string?, string> RefusedNames { get; } = new()
    {
        { null, "A name is needed, so you can tell your AI applications apart." },
        { "   ", "A name is needed, so you can tell your AI applications apart." },
        { new string('x', 61), "A name is at most 60 characters." },
        { "taken", "There is already an AI application called 'taken'." },
    };

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public void WhyRefused_BlankLongOrTakenName_SaysWhy(string? name, string expected)
    {
        using var folder = new TempFolder();
        var callers = New(folder);

        callers.Make("Taken");

        callers.WhyRefused(name).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("knc_0000000000000000000000000000000000000000000000000000000000000000")]
    public void Find_UnknownBlankOrNullSecret_FindsNobody(string? secret)
    {
        using var folder = new TempFolder();
        var callers = New(folder);

        callers.Make("Claude Code");

        callers.Find(secret).ShouldBeNull();
    }

    [Fact]
    public void Withdraw_KnownId_StopsItsSecretFinding()
    {
        using var folder = new TempFolder();
        var callers = New(folder);
        var made = callers.Make("Claude Code");

        callers.Withdraw(made.Caller.Id).ShouldBeTrue();

        callers.Find(made.Secret).ShouldBeNull();
        New(folder).Find(made.Secret).ShouldBeNull();
    }

    [Fact]
    public void Withdraw_UnknownId_AnswersFalse()
    {
        using var folder = new TempFolder();
        var callers = New(folder);

        callers.Withdraw("000000000000").ShouldBeFalse();
    }

    [Fact]
    public void Constructor_FileFromAnEarlierStart_HoldsItsCallers()
    {
        using var folder = new TempFolder();
        var made = New(folder).Make("Claude Code");

        var reopened = New(folder);

        reopened.Find(made.Secret).ShouldNotBeNull().Id.ShouldBe(made.Caller.Id);
    }

    [Fact]
    public void Constructor_UnreadableFile_HoldsNone()
    {
        using var folder = new TempFolder();
        File.WriteAllText(DataFolder.Resolve(folder.Path).McpCallers, "not json");

        New(folder).All.ShouldBeEmpty();
    }

    [Fact]
    public void Constructor_FileOfAnotherVersion_HoldsNone()
    {
        using var folder = new TempFolder();
        Write(folder, new { Version = 2, Callers = Array.Empty<Entry>() });

        New(folder).All.ShouldBeEmpty();
    }

    [Fact]
    public void Constructor_EntryWithNoFingerprint_SkipsItAndKeepsTheRest()
    {
        using var folder = new TempFolder();

        Write(folder, new
        {
            Version = 1,
            Callers = new object[]
            {
                new { Id = "first", Name = "One", MadeAt = When },
                new Entry("second", "Two", "fingerprint", When),
            },
        });

        New(folder).All.Select(caller => caller.Id).ShouldBe(["second"]);
    }

    [Fact]
    public void Make_NameWithSpacesAround_StoresItTrimmed()
    {
        using var folder = new TempFolder();
        var callers = New(folder);

        var made = callers.Make("  Claude Code  ");

        made.Caller.Name.ShouldBe("Claude Code");
        callers.All.Single().Name.ShouldBe("Claude Code");
    }

    [Fact]
    public void Make_FileCannotBeWritten_ThrowsAndHoldsNoCaller()
    {
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);
        Directory.CreateDirectory(data.McpCallers);
        var callers = new McpCallers(data, new FakeTimeProvider(When), NullLogger<McpCallers>.Instance);

        var thrown = Should.Throw<Exception>(() => callers.Make("Claude Code"));

        (thrown is IOException or UnauthorizedAccessException).ShouldBeTrue();
        callers.All.ShouldBeEmpty();
    }

    [Fact]
    public void Make_DataFolderMissing_MakesIt()
    {
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(Path.Combine(folder.Path, "data", "nested"));
        var callers = new McpCallers(data, new FakeTimeProvider(When), NullLogger<McpCallers>.Instance);

        var made = callers.Make("Claude Code");

        File.Exists(data.McpCallers).ShouldBeTrue();
        callers.Find(made.Secret).ShouldNotBeNull();
    }

    [Fact]
    public void Make_Always_GivesASecretOfKncAndSixtyFourHexCharacters()
    {
        using var folder = new TempFolder();

        New(folder).Make("Claude Code").Secret.ShouldMatch("^knc_[0-9a-f]{64}$");
    }

    [Fact]
    public void All_SeveralCallers_ListsTheOldestFirst()
    {
        using var folder = new TempFolder();
        var time = new FakeTimeProvider(When);
        var callers = New(folder, time);

        callers.Make("First");
        time.Advance(TimeSpan.FromMinutes(1));
        callers.Make("Second");

        callers.All.Select(caller => caller.Name).ShouldBe(["First", "Second"]);
    }

    [Fact]
    public void Withdraw_FileCannotBeWritten_ThrowsAndKeepsTheCaller()
    {
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);
        var callers = new McpCallers(data, new FakeTimeProvider(When), NullLogger<McpCallers>.Instance);
        var made = callers.Make("Claude Code");

        File.Delete(data.McpCallers);
        Directory.CreateDirectory(data.McpCallers);

        var thrown = Should.Throw<Exception>(() => callers.Withdraw(made.Caller.Id));

        (thrown is IOException or UnauthorizedAccessException).ShouldBeTrue();
        callers.Find(made.Secret).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("id")]
    [InlineData("fingerprint")]
    [InlineData("name")]
    public void Constructor_EntryRepeatingAnIdFingerprintOrName_SkipsTheSecond(string repeated)
    {
        using var folder = new TempFolder();
        var first = new Entry("one", "First", "fingerprint-1", When);
        var second = repeated switch
        {
            "id" => new Entry("one", "Second", "fingerprint-2", When),
            "fingerprint" => new Entry("two", "Second", "fingerprint-1", When),
            _ => new Entry("two", "first", "fingerprint-2", When),
        };

        Write(folder, new { Version = 1, Callers = new[] { first, second } });

        New(folder).All.Select(caller => caller.Id).ShouldBe(["one"]);
    }

    private static McpCallers New(TempFolder folder, TimeProvider? time = null) =>
        new(
            DataFolder.Resolve(folder.Path),
            time ?? new FakeTimeProvider(When),
            NullLogger<McpCallers>.Instance);

    private static void Write(TempFolder folder, object file) =>
        File.WriteAllText(
            DataFolder.Resolve(folder.Path).McpCallers,
            JsonSerializer.Serialize(file, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    private sealed record Entry(string Id, string Name, string Fingerprint, DateTimeOffset MadeAt);
}
