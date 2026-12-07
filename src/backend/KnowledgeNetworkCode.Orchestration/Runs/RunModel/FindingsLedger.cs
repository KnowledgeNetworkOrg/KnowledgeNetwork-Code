namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>
/// Every finding a run's Reviews and Checks raised, and what each answer made of it (#213).
/// </summary>
/// <remarks>
/// Only reads a run, as <see cref="LoopRules"/> only decides: it never touches the store or git. The
/// presses are stored on the steps; this is the one place they become findings with IDs and statuses.
/// </remarks>
public static class FindingsLedger
{
    /// <summary>What a Nit left past the cutoff is answered with (ADR-013 §4).</summary>
    public const string NitCutoffReason = "past the Nit cutoff";

    /// <summary>The number one more than the highest any finding ID already uses, or 1.</summary>
    /// <remarks>A dropped step's numbers count too, so one is never given again.</remarks>
    public static int NextNumber(Run run)
    {
        var highest = 0;

        foreach (var step in run.Steps.Concat(run.DroppedSteps))
        {
            foreach (var report in step.Findings?.Reports ?? [])
            {
                if (NumberIn(report.Id) is { } number)
                {
                    highest = Math.Max(highest, number);
                }
            }
        }

        return highest + 1;
    }

    /// <summary>Every finding the run's steps recorded, in the order they were first raised.</summary>
    public static IReadOnlyList<LedgerFinding> Of(Run run)
    {
        var state = Apply(run, run.Steps.Count);

        return state.Order.Select(id => state.Findings[id].ToLedgerFinding()).ToList();
    }

    /// <summary>The ledger with the steps up to and including <paramref name="position"/> applied.</summary>
    /// <remarks>
    /// No step is left out, unlike what a second reviewer is handed: it reads where a review left
    /// the findings, partner's words included (ADR-013 §4).
    /// </remarks>
    public static IReadOnlyList<LedgerFinding> After(Run run, int position)
    {
        var state = Apply(run, position + 1);

        return state.Order.Select(id => state.Findings[id].ToLedgerFinding()).ToList();
    }

    /// <summary>The required findings still open, and the lowest that count has been (ADR-013 §6).</summary>
    /// <remarks>
    /// The low is taken at each round's end from the block's first Check, and starts again after a
    /// Continue with feedback at the block's own decision. A pause carrying only held files, or one
    /// asked again, starts nothing.
    /// </remarks>
    public static (int Open, int? Low) RequiredOpen(Run run)
    {
        var fixes = ReviewLevels.Of(run).Fixes;
        var open = OpenAt(run, run.Steps.Count - 1, fixes);
        int? low = null;

        for (var position = FirstBlockCheck(run); position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            if (ResetsTheLow(step))
            {
                low = null;
            }
            else if (LoopRules.EndsARound(run, position))
            {
                var count = OpenAt(run, position, fixes);

                low = low is null ? count : Math.Min(low.Value, count);
            }
        }

        return (open, low);
    }

    private static int OpenAt(Run run, int position, IReadOnlyList<FindingBucket> fixes) =>
        position < 0
            ? 0
            : After(run, position).Count(finding =>
                finding.Status is FindingStatus.Open or FindingStatus.ClaimedFixed
                && fixes.Contains(finding.Bucket));

    private static bool ResetsTheLow(RunStep step) =>
        LoopRules.IsDecision(step)
        && LoopRules.AnswerAt(step) == DecideAnswer.ContinueWithFeedback
        && step.BlockPart is not null
        && !LoopRules.IsAskedAgain(step);

    private static int FirstBlockCheck(Run run)
    {
        for (var position = 0; position < run.Steps.Count; position++)
        {
            if (run.Steps[position] is { Kind: RunStepKind.Check, BlockPart: not null })
            {
                return position;
            }
        }

        return 0;
    }

