using System.Reflection;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>
/// The shape of the agent step runner itself, rather than what one run of a step does.
/// </summary>
public sealed class AgentStepRunnerTests
{
    [Fact]
    public void Constructor_Always_TakesNoOptionalParts()
    {
        // A part left out changes what a run does without a word, so the tool always provides every
        // part and the test builder is the only place allowed to leave one out.
        var optional = typeof(AgentStepRunner)
            .GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .SelectMany(constructor => constructor.GetParameters())
            .Where(parameter => parameter.HasDefaultValue)
            .Select(parameter => parameter.Name);

        optional.ShouldBeEmpty();
    }
}
