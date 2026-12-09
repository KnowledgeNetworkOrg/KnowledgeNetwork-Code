using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Builders;

/// <summary>
/// A <see cref="RunCoordinator"/> over the quiet stand-ins, so a test replaces only the ones it is
/// about. The run store has no usual one: every test passes its own.
/// </summary>
/// <remarks>
/// The stand-ins are made when the coordinator is built, not when the builder is, so a builder
/// builds coordinators that share nothing.
/// </remarks>
internal sealed class RunCoordinatorBuilder(IRunStore store)
{
    private IAgentStepRunner? agentSteps;

    private IPersonStepRunner? personSteps;

    private ILandingStep? landing;

    private IWorkspaceProvider? workspaces;

    private IWorkflowSource? workflows;

    private IRunStatusReporter? reporter;

    private IRunEventHub? events;

    private IStepCommits? commits;

    private IPullRequestClient? pullRequests;

    private IForgeSignIn? signIn;

    private ILogger<RunCoordinator>? logger;

    private ILoggerFactory? loggerFactory;

    private IAgentHarnessRegistry? agents;

    private IAgentModels? agentModels;

    private ITaskBriefBuilder? briefs;

    private IOptionsMonitor<RunOptions>? runOptions;

    private IBaseMerge? baseMerge;

    private IBranchClient? branches;

    private IRepositoryFiles? repositoryFiles;

    private IBoardStatusWriter? board;

    private IMachinePower? power;

    private TimeProvider? time;

    private IHowARunGoesSource? howARunGoes;

    private IConflictJudge? judge;

    private IJudgeSessions? judgeSessions;

    private ILockedFilesGuard? lockedFiles;

    public RunCoordinatorBuilder WithLockedFiles(ILockedFilesGuard lockedFiles)
    {
        this.lockedFiles = lockedFiles;

        return this;
    }

    public RunCoordinatorBuilder WithJudge(IConflictJudge judge)
    {
        this.judge = judge;

        return this;
    }

    public RunCoordinatorBuilder WithHowARunGoes(IHowARunGoesSource howARunGoes)
    {
        this.howARunGoes = howARunGoes;

        return this;
    }

    public RunCoordinatorBuilder WithJudgeSessions(IJudgeSessions judgeSessions)
    {
        this.judgeSessions = judgeSessions;

        return this;
    }

    public RunCoordinatorBuilder WithAgentSteps(IAgentStepRunner agentSteps)
    {
        this.agentSteps = agentSteps;

        return this;
    }

    public RunCoordinatorBuilder WithPersonSteps(IPersonStepRunner personSteps)
    {
        this.personSteps = personSteps;

        return this;
    }

    public RunCoordinatorBuilder WithLanding(ILandingStep landing)
    {
        this.landing = landing;

        return this;
    }

    public RunCoordinatorBuilder WithWorkspaces(IWorkspaceProvider workspaces)
    {
        this.workspaces = workspaces;

        return this;
    }

    public RunCoordinatorBuilder WithWorkflows(IWorkflowSource workflows)
    {
        this.workflows = workflows;

        return this;
    }

    public RunCoordinatorBuilder WithReporter(IRunStatusReporter reporter)
    {
        this.reporter = reporter;

        return this;
    }

    public RunCoordinatorBuilder WithEvents(IRunEventHub events)
    {
        this.events = events;

        return this;
    }

    public RunCoordinatorBuilder WithCommits(IStepCommits commits)
    {
        this.commits = commits;

        return this;
    }

    public RunCoordinatorBuilder WithPullRequests(IPullRequestClient pullRequests)
    {
        this.pullRequests = pullRequests;

        return this;
    }

    public RunCoordinatorBuilder WithSignIn(IForgeSignIn signIn)
    {
        this.signIn = signIn;

        return this;
    }

    public RunCoordinatorBuilder WithLogger(ILogger<RunCoordinator> logger)
    {
        this.logger = logger;

        return this;
    }

    public RunCoordinatorBuilder WithLoggerFactory(ILoggerFactory loggerFactory)
    {
        this.loggerFactory = loggerFactory;

        return this;
    }

    public RunCoordinatorBuilder WithAgents(IAgentHarnessRegistry agents)
    {
        this.agents = agents;

        return this;
    }

    public RunCoordinatorBuilder WithAgentModels(IAgentModels agentModels)
    {
        this.agentModels = agentModels;

        return this;
    }

    public RunCoordinatorBuilder WithBriefs(ITaskBriefBuilder briefs)
    {
        this.briefs = briefs;

        return this;
    }

