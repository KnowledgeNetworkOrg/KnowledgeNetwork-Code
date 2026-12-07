using System.Collections.Concurrent;
using System.Text;
using KnowledgeNetworkCode.Orchestration.Processes;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>
/// Names each git program the process it belongs to, and keeps a record of every call.
/// </summary>
/// <remarks>
/// Git is what says how many programs a call starts, through <c>GIT_TRACE2_EVENT</c>, but that
/// variable is process-wide and cannot tell one test from another. Setting
/// <c>GIT_TRACE2_PARENT_SID</c> here puts the test's token in front of the session id git gives
/// the program, and of every program that one starts, so the trace file says whose it is even
/// when classes run side by side. A git program with no token in front of it is reported as
/// unattributed, which is how a start that missed this wrapper shows.
/// </remarks>
internal sealed class LaunchCountingProcessRunner(IProcessRunner inner, string outputFolder)
    : IProcessRunner
{
    private static readonly object WriteLock = new();

    private static readonly ConcurrentDictionary<string, int> Tokens = new();

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static int _nextToken;

    public Task<ProcessResult> RunAsync(
        ProcessRequest request,
        CancellationToken cancellationToken = default)
    {
        var (token, className, testName) = CurrentTest();
        var counted = request;

        if (string.Equals(request.FileName, "git", StringComparison.OrdinalIgnoreCase))
        {
            var environment = new Dictionary<string, string>(
                request.Environment ?? new Dictionary<string, string>())
            {
                ["GIT_TRACE2_PARENT_SID"] = token,
            };

            counted = request with { Environment = environment };
        }

        Record(token, className, testName, request.FileName);

        return inner.RunAsync(counted, cancellationToken);
    }

    private static (string Token, string ClassName, string TestName) CurrentTest()
    {
        var test = TestContext.Current.Test;

        if (test is null)
        {
            return ("count-0", "", "");
        }

        var testCase = test.TestCase;
        var className = testCase.TestClassName ?? "";
        var testName = testCase.TestMethodName ?? "";
        var key = string.IsNullOrEmpty(test.UniqueID)
            ? className + "." + testName
            : test.UniqueID;

        var number = Tokens.GetOrAdd(key, _ => Interlocked.Increment(ref _nextToken));

        return ($"count-{number}", className, testName);
    }

    private void Record(string token, string className, string testName, string program)
    {
        var line = string.Join(
            '\t',
            OneLine(token),
            OneLine(className),
            OneLine(testName),
            OneLine(program)) + Environment.NewLine;

        Directory.CreateDirectory(outputFolder);

        lock (WriteLock)
        {
            File.AppendAllText(Path.Combine(outputFolder, "calls.tsv"), line, Utf8NoBom);
        }
    }

    private static string OneLine(string value) =>
        value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
