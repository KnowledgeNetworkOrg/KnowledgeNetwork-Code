using System.Text;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Mcp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Mcp;

public sealed partial class McpServerTests
{
    private const string Version2026 = "2026-07-28";

    [Theory]
    [InlineData("none")]
    [InlineData("wrong")]
    [InlineData("no-scheme")]
    [InlineData("basic")]
    [InlineData("withdrawn")]
    public async Task AnswerAsync_NoKnownSecret_Answers401WithNoBody(string kind)
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var withdrawn = callers.Make("Withdrawn");

        callers.Withdraw(withdrawn.Caller.Id);

        var authorization = kind switch
        {
            "none" => null,
            "wrong" => $"Bearer knc_{new string('0', 64)}",
            "no-scheme" => made.Secret,
            "basic" => $"Basic {made.Secret}",
            _ => $"Bearer {withdrawn.Secret}",
        };
        var server = Server(callers).Server;

        var reply = await server.AnswerAsync(authorization, ToolsList(), CancellationToken.None);

        reply.Status.ShouldBe(401);
        reply.Body.ShouldBeNull();
    }

    [Theory]
    [InlineData("bearer {0}")]
    [InlineData("  BEARER   {0}  ")]
    public async Task AnswerAsync_BearerInAnotherCaseOrWithSpacesAround_FindsTheCaller(string format)
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var server = Server(callers).Server;

        var reply = await server.AnswerAsync(
            string.Format(format, made.Secret), ToolsList(), CancellationToken.None);

        reply.Status.ShouldBe(200);
        Tools(reply).Select(tool => tool!["name"]!.GetValue<string>()).ShouldContain("echo");
    }

    [Fact]
    public async Task AnswerAsync_CallOfAnUnknownName_LogsUnknownCommand()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var log = new RecordingLogger<McpServer>();
        var server = Server(callers, log).Server;

        var reply = await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsCall("missing", """{"x":1}"""), CancellationToken.None);

        reply.Status.ShouldBe(200);
        ResultOf(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        log.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("(unknown command)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnswerAsync_NoSecretAndUnreadableBody_Answers401()
    {
        using var folder = new TempFolder();
        var server = Server(Callers(folder)).Server;

        var reply = await server.AnswerAsync(
            null, new McpRequest("not json"), CancellationToken.None);

        reply.Status.ShouldBe(401);
        reply.Body.ShouldBeNull();
    }

    [Fact]
    public async Task AnswerAsync_ToolsList_OffersOnlyReadCommandsWithTheirInputs()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var server = Server(callers).Server;

        var reply = await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsList(), CancellationToken.None);

        var tools = Tools(reply);

        tools.Select(tool => tool!["name"]!.GetValue<string>())
            .ShouldNotContain("act_thing");

        var echo = tools.Single(tool => tool!["name"]!.GetValue<string>() == "echo");
        var schema = echo!["inputSchema"]!;

        schema["type"]!.GetValue<string>().ShouldBe("object");
        schema["additionalProperties"]!.GetValue<bool>().ShouldBeFalse();
        schema["properties"]!["text"]!["type"]!.GetValue<string>().ShouldBe("string");
        schema["properties"]!["text"]!["description"]!.GetValue<string>()
            .ShouldBe("The text to echo.");
        schema["required"]!.AsArray().Select(input => input!.GetValue<string>()).ShouldBe(["text"]);
    }

    [Fact]
    public async Task AnswerAsync_ToolsCall_AnswersTheCommandsFacts()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var server = Server(callers).Server;

        var reply = await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsCall("echo", """{"text":"hello"}"""), CancellationToken.None);

        ResultOf(reply)["isError"].ShouldBeNull();
        FactsOf(reply)["echoed"]!.GetValue<string>().ShouldBe("hello");
    }

    [Fact]
    public async Task AnswerAsync_UnknownNameWithArgumentsThatAreNotText_RefusesAsNoSuchThing()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var server = Server(callers).Server;

        var reply = await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsCall("missing", """{"x":1}"""), CancellationToken.None);

        var refusal = RefusalOf(reply);
        var sentence = refusal["sentence"]!.GetValue<string>();

        sentence.ShouldContain("There is no command called 'missing'.", Case.Sensitive);
        sentence.ShouldNotContain("must be text", Case.Sensitive);
    }

    [Fact]
    public async Task AnswerAsync_CallOfACommandOfAnotherGroup_RefusesAsNoSuchThing()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var server = Server(callers).Server;

        var reply = await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsCall("act_thing", "{}"), CancellationToken.None);

        RefusalOf(reply)["sentence"]!.GetValue<string>()
            .ShouldContain("There is no command called 'act_thing'.", Case.Sensitive);
        ResultOf(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Theory]
    [InlineData("""{"text":1}""", "The input 'text' must be text.")]
    [InlineData("[1]", "The inputs must be named fields.")]
    public async Task AnswerAsync_ArgumentThatIsNotText_RefusesAsWrongInput(string arguments, string sentence)
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var server = Server(callers).Server;

        var reply = await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsCall("echo", arguments), CancellationToken.None);

        RefusalOf(reply)["sentence"]!.GetValue<string>().ShouldContain(sentence, Case.Sensitive);
        ResultOf(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task AnswerAsync_Refusal_IsMarkedAsAnError()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var server = Server(callers).Server;

        var reply = await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsCall("echo", "{}"), CancellationToken.None);

        RefusalOf(reply)["sentence"]!.GetValue<string>()
            .ShouldContain("The input 'text' is required.", Case.Sensitive);
        ResultOf(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task AnswerAsync_Call_HandsTheCommandTheCallersIdAndName()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var (server, echo) = Server(callers);

        await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsCall("echo", """{"text":"hello"}"""), CancellationToken.None);

        echo.LastCall.ShouldNotBeNull();
        echo.LastCall.Caller.Id.ShouldBe(made.Caller.Id);
        echo.LastCall.Caller.Name.ShouldBe("Claude Code");
    }

    [Fact]
    public async Task AnswerAsync_Call_LogsTheCallerAndTheCommandAndNeverTheInputs()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var log = new RecordingLogger<McpServer>();
        var server = Server(callers, log).Server;
        const string Input = "the-secret-word";

        await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsCall("echo", $$"""{"text":"{{Input}}"}"""), CancellationToken.None);

        log.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains(made.Caller.Id, StringComparison.Ordinal)
            && entry.Message.Contains("Claude Code", StringComparison.Ordinal)
            && entry.Message.Contains("echo", StringComparison.Ordinal));
        log.Entries.ShouldAllBe(entry => !entry.Message.Contains(Input, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnswerAsync_ToolsCall_BigAnswerGivesAReceiptThatTheNextCallPages()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");
        var held = new HeldResults();
        var catalogue = new CommandCatalogue(
            [new BigCommand(), new MoreOfAHeldResult(held)],
            NullLogger<CommandCatalogue>.Instance,
            held);
        var server = new McpServer(catalogue, callers, NullLogger<McpServer>.Instance);
        var whole = CommandAnswer.Of(new { text = new string('a', HeldResults.Limit) }).Json();

        var first = await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsCall("big_answer", "{}"), CancellationToken.None);

        ResultOf(first)["isError"].ShouldBeNull();

        var receipt = FactsOf(first);

        receipt["held"]!.GetValue<bool>().ShouldBeTrue();

        var handle = receipt["handle"]!.GetValue<string>();
        var joined = new StringBuilder(receipt["text"]!.GetValue<string>());
        int? next = receipt["next"] is null ? null : receipt["next"]!.GetValue<int>();

        while (next is not null)
        {
            var reply = await server.AnswerAsync(
                $"Bearer {made.Secret}",
                ToolsCall("more_of_a_held_result", $$"""{"handle":"{{handle}}","from":"{{next}}"}"""),
                CancellationToken.None);

            var part = FactsOf(reply);

            part["from"]!.GetValue<int>().ShouldBe(next.Value);
            joined.Append(part["text"]!.GetValue<string>());
            next = part["next"] is null ? null : part["next"]!.GetValue<int>();
        }

        joined.ToString().ShouldBe(whole);

        var list = await server.AnswerAsync(
            $"Bearer {made.Secret}", ToolsList(), CancellationToken.None);

        Tools(list).Select(tool => tool!["name"]!.GetValue<string>())
            .ShouldContain("more_of_a_held_result");
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyOpen_AnswersToolsList()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();

        using var key = chatKeys.Open("one", "card", _ => { });
        var server = Server(callers, chatKeys: chatKeys).Server;

        var reply = await server.AnswerAsync(
            $"Bearer {key.Secret}", ToolsList(), CancellationToken.None);

        reply.Status.ShouldBe(200);
        Tools(reply).Select(tool => tool!["name"]!.GetValue<string>()).ShouldContain("echo");
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyDropped_Answers401()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var key = chatKeys.Open("one", "card", _ => { });
        var server = Server(callers, chatKeys: chatKeys).Server;

        key.Dispose();

        var reply = await server.AnswerAsync(
            $"Bearer {key.Secret}", ToolsList(), CancellationToken.None);

        reply.Status.ShouldBe(401);
        reply.Body.ShouldBeNull();
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyOpen_GivesTheCommandAChatCaller()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();

        using var key = chatKeys.Open("one", "board", _ => { });
        var (server, echo) = Server(callers, chatKeys: chatKeys);

        await server.AnswerAsync(
            $"Bearer {key.Secret}",
            ToolsCall("echo", """{"text":"hello"}"""),
            CancellationToken.None);

        echo.LastCall.ShouldNotBeNull();
        echo.LastCall.Caller.Id.ShouldBe("chat-one");
        echo.LastCall.Caller.Kind.ShouldBe(CallerKind.Chat);
        echo.LastCall.Caller.ChatPlaceKind.ShouldBe("board");
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyOpen_RecordsAnAnsweredCall()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var recorded = new List<McpCallMade>();

        using var key = chatKeys.Open("one", "card", recorded.Add);
        var server = Server(callers, chatKeys: chatKeys).Server;

        await server.AnswerAsync(
            $"Bearer {key.Secret}",
            ToolsCall("echo", """{"text":"hello"}"""),
            CancellationToken.None);

        recorded.ShouldBe([new McpCallMade("echo", Refused: false)]);
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyOpenAndCommandUnknown_RecordsARefusedCall()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var recorded = new List<McpCallMade>();

        using var key = chatKeys.Open("one", "card", recorded.Add);
        var server = Server(callers, chatKeys: chatKeys).Server;

        await server.AnswerAsync(
            $"Bearer {key.Secret}", ToolsCall("missing", """{"x":1}"""), CancellationToken.None);

        recorded.ShouldBe([new McpCallMade("(unknown command)", Refused: true)]);
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyOpenAndInputsWrong_RecordsARefusedCall()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var recorded = new List<McpCallMade>();

        using var key = chatKeys.Open("one", "card", recorded.Add);
        var server = Server(callers, chatKeys: chatKeys).Server;

        await server.AnswerAsync(
            $"Bearer {key.Secret}", ToolsCall("echo", "{}"), CancellationToken.None);

        recorded.ShouldBe([new McpCallMade("echo", Refused: true)]);
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyOpenAndCommandFails_RecordsARefusedCall()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var recorded = new List<McpCallMade>();

        using var key = chatKeys.Open("one", "card", recorded.Add);
        var server = Server(callers, chatKeys: chatKeys).Server;

        await server.AnswerAsync(
            $"Bearer {key.Secret}", ToolsCall("goes_wrong", "{}"), CancellationToken.None);

        recorded.ShouldBe([new McpCallMade("goes_wrong", Refused: true)]);
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyOpen_RecordsCallsInTheOrderTheyWereAnswered()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var recorded = new List<McpCallMade>();

        using var key = chatKeys.Open("one", "card", recorded.Add);
        var server = Server(callers, chatKeys: chatKeys).Server;

        await server.AnswerAsync(
            $"Bearer {key.Secret}",
            ToolsCall("echo", """{"text":"hello"}"""),
            CancellationToken.None);
        await server.AnswerAsync(
            $"Bearer {key.Secret}", ToolsCall("missing", "{}"), CancellationToken.None);
        await server.AnswerAsync(
            $"Bearer {key.Secret}", ToolsCall("goes_wrong", "{}"), CancellationToken.None);

        recorded.ShouldBe(
        [
            new McpCallMade("echo", Refused: false),
            new McpCallMade("(unknown command)", Refused: true),
            new McpCallMade("goes_wrong", Refused: true),
        ]);
    }

    [Fact]
    public async Task AnswerAsync_BigAnswerOfOneTurn_IsFoundByTheNextTurnOfTheSameChat()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var held = new HeldResults();
        var catalogue = new CommandCatalogue(
            [new BigCommand(), new MoreOfAHeldResult(held)],
            NullLogger<CommandCatalogue>.Instance,
            held);
        var server = new McpServer(catalogue, callers, NullLogger<McpServer>.Instance, chatKeys);
        var first = chatKeys.Open("one", "card", _ => { });

        var reply = await server.AnswerAsync(
            $"Bearer {first.Secret}", ToolsCall("big_answer", "{}"), CancellationToken.None);

        var receipt = FactsOf(reply);
        var handle = receipt["handle"]!.GetValue<string>();
        var whole = CommandAnswer.Of(new { text = new string('a', HeldResults.Limit) }).Json();

        first.Dispose();

        using var second = chatKeys.Open("one", "card", _ => { });

        var joined = new StringBuilder(receipt["text"]!.GetValue<string>());
        var next = receipt["next"] is null ? (int?)null : receipt["next"]!.GetValue<int>();

        while (next is not null)
        {
            var part = await server.AnswerAsync(
                $"Bearer {second.Secret}",
                ToolsCall(
                    "more_of_a_held_result",
                    $$"""{"handle":"{{handle}}","from":"{{next}}"}"""),
                CancellationToken.None);

            var facts = FactsOf(part);

            facts["from"]!.GetValue<int>().ShouldBe(next.Value);
            joined.Append(facts["text"]!.GetValue<string>());
            next = facts["next"] is null ? (int?)null : facts["next"]!.GetValue<int>();
        }

        joined.ToString().ShouldBe(whole);
    }

    [Fact]
    public async Task AnswerAsync_TwoChatsOpen_BigAnswerOfOneIsNotFoundByTheOther()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var held = new HeldResults();
        var catalogue = new CommandCatalogue(
            [new BigCommand(), new MoreOfAHeldResult(held)],
            NullLogger<CommandCatalogue>.Instance,
            held);
        var server = new McpServer(catalogue, callers, NullLogger<McpServer>.Instance, chatKeys);

        using var one = chatKeys.Open("one", "card", _ => { });
        using var two = chatKeys.Open("two", "card", _ => { });

        var reply = await server.AnswerAsync(
            $"Bearer {one.Secret}", ToolsCall("big_answer", "{}"), CancellationToken.None);
        var handle = FactsOf(reply)["handle"]!.GetValue<string>();

        var part = await server.AnswerAsync(
            $"Bearer {two.Secret}",
            ToolsCall("more_of_a_held_result", $$"""{"handle":"{{handle}}"}"""),
            CancellationToken.None);

        RefusalOf(part)["sentence"]!.GetValue<string>()
            .ShouldContain("There is no held result", Case.Sensitive);
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyOpen_LogNamesTheChatAndNotTheKey()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var log = new RecordingLogger<McpServer>();

        using var key = chatKeys.Open("distinctive-chat", "card", _ => { });
        var server = Server(callers, log, chatKeys).Server;

        await server.AnswerAsync(
            $"Bearer {key.Secret}",
            ToolsCall("echo", """{"text":"hello"}"""),
            CancellationToken.None);

        log.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Information
            && entry.Message.Contains("chat-distinctive-chat", StringComparison.Ordinal)
            && entry.Message.Contains("Chat distinctive-chat", StringComparison.Ordinal));
        var hex = key.Secret[4..];
        log.Entries.ShouldAllBe(entry => !entry.Message.Contains(key.Secret, StringComparison.Ordinal));
        log.Entries.ShouldAllBe(entry => !entry.Message.Contains(hex, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnswerAsync_ChatKeyCallbackThrows_StillAnswersTheCall()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();

        using var key = chatKeys.Open(
            "one", "card", _ => throw new InvalidOperationException("The record failed."));
        var server = Server(callers, chatKeys: chatKeys).Server;

        var reply = await server.AnswerAsync(
            $"Bearer {key.Secret}",
            ToolsCall("echo", """{"text":"hello"}"""),
            CancellationToken.None);

        ResultOf(reply)["isError"].ShouldBeNull();
        FactsOf(reply)["echoed"]!.GetValue<string>().ShouldBe("hello");
    }

    [Fact]
    public async Task AnswerAsync_ApplicationSecretWithChatKeysRegistered_StillAnswersAsAnApplication()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var recorded = new List<McpCallMade>();
        var made = callers.Make("Claude Code");

        using var key = chatKeys.Open("one", "card", recorded.Add);
        var (server, echo) = Server(callers, chatKeys: chatKeys);

        await server.AnswerAsync(
            $"Bearer {made.Secret}",
            ToolsCall("echo", """{"text":"hello"}"""),
            CancellationToken.None);

        echo.LastCall.ShouldNotBeNull();
        echo.LastCall.Caller.Kind.ShouldBe(CallerKind.AiApplication);
        echo.LastCall.Caller.ChatPlaceKind.ShouldBeNull();
        recorded.ShouldBeEmpty();
    }

    private static McpCallers Callers(TempFolder folder) =>
        new(
            KnowledgeNetworkCode.Orchestration.Startup.DataFolder.Resolve(folder.Path),
            TimeProvider.System,
            NullLogger<McpCallers>.Instance);

    private static (McpServer Server, EchoCommand Echo) Server(
        McpCallers callers,
        ILogger<McpServer>? log = null,
        ChatKeys? chatKeys = null)
    {
        var echo = new EchoCommand();
        var catalogue = new CommandCatalogue(
            [echo, new ActCommand(), new ThrowingCommand()],
            NullLogger<CommandCatalogue>.Instance,
            new HeldResults());

        return (new McpServer(catalogue, callers, log ?? NullLogger<McpServer>.Instance, chatKeys), echo);
    }

    private static McpRequest ToolsList() =>
        new(
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""",
            Version2026,
            "tools/list",
            null);

    private static McpRequest ToolsCall(string name, string? arguments)
    {
        var @params = new JsonObject
        {
            ["_meta"] = new JsonObject { ["io.modelcontextprotocol/protocolVersion"] = Version2026 },
            ["name"] = name,
        };

        if (arguments is not null)
        {
            @params["arguments"] = JsonNode.Parse(arguments);
        }

        var body = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = @params,
        };

        return new McpRequest(body.ToJsonString(), Version2026, "tools/call", name);
    }

    private static JsonArray Tools(McpReply reply) => ResultOf(reply)["tools"]!.AsArray();

    private static JsonNode ResultOf(McpReply reply) => JsonNode.Parse(reply.Body!)!["result"]!;

    private static string TextOf(McpReply reply) =>
        ResultOf(reply)["content"]![0]!["text"]!.GetValue<string>();

    private static JsonNode RefusalOf(McpReply reply) => JsonNode.Parse(TextOf(reply))!["refused"]!;

    private static JsonNode FactsOf(McpReply reply) =>
        JsonNode.Parse(TextOf(reply))!["facts"]!;

    private sealed class EchoCommand : ICommand
    {
        public CommandDescription Description { get; } = new(
            "echo",
            "Echoes its input.",
            CommandGroup.Read,
            [new CommandInput("text", "The text to echo.", true)]);

        public CommandCall? LastCall { get; private set; }

        public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken)
        {
            LastCall = call;

            return Task.FromResult(CommandAnswer.Of(new { echoed = call.Inputs["text"] }));
        }
    }

    private sealed class ActCommand : ICommand
    {
        public CommandDescription Description { get; } = new(
            "act_thing",
            "Changes something.",
            CommandGroup.Act,
            [new CommandInput("run", "The run's id.", true)]);

        public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken) =>
            Task.FromResult(CommandAnswer.Of(new { }));
    }

    private sealed class ThrowingCommand : ICommand
    {
        public CommandDescription Description { get; } = new(
            "goes_wrong",
            "Goes wrong.",
            CommandGroup.Read,
            []);

        public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The command went wrong.");
    }

    private sealed class BigCommand : ICommand
    {
        public CommandDescription Description { get; } = new(
            "big_answer",
            "Answers a long text.",
            CommandGroup.Read,
            []);

        public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken) =>
            Task.FromResult(CommandAnswer.Of(new { text = new string('a', HeldResults.Limit) }));
    }
}