    /// <summary>What a step at <paramref name="position"/> is handed and may press about.</summary>
    /// <remarks>
    /// A second reviewer is handed the ledger as it stood before its partner's review of the same
    /// round, so the partner's reports and answers are not in it (ADR-013 §5).
    /// </remarks>
    public static FindingsHanded ForStep(Run run, int position)
    {
        var step = run.Steps[position];
        var state = Apply(run, position, PartnerBefore(run, position));
        var known = state.Order.Select(id => state.Findings[id].ToLedgerFinding()).ToList();
        var open = known
            .Where(finding => finding.Status is FindingStatus.Open or FindingStatus.ClaimedFixed)
            .OrderBy(finding => finding.Id, IdOrder.Instance)
            .ToList();

        // The Land loop's review and the Fix after it answer only what that loop raised: the block's
        // findings belong to a review that has already ended.
        if (step.ForTheLandReview == true || step is { Kind: RunStepKind.Review, Origin: RunStepOrigin.LandLoop })
        {
            var landSteps = LandLoopSteps(run);

            known = known.Where(finding => landSteps.Contains(finding.RaisedBy)).ToList();
            open = open.Where(finding => landSteps.Contains(finding.RaisedBy)).ToList();
        }

        var isReview = step.Kind == RunStepKind.Review
            && LoopRules.OwnerOf(step)?.Name is RunStepOrigin.ReviewLoop or RunStepOrigin.LandLoop;
        var isFix = IsFix(run, position);

        if (isReview)
        {
            var mine = open.Where(finding => SameReviewer(finding.RaisedByKind, finding.RaisedByRole, step)).ToList();

            return new FindingsHanded(
                open,
                mine,
                mine,
                known.Where(finding => finding.RaisedByKind == RunStepKind.Review
                    && finding.Status is not (FindingStatus.Duplicate or FindingStatus.Left)).ToList(),
                known);
        }

        if (isFix)
        {
            // A Fix after a Check answers only failures a Check raised. A Review's findings belong to
            // the review loop, and showing them here would let a step no review sees claim one fixed.
            var byCheck = StepAssignment.Of(run, position).Role == StepRole.FixCheck;
            var visible = byCheck ? open.Where(IsCheckFailure).ToList() : open;
            var fixes = ReviewLevels.Of(run).Fixes;
            var toAnswer = visible.Where(finding => finding.Status == FindingStatus.Open).ToList();

            return new FindingsHanded(
                visible,
                toAnswer,
                toAnswer.Where(finding => fixes.Contains(finding.Bucket)).ToList(),
                [],
                byCheck ? known.Where(IsCheckFailure).ToList() : known);
        }

        return new FindingsHanded(open, [], [], [], known);
    }

    /// <summary>The position of a second reviewer's partner when it ran before it, else null.</summary>
    private static int? PartnerBefore(Run run, int position) =>
        run.Steps[position] is { Kind: RunStepKind.Review, ReviewerRole: ReviewerRole.Second }
        && LoopRules.PartnerOf(run, position) is { } partner
        && partner < position
            ? partner
            : null;

    /// <summary>The steps of the Land loop, by id, as <see cref="ForStep"/> narrows to them.</summary>
    private static HashSet<int> LandLoopSteps(Run run) =>
        run.Steps
            .Where(one => LoopRules.OwnerOf(one)?.Name == RunStepOrigin.LandLoop)
            .Select(one => one.Id)
            .ToHashSet();

    /// <summary>
    /// The findings a step is handed as history, apart from the ones it may press about.
    /// </summary>
    /// <remarks>
    /// A Land-loop Review and the Fix after it see everything raised before the Land loop began; a
    /// Resolve sees everything, the Land review's own findings included, because a Resolve after
    /// that review has them behind it. Duplicates are left out either way. Every other step is
    /// handed none.
    /// </remarks>
    public static IReadOnlyList<EarlierFinding> EarlierFor(Run run, int position)
    {
        var step = run.Steps[position];
        var readsTheLandLoop = step.ForTheLandReview == true
            || step is { Kind: RunStepKind.Review, Origin: RunStepOrigin.LandLoop };
        var resolves = LoopRules.IsResolve(step);

        if (!readsTheLandLoop && !resolves)
        {
            return [];
        }

        var state = Apply(run, position, PartnerBefore(run, position));
        var landSteps = readsTheLandLoop ? LandLoopSteps(run) : null;

        return state.Order
            .Select(id => state.Findings[id].ToLedgerFinding())
            .Where(finding => finding.Status != FindingStatus.Duplicate)
            .Where(finding => landSteps is null || !landSteps.Contains(finding.RaisedBy))
            .Select(finding => new EarlierFinding(finding, StepNaming.Of(run, finding.RaisedBy)))
            .ToList();
    }

    /// <summary>Whether a Review may answer a finding another Review raised.</summary>
    /// <remarks>Only a Review of the same role answers a Review's finding (ADR-013 §4).</remarks>
    public static bool SameReviewer(RunStep raisedBy, RunStep answering) =>
        SameReviewer(raisedBy.Kind, raisedBy.ReviewerRole, answering);

