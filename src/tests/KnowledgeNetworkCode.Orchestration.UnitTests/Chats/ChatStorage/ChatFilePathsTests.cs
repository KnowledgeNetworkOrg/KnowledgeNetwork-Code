using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Chats.ChatStorage;

public sealed class ChatFilePathsTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "chats");

    [Fact]
    public void FolderOf_CardAndBoardPlaces_PutsThePlaceInThePath()
    {
        ChatFilePaths.FolderOf(Root, ChatPlaces.Card("acme/one", 12))
            .ShouldBe(Path.Combine(Root, "card", "acme", "one", "12"));
        ChatFilePaths.FolderOf(Root, ChatPlaces.Board("acme", 5))
            .ShouldBe(Path.Combine(Root, "board", "acme", "5"));
    }

    [Theory]
    [InlineData("con", "con_")]
    [InlineData("nul.txt", "nul.txt_")]
    [InlineData("com1", "com1_")]
    [InlineData("lpt9", "lpt9_")]
    [InlineData("foo.", "foo._")]
    [InlineData(".github", ".github")]
    [InlineData("one", "one")]
    [InlineData("a-b_c.d", "a-b_c.d")]
    public void FolderOf_PartWindowsWouldRefuseOrMisread_IsMadeSafe(string key, string expected)
    {
        var folder = ChatFilePaths.FolderOf(Root, new ChatPlace("card", key, false));

        Path.GetFileName(folder).ShouldBe(expected);
    }

    [Fact]
    public void FolderOf_KindWindowsWouldRefuse_IsMadeSafe()
    {
        var folder = ChatFilePaths.FolderOf(Root, new ChatPlace("con", "one", false));

        folder.ShouldBe(Path.Combine(Root, "con_", "one"));
    }

    [Fact]
    public void FolderOf_LongestCardOnGitHub_StaysUnder260WithTheDefaultDataFolder()
    {
        var root = @"C:\Users\someone-long-name-20\AppData\Local\KnowledgeNetwork-Code\chats";
        var place = ChatPlaces.Card($"{new string('o', 39)}/{new string('r', 100)}", 1234567890);
        var file = ChatFilePaths.FileNameOf(new DateTimeOffset(2026, 12, 11, 22, 15, 30, TimeSpan.Zero), "3fa9c2d1");

        var path = Path.Combine(ChatFilePaths.FolderOf(root, place), file);

        path.Length.ShouldBe(259);
        path.Length.ShouldBeLessThan(260);
    }

    [Fact]
    public void FileNameOf_StartTimeAndId_NamesTheFileAndSortsByStart()
    {
        var at = new DateTimeOffset(2026, 12, 11, 22, 15, 30, TimeSpan.Zero);

        var name = ChatFilePaths.FileNameOf(at, "3fa9c2d1");

        name.ShouldBe("20261211-221530-3fa9c2d1.jsonl");
        string.CompareOrdinal(ChatFilePaths.FileNameOf(at.AddSeconds(1), "3fa9c2d1"), name)
            .ShouldBeGreaterThan(0);
        Path.GetInvalidFileNameChars().ShouldNotContain(character => name.Contains(character));
    }

    [Theory]
    [InlineData("20261211-221530-3fa9c2d1.jsonl", "3fa9c2d1")]
    [InlineData("20261211-221530-3FA9C2D1.jsonl", "3fa9c2d1")]
    [InlineData("notes.txt", null)]
    [InlineData("20261211-221530-xyz.jsonl", null)]
    [InlineData("20261211-221530-3fa9c2d1.jsonl.bak", null)]
    [InlineData("3fa9c2d1.jsonl", null)]
    public void IdOf_FileName_IsTheIdOrNothing(string name, string? expected)
    {
        ChatFilePaths.IdOf(name).ShouldBe(expected);
    }

    [Theory]
    [InlineData("3fa9c2d1", true)]
    [InlineData("3FA9C2D1", true)]
    [InlineData("", false)]
    [InlineData("*", false)]
    [InlineData("..\\x", false)]
    [InlineData("3fa9c2d", false)]
    [InlineData("3fa9c2d12", false)]
    [InlineData("3fa9c2dg", false)]
    [InlineData("a/b", false)]
    public void IsId_NotEightHexLetters_IsFalse(string text, bool expected)
    {
        ChatFilePaths.IsId(text).ShouldBe(expected);
    }
}
