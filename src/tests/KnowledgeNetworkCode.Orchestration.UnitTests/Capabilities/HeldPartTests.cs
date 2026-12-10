using KnowledgeNetworkCode.Capabilities;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Capabilities;

public sealed class HeldPartTests
{
    [Fact]
    public void Of_TextLongerThanAPart_GivesPartLengthCharactersAndWhereTheNextStarts()
    {
        var text = new string('a', HeldResults.PartLength + 10);

        var part = HeldPart.Of("held-abc", text, 0);

        part.Text.Length.ShouldBe(HeldResults.PartLength);
        part.Next.ShouldBe(HeldResults.PartLength);
    }

    [Fact]
    public void Of_FromNearTheEnd_GivesTheRestAndNoNext()
    {
        var text = new string('a', HeldResults.PartLength + 10);

        var part = HeldPart.Of("held-abc", text, HeldResults.PartLength);

        part.Text.Length.ShouldBe(10);
        part.Next.ShouldBeNull();
    }

    [Fact]
    public void Of_Always_SaysHeldAndGivesTheHandleAndTheSizeOfTheWholeText()
    {
        var text = new string('a', 12);

        var part = HeldPart.Of("held-abc", text, 0);

        part.Held.ShouldBeTrue();
        part.Handle.ShouldBe("held-abc");
        part.Size.ShouldBe(12);
        part.From.ShouldBe(0);
        part.Text.ShouldBe(text);
    }
}
