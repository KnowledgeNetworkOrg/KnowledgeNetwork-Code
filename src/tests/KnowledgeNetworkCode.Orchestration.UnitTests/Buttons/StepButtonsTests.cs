using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Buttons;

/// <summary>A later check press replaces everything the earlier one said, its BLOCKED line included.</summary>
public sealed class StepButtonsTests
{
    [Fact]
    public void TryRecordCheck_BlockedThenFail_DropsTheBlockedLine()
    {
        var buttons = new StepButtons(
            new ButtonServer(NullLogger<ButtonServer>.Instance),
            "token",
            "run",
            1,
            "http://127.0.0.1:9/buttons/token/mcp",
            ButtonSet.Check,
            null);

        buttons.TryRecordCheck(CheckVerdict.Blocked, "no SDK").ShouldBeNull();
        buttons.CheckLine.ShouldBe("no SDK");

        buttons.TryRecordCheck(CheckVerdict.Fail, null).ShouldBeNull();

        buttons.CheckVerdict.ShouldBe(CheckVerdict.Fail);
        buttons.CheckLine.ShouldBeNull();
    }
}