    private static bool SameReviewer(RunStepKind raisedBy, ReviewerRole? raisedByRole, RunStep answering) =>
        raisedBy == RunStepKind.Review
        && answering.Kind == RunStepKind.Review
        && (raisedByRole ?? ReviewerRole.Journey) == (answering.ReviewerRole ?? ReviewerRole.Journey);

    /// <summary>The number in an ID such as <c>R3-4</c>, or null when it has none.</summary>
    public static int? NumberIn(string? id)
    {
        if (id is null)
        {
            return null;
        }

        var dash = id.LastIndexOf('-');

        return dash >= 0 && int.TryParse(id[(dash + 1)..], out var number) ? number : null;
    }

    /// <summary>Whether a finding is a Check's failure: it carries a failure name.</summary>
    private static bool IsCheckFailure(LedgerFinding finding) => !string.IsNullOrWhiteSpace(finding.Failure);

    private static bool IsFix(Run run, int position) =>
        StepAssignment.TryOf(run, position)?.Role is StepRole.FixReview or StepRole.FixCheck;

    private static State Apply(Run run, int count, int? skipped = null)
    {
        var steps = run.Steps.Concat(run.DroppedSteps)
            .GroupBy(step => step.Id)
            .ToDictionary(group => group.Key, group => group.First());
        var state = new State();
        var blockRun = LoopRules.IsBlockRun(run);

        for (var position = 0; position < count && position < run.Steps.Count; position++)
        {
            if (position == skipped)
            {
                continue;
            }

            var step = run.Steps[position];
            var pressed = step.Findings;

            if (pressed is not null)
            {
                if (step.Kind == RunStepKind.Check)
                {
                    ApplyCheck(state, step, pressed);
                }
                else if (step.Kind == RunStepKind.Review)
                {
                    var landReview = step.Origin == RunStepOrigin.LandLoop;
                    var mustAnswer = state.Values
                        .Where(finding => finding.Status is FindingStatus.Open or FindingStatus.ClaimedFixed
                            && SameReviewer(finding.RaisedByKind, finding.RaisedByRole, step)
                            && (!landReview
                                || (steps.TryGetValue(finding.RaisedBy, out var raised)
                                    && LoopRules.OwnerOf(raised)?.Name == RunStepOrigin.LandLoop)))
                        .Select(finding => finding.Id)
                        .ToHashSet(StringComparer.Ordinal);

                    ApplyReports(state, step, pressed.Reports);
                    ApplyAnswers(state, step, pressed.Answers, steps);

                    foreach (var id in mustAnswer)
                    {
                        if (state.Findings.TryGetValue(id, out var finding)
                            && finding.Status is FindingStatus.Open or FindingStatus.ClaimedFixed
                            && !pressed.Answers.Any(answer => answer.Id == id)
                            && !pressed.Reports.Any(report => report.RaisedAgain && report.Id == id))
                        {
                            finding.Status = FindingStatus.Open;
                            finding.History.Add(new FindingHistory
                            {
                                Step = step.Id,
                                Answer = new FindingAnswer { Id = id, Answer = FindingAnswerKind.StillOpen },
                                Missed = true,
                            });
                        }
                    }
                }
                else if (IsFix(run, position))
                {
                    // A Fix after a Check is held only to the Check's failures; a Review's findings
                    // stay open for the next Review, and it is not recorded as having missed them.
                    var byCheck = StepAssignment.Of(run, position).Role == StepRole.FixCheck;
                    var fixes = ReviewLevels.Of(run).Fixes;
                    var landReviewFix = step.ForTheLandReview == true;
                    var mustAnswer = state.Values
                        .Where(finding => finding.Status == FindingStatus.Open
                            && fixes.Contains(finding.Bucket)
                            && (!byCheck || !string.IsNullOrWhiteSpace(finding.Failure))
                            && (!landReviewFix
                                || (steps.TryGetValue(finding.RaisedBy, out var raised)
                                    && LoopRules.OwnerOf(raised)?.Name == RunStepOrigin.LandLoop)))
                        .Select(finding => finding.Id)
                        .ToHashSet(StringComparer.Ordinal);

                    ApplyReports(state, step, pressed.Reports);
                    ApplyAnswers(state, step, pressed.Answers, steps);

                    foreach (var id in mustAnswer)
                    {
                        if (state.Findings.TryGetValue(id, out var finding)
                            && !pressed.Answers.Any(answer => answer.Id == id))
                        {
                            finding.History.Add(new FindingHistory
                            {
                                Step = step.Id,
                                Answer = new FindingAnswer { Id = id, Answer = FindingAnswerKind.NotFixed },
                                Missed = true,
                            });
                        }
                    }
                }
            }

            if (LoopRules.IsDecision(step) && LoopRules.AnswerAt(step) == DecideAnswer.ContinueWithoutResolution)
            {
                LeaveLoop(state, step, steps, blockRun);
            }

            if (step.EndedAtNitCutoff)
            {
                LeaveNits(state, step);
            }
        }

        return state;
    }

