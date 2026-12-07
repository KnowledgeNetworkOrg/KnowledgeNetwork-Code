using KnowledgeNetworkCode.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Startup;

public sealed class UserFolderTests
{
    [Fact]
    public void Resolve_AConfiguredFolder_Wins()
    {
        var folder = UserFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-user"));

        folder.Path.ShouldBe(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "kn-user")));
    }

    [Fact]
    public void Resolve_None_IsKncodeUnderTheHomeFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        UserFolder.Resolve(null).Path.ShouldBe(Path.Combine(home, ".kncode"));
    }

    [Fact]
    public void SettingsFile_Always_IsSettingsJsonUnderTheFolder()
    {
        var folder = UserFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-user"));

        folder.SettingsFile.ShouldBe(Path.Combine(folder.Path, "settings.json"));
        folder.ComputerFile.ShouldBe(Path.Combine(folder.Path, "computer.json"));
    }
}
