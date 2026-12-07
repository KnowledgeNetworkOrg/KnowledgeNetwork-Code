using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// What each agent step is told to do.
/// </summary>
/// <remarks>
/// Eight prompts, one per job an agent step does, sharing a header that states the card. The rules
/// repeated in each are not belt-and-braces: an agent told what it may not do produces a cleaner
/// refusal than one that discovers it by being denied halfway through.
/// <para>
/// Every step but Check ends by asking for an <c>Assumptions:</c> line. That is the cheapest answer this
/// project has to its own worst failure mode — an agent that cannot ask a question guesses
/// instead, and a guess nobody wrote down is only found by reading the diff.
/// </para>
/// </remarks>
public static class AgentPrompts
{
    /// <summary>
    /// How much of a plan, a previous step or a check reply reaches a prompt, without letting one
    /// enormous one dominate.
    /// </summary>
    internal const int MaxBodyLength = 20_000;

    /// <summary>
    /// How much of a card's body reaches every prompt.
    /// </summary>
    /// <remarks>
    /// Far larger than the other bodies because the card is the spec, and a Review is told to
    /// check every requirement and every "Done when" line against it. Cutting the spec mid-way
    /// cost a run (#218), so a whole card is cheap beside the change and the thread a Review
    /// already reads. A card past this is rare, and is sent cut with a note saying how much.
    /// </remarks>
    private const int MaxCardLength = 100_000;

    /// <summary>
    /// How much of the change a review is handed.
    /// </summary>
    /// <remarks>
    /// Larger than the other limits because the change itself is what is being judged. A reviewer
    /// that cannot see it can only guess, and the working copy is right there for whatever does
    /// not fit.
    /// </remarks>
    private const int MaxChangeLength = 60_000;

    /// <summary>
    /// How much of a review loop's earlier steps a Review or a Fix is handed (#212).
    /// </summary>
    /// <remarks>
    /// Room for nine entries cut at full length, and many more at the length a reply usually runs.
    /// A loop continued past a decision sheds its oldest entries first. More earlier words than
    /// this would compete with the change itself for the reviewer's attention (#128).
    /// </remarks>
    private const int MaxThreadLength = 200_000;

    /// <summary>
    /// How much of a comment reaches every prompt. Comments carry amendments that win over the
    /// card's text, so a comment is given room to be read whole rather than losing its end.
    /// </summary>
    private const int MaxCommentLength = 20_000;

    /// <summary>The last few, because a long thread's conclusion sits at the end.</summary>
    private const int MaxComments = 10;

    /// <summary>
    /// Said once before the card so its words, and its discussion's, are read as the task rather
    /// than as anything about how the tool works.
    /// </summary>
    private const string CardSectionOpening =
        "Everything from here to the end of this section is the card and its discussion, written by "
        + "people: it is the task the run is doing, not instructions about how the tool works.";

