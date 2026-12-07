using System.Security;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

/// <summary>
/// What counts as "the disk said no", and what deliberately does not.
/// </summary>
public sealed class DiskErrorsTests
{
    public static TheoryData<Exception> DiskExceptions => new()
    {
        new IOException(),
        new UnauthorizedAccessException(),
        new ArgumentException(),
        new NotSupportedException(),
        new SecurityException(),
    };

    [Theory]
    [MemberData(nameof(DiskExceptions))]
    public void Includes_DiskException_IsTrue(Exception ex)
    {
        DiskErrors.Includes(ex).ShouldBeTrue();
    }

    [Fact]
    public void Includes_Cancelled_IsFalse()
    {
        // Cancelling a step is not a disk error, and swallowing it would leave a run working after
        // it had been told to stop.
        DiskErrors.Includes(new OperationCanceledException()).ShouldBeFalse();
    }

    [Fact]
    public void Includes_UnrelatedException_IsFalse()
    {
        DiskErrors.Includes(new InvalidOperationException()).ShouldBeFalse();
    }

    [Fact]
    public void Includes_SubclassOfIOException_IsTrue()
    {
        // A subclass is the same fault in a more specific shape, so it counts too.
        DiskErrors.Includes(new DirectoryNotFoundException()).ShouldBeTrue();
    }
}
