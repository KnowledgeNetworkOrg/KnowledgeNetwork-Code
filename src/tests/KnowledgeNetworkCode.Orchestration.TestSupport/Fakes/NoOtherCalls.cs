using System.Reflection;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>Checks that an NSubstitute fake received no call but the ones a test names.</summary>
/// <remarks>
/// NSubstitute does not know which calls a test already checked with <c>Received()</c>, so the test
/// names them.
/// </remarks>
internal static class NoOtherCalls
{
    /// <summary>Fails, listing every call, when <paramref name="fake"/> received a call to a member not named.</summary>
    /// <param name="members">
    /// The members the test expects calls to, as <c>nameof(IRunStore.Find)</c>. A property is named
    /// by the property, whether it was read or written.
    /// </param>
    public static void ShouldHaveReceivedNoCallsBut<T>(this T fake, params string[] members)
        where T : class
    {
        var others = fake
            .ReceivedCalls()
            .Where(call => !members.Contains(MemberOf(call.GetMethodInfo())))
            .Select(call => $"{MemberOf(call.GetMethodInfo())}({string.Join(", ", call.GetArguments().Select(Shown))})")
            .ToList();

        others.ShouldBeEmpty($"{typeof(T).Name} received calls to members the test did not name");
    }

    private static string MemberOf(MethodInfo method) =>
        method.IsSpecialName && method.Name.IndexOf('_') is var underscore and > 0
            ? method.Name[(underscore + 1)..]
            : method.Name;

    private static string Shown(object? argument) => argument?.ToString() ?? "null";
}
