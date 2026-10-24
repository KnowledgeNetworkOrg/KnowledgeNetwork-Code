using KnowledgeNetwork.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

public sealed class ComputerOptionsTests
{
    [Fact]
    public void Name_Unset_IsTheHostName()
    {
        new ComputerOptions().Name.ShouldBe(Environment.MachineName);
    }

    [Fact]
    public void Name_Set_IsKept()
    {
        new ComputerOptions { Name = "study" }.Name.ShouldBe("study");
    }
}
