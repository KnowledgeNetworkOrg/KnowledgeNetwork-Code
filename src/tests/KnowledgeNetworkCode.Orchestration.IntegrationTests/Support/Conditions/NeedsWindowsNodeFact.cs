using System.Runtime.CompilerServices;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// A test that needs Node on Windows, skipped anywhere else. Windows is where a batch file is run
/// through <c>cmd.exe</c>, which is the behaviour under test, and npm arrives with Node.
/// </summary>
internal sealed class NeedsWindowsNodeFact : FactAttribute
{
    public NeedsWindowsNodeFact([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "This is about how Windows starts a batch file.";
        }
        else if (!Toolchain.HasNode)
        {
            Skip = "Node is not on PATH, and npm comes with it.";
        }
    }
}
