using System.Text.Json.Serialization;
using KnowledgeNetworkCode.Api;
using KnowledgeNetworkCode.Orchestration;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Logging;

// The second terminal pane, and the whole of it: this program told to show what the page server is
// saying, rather than to be the engine. It connects to the engine the other pane is running and
// prints what arrives, for as long as the pane is open.
//
// Answered here, before anything else exists, because none of the rest applies — no web host, no
// settings, no board. It is this program rather than a shell command so that the pane's text
// encoding, its waiting for an engine that is still starting, and its wording are all decided in
// code instead of being escaped through a batch file, and so that the launcher depends on no
// utility a machine might not have.
if (args.Contains(PageServerWatch.Switch))
{
    try
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
    }
    catch (IOException)
    {
        // No console to configure, which happens when this is being captured rather than watched.
    }

    // Said before connecting, so it sits above everything the page server goes on to say. The
    // divider is the terminal's, not this tool's, so the pane is where it belongs — not in the
    // engine's stream, which a desktop shell will one day read instead.
    PageServerWatch.WriteResizeHint(Console.Out);

    using var closing = new CancellationTokenSource();

    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        closing.Cancel();
    };

    return await PageServerWatch.FollowAsync(
        Console.Out,
        PageServerWatch.EngineAddressFrom(args),
        closing.Token);
}

// Set by the file you double-click, and by nothing else. Without it this is the plain engine it
// has always been: an engine that insisted on checking a machine and opening a browser could not
// be run by a test, by a script, or by anybody debugging only this half.
//
// Both switches are removed before the host reads the arguments. The host rejects a switch it does
// not recognise rather than ignoring it, so passing these through would fail the start.
var launching = args.Contains("--launch") || Environment.GetEnvironmentVariable("KN_LAUNCH") == "1";

// Asked for when this runs in a terminal pane of its own. A pane closes the instant its program
// ends, so without this a start that fails in two seconds would flash past unread — which is the
// one case where the message mattered most.
var pauseOnExit = args.Contains("--pause-on-exit");

// Given by a script or a test that cannot answer a question, so a runs database this version will
// not read is wiped without asking.
var assumeYes = args.Contains("--yes");

var hostArgs = args.Where(a => a is not ("--launch" or "--pause-on-exit" or "--yes")).ToArray();

ConsoleTee? kept = null;
string? keptFailure = null;

if (launching)
{
    // Said explicitly because the console's default code page renders ordinary punctuation as
    // rubbish, and this path is almost entirely prose meant to be read.
    try
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
    }
    catch (IOException)
    {
        // No console to configure, which happens when the output is being captured. Not a reason
        // to refuse to start.
    }
}

var builder = WebApplication.CreateBuilder(hostArgs);

// Everything this copy keeps, read once and before the settings files are layered in: those files
// live inside the folders, so they cannot say where the folders are (#538).
var dataFolder = DataFolder.Resolve(builder.Configuration[DataFolder.PathKey]);
var userFolder = UserFolder.Resolve(builder.Configuration[UserFolder.PathKey]);

// Read before the user and computer files are layered over it, so a Board in either has no effect.
var shippedBoard = builder.Configuration.GetSection(BoardOptions.SectionName).Get<BoardOptions>()
    ?? new BoardOptions();

if (launching)
{
    // Started before the host is built, deliberately. The console logger takes hold of the output
    // stream when it is constructed, so anything installed after it would miss every log line.
    kept = ConsoleTee.Start(LogFiles.Engine(dataFolder), out keptFailure);

    // One line per entry with a clock on it, rather than the framework's two. This window is now
    // shared with a second pane and is narrower for it, and a log you scroll twice as far through
    // is a log you stop reading.
    builder.Logging.ClearProviders();
    builder.Logging.AddSimpleConsole(options =>
    {
        options.SingleLine = true;
        options.TimestampFormat = "HH:mm:ss ";
    });

    // The framework's own four startup lines are dropped on this path only. They say the same
    // things the summary below says, less clearly, in the one mode where somebody is actually
    // reading the window.
    builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Warning);

    // And its report of a failed start, which is a forty-line stack trace about a socket. The one
    // cause that actually happens — the tool already running — is caught below and said in a
    // sentence. Anything else still surfaces, because it is not caught and the runtime prints it.
    builder.Logging.AddFilter("Microsoft.Extensions.Hosting.Internal.Host", LogLevel.None);
}