    private static void ApplyReports(State state, RunStep step, IReadOnlyList<FindingReport> reports)
    {
        foreach (var report in reports)
        {
            if (report.Id is { } id && state.Findings.TryGetValue(id, out var existing))
            {
                existing.Status = FindingStatus.Open;
                existing.Bucket = report.Bucket;
                existing.History.Add(new FindingHistory { Step = step.Id, Report = report });

                continue;
            }

            var newId = report.Id ?? NewId(state, step);

            state.Add(new MutableFinding
            {
                Id = newId,
                RaisedBy = step.Id,
                RaisedByKind = step.Kind,
                RaisedByRole = step.Kind == RunStepKind.Review
                    ? step.ReviewerRole ?? ReviewerRole.Journey
                    : null,
                Round = step.Round ?? 0,
                Bucket = report.Bucket,
                What = report.What,
                File = report.File,
                Line = report.Line,
                Breaks = report.Breaks,
                Failure = report.Failure,
            });
        }
    }

    private static void ApplyCheck(State state, RunStep step, StepFindings pressed)
    {
        if (step.CheckVerdict == CheckVerdict.Blocked)
        {
            return;
        }

        var reported = new HashSet<string>(StringComparer.Ordinal);

        foreach (var report in pressed.Reports)
        {
            var failure = report.Failure?.Trim();

            var existing = state.Values.FirstOrDefault(finding =>
                finding.Failure is not null
                && string.Equals(finding.Failure.Trim(), failure, StringComparison.Ordinal));

            if (existing is not null)
            {
                existing.Status = FindingStatus.Open;
                existing.Bucket = FindingBucket.MustFix;
                existing.History.Add(new FindingHistory { Step = step.Id, Report = report });
                reported.Add(existing.Id);

                continue;
            }

            var id = report.Id ?? NewId(state, step);

            state.Add(new MutableFinding
            {
                Id = id,
                RaisedBy = step.Id,
                RaisedByKind = RunStepKind.Check,
                Round = step.Round ?? 0,
                Bucket = FindingBucket.MustFix,
                What = report.What,
                File = report.File,
                Line = report.Line,
                Breaks = report.Breaks,
                Failure = report.Failure,
            });

            reported.Add(id);
        }

        foreach (var finding in state.Values)
        {
            if (finding.Failure is not null
                && finding.Status is FindingStatus.Open or FindingStatus.ClaimedFixed
                && !reported.Contains(finding.Id))
            {
                finding.Status = FindingStatus.Fixed;
            }
        }
    }

    private static void ApplyAnswers(
        State state,
        RunStep step,
        IReadOnlyList<FindingAnswer> answers,
        IReadOnlyDictionary<int, RunStep> steps)
    {
        foreach (var answer in answers)
        {
            if (!state.Findings.TryGetValue(answer.Id, out var finding))
            {
                continue;
            }

            if (step.Kind == RunStepKind.Review)
            {
                if (!steps.TryGetValue(finding.RaisedBy, out var raisedBy)
                    || !SameReviewer(raisedBy, step))
                {
                    continue;
                }

                finding.Status = answer.Answer switch
                {
                    FindingAnswerKind.StillOpen => FindingStatus.Open,
                    FindingAnswerKind.Fixed => FindingStatus.Fixed,
                    FindingAnswerKind.Dropped => FindingStatus.Dropped,
                    _ => finding.Status,
                };

                finding.History.Add(new FindingHistory { Step = step.Id, Answer = answer });

                continue;
            }

            switch (answer.Answer)
            {
                case FindingAnswerKind.Fixed:
                    finding.Status = FindingStatus.ClaimedFixed;
                    break;
                case FindingAnswerKind.NotFixed:
                    finding.Status = FindingStatus.Open;
                    break;
                case FindingAnswerKind.Duplicate:
                    finding.Status = FindingStatus.Duplicate;
                    finding.DuplicateOf = answer.DuplicateOf;
                    break;
                default:
                    continue;
            }

            finding.History.Add(new FindingHistory { Step = step.Id, Answer = answer });
        }
    }

