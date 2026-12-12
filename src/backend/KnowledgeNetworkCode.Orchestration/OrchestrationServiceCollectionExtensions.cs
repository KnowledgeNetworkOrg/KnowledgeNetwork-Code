using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Mcp;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration;

/// <summary>Registers everything this module needs in one call, so hosts stay unaware of its parts.</summary>
public static class OrchestrationServiceCollectionExtensions
{
    public static IServiceCollection AddOrchestration(
        this IServiceCollection services,
        IConfiguration configuration,
        DataFolder dataFolder,
        UserFolder userFolder,
        BoardOptions shippedBoard,
        string? toolFolder = null)
    {
        services.Configure<WorkspaceOptions>(configuration.GetSection(WorkspaceOptions.SectionName));
        services.Configure<AgentOptions>(configuration.GetSection(AgentOptions.SectionName));
        services.Configure<OpencodeOptions>(configuration.GetSection(OpencodeOptions.SectionName));
        services.Configure<StartupOptions>(configuration.GetSection(StartupOptions.SectionName));
        services.Configure<DiagnosticsOptions>(configuration.GetSection(DiagnosticsOptions.SectionName));
        services.Configure<RunOptions>(configuration.GetSection(RunOptions.SectionName));
        services.Configure<ComputerOptions>(configuration.GetSection(ComputerOptions.SectionName));
        services.Configure<HomeRepositoryOptions>(configuration);
        services.Configure<JudgeOptions>(configuration.GetSection(JudgeOptions.SectionName));
        services.Configure<HarnessOptions>(configuration.GetSection(HarnessOptions.SectionName));
        services.Configure<ChatOptions>(configuration.GetSection(ChatOptions.SectionName));

        // Every place this tool keeps something comes from the one data folder, never from a
        // setting of its own (#538).
        services.AddSingleton(dataFolder);
        services.AddSingleton(userFolder);

        // Read from configuration before the user and computer files are layered over it, so a
        // Board in either of those cannot reach it.
        services.AddSingleton(shippedBoard);

        // Which projects this computer serves, and the board each one's shared file names.
        services.AddSingleton<ListedProjects>(provider => new ListedProjects(
            provider.GetRequiredService<IOptionsMonitor<ComputerOptions>>(),
            provider.GetRequiredService<IOptionsMonitor<HomeRepositoryOptions>>(),
            userFolder,
            provider.GetRequiredService<IGitRunner>(),
            provider.GetRequiredService<SharedFileCopies>(),
            toolFolder ?? AppContext.BaseDirectory));
        services.AddSingleton<IListedProjects>(provider => provider.GetRequiredService<ListedProjects>());
        services.AddSingleton<FirstStartMove>();
        services.AddSingleton<PersonalFileExclusion>();
        services.AddSingleton<HowARunGoesMove>();
        services.AddSingleton<OverridesToProfileMove>();
        services.PostConfigure<WorkspaceOptions>(options => options.Root = dataFolder.Workspaces);
        services.PostConfigure<OpencodeOptions>(options => options.HomeFolder = dataFolder.OpencodeHome);

        // All stateless wrappers around an external process, so a single instance is enough.
        services.AddSingleton<IProcessRunner, ProcessRunner>();

        // The streaming shape, registered beside the collect shape rather than replacing it.
        // Both are wanted: git and the GitHub CLI are questions with answers, an agent is not.
        services.AddSingleton<IStreamingProcessRunner, StreamingProcessRunner>();

        services.AddSingleton<IGhCliRunner, GhCliRunner>();
        services.AddSingleton<IGitRunner, GitRunner>();
        services.AddSingleton<IGitHubBoardClient, GitHubBoardClient>();
        services.AddSingleton<IRepositoryFiles, RepositoryFiles>();

        // Profiles are read from GitHub, never from a checkout, and resolved once for a start and
        // for the Run choices.
        services.AddSingleton<ProfileLookup>();
        services.AddSingleton<IHowARunGoesSource, HowARunGoesSource>();
        services.AddSingleton<ProjectProfileReader>();

        // What was last read from GitHub for each project's shared file, kept for a start with no
        // network. One instance, so the reads and the page see the same copies.
        services.AddSingleton<SharedFileCopies>();

        // The things in this tool that write to GitHub, and the only ones. Kept apart from the
        // board client, which only ever reads, so that "where does this write?" stays answerable
        // by looking rather than by searching.
        services.AddSingleton<IPullRequestClient, PullRequestClient>();
        services.AddSingleton<IBranchClient, BranchClient>();

        // One instance, because it remembers which column is which so that moving or archiving
        // several cards costs one read of the board rather than one each.
        services.AddSingleton<IBoardStatusWriter, BoardStatusWriter>();

        // Also one instance, for a different reason: it serialises work per repository, so
        // that two runs starting together cannot both decide a clone is missing.
        services.AddSingleton<IWorkspaceProvider, WorkspaceProvider>();

        // The offer to remove a runs database this version cannot read, made before there is a
        // store to use, so it depends on the workspace provider and git rather than on the store.
        services.AddSingleton<IRunsDatabaseWipe, RunsDatabaseWipe>();

        // One owner of the settings file, so two saves cannot interleave into a half-written one.
        services.AddSingleton<ISettingsStore, SettingsStore>();

        // The person's own run profiles live in the same user file, so their writes share its lock.
        services.AddSingleton<IRunProfileStore, RunProfileStore>();

        // Launching an agent, and turning its output into this project's own words. Each agent is
        // registered by name in a registry, so a run names the one it uses — claude or opencode —
        // and a second agent is another implementation and another registry entry rather than a
        // change everywhere above.
        services.AddSingleton<ClaudeCodeHarness>();
        services.AddSingleton<OpencodeHarness>();
        services.AddSingleton<IAgentHarnessRegistry, AgentHarnessRegistry>();

        // Holding a locked chat on whichever agent is named (ADR-016 §5); it keeps nothing between calls.
        services.AddSingleton<ChatEngine>();

        // What each agent can run, asked of the agent every time and kept nowhere: which providers
        // opencode has set up changes while the tool is running.
        services.AddSingleton<IAgentModels, AgentModels>();

        // Turning a card into instructions, which needs the issue's own words. The board query
        // does not fetch them, because drawing a card never needed them.
        services.AddSingleton<IGitHubIssueReader, GitHubIssueReader>();
        services.AddSingleton<ITaskBriefBuilder, TaskBriefBuilder>();

        // Writing the commit that ends a step, which is how one step hands work to the next.
        services.AddSingleton<IStepCommits, StepCommits>();

        // The run's own account of itself, written into its working copy so that the branch on
        // GitHub reads as one page while the run is still working, and cleared away at the end.
        services.AddSingleton<IRunRecordFile, RunRecordFile>();

        // Sealing a step: one writer for the commit that ends it, over the commits and the record
        // it needs, so the six endings cannot grow six wordings.
        services.AddSingleton<StepSeal>();

        // Holds each run's narration for browser tabs to watch, live or caught up. One instance
        // for the process, same reason as the run store: every watcher has to see the same thing.
        services.AddSingleton<IRunEventHub, RunEventHub>();

        // Holding a step's changes to the repository's locked files until a person allows them
        // (ADR-010, addendum of 2026-10-13).
        services.AddSingleton<ILockedFilesGuard, LockedFilesGuard>();

        // The buttons a step's agent presses (ADR-010). One instance, because a press reaches it
        // from the engine's web server rather than from the step that opened the address.
        services.AddSingleton<ButtonServer>();

        services.AddSingleton<IAgentStepRunner, AgentStepRunner>();

        // A person's step: the run waits, and what the person answers is written where every other
        // step's words live. No process, no model, and nothing for the agent runner to share but
        // the commit shape.
        services.AddSingleton<IPersonStepRunner, PersonStepRunner>();

        // The words a run's pull request carries. One home, because the body is built more than
        // once: landing writes it, and the coordinator rebuilds it after every step while the
        // draft is open (#144).
        services.AddSingleton<PullRequestWords>();

        // The run block a done card draws from when this computer has no record. One instance,
        // because it keeps the block it read and a merged description does not change.
        services.AddSingleton<IPullRequestRunReader, PullRequestRunReader>();

        // Another computer's runs, read from the board's repositories. One instance, because its
        // 15-second store is shared by every open tab.
        services.AddSingleton<IRemoteRunReader, RemoteRunReader>();

        // Publishing what the other steps built: the branch pushed, the pull request opened.
        services.AddSingleton<ILandingStep, LandingStep>();

        // Trying the base branch merge on the machine before landing, and performing it for a
        // Resolve step. Git's own work, never the agent's.
        services.AddSingleton<IBaseMerge, BaseMerge>();

        // A Resolve step: the step runner reaches the base merge only through it, so a new exit from
        // a Resolve cannot forget the close.
        services.AddSingleton<ResolveStep>();

        // The judge watches a run beside its steps and records what it saw (ADR-014). One instance,
        // because its sessions and the run's store must see the same rows.
        services.AddSingleton<IConflictJudge, ConflictJudge>();

        // Which boards the settings list, asked of by everything that reads the board or writes to it.
        services.AddSingleton<ListedBoards>();
        services.AddSingleton<BoardReader>();

        // The card's project board, found once and kept, for the reporter and the run start.
        services.AddSingleton<CardBoards>();

        // Saying so on the project board, where a person put the card in the first place.
        services.AddSingleton<IRunStatusReporter, RunStatusReporter>();
        services.AddSingleton<IForgeSignIn, ForgeSignIn>();
        services.AddSingleton<ICardClaim, CardClaim>();

        // Runs are held in a SQLite file rather than in memory, so stopping and starting the tool
        // keeps every run. One instance for the same reason as the run event hub: the coordinator
        // writing to it and everyone reading from it have to be looking at the same store.
        // Both interfaces resolve to that one instance: two stores over one file would be two owners.
        services.AddSingleton<SqliteRunStore>(provider => new SqliteRunStore(
            dataFolder.RunsDatabase,
            provider.GetRequiredService<ILogger<SqliteRunStore>>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IRunStore>(provider => provider.GetRequiredService<SqliteRunStore>());
        services.AddSingleton<IStepCosts>(provider => provider.GetRequiredService<SqliteRunStore>());
        services.AddSingleton<IJudgeSessions>(provider => provider.GetRequiredService<SqliteRunStore>());
        services.AddSingleton<IJudgeSessionList, JudgeSessionList>();

        // The chats, one text file each in a folder of their own, so a wipe of the runs database never
        // reaches them. One instance: it alone knows which replies it is writing now.
        services.AddSingleton<ChatFileStore>(provider => new ChatFileStore(
            dataFolder.Chats,
            provider.GetRequiredService<ILogger<ChatFileStore>>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IChatStore>(provider => provider.GetRequiredService<ChatFileStore>());

        // The built-in list. The card that stores the workflow replaces this line.
        services.AddSingleton<IWorkflowSource, DefaultWorkflowSource>();

        // One instance, because it counts the sleep it has noticed, and a step is measured against
        // the sleep since it began.
        services.AddSingleton<IMachinePower, MachinePower>();

        services.AddSingleton(TimeProvider.System);

        services.AddSingleton<IRunCoordinator, RunCoordinator>();
        services.AddSingleton<ICommand, WhyIsThisRunWaiting>();
        services.AddSingleton<ICommand, HowAreTheRunsGoing>();
        services.AddSingleton<ICommand, HowIsThisRunGoing>();
        services.AddSingleton<ICommand, WhatIsWaitingOnThePerson>();
        services.AddSingleton<ICommand, WhatDidTheReviewersFind>();
        services.AddSingleton<ICommand, WhichFilesDidThisRunChange>();
        services.AddSingleton<ICommand, WhatDidThisStepSay>();
        services.AddSingleton<ICommand, WhatDidTheJudgeReport>();
        services.AddSingleton<ReadableRepositories>();
        services.AddSingleton<ICommand, WhatDoesThisCardSay>();
        services.AddSingleton<ICommand, HowIsTheBoardGoing>();
        services.AddSingleton<ICommand, WhichChatsWereHeld>();
        services.AddSingleton<ICommand, WhatWasSaidInThisChat>();
        services.AddSingleton<HeldResults>();
        services.AddSingleton<ICommand, MoreOfAHeldResult>();
        services.AddSingleton<CommandCatalogue>();

        // The MCP address and the secrets an outside AI application reaches it with (ADR-016 §2).
        // One instance of each, so a secret made on the page is found by the address at once and a
        // withdrawn one stops at once.
        services.AddSingleton<McpCallers>();
        services.AddSingleton<ChatKeys>();
        services.AddSingleton<McpServer>();

        // A chat's live feed and the line its first message starts with. One instance of each,
        // for the same reason as the run event hub: the half writing and every watcher reading
        // have to be looking at the same thing.
        services.AddSingleton<IChatLiveHub, ChatLiveHub>();
        services.AddSingleton<ChatPlaceLine>();
        services.AddSingleton<IChatCoordinator, ChatCoordinator>();

        // Starting the whole tool from one file. Registered here like everything else, but used
        // only when the engine is told it is the one-file start; on an ordinary run nothing below
        // is ever asked for. The page server is a single instance because it owns a live child
        // process, and two owners of one process is two owners of one shutdown.
        services.AddSingleton<IToolchainCheck, ToolchainCheck>();

        // What the page server is saying, held in one place for everything that shows it. One
        // instance for the same reason as the run event hub: the half writing to it and every
        // watcher reading from it have to be looking at the same thing.
        services.AddSingleton<IPageServerOutput, PageServerOutput>();

        // Whether a start of the page server is happening right now. One instance for the same
        // reason as the line above: the half that starts it and the half that is asked about it
        // have to be looking at the same fact, or the answer depends on who was asked.
        services.AddSingleton<PageServerStart>();

        services.AddSingleton<IPageServer, PageServer>();
        services.AddSingleton<IOneFileStart, OneFileStart>();

        return services;
    }
}
