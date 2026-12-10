using System.Text.Json;
using System.Text.Json.Serialization;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// Serves the run board: what this machine has been asked to do, and how far each attempt got.
/// </summary>
/// <remarks>
/// Facts about a process, which mean nothing anywhere but here, kept in a database file that
/// survives the application stopping.
/// </remarks>
[ApiController]
[Route("api/[controller]")]
public class RunsController(
    IRunCoordinator runs,
    IRunEventHub events,
    IJudgeSessions judgeSessions,
    IStepCosts costs,
    IHostApplicationLifetime lifetime,
    ListedBoards boards,
    CardBoards cardBoards,
    IHowARunGoesSource howARunGoes,
    IAgentModels agentModels,
    ILogger<RunsController> logger) : ControllerBase
{
    /// <summary>
    /// The same casing and enum style as the rest of this API's JSON, chosen here rather than
    /// through MVC's own formatter: this endpoint writes the response body by hand, because a
    /// server-sent-events stream has a different lifetime than anything <c>ActionResult</c> models.
    /// </summary>
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Every run this process knows about, newest first.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<Run>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<Run>> GetAll() => Ok(runs.All());

    /// <summary>The runs waiting to start, how many are under way, and whether the queue is held.</summary>
    [HttpGet("queue")]
    [ProducesResponseType(typeof(RunQueue), StatusCodes.Status200OK)]
    public ActionResult<RunQueue> GetQueue() => Ok(runs.Queue());

    /// <summary>
    /// Releases a queue that a run running out of allowance is holding, so the waiting runs start.
    /// </summary>
    /// <remarks>
    /// Only a person releases it: the tool is never told when the allowance resets. A queue that is
    /// not held is a request that does not apply, and it comes back as a sentence.
    /// </remarks>
    [HttpPost("queue/release")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public IActionResult ReleaseQueue() =>
        runs.ReleaseQueue()
            ? NoContent()
            : Conflict(new { error = "The queue is not held." });

    /// <summary>
    /// Asks the tool to let go of runs whose pull request merged, or that finished and whose pull
    /// request was closed, on GitHub; the browser asks on every poll, the server's limit decides
    /// whether a pass runs, and the answer is 204 either way.
    /// </summary>
    [HttpPost("let-go")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public IActionResult LetGo()
    {
        _ = runs.LetGoOfMergedAndClosedAsync();

        return NoContent();
    }

    /// <summary>One run in full.</summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(Run), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<Run> Get(string id) =>
        runs.Find(id) is { } run ? Ok(run) : NotFound(new { error = $"There is no run called '{id}'." });

    /// <summary>
    /// The run's steps that have words — the plan, the reviews — for the page to show beside a
    /// waiting step.
    /// </summary>
    /// <remarks>
    /// Read from each step's commit (<c>ADR-007</c>), so what a person decides on is what the run
    /// recorded rather than what its folder happens to hold now. Only the run page asks for these.
    /// </remarks>
    [HttpGet("{id}/words")]
    [ProducesResponseType(typeof(IReadOnlyList<StepWords>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<StepWords>>> Words(
        string id,
        CancellationToken cancellationToken) =>
        await runs.WordsAsync(id, cancellationToken) is { } words
            ? Ok(words)
            : NotFound(new { error = $"There is no run called '{id}'." });

    /// <summary>The run's conflict judge sessions, oldest first: when each ran and what it named.</summary>
    [HttpGet("{id}/judge-sessions")]
    [ProducesResponseType(typeof(IReadOnlyList<JudgeSession>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<IReadOnlyList<JudgeSession>> JudgeSessions(string id) =>
        runs.Find(id) is null
            ? NotFound(new { error = $"There is no run called '{id}'." })
            : Ok(judgeSessions.Of(id));

    /// <summary>What each of the run's attempts spent, and the run's total.</summary>
    [HttpGet("{id}/spend")]
    [ProducesResponseType(typeof(RunSpend), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<RunSpend> Spend(string id) =>
        runs.Find(id) is null
            ? NotFound(new { error = $"There is no run called '{id}'." })
            : Ok(costs.SpentBy(id));

    /// <summary>
    /// Watches one run's narration: the agent's own words from inside each of its steps, tagged
    /// with which step produced them.
    /// </summary>
    /// <remarks>
    /// Server-sent events, not a websocket — the traffic only ever flows one way, and this
    /// transport reconnects on its own with no library and no change to the development proxy. A
    /// tab that connects mid-run gets the backlog first, then the live tail; a tab that connects
    /// after the run is over gets the backlog and nothing else, because <see cref="RunEventHub"/>
    /// keeps a finished run's narration until the run itself is discarded.
    /// <para>
    /// Ends the response with a named <c>end</c> event when the run's own story is over, rather
    /// than just letting the connection close — an <c>EventSource</c> reconnects on any closed
    /// connection by default, and a finished run would otherwise be replayed to itself forever. A
    /// tab that walks away is not told anything; there is nobody left to tell.
    /// </para>
    /// </remarks>
    [HttpGet("{id}/events")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task WatchEvents(string id, CancellationToken cancellationToken)
    {
        if (runs.Find(id) is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;

            return;
        }

        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";

        // Said out loud rather than left to a default. Anything that buffers between here and a
        // browser — a reverse proxy in front of the API, or the response body's own buffer — would
        // otherwise hold events back until enough had piled up to be worth sending, which is
        // precisely the delay this endpoint exists to remove.
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        // Sent as soon as the headers are, so the browser's EventSource considers the connection
        // open even during the long, ordinary silence of a step like prepare or land that produces
        // no events of its own.
        await Response.Body.FlushAsync(cancellationToken);

        await foreach (var next in events.WatchAsync(id, cancellationToken))
        {
            var json = JsonSerializer.Serialize(RunEventWire.From(next), WireOptions);

            await Response.WriteAsync($"data: {json}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }

        // Reached when the hub ended the run's stream, not when the browser walked away — a
        // cancelled request has nobody left to write to.
        if (!cancellationToken.IsCancellationRequested)
        {
            await Response.WriteAsync("event: end\ndata: {}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }
    }

    /// <summary>Starts a run against a card.</summary>
    /// <remarks>
    /// Returns as soon as the run exists, with every step drawn and the first one under way, or
    /// with none begun when the run waits to start (#200). It does not wait for the work, because
    /// the first copy of a large repository takes minutes and the board should show that happening
    /// rather than a blank page.
    /// </remarks>
    [HttpPost]
    [ProducesResponseType(typeof(Run), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<Run>> Start(
        [FromBody] StartRunRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Repository))
        {
            return BadRequest(new { error = "A run needs a repository, as owner and name — for example 'alwaysmiddle/KnowledgeNetwork-Code'." });
        }

        // The board a card was started from is what finds its project, its profile and its personal
        // file. The page sends it; a start that names only a card asks GitHub once for it.
        var boardOwner = request.BoardOwner;
        var boardNumber = request.BoardNumber;

        if (request.ItemId is { Length: > 0 } itemId
            && (string.IsNullOrWhiteSpace(boardOwner) || boardNumber is null))
        {
            try
            {
                if (await cardBoards.OfAsync(itemId, cancellationToken) is { } card)
                {
                    boardOwner = card.Owner;
                    boardNumber = card.Number;
                    request = request with { BoardOwner = card.Owner, BoardNumber = card.Number };
                }
            }
            catch (Exception ex) when (ex is GitHubCliException or ProjectBoardNotFoundException)
            {
                logger.LogWarning(
                    ex, "Could not find the board of card {ItemId} before starting its run.", itemId);
            }
        }

        // A refusing project's card cannot start a run: the project has no settings to run with.
        // A GitHub failure here does not block the start; the later move is refused and told on
        // the run instead.
        if (boards.AnyRefusing && !string.IsNullOrWhiteSpace(boardOwner) && boardNumber is { } refusing
            && boards.RefusalFor(boardOwner, refusing) is { } sentence)
        {
            return Conflict(new { error = sentence });
        }

        // Anything else wrong with the name is caught by workspace provisioning, which already
        // explains itself in a sentence. Letting it fail there means the board shows the failure
        // rather than the browser swallowing it.
        Run run;

        try
        {
            run = await runs.StartAsync(request, cancellationToken);
        }
        catch (ArgumentException ex)
        {
            // The list of steps cannot be run at all, or the agent or model chosen for it cannot be
            // used: unknown, not available, or a model the agent does not offer. Either way the
            // message is already a sentence.
            return BadRequest(new { error = ex.Message });
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "Could not read a profile on GitHub for a run in {Repository}.", request.Repository);

            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }

        return AcceptedAtAction(nameof(Get), new { id = run.Id }, run);
    }

    /// <summary>The values the Run choices preselect for a card, each with where it came from.</summary>
    [HttpGet("defaults")]
    [ProducesResponseType(typeof(RunDefaultsAnswer), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<RunDefaultsAnswer>> Defaults(
        [FromQuery] string? repository,
        [FromQuery] string? boardOwner,
        [FromQuery] int? boardNumber,
        [FromQuery] string? profile,
        CancellationToken cancellationToken)
    {
        try
        {
            var found = await howARunGoes.FindAsync(
                repository ?? "", boardOwner, boardNumber, profile, cancellationToken);
            var panel = await RunValues.ForPanelAsync(found, agentModels, cancellationToken);

            return Ok(new RunDefaultsAnswer(
                null,
                found.Profile.Used.Name,
                found.Profile.Used.Repository,
                found.Profile.Used.Commit,
                found.Profile.Used.IsOwn,
                found.Fallback,
                found.Notice,
                panel.Writer,
                panel.Reviewer,
                panel.SecondReviewer,
                panel.Level,
                panel.LevelFrom,
                panel.Warning));
        }
        catch (ArgumentException ex)
        {
            return Ok(RunDefaultsAnswer.Refused(ex.Message));
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "Could not read a profile on GitHub for the Run choices.");

            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    /// <summary>
    /// Forgets a run, undoes what it published, and deletes its working copy. With
    /// <paramref name="localOnly"/> it leaves what the run published alone.
    /// </summary>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Discard(string id, [FromQuery] bool localOnly = false)
    {
        using var stopWaiting = StopWaiting();

        var result = await runs.DiscardAsync(id, stopWaiting.Token, localOnly);

        if (result is null)
        {
            return NotFound(new { error = $"There is no run called '{id}'." });
        }

        if (!result.Succeeded)
        {
            return Conflict(new { error = result.Detail });
        }

        return NoContent();
    }

    /// <summary>
    /// Answers a run waiting at a person's step, and lets it carry on.
    /// </summary>
    /// <remarks>
    /// The person's entrance to a run: the engine has stopped at an approve step and will not move
    /// without this. Accepted rather than OK, because the run carries on into agent steps that take
    /// minutes — the same reason starting one answers before the first clone finishes. A run that is
    /// not waiting is a request that does not apply, and it comes back as a sentence.
    /// </remarks>
    [HttpPost("{id}/answer")]
    [ProducesResponseType(typeof(Run), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Answer(string id, [FromBody] AnswerStepRequest request)
    {
        var result = await runs.AnswerAsync(id, request.Words ?? "", request.Answer, request.HeldFiles, request.CardAnswer);

        if (result is null)
        {
            return NotFound(new { error = $"There is no run called '{id}'." });
        }

        if (!result.Succeeded)
        {
            return Conflict(new { error = result.Detail });
        }

        // The run itself, so the page can draw it carrying on without waiting for a poll.
        return Accepted(runs.Find(id));
    }

    /// <summary>
    /// Cancels a run that is working, waiting at a person's step, or paused.
    /// </summary>
    /// <remarks>
    /// OK rather than accepted, because by the time this answers the agent has been ended and the
    /// cancel recorded, so the run it returns is the cancelled one. When the work it was in the
    /// middle of is still coming to rest, the cancel carries on in the background and this answers
    /// 202 with the sentence to show. A run that has ended, or has started publishing, is a request
    /// that does not apply, and it comes back as a sentence. It takes no cancellation token for the
    /// reason the merge does not: a caller hanging up must not leave a cancel half recorded once
    /// the agent has been ended.
    /// </remarks>
    [HttpPost("{id}/cancel")]
    [ProducesResponseType(typeof(Run), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(string id)
    {
        var result = await runs.CancelAsync(id);

        if (result is null)
        {
            return NotFound(new { error = $"There is no run called '{id}'." });
        }

        if (!result.Succeeded)
        {
            return Conflict(new { error = result.Detail });
        }

        // Still coming to rest: the run itself has not changed yet, so only the sentence is useful.
        if (result.StillStopping)
        {
            return Accepted(new { detail = result.Detail });
        }

        return Ok(runs.Find(id));
    }

    /// <summary>
    /// Retries an ended run from the step that ended it, as its next attempt.
    /// </summary>
    /// <remarks>
    /// Accepted rather than OK, like an answer: the steps it carries on into take minutes. Its token
    /// ends only the wait for a pass to unwind, before anything is retried: the retry itself never
    /// sees it, for the reason the cancel takes none.
    /// </remarks>
    [HttpPost("{id}/retry")]
    [ProducesResponseType(typeof(Run), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Retry(string id)
    {
        using var stopWaiting = StopWaiting();

        var result = await runs.RetryAsync(id, stopWaiting.Token);

        if (result is null)
        {
            return NotFound(new { error = $"There is no run called '{id}'." });
        }

        if (!result.Succeeded)
        {
            return Conflict(new { error = result.Detail });
        }

        // The run itself, so the page can draw it carrying on without waiting for a poll.
        return Accepted(runs.Find(id));
    }

    /// <summary>
    /// Resumes a run paused at a decision, bringing its three choices back.
    /// </summary>
    /// <remarks>
    /// The run comes back waiting at its decision again. No cancellation token, like the cancel: a
    /// browser hanging up must not leave it half recorded.
    /// </remarks>
    [HttpPost("{id}/resume")]
    [ProducesResponseType(typeof(Run), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Resume(string id)
    {
        var result = await runs.ResumeAsync(id);

        if (result is null)
        {
            return NotFound(new { error = $"There is no run called '{id}'." });
        }

        if (!result.Succeeded)
        {
            return Conflict(new { error = result.Detail });
        }

        return Accepted(runs.Find(id));
    }

    /// <summary>
    /// Merges the run's pull request, then forgets the run.
    /// </summary>
    /// <remarks>
    /// The one action here a person triggers by hand to end a run rather than observe it. On
    /// success the run is gone, so the answer is no content rather than a run to draw: there is
    /// nothing left on the run board. GitHub refusing the merge is upstream and reported as such;
    /// a run with no pull request is a request that does not apply. It takes no cancellation token
    /// for the same reason the coordinator's merge does not: a caller hanging up mid-merge must not
    /// cancel a merge GitHub may already have done.
    /// </remarks>
    [HttpPost("{id}/merge")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Merge(string id)
    {
        PersonActionResult? result;

        using var stopWaiting = StopWaiting();

        try
        {
            result = await runs.MergeAsync(id, stopWaiting.Token);
        }
        catch (GitHubCliException ex)
        {
            logger.LogError(ex, "GitHub would not merge the pull request for run {RunId}.", id);

            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }

        if (result is null)
        {
            return NotFound(new { error = $"There is no run called '{id}'." });
        }

        if (!result.Succeeded)
        {
            return Conflict(new { error = result.Detail });
        }

        if (result.Notice is { } notice)
        {
            return Ok(new { notice });
        }

        return NoContent();
    }

    /// <summary>
    /// Ends a retry's, a merge's or a discard's wait for a pass to unwind when the browser hangs up
    /// or the tool starts stopping, so none holds the shutdown. The act itself never sees it.
    /// </summary>
    private CancellationTokenSource StopWaiting() =>
        CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted, lifetime.ApplicationStopping);
}

/// <summary>The values the Run choices preselect, each with its source, or why Start would refuse.</summary>
public sealed record RunDefaultsAnswer(
    string? Refusal,
    string? Profile,
    string? ProfileRepository,
    string? ProfileCommit,
    bool ProfileIsOwn,
    string? Fallback,
    string? Notice,
    PanelRole? Writer,
    PanelRole? Reviewer,
    PanelRole? SecondReviewer,
    string? Level,
    ValueSource? LevelFrom,
    string? Warning)
{
    public static RunDefaultsAnswer Refused(string sentence) =>
        new(sentence, null, null, null, false, null, null, null, null, null, null, null, null);
}