// The old settings file is moved once, before the files below are added, so the first start that
// reads the new files already finds them. Writing the computer file marks the move done, and a
// move that cannot be written is tried again at the next start rather than stopping this one.
try
{
    FirstStartMove.RunOnce(dataFolder, userFolder);
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    Console.Out.WriteLine(
        $"The old settings file could not be moved into {userFolder.Path}, so this start does not use "
        + $"its values. It will be tried again at the next start. {ex.Message}");
}

// The folder is made before its files are watched. A watched file whose folder is missing is
// watched from the nearest folder that exists, the whole home folder for ~/.kncode/, and stays so.
// An empty folder does not mark the move done: only the computer file does.
try
{
    Directory.CreateDirectory(userFolder.Path);
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    Console.Out.WriteLine($"{userFolder.Path} could not be made, so its files are not read. {ex.Message}");
}

// The person's settings, then this computer's, layered over the ones that ship with the tool.
// Added last so they win, and in this order so the computer file does. Optional, because a fresh
// install has neither, and watched, so saving one takes effect immediately.
builder.Configuration.AddJsonFile(
    userFolder.SettingsFile,
    optional: true,
    reloadOnChange: true);

builder.Configuration.AddJsonFile(
    userFolder.ComputerFile,
    optional: true,
    reloadOnChange: true);

