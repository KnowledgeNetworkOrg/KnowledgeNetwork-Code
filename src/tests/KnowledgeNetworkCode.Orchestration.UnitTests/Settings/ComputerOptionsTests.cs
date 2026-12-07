using System.Text;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Configuration;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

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

    [Fact]
    public void PickedBranches_Unset_StartsEmpty()
    {
        new ComputerOptions().PickedBranches.ShouldBeEmpty();
    }

    [Fact]
    public void PickedBranches_InTheComputerFileWithADrivePath_BindEachPathAndBranch()
    {
        using var file = new MemoryStream(Encoding.UTF8.GetBytes(
            """{ "Computer": { "PickedBranches": [ { "Path": "D:\\projects\\one", "Branch": "release/1" } ] } }"""));

        var computer = new ConfigurationBuilder().AddJsonStream(file).Build()
            .GetSection(ComputerOptions.SectionName)
            .Get<ComputerOptions>()!;

        var pick = computer.PickedBranches.ShouldHaveSingleItem();

        pick.Path.ShouldBe(@"D:\projects\one");
        pick.Branch.ShouldBe("release/1");
    }
}
