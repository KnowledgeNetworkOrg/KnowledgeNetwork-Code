using System.Globalization;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;

/// <summary>Where a chat file sits, one folder per place, and what the file is called.</summary>
internal static class ChatFilePaths
{
    private static readonly string[] DeviceNames =
    [
        "con", "prn", "aux", "nul",
        "com0", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt0", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    ];

    private static readonly Regex NamePattern = new(
        @"^[0-9]{8}-[0-9]{6}-(?<id>[0-9a-fA-F]{8})\.jsonl\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex IdPattern = new(
        @"^[0-9a-fA-F]{8}\z",
        RegexOptions.CultureInvariant);

    internal static string FolderOf(string root, ChatPlace place)
    {
        var folder = Path.Combine(root, Safe(place.Kind));

        foreach (var part in place.Parts)
        {
            folder = Path.Combine(folder, Safe(part));
        }

        return folder;
    }

    internal static string FileNameOf(DateTimeOffset startedAt, string id) =>
        $"{startedAt.ToUniversalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{id}.jsonl";

    /// <summary>The chat's id in a file name, in lower case, or null when the name is not a chat's.</summary>
    internal static string? IdOf(string fileName) =>
        NamePattern.Match(fileName) is { Success: true } match
            ? match.Groups["id"].Value.ToLowerInvariant()
            : null;

    /// <summary>Whether the text is exactly eight hex letters, either case.</summary>
    internal static bool IsId(string? text) => text is not null && IdPattern.IsMatch(text);

    private static string Safe(string part) =>
        IsDeviceName(part) || part.EndsWith('.') ? part + "_" : part;

    private static bool IsDeviceName(string part) =>
        DeviceNames.Contains(part.Split('.')[0], StringComparer.OrdinalIgnoreCase);
}
