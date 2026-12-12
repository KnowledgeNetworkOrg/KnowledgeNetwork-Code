using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;

/// <summary>
/// Holds each chat as one text file in one folder of the data folder, under its place.
/// </summary>
/// <remarks>
/// A chat file only ever grows: each thing that happens is one line added at the end, and nothing
/// here rewrites, renames or removes one. A reader skips what it does not know; each file carries
/// its own version on its first line, an older one is converted as it is read and a newer one is
/// skipped and left alone. The line names and shapes are a stored contract: a change adds a name,
/// and never renames or removes one. Nothing is cached: every call looks at the folder as it is now.
/// </remarks>
public sealed class ChatFileStore : IChatStore
{
    private readonly string _folder;
    private readonly ILogger<ChatFileStore> _logger;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<(string ChatId, int Number), byte> _writing = new();
    private readonly ConcurrentDictionary<string, byte> _warned = new(StringComparer.OrdinalIgnoreCase);

    public ChatFileStore(string folder, ILogger<ChatFileStore> logger, TimeProvider time)
    {
        _folder = folder;
        _logger = logger;
        _time = time;
    }

    public StoredChat Start(ChatPlace place, string agent, string model)
    {
        var trimmedAgent = agent?.Trim() ?? "";
        var trimmedModel = model?.Trim() ?? "";

        if (trimmedAgent.Length == 0)
        {
            throw new ArgumentException("A chat needs an agent.", nameof(agent));
        }

        if (trimmedModel.Length == 0)
        {
            throw new ArgumentException("A chat needs a model.", nameof(model));
        }

        lock (_gate)
        {
            var folder = ChatFilePaths.FolderOf(_folder, place);
            var chats = ReadFolder(folder, place);
            var previous = Winner(chats);
            var newest = chats.Count == 0 ? (DateTimeOffset?)null : chats.Max(chat => chat.BecameCurrentAt);
            var startedAt = _time.GetUtcNow();

            if (newest is { } latest && startedAt <= latest)
            {
                startedAt = latest.AddTicks(1);
            }

            Directory.CreateDirectory(folder);

            var id = CreateNew(folder, startedAt, StartedLine(place, startedAt, trimmedAgent, trimmedModel));

            if (previous is not null)
            {
                var other = Path.Combine(folder, previous.FileName);

                try
                {
                    Append(other, SetAsideLine(_time.GetUtcNow()));
                }
                catch (Exception ex) when (DiskErrors.Includes(ex))
                {
                    _logger.LogWarning("The chat at {Path} could not be set aside.", other);
                }
            }

            return new StoredChat(id, place, trimmedAgent, trimmedModel, null, startedAt, startedAt, null, []);
        }
    }

    public StoredChat? FindCurrent(ChatPlace place)
    {
        var folder = ChatFilePaths.FolderOf(_folder, place);

        return Winner(ReadFolder(folder, place)) is { } current ? ToStored(current, null) : null;
    }

    public StoredChat? Read(string chatId)
    {
        var path = FindFile(chatId);

        if (path is null || ReadFile(path) is not { } chat)
        {
            return null;
        }

        var folder = ChatFilePaths.FolderOf(_folder, chat.Place);
        var chats = ReadFolder(folder, chat.Place);
        var here = chats.FirstOrDefault(found => string.Equals(found.FileName, chat.FileName, StringComparison.Ordinal));

        if (here is null)
        {
            return ToStored(chat, SetAsideMoment(chat, chat.BecameCurrentAt));
        }

        var current = Winner(chats);

        return ToStored(
            here,
            current is not null && string.Equals(current.FileName, here.FileName, StringComparison.Ordinal)
                ? null
                : SetAsideMoment(here, current?.BecameCurrentAt));
    }

