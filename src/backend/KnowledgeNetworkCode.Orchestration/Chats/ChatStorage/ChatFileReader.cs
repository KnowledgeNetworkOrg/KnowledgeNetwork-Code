using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;

/// <summary>
/// Reads a chat file tolerantly: a line or field it does not know is skipped, and a file of a newer
/// version is left alone.
/// </summary>
internal static class ChatFileReader
{
    internal const int CurrentVersion = 1;

    /// <summary>
    /// Converts one line of an older file into this version's shape, in memory. It does nothing at
    /// version 1, and is the one place a later conversion is added.
    /// </summary>
    internal static string ToCurrentVersion(int version, string line) => line;

    internal static ChatFileRead Read(string path, Func<int, bool> isWriting)
    {
        string text;

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return ChatFileRead.Absent;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return ChatFileRead.Unreadable;
        }

        var fileName = Path.GetFileName(path);
        var id = ChatFilePaths.IdOf(fileName);

        if (id is null)
        {
            return ChatFileRead.NotUnderstood;
        }

        var lines = Normalized(text);

        if (FirstStarted(lines) is not { } started)
        {
            return ChatFileRead.NotUnderstood;
        }

        if (started.Version > CurrentVersion)
        {
            return ChatFileRead.Newer(started.Version);
        }

        if (started.Version < CurrentVersion)
        {
            for (var line = started.Index; line < lines.Count; line++)
            {
                lines[line] = ToCurrentVersion(started.Version, lines[line]);
            }
        }

