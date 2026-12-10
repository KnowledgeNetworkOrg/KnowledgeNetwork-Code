using KnowledgeNetworkCode.Capabilities;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Capabilities;

public sealed class CommandAnswerTests
{
    [Fact]
    public void Json_Facts_WritesThemUnderFactsWithEnumsByName()
    {
        var answer = CommandAnswer.Of(new { Group = CommandGroup.Read, Count = 2 });

        answer.Json().ShouldBe("""{"facts":{"group":"Read","count":2}}""");
    }

    [Fact]
    public void Json_Refusal_WritesTheKindAndTheSentence()
    {
        var answer = CommandAnswer.Refused(RefusalKind.NoSuchThing, "There is no such thing.");

        answer.Json().ShouldBe(
            """{"refused":{"kind":"NoSuchThing","sentence":"There is no such thing."}}""");
    }

    [Fact]
    public void Json_TextOutsideBasicLatin_WritesItAsEscapesOnly()
    {
        var answer = CommandAnswer.Of(new { text = "中文😀<" });

        var json = answer.Json();

        json.Any(character => character >= 128).ShouldBeFalse();
    }
}