    public IReadOnlyList<ChatListing> List(ChatPlace? place = null)
    {
        IReadOnlyList<(ParsedChat Chat, string Directory)> found = place is null
            ? ReadAll()
            : [.. ReadFolder(ChatFilePaths.FolderOf(_folder, place), place)
                .Select(chat => (Chat: chat, Directory: ChatFilePaths.FolderOf(_folder, place)))];

        var rows = new List<(ParsedChat Chat, bool IsCurrent)>();

        foreach (var group in found.GroupBy(entry => (entry.Chat.Place.Kind, entry.Chat.Place.Key)))
        {
            var expected = ChatFilePaths.FolderOf(_folder, group.First().Chat.Place);
            var current = Winner([.. group
                .Where(entry => SameFolder(entry.Directory, expected))
                .Select(entry => entry.Chat)]);

            foreach (var entry in group)
            {
                var here = SameFolder(entry.Directory, expected);
                var isCurrent = here
                    && current is not null
                    && string.Equals(current.FileName, entry.Chat.FileName, StringComparison.Ordinal);

                rows.Add((entry.Chat, isCurrent));
            }
        }

        return
        [
            .. rows
                .OrderByDescending(row => row.Chat.LastUsedAt)
                .ThenByDescending(row => row.Chat.StartedAt)
                .ThenByDescending(row => row.Chat.FileName, StringComparer.Ordinal)
                .Select(row => Listing(row.Chat, row.IsCurrent)),
        ];
    }

    public ChatMessage? AddPersonMessage(string chatId, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("A message needs words.", nameof(text));
        }

