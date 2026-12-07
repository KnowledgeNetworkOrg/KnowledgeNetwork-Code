using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Buttons;

/// <summary>The button a Review or a Check presses to report one finding (#213).</summary>
public static class ReportFindingButton
{
    public const string Name = "report_finding";

    public const string Description =
        "Report one finding, before you end. Press once for each finding. A review gives its bucket "
        + "(MUST_FIX: wrong, or missing something the card requires; OPTIONAL: worth fixing, the change "
        + "is right without it; NIT: minor, such as wording, naming or layout), what is wrong, the file "
        + "and line, and the card line it breaks or the behaviour that goes wrong. When the problem is "
        + "one the open findings you were handed already hold, give its id instead of reporting it as "
        + "new. A check presses once for each failure, always MUST_FIX, and names the failure by the "
        + "failing test's full name, or for a build error by its file and error code; the file and line "
        + "are optional for a check.";

    public const string Schema =
        """{"type":"object","properties":{"bucket":{"type":"string","enum":["MUST_FIX","OPTIONAL","NIT"]},"what":{"type":"string"},"file":{"type":"string"},"line":{"type":"integer","minimum":1},"breaks":{"type":"string"},"failure":{"type":"string"},"id":{"type":"string"}},"required":["bucket","what"],"additionalProperties":false}""";

    public static OfferedButton Offered { get; } = new(Name, Description, Schema);

    /// <summary>What a press says, or the sentence saying what to press instead.</summary>
    public static (FindingReport? Report, string? Refusal) Read(
        JsonObject? arguments,
        bool check,
        FindingsHanded? handed)
    {
        var bucket = BucketOf(ButtonArguments.Text(arguments, "bucket"));
        var what = ButtonArguments.Text(arguments, "what");
        var file = ButtonArguments.Text(arguments, "file");
        var line = ButtonArguments.Integer(arguments, "line");
        var breaks = ButtonArguments.Text(arguments, "breaks");
        var failure = ButtonArguments.Text(arguments, "failure");
        var id = ButtonArguments.Text(arguments, "id");

        if (what is null)
        {
            return (null, "Not recorded: say what is wrong.");
        }

        if (check)
        {
            if (bucket != FindingBucket.MustFix)
            {
                return (null, "Not recorded: every failure a check reports is MUST_FIX.");
            }

            if (failure is null || failure.Trim().Length == 0)
            {
                return (null, "Not recorded: name the failure by the failing test's full name, or for a build error by its file and error code.");
            }

            if (id is not null)
            {
                return (null, "Not recorded: a check's failure is found again by its name, not by an id.");
            }

            return (new FindingReport
            {
                Bucket = FindingBucket.MustFix,
                What = what,
                File = file,
                Line = line,
                Breaks = breaks,
                Failure = failure,
            }, null);
        }

        if (bucket is not { } named)
        {
            return (null, "Not recorded: bucket must be one of MUST_FIX, OPTIONAL, NIT.");
        }

        if (string.IsNullOrWhiteSpace(file) || line is not >= 1 || string.IsNullOrWhiteSpace(breaks))
        {
            return (null, "Not recorded: a review's finding needs its file, its line, and the card line it breaks or the behaviour that goes wrong.");
        }

        if (failure is not null)
        {
            return (null, "Not recorded: only a check names a failure.");
        }

        if (id is not null)
        {
            if (handed?.RaisableAgain.Any(finding => finding.Id == id) != true)
            {
                return (null, $"Not recorded: {id} is not a finding a review raised. Report it without an id if it is new.");
            }

            return (new FindingReport
            {
                Id = id,
                RaisedAgain = true,
                Bucket = named,
                What = what,
                File = file,
                Line = line,
                Breaks = breaks,
            }, null);
        }

        return (new FindingReport
        {
            Bucket = named,
            What = what,
            File = file,
            Line = line,
            Breaks = breaks,
        }, null);
    }

    public static string Word(FindingBucket bucket) => bucket switch
    {
        FindingBucket.MustFix => "MUST_FIX",
        FindingBucket.Optional => "OPTIONAL",
        FindingBucket.Nit => "NIT",
        _ => bucket.ToString().ToUpperInvariant(),
    };

    private static FindingBucket? BucketOf(string? said) => said switch
    {
        _ when string.Equals(said, "MUST_FIX", StringComparison.OrdinalIgnoreCase) => FindingBucket.MustFix,
        _ when string.Equals(said, "OPTIONAL", StringComparison.OrdinalIgnoreCase) => FindingBucket.Optional,
        _ when string.Equals(said, "NIT", StringComparison.OrdinalIgnoreCase) => FindingBucket.Nit,
        _ => null,
    };
}