    /// <summary>
    /// Marks Left every open finding raised in the loop a Continue without resolution ended. In the
    /// review block that is one part of it, the Check's failures or the Review's findings, and a
    /// decision that ended no part leaves none.
    /// </summary>
    private static void LeaveLoop(
        State state,
        RunStep decision,
        IReadOnlyDictionary<int, RunStep> steps,
        bool blockRun)
    {
        var ended = decision.EndedLoop ?? decision.Origin;
        var part = LoopRules.PartEndedBy(decision);

        foreach (var finding in state.Values)
        {
            if (finding.Status is not (FindingStatus.Open or FindingStatus.ClaimedFixed)
                || !steps.TryGetValue(finding.RaisedBy, out var raisedBy))
            {
                continue;
            }

            if (blockRun && ended == RunStepOrigin.ReviewLoop)
            {
                if (part is not null && raisedBy.BlockPart == part)
                {
                    finding.Status = FindingStatus.Left;
                }

                continue;
            }

            if (LoopRules.OwnerOf(raisedBy)?.Name == ended)
            {
                finding.Status = FindingStatus.Left;
            }
        }
    }

    /// <summary>Marks Left every open Nit a review left past the cutoff, with the reason the pull request reads.</summary>
    private static void LeaveNits(State state, RunStep step)
    {
        foreach (var finding in state.Values)
        {
            if (finding.Status is not (FindingStatus.Open or FindingStatus.ClaimedFixed)
                || finding.Bucket != FindingBucket.Nit)
            {
                continue;
            }

            finding.Status = FindingStatus.Left;
            finding.History.Add(new FindingHistory
            {
                Step = step.Id,
                Answer = new FindingAnswer
                {
                    Id = finding.Id,
                    Answer = FindingAnswerKind.NotFixed,
                    Because = NitCutoffReason,
                },
            });
        }
    }

    private static string NewId(State state, RunStep step)
    {
        var highest = state.Values.Select(finding => NumberIn(finding.Id) ?? 0).DefaultIfEmpty(0).Max();
        var prefix = step.Kind == RunStepKind.Check ? "C" : "R";

        return $"{prefix}{step.Round ?? 0}-{highest + 1}";
    }

    private sealed class State
    {
        public Dictionary<string, MutableFinding> Findings { get; } = new(StringComparer.Ordinal);

        public List<string> Order { get; } = [];

        public IEnumerable<MutableFinding> Values => Order.Select(id => Findings[id]);

        public void Add(MutableFinding finding)
        {
            Findings[finding.Id] = finding;
            Order.Add(finding.Id);
        }
    }

    private sealed class MutableFinding
    {
        public required string Id { get; init; }

        public required int RaisedBy { get; init; }

        public required RunStepKind RaisedByKind { get; init; }

        public ReviewerRole? RaisedByRole { get; init; }

        public required int Round { get; init; }

        public FindingBucket Bucket { get; set; }

        public required string What { get; init; }

        public string? File { get; init; }

        public int? Line { get; init; }

        public string? Breaks { get; init; }

        public string? Failure { get; init; }

        public FindingStatus Status { get; set; } = FindingStatus.Open;

        public string? DuplicateOf { get; set; }

        public List<FindingHistory> History { get; } = [];

        public LedgerFinding ToLedgerFinding() => new()
        {
            Id = Id,
            RaisedBy = RaisedBy,
            RaisedByKind = RaisedByKind,
            RaisedByRole = RaisedByRole,
            Round = Round,
            Bucket = Bucket,
            What = What,
            File = File,
            Line = Line,
            Breaks = Breaks,
            Failure = Failure,
            Status = Status,
            DuplicateOf = DuplicateOf,
            History = History,
        };
    }

    private sealed class IdOrder : IComparer<string>
    {
        public static readonly IdOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            var left = NumberIn(x) ?? int.MaxValue;
            var right = NumberIn(y) ?? int.MaxValue;

            return left != right ? left.CompareTo(right) : string.CompareOrdinal(x, y);
        }
    }
}
