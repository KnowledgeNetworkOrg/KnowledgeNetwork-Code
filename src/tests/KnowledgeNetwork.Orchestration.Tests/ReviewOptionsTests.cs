using KnowledgeNetwork.Orchestration.Settings;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The bounds on how many review rounds a run may carry.
/// </summary>
/// <remarks>
/// The API refuses a bad number with the sentence this method returns, and the workflow source
/// caps the list it builds from the same value, so the rule and the words the person reads have
/// one home rather than living in whichever caller happens to ask first.
/// </remarks>
public sealed class ReviewOptionsTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void Refusal_OutsideTheRange_SaysTheRange(int rounds) =>
        Assert.Equal(
            "Review rounds must be a whole number from 0 to 3.",
            new ReviewOptions { Rounds = rounds }.Refusal());

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Refusal_InsideTheRange_SaysNothing(int rounds) =>
        Assert.Null(new ReviewOptions { Rounds = rounds }.Refusal());
}
