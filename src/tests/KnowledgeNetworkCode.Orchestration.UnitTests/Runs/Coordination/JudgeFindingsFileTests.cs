using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.TestSupport.Files;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

public sealed class JudgeFindingsFileTests
{
    [Fact]
    public async Task WriteFileAsync_ANewFindingBesideAnOpenOne_HoldsBothIDsWithTheirLines()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1"), Report("R1-2")) });

        using var json = await Written(run);
        var findings = json.RootElement;

        findings.GetArrayLength().ShouldBe(2);
        findings[0].GetProperty("id").GetString().ShouldBe("R1-1");
        findings[0].GetProperty("file").GetString().ShouldBe("src/Reader.cs");
        findings[0].GetProperty("line").GetInt32().ShouldBe(2);
        findings[1].GetProperty("id").GetString().ShouldBe("R1-2");
        findings[1].GetProperty("file").GetString().ShouldBe("src/Reader.cs");
        findings[1].GetProperty("line").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task WriteFileAsync_AFixSaysFixedAndAReviewerKeepsItOpen_HoldsBothAnswersInOrder()
    {
        var run = ReviewFixReview(
            Reported(Report("R1-1")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "changed it")),
            Answered(AnswerAt("R1-1", FindingAnswerKind.StillOpen, "still wrong")));

        using var json = await Written(run);
        var history = json.RootElement[0].GetProperty("history");

