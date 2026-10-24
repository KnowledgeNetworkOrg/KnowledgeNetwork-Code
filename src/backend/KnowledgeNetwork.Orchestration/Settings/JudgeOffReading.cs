using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>
/// Turns a judge agent of <c>off</c>, in any case, into the blank <see cref="JudgeOptions.Agent"/>
/// that means no judge.
/// </summary>
/// <remarks>
/// A blank in a file would not unset the shipped agent below it, so the page and the first-start
/// move write <c>off</c> instead. <c>JudgePick.From</c> already reads a blank as no judge.
/// </remarks>
public sealed class JudgeOffReading : IPostConfigureOptions<JudgeOptions>
{
    public void PostConfigure(string? name, JudgeOptions options)
    {
        if (string.Equals(options.Agent?.Trim(), "off", StringComparison.OrdinalIgnoreCase))
        {
            options.Agent = "";
        }
    }
}
