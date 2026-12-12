using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Capabilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Capabilities;

public sealed class CommandCatalogueTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    public static TheoryData<IReadOnlyDictionary<string, string>, string> BadInputs { get; } = new()
    {
        { new Dictionary<string, string>(), "run" },
        { new Dictionary<string, string> { ["run"] = "" }, "run" },
        { new Dictionary<string, string> { ["run"] = "   " }, "run" },
        { new Dictionary<string, string> { ["run"] = "abc", ["other"] = "x" }, "other" },
    };

    [Fact]
    public void Commands_Always_ListsEveryCommandByName()
    {
        var catalogue = Catalogue(Fixed("zebra"), Fixed("alpha"));

        catalogue.Commands.Select(command => command.Name).ShouldBe(new[] { "alpha", "zebra" });
    }

    [Fact]
    public void Constructor_TwoCommandsWithOneName_Throws()
    {
        Should.Throw<ArgumentException>(() => Catalogue(Fixed("same"), Fixed("same")));
    }

    [Theory]
    [InlineData("Upper")]
    [InlineData("has-hyphen")]
    [InlineData("1starts_with_a_digit")]
    [InlineData("has space")]
    [InlineData("_leading")]
    [InlineData("")]
    public void Constructor_NameNotLowerCaseWithUnderscores_Throws(string name)
    {
        Should.Throw<ArgumentException>(() => Catalogue(Fixed(name)));
    }

    [Fact]
    public async Task RunAsync_KnownCommand_HandsItTheCallerAndTheInputs()
    {
        var command = Fixed("a_command", new CommandInput("run", "The run.", true));
        var inputs = new Dictionary<string, string> { ["run"] = "abc" };

        await Catalogue(command).RunAsync("a_command", inputs, Caller, CancellationToken.None);

        await command.Received(1).RunAsync(
            Arg.Is<CommandCall>(call => call.Caller == Caller && call.Inputs["run"] == "abc"),
            CancellationToken.None);
    }

    [Fact]
    public async Task RunAsync_UnknownName_RefusesAsNoSuchThing()
    {
        var answer = await Catalogue().RunAsync(
            "missing", new Dictionary<string, string>(), Caller, CancellationToken.None);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
    }

    [Theory]
    [InlineData(CallerKind.AiApplication, null, false)]
    [InlineData(CallerKind.Chat, "card", false)]
    [InlineData(CallerKind.Chat, "board", true)]
    public async Task RunAsync_CommandForABoardChat_RunsOnlyForAChatAtABoard(
        CallerKind kind, string? place, bool runs)
    {
        var command = FixedForChats("a_command", "board", new CommandInput("run", "The run.", true));
        var caller = new Caller("caller-1", "The caller", kind, place);
        var inputs = new Dictionary<string, string> { ["run"] = "abc" };

        var answer = await Catalogue(command)
            .RunAsync("a_command", inputs, caller, CancellationToken.None);

        if (runs)
        {
            answer.Refusal.ShouldBeNull();
            await command.Received(1)
                .RunAsync(Arg.Any<CommandCall>(), Arg.Any<CancellationToken>());
        }
        else
        {
            answer.Facts.ShouldBeNull();
            answer.Refusal.ShouldNotBeNull();
            answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
            answer.Refusal.Sentence.ShouldBe("There is no command called 'a_command'.");
            await command.DidNotReceive()
                .RunAsync(Arg.Any<CommandCall>(), Arg.Any<CancellationToken>());
        }
    }

    [Theory]
    [MemberData(nameof(BadInputs))]
    public async Task RunAsync_InputMissingBlankOrUnknown_RefusesAsWrongInputAndNamesIt(
        IReadOnlyDictionary<string, string> inputs,
        string named)
    {
        var answer = await Catalogue(Fixed("a_command", new CommandInput("run", "The run.", true)))
            .RunAsync("a_command", inputs, Caller, CancellationToken.None);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
        answer.Refusal.Sentence.ShouldContain(named);
    }

    [Fact]
    public async Task RunAsync_CommandThrows_RefusesAsFailedAndLogsTheCommandAndTheCaller()
    {
        var logger = new RecordingLogger<CommandCatalogue>();

        var answer = await new CommandCatalogue(
            [new ThrowingCommand()], logger, new HeldResults()).RunAsync(
            "goes_wrong", new Dictionary<string, string>(), Caller, CancellationToken.None);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.Failed);
        answer.Refusal.Sentence.ShouldBe("The tool went wrong while answering.");
        logger.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Error
            && entry.Message.Contains("goes_wrong", StringComparison.Ordinal)
            && entry.Message.Contains(Caller.Id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_AnswerAtTheLimit_AnswersItWhole()
    {
        var answer = await Catalogue(Fixed("a_command", AnswerOfLength(HeldResults.Limit)))
            .RunAsync("a_command", new Dictionary<string, string>(), Caller, CancellationToken.None);

        answer.Facts.ShouldNotBeOfType<HeldPart>();
        answer.Json().Length.ShouldBe(HeldResults.Limit);
    }

    [Fact]
    public async Task RunAsync_AnswerOneCharacterOverTheLimit_AnswersAReceipt()
    {
        var answer = await Catalogue(Fixed("a_command", AnswerOfLength(HeldResults.Limit + 1)))
            .RunAsync("a_command", new Dictionary<string, string>(), Caller, CancellationToken.None);

        answer.Facts.ShouldBeOfType<HeldPart>();
    }

    [Fact]
    public async Task RunAsync_AnswerOverTheLimit_AnswersAReceiptWithTheHandleTheSizeAndTheFirstPart()
    {
        var whole = AnswerOfLength(HeldResults.Limit + 1).Json();

        var answer = await Catalogue(Fixed("a_command", AnswerOfLength(HeldResults.Limit + 1)))
            .RunAsync("a_command", new Dictionary<string, string>(), Caller, CancellationToken.None);

        var facts = JsonNode.Parse(answer.Json())!["facts"]!;

        facts["held"]!.GetValue<bool>().ShouldBeTrue();
        facts["handle"]!.GetValue<string>().ShouldStartWith("held-");
        facts["size"]!.GetValue<int>().ShouldBe(whole.Length);
        facts["from"]!.GetValue<int>().ShouldBe(0);
        facts["text"]!.GetValue<string>().ShouldBe(whole[..HeldResults.PartLength]);
        facts["next"]!.GetValue<int>().ShouldBe(HeldResults.PartLength);
    }

    [Fact]
    public async Task RunAsync_AnswerOverTheLimit_HoldsTheWholeWrittenAnswerForTheCaller()
    {
        var held = new HeldResults();
        var whole = AnswerOfLength(HeldResults.Limit + 1).Json();

        var answer = await Catalogue(held, Fixed("a_command", AnswerOfLength(HeldResults.Limit + 1)))
            .RunAsync("a_command", new Dictionary<string, string>(), Caller, CancellationToken.None);

        var handle = JsonNode.Parse(answer.Json())!["facts"]!["handle"]!.GetValue<string>();

        held.Find(Caller.Id, handle).ShouldBe(whole);
    }

    [Fact]
    public async Task RunAsync_RefusalWithAVeryLongSentence_IsNeverHeld()
    {
        var sentence = new string('x', HeldResults.Limit + 100);

        var answer = await Catalogue(Fixed("a_command", CommandAnswer.Refused(RefusalKind.WrongInput, sentence)))
            .RunAsync("a_command", new Dictionary<string, string>(), Caller, CancellationToken.None);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Sentence.ShouldBe(sentence);
    }

    [Fact]
    public async Task RunAsync_FactsThatCannotBeWritten_RefusesAsFailed()
    {
        var answer = await Catalogue(Fixed("a_command", CommandAnswer.Of(new Unwritable())))
            .RunAsync("a_command", new Dictionary<string, string>(), Caller, CancellationToken.None);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.Failed);
    }

    private static CommandCatalogue Catalogue(params ICommand[] commands) =>
        new(commands, NullLogger<CommandCatalogue>.Instance, new HeldResults());

    private static CommandCatalogue Catalogue(HeldResults held, params ICommand[] commands) =>
        new(commands, NullLogger<CommandCatalogue>.Instance, held);

    private static CommandAnswer AnswerOfLength(int writtenLength)
    {
        var empty = CommandAnswer.Of(new { text = "" }).Json().Length;

        return CommandAnswer.Of(new { text = new string('a', writtenLength - empty) });
    }

    private static ICommand Fixed(string name, params CommandInput[] inputs) =>
        Fixed(name, CommandAnswer.Of(new { }), inputs);

    private static ICommand FixedForChats(string name, string place, params CommandInput[] inputs)
    {
        var command = Substitute.For<ICommand>();

        command.Description.Returns(new CommandDescription(
            name, $"{name} answers something.", CommandGroup.Read, inputs, place));
        command.RunAsync(Arg.Any<CommandCall>(), Arg.Any<CancellationToken>())
            .Returns(CommandAnswer.Of(new { }));

        return command;
    }

    private static ICommand Fixed(string name, CommandAnswer answer, params CommandInput[] inputs)
    {
        var command = Substitute.For<ICommand>();

        command.Description.Returns(new CommandDescription(
            name, $"{name} answers something.", CommandGroup.Read, inputs));
        command.RunAsync(Arg.Any<CommandCall>(), Arg.Any<CancellationToken>()).Returns(answer);

        return command;
    }

    private sealed class ThrowingCommand : ICommand
    {
        public CommandDescription Description { get; } = new(
            "goes_wrong", "Goes wrong.", CommandGroup.Act, []);

        public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The command went wrong.");
    }

    private sealed class Unwritable
    {
        public string Broken => throw new InvalidOperationException("These facts cannot be written.");
    }
}