builder.Services.AddControllers().AddJsonOptions(options =>
    // A run's steps and their states go over the wire as words rather than numbers. The browser
    // renders them directly, and "Succeeded" survives a change to the enum's order where 2 does not.
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddOrchestration(builder.Configuration, dataFolder, userFolder, shippedBoard);

if (launching)
{
    // Set by the launcher only on the machine that has no Windows Terminal, and so no second pane
    // following the page server's log. Applied after the module's own registration so it wins.
    var echoPageServer = Environment.GetEnvironmentVariable("KN_ECHO_PAGE_SERVER") == "1";
    builder.Services.Configure<StartupOptions>(options => options.EchoPageServer = echoPageServer);
}

// The Vite dev server runs on its own origin, so the board page can only call this API in
// development if that origin is allowed explicitly.
var devOrigins = builder.Configuration.GetSection("Frontend:DevOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddPolicy(
    "frontend",
    policy => policy.WithOrigins(devOrigins).AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Before every other middleware, so no address the tool answers can be reached without this check.
app.UseMiddleware<StrayRequestGuard>();

var exitCode = 0;
var failedWhileOpening = false;

// Refused rather than ignored; DataFolder.RetiredKeys says why.
var retiredKeys = DataFolder.RetiredKeysSetIn(builder.Configuration);

// One copy at a time, settled before the clean-up below: it interrupts the previous start's runs,
// which is only right when no other copy is still running them.
using var instanceLock = retiredKeys.Count == 0 ? InstanceLock.TryAcquire(dataFolder) : null;

if (retiredKeys.Count > 0)
{
    Console.Out.WriteLine(dataFolder.RetiredKeysRefusal(retiredKeys));

    exitCode = 1;
}
else if (instanceLock is null)
{
    // Said to the window rather than stopping quietly, because the person who started this copy
    // has a board already open somewhere and needs pointing at it.
    var holder = InstanceLock.HolderOf(dataFolder);

    Console.Out.WriteLine(holder is null
        ? "Another copy of this tool is already running on this machine, so this one did not start."
        : $"Another copy of this tool is already running on this machine (process {holder}), so this one did not start.");
    Console.Out.WriteLine("Close that copy first — or, to reach it, open the board it is already serving.");

    exitCode = 1;
}
else
{
    // Each project's personal settings file is kept out of git, and a same-board clash is said to
    // the window as well as on the settings page.
    var listed = app.Services.GetRequiredService<IListedProjects>();
    var exclusion = app.Services.GetRequiredService<PersonalFileExclusion>();

    foreach (var project in listed.All)
    {
        await exclusion.EnsureAsync(project.Path);
    }

    try
    {
        app.Services.GetRequiredService<HowARunGoesMove>().RunOnce();
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        // A checkout or settings file the tool cannot write to must not stop the tool starting; the
        // values stay in the user file and the move is tried again at the next start.
        app.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger("HowARunGoesMove")
            .LogWarning(ex, "Today's run values could not be moved out of the user file; they stay there for the next start.");
    }

    try
    {
        await app.Services.GetRequiredService<OverridesToProfileMove>().RunOnceAsync();
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SettingsWriteException)
    {
        app.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger("OverridesToProfileMove")
            .LogWarning(ex, "The overrides in the projects' personal files could not be moved into run profiles; they stay there for the next start.");
    }

    foreach (var project in listed.All.Where(project => project.Clash is not null))
    {
        Console.Out.WriteLine(project.Clash);
    }

    // The cards a start's interrupted-run sweep may move must use today's mapping, so the reads
    // are waited on here rather than left to the first board refresh. Ten seconds is all the start
    // gives them: one still under way finishes in the background.
    var startupSettings = app.Services.GetRequiredService<ISettingsStore>().Read();
    var startupReads = listed.ReadAsync(
        startupSettings.Computer.HomeRepositories,
        startupSettings.Computer.PickedBranches,
        onlyMissing: false);

    await Task.WhenAny(startupReads, Task.Delay(TimeSpan.FromSeconds(10)));

    // Ends any run a previous start left mid-step: its agent is gone, so it is interrupted where it
    // stood rather than shown as working forever. Called here, not from a constructor, so it happens
    // once as the tool is actually starting rather than whenever something first asks for the
    // coordinator — and so it runs on both an ordinary start and the one-file start.
    try
    {
        // Before the startup visit, which ends interrupted runs and sweeps: every later act on a
        // run trusts the working copy its row names, and this copy's lock speaks only for its own.
        var elsewhere = dataFolder.RunFoldersElsewhere(app.Services.GetRequiredService<IRunStore>().Directories());

        if (elsewhere.Count > 0)
        {
            Console.Out.WriteLine(dataFolder.RunFoldersElsewhereRefusal(elsewhere));

            exitCode = 1;
        }
        else
        {
            await app.Services.GetRequiredService<IRunCoordinator>().EndInterruptedRunsAsync();

            // Not awaited: a slow or offline GitHub must not hold the start. Each pass logs its own
            // fault, so one failing never skips the other.
            _ = StartupPassesAsync(app.Services);
        }
    }
    catch (RunsDatabaseRefusedException ex) when (ex.Problem is RunsDatabaseProblem.Older or RunsDatabaseProblem.Newer)
    {
        // The store opens with the coordinator, so a database this version will not read surfaces
        // here. A layout mismatch is the one refusal the start can undo itself: it explains, asks,
        // and on a yes releases every run's working copy and deletes the database, then carries on.
        // The lock stays held throughout: the wipe leaves the lock file alone, so there is never a
        // moment when no copy is marked as running and a second start could slip in.
        var dialogue = new RunsDatabaseWipeDialogue(
            app.Services.GetRequiredService<IRunsDatabaseWipe>(),
            Console.Out,
            Console.In.ReadLine);

        var outcome = await dialogue.RunAsync(
            ex,
            canAsk: launching,
            assumeYes,
            startAgain: () => app.Services.GetRequiredService<IRunCoordinator>().EndInterruptedRunsAsync());

        if (outcome != RunsDatabaseWipeOutcome.Wiped)
        {
            exitCode = 1;
        }
    }
    catch (RunsDatabaseRefusedException ex)
    {
        // A restored dump is not this tool's file and is never wiped for the person.
        Console.Out.WriteLine(ex.Message);

        exitCode = 1;
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("frontend");

// Only where there is a secure address to redirect to. Locally there is not, and the rule then
// complains once per request about a redirect it cannot work out — noise on every click, in front
// of the one person who would read it.
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.MapControllers();

// Its own registration, not the launching one below, so the button address is set on every start
// — a plain `dotnet run`, which never runs the block below, included. Without it every Review would
// fail for want of an address to hand the agent (ADR-010).
app.Lifetime.ApplicationStarted.Register(() =>
{
    var addresses = app.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()?.Addresses ?? [];

    app.Services.GetRequiredService<ButtonServer>().EngineAddress = ButtonServer.EngineAddressFrom(addresses);
});

if (launching && instanceLock is not null && exitCode == 0)
{
    var start = app.Services.GetRequiredService<IOneFileStart>();

    if (keptFailure is not null)
    {
        // Said rather than swallowed. Everything still works; what is lost is the ability to read
        // any of this back tomorrow, and discovering that tomorrow is too late to do anything.
        Console.Out.WriteLine($"Note: this window is not being kept to a file ({keptFailure}).");
    }

    // Before anything starts listening, so a machine missing a prerequisite is told in words and
    // left exactly as it was, rather than half-started.
    if (!await start.CheckPrerequisitesAsync(Console.Out))
    {
        exitCode = 1;
    }
    else
    {
        // The rest waits until the engine is genuinely answering, because the page is served by
        // the other half and that half immediately forwards to this one.
        app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
        {
            var addresses = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()?.Addresses ?? [];

            var opened = await start.OpenTheBoardAsync(
                Console.Out,
                [.. addresses],
                app.Lifetime.ApplicationStopping);

            if (!opened)
            {
                // Half a tool is not worth leaving running. It has already said why.
                failedWhileOpening = true;
                app.Lifetime.StopApplication();
            }
        }));
    }
}

if (exitCode == 0)
{
    try
    {
        app.Run();
    }
    catch (IOException ex) when (launching)
    {
        Console.Out.WriteLine();
        Console.Out.WriteLine($"The engine could not claim its address. {ex.Message}");
        Console.Out.WriteLine(
            "Something else is already using it — most often a copy of this tool still running " +
            "from an earlier start. Close it, or stop it in Task Manager, and try again.");
        Console.Out.WriteLine();
        exitCode = 1;
    }
}

if (failedWhileOpening)
{
    exitCode = 1;
}

if (launching)
{
    if (pauseOnExit && exitCode != 0)
    {
        // Let go first, so starting again while this pane waits is not refused as a second copy.
        instanceLock?.Dispose();
        HoldTheWindowOpen();
    }

    kept?.Dispose();
}

return exitCode;

/// <summary>The startup passes that may talk to GitHub, each failing on its own.</summary>
static async Task StartupPassesAsync(IServiceProvider services)
{
    var coordinator = services.GetRequiredService<IRunCoordinator>();
    var loggerFactory = services.GetRequiredService<ILoggerFactory>();

    try
    {
        await coordinator.LetGoOfMergedAndClosedAsync();
    }
    catch (Exception ex)
    {
        loggerFactory.CreateLogger("LetGoOfMergedAndClosedRuns").LogWarning(
            ex, "Could not let go of runs whose pull request ended outside the tool.");
    }

    try
    {
        await coordinator.ReleaseExpiredRunsAsync();
    }
    catch (Exception ex)
    {
        loggerFactory.CreateLogger("ReleaseExpiredRuns").LogWarning(
            ex, "Could not release the working copies of runs that ended long ago.");
    }
}

/// <summary>Keeps a failed start on screen in a pane that would otherwise close instantly.</summary>
static void HoldTheWindowOpen()
{
    Console.Out.WriteLine("Press any key to close this pane.");

    try
    {
        Console.ReadKey(intercept: true);
    }
    catch (InvalidOperationException)
    {
        // No keyboard attached to this console, which happens when the output is being captured.
        // Reading a line still works there, and waiting forever would be worse than not waiting.
        Console.In.ReadLine();
    }
}
