namespace KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

/// <summary>
/// Where a chat is held: a kind, a key and whether the place keeps several chats. It knows nothing
/// of cards or boards, so a new kind of place is another name and another folder.
/// </summary>
public sealed record ChatPlace(string Kind, string Key, bool KeepsSessions)
{
    /// <summary>The kind is checked rather than normalised: a spelling that does not fit is refused.</summary>
    public string Kind { get; } = CheckedKind(Kind);

    /// <summary>The key is kept trimmed and in lower case, so two spellings of one place are one place.</summary>
    public string Key { get; } = CheckedKey(Key);

    /// <summary>The key's parts, computed rather than stored so the record's equality compares the key alone.</summary>
    public IReadOnlyList<string> Parts => Key.Split('/');

    private static string CheckedKind(string? kind)
    {
        if (kind is null
            || kind.Length is < 1 or > 16
            || !char.IsAsciiLetterLower(kind[0])
            || !kind.All(letter => char.IsAsciiLetterLower(letter) || char.IsAsciiDigit(letter) || letter == '-'))
        {
            throw new ArgumentException(
                "A place's kind is one to sixteen lower-case letters, digits or dashes, beginning with a letter.",
                nameof(kind));
        }

        return kind;
    }

    private static string CheckedKey(string? key)
    {
        var trimmed = key?.Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 160)
        {
            throw new ArgumentException(
                "A place's key is one to six parts joined by '/', at most 160 characters in all.",
                nameof(key));
        }

        var parts = trimmed.Split('/');

        if (parts.Length > 6 || !parts.All(IsSafePart))
        {
            throw new ArgumentException(
                "A place's key is one to six parts of 1 to 100 characters, each made of a-z, 0-9, '.', '_' or '-', and not only dots.",
                nameof(key));
        }

        return trimmed;
    }

    private static bool IsSafePart(string part) =>
        part.Length is >= 1 and <= 100
        && !part.All(letter => letter == '.')
        && part.All(letter => char.IsAsciiLetterLower(letter) || char.IsAsciiDigit(letter) || letter is '.' or '_' or '-');
}
