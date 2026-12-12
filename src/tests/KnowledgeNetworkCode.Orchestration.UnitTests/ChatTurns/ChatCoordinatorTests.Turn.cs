using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using KnowledgeNetworkCode.Orchestration.Mcp;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed partial class ChatCoordinatorTests
{
    [Fact]
    public async Task Send_Always_StoresOnlyThePersonsWords()
    {
        using var built = new ChatCoordinatorBuilder();
        const string Words = "the-person-said-these-words";

        var sent = built.Coordinator.Send(Card, Words, null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var chat = built.Store.Read(sent.ChatId)!;

        chat.Messages.Single(message => message.Speaker == ChatSpeaker.Person).Text.ShouldBe(Words);
        built.Agent.Turns.Single().Message.Length.ShouldBeGreaterThan(Words.Length);
    }

    [Fact]
    public async Task Send_AgentAnswers_StoresTheReplyAnswered()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Say("the answer"),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "the answer"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        var first = built.Hub.WatchAsync(sent.ChatId).GetAsyncEnumerator();

        try
        {
            (await Next(first)).Kind.ShouldBe(ChatLiveKind.Began);
        }
        finally
        {
            await Disposed(first);
        }

        var second = built.Hub.WatchAsync(sent.ChatId).GetAsyncEnumerator();

        try
        {
            (await Next(second)).Kind.ShouldBe(ChatLiveKind.Began);

            built.Agent.LetGo();

            (await UntilEnded(second)).Outcome.ShouldBe(ChatReplyOutcome.Answered);
        }
        finally
        {
            await Disposed(second);
        }

        var reply = LastReply(built.Store.Read(sent.ChatId)!);

        reply.ReplyState.ShouldBe(ChatReplyState.Answered);
        reply.Text.ShouldBe("the answer");
    }

    [Fact]
    public async Task Send_AgentSaysTwoBlocks_JoinsThemWithABlankLine()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Say("one"),
            ScriptedChatAgent.Say("two"),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "ignored"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        LastReply(built.Store.Read(sent.ChatId)!).Text.ShouldBe("one\n\ntwo");
    }

    [Fact]
    public async Task Send_AgentSaysNothingButFinishesWithText_StoresTheFinishedText()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "The finished words."),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        LastReply(built.Store.Read(sent.ChatId)!).Text.ShouldBe("The finished words.");
    }

    [Fact]
    public async Task Send_AgentAnswers_StoresSpendingWithTheReply()
    {
        using var built = new ChatCoordinatorBuilder();
        var usage = new AgentUsage(10, 20, 30, 40, 50, TimeSpan.FromSeconds(2));

        built.Agent.Play(
        [
            [
                ScriptedChatAgent.Start(),
                ScriptedChatAgent.Say("first"),
                ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "first", usage: usage, sizeInDollars: 0.25m),
            ],
            [
                ScriptedChatAgent.Start("session-2"),
                ScriptedChatAgent.Say("second"),
                ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "second", session: "session-2"),
            ],
        ]);

        var first = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(first.ChatId);

        var withSpending = LastReply(built.Store.Read(first.ChatId)!);

        withSpending.Usage.ShouldBe(usage);
        withSpending.SizeInDollars.ShouldBe(0.25m);

        var second = built.Coordinator.Send(Card, "again", null).Sent!;

        await built.WaitForEndAsync(second.ChatId);

        var without = LastReply(built.Store.Read(second.ChatId)!);

        without.Usage.ShouldBeNull();
        without.SizeInDollars.ShouldBeNull();
    }

    [Fact]
    public async Task Send_AgentStarts_StoresTheSessionNameAtOnce()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start("session-19"),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "An answer."),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        built.Store.Read(sent.ChatId)!.SessionName.ShouldBe("session-19");

        built.Agent.LetGo();
        await built.WaitForEndAsync(sent.ChatId);
    }

    [Fact]
    public async Task Send_FirstMessageOfACardChat_SendsThePlaceLineThenTheWords()
    {
        using var built = new ChatCoordinatorBuilder();

        var sent = built.Coordinator.Send(Card, "the words", "A card").Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var turn = built.Agent.Turns.Single();

        turn.Message.ShouldContain("This chat is about card owner/repo#7", Case.Sensitive);
        turn.Message.ShouldContain("titled \"A card\"", Case.Sensitive);
        turn.Message.ShouldEndWith("the words", Case.Sensitive);
    }

    [Fact]
    public async Task Send_SecondMessage_ResumesTheSessionAndSendsTheWordsAlone()
    {
        using var built = new ChatCoordinatorBuilder();

        var first = built.Coordinator.Send(Card, "the first words", null).Sent!;

        await built.WaitForEndAsync(first.ChatId);

        var second = built.Coordinator.Send(Card, "the second words", null).Sent!;

        await built.WaitForEndAsync(second.ChatId);

        var turns = built.Agent.Turns;

        turns.Count.ShouldBe(2);
        turns[1].ResumeSessionId.ShouldBe("session-1");
        turns[1].Message.ShouldBe("the second words");
    }

    [Fact]
    public async Task Send_FirstMessageOfABoardChat_SendsNoPlaceLine()
    {
        using var built = new ChatCoordinatorBuilder();

        var sent = built.Coordinator.Send(Board, "the words", "A board").Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var turn = built.Agent.Turns.Single();

        turn.Message.ShouldNotContain("This chat is about", Case.Sensitive);
        turn.Message.ShouldEndWith("the words", Case.Sensitive);
    }

    [Fact]
    public async Task Send_SessionNeverRecordedButMessagesExist_SendsEarlierMessagesAhead()
    {
        using var built = new ChatCoordinatorBuilder();

        Earlier(built);

        var sent = built.Coordinator.Send(Card, "the new question", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var turn = built.Agent.Turns.Single();

        turn.ResumeSessionId.ShouldBeNull();
        turn.Message.ShouldContain("Earlier in this chat", Case.Sensitive);
        turn.Message.ShouldContain("Person: first question", Case.Sensitive);
        turn.Message.ShouldContain("AI: first answer", Case.Sensitive);
        turn.Message.ShouldEndWith("the new question", Case.Sensitive);
    }

    [Fact]
    public async Task Send_EarlierMessagesSentAhead_LeaveOutTheJustAddedOne()
    {
        using var built = new ChatCoordinatorBuilder();

        Earlier(built);

        var sent = built.Coordinator.Send(Card, "only-once-words", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var turn = built.Agent.Turns.Single();

        turn.Message.ShouldNotContain("Person: only-once-words", Case.Sensitive);
        turn.Message.Split("only-once-words").Length.ShouldBe(2);
    }

    [Fact]
    public async Task Send_ResumeLost_StartsANewSessionWithEarlierMessagesAndAnswers()
    {
        using var built = new ChatCoordinatorBuilder();

        var chat = Earlier(built);

        built.Store.SetSession(chat.Id, "lost-session");

        built.Agent.Play(
        [
            [
                ScriptedChatAgent.Finish(
                    AgentOutcome.Failed, "The agent stopped before it finished its reply.", session: null),
            ],
            [
                ScriptedChatAgent.Start("new-session"),
                ScriptedChatAgent.Say("the new answer"),
                ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "the new answer", "new-session"),
            ],
        ]);

        var sent = built.Coordinator.Send(Card, "the new question", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var turns = built.Agent.Turns;

        turns.Count.ShouldBe(2);
        turns[0].ResumeSessionId.ShouldBe("lost-session");
        turns[0].Message.ShouldBe("the new question");
        turns[1].ResumeSessionId.ShouldBeNull();
        turns[1].Message.ShouldContain("first answer", Case.Sensitive);
        turns[1].Message.ShouldEndWith("the new question", Case.Sensitive);

        LastReply(built.Store.Read(sent.ChatId)!).ReplyState.ShouldBe(ChatReplyState.Answered);
    }

    [Fact]
    public async Task Send_ResumeLost_StoresNothingForTheLostAttempt()
    {
        using var built = new ChatCoordinatorBuilder();

        var chat = Earlier(built);

        built.Store.SetSession(chat.Id, "lost-session");

        built.Agent.Play(
        [
            [
                ScriptedChatAgent.Finish(
                    AgentOutcome.Failed, "The agent stopped before it finished its reply.", session: null),
            ],
            [
                ScriptedChatAgent.Start("new-session"),
                ScriptedChatAgent.Say("the new answer"),
                ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "the new answer", "new-session"),
            ],
        ]);

        var sent = built.Coordinator.Send(Card, "the new question", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var stored = built.Store.Read(sent.ChatId)!;

        stored.Messages.Count(message => message.Speaker == ChatSpeaker.Ai).ShouldBe(2);
        stored.Messages.ShouldAllBe(message => message.ReplyState != ChatReplyState.Failed);
        stored.SessionName.ShouldBe("new-session");
    }

    [Fact]
    public async Task Send_AgentFailsAfterSaying_StoresFailedWithWhatWasSaidAndTheEnginesSentence()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start("failed-session"),
            ScriptedChatAgent.Say("part one"),
            ScriptedChatAgent.Finish(AgentOutcome.Failed, "raw failure", "failed-session"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var reply = LastReply(built.Store.Read(sent.ChatId)!);

        reply.ReplyState.ShouldBe(ChatReplyState.Failed);
        reply.Text.ShouldBe("part one\n\nThe agent stopped before it finished its reply.");
    }

    [Fact]
    public async Task Send_AgentFailsWithNothingSaid_StoresFailedWithTheSentenceAlone()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Finish(AgentOutcome.Failed, "raw failure", "failed-session"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var reply = LastReply(built.Store.Read(sent.ChatId)!);

        reply.ReplyState.ShouldBe(ChatReplyState.Failed);
        reply.Text.ShouldBe("The agent stopped before it finished its reply.");
    }

    [Fact]
    public async Task Send_EngineRefusesBeforeStarting_StoresItsSentenceAsFailed()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Store.Start(Card, "claude", "bad model");

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var reply = LastReply(built.Store.Read(sent.ChatId)!);

        reply.ReplyState.ShouldBe(ChatReplyState.Failed);
        reply.Text.ShouldBe("The model name is not valid.");
        built.Agent.Turns.ShouldBeEmpty();
    }

    [Fact]
    public async Task Send_Turn_OpensAKeyThatWorksOnlyForTheTurn()
    {
        using var built = new ChatCoordinatorBuilder();
        OpenChatKey? during = null;
        string? secret = null;

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Do(turn =>
            {
                secret = turn.Secret;
                during = built.Keys.Find(turn.Secret);

                return Task.CompletedTask;
            }),
            ScriptedChatAgent.Say("the answer"),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "the answer"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        during.ShouldNotBeNull();
        built.Keys.Find(secret).ShouldBeNull();
    }

    [Fact]
    public async Task Send_AgentThrows_StillDropsTheKeyAndStoresFailed()
    {
        using var built = new ChatCoordinatorBuilder();
        string? secret = null;

        built.Agent.Play(
        [
            [
                ScriptedChatAgent.Start(),
                ScriptedChatAgent.Do(turn =>
                {
                    secret = turn.Secret;

                    throw new InvalidOperationException("the made-up failure message");
                }),
            ],
            [
                ScriptedChatAgent.Start("session-2"),
                ScriptedChatAgent.Say("after"),
                ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "after", "session-2"),
            ],
        ]);

        var sent = built.Coordinator.Send(Card, "the made-up message", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var reply = LastReply(built.Store.Read(sent.ChatId)!);

        reply.ReplyState.ShouldBe(ChatReplyState.Failed);
        reply.Text.ShouldBe("The tool went wrong while answering.");
        built.Log.Entries.ShouldContain(entry =>
            entry.Message.Contains(nameof(InvalidOperationException), StringComparison.Ordinal));
        built.Log.Entries.ShouldAllBe(entry =>
            !entry.Message.Contains("the made-up failure message", StringComparison.Ordinal));
        built.Keys.Find(secret).ShouldBeNull();

        var again = built.Coordinator.Send(Card, "the next message", null).Sent!;

        await built.WaitForEndAsync(again.ChatId);

        LastReply(built.Store.Read(again.ChatId)!).ReplyState.ShouldBe(ChatReplyState.Answered);
    }

    [Fact]
    public async Task Send_AgentCallsCommands_StoresThemWithTheReplyInOrder()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Do(async turn =>
            {
                await CallCommand(built, turn, "echo", """{"text":"hello"}""");
                await CallCommand(built, turn, "missing", """{"x":1}""");
                await CallCommand(built, turn, "echo", "{}");
            }),
            ScriptedChatAgent.Say("done"),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "done"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        LastReply(built.Store.Read(sent.ChatId)!).Commands.ShouldBe(
        [
            new ChatCommandUse("echo", ChatCommandResult.Answered),
            new ChatCommandUse("(unknown command)", ChatCommandResult.Refused),
            new ChatCommandUse("echo", ChatCommandResult.Refused),
        ]);
    }

    [Fact]
    public async Task Send_AgentCallsCommands_PublishesEachLiveWithoutInputsOrAnswers()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Do(async turn =>
            {
                await CallCommand(built, turn, "echo", """{"text":"hello"}""");
                await CallCommand(built, turn, "missing", """{"x":1}""");
            }),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "done"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        var watcher = built.Hub.WatchAsync(sent.ChatId).GetAsyncEnumerator();

        try
        {
            var seen = await ReadNext(watcher, 3);

            seen.Select(item => item.Kind).ShouldBe(
                [ChatLiveKind.Began, ChatLiveKind.CommandCalled, ChatLiveKind.CommandCalled]);
            seen.Skip(1).Select(item => item.Command).ShouldBe(["echo", "(unknown command)"]);
            seen.Skip(1).Select(item => item.Result).ShouldBe(
                [ChatCommandResult.Answered, ChatCommandResult.Refused]);
            seen.ShouldAllBe(item => item.Text == null);

            built.Agent.LetGo();
            await UntilEnded(watcher);
        }
        finally
        {
            await Disposed(watcher);
        }
    }

    [Fact]
    public async Task Send_Always_PublishesBeganSaidAndEndedLive()
    {
        using var built = new ChatCoordinatorBuilder();
        string? secret = null;

        built.Agent.Play(
        [
            ScriptedChatAgent.Start("session-34"),
            ScriptedChatAgent.Do(turn =>
            {
                secret = turn.Secret;

                return Task.CompletedTask;
            }),
            ScriptedChatAgent.Say("the said words"),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "the said words", "session-34"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        var watcher = built.Hub.WatchAsync(sent.ChatId).GetAsyncEnumerator();
        var seen = new List<ChatLiveEvent>();

        try
        {
            seen.AddRange(await ReadNext(watcher, 2));

            built.Agent.LetGo();

            seen.Add(await UntilEnded(watcher));
        }
        finally
        {
            await Disposed(watcher);
        }

        seen.Select(item => item.Kind).ShouldBe(
            [ChatLiveKind.Began, ChatLiveKind.Said, ChatLiveKind.Ended]);
        seen[1].Text.ShouldBe("the said words");
        seen[2].Outcome.ShouldBe(ChatReplyOutcome.Answered);

        foreach (var item in seen)
        {
            (item.Text?.Contains(secret!, StringComparison.Ordinal) ?? false).ShouldBeFalse();
            (item.Command?.Contains(secret!, StringComparison.Ordinal) ?? false).ShouldBeFalse();
            (item.Text?.Contains("session-34", StringComparison.Ordinal) ?? false).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Send_Always_EndsTheLiveTurnOnlyAfterTheReplyIsStored()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            [
                ScriptedChatAgent.Start(),
                ScriptedChatAgent.Say("the answer"),
                ScriptedChatAgent.Hold(),
                ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "the answer"),
            ],
            [
                ScriptedChatAgent.Start("session-2"),
                ScriptedChatAgent.Say("again"),
                ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "again", "session-2"),
            ],
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        var watcher = built.Hub.WatchAsync(sent.ChatId).GetAsyncEnumerator();

        try
        {
            (await Next(watcher)).Kind.ShouldBe(ChatLiveKind.Began);

            built.Agent.LetGo();
            await UntilEnded(watcher);

            LastReply(built.Store.Read(sent.ChatId)!).ReplyState.ShouldBe(ChatReplyState.Answered);

            var next = built.Coordinator.Send(Card, "next words", null);

            next.Refused?.Kind.ShouldNotBe(ChatRefusalKind.Busy);
            next.Sent.ShouldNotBeNull();

            await built.WaitForEndAsync(next.Sent!.ChatId);
        }
        finally
        {
            await Disposed(watcher);
        }
    }

    [Fact]
    public async Task Send_TurnFinished_TakesTheNextMessage()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            [
                ScriptedChatAgent.Start("session-1"),
                ScriptedChatAgent.Say("first answer"),
                ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "first answer", "session-1"),
            ],
            [
                ScriptedChatAgent.Start("session-2"),
                ScriptedChatAgent.Say("second answer"),
                ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "second answer", "session-2"),
            ],
        ]);

        var first = built.Coordinator.Send(Card, "the first words", null).Sent!;

        await built.WaitForEndAsync(first.ChatId);

        var second = built.Coordinator.Send(Card, "the second words", null).Sent!;

        await built.WaitForEndAsync(second.ChatId);

        LastReply(built.Store.Read(second.ChatId)!).ReplyState.ShouldBe(ChatReplyState.Answered);
        built.Agent.Turns.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Send_WholeTurn_PutsNoMessageKeyOrSessionNameInTheLog()
    {
        using var built = new ChatCoordinatorBuilder();
        const string Message = "message-37x";
        const string Title = "title-37x";
        const string Session = "session-37x";
        const string Command = "echo";
        string? secret = null;

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(Session),
            ScriptedChatAgent.Do(async turn =>
            {
                secret = turn.Secret;

                await CallCommand(built, turn, Command, """{"text":"hello"}""");
            }),
            ScriptedChatAgent.Say("the-answer-37x"),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "the-answer-37x", Session),
        ]);

        var sent = built.Coordinator.Send(Card, Message, Title).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        foreach (var entry in built.Log.Entries.Concat(built.StoreLog.Entries))
        {
            entry.Message.ShouldNotContain(Message, Case.Sensitive);
            entry.Message.ShouldNotContain(Session, Case.Sensitive);
            entry.Message.ShouldNotContain(secret!, Case.Sensitive);
            entry.Message.ShouldNotContain(Title, Case.Sensitive);
            entry.Message.ShouldNotContain(Command, Case.Sensitive);
        }
    }

    private static StoredChat Earlier(ChatCoordinatorBuilder built)
    {
        var chat = built.Store.Start(Card, "claude", "test-model");

        built.Store.AddPersonMessage(chat.Id, "first question");

        var reply = built.Store.BeginReply(chat.Id)!;

        built.Store.EndReply(chat.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "first answer",
        });

        return chat;
    }

    private static Task CallCommand(
        ChatCoordinatorBuilder built,
        ChatTurn turn,
        string name,
        string arguments) =>
        built.Mcp.AnswerAsync(
            $"Bearer {turn.Secret}",
            ToolsCall(name, arguments),
            CancellationToken.None);

    private static McpRequest ToolsCall(string name, string? arguments)
    {
        var @params = new JsonObject
        {
            ["_meta"] = new JsonObject { ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28" },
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

        return new McpRequest(body.ToJsonString(), "2026-07-28", "tools/call", name);
    }
}