        return Parse(lines, started.Index, started.Version, id, fileName, isWriting) is { } chat
            ? ChatFileRead.Understood(chat)
            : ChatFileRead.NotUnderstood;
    }

    private static List<string> Normalized(string text) =>
        [.. text.Split('\n').Select(line => line.EndsWith('\r') ? line[..^1] : line)];

    /// <summary>The first line that is a valid <c>started</c> line, and the file's version on it.</summary>
    private static StartedLine? FirstStarted(IReadOnlyList<string> lines)
    {
        for (var index = 0; index < lines.Count; index++)
        {
            if (!TryReadObject(lines[index], out var document, out var root))
            {
                continue;
            }

            using (document)
            {
                if (!TryGetString(root, "type", out var type) || type != "started")
                {
                    continue;
                }

                if (!TryReadAt(root, out _)
                    || !TryReadVersion(root, out var version)
                    || !TryReadPlace(root, out _))
                {
                    continue;
                }

                return new StartedLine(index, version);
            }
        }

        return null;
    }

    private static ParsedChat? Parse(
        IReadOnlyList<string> lines,
        int start,
        int version,
        string id,
        string fileName,
        Func<int, bool> isWriting)
    {
        ChatPlace? place = null;
        var agent = "";
        var model = "";
        var startedAt = default(DateTimeOffset);
        var becameCurrentAt = default(DateTimeOffset);
        var lastStateIsSetAside = false;
        DateTimeOffset? lastSetAsideAt = null;
        var lastUsedAt = default(DateTimeOffset);
        string? sessionName = null;

        var messages = new List<ChatMessage>();
        var numbers = new HashSet<int>();
        var replies = new Dictionary<int, int>();
        var ended = new HashSet<int>();

        for (var index = start; index < lines.Count; index++)
        {
            if (!TryReadObject(lines[index], out var document, out var root))
            {
                continue;
            }

            using (document)
            {
                if (!TryGetString(root, "type", out var type) || !TryReadAt(root, out var at))
                {
                    continue;
                }

                switch (type)
                {
                    case "started":
                        if (place is not null || !TryReadPlace(root, out var found))
                        {
                            continue;
                        }

                        place = found;
                        agent = OptionalString(root, "agent");
                        model = OptionalString(root, "model");
                        startedAt = at;
                        becameCurrentAt = at;
                        lastStateIsSetAside = false;
                        lastUsedAt = at;
                        break;

                    case "person":
                        if (!TryGetWhole(root, "n", out var personNumber)
                            || !TryGetString(root, "text", out var personText)
                            || !numbers.Add(personNumber))
                        {
                            continue;
                        }

                        messages.Add(new ChatMessage(
                            personNumber,
                            ChatSpeaker.Person,
                            personText,
                            at,
                            null,
                            null,
                            null,
                            null,
                            []));
                        lastUsedAt = Later(lastUsedAt, at);
                        break;

                    case "replyBegan":
                        if (!TryGetWhole(root, "n", out var replyNumber) || !numbers.Add(replyNumber))
                        {
                            continue;
                        }

                        replies[replyNumber] = messages.Count;
                        messages.Add(new ChatMessage(
                            replyNumber,
                            ChatSpeaker.Ai,
                            "",
                            at,
                            ChatReplyState.Writing,
                            null,
                            null,
                            null,
                            []));
                        lastUsedAt = Later(lastUsedAt, at);
                        break;

                    case "replyEnded":
                        if (!TryGetWhole(root, "reply", out var endedNumber)
                            || !TryReadOutcome(root, out var outcome)
                            || !replies.TryGetValue(endedNumber, out var messageAt)
                            || !ended.Add(endedNumber))
                        {
                            continue;
                        }

                        messages[messageAt] = messages[messageAt] with
                        {
                            Text = OptionalString(root, "text"),
                            ReplyState = StateOf(outcome),
                            EndedAt = at,
                            Usage = ReadUsage(root),
                            SizeInDollars = OptionalDecimal(root, "sizeInDollars"),
                            Commands = ReadCommands(root),
                        };
                        lastUsedAt = Later(lastUsedAt, at);
                        break;

                    case "session":
                        sessionName = OptionalString(root, "name").Trim() is { Length: > 0 } name
                            ? name
                            : null;
                        break;

                    case "setAside":
                        lastStateIsSetAside = true;
                        lastSetAsideAt = at;
                        break;

                    case "current":
                        lastStateIsSetAside = false;
                        becameCurrentAt = at;
                        break;
                }
            }
        }

        if (place is null)
        {
            return null;
        }

        foreach (var (number, messageAt) in replies.Where(reply => !ended.Contains(reply.Key)))
        {
            messages[messageAt] = messages[messageAt] with
            {
                ReplyState = isWriting(number) ? ChatReplyState.Writing : ChatReplyState.NeverAnswered,
            };
        }

        return new ParsedChat(
            id,
            fileName,
            place,
            agent,
            model,
            sessionName,
            startedAt,
            becameCurrentAt,
            lastStateIsSetAside,
            lastSetAsideAt,
            lastUsedAt,
            version,
            [.. messages.OrderBy(message => message.Number)]);
    }

    private static bool TryReadObject(string line, out JsonDocument document, out JsonElement root)
    {
        document = null!;
        root = default;

        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return false;
        }

        root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        document.Dispose();
        document = null!;
        return false;
    }

    private static bool TryGetString(JsonElement element, string name, out string value)
    {
        value = "";

        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString() ?? "";
        return true;
    }

    private static string OptionalString(JsonElement element, string name) =>
        TryGetString(element, name, out var value) ? value : "";

    private static bool TryGetWhole(JsonElement element, string name, out int value)
    {
        value = 0;

        return element.TryGetProperty(name, out var property)
               && property.ValueKind == JsonValueKind.Number
               && property.TryGetInt32(out value)
               && value > 0;
    }

    private static long? OptionalLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property)
        && property.ValueKind == JsonValueKind.Number
        && property.TryGetInt64(out var value)
            ? value
            : null;

    private static decimal? OptionalDecimal(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property)
        && property.ValueKind == JsonValueKind.Number
        && property.TryGetDecimal(out var value)
            ? value
            : null;

    private static bool TryReadAt(JsonElement element, out DateTimeOffset at)
    {
        at = default;

        return TryGetString(element, "at", out var text)
               && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out at);
    }

    private static bool TryReadVersion(JsonElement element, out int version)
    {
        version = 1;

        if (!element.TryGetProperty("version", out var property))
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.Number
            || !property.TryGetInt32(out var number)
            || number <= 0)
        {
            return false;
        }

        version = number;
        return true;
    }

    private static bool TryReadPlace(JsonElement element, out ChatPlace place)
    {
        place = null!;

        if (!element.TryGetProperty("place", out var value) || value.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!TryGetString(value, "kind", out var kind) || !TryGetString(value, "key", out var key))
        {
            return false;
        }

        var keepsSessions = value.TryGetProperty("keepsSessions", out var keeps)
            && keeps.ValueKind == JsonValueKind.True;

        try
        {
            place = new ChatPlace(kind, key, keepsSessions);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool TryReadOutcome(JsonElement element, out ChatReplyOutcome outcome)
    {
        outcome = default;

        if (!TryGetString(element, "outcome", out var word))
        {
            return false;
        }

        switch (word)
        {
            case "answered":
                outcome = ChatReplyOutcome.Answered;
                return true;
            case "failed":
                outcome = ChatReplyOutcome.Failed;
                return true;
            case "stopped":
                outcome = ChatReplyOutcome.Stopped;
                return true;
            default:
                return false;
        }
    }

    private static AgentUsage? ReadUsage(JsonElement element)
    {
        if (!element.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var input = OptionalLong(usage, "inputTokens");
        var output = OptionalLong(usage, "outputTokens");
        var cacheRead = OptionalLong(usage, "cacheReadTokens");
        var cacheWrite = OptionalLong(usage, "cacheWriteTokens");
        var reasoning = OptionalLong(usage, "reasoningTokens");
        var model = OptionalLong(usage, "modelMs");

        if (input is null && output is null && cacheRead is null && cacheWrite is null
            && reasoning is null && model is null)
        {
            return null;
        }

        TimeSpan? modelTime = model is { } milliseconds
                              && milliseconds >= 0
                              && milliseconds <= TimeSpan.MaxValue.TotalMilliseconds
            ? TimeSpan.FromMilliseconds(milliseconds)
            : null;

        return new AgentUsage(input, output, cacheRead, cacheWrite, reasoning, modelTime);
    }

    private static IReadOnlyList<ChatCommandUse> ReadCommands(JsonElement element)
    {
        if (!element.TryGetProperty("commands", out var commands) || commands.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var found = new List<ChatCommandUse>();

        foreach (var command in commands.EnumerateArray())
        {
            if (command.ValueKind != JsonValueKind.Object
                || !TryGetString(command, "command", out var name)
                || !TryGetString(command, "result", out var result))
            {
                continue;
            }

            if (result is "answered")
            {
                found.Add(new ChatCommandUse(name, ChatCommandResult.Answered));
            }
            else if (result is "refused")
            {
                found.Add(new ChatCommandUse(name, ChatCommandResult.Refused));
            }
        }

        return found;
    }

    private static ChatReplyState StateOf(ChatReplyOutcome outcome) => outcome switch
    {
        ChatReplyOutcome.Answered => ChatReplyState.Answered,
        ChatReplyOutcome.Failed => ChatReplyState.Failed,
        _ => ChatReplyState.Stopped,
    };

    private static DateTimeOffset Later(DateTimeOffset first, DateTimeOffset second) =>
        first >= second ? first : second;

    private sealed record StartedLine(int Index, int Version);
}

internal enum ChatFileOutcome
{
    Understood,
    NewerVersion,
    NotUnderstood,
    Unreadable,
    Absent,
}

internal sealed record ChatFileRead(ChatFileOutcome Outcome, ParsedChat? Chat, int Version)
{
    internal static ChatFileRead Understood(ParsedChat chat) => new(ChatFileOutcome.Understood, chat, chat.Version);

    internal static ChatFileRead Newer(int version) => new(ChatFileOutcome.NewerVersion, null, version);

    internal static ChatFileRead NotUnderstood { get; } = new(ChatFileOutcome.NotUnderstood, null, 0);

    internal static ChatFileRead Unreadable { get; } = new(ChatFileOutcome.Unreadable, null, 0);

    internal static ChatFileRead Absent { get; } = new(ChatFileOutcome.Absent, null, 0);
}

internal sealed record ParsedChat(
    string Id,
    string FileName,
    ChatPlace Place,
    string Agent,
    string Model,
    string? SessionName,
    DateTimeOffset StartedAt,
    DateTimeOffset BecameCurrentAt,
    bool LastStateIsSetAside,
    DateTimeOffset? LastSetAsideAt,
    DateTimeOffset LastUsedAt,
    int Version,
    IReadOnlyList<ChatMessage> Messages);