        history.GetArrayLength().ShouldBe(2);
        history[0].GetProperty("kind").GetString().ShouldBe("answer");
        history[0].GetProperty("answer").GetString().ShouldBe("fixed");
        history[0].GetProperty("reason").GetString().ShouldBe("changed it");
        history[0].GetProperty("step").GetProperty("id").GetInt32().ShouldBe(run.Steps[1].Id);
        history[1].GetProperty("answer").GetString().ShouldBe("stillOpen");
        history[1].GetProperty("step").GetProperty("id").GetInt32().ShouldBe(run.Steps[2].Id);
    }

    [Fact]
    public async Task WriteFileAsync_OppositePressesByTwoReviewers_NameEachReviewer()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 2),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 2),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 2)
                    .AsReviewer(ReviewerRole.Second))
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(1, step => step with { Findings = Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "changed it")) })
            .WithStep(2, step => step with { Findings = Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed)) })
            .WithStep(3, step => step with { Findings = Reported(Report("R1-1", again: true)) });

        using var json = await Written(run);
        var history = json.RootElement[0].GetProperty("history").EnumerateArray().ToList();

        history.Single(entry => entry.GetProperty("step").GetProperty("reviewer").GetString() == "journey")
            .GetProperty("answer").GetString().ShouldBe("fixed");

        var raisedAgain = history.Single(
            entry => entry.GetProperty("step").GetProperty("reviewer").GetString() == "second");

        raisedAgain.GetProperty("kind").GetString().ShouldBe("report");
        raisedAgain.GetProperty("bucket").GetString().ShouldBe("mustFix");
        raisedAgain.GetProperty("raisedAgain").GetBoolean().ShouldBeTrue();
        raisedAgain.GetProperty("reason").GetString().ShouldBe("something is wrong");
    }

    [Fact]
    public async Task WriteFileAsync_AFindingAndACheckFailure_KeepEveryField()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Check().InTheBlock(RunStepBlockPart.Tests))
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1", bucket: FindingBucket.Optional)) })
            .WithStep(1, step => step with
            {
                Findings = Answered(AnswerAt("R1-1", FindingAnswerKind.Fixed, "changed it")),
            })
            .WithStep(2, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = CheckFailed("ReaderTests.Buffers", "the reader test fails", "the suite must pass"),
            });

        using var json = await Written(run);
        var findings = json.RootElement.EnumerateArray().ToList();

        var reviewed = findings.Single(finding => finding.GetProperty("id").GetString() == "R1-1");

        reviewed.GetProperty("bucket").GetString().ShouldBe("optional");
        reviewed.GetProperty("status").GetString().ShouldBe("claimedFixed");
        reviewed.GetProperty("what").GetString().ShouldBe("something is wrong");
        reviewed.GetProperty("breaks").GetString().ShouldBe("the card says so");
        reviewed.GetProperty("failure").ValueKind.ShouldBe(JsonValueKind.Null);

        var failed = findings.Single(
            finding => finding.GetProperty("failure").GetString() == "ReaderTests.Buffers");

        failed.GetProperty("bucket").GetString().ShouldBe("mustFix");
        failed.GetProperty("status").GetString().ShouldBe("open");
        failed.GetProperty("what").GetString().ShouldBe("the reader test fails");
        failed.GetProperty("breaks").GetString().ShouldBe("the suite must pass");
    }

    [Fact]
    public async Task WriteFileAsync_AFixLeavesAFindingUnanswered_MarksTheAnswerMissed()
    {
        var run = ReviewAndFix(Reported(Report("R1-1")), new StepFindings());

        using var json = await Written(run);
        var history = json.RootElement[0].GetProperty("history");

        history.GetArrayLength().ShouldBe(1);

        var answer = history[0];

        answer.GetProperty("kind").GetString().ShouldBe("answer");
        answer.GetProperty("answer").GetString().ShouldBe("notFixed");
        answer.GetProperty("missed").GetBoolean().ShouldBeTrue();
        answer.GetProperty("step").GetProperty("id").GetInt32().ShouldBe(run.Steps[1].Id);
    }

    [Fact]
    public async Task WriteFileAsync_TwoFindingsOnOneProblem_HoldTheDuplicateOnlyWhenMarked()
    {
        var unmarked = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1"), Report("R1-2")) });
        var marked = ReviewAndFix(
            Reported(Report("R1-1"), Report("R1-2")),
            Answered(AnswerAt("R1-2", FindingAnswerKind.Duplicate, duplicateOf: "R1-1")));

        using var unmarkedJson = await Written(unmarked);
        using var markedJson = await Written(marked);

        unmarkedJson.RootElement.EnumerateArray()
            .ShouldAllBe(finding => finding.GetProperty("duplicateOf").ValueKind == JsonValueKind.Null);
        markedJson.RootElement.EnumerateArray()
            .Single(finding => finding.GetProperty("id").GetString() == "R1-2")
            .GetProperty("duplicateOf").GetString().ShouldBe("R1-1");
        markedJson.RootElement.EnumerateArray()
            .Single(finding => finding.GetProperty("id").GetString() == "R1-1")
            .GetProperty("duplicateOf").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task WriteFileAsync_FindingsFromBothLoops_NameTheirOwnLoop()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1))
            .Build()
            .WithStep(0, step => step with { Findings = Reported(Report("R1-1")) })
            .WithStep(1, step => step with { Findings = Reported(Report("R1-2")) });

        using var json = await Written(run);

        json.RootElement[0].GetProperty("raisedBy").GetProperty("loop").GetString().ShouldBe("review");
        json.RootElement[0].GetProperty("raisedBy").GetProperty("round").GetInt32().ShouldBe(1);
        json.RootElement[1].GetProperty("raisedBy").GetProperty("loop").GetString().ShouldBe("land");
        json.RootElement[1].GetProperty("raisedBy").GetProperty("round").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task WriteFileAsync_ARunWithNoFindings_WritesAnEmptyList()
    {
        using var json = await Written(RunBuilder.Usual().Build());

        json.RootElement.ValueKind.ShouldBe(JsonValueKind.Array);
        json.RootElement.GetArrayLength().ShouldBe(0);
    }

    private static async Task<JsonDocument> Written(Run run)
    {
        using var folder = new TempFolder("kn-findings-");

        await JudgeFindingsFile.WriteFileAsync(run, folder.Path);

        return JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder.Path, "findings.json")));
    }

    private static Run ReviewAndFix(StepFindings review, StepFindings fix) =>
        RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .WithStep(0, step => step with { Findings = review })
            .WithStep(1, step => step with { Findings = fix });

    private static Run ReviewFixReview(StepFindings review, StepFindings fix, StepFindings later) =>
        RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 2))
            .Build()
            .WithStep(0, step => step with { Findings = review })
            .WithStep(1, step => step with { Findings = fix })
            .WithStep(2, step => step with { Findings = later });

    private static StepFindings Reported(params FindingReport[] reports) => new() { Reports = reports };

    private static StepFindings Answered(params FindingAnswer[] answers) => new() { Answers = answers };

    private static StepFindings CheckFailed(string failure, string what, string breaks) => new()
    {
        Reports =
        [
            new FindingReport
            {
                Bucket = FindingBucket.MustFix,
                What = what,
                Breaks = breaks,
                Failure = failure,
            },
        ],
    };

    private static FindingReport Report(
        string? id = null,
        FindingBucket bucket = FindingBucket.MustFix,
        bool again = false) => new()
        {
            Id = id,
            RaisedAgain = again,
            Bucket = bucket,
            What = "something is wrong",
            File = "src/Reader.cs",
            Line = 2,
            Breaks = "the card says so",
        };

    private static FindingAnswer AnswerAt(
        string id,
        FindingAnswerKind answer,
        string? because = null,
        string? duplicateOf = null) => new()
        {
            Id = id,
            Answer = answer,
            Because = because,
            DuplicateOf = duplicateOf,
        };
}
