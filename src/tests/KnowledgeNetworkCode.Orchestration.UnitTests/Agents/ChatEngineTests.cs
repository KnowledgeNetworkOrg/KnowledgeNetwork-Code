using System.Runtime.CompilerServices;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>The engine: which agent it reaches, what it refuses, and what it passes up.</summary>
public sealed class ChatEngineTests
{
    private const string Address = "http://127.0.0.1:5000/mcp";

    private const string Secret = "knc_0123456789abcdef";

    public static TheoryData<string, string> ChatRows => new()
    {
        { "claude", "claude" },
        { "opencode", "/pretend/opencode" },
        { " Claude ", "claude" },
        { "OPENCODE", "/pretend/opencode" },
    };

    public static TheoryData<string> SessionNames => new()
    {
        "",
        " ",
        "-x",
        "a b",
        "../x",
        new string('a', 201),
    };

    public static TheoryData<AgentOutcome, string> BadEndings => new()
    {
        { AgentOutcome.Failed, "The agent stopped before it finished its reply." },
        { AgentOutcome.OutOfAllowance, "The agent has used up its allowance for now." },
        { AgentOutcome.TimedOut, "The agent took too long and was stopped." },
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SendAsync_AgentNotNamed_RefusesAsNoAgentNamed(string? agent)
    {
        var registry = Substitute.For<IAgentHarnessRegistry>();
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(registry, folder, out _);

        var events = await Read(engine.SendAsync(agent, Request()));

        var refused = events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>();

        refused.Outcome.ShouldBe(AgentOutcome.CouldNotRun);
        refused.Text.ShouldBe("No agent was named.");
        registry.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task SendAsync_UnknownAgent_RefusesNamingOnlyWhatWasTyped()
    {
        var registry = Registry(Substitute.For<IAgentHarness>());
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(registry, folder, out _);

        var events = await Read(engine.SendAsync("codex", Request()));

        var refused = events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>();

        refused.Text.ShouldBe("There is no agent called 'codex' that this tool can chat with.");
        refused.Text.ShouldNotContain("claude", Case.Insensitive);
        refused.Text.ShouldNotContain("opencode", Case.Insensitive);
    }

    [Theory]
    [MemberData(nameof(ChatRows))]
    public async Task SendAsync_AgentNamed_ReachesItsOwnProgram(string agent, string program)
    {
        using var home = new TempFolder("kn-agent-");
        using var folder = new TempFolder("kn-chat-");
        var process = new CapturedStreamingProcessRunner();
        var registry = new AgentHarnessRegistry(
            new ClaudeCodeHarness(
                process,
                new ProcessRunner(),
                Options.Create(new AgentOptions()),
                NullLogger<ClaudeCodeHarness>.Instance),
            new OpencodeHarness(
                process,
                new ProcessRunner(),
                Options.Create(new OpencodeOptions { Executable = "/pretend/opencode", HomeFolder = home.Path }),
                NullLogger<OpencodeHarness>.Instance));
        var engine = Engine(registry, folder, out _);

        var events = await Read(engine.SendAsync(agent, Request()));

        process.Launched!.FileName.ShouldBe(program);
        events.ShouldNotBeEmpty();
        events[^1].ShouldBeOfType<AgentRunFinished>().Outcome.ShouldBe(AgentOutcome.Failed);
    }

    [Fact]
    public async Task SendAsync_AgentThatCannotChat_RefusesByName()
    {
        var plain = Substitute.For<IAgentHarness>();
        var registry = Substitute.For<IAgentHarnessRegistry>();
        registry.Supports("plain").Returns(true);
        registry.Get("plain").Returns(plain);

        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(registry, folder, out _);

        var events = await Read(engine.SendAsync("plain", Request()));

        var refused = events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>();

        refused.Text.ShouldBe("The agent 'plain' cannot be used for chat.");
        plain.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n")]
    public async Task SendAsync_MessageBlank_RefusesWithoutStarting(string message)
    {
        var (harness, chat) = Replying(End());
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync("claude", Request(message: message)));

        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Text
            .ShouldBe("There is no message to send.");
        chat.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a b")]
    [InlineData("-x")]
    public async Task SendAsync_ModelNotUsable_RefusesWithoutStarting(string model)
    {
        var (harness, chat) = Replying(End());
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync("claude", Request(model: model)));

        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Text
            .ShouldBe("The model name is not valid.");
        chat.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("mcp")]
    [InlineData("/mcp")]
    [InlineData("http://")]
    [InlineData("ftp://127.0.0.1/mcp")]
    [InlineData("http://example.com/mcp")]
    [InlineData("https://10.0.0.5/mcp")]
    public async Task SendAsync_AddressNotOnThisComputer_RefusesWithoutStarting(string address)
    {
        var (harness, chat) = Replying(End());
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync("claude", Request(address: address)));

        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Text
            .ShouldBe("The address of the tool's commands is not a web address on this computer.");
        chat.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SendAsync_SecretBlank_RefusesWithoutStarting(string secret)
    {
        var (harness, chat) = Replying(End());
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync("claude", Request(secret: secret)));

        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Text
            .ShouldBe("There is no secret to reach the tool's commands with.");
        chat.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(SessionNames))]
    public async Task SendAsync_SessionNameNotUsable_RefusesWithoutStarting(string session)
    {
        var (harness, chat) = Replying(End());
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync("claude", Request(resume: session)));

        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Text
            .ShouldBe("The session to continue is not a valid session name.");
        chat.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("codex", "", "", null, "There is no agent called 'codex' that this tool can chat with.")]
    [InlineData("claude", "", "", null, "There is no message to send.")]
    [InlineData("claude", "hello", "", "bad name", "There is no secret to reach the tool's commands with.")]
    public async Task SendAsync_SeveralThingsWrong_SaysTheFirstOneListed(
        string agent, string message, string secret, string? session, string sentence)
    {
        var (harness, _) = Replying(End());
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync(agent, Request(message: message, secret: secret, resume: session)));

        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Text.ShouldBe(sentence);
    }

    [Fact]
    public async Task SendAsync_FolderAlreadyExists_UsesItAndLeavesWhatIsInIt()
    {
        using var folder = new TempFolder("kn-chat-");
        var data = DataFolder.Resolve(folder.Path);
        Directory.CreateDirectory(data.ChatFolder);
        var kept = Path.Combine(data.ChatFolder, "kept.txt");
        await File.WriteAllTextAsync(kept, "kept");

        ChatTurn? given = null;
        var (harness, _) = Chatting((turn, _) =>
        {
            given = turn;
            return Stream([End()]);
        });
        var engine = Engine(Registry(harness), folder, out _);

        await Read(engine.SendAsync("claude", Request()));

        given!.Folder.ShouldBe(data.ChatFolder);
        File.Exists(kept).ShouldBeTrue();
        File.ReadAllText(kept).ShouldBe("kept");
    }

    [Fact]
    public async Task SendAsync_FolderPathIsAFile_RefusesInFixedWords()
    {
        using var folder = new TempFolder("kn-chat-");
        var data = DataFolder.Resolve(folder.Path);
        await File.WriteAllTextAsync(data.ChatFolder, "not a folder");

        var (harness, chat) = Replying(End());
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync("claude", Request()));

        var refused = events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>();

        refused.Text.ShouldBe("The chat folder could not be made.");
        refused.Text.ShouldNotContain(folder.Path, Case.Sensitive);
        chat.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task SendAsync_NewSession_StartsTheMessageWithTheOpening()
    {
        var turns = new List<ChatTurn>();
        var (harness, _) = Chatting((turn, _) =>
        {
            turns.Add(turn);
            return Stream([End()]);
        });
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        await Read(engine.SendAsync("claude", Request(message: "first")));
        await Read(engine.SendAsync("claude", Request(message: "second")));

        turns.Count.ShouldBe(2);
        turns[0].Message.ShouldBe(ChatEngine.Opening + "\n\n" + "first");
        turns[1].Message.ShouldBe(ChatEngine.Opening + "\n\n" + "second");
        turns[0].ResumeSessionId.ShouldBeNull();
        turns[1].ResumeSessionId.ShouldBeNull();
    }

    [Fact]
    public async Task SendAsync_SessionGiven_SendsTheMessageAloneAndTheSessionName()
    {
        ChatTurn? given = null;
        var (harness, _) = Chatting((turn, _) =>
        {
            given = turn;
            return Stream([End()]);
        });
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        await Read(engine.SendAsync("claude", Request(message: "and then?", resume: "ses_abc-1")));

        given!.Message.ShouldBe("and then?");
        given.Message.ShouldNotContain(ChatEngine.Opening, Case.Sensitive);
        given.ResumeSessionId.ShouldBe("ses_abc-1");
    }

    [Fact]
    public async Task SendAsync_Always_HandsTheAgentTheFolderTheLimitAndTheValues()
    {
        ChatTurn? given = null;
        var (harness, _) = Chatting((turn, _) =>
        {
            given = turn;
            return Stream([End()]);
        });
        using var folder = new TempFolder("kn-chat-");
        var data = DataFolder.Resolve(folder.Path);
        var engine = new ChatEngine(Registry(harness), data, new KeepingLogger<ChatEngine>());

        await Read(engine.SendAsync(
            "claude",
            Request(model: " sonnet ", address: " http://localhost:5000/mcp ", secret: " secret ")));

        given!.Folder.ShouldBe(data.ChatFolder);
        given.Timeout.ShouldBe(ChatEngine.TimeLimit);
        ChatEngine.TimeLimit.ShouldBe(TimeSpan.FromMinutes(10));
        given.Model.ShouldBe("sonnet");
        given.McpAddress.ShouldBe("http://localhost:5000/mcp");
        given.Secret.ShouldBe("secret");
    }

    [Theory]
    [InlineData(" high ", "high")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    public async Task SendAsync_EffortGiven_HandsItTrimmedToTheAgent(string? effort, string? expected)
    {
        ChatTurn? given = null;
        var (harness, _) = Chatting((turn, _) =>
        {
            given = turn;
            return Stream([End()]);
        });
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out var log);

        await Read(engine.SendAsync("claude", Request(effort: effort)));

        given!.Effort.ShouldBe(expected);
        log.Entries.ShouldNotContain(entry => entry.Level == LogLevel.Warning);
    }

    [Theory]
    [InlineData("hi gh")]
    [InlineData("-x")]
    [InlineData("--effort")]
    public async Task SendAsync_EffortNotUsable_LeavesItOffAndWarnsOnce(string effort)
    {
        ChatTurn? given = null;
        var (harness, _) = Chatting((turn, _) =>
        {
            given = turn;
            return Stream([End()]);
        });
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out var log);

        var events = await Read(engine.SendAsync("claude", Request(effort: effort)));

        events.ShouldNotBeEmpty();
        given!.Effort.ShouldBeNull();
        log.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(1);
    }

    [Fact]
    public async Task SendAsync_AgentDoesMuch_PassesUpOnlyTheStartTheReplyAndTheEnd()
    {
        var start = new AgentRunStarted("sonnet", "ses_1", 11);
        var usage = new AgentUsage(4, 387, 5507, 5858, 107, TimeSpan.FromMilliseconds(3221));
        var end = new AgentRunFinished(AgentOutcome.Succeeded, "done", TimeSpan.FromSeconds(3), 3, 0.02m, "ses_1", usage);

        var (harness, _) = Chatting((_, _) => Stream(
        [
            start,
            new AgentThought("thinking"),
            new AgentUsedTool("Bash", "ls"),
            new AgentToolReturned("output", false),
            new AgentRefused("no"),
            new AgentAllowance(0.1, 0.2),
            new AgentTrouble("trouble"),
            new AgentSaid("first"),
            new AgentSaid("second"),
            end,
        ]));
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync("claude", Request()));

        events.ShouldBe(new AgentEvent[] { start, new AgentSaid("first"), new AgentSaid("second"), end });

        var finished = events.OfType<AgentRunFinished>().ShouldHaveSingleItem();

        finished.Usage.ShouldBe(usage);
        finished.SessionId.ShouldBe("ses_1");
    }

    [Theory]
    [MemberData(nameof(BadEndings))]
    public async Task SendAsync_AgentEndsBadly_SaysFixedWordsNotItsOwn(AgentOutcome outcome, string sentence)
    {
        var usage = new AgentUsage(1, 2, 3, 4, 5, TimeSpan.FromSeconds(1));
        var end = new AgentRunFinished(
            outcome, @"C:\marker\agent.exe crashed: stack trace", TimeSpan.FromSeconds(9), 4, 0.5m, "ses_x", usage);
        var (harness, _) = Replying(end);
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out var log);

        var events = await Read(engine.SendAsync("claude", Request()));

        var finished = events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>();

        finished.Outcome.ShouldBe(outcome);
        finished.Text.ShouldBe(sentence);
        finished.Text.ShouldNotContain("marker", Case.Sensitive);
        finished.Duration.ShouldBe(end.Duration);
        finished.Turns.ShouldBe(4);
        finished.SizeInDollars.ShouldBe(0.5m);
        finished.Usage.ShouldBe(usage);
        finished.SessionId.ShouldBe("ses_x");
        log.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("marker", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SendAsync_SessionFailsBeforeAnythingHappens_SaysTheSessionIsLost()
    {
        var end = new AgentRunFinished(AgentOutcome.Failed, "No conversation found", TimeSpan.Zero, 0, null, "ses_gone");
        var (harness, _) = Replying(end);
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync("claude", Request(resume: "ses_gone")));

        events.Count.ShouldBe(2);
        events[0].ShouldBeOfType<ChatSessionLost>();

        var finished = events[1].ShouldBeOfType<AgentRunFinished>();

        finished.Outcome.ShouldBe(AgentOutcome.Failed);
        finished.Text.ShouldBe("The agent could not continue that session.");
        finished.SessionId.ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendAsync_FailureThatIsNotALostSession_SaysNoSessionIsLost(bool gaveSession)
    {
        var end = new AgentRunFinished(AgentOutcome.Failed, "raw", TimeSpan.Zero, 0, null, "ses_x");
        var played = gaveSession ? new AgentEvent[] { new AgentSaid("hello"), end } : [end];
        var (harness, _) = Chatting((_, _) => Stream(played));
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var events = await Read(engine.SendAsync("claude", Request(resume: gaveSession ? "ses_x" : null)));

        events.OfType<ChatSessionLost>().ShouldBeEmpty();
        events.OfType<AgentRunFinished>().ShouldHaveSingleItem().Text
            .ShouldBe("The agent stopped before it finished its reply.");
    }

    [Fact]
    public async Task SendAsync_ProgramCannotBeStarted_SaysSoInFixedWords()
    {
        var (harness, _) = Chatting((_, _) =>
            Failing(new ProcessRunException(@"Could not start 'claude' at C:\marker")));
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out var log);

        var events = await Read(engine.SendAsync("claude", Request()));

        var finished = events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>();

        finished.Outcome.ShouldBe(AgentOutcome.CouldNotRun);
        finished.Text.ShouldBe(
            "The agent could not be started. It may not be installed on this computer, or a folder it needs could not be used.");
        finished.Text.ShouldNotContain("marker", Case.Sensitive);
        log.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("marker", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SendAsync_Cancelled_LetsTheCancellationThrough()
    {
        using var stop = new CancellationTokenSource();
        var (harness, _) = Chatting((_, token) => UntilCancelled(
            [new AgentSaid("first"), new AgentSaid("second"), End()], token));
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out _);

        var handed = new List<AgentEvent>();

        await Should.ThrowAsync<OperationCanceledException>(async () =>
        {
            await foreach (var next in engine.SendAsync("claude", Request(), stop.Token))
            {
                handed.Add(next);

                if (next is AgentSaid)
                {
                    stop.Cancel();
                }
            }
        });

        handed.OfType<AgentSaid>().ShouldHaveSingleItem().Text.ShouldBe("first");
        handed.OfType<AgentRunFinished>().ShouldBeEmpty();
    }

    [Fact]
    public async Task SendAsync_TwoChatsAtOnce_EachKeepsItsOwnSecretAndReply()
    {
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var firstHarness = Substitute.For<IAgentHarness, IChatAgent>();
        var firstChat = (IChatAgent)firstHarness;
        ChatTurn? firstTurn = null;
        firstChat.ChatAsync(Arg.Any<ChatTurn>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                firstTurn = call.Arg<ChatTurn>();
                return WaitingFor(secondStarted.Task, [new AgentSaid("A reply"), End(text: "A reply")]);
            });

        var secondHarness = Substitute.For<IAgentHarness, IChatAgent>();
        var secondChat = (IChatAgent)secondHarness;
        ChatTurn? secondTurn = null;
        secondChat.ChatAsync(Arg.Any<ChatTurn>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                secondTurn = call.Arg<ChatTurn>();
                secondStarted.TrySetResult();
                return Stream([new AgentSaid("B reply"), End(text: "B reply")]);
            });

        var registry = Substitute.For<IAgentHarnessRegistry>();
        registry.Supports("first").Returns(true);
        registry.Supports("second").Returns(true);
        registry.Get("first").Returns(firstHarness);
        registry.Get("second").Returns(secondHarness);

        using var folder = new TempFolder("kn-chat-");
        var engine = new ChatEngine(registry, DataFolder.Resolve(folder.Path), new KeepingLogger<ChatEngine>());

        var first = Read(engine.SendAsync("first", Request(message: "one", secret: "secret-one")));
        var second = Read(engine.SendAsync("second", Request(message: "two", secret: "secret-two")));

        var firstEvents = await first.WaitAsync(TestWaits.StuckAfter);
        var secondEvents = await second.WaitAsync(TestWaits.StuckAfter);

        firstTurn!.Secret.ShouldBe("secret-one");
        secondTurn!.Secret.ShouldBe("secret-two");
        firstEvents.OfType<AgentSaid>().ShouldHaveSingleItem().Text.ShouldBe("A reply");
        secondEvents.OfType<AgentSaid>().ShouldHaveSingleItem().Text.ShouldBe("B reply");
    }

    [Fact]
    public async Task SendAsync_AgentOutputCarriesTheSecret_NoLogLineOrEventHasIt()
    {
        var secret = "knc_" + new string('a', 64);
        var beginning = secret[..8];
        var raw = "plain " + secret
            + " kj " + new string('x', 112)
            + secret + new string('y', 40);
        var (harness, _) = Chatting((_, _) => Stream(
        [
            new AgentSaid("the secret is " + secret),
            new AgentTrouble("trouble with " + secret),
            new AgentRunFinished(AgentOutcome.Failed, raw, TimeSpan.Zero, 0, null, null),
        ]));
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out var log);

        var events = await Read(engine.SendAsync("claude", Request(secret: secret)));

        events.ShouldAllBe(next => !next.ToString()!.Contains(secret, StringComparison.Ordinal));
        events.ShouldAllBe(next => !next.ToString()!.Contains(beginning, StringComparison.Ordinal));
        events.OfType<AgentSaid>().ShouldHaveSingleItem().Text.ShouldBe("the secret is [secret]");
        events.OfType<AgentRunFinished>().ShouldHaveSingleItem().Text
            .ShouldBe("The agent stopped before it finished its reply.");

        log.Entries.ShouldNotBeEmpty();
        log.Entries.ShouldAllBe(entry => !entry.Message.Contains(secret, StringComparison.Ordinal));
        log.Entries.ShouldAllBe(entry => !entry.Message.Contains(beginning, StringComparison.Ordinal));

        // The escaped form differs from the plain one only when the secret holds a character JSON
        // escapes, so that branch is tried with a secret that does.
        var quoted = "knc_\"x\\y" + new string('d', 56);
        var escaped = JsonEncodedText.Encode(quoted).ToString();
        var (quotedHarness, _) = Chatting((_, _) => Stream(
        [
            new AgentRunFinished(
                AgentOutcome.Failed,
                "plain " + escaped + " json " + quoted + " tail",
                TimeSpan.Zero,
                0,
                null,
                null),
        ]));
        var quotedLog = new KeepingLogger<ChatEngine>();
        var quotedEngine = new ChatEngine(
            Registry(quotedHarness),
            DataFolder.Resolve(folder.Path),
            quotedLog);

        var quotedEvents = await Read(quotedEngine.SendAsync("claude", Request(secret: quoted)));

        quotedEvents.ShouldAllBe(next => !next.ToString()!.Contains(quoted, StringComparison.Ordinal));
        quotedEvents.ShouldAllBe(next => !next.ToString()!.Contains(escaped, StringComparison.Ordinal));
        quotedLog.Entries.ShouldNotBeEmpty();
        quotedLog.Entries.ShouldAllBe(entry => !entry.Message.Contains(quoted, StringComparison.Ordinal));
        quotedLog.Entries.ShouldAllBe(entry => !entry.Message.Contains(escaped, StringComparison.Ordinal));
    }

    [Fact]
    public async Task SendAsync_StartFailureCarriesTheSecret_NoLogLineHasIt()
    {
        var secret = "knc_" + new string('b', 64);
        var beginning = secret[..8];
        var (harness, _) = Chatting((_, _) =>
            Failing(new ProcessRunException($"Could not start 'claude' with {secret}")));
        using var folder = new TempFolder("kn-chat-");
        var engine = Engine(Registry(harness), folder, out var log);

        var events = await Read(engine.SendAsync("claude", Request(secret: secret)));

        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Outcome
            .ShouldBe(AgentOutcome.CouldNotRun);
        log.Entries.ShouldNotBeEmpty();
        log.Entries.ShouldAllBe(entry => !entry.Message.Contains(secret, StringComparison.Ordinal));
        log.Entries.ShouldAllBe(entry => !entry.Message.Contains(beginning, StringComparison.Ordinal));
        log.Entries.ShouldAllBe(entry => entry.Exception == null);
    }

    [Fact]
    public void Opening_Always_MatchesApprovedText()
    {
        ChatEngine.Opening.ShouldMatchApproved(b => b.NoDiff());
    }

    private static ChatEngine Engine(IAgentHarnessRegistry registry, TempFolder folder, out KeepingLogger<ChatEngine> log)
    {
        log = new KeepingLogger<ChatEngine>();

        return new ChatEngine(registry, DataFolder.Resolve(folder.Path), log);
    }

    private static IAgentHarnessRegistry Registry(IAgentHarness harness, string name = "claude")
    {
        var registry = Substitute.For<IAgentHarnessRegistry>();
        registry.Supports(name).Returns(true);
        registry.Get(name).Returns(harness);

        return registry;
    }

    private static ChatRequest Request(
        string model = "sonnet",
        string message = "hello",
        string address = Address,
        string secret = Secret,
        string? resume = null,
        string? effort = null) =>
        new()
        {
            Model = model,
            McpAddress = address,
            Secret = secret,
            Message = message,
            ResumeSessionId = resume,
            Effort = effort,
        };

    private static AgentRunFinished End(
        AgentOutcome outcome = AgentOutcome.Succeeded,
        string text = "done",
        string? session = null) =>
        new(outcome, text, TimeSpan.Zero, 0, null, session);

    private static (IAgentHarness Harness, IChatAgent Chat) Replying(params AgentEvent[] events) =>
        Chatting((_, _) => Stream(events));

    private static (IAgentHarness Harness, IChatAgent Chat) Chatting(
        Func<ChatTurn, CancellationToken, IAsyncEnumerable<AgentEvent>> stream)
    {
        var harness = Substitute.For<IAgentHarness, IChatAgent>();
        var chat = (IChatAgent)harness;

        chat.ChatAsync(Arg.Any<ChatTurn>(), Arg.Any<CancellationToken>())
            .Returns(call => stream(call.Arg<ChatTurn>(), call.Arg<CancellationToken>()));

        return (harness, chat);
    }

    private static async Task<List<AgentEvent>> Read(IAsyncEnumerable<AgentEvent> stream)
    {
        var events = new List<AgentEvent>();

        await foreach (var next in stream)
        {
            events.Add(next);
        }

        return events;
    }

    private static async IAsyncEnumerable<AgentEvent> Stream(IEnumerable<AgentEvent> events)
    {
        foreach (var next in events)
        {
            yield return next;
        }

        await Task.CompletedTask;
    }

    private static async IAsyncEnumerable<AgentEvent> Failing(Exception failure)
    {
        await Task.CompletedTask;

        if (failure is not null)
        {
            throw failure;
        }

        yield break;
    }

    private static async IAsyncEnumerable<AgentEvent> UntilCancelled(
        IEnumerable<AgentEvent> events,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var next in events)
        {
            cancellationToken.ThrowIfCancellationRequested();

            yield return next;
        }

        await Task.CompletedTask;
    }

    private static async IAsyncEnumerable<AgentEvent> WaitingFor(Task started, IEnumerable<AgentEvent> events)
    {
        await started.WaitAsync(TestWaits.StuckAfter);

        foreach (var next in events)
        {
            yield return next;
        }
    }

    /// <summary>A logger that keeps each entry's exception too, so a test can see one was not passed.</summary>
    private sealed class KeepingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception), exception));
        }
    }
}
