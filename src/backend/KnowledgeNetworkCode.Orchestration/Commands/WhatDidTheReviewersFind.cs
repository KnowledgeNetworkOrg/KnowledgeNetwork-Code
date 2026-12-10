using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed class WhatDidTheReviewersFind(IRunCoordinator runs) : ICommand
{
    public CommandDescription Description { get; } = new(
        "what_did_the_reviewers_find",
        "Lists one run's findings, one row each, from its reviews and its checks.",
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

        var findings = run.Findings.Select(Row).ToList();

        return Task.FromResult(CommandAnswer.Of(new RunFindings
        {
            Run = run.Id,
            CardNumber = run.CardNumber,
            Count = findings.Count,
            Findings = findings,
        }));
    }

    private static FindingRow Row(LedgerFinding finding) => new()
    {
        Id = finding.Id,
        Bucket = finding.Bucket,
        What = finding.What,
        File = finding.File,
        Line = finding.Line,
        Breaks = finding.Breaks,
        Failure = finding.Failure,
        Status = finding.Status,
        DuplicateOf = finding.DuplicateOf,
        Round = finding.Round,
        RaisedBy = finding.RaisedBy,
        RaisedByKind = finding.RaisedByKind,
        RaisedByRole = finding.RaisedByRole,
    };
}
