using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>
/// An <see cref="AgentStepRunner"/> over the usual stand-ins, so a test replaces only the one it is
/// about. The agents and the commits have no usual one: every test passes its own.
/// </summary>
/// <remarks>
/// The record file and the event hub are the real ones, because what ends up in a step's commit is
/// part of what the step runner's tests check, and a pretend one would put nothing there.
/// </remarks>
internal sealed class AgentStepRunnerBuilder(IAgentHarnessRegistry agents, IStepCommits commits)
{
    private IRunRecordFile record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

    private IRunEventHub events = new RunEventHub();

    private ILogger<AgentStepRunner> logger = NullLogger<AgentStepRunner>.Instance;

    private ILoggerFactory loggerFactory = NullLoggerFactory.Instance;

    private IStepCosts costs = new PretendStepCosts();

    private IOptions<DiagnosticsOptions> diagnostics = Options.Create(new DiagnosticsOptions());

    private IBaseMerge? baseMerge;

    private ILockedFilesGuard lockedFilesGuard = new PretendLockedFiles();

    private IOptionsMonitor<RunOptions> runOptions = new FixedOptions<RunOptions>(new RunOptions());

    private TimeProvider time = TimeProvider.System;

    private ButtonServer buttons = Buttons;

    /// <summary>
    /// The buttons a built runner offers and a scripted reviewer presses through, at a made-up
    /// address nothing listens on. One instance, so a press through it reaches the step that opened
    /// its address — <c>Answer</c> is called directly rather than over a socket.
    /// </summary>
    internal static ButtonServer Buttons { get; } =
        new(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:9" };

    public AgentStepRunnerBuilder WithButtons(ButtonServer buttons)
    {
        this.buttons = buttons;

        return this;
    }

    /// <summary>Builds a runner whose button server does not know its address yet.</summary>
    public AgentStepRunnerBuilder WithoutButtons()
    {
        buttons = new ButtonServer(NullLogger<ButtonServer>.Instance);

        return this;
    }

    public AgentStepRunnerBuilder WithRecordFile(IRunRecordFile record)
    {
        this.record = record;

        return this;
    }

    public AgentStepRunnerBuilder WithEvents(IRunEventHub events)
    {
        this.events = events;

        return this;
    }

    public AgentStepRunnerBuilder WithLogger(ILogger<AgentStepRunner> logger)
    {
        this.logger = logger;

        return this;
    }

    public AgentStepRunnerBuilder WithLoggerFactory(ILoggerFactory loggerFactory)
    {
        this.loggerFactory = loggerFactory;

        return this;
    }

    public AgentStepRunnerBuilder WithCosts(IStepCosts costs)
    {
        this.costs = costs;

        return this;
    }

    public AgentStepRunnerBuilder WithDiagnostics(IOptions<DiagnosticsOptions> diagnostics)
    {
        this.diagnostics = diagnostics;

        return this;
    }

    public AgentStepRunnerBuilder WithBaseMerge(IBaseMerge baseMerge)
    {
        this.baseMerge = baseMerge;

        return this;
    }

    public AgentStepRunnerBuilder WithLockedFilesGuard(ILockedFilesGuard lockedFilesGuard)
    {
        this.lockedFilesGuard = lockedFilesGuard;

        return this;
    }

    public AgentStepRunnerBuilder WithRunOptions(IOptionsMonitor<RunOptions> runOptions)
    {
        this.runOptions = runOptions;

        return this;
    }

    public AgentStepRunnerBuilder WithTime(TimeProvider time)
    {
        this.time = time;

        return this;
    }

    public AgentStepRunner Build()
    {
        // A real seal over the builder's commits and record, because what a step commits is part of
        // what the runner's tests check.
        var seal = new StepSeal(commits, record, NullLogger<StepSeal>.Instance);

        return new(
            agents,
            commits,
            record,
            events,
            logger,
            loggerFactory,
            new ResolveStep(
                baseMerge ?? new PretendBaseMerge(),
                commits,
                seal,
                NullLogger<ResolveStep>.Instance),
            seal,
            costs,
            diagnostics,
            lockedFilesGuard,
            runOptions,
            time,
            buttons);
    }
}
