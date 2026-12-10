using System.Text;
using KnowledgeNetworkCode.Capabilities;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Capabilities;

public sealed class MoreOfAHeldResultTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    private static readonly Caller OtherCaller = new("caller-2", "Another caller");

    [Fact]
    public void Description_Always_IsAReadCommandTakingARequiredHandleAndAnOptionalFrom()
    {
        var description = new MoreOfAHeldResult(new HeldResults()).Description;

        description.Name.ShouldBe("more_of_a_held_result");
        description.Group.ShouldBe(CommandGroup.Read);
        description.Inputs.Single(input => input.Name == "handle").Required.ShouldBeTrue();
        description.Inputs.Single(input => input.Name == "from").Required.ShouldBeFalse();
    }

    [Fact]
    public async Task RunAsync_NoFrom_GivesTheFirstPart()
    {
        var held = new HeldResults();
        var text = new string('a', HeldResults.PartLength + 10);
        var handle = held.Hold(Caller.Id, text);

        var part = await PartOf(held, Caller, handle);

        part.From.ShouldBe(0);
        part.Text.ShouldBe(text[..HeldResults.PartLength]);
        part.Next.ShouldBe(HeldResults.PartLength);
    }

    [Fact]
    public async Task RunAsync_FromGiven_GivesThePartFromThere()
    {
        var held = new HeldResults();
        var text = new string('a', HeldResults.PartLength + 10);
        var handle = held.Hold(Caller.Id, text);

        var part = await PartOf(held, Caller, handle, HeldResults.PartLength.ToString());

        part.From.ShouldBe(HeldResults.PartLength);
        part.Text.ShouldBe(text[HeldResults.PartLength..]);
        part.Next.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_PartsFollowedFromNext_JoinToTheWholeText()
    {
        var held = new HeldResults();
        var text = new string('a', (HeldResults.PartLength * 2) + 123);
        var handle = held.Hold(Caller.Id, text);
        var joined = new StringBuilder();
        string? from = null;

        while (true)
        {
            var part = await PartOf(held, Caller, handle, from);
            joined.Append(part.Text);

            if (part.Next is null)
            {
                break;
            }

            from = part.Next.Value.ToString();
        }

        joined.ToString().ShouldBe(text);
    }

    [Fact]
    public async Task RunAsync_TextFullOfCharactersThatNeedEscaping_EveryPartStaysUnderTheLimit()
    {
        var held = new HeldResults();
        var text = string.Concat(Enumerable.Repeat("\"\\", 30_000));
        var handle = held.Hold(Caller.Id, text);
        var joined = new StringBuilder();
        string? from = null;

        while (true)
        {
            var answer = await Ask(held, Caller, handle, from);

            answer.Json().Length.ShouldBeLessThanOrEqualTo(HeldResults.Limit);

            var part = answer.Facts.ShouldBeOfType<HeldPart>();

            joined.Append(part.Text);

            if (part.Next is null)
            {
                break;
            }

            from = part.Next.Value.ToString();
        }

        joined.ToString().ShouldBe(text);
    }

    [Fact]
    public async Task RunAsync_HandleOfAnotherCaller_RefusesWithTheSentenceAnUnknownHandleGets()
    {
        var held = new HeldResults();
        var handle = held.Hold(Caller.Id, "the held answer");
        const string NeverGiven = "held-000000000000";

        var other = await Ask(held, OtherCaller, handle, null);
        var unknown = await Ask(held, OtherCaller, NeverGiven, null);

        other.Refusal.ShouldNotBeNull();
        unknown.Refusal.ShouldNotBeNull();
        other.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        other.Refusal.Sentence.Replace(handle, "the handle", StringComparison.Ordinal)
            .ShouldBe(unknown.Refusal.Sentence.Replace(NeverGiven, "the handle", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_HandleNeverGiven_RefusesAsNoSuchThingAndSaysToAskAgain()
    {
        var answer = await Ask(new HeldResults(), Caller, "held-000000000000", null);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("ask the question again");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData(" 5")]
    [InlineData("")]
    [InlineData("15")]
    [InlineData("99999999999")]
    public async Task RunAsync_FromNotAWholeNumberOrOutsideTheText_RefusesAsWrongInput(string from)
    {
        var held = new HeldResults();
        const string Text = "the held answer";
        var handle = held.Hold(Caller.Id, Text);

        var answer = await Ask(held, Caller, handle, from);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
        answer.Refusal.Sentence.ShouldBe(
            $"The input 'from' must be a whole number from 0 to {Text.Length - 1}.");
    }

    private static async Task<HeldPart> PartOf(
        HeldResults held,
        Caller caller,
        string handle,
        string? from = null)
    {
        var answer = await Ask(held, caller, handle, from);

        return answer.Facts.ShouldBeOfType<HeldPart>();
    }

    private static Task<CommandAnswer> Ask(
        HeldResults held,
        Caller caller,
        string handle,
        string? from)
    {
        var inputs = new Dictionary<string, string> { ["handle"] = handle };

        if (from is not null)
        {
            inputs["from"] = from;
        }

        return new MoreOfAHeldResult(held).RunAsync(
            new CommandCall(caller, inputs), CancellationToken.None);
    }
}
