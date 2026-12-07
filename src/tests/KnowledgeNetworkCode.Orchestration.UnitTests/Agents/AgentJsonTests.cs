using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>
/// The JSON reads both event readers make, checked once here rather than twice through each reader.
/// </summary>
public sealed class AgentJsonTests
{
    /// <summary>A copy of Claude Code's reader's own list, which is private to it.</summary>
    private static readonly string[] ClaudeKeys =
        ["command", "file_path", "path", "pattern", "url", "prompt"];

    /// <summary>A copy of opencode's reader's own list, which spells the file path differently.</summary>
    private static readonly string[] OpencodeKeys =
        ["command", "filePath", "path", "pattern", "query", "url", "prompt", "skill"];

    [Fact]
    public void Text_NullOrMissingKey_ReturnsNull()
    {
        // A field the vendor did not send is absent, never an empty string that reads as a value.
        AgentJson.Text(null, "type").ShouldBeNull();
        AgentJson.Text(new JsonObject(), "type").ShouldBeNull();
    }

    [Fact]
    public void Number_NullOrMissingKey_ReturnsNull()
    {
        // The same as Text: an unreported number must not read as zero.
        AgentJson.Number(null, "cost").ShouldBeNull();
        AgentJson.Number(new JsonObject(), "cost").ShouldBeNull();
    }

    [Fact]
    public void NotBlank_Whitespace_ReturnsNull()
    {
        // A field that is only whitespace is as absent as one never sent; otherwise it is trimmed.
        AgentJson.NotBlank("   ").ShouldBeNull();
        AgentJson.NotBlank("  said  ").ShouldBe("said");
    }

    [Fact]
    public void Flatten_StringContent_ReturnsTheText()
    {
        // A tool result arrives as a plain string for some tools.
        AgentJson.Flatten(JsonNode.Parse("\"OKMARKER\"")).ShouldBe("OKMARKER");
    }

    [Fact]
    public void Flatten_BlockList_JoinsBlockText()
    {
        // Other tools answer with a list of blocks, whose text is what a person would read.
        var blocks = JsonNode.Parse("""[{"type":"text","text":"one"},{"type":"text","text":"two"}]""");

        AgentJson.Flatten(blocks).ShouldBe("one two");
    }

    [Fact]
    public void Shorten_MultiLineText_FoldsOntoOneLine()
    {
        // The board takes one line, so the newlines are folded. The cut is Shortened's, tested there.
        AgentJson.Shorten("a\r\nb").ShouldBe("a b");
    }

    [Fact]
    public void DescribeInput_ClaudeKeys_UsesTheFilePath()
    {
        // file_path is Claude's spelling, so only its reader hands over the key that finds it.
        var input = JsonNode.Parse("""{"file_path":"src/a.ts"}""");

        AgentJson.DescribeInput(input, ClaudeKeys).ShouldBe("src/a.ts");
    }

    [Fact]
    public void DescribeInput_OpencodeKeys_UsesTheFilePath()
    {
        // filePath is opencode's spelling, so only its reader hands over the key that finds it.
        var input = JsonNode.Parse("""{"filePath":"src/a.ts"}""");

        AgentJson.DescribeInput(input, OpencodeKeys).ShouldBe("src/a.ts");
    }

    [Fact]
    public void DescribeInput_KeyNotInList_FallsBackToWholeInput()
    {
        // The keys are the caller's, not a mix of both lists: opencode's spelling is not among
        // Claude's, so the whole input is shown rather than a blank.
        var input = JsonNode.Parse("""{"filePath":"src/a.ts"}""");

        AgentJson.DescribeInput(input, ClaudeKeys).ShouldBe("""{"filePath":"src/a.ts"}""");
    }
}
