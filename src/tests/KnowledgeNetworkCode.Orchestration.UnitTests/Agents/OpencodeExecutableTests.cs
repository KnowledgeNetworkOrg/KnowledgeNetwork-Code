using KnowledgeNetworkCode.Orchestration.Agents;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>
/// Finding the opencode program on a Windows machine, from folders shaped like the ones npm leaves.
/// </summary>
public sealed class OpencodeExecutableTests
{
    private const string NotWindows = "This is about the folders npm leaves on Windows.";

    public static bool OnWindows => OperatingSystem.IsWindows();

    [Fact(Skip = NotWindows, SkipUnless = nameof(OnWindows), SkipType = typeof(OpencodeExecutableTests))]
    public void Resolve_WrapperBesideOpencode2sPackage_ReturnsTheProgramInsideThePackage()
    {
        // npm leaves an opencode.cmd wrapper on PATH, which a program cannot be started from by name.
        using var folder = new TempFolder("kn-opencode-");
        var program = Place(folder, "node_modules", "@opencode", "cli", "bin", "opencode.exe");
        Place(folder, "opencode.cmd");

        OpencodeExecutable.Resolve("opencode", [folder.Path]).ShouldBe(program);
    }

    [Fact(Skip = NotWindows, SkipUnless = nameof(OnWindows), SkipType = typeof(OpencodeExecutableTests))]
    public void Resolve_RealProgramInAFolder_ReturnsIt()
    {
        using var folder = new TempFolder("kn-opencode-");
        var program = Place(folder, "opencode.exe");

        OpencodeExecutable.Resolve("opencode", [folder.Path]).ShouldBe(program);
    }

    [Fact(Skip = NotWindows, SkipUnless = nameof(OnWindows), SkipType = typeof(OpencodeExecutableTests))]
    public void Resolve_WrapperBesideOpencode1sPackage_ReturnsTheNameUnchanged()
    {
        // The launch command is opencode 2's, which opencode 1 rejects, so finding 1 would only
        // move the failure from "could not start" to an unrecognised option.
        using var folder = new TempFolder("kn-opencode-");
        Place(folder, "node_modules", "opencode-ai", "bin", "opencode.exe");
        Place(folder, "opencode.cmd");

        OpencodeExecutable.Resolve("opencode", [folder.Path]).ShouldBe("opencode");
    }

    [Fact(Skip = NotWindows, SkipUnless = nameof(OnWindows), SkipType = typeof(OpencodeExecutableTests))]
    public void Resolve_NothingInTheFolders_ReturnsTheNameUnchanged()
    {
        using var folder = new TempFolder("kn-opencode-");

        OpencodeExecutable.Resolve("opencode", [folder.Path]).ShouldBe("opencode");
    }

    /// <summary>An empty file at <paramref name="parts"/> inside the folder, made with its folders.</summary>
    private static string Place(TempFolder folder, params string[] parts)
    {
        var path = Path.Combine([folder.Path, .. parts]);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");

        return path;
    }
}