        lock (_gate)
        {
            var path = FindFile(chatId);

            if (path is null || ReadFile(path) is not { } chat)
            {
                return null;
            }

            if (!IsCurrentHere(chat, path))
            {
                throw new InvalidOperationException("Only the current chat of a place takes a new message.");
            }

            var at = _time.GetUtcNow();
            var number = NextNumber(chat);

            return Append(path, PersonLine(number, text, at))
                ? new ChatMessage(number, ChatSpeaker.Person, text, at, null, null, null, null, [])
                : null;
        }
    }

    public ChatMessage? BeginReply(string chatId)
    {
        lock (_gate)
        {
            var path = FindFile(chatId);

            if (path is null || ReadFile(path) is not { } chat)
            {
                return null;
            }

            if (!IsCurrentHere(chat, path))
            {
                throw new InvalidOperationException("Only the current chat of a place takes a new message.");
            }

            if (_writing.Keys.Any(key => string.Equals(key.ChatId, chat.Id, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("This chat is still writing a reply.");
            }

            var at = _time.GetUtcNow();
            var number = NextNumber(chat);

            _writing.TryAdd((chat.Id, number), 0);

            try
            {
                if (!Append(path, ReplyBeganLine(number, at)))
                {
                    _writing.TryRemove((chat.Id, number), out _);
                    return null;
                }
            }
            catch
            {
                _writing.TryRemove((chat.Id, number), out _);
                throw;
            }

            return new ChatMessage(number, ChatSpeaker.Ai, "", at, ChatReplyState.Writing, null, null, null, []);
        }
    }

    public bool EndReply(string chatId, int number, ChatReplyEnding ending)
    {
        lock (_gate)
        {
            var path = FindFile(chatId);

            if (path is null || ReadFile(path) is not { } chat)
            {
                return false;
            }

            if (!chat.Messages.Any(message => message.Number == number))
            {
                return false;
            }

            if (!_writing.ContainsKey((chat.Id, number)))
            {
                throw new InvalidOperationException("That message is not a reply this store is writing.");
            }

            var written = Append(path, ReplyEndedLine(number, ending, _time.GetUtcNow()));
            _writing.TryRemove((chat.Id, number), out _);

            return written;
        }
    }

    public bool SetSession(string chatId, string? sessionName)
    {
        lock (_gate)
        {
            var path = FindFile(chatId);

            if (path is null || ReadFile(path) is null)
            {
                return false;
            }

            var name = string.IsNullOrWhiteSpace(sessionName) ? null : sessionName.Trim();

            return Append(path, SessionLine(name, _time.GetUtcNow()));
        }
    }

    public bool SetAside(string chatId)
    {
        lock (_gate)
        {
            var path = FindFile(chatId);

            if (path is null || ReadFile(path) is not { } chat)
            {
                return false;
            }

            if (!IsCurrentHere(chat, path))
            {
                return true;
            }

            return Append(path, SetAsideLine(_time.GetUtcNow()));
        }
    }

    public bool MakeCurrent(string chatId)
    {
        lock (_gate)
        {
            var path = FindFile(chatId);

            if (path is null || ReadFile(path) is not { } chat)
            {
                return false;
            }

            if (!chat.Place.KeepsSessions)
            {
                throw new InvalidOperationException("Only a place that keeps sessions can make an earlier chat current again.");
            }

            var folder = ChatFilePaths.FolderOf(_folder, chat.Place);
            var chats = ReadFolder(folder, chat.Place);
            var current = Winner(chats);

            if (current is not null
                && string.Equals(current.FileName, chat.FileName, StringComparison.Ordinal))
            {
                return true;
            }

            var directory = Path.GetDirectoryName(path);

            if (directory is null || !SameFolder(directory, folder))
            {
                return false;
            }

            var newest = chats.Count == 0 ? (DateTimeOffset?)null : chats.Max(found => found.BecameCurrentAt);
            var at = _time.GetUtcNow();

            if (newest is { } latest && at <= latest)
            {
                at = latest.AddTicks(1);
            }

            if (!Append(path, CurrentLine(at)))
            {
                return false;
            }

            if (current is not null)
            {
                var other = Path.Combine(folder, current.FileName);

                try
                {
                    Append(other, SetAsideLine(_time.GetUtcNow()));
                }
                catch (Exception ex) when (DiskErrors.Includes(ex))
                {
                    _logger.LogWarning("The chat at {Path} could not be set aside.", other);
                }
            }

            return true;
        }
    }

    private bool IsCurrentHere(ParsedChat chat, string path)
    {
        var folder = ChatFilePaths.FolderOf(_folder, chat.Place);
        var directory = Path.GetDirectoryName(path);

        if (directory is null || !SameFolder(directory, folder))
        {
            return false;
        }

        var current = Winner(ReadFolder(folder, chat.Place));

        return current is not null
               && string.Equals(current.FileName, chat.FileName, StringComparison.Ordinal);
    }

    private static int NextNumber(ParsedChat chat) =>
        chat.Messages.Count == 0 ? 1 : chat.Messages[^1].Number + 1;

    private string? FindFile(string? chatId)
    {
        if (!ChatFilePaths.IsId(chatId))
        {
            return null;
        }

        foreach (var path in AllChatFiles())
        {
            if (string.Equals(ChatFilePaths.IdOf(Path.GetFileName(path)), chatId, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }
        }

        return null;
    }

    private IEnumerable<string> AllChatFiles()
    {
        if (!Directory.Exists(_folder))
        {
            yield break;
        }

        foreach (var path in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
        {
            if (ChatFilePaths.IdOf(Path.GetFileName(path)) is not null)
            {
                yield return path;
            }
        }
    }

    private IReadOnlyList<(ParsedChat Chat, string Directory)> ReadAll()
    {
        var found = new List<(ParsedChat Chat, string Directory)>();

        foreach (var path in AllChatFiles())
        {
            if (ReadFile(path) is { } chat)
            {
                found.Add((chat, Path.GetDirectoryName(path) ?? _folder));
            }
        }

        return found;
    }

    private IReadOnlyList<ParsedChat> ReadFolder(string folder, ChatPlace place)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var chats = new List<ParsedChat>();

        foreach (var path in Directory.EnumerateFiles(folder))
        {
            if (ReadFile(path) is { } chat && SamePlace(chat.Place, place))
            {
                chats.Add(chat);
            }
        }

        return chats;
    }

    private ParsedChat? ReadFile(string path)
    {
        var id = ChatFilePaths.IdOf(Path.GetFileName(path));

        if (id is null)
        {
            return null;
        }

        var read = ChatFileReader.Read(path, number => _writing.ContainsKey((id, number)));

        switch (read.Outcome)
        {
            case ChatFileOutcome.Understood:
                return read.Chat;
            case ChatFileOutcome.Absent:
                return null;
            case ChatFileOutcome.NewerVersion:
                WarnOnce(path, read.Version);
                return null;
            default:
                WarnOnce(path, null);
                return null;
        }
    }

    private void WarnOnce(string path, int? version)
    {
        if (!_warned.TryAdd(path, 0))
        {
            return;
        }

        if (version is { } number)
        {
            _logger.LogWarning(
                "The chat at {Path} is of version {Version}, which this tool does not know, so it is left alone.",
                path,
                number);
        }
        else
        {
            _logger.LogWarning("The chat at {Path} could not be read or understood, so it is left alone.", path);
        }
    }

    private static ParsedChat? Winner(IReadOnlyList<ParsedChat> chats)
    {
        ParsedChat? winner = null;

        foreach (var chat in chats)
        {
            if (chat.LastStateIsSetAside)
            {
                continue;
            }

            if (winner is null
                || chat.BecameCurrentAt > winner.BecameCurrentAt
                || (chat.BecameCurrentAt == winner.BecameCurrentAt
                    && string.CompareOrdinal(chat.FileName, winner.FileName) > 0))
            {
                winner = chat;
            }
        }

        return winner;
    }

    private static bool SamePlace(ChatPlace first, ChatPlace second) =>
        string.Equals(first.Kind, second.Kind, StringComparison.Ordinal)
        && string.Equals(first.Key, second.Key, StringComparison.Ordinal);

    private static bool SameFolder(string directory, string folder) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(directory),
            Path.TrimEndingDirectorySeparator(folder),
            StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset? SetAsideMoment(ParsedChat chat, DateTimeOffset? winnerAt) =>
        chat.LastStateIsSetAside ? chat.LastSetAsideAt : winnerAt;

    private static StoredChat ToStored(ParsedChat chat, DateTimeOffset? setAsideAt) =>
        new(
            chat.Id,
            chat.Place,
            chat.Agent,
            chat.Model,
            chat.SessionName,
            chat.StartedAt,
            chat.LastUsedAt,
            setAsideAt,
            chat.Messages);

    private static ChatListing Listing(ParsedChat chat, bool isCurrent) =>
        new(
            chat.Id,
            chat.Place,
            chat.Agent,
            chat.Model,
            chat.StartedAt,
            chat.LastUsedAt,
            isCurrent,
            chat.Messages.Count,
            chat.Messages.FirstOrDefault(message => message.Speaker == ChatSpeaker.Person)?.Text.Shortened());

    private static string CreateNew(string folder, DateTimeOffset startedAt, byte[] line)
    {
        for (var attempt = 1; ; attempt++)
        {
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
            var path = Path.Combine(folder, ChatFilePaths.FileNameOf(startedAt, id));
            FileStream stream;

            try
            {
                stream = new FileStream(
                    path,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete);
            }
            catch (IOException) when (attempt < 5 && File.Exists(path))
            {
                // The id came up twice in one second.
                continue;
            }

            using (stream)
            {
                stream.Write(line);
                stream.Flush(flushToDisk: true);
            }

            return id;
        }
    }

    private static bool Append(string path, byte[] line)
    {
        FileStream stream;

        try
        {
            stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }

        using (stream)
        {
            var needsNewLine = false;

            if (stream.Length > 0)
            {
                stream.Seek(-1, SeekOrigin.End);
                needsNewLine = stream.ReadByte() != '\n';
            }

            stream.Seek(0, SeekOrigin.End);

            if (needsNewLine)
            {
                stream.WriteByte((byte)'\n');
            }

            stream.Write(line);
            stream.Flush(flushToDisk: true);
        }

        return true;
    }

    private static byte[] StartedLine(ChatPlace place, DateTimeOffset at, string agent, string model) =>
        Line(writer =>
        {
            writer.WriteString("type", "started");
            WriteAt(writer, at);
            writer.WriteNumber("version", ChatFileReader.CurrentVersion);
            writer.WriteStartObject("place");
            writer.WriteString("kind", place.Kind);
            writer.WriteString("key", place.Key);
            writer.WriteBoolean("keepsSessions", place.KeepsSessions);
            writer.WriteEndObject();
            writer.WriteString("agent", agent);
            writer.WriteString("model", model);
        });

    private static byte[] PersonLine(int number, string text, DateTimeOffset at) =>
        Line(writer =>
        {
            writer.WriteString("type", "person");
            WriteAt(writer, at);
            writer.WriteNumber("n", number);
            writer.WriteString("text", text);
        });

    private static byte[] ReplyBeganLine(int number, DateTimeOffset at) =>
        Line(writer =>
        {
            writer.WriteString("type", "replyBegan");
            WriteAt(writer, at);
            writer.WriteNumber("n", number);
        });

    private static byte[] ReplyEndedLine(int number, ChatReplyEnding ending, DateTimeOffset at) =>
        Line(writer =>
        {
            writer.WriteString("type", "replyEnded");
            WriteAt(writer, at);
            writer.WriteNumber("reply", number);
            writer.WriteString("outcome", OutcomeWord(ending.Outcome));
            writer.WriteString("text", ending.Text);

            if (ending.Usage is { } usage && HasAny(usage))
            {
                writer.WriteStartObject("usage");

                if (usage.InputTokens is { } input)
                {
                    writer.WriteNumber("inputTokens", input);
                }

                if (usage.OutputTokens is { } output)
                {
                    writer.WriteNumber("outputTokens", output);
                }

                if (usage.CacheReadTokens is { } cacheRead)
                {
                    writer.WriteNumber("cacheReadTokens", cacheRead);
                }

                if (usage.CacheWriteTokens is { } cacheWrite)
                {
                    writer.WriteNumber("cacheWriteTokens", cacheWrite);
                }

                if (usage.ReasoningTokens is { } reasoning)
                {
                    writer.WriteNumber("reasoningTokens", reasoning);
                }

                if (usage.ModelTime is { } time)
                {
                    writer.WriteNumber("modelMs", (long)time.TotalMilliseconds);
                }

                writer.WriteEndObject();
            }

            if (ending.SizeInDollars is { } dollars)
            {
                writer.WriteNumber("sizeInDollars", dollars);
            }

            if (ending.Commands.Count > 0)
            {
                writer.WriteStartArray("commands");

                foreach (var command in ending.Commands)
                {
                    writer.WriteStartObject();
                    writer.WriteString("command", command.Command);
                    writer.WriteString(
                        "result",
                        command.Result == ChatCommandResult.Answered ? "answered" : "refused");
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }
        });

    private static byte[] SessionLine(string? name, DateTimeOffset at) =>
        Line(writer =>
        {
            writer.WriteString("type", "session");
            WriteAt(writer, at);

            if (name is not null)
            {
                writer.WriteString("name", name);
            }
        });

    private static byte[] SetAsideLine(DateTimeOffset at) => EventLine("setAside", at);

    private static byte[] CurrentLine(DateTimeOffset at) => EventLine("current", at);

    private static byte[] EventLine(string type, DateTimeOffset at) =>
        Line(writer =>
        {
            writer.WriteString("type", type);
            WriteAt(writer, at);
        });

    private static byte[] Line(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        var newLine = buffer.GetSpan(1);
        newLine[0] = (byte)'\n';
        buffer.Advance(1);

        return buffer.WrittenSpan.ToArray();
    }

    private static void WriteAt(Utf8JsonWriter writer, DateTimeOffset at) =>
        writer.WriteString("at", at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

    private static bool HasAny(AgentUsage usage) =>
        usage.InputTokens is not null
        || usage.OutputTokens is not null
        || usage.CacheReadTokens is not null
        || usage.CacheWriteTokens is not null
        || usage.ReasoningTokens is not null
        || usage.ModelTime is not null;

    private static string OutcomeWord(ChatReplyOutcome outcome) => outcome switch
    {
        ChatReplyOutcome.Answered => "answered",
        ChatReplyOutcome.Failed => "failed",
        _ => "stopped",
    };
}
