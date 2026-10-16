namespace KnowledgeNetwork.Orchestration.Tests.Support.Fakes;

/// <summary>
/// A clock whose timers are a thousand times shorter, so a test can wait out a silence measured in
/// minutes without waiting minutes.
/// </summary>
/// <remarks>
/// Only <see cref="CreateTimer"/> is hurried, which is what <c>Task.Delay</c> and the silence watch
/// use. An infinite due time or period passes through unreduced, because dividing it would turn a
/// timer that never fires into one that fires at once.
/// </remarks>
internal sealed class HurriedTime : TimeProvider
{
    public override ITimer CreateTimer(
        TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        base.CreateTimer(callback, state, Hurry(dueTime), Hurry(period));

    private static TimeSpan Hurry(TimeSpan span) => span == Timeout.InfiniteTimeSpan ? span : span / 1000;
}
