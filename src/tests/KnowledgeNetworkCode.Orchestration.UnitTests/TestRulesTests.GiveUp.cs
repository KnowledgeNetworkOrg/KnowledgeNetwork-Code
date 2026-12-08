using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

/// <summary>The rule against a test typing its own give-up time.</summary>
public sealed partial class TestRulesTests
{
    [Fact]
    public void GiveUpTimeRule_Always_FlagsATypedTimeAndAllowsTheSharedOne()
    {
        using var folder = new TempFolder("kn-rules-");
        var planted = Path.Combine(folder.Path, "Planted");

        var timeSpan = "Time" + "Span";
        var second = timeSpan + ".From" + "Seconds(1)";
        var typed = "new " + "CancellationTokenSource(" + second + ")";
        var cancel = "stop." + "CancelAfter(" + second + ")";
        var made = "wait." + "Wait(new " + timeSpan + "(0, 0, 1))";
        var field = "private static readonly " + timeSpan + " Patience = " + second + ";";
        var fieldSource = "new " + "CancellationTokenSource(Patience)";
        var fieldCancel = "stop." + "CancelAfter(Patience)";
        var allowed = "new " + "CancellationTokenSource(TestWaits.StuckAfter)";
        var targetTyped = "CancellationTokenSource stop = " + "new(" + second + ");";
        var milliseconds = "new " + "CancellationTokenSource(5000)";
        var millisecondsCancel = "stop." + "CancelAfter(5000)";
        var targetTypedField = "CancellationTokenSource stop = " + "new(Patience);";
        var allowedToken = "new " + "CancellationTokenSource(token)";
        var allowedMade = "var timeout = new " + "TimeSpan(0, 0, 1);";
        var allowedWait = "wait." + "WaitAsync(token)";
        var local = "var patience = " + second + ";";
        var localSource = "new " + "CancellationTokenSource(patience)";
        var wrapped = "new " + "CancellationTokenSource(";
        var wrappedTime = second + ");";

        Directory.CreateDirectory(planted);
        File.WriteAllLines(
            Path.Combine(planted, "GiveUpTests.cs"),
            [
                typed, cancel, made, field, fieldSource, fieldCancel, allowed, targetTyped,
                milliseconds, millisecondsCancel, targetTypedField, allowedToken, allowedMade,
                allowedWait, local, localSource, wrapped, wrappedTime,
            ]);

        GiveUpTimeOffences(folder.Path).Order().ShouldBe(
            new[]
            {
                "Planted/GiveUpTests.cs:1", "Planted/GiveUpTests.cs:2", "Planted/GiveUpTests.cs:3",
                "Planted/GiveUpTests.cs:5", "Planted/GiveUpTests.cs:6", "Planted/GiveUpTests.cs:8",
                "Planted/GiveUpTests.cs:9", "Planted/GiveUpTests.cs:10", "Planted/GiveUpTests.cs:11",
                "Planted/GiveUpTests.cs:16", "Planted/GiveUpTests.cs:17",
            }.Order());
    }
}