    public RunCoordinatorBuilder WithRunOptions(IOptionsMonitor<RunOptions> runOptions)
    {
        this.runOptions = runOptions;

        return this;
    }

    public RunCoordinatorBuilder WithBaseMerge(IBaseMerge baseMerge)
    {
        this.baseMerge = baseMerge;

        return this;
    }

    public RunCoordinatorBuilder WithBranches(IBranchClient branches)
    {
        this.branches = branches;

        return this;
    }

    public RunCoordinatorBuilder WithRepositoryFiles(IRepositoryFiles repositoryFiles)
    {
        this.repositoryFiles = repositoryFiles;

        return this;
    }

    public RunCoordinatorBuilder WithBoard(IBoardStatusWriter board)
    {
        this.board = board;

        return this;
    }

    public RunCoordinatorBuilder WithPower(IMachinePower power)
    {
        this.power = power;

        return this;
    }

    public RunCoordinatorBuilder WithTime(TimeProvider time)
    {
        this.time = time;

        return this;
    }

    public RunCoordinator Build()
    {
        // The words of a pull request read the same commits the coordinator does, and only the
        // sessions and guard the test set: a stand-in it did not set is the coordinator's alone.
        var stepCommits = commits ?? new PretendCommits();
        var givenSessions = judgeSessions;
        var givenLockedFiles = lockedFiles;
        var workspaceProvider = workspaces ?? new PretendWorkspaces();

        var startValues = howARunGoes ?? ShippedHowARunGoes();

        var givenSignIn = signIn;

        if (givenSignIn is null)
        {
            givenSignIn = Substitute.For<IForgeSignIn>();
            givenSignIn.LoginAsync(Arg.Any<CancellationToken>()).Returns("octocat");
        }

        // Over the commits the test set, so a FailingCommits reaches the seal too.
        var seal = new StepSeal(
            stepCommits,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            NullLogger<StepSeal>.Instance);

        var coordinator = new RunCoordinator(
            store,
            workspaceProvider,
            briefs ?? new PretendBriefs(),
            agentSteps ?? new PretendSteps(PretendSteps.Fine),
            personSteps ?? new PretendPersonSteps(),
            agents ?? new TestAgentRegistry(ScriptedAgent.Saying("")),
            agentModels ?? new PretendAgentModels(PretendAgentModels.Claude),
            landing ?? new PretendLanding(),
            baseMerge ?? new PretendBaseMerge(),
            pullRequests ?? new PretendPullRequests(),
            givenSignIn,
            branches ?? new PretendBranches(),
            repositoryFiles ?? new PretendRepositoryFiles(),
            stepCommits,
            seal,
            startValues,
            new PullRequestWords(
                stepCommits,
                NullLogger<PullRequestWords>.Instance,
                givenSessions is null ? null : new JudgeSessionList(givenSessions),
                givenLockedFiles),
            reporter ?? new PretendReporter(),
            board ?? new PretendBoardWriter(),
            events ?? new PretendEventHub(),
            workflows ?? new DefaultWorkflowSource(),
            power ?? new PretendMachinePower(),
            runOptions ?? new FixedOptions<RunOptions>(new RunOptions { RunsAtOnce = 5 }),
            time ?? TimeProvider.System,
            logger ?? NullLogger<RunCoordinator>.Instance,
            loggerFactory ?? NullLoggerFactory.Instance,
            judge ?? new PretendJudge(),
            judgeSessions ?? new PretendJudgeSessions(),
            lockedFiles ?? new PretendLockedFiles());

        // A test's wait wakes when this coordinator's work comes to rest, so the watched store under
        // any stand-ins the test wrapped around it has to know the coordinator.
        var under = store;

        while (under is DelegatingRunStore stand and not WatchedRunStore)
        {
            under = stand.Inner;
        }

        if (under is WatchedRunStore watched)
        {
            watched.BuiltOver(coordinator);

            // A working copy the test never discards is still that test's to clear away, whether the
            // provider is the stand-in or one wrapping it.
            // Only a watched store has this test-end hook; over any other, nothing disposes it then.
            if (workspaceProvider is IDisposable leftover)
            {
                watched.DisposeWhenTestEnds(leftover);
            }
        }

        return coordinator;
    }

    /// <summary>A start-values source that answers the shipped default profile, as no test named one.</summary>
    private static IHowARunGoesSource ShippedHowARunGoes()
    {
        var source = Substitute.For<IHowARunGoesSource>();

        source.FindAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<int?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(new HowARunGoesFound(
                new FoundProfile(
                    new ProfileUsed { Name = "default", AskedFor = "default" },
                    HowARunGoes.ShippedDefault,
                    []),
                null,
                null,
                null));

        return source;
    }
}
