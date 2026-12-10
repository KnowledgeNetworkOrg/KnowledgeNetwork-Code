using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed class WhatDidTheJudgeReport(IRunCoordinator runs, IJudgeSessions sessions) : ICommand
{
    public CommandDescription Description { get; } = new(
        "what_did_the_judge_report",
        "Gives what the conflict judge reported for one run: each session's moment, the step it looked at, the situations it named, the questions it asked the person, the questions it found still open, the files it left or put back, and how it ended.",
        CommandGroup.Read,
        [new CommandInput("run", "The run's id.", true)]);

    public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken)
    {
        var id = call.Inputs["run"];
        var run = runs.Find(id);

        if (run is null)
        {
            return Task.FromResult(CommandAnswer.Refused(
                RefusalKind.NoSuchThing, $"There is no run called '{id}'."));
        }

        // Ordered here rather than left to the store, so the oldest-first promise is this command's.
        var rows = sessions.Of(run.Id)
            .OrderBy(session => session.Number)
            .Select(Session)
            .ToList();

        return Task.FromResult(CommandAnswer.Of(new JudgeReport
        {
            Run = run.Id,
            CardNumber = run.CardNumber,
            Judge = run.Judge,
            Count = rows.Count,
            Sessions = rows,
        }));
    }

    private static JudgeReportSession Session(JudgeSession session) => new()
    {
        Number = session.Number,
        Moment = session.Moment,
        Round = session.Round,
        Step = session.StepId,
        StepAttempt = session.StepAttempt,
        StartedAt = session.StartedAt,
        FinishedAt = session.FinishedAt,
        Agent = session.Agent,
        Model = session.Model,
        Effort = session.Effort,
        Outcome = session.Outcome,
        Summary = session.Summary,
        Situations = [.. session.Situations
            .Where(situation => situation.StillOpen is null)
            .Select(Situation)],
        StillOpen = [.. session.Situations
            .Where(situation => situation.StillOpen is not null)
            .Select(situation => new JudgeReportOpenQuestion
            {
                Concern = situation.StillOpen!,
                Missing = situation.Seen,
            })],
        FilesLeft = session.FilesLeft,
        FilesPutBack = session.FilesPutBack,
    };

    private static JudgeReportSituation Situation(JudgeSituation situation) => new()
    {
        Criterion = situation.Criterion,
        ProposedName = situation.ProposedName,
        Seen = situation.Seen,
        Evidence = situation.Evidence,
        WrittenBy = situation.WrittenBy,
        Asked = situation.Asked,
        Question = situation.Question,
    };
}