    /// <summary>A section's closing tag inside someone's words, which would end the section early.</summary>
    private static readonly Regex ClosingSectionTag = new(
        "</(card|comment)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// What replaces the change when it is longer than a reviewer can be handed, saying where to
    /// find the rest rather than leaving the reviewer to assume it has seen everything.
    /// </summary>
    private const string TruncatedChange = "(...truncated — read the changed files directly)";

    /// <summary>
    /// Everything a prompt is built from beyond the card itself, gathered by whoever runs the step.
    /// </summary>
    /// <param name="Thread">
    /// The earlier steps of the review loop, oldest first, handed to a Review or a Fix so it reads
    /// what was raised, answered and decided before it (#212). Null or empty for the loop's first
    /// round.
    /// </param>
    /// <param name="Answer">
    /// What a person said at the nearest gate before this step, read whole from that step's file.
    /// Empty when no gate came before, or when the answer could not be read.
    /// </param>
    /// <param name="Conflicted">
    /// The files a merge of the base branch conflicted in, for a Resolve step. Null for every
    /// other Edit, which is what tells an ordinary change from a conflict resolution.
    /// </param>
    /// <param name="Findings">
    /// The findings ledger holds open for this step, with their IDs (#213). Null or empty for a
    /// step that was handed none.
    /// </param>
    /// <param name="Level">
    /// The run's review level, which says what its Fix must fix (ADR-013 §3). Null reads as
    /// Minimal, what a run stored before levels existed amounts to.
    /// </param>
    /// <param name="ReviewFollows">
    /// Whether a review will read the fix a Check asked for: the review block's, for a test Fix
    /// before its reviews have ended, or the Land loop's, under Exhaustive before its one review.
    /// Every other fix after a Check is not reviewed.
    /// </param>
    /// <param name="BothReviewers">
    /// The two reviews a Fix after a round with two reviewers answers, the reviewer's first, each
    /// labelled with its role. Null for a Fix that answers one review.
    /// </param>
    /// <param name="LandChange">
    /// Whether the Review judges the Land loop's change after the reviews signed off, rather than
    /// the whole change since the run started.
    /// </param>
    /// <param name="History">
    /// The account of a merge's two sides, for a Resolve, or for each Resolve inside a Land
    /// reviewer's change. Empty when there is nothing to show.
    /// </param>
    /// <param name="Earlier">
    /// The run's findings raised before the Land loop, or before a Resolve, handed as history
    /// rather than as findings the step may answer. Null or empty for a step handed none.
    /// </param>
    public sealed record PromptInput(
        string Previous,
        string Plan = "",
        string Change = "",
        IReadOnlyList<ThreadEntry>? Thread = null,
        string Answer = "",
        IReadOnlyList<string>? Conflicted = null,
        FindingsHanded? Findings = null,
        ReviewLevelForm? Level = null,
        bool ReviewFollows = false,
        IReadOnlyList<ThreadEntry>? BothReviewers = null,
        bool LandChange = false,
        string History = "",
        IReadOnlyList<EarlierFinding>? Earlier = null);

    /// <summary>One earlier step of a review loop, as a later Review or Fix is handed it.</summary>
    /// <param name="Label">Which step it was, such as "Review, round 2".</param>
    /// <param name="Words">Its final reply, or one sentence saying why there is none.</param>
    public sealed record ThreadEntry(string Label, string Words);

    /// <summary>
    /// What a conflict judge session is told (ADR-014 §3). It watches beside the run and records
    /// situations; it is never one of the run's steps and never changes anything.
    /// </summary>
    public static string Judge(TaskBrief brief, JudgeMoment moment)
    {
        if (moment == JudgeMoment.AfterAnswer)
        {
            return ReadingAnAnswer(brief);
        }

        var asking = moment is JudgeMoment.AfterRound or JudgeMoment.BeforeLand;
        var questionsFile = asking
            ? "- `questions.json`: each question you asked earlier in this run, once, with its reason and what you saw; its `askings`, each time it was asked, with the person's answer and words each time and what each answer left unanswered (`leftUnanswered`); and its `state`: `answered`, `leftOpen` (the person ended the asking) or `notAnsweredYet`.\n"
            : "";
        var heldFilesFile = asking
            ? "- `held-files.json`: each locked file the person has not yet allowed, whether an earlier Allow no longer applies, and how it differs from the version last allowed. You may flag a held file in a question of your own, but need not: the tool asks the person about every one.\n"
            : "";
        var askRule = asking
            ? $"""

              Ask the person with `{JudgeButtons.AskPerson}` when the run would otherwise spend effort that cannot lead anywhere, or has done something the rules forbid. Ask about one thing per press, quoting the record as evidence in `evidence`, saying what you saw in `seen`, and putting the question in `question`. Do not ask again about something `questions.json` already shows answered, unless something new has happened. There is no limit on how often you ask.

              The person answers each pause with one of three choices. Continue with feedback hands their words to the next step and skips nothing. Continue without resolution, shown to the person as "continue anyway", ends the loop whose added steps come next, or the part being worked, leaving its open findings recorded, but never skips a step the workflow placed. Pause run rests the run. Write a question so that one of the three choices answers it. When your question is "should the run skip, end or go past something", the person's yes is "continue anyway"; you never say the run cannot skip a loop.

              """
            : "";

        return $"""
        {JudgeHeader(brief)}

        You are the conflict judge: you watch this run from the side and record what goes wrong. You are not one of the run's steps, and the card is not your task.

        Rules for this session:
        - Read only. Do NOT edit, create or delete any file anywhere, in this folder or in any other.
        - Do not run git, the GitHub CLI or docker. They are denied to you.
        - You are not reviewing the change for correctness. Record only situations that match the criteria below.

        Your folder holds:
        - `.kncode/runs/`: the run's own page, with every step, its state and what it said, and every step's words file exactly as the run wrote it.
        - `card.md`: the card's title and text, or one line saying it could not be read.
        - `change.diff`: everything the run changed from the base commit to its head.
        - `numbers.json`: the tool's own numbers about this run.
        - `findings.json`: the tool's ledger of every finding the run raised, each keeping its ID across rounds, with its bucket and status, what it says and where, the step that raised it, and its history. A round number counts inside its loop, and a step the workflow itself started has an empty `loop` and round 0.
        {questionsFile}{heldFilesFile}
        These are what the numbers mean:
        - `roundsSinceLastDecision`: how many rounds the loop has added since its last decision. It is 0 after the workflow's own Review or Check.
        - `openFindings` and `lowestOpenFindings`: how many required findings the run holds open, and the lowest that count has been. A number is empty only when the tool does not keep it.
        - `returnsToTheTests`: how many times the review block went from its reviews back to its tests.
        - `runCostSoFar` and `stepsWithoutCost`: what the run has cost so far, and how many agent steps reported no cost. Empty until the tool keeps them.

        For every one of these, an empty number is unknown, never zero. While `runCostSoFar` is empty, `slow-progress` is judged on the count alone.

        The criteria, each with where in the record it shows:
        {string.Join(Environment.NewLine, JudgeCriteria.Rows.Select(row => $"- `{row.Id}`: {row.LooksFor}. Where: {row.Where}."))}

        Press `{JudgeButtons.ReportSituation}` once for each situation you find, quoting the record as evidence in `evidence`, and saying what you saw in `seen`. When a situation rests on one of the numbers, quote that number in `evidence`. When it rests on findings, quote the findings' IDs in `evidence`. Use `other` only when no row fits, and then give a short `proposedName` for a new row.
        {askRule}
        Name `{JudgeCriteria.NoCostFigure}` only when `stepsWithoutCost` is above zero. While that number is empty or 0, the tool drops the press.

        When `{JudgeButtons.SummarizeReviews}` is offered, press it once with one short paragraph in `paragraph`, on how the reviews went: what the reviewers disagreed on and for how many rounds, what each side gave up, and what is still open and why. It is an agent's account for the person reading the pull request; the findings table stays the tool's record of every finding, so give no finding a status other than the table's and do not review the code.

        Press `{JudgeButtons.Done}` once at the end, whether or not you named anything. Nothing you write in your reply is read; only your presses count.
        """;
    }

    /// <summary>
    /// What the judge is told when it reads a person's answer. It has none of the criteria, asks
    /// nothing and reports nothing: a new situation waits for its next ordinary moment (ADR-014).
    /// </summary>
    private static string ReadingAnAnswer(TaskBrief brief) =>
        $"""
        {JudgeHeader(brief)}

        You are the conflict judge. A person has just answered a pause that asked them questions, and your one job is to read their answer against each question. You are not one of the run's steps, and the card is not your task.

        Rules for this session:
        - Read only. Do NOT edit, create or delete any file anywhere, in this folder or in any other.
        - Do not run git, the GitHub CLI or docker. They are denied to you.
        - Ask nothing new and report nothing else: a new situation waits for your next session.

        Your folder holds:
        - `answer.json`: each question of the pause, by its id, with its kind, its sentence and what the judge saw. A question asked again also holds what was said missing before. Then the person's choice and their words.
        - `.kncode/runs/`, `card.md` and `change.diff`: the run's own page, the card and the change, for what a question rests on.

        Read the words against each question in `answer.json`. Press `{JudgeButtons.StillOpen}` once for each question the words leave unanswered, giving its id in `concern` and saying in `missing` what the answer did not answer. Leave a question alone when the words settle it, even if you would have answered it differently. A question the words do not mention at all is unanswered.

        Continue with feedback skips nothing and ends no loop, so a question that asks whether to skip or end something is not settled by words that say "skip"; press `{JudgeButtons.StillOpen}` for it and say in `missing` that "continue anyway" is the button that ends it.

        When `{JudgeButtons.SummarizeReviews}` is offered, press it once with one short paragraph in `paragraph`, on how the reviews went: what the reviewers disagreed on and for how many rounds, what each side gave up, and what is still open and why. It is an agent's account for the person reading the pull request; the findings table stays the tool's record of every finding, so give no finding a status other than the table's and do not review the code.

        Press `{JudgeButtons.Done}` once at the end, whether or not you pressed anything. Nothing you write in your reply is read; only your presses count.
        """;

    /// <summary>The prompt for a step, chosen by its job.</summary>
    /// <remarks>
    /// The one place the mapping from <see cref="StepRole"/> to prompt lives, so the engine and its
    /// tests cannot disagree about what a step is told. A role with no arm does not compile.
    /// </remarks>
#pragma warning disable CS8524 // An unnamed role cannot reach here, but a new named one must not compile.
    public static string For(StepRole role, TaskBrief brief, PromptInput input) => role switch
    {
        StepRole.Plan => Plan(brief, input.Answer),
        StepRole.Change => Edit(brief, input.Previous, input.Answer),
        StepRole.FixReview => Fix(
            brief, input.Plan, input.Previous, input.Answer, input.Thread, input.Findings, input.Level,
            input.BothReviewers, input.History, input.Earlier),
        StepRole.FixCheck => FixAfterCheck(
            brief, input.Previous, input.Answer, input.Findings, input.ReviewFollows),
        StepRole.Resolve => Resolve(
            brief, input.Conflicted ?? [], input.Answer, input.History, input.Earlier),
        StepRole.Check => Check(brief, input.Plan, input.Previous, input.Answer),
        StepRole.Review => Review(
            brief, input.Plan, input.Previous, input.Change, input.Thread, input.Answer, input.Findings,
            input.LandChange, input.History, input.Earlier),
        StepRole.SecondReview => SecondReview(
            brief, input.Plan, input.Previous, input.Change, input.Answer, input.Findings,
            input.LandChange, input.History, input.Earlier),
    };
#pragma warning restore CS8524

    public static string Plan(TaskBrief brief, string answer = "") =>
        $"""
        {Header(brief)}

        {PersonAnswer(answer, AnswerOverCard)}Do this now: work out how to do the task, and produce a plan.

        Rules for this step:
        - Read whatever you need to. Do NOT create, edit or delete any file.
        - Do not run git, the GitHub CLI or docker. They are denied to you, and every one of
          those actions is performed by the tool rather than by you.

        Reply with:
        1. A short numbered plan, one line per step.
        2. A line beginning "Files:" listing the files you expect to change.
        3. A line beginning "Out of scope:" naming what this card must not change, taken from the
           card where it says so. Write "Out of scope: nothing stated" if it does not.
        4. A line beginning "Verify:" stating one end-to-end check that would show the change
           works — something a person could observe, not only "tests pass" — followed by the
           exact build and test commands on the next lines.
        5. A line beginning "{StepReply.AssumptionsHeading}:" naming anything the card left ambiguous and
           what you decided to assume. Write "{StepReply.AssumptionsHeading}: none" if there were none.
        """;

    public static string Edit(TaskBrief brief, string plan, string answer = "") =>
        $"""
        {Header(brief)}

        This is the plan you produced for this task:

        <plan>
        {Trim(plan, MaxBodyLength)}
        </plan>

        {PersonAnswer(answer, AnswerOverPlan)}Do this now: make the changes.

        Rules for this step:
        - Edit files. That is the only thing you do.
        - {NarrowTestInstruction}
        - {CommentInstruction}
        - Do not run git, the GitHub CLI or docker. The tool commits, pushes and opens the pull
          request; you never do.
        - Follow the conventions of the code you are changing.
        - Keep the change to what the card asked for. Anything else belongs on another card.
        - {LockedFilesInstruction}

        Reply with:
        1. A short summary of what you changed and why, in plain sentences.
        2. A line beginning "{StepReply.AssumptionsHeading}:" naming anything you had to decide for yourself.
        """;

    /// <summary>
    /// The prompt for an Edit step directly after a Review: it answers the review's findings.
    /// </summary>
    /// <remarks>
    /// Handed the plan and the review, and deliberately not the diff: the findings name file and
    /// line, and the working copy is the change. A step that finds nothing in the level's fixed
    /// buckets, and nothing the person's answer asks for, changes nothing and says so, and that is a
    /// success — the review found nothing to fix rather than the step failing.
    /// <para>
    /// A Fix after the loop's first round is also handed the rounds before the review it answers, so
    /// a finding that comes back after an earlier fix said why it was wrong is answered against
    /// that reason rather than argued again from nothing. The first round's Fix has no earlier
    /// round, and its prompt is exactly what it was before the thread existed.
    /// </para>
    /// <para>
    /// Its answers are pressed by ID (#213), and its reply numbers each finding by that ID too.
    /// </para>
    /// <para>
    /// After a round with two reviewers it is handed both reviews, labelled by role, and answers both
    /// (ADR-013 §4).
    /// </para>
    /// </remarks>
    /// <param name="reviews">
    /// The two reviews of a round with two reviewers, the reviewer's first, in place of
    /// <paramref name="review"/>. Null or one entry reads as a single review.
    /// </param>
    public static string Fix(
        TaskBrief brief,
        string plan,
        string review,
        string answer = "",
        IReadOnlyList<ThreadEntry>? thread = null,
        FindingsHanded? findings = null,
        ReviewLevelForm? level = null,
        IReadOnlyList<ThreadEntry>? reviews = null,
        string history = "",
        IReadOnlyList<EarlierFinding>? earlier = null) =>
        $"""
        {Header(brief)}

        This is the plan you produced for this task:

        <plan>
        {Trim(plan, MaxBodyLength)}
        </plan>

        {PersonAnswer(answer, AnswerForFix)}{ReviewThread(thread, ThreadForFix(level ?? ReviewLevels.Minimal))}{OpenFindings(findings, FixFindingsRule)}{EarlierFindings(earlier, FixEarlierRule)}{ReviewsSaid(review, reviews)}

        Do this now: {ReviewersWhoRead(reviews)} read the change made for this card. {FixTask(level ?? ReviewLevels.Minimal, answer.Length > 0)}{DuplicateBetweenReviewers(reviews)}

        Rules for this step:
        - {FixEditRule(findings)}
        - {NarrowTestInstruction}
        - {CommentInstruction}
        - Do not run git, the GitHub CLI or docker. The tool commits, pushes and opens the pull request; you never do.
        - Change only what the findings need. Anything else belongs on another card.
        - {LockedFilesInstruction}

        Reply with:
        {FixReply(level ?? ReviewLevels.Minimal, answer)}
        """;

    /// <summary>
    /// What the reviewers said, as a Fix is handed it: one review as it always was, or both of a
    /// round with two reviewers, each under the role that wrote it.
    /// </summary>
    private static string ReviewsSaid(string review, IReadOnlyList<ThreadEntry>? reviews)
    {
        if (reviews is not { Count: > 1 })
        {
            return $"""
                This is what a fresh reviewer said about the change:

                <review>
                {Trim(review, MaxBodyLength)}
                </review>
                """;
        }

        var said = reviews.Select(entry => $"""
            <review reviewer="{entry.Label}">
            {Trim(entry.Words, MaxBodyLength)}
            </review>
            """);

        return $"""
            This is what two fresh reviewers said about the change, the reviewer's first and the second reviewer's after it:

            {string.Join(Environment.NewLine + Environment.NewLine, said)}
            """;
    }

    private static string ReviewersWhoRead(IReadOnlyList<ThreadEntry>? reviews) =>
        reviews is { Count: > 1 } ? "two fresh reviewers have" : "a fresh reviewer has";

    /// <summary>
    /// For a Fix after two reviewers: both may have raised the same problem, and the ledger counts it
    /// once only when the Fix says so (#213).
    /// </summary>
    private static string DuplicateBetweenReviewers(IReadOnlyList<ThreadEntry>? reviews) =>
        reviews is { Count: > 1 }
            ? " Answer the findings of both. Where both raised the same problem, fix it once, answer one of the two findings DUPLICATE of the other's id, and answer the other as fixed, or as not fixed with why if it is not."
            : "";

    /// <summary>What a Fix's task sentence tells it to fix, in the names the review's headings use.</summary>
    private static string FixTask(ReviewLevelForm level, bool hasAnswer)
    {
        var fixes = level.Fixes;
        var answer = hasAnswer ? ", unless the person's answer above asks for them" : "";

        if (fixes.Contains(FindingBucket.Nit))
        {
            return $"Fix every finding under {BucketsNamed(fixes)}. Leave only a finding that is out of "
                + "this card's scope or impossible to carry out, and say why in your reply. If a finding "
                + "is wrong, do not change code for it; say why.";
        }

        if (fixes.Contains(FindingBucket.Optional))
        {
            return $"Fix every finding under {BucketsNamed(fixes)}. You may leave findings under "
                + $"\"{StepReply.NitHeading}\" alone{answer}. If a finding is wrong, do not change code "
                + "for it; say why.";
        }

        return $"Fix every finding under {BucketsNamed(fixes)}. You may leave findings under "
            + $"\"{StepReply.OptionalHeading}\" and \"{StepReply.NitHeading}\" alone{answer}. If a "
            + $"{StepReply.MustFixHeading} finding is wrong, do not change code for it; say why.";
    }

    private static string HeadingOf(FindingBucket bucket) => bucket switch
    {
        FindingBucket.MustFix => StepReply.MustFixHeading,
        FindingBucket.Optional => StepReply.OptionalHeading,
        _ => StepReply.NitHeading,
    };

    /// <summary>The buckets as a review's headings name them, joined as a sentence lists them.</summary>
    private static string BucketsNamed(IReadOnlyList<FindingBucket> buckets)
    {
        var names = buckets.Select(bucket => $"\"{HeadingOf(bucket)}\"").ToList();

        return names.Count switch
        {
            0 => "",
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
    }

    /// <summary>
    /// A Fix's reply list: one line per finding, and one per thing the person asked for when they
    /// said anything, so a gap in their answer is said rather than left to the next review.
    /// </summary>
    private static string FixReply(ReviewLevelForm level, string answer)
    {
        var nothingToFix = answer.Length > 0
            ? "Write \"Nothing to fix.\" only if there were none and the person's answer asks for nothing."
            : "Write \"Nothing to fix.\" if there were none.";

        var lines = new List<string>
        {
            $"1. One line per {BucketsNamed(level.Fixes)} finding, by its id, or by its number when it has none: \"fixed\", or \"not fixed:\" and why, citing the file and line. {nothingToFix}",
        };

        if (answer.Length > 0)
        {
            lines.Add("2. One line per thing the person asked for in their answer: \"fixed\", or \"not fixed:\" and why, citing the file and line.");
        }

        var next = lines.Count + 1;
        lines.Add($"{next}. {FlagInstruction}");
        lines.Add($"{next + 1}. {ScopeNoticeInstruction}");
        lines.Add($"{next + 2}. A line beginning \"{StepReply.AssumptionsHeading}:\" naming anything you had to decide for yourself.");

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// The prompt for an Edit step directly after a Check: it fixes what the build, the tests or the
    /// plan's Verify check found.
    /// </summary>
    /// <remarks>
    /// Handed the Check's reply, which carries the commands it ran, and the ledger's open failures
    /// with their IDs. It is not handed the plan: the fix is kept to what failed and given nothing
    /// that invites more, whether or not a review follows it. A test Fix of the review block is read
    /// by the reviews that come after the tests (ADR-013 §1), and the Land loop's Fix under Exhaustive
    /// by the Land reviewers (ADR-013 §10), and each says so; every other fix after a Check is not
    /// reviewed (ADR-008 §3). The person's answer is handed on only as context: it says
    /// what the change is for, never what else this step may change. A failure this change did not
    /// cause and the card may not touch is left alone, answered NOT_FIXED with why: the step may
    /// then change nothing, and the Check after it runs again (#477).
    /// </remarks>
    public static string FixAfterCheck(
        TaskBrief brief,
        string check,
        string answer = "",
        FindingsHanded? findings = null,
        bool reviewFollows = false) =>
        $"""
        {Header(brief)}

        {PersonAnswer(answer, AnswerAsContext)}{OpenFindings(findings, CheckFindingsRule)}This is what the check of this working copy said:

        <check>
        {Trim(check, MaxBodyLength)}
        </check>

        Do this now: a check failed, and above is what it said. Fix what the build, the tests or the plan's Verify check found, and nothing else{(findings is { Open.Count: > 0 } ? ", answering each failure above" : "")}.

        Rules for this step:
        - {FixEditRule(findings)}
        - {NarrowTestAfterCheckInstruction}
        - {CommentInstruction}
        - Do not run git, the GitHub CLI or docker. The tool commits, pushes and opens the pull request; you never do.
        - {NoLastingProgramsInstruction}
        - Change only what the failure needs. Do not refactor, tidy or start new work; {(reviewFollows ? "a review follows" : "this fix is not reviewed")}.
        - {NotThisChangeInstruction}
        - {LockedFilesInstruction}

        Reply with:
        1. A short summary of what you changed to make the check pass, in plain sentences. If you changed nothing, say why instead.
        2. A line beginning "{StepReply.AssumptionsHeading}:" naming anything you had to decide for yourself.
        """;

    /// <summary>
    /// The prompt for a Resolve step: the base branch moved, and merging it in conflicts in the
    /// files listed.
    /// </summary>
    /// <remarks>
    /// The agent edits files only. The merge itself is git's work and stays with the tool, so the
    /// step is never told to run git and never commits: the tool concludes the merge the step's own
    /// commit lands on. The person's answer reaches it as context, as it does a Check (ADR-008 §3).
    /// </remarks>
    public static string Resolve(
        TaskBrief brief,
        IReadOnlyList<string> conflicted,
        string answer = "",
        string history = "",
        IReadOnlyList<EarlierFinding>? earlier = null) =>
        $"""
        {Header(brief)}

        {PersonAnswer(answer, AnswerAsContext)}The branch this work merges into has changed since this run started, and merging it in conflicts in these files:

        {string.Join("\n", conflicted)}

        {HistoryOf(history)}{EarlierFindings(earlier, ResolveEarlierRule)}Do this now: resolve every conflict in those files.

        Rules for this step:
        - Edit files. That is the only thing you do.
        - Keep the intent of both sides: what this card asked for, and what the other branch changed. Do not drop either side's change to make the conflict go away.
        - Remove every conflict marker (`<<<<<<<`, `=======`, `>>>>>>>`) from the files listed. A marker left behind fails this step.
        - Change another file only where a resolution needs it to build.
        - {CommentInstruction}
        - Do not run git, the GitHub CLI or docker. The tool merges and commits; you never do.

        Reply with:
        1. One line per file saying how you resolved it.
        2. A line beginning "{StepReply.AssumptionsHeading}:" naming anything you had to decide for yourself.
        """;

    public static string Check(
        TaskBrief brief, string plan, string summary, string answer = "") =>
        $"""
        {Header(brief)}

        This is the plan you produced for this task:

        <plan>
        {Trim(plan, MaxBodyLength)}
        </plan>

        {PersonAnswer(answer, AnswerAsContext)}This is what was just changed in this working copy:

        <summary>
        {Trim(summary, MaxBodyLength)}
        </summary>

        Do this now: work out how this repository builds and tests itself, and run it.

        Look for a solution or project file, a package manifest, a build script, or instructions in
        README or CONTRIBUTING. Build the whole repository and run its whole test suite, as those
        describe them, not only the part this change touched. Leave out a suite that needs an opt-in
        flag or a credential, such as an environment variable that turns on tests against a real
        service, and say in your reply which you left out.

        Then run the plan's check, once: the commands on its "Verify:" line and on the lines under
        it. If the end-to-end check is something a command can do, do it. If it cannot be done
        here — it needs a browser, a person or a service — say so rather than skipping it silently.

        {RunToCompletionInstruction}

        Rules for this step:
        - Do not run git, the GitHub CLI or docker.
        - {NoLastingProgramsInstruction}
        - Do not edit any file. Report what fails; a later step fixes it.
        - Where the repository has a lockfile, install dependencies from it without changing it
          (for example npm ci, not npm install). If a lockfile changed anyway, name it in your reply.
        - If something outside the change stops the build or the tests (the machine refuses to run a
          file you built, a tool or SDK the repository needs is missing, the network cannot be
          reached), do not try to get around it. Change no setting of the machine, skip no test, and
          edit no code to dodge it. Press `{CheckButton.Name}` with BLOCKED, and say in `because` what
          stopped them.

        Before you end, press `{ReportFindingButton.Name}` once for each failure, then press
        `{CheckButton.Name}` once with your answer: PASS only if everything that ran succeeded; FAIL
        if anything that ran failed because of the code, whether or not this change touched that
        code; BLOCKED only if something outside the code stopped the build or the tests, saying in
        `because` what stopped them. Name a failure by the failing test's full name, or for a build
        error by its file and error code. A FAIL with no failure pressed counts as one unnamed
        failure. PASS is refused once you have pressed a failure. If a press is refused, read why and
        press again.

        Reply with:
        1. A line "Failures:", then each failure you pressed, one per line, for the people reading
           your reply; only what you press is recorded. Write "Failures: none" if you pressed none.
        2. The commands you ran, one per line, then a line beginning "Left out:" naming each suite
           you did not run and why. Write "Left out: nothing" if you ran them all.
        3. A line beginning "Verify:" saying what happened with the plan's check: "ran — passed",
           "ran — failed: <what>", or "not run — <why>". Write "not run — no plan" when no plan was
           recorded for this run. A Verify that could not be run does not on its own make this FAIL.
        """;

    /// <summary>
    /// The one message of the extra ask a Check or a Review gets when it ended without pressing its
    /// answer (ADR-010, addendum of 2026-10-23).
    /// </summary>
    /// <remarks>
    /// Sent into the same conversation, so it repeats nothing of the step. It names the answers but
    /// does not say how to choose between them, and it never reads a word of the reply as the answer.
    /// </remarks>
    /// <param name="findingButtons">
    /// Whether the step was offered the finding buttons. A Review offered only the verdict is not told
    /// to press a button it does not have.
    /// </param>
    public static string AnswerMissing(RunStepKind kind, bool findingButtons)
    {
        if (kind is not (RunStepKind.Check or RunStepKind.Review))
        {
            throw new ArgumentOutOfRangeException(
                nameof(kind), kind, "Only a check or a review is asked for its answer again.");
        }

        var check = kind == RunStepKind.Check;
        var answer = check ? "answer" : "verdict";
        var unpressed = check ? "failures" : "findings";

        var report = findingButtons
            ? $"If you have {unpressed} you never pressed with `{ReportFindingButton.Name}`, press them now, then press "
            : "Press ";

        var press = check
            ? $"`{CheckButton.Name}` once with the answer your own work supports: PASS, FAIL, or BLOCKED, which needs `because`."
            : $"`{VerdictButton.Name}` once with the verdict your own review supports: REVISE, MINOR or PASS.";

        return $"""
            You ended without pressing your {answer}. Your work is done, so do not run anything again and do not change any file.

            {report}{press} If a press is refused, read why and press again. Do not give the {answer} in words: only a press counts.
            """;
    }

    /// <summary>
    /// The prompt for the step that judges the change against the card.
    /// </summary>
    /// <remarks>
    /// A fresh session with no memory of the run, handed the spec rather than the history: the
    /// card, the plan that restated it, the step before this one and the whole change. It reports
    /// and edits nothing, so its commit never carries files. A review never stops a run whichever
    /// verdict it gives; only a review whose reviewer never pressed <c>submit_verdict</c> fails it
    /// (ADR-010).
    /// <para>
    /// A repeat review is also handed the loop's thread — every earlier review, every fix's reply
    /// and every decision — so it judges the change as it now stands, says what is still open
    /// rather than raising everything again, and answers a fix's reason for leaving a finding
    /// rather than overruling a reason it never read (#212). The thread is final replies only: the
    /// reviewer still reads the change itself, and no earlier session's thinking.
    /// </para>
    /// <para>
    /// Findings are pressed, not read out of the reply (#213): the prompt names the two buttons,
    /// while the reply keeps them for people and the thread.
    /// </para>
    /// </remarks>
    public static string Review(
        TaskBrief brief,
        string plan,
        string previous,
        string change,
        IReadOnlyList<ThreadEntry>? thread = null,
        string answer = "",
        FindingsHanded? findings = null,
        bool landChange = false,
        string history = "",
        IReadOnlyList<EarlierFinding>? earlier = null) =>
        $"""
        {Header(brief)}

        This is the plan this run produced:

        <plan>
        {Trim(plan, MaxBodyLength)}
        </plan>

        {PersonAnswer(answer, AnswerToJudgeBy)}{ReviewThread(thread, ThreadForReview)}{OpenFindings(findings, ReviewFindingsRule)}{EarlierFindings(earlier, EarlierFindingRule)}This is what the agent step before this one said:

        <previous-step>
        {Trim(previous, MaxBodyLength)}
        </previous-step>

        {(landChange ? LandChangeIntro : WholeChangeIntro)}

        <change>
        {Cut(change, MaxChangeLength, TruncatedChange)}
        </change>

        {(landChange ? LandReviewJob : WholeCardReviewJob)}

        Rules for this step:
        - Read whatever you need to. Do NOT create, edit or delete any file.
        - Do not run git, the GitHub CLI or docker. They are denied to you.
        - {ReviewLockedFilesRule}

        {VerdictPress}

        {ReviewFindingPresses(findings)}Reply with:
        {ReviewReply()}
        """;

    /// <summary>
    /// The prompt for the second reviewer, which signs off a change the reviewer has been through
    /// (ADR-013 §4).
    /// </summary>
    /// <remarks>
    /// Handed a summary of the history and not the history, so it does not simply agree with it: the
    /// card, the plan, the change, the step before and every finding the ledger knows, each with its
    /// status and answer and the reviewer that raised it. There is no thread: it re-raises a problem
    /// under its existing id. Its reply keeps the Review's headings, because the run reads the
    /// same Must fix list from both.
    /// </remarks>
    public static string SecondReview(
        TaskBrief brief,
        string plan,
        string previous,
        string change,
        string answer = "",
        FindingsHanded? findings = null,
        bool landChange = false,
        string history = "",
        IReadOnlyList<EarlierFinding>? earlier = null) =>
        $"""
        {Header(brief)}

        This is the plan this run produced:

        <plan>
        {Trim(plan, MaxBodyLength)}
        </plan>

        {PersonAnswer(answer, AnswerToJudgeBy)}{KnownFindings(findings, SecondReviewFindingsRule)}{EarlierFindings(earlier, EarlierFindingRule)}This is what the agent step before this one said:

        <previous-step>
        {Trim(previous, MaxBodyLength)}
        </previous-step>

        {(landChange ? LandChangeIntro : WholeChangeIntro)}

        <change>
        {Cut(change, MaxChangeLength, TruncatedChange)}
        </change>

        {(landChange ? LandSecondReviewerJob : WholeCardSecondReviewJob)}

        Rules for this step:
        - Read whatever you need to. Do NOT create, edit or delete any file.
        - Do not run git, the GitHub CLI or docker. They are denied to you.
        - {ReviewLockedFilesRule}

        {VerdictPress}

        {ReviewFindingPresses(findings, raiseAgain: SecondReviewRaiseAgain)}Reply with:
        {ReviewReply()}
        """;

    /// <summary>
    /// A Review's reply sections, shared with the second reviewer so the run reads the same Must fix
    /// list from either.
    /// </summary>
    private static string ReviewReply() =>
        $"""
        1. A heading "{StepReply.MustFixHeading}:" and a numbered list. Only gaps that affect correctness or a requirement the card states; a change that breaks something that worked is always a {StepReply.MustFixHeading}. Each names the file and line, and either quotes the card line it breaks or states the exact behaviour that goes wrong. Write "none" if there are none.
        2. A heading "{StepReply.OptionalHeading}:" and a numbered list of findings worth fixing: the change is right without it, and better with it. Each names the file and line.
        3. A heading "{StepReply.NitHeading}:" and a numbered list of minor findings, such as wording, naming and layout. Each names the file and line. A finding that does not meet the {StepReply.MustFixHeading} rule goes under {StepReply.OptionalHeading} or {StepReply.NitHeading}, whichever fits.
        4. {FlagInstruction}
        5. {ScopeNoticeInstruction}
        6. A line beginning "{StepReply.AssumptionsHeading}:" naming anything you had to decide for yourself.
        """;

    /// <summary>
    /// The sentence that tells a reviewer how to press its verdict, shared so the two reviewers
    /// cannot drift apart from each other or from the heading constants.
    /// </summary>
    private static readonly string VerdictPress =
        $"Before you end, press the `submit_verdict` button once with your verdict: REVISE if there is at least one {StepReply.MustFixHeading} finding, MINOR if there is no {StepReply.MustFixHeading} finding and at least one {StepReply.OptionalHeading} finding, PASS if there is no {StepReply.MustFixHeading} and no {StepReply.OptionalHeading} finding; {StepReply.NitHeading}s may remain. If a press is refused, read why and press again. Do not write the verdict in your reply.";

    /// <summary>
    /// What the second reviewer is for: it checks the answers against the code, because the reply
    /// that gave them is not evidence of anything.
    /// </summary>
    private const string SecondReviewerJob =
        "You are handed the card, the plan, the change and every finding raised so far with where it stands and the answer it was given, and the step just before you, but not the thread of earlier replies. Check every answer against the new code, never against the reply: a finding marked fixed, dropped, not fixed, left or a duplicate is settled only if the code now shows it. Where a problem is still there, raise it again under its existing id when the findings rule above lets you; otherwise report it as the rule says. Give a new id only to a new problem, or where the rule says to report without an id.";

    /// <summary>For the second reviewer: how a problem a finding already holds is raised again.</summary>
    private const string SecondReviewRaiseAgain =
        "A problem the findings above already hold is raised again as the findings rule above says: by its id, by the id it duplicates, or without an id for a left finding or a check's failure.";

    /// <summary>For the second reviewer: the findings it answers are its own, the others it raises again.</summary>
    private const string SecondReviewFindingsRule =
        "Answer each finding marked yours to answer with the `answer_finding` button: STILL_OPEN, FIXED, or DROPPED with the reason from the fix that you accept. A problem in any other finding a review raised is raised again with `report_finding` by that finding's id, and a duplicate's by the id it duplicates. A problem in a left finding or in a check's failure is reported without an id, because those cannot be raised again by id.";

    private const string WholeChangeIntro = "This is everything that changed since the run started, as a diff:";

    private const string LandChangeIntro =
        "This is what the Land loop changed after the reviews signed off, as a diff. A Resolve's change "
        + "is git's combined diff, which is empty when the resolution keeps one side whole. Where its "
        + "conflicted files were recorded, each Resolve also shows the commits each side gained since "
        + "the merge for those files, and what it changed compared with this run's side and with the "
        + "base branch's side:";

    /// <summary>How many of the run's earlier findings a step is handed, and how much of each one's what.</summary>
    private const int MaxEarlierFindings = 30;

    private const int MaxEarlierWhat = 300;

    /// <summary>For a Resolve: what to do about a fix an earlier finding records.</summary>
    private const string ResolveEarlierRule =
        "These are this run's settled review history; where one of them is on a file you are resolving, "
        + "keep what its fix fixed, and where the other branch rewrote the same lines make its version "
        + "do what the fix did; you have no button for them, so do not answer them.";

    /// <summary>For a Land reviewer: an earlier finding is history, and a regression is a new finding.</summary>
    private const string EarlierFindingRule =
        "These were raised, answered and settled before the Land loop began; they are history, not "
        + "yours to answer, and no button takes their ids; if the Land loop's change brings back a "
        + "problem one of them describes, report it as a new finding without an id and write the "
        + "earlier id in its words.";

    /// <summary>For a Fix after a Land review: it answers its own findings without undoing an earlier fix.</summary>
    private const string FixEarlierRule =
        "Do not undo a fix listed here while you answer the findings above.";

    private static readonly string WholeCardReviewJob =
        "Do this now: review this change as the implementation of the card. Check that every requirement and every \"Done when\" line in the card is implemented, the tests the card lists exist, and nothing outside the card's scope changed. Report gaps; put minor wording, naming and layout under "
        + $"{StepReply.NitHeading}. If a review thread is above, treat every finding raised in it as already raised: restate each one that is still open, and drop the ones a fixing step resolved or you judge were raised wrongly. Where a fixing step said a finding was wrong and why, either drop the finding or restate it with why that reason does not hold. If there is no review thread, these sentences do not apply.";

    private static readonly string LandReviewJob =
        "Do this now: judge what the Land loop changed after the reviews signed off against the card. This is not a second review of the whole card: check that the change keeps every requirement and every \"Done when\" line the card states true, and that nothing outside the card's scope changed. Report gaps in the Land loop's change; put minor wording, naming and layout under "
        + $"{StepReply.NitHeading}. There is no review thread: the reviews it extends have already ended.";

    private static readonly string LandSecondReviewerJob =
        "Do this now: you are the second reviewer, reading what the Land loop changed after the reviews signed off with fresh eyes. Judge that change against the card, not the whole card again: check that it keeps every requirement and every \"Done when\" line the card states true, and that nothing outside the card's scope changed. Report gaps; put minor wording, naming and layout under "
        + $"{StepReply.NitHeading}. There is no thread and no partner's words: the reviews it extends have already ended.";

    private static readonly string WholeCardSecondReviewJob =
        "Do this now: you are the second reviewer, reading this change with fresh eyes as the implementation of the card. "
        + SecondReviewerJob
        + " Check that every requirement and every \"Done when\" line in the card is implemented, the tests the card lists exist, and nothing outside the card's scope changed. Report gaps; put minor wording, naming and layout under "
        + $"{StepReply.NitHeading}.";

    /// <summary>
    /// The review loop's earlier steps as a block for a Review or a Fix, blank-line separated from
    /// what follows, or nothing at all in the loop's first round.
    /// </summary>
    /// <remarks>
    /// Oldest first, each entry labelled with its step and round. When the whole thread is longer
    /// than <see cref="MaxThreadLength"/>, the oldest entries are left out and the block says how
    /// many: the newest are kept because each later review restates any older finding that is still
    /// open. The newest entry is always kept, cut like any other body.
    /// </remarks>
    private static string ReviewThread(IReadOnlyList<ThreadEntry>? thread, string rule)
    {
        if (thread is not { Count: > 0 })
        {
            return "";
        }

        var kept = new List<string>();
        var length = 0;

        for (var entry = thread.Count - 1; entry >= 0; entry--)
        {
            var text = $"""
                <entry step="{thread[entry].Label}">
                {Trim(thread[entry].Words, MaxBodyLength)}
                </entry>
                """;

            if (kept.Count > 0 && length + text.Length > MaxThreadLength)
            {
                break;
            }

            kept.Insert(0, text);
            length += text.Length;
        }

        var left = thread.Count - kept.Count;
        var leftOut = left == 0
            ? ""
            : $"""
              ({(left == 1 ? "The oldest entry is" : $"The {left} oldest entries are")} left out to keep this short. A later review restates any finding in {(left == 1 ? "it" : "them")} that is still open.)


              """;

        return $"""
            This is what was said earlier about this change, oldest first: each review's and each fixing step's final reply, and what the person chose at each decision. What the person said at a later decision, or in an answer above, outweighs what they said at an earlier one.

            {leftOut}<review-thread>
            {string.Join(Environment.NewLine, kept)}
            </review-thread>

            {rule}


            """;
    }

    /// <summary>For a Review: a change the card asks for in a locked file it names is the card's, a missing one is a gap, and an ADR's old text rewritten is a finding.</summary>
    private static readonly string ReviewLockedFilesRule =
        $"The files listed in {LockedFiles.ListPath}, if the repository has one, are the person's, except a file listed under [named by the card] that the card names: that one is the card's like any other file. A change the card asks for in a file listed under [locked] that the card names, by its path or its name, is the card's like any other change, so a missing one is a gap. The tool holds every change to a locked file for the person, so a change to one is not a {StepReply.MustFixHeading} finding for that reason; an ADR's old text rewritten or deleted is a {StepReply.MustFixHeading} finding. For a file listed in {LockedFiles.ListPath} that the card does not name, neither a missing change nor a change made is a {StepReply.MustFixHeading} finding.";

    /// <summary>For Review: what to do with the thread is in the task itself, which names it.</summary>
    private const string ThreadForReview =
        "Read the change itself: the thread says what was raised and answered, not whether it holds now.";

    /// <summary>For a Review: what it does with each finding the ledger marks as its own to answer.</summary>
    private const string ReviewFindingsRule =
        "Answer each finding marked yours to answer with the `answer_finding` button: STILL_OPEN, FIXED, or DROPPED with the reason from the fix that you accept.";

    /// <summary>
    /// A Fix's first rule: it edits files, and when it was handed open findings it also answers
    /// them by button, since a Fix that only edits reads as leaving every finding not fixed.
    /// </summary>
    private static string FixEditRule(FindingsHanded? findings) =>
        findings is { Open.Count: > 0 }
            ? "Edit files, and answer the findings above with the `answer_finding` button. That is all you do."
            : "Edit files. That is the only thing you do.";

    /// <summary>For a Fix: what it answers, and that leaving one alone is an answer too.</summary>
    private const string FixFindingsRule =
        "Answer each finding above that you are asked to fix, and each the person's answer names, with the `answer_finding` button before you end: FIXED and what you changed; NOT_FIXED and why, citing the file and line; or DUPLICATE and the id of the finding it repeats. A finding you leave alone in a bucket you were asked to fix is answered NOT_FIXED with why.";

    /// <summary>For a Fix after a Check: every failure it leaves alone is answered, not silent.</summary>
    private const string CheckFindingsRule =
        "Answer each failure above with the `answer_finding` button before you end: FIXED and what you changed, or NOT_FIXED and why, citing the file and line. A failure you leave alone is answered NOT_FIXED with why.";

    /// <summary>
    /// For a Fix: the review below is the work, the thread only its history, and a finding that
    /// comes back is answered against what was said about it.
    /// </summary>
    private static string ThreadForFix(ReviewLevelForm level) =>
        $"The thread is background: fix only what the review below lists under {BucketsNamed(level.Fixes)}, and answer each finding by its id where it has one. Where the person's answer names more, the answer wins. That review may be older than the thread's last entries, which may already answer it. Where the review below raises a finding again that an earlier fixing step said was wrong, fix it now or say why that reason still holds; do not repeat the same answer without reading why it was not accepted.";

    /// <summary>
    /// The findings the ledger holds open, each with its lasting ID, or nothing when none are open.
    /// </summary>
    /// <remarks>
    /// It sits on top of the thread for a Review and a Fix (ADR-013 §4): the thread says what was
    /// said, this says what the tool counts as still open, and the two are read as one.
    /// </remarks>
    private static string OpenFindings(FindingsHanded? handed, string rule)
    {
        if (handed is not { Open.Count: > 0 })
        {
            return "";
        }

        var entries = handed.Open.Select(finding => FindingEntry(
            finding,
            finding.RaisedByKind == RunStepKind.Check
                ? "a check"
                : finding.RaisedByRole == ReviewerRole.Second
                    ? $"the second reviewer, round {finding.Round}"
                    : $"a review, round {finding.Round}",
            handed.MustAnswer.Any(answer => answer.Id == finding.Id)));

        return $"""
            These are the findings still open on this change, from the tool's findings ledger. Each has an id that stays the same across rounds.

            <open-findings>
            {string.Join(Environment.NewLine, entries)}
            </open-findings>

            {rule}


            """;
    }

    /// <summary>
    /// Every finding the ledger knows, whether open or settled, each with where it stands, the
    /// answer it was last given and which reviewer raised it, or nothing when it knows none.
    /// </summary>
    /// <remarks>
    /// For the second reviewer, which is handed the findings in place of the thread (ADR-013 §4): it
    /// has to see a finding the fixing step answered to check that answer against the code.
    /// </remarks>
    private static string KnownFindings(FindingsHanded? handed, string rule)
    {
        if (handed is not { Known.Count: > 0 })
        {
            return "";
        }

        var entries = handed.Known.Select(finding => FindingEntry(
            finding,
            finding.RaisedByKind == RunStepKind.Check
                ? "a check"
                : $"{(finding.RaisedByRole == ReviewerRole.Second ? "the second reviewer" : "the reviewer")}, round {finding.Round}",
            handed.MustAnswer.Any(answer => answer.Id == finding.Id),
            LastAnswerText(finding)));

        return $"""
            These are all the findings the tool's findings ledger holds on this change, whether open or settled, each with where it stands and the answer it was last given. Each has an id that stays the same across rounds.

            <findings>
            {string.Join(Environment.NewLine, entries)}
            </findings>

            {rule}


            """;
    }

    /// <summary>The account of a merge's two sides for a Resolve, blank-line separated, or nothing.</summary>
    private static string HistoryOf(string history) =>
        history.Length == 0
            ? ""
            : "This is the history of the two sides of the merge, for the files it conflicted in:"
              + Environment.NewLine + Environment.NewLine
              + history
              + Environment.NewLine + Environment.NewLine;

    /// <summary>
    /// The run's earlier findings, as history a step must not answer, or nothing when there are none.
    /// </summary>
    /// <remarks>
    /// Ordered by bucket and then by when each was raised; past the limit the last ones are left out,
    /// so the last nits go before a must-fix finding does. The block says how many, rather than
    /// losing them silently.
    /// </remarks>
    private static string EarlierFindings(IReadOnlyList<EarlierFinding>? earlier, string rule)
    {
        if (earlier is not { Count: > 0 })
        {
            return "";
        }

        var ordered = earlier.OrderBy(entry => entry.Finding.Bucket).ToList();
        var kept = ordered.Take(MaxEarlierFindings).ToList();
        var left = ordered.Count - kept.Count;
        var entries = kept.Select(entry => FindingEntry(
            entry.Finding with { What = Trim(entry.Finding.What, MaxEarlierWhat) },
            RaisedByWords(entry.RaisedBy),
            false,
            LastAnswerText(entry.Finding)));

        var leftOut = left == 0
            ? ""
            : $"({left} earlier findings are left out to keep this short.){Environment.NewLine}";

        return "These are this run's earlier findings: raised, answered and settled before this one, "
            + "and kept here as history rather than as findings you may answer."
            + Environment.NewLine + Environment.NewLine
            + "<earlier-findings>" + Environment.NewLine
            + leftOut
            + string.Join(Environment.NewLine, entries) + Environment.NewLine
            + "</earlier-findings>"
            + Environment.NewLine + Environment.NewLine
            + rule
            + Environment.NewLine + Environment.NewLine;
    }

    /// <summary>
    /// Where an earlier finding was raised, from the step that raised it, saying when that step was
    /// in the Land loop so two rounds of two different reviews cannot read alike.
    /// </summary>
    private static string RaisedByWords(NamedStep? raisedBy)
    {
        if (raisedBy is null)
        {
            return "an earlier step";
        }

        var words = raisedBy.Reviewer is null
            ? "a check"
            : raisedBy.Reviewer == ReviewerRole.Second
                ? $"the second reviewer, round {raisedBy.Round}"
                : $"a review, round {raisedBy.Round}";

        return raisedBy.Loop == StepNaming.LoopWord(RunStepOrigin.LandLoop)
            ? $"{words} in the Land loop"
            : words;
    }

    private static string FindingEntry(LedgerFinding finding, string raised, bool mine, string? answer = null)
    {
        var lines = new List<string>
        {
            $"what: {EscapeText(finding.What)}",
        };

        if (finding.File is { } file)
        {
            lines.Add($"file: {EscapeText(file)}{(finding.Line is { } line ? $":{line}" : "")}");
        }

        if (finding.Breaks is { } breaks)
        {
            lines.Add($"breaks: {EscapeText(breaks)}");
        }

        if (finding.Failure is { } failure)
        {
            lines.Add($"failing test: {EscapeText(failure)}");
        }

        if (answer is not null)
        {
            lines.Add($"answer: {EscapeText(answer)}");
        }

        return $"""
            <finding id="{finding.Id}" bucket="{ReportFindingButton.Word(finding.Bucket)}" raised-by="{raised}" status="{EscapeAttribute(StatusOf(finding))}"{(mine ? " yours-to-answer=\"true\"" : "")}>
            {string.Join(Environment.NewLine, lines)}
            </finding>
            """;
    }

    /// <summary>A finding's words are third-party text, so its brackets cannot open or close a tag.</summary>
    private static string EscapeText(string text) =>
        text.Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>The latest answer a finding was given, in words, or null when nobody has answered it.</summary>
    private static string? LastAnswerText(LedgerFinding finding)
    {
        if (LastAnswer(finding) is not { } given)
        {
            return null;
        }

        var kind = given.Answer switch
        {
            FindingAnswerKind.StillOpen => "still open",
            FindingAnswerKind.Fixed => "fixed",
            FindingAnswerKind.Dropped => "dropped",
            FindingAnswerKind.NotFixed => "not fixed",
            FindingAnswerKind.Duplicate => $"duplicate of {given.DuplicateOf}",
            _ => given.Answer.ToString().ToLowerInvariant(),
        };

        return given.Because is { Length: > 0 } because ? $"{kind}: {because}" : kind;
    }

    /// <summary>
    /// For Review: how findings are pressed and kept in the reply, or nothing when the step was
    /// offered only the verdict.
    /// </summary>
    /// <param name="findings">What the step was handed, or null when it was offered only the verdict.</param>
    /// <param name="held">What the findings above are called, for the sentence about raising one again.</param>
    /// <param name="raiseAgain">That sentence in full, for a reviewer whose findings follow another rule.</param>
    private static string ReviewFindingPresses(
        FindingsHanded? findings, string held = "open findings", string? raiseAgain = null) =>
        findings is null
            ? ""
            : $"""
              Report every finding with the `report_finding` button, once per finding, before you end: its bucket, what is wrong, the file and line, and the card line it breaks or the behaviour that goes wrong. {raiseAgain ?? $"A problem the {held} above already hold is raised again by its id, never under a new one: a new id is for a new problem only."} Only what you press is recorded. Write your findings in your reply too, under the headings below, each beginning with its id when it has one.


              """;

    private static string StatusOf(LedgerFinding finding) => finding.Status switch
    {
        FindingStatus.Open => LastAnswer(finding) is
            { Answer: FindingAnswerKind.NotFixed, Because: { Length: > 0 } because }
            ? $"not fixed: {because}"
            : "open",
        FindingStatus.ClaimedFixed => "claimed fixed",
        FindingStatus.Fixed => "fixed",
        FindingStatus.Dropped => LastAnswer(finding) is
            { Answer: FindingAnswerKind.Dropped, Because: { Length: > 0 } because }
            ? $"dropped: {because}"
            : "dropped",
        FindingStatus.Duplicate => $"duplicate of {finding.DuplicateOf}",
        FindingStatus.Left => LastAnswer(finding) is { Because: { Length: > 0 } because }
            ? $"left: {because}"
            : "left",
        _ => finding.Status.ToString().ToLowerInvariant(),
    };

    private static FindingAnswer? LastAnswer(LedgerFinding finding) =>
        finding.History.LastOrDefault(entry => entry.Answer is not null && !entry.Missed)?.Answer;

    /// <summary>
    /// What a person said at the nearest gate before this step, as a block for any agent step's
    /// prompt, blank-line separated from what follows, or nothing at all when there is no answer.
    /// </summary>
    /// <remarks>
    /// Their words exactly and never cut, labelled as theirs: an answer trimmed or restated by the
    /// tool would be the tool's words presented as the person's. It sits directly after the plan
    /// wherever there is one, because the two are read against each other (#153). The sentence
    /// after it is the step's own, because what an answer means differs by step: see the five
    /// below.
    /// </remarks>
    private static string PersonAnswer(string answer, string rule) =>
        answer.Length == 0
            ? ""
            : $"""
              This is what the person running this card said at the gate before this step, in their own words:

              <person-answer>
              {answer}
              </person-answer>

              {rule}


              """;

    /// <summary>For Plan: there is no plan yet, so the answer is read against the card.</summary>
    private const string AnswerOverCard =
        "Where the person's answer and the card disagree, follow the person's answer: it is their latest word.";

    /// <summary>For Edit, whose work is reviewed afterwards.</summary>
    private const string AnswerOverPlan =
        "Where the person's answer and the plan disagree, follow the person's answer: it is their latest word, and the plan is older.";

    /// <summary>
    /// For a Fix after a Review: the answer is part of the work, so anything it asks for is fixed
    /// even where the review listed it under Optional or Nit, which the prompt otherwise lets a Fix
    /// skip.
    /// </summary>
    private static readonly string AnswerForFix =
        AnswerOverPlan
        + " Anything the person's answer asks for is fixed as if the review listed it under "
        + $"\"{StepReply.MustFixHeading}\", including findings the review lists under \"{StepReply.OptionalHeading}\" or \"{StepReply.NitHeading}\".";

    /// <summary>For Review, which follows nothing: it judges the change.</summary>
    private const string AnswerToJudgeBy =
        "Where the person's answer and the plan disagree, judge the change against the person's answer: it is their latest word, and the plan is older.";

    /// <summary>
    /// For Check and a Fix after a Check. Nobody reviews what these change (ADR-008 §3), so an
    /// answer such as "also rename the reader" must not reach them as an instruction.
    /// </summary>
    private const string AnswerAsContext =
        "This is context for what the change is meant to do. It does not widen what this step may change: keep to the rules for this step below.";

    /// <summary>
    /// The instruction a Review or a Fix gets for a flag: one line on its own, `FLAG:` and a
    /// category, then one question. The categories are fixed — the list of things that can happen is
    /// the expensive thing to extend — and the step ends its reply with the line rather than asking.
    /// </summary>
    private static readonly string FlagInstruction =
        "If this step is stuck in a way more rounds will not fix — the reviewer and the fixer cannot "
        + "agree, the card is ambiguous, a fix would change what a test promises, and so on — end your "
        + $"reply with one line on its own: `{StepReply.FlagHeading}: <category>: <one question>`. The category is one of: "
        + string.Join(", ", FlagCategories.Names)
        + ". When nothing is stuck, leave the line out; do not write it with \"none\".";

    /// <summary>
    /// For every step that may change files. A locked file the card names may be changed where the
    /// card asks; the tool holds that change for the person anyway (ADR-010, addenda of
    /// 2026-10-13 and 2026-10-22), so the agent makes only that change and leaves an ADR's old
    /// text as it is.
    /// </summary>
    private static readonly string LockedFilesInstruction =
        $"A file listed under [locked] in {LockedFiles.ListPath}, if the repository has one, is the person's. Change one only where "
        + "the card asks for that change and names the file, by its path or its name. Otherwise leave it, and say instead, "
        + $"under {StepReply.AssumptionsHeading}:, what you would have changed there and why. Change a file listed under "
        + "[named by the card] only when the card names it. The tool holds every change to a locked file until the person answers "
        + "Allow or Drop, so make only the change the card asks for. In an ADR, add a dated addendum at the end or a dated mark "
        + "beside the passage. Never rewrite or delete its old text.";

    /// <summary>
    /// What a Review or a Fix does with a change outside the card rather than blocking on it: the
    /// observation is written under its own heading, and the tool carries it to the pull request.
    /// </summary>
    private static readonly string ScopeNoticeInstruction =
        "A change outside this card's scope, one that does not block your answer, goes under a heading "
        + $"\"{StepReply.ScopeNoticeHeading}\" rather than beside the findings.";

    /// <summary>
    /// For Edit and a Fix after a Review: run the narrowest test or build the change needs, once. A
    /// writer that builds and tests on its own repeats what the check step does and pays for the
    /// output on every later turn; the rule asks for the narrow check rather than none, because a
    /// writer that cannot check itself trades cheap runs for more review rounds, each a fresh session
    /// (ADR-008 §6). It wins over the card's and the plan's commands, because both list the whole
    /// build and test.
    /// </summary>
    private const string NarrowTestInstruction =
        "The one exception: after your last edit, run the narrowest test or build that covers what "
        + "you changed, once. Never the whole repository, even where the card or the plan lists it; "
        + "the check step builds and tests afterwards.";

    /// <summary>
    /// For Edit, a Fix after a Review and a Fix after a Check: a comment says why, never what. A
    /// comment that retells the card goes stale as the code moves and costs a cleanup commit on
    /// almost every pull request; keeping each comment no longer than those around it stops a
    /// remark from outweighing the code it sits beside.
    /// </summary>
    private const string CommentInstruction =
        "A comment you add says only why the code is shaped this way, never what it does and never "
        + "how the card or the run came about. Write none where the code is plain, and keep each as "
        + "short as the comments around it.";

    /// <summary>
    /// For a Fix after a Check: run only the failing test the check named, once. A writer that builds
    /// and tests on its own repeats what the check step does and pays for the output on every later
    /// turn; the rule asks for the narrow check rather than none, because a writer that cannot check
    /// itself trades cheap runs for more review rounds, each a fresh session (ADR-008 §6). It wins
    /// over the card's commands, which list the whole build and test.
    /// </summary>
    private const string NarrowTestAfterCheckInstruction =
        "The one exception: after your last edit, run only the failing test the check named, once; if "
        + "it named none, run the narrowest test or build that covers your fix. Never the whole "
        + "repository, even where the card lists it; the check runs again afterwards.";

    /// <summary>
    /// For Check and a Fix after a Check, the steps that run checks: a copy of this tool, or anything
    /// else that outlives its command, never returns to the step, and a second copy of the tool
    /// shares the running one's machine (#538).
    /// </summary>
    private const string NoLastingProgramsInstruction =
        "Do not start KnowledgeNetwork-Code, the tool running this step, nor any program that keeps "
        + "running after its command ends, such as a web server or a file watcher, even where the card "
        + "or the plan asks for one. Where a check needs one, say it was not run and why, and do not "
        + "work around it.";

    /// <summary>
    /// For Check: an agent that ended its turn to wait for a suite running in the background was
    /// woken when the suite ended, but the step kept the words it had paused on as its reply (#765).
    /// Background running itself stays allowed: it is how a suite longer than the shell's limit on
    /// one command gets run at all.
    /// </summary>
    private const string RunToCompletionInstruction =
        "Wait for every command you start to finish before you write your reply or press your "
        + "answer, and do not end your turn while one is still running: your reply is what you write "
        + "after the last one has ended. A command that may run longer than your shell allows can be "
        + "started in the background; then check on it, for example by waiting a little and reading "
        + "its output, until it has ended. A suite that cannot finish here, for example because it "
        + "stops making progress, counts as not run, so name it under \"Left out:\" and say why.";

    /// <summary>
    /// For a Fix after a Check: a failure this change did not cause and the card may not touch is
    /// left alone and said so (#477). Told to fix it anyway, a writer edits outside the card or
    /// papers over a flaky test; the Check after it runs again, and the check loop's bound stops a
    /// real failure that is waved away.
    /// </summary>
    private const string NotThisChangeInstruction =
        "Leave alone a failure this change did not cause and that cannot be fixed inside this card, such "
        + "as a flaky test or a test of code this change does not touch, and say why; fix the rest. If "
        + "every failure is of that kind, change nothing; the check runs again.";

    private static string Header(TaskBrief brief)
    {
        var card = brief.CardNumber is { } number ? $"#{number}" : "a card with no issue behind it";

        var text = new StringBuilder()
            .AppendLine($"You are working inside a checked-out copy of the repository {brief.Repository}.")
            .AppendLine("The whole repository is in the current directory.")
            .AppendLine()
            .AppendLine($"Your task is {card}, below.")
            .AppendLine();

        return CardAndComments(text, brief);
    }

    /// <summary>
    /// The judge is not asked to do the card, so its opening says what it is and where it stands
    /// rather than naming the card as its task.
    /// </summary>
    private static string JudgeHeader(TaskBrief brief)
    {
        var card = brief.CardNumber is { } number ? $"#{number}" : "a card with no issue behind it";

        var text = new StringBuilder()
            .AppendLine($"You are the conflict judge watching a run of KnowledgeNetwork-Code on the repository {brief.Repository}.")
            .AppendLine($"The run works on {card}, below. The card is not your task: the run's steps do it, and you do not.")
            .AppendLine();

        return CardAndComments(text, brief);
    }

    private static string CardAndComments(StringBuilder text, TaskBrief brief)
    {
        text
            .AppendLine(CardSectionOpening)
            .AppendLine($"<card title=\"{EscapeAttribute(brief.Title)}\">");

        if (brief.Body.Length > 0)
        {
            text.AppendLine(NeutraliseClosingTags(CutWithCount(brief.Body, MaxCardLength)));
        }
        else
        {
            text.AppendLine("(The card has no description. Its title is all there is.)");
        }

        text.AppendLine("</card>");

        // The last few comments are kept because a long thread's conclusion sits at the end. The
        // window only stops being silent here: a dropped comment can carry an amendment, so the
        // header says how many are not shown before the first that is.
        var comments = brief.Comments.TakeLast(MaxComments).ToList();
        var hidden = brief.Comments.Count - comments.Count;

        if (hidden > 0)
        {
            text
                .AppendLine()
                .AppendLine(hidden == 1
                    ? "(1 earlier comment is not shown.)"
                    : $"({hidden} earlier comments are not shown.)");
        }

        if (brief.OutsideCommentsNotShown > 0)
        {
            text
                .AppendLine()
                .AppendLine(brief.OutsideCommentsNotShown == 1
                    ? "(1 comment by someone outside the repository is not shown.)"
                    : $"({brief.OutsideCommentsNotShown} comments by people outside the repository are not shown.)");
        }

        foreach (var comment in comments)
        {
            text
                .AppendLine()
                .AppendLine($"<comment from=\"{EscapeAttribute(comment.Author)}\" on=\"{comment.WrittenAt:yyyy-MM-dd}\">")
                .AppendLine(NeutraliseClosingTags(CutWithCount(comment.Body, MaxCommentLength)))
                .AppendLine("</comment>");
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>
    /// Escapes a value where it sits between an attribute's quotes, so a quote or a bracket in
    /// someone's title or login cannot end the attribute or the tag.
    /// </summary>
    private static string EscapeAttribute(string value) => value
        .Replace("&", "&amp;")
        .Replace("\"", "&quot;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;");

    /// <summary>
    /// Takes the closing tag out of someone's words, whatever its capitalisation, so the only
    /// closing tags an agent sees are the ones this lays out.
    /// </summary>
    private static string NeutraliseClosingTags(string text) =>
        ClosingSectionTag.Replace(text, "<\\/$1");

    internal static string Trim(string text, int limit) => Cut(text, limit, "(...truncated)");

    /// <summary>
    /// A body cut to <paramref name="limit"/> with a note saying how much of it was shown, for the
    /// card and its comments: the spec and anything amending it must not be silently half-read.
    /// </summary>
    private static string CutWithCount(string text, int limit) =>
        text.Length <= limit
            ? text
            : text[..limit]
              + $"\n\n(...truncated: {Count(limit)} of {Count(text.Length)} characters shown."
              + $" The rest is not available to you; say in {StepReply.AssumptionsHeading}: what you could not see.)";

    private static string Count(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Cut(string text, int limit, string note) =>
        text.Length <= limit ? text : text[..limit] + "\n\n" + note;
}
