<#
    Five full integration suites at once, once.

    Why. The suite's cost is the git programs its tests start, and one run at a time hides what
    happens when several runs share the machine: a step held open, a port taken twice, a temp
    folder still held. This script starts several normal suites together, each with its own
    results folder, and fails if any run fails or is aborted. It does not set a thread count and
    does not turn off the suite's parallel collections: it is the tool's normal load, several
    times over, not an uncapped one.

    This is card #656's check: one invocation of five runs. The 25-run sample (five invocations
    back to back) is deferred to #722 and is not required here.

    Run it by hand once, from the repository root:
        powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/five-at-once.ps1

    All five runs must pass. A run the blame collector aborts is a failure, not a flake: both
    console streams are checked for "Test Run Aborted" because dotnet can print "Passed!" after
    one. A run that wrote no TRX, a TRX with no tests, a TRX whose outcome is anything other
    than Completed, or a run with no passing test counts as a failure. A results folder is never
    reused: a run folder that already holds files stops the script before any run starts.

    A different number of runs, a folder of your own, or one filtered test while working on
    the script:
        ... -File src/tests/five-at-once.ps1 -Runs 3 -Results C:\Temp\five-at-once
        ... -File src/tests/five-at-once.ps1 -Runs 1 -Filter "FullyQualifiedName~SomeTests"
#>
[CmdletBinding()]
param(
    [ValidateRange(1, 100)]
    [int]$Runs = 5,
    [string]$Results = '',
    [string]$Filter = '',
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'

$tests = $PSScriptRoot
$project = Join-Path $tests 'KnowledgeNetwork.Orchestration.IntegrationTests/KnowledgeNetwork.Orchestration.IntegrationTests.csproj'

if (-not (Test-Path $project)) {
    Write-Host ("No integration project at {0}." -f $project) -ForegroundColor Red
    exit 1
}

if ([string]::IsNullOrWhiteSpace($Results)) {
    $Results = Join-Path $tests ('TestResults/five-at-once-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
}

# A reused results folder can hold an earlier run's TRX, so refuse one rather than read it.
for ($i = 1; $i -le $Runs; $i++) {
    $folder = Join-Path $Results ('run-{0}' -f $i)

    if (Test-Path $folder) {
        $held = Get-ChildItem -Path $folder -Recurse -File -Force -ErrorAction SilentlyContinue | Select-Object -First 1

        if ($held) {
            Write-Host ("Run folder {0} already holds files. Name a new -Results folder." -f $folder) -ForegroundColor Red
            exit 1
        }
    }
}

if (-not $SkipBuild) {
    Write-Host 'Building once. Every run below uses --no-build.'
    & dotnet build $project --nologo -v minimal

    if ($LASTEXITCODE -ne 0) {
        Write-Host 'The build failed, so no run was started.' -ForegroundColor Red
        exit 1
    }
}

$clock = [System.Diagnostics.Stopwatch]::StartNew()
$started = @()
$createdFolders = @()

try {
    for ($i = 1; $i -le $Runs; $i++) {
        $folder = Join-Path $Results ('run-{0}' -f $i)
        [System.IO.Directory]::CreateDirectory($folder) | Out-Null
        $createdFolders += $folder

        Write-Host ('Starting run {0} of {1}.' -f $i, $Runs)

        $arguments = @(
            'test', $project, '--no-build', '--nologo',
            '--results-directory', $folder,
            '--logger', 'trx')

        if (-not [string]::IsNullOrWhiteSpace($Filter)) {
            $arguments += @('--filter', $Filter)
        }

        $info = [System.Diagnostics.ProcessStartInfo]::new()
        $info.FileName = 'dotnet'
        $info.Arguments = ($arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true

        $process = [System.Diagnostics.Process]::new()
        $process.StartInfo = $info
        [void]$process.Start()

        # Add the run before starting the pipes, so a failed read still leaves a process to kill.
        $run = [pscustomobject]@{
            Process = $process
            Folder = $folder
            Output = $null
            Error = $null
        }
        $started += $run
        $run.Output = $process.StandardOutput.ReadToEndAsync()
        $run.Error = $process.StandardError.ReadToEndAsync()
    }
}
catch {
    # A half-started batch must not leave its earlier test hosts running. Kill the tree, not
    # just dotnet: the test host is a child, and it can hold the pipes open.
    foreach ($run in $started) {
        try {
            if (-not $run.Process.HasExited) {
                # Windows PowerShell 5.1 has no tree kill on Process, so taskkill does the tree.
                # A taskkill that fails returns a non-zero code rather than throwing, so check the
                # process again and fall back to Kill.
                try {
                    & taskkill.exe /PID $run.Process.Id /T /F 2>$null | Out-Null
                }
                catch {
                }

                if (-not $run.Process.HasExited) {
                    try {
                        $run.Process.Kill()
                    }
                    catch {
                    }
                }
            }

            [void]$run.Process.WaitForExit(10000)
        }
        catch {
        }

        # Bound the reads too: a test host that survived the kill must not hang the cleanup.
        try {
            if ($run.Output -and $run.Output.Wait(10000)) {
                [void]$run.Output.Result
            }

            if ($run.Error -and $run.Error.Wait(10000)) {
                [void]$run.Error.Result
            }
        }
        catch {
        }
    }

    # Remove only the empty run folders under this batch's results path. A folder holding a log
    # or TRX is evidence, so it stays.
    foreach ($folder in $createdFolders) {
        try {
            if (Test-Path $folder) {
                $held = Get-ChildItem -Path $folder -Recurse -File -Force -ErrorAction SilentlyContinue | Select-Object -First 1

                if (-not $held) {
                    Remove-Item -Path $folder -Recurse -Force -ErrorAction SilentlyContinue
                }
            }
        }
        catch {
        }
    }

    throw
}

foreach ($run in $started) {
    $run.Process.WaitForExit()
    [System.IO.File]::WriteAllText((Join-Path $run.Folder 'console.log'), $run.Output.Result)
    [System.IO.File]::WriteAllText((Join-Path $run.Folder 'console.err.log'), $run.Error.Result)
}

$clock.Stop()
$failed = 0

for ($i = 0; $i -lt $started.Count; $i++) {
    $run = $started[$i]
    $process = $run.Process
    $folder = $run.Folder
    $console = Join-Path $folder 'console.log'
    $trx = Get-ChildItem -Path $folder -Filter '*.trx' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1

    $errors = Join-Path $folder 'console.err.log'
    $aborted =
        ((Test-Path $console) -and [bool](Select-String -Path $console -Pattern 'Test Run Aborted' -Quiet)) -or
        ((Test-Path $errors) -and [bool](Select-String -Path $errors -Pattern 'Test Run Aborted' -Quiet))
    $outcome = 'none'
    $total = 0
    $passed = 0
    $notPassed = 0

    if ($trx) {
        [xml]$result = Get-Content $trx.FullName
        $outcome = [string]$result.TestRun.ResultSummary.Outcome
        $counters = $result.TestRun.ResultSummary.Counters
        $total = [int]$counters.Total
        $passed = [int]$counters.Passed
        $notPassed =
            [int]$counters.Failed + [int]$counters.Error +
            [int]$counters.Timeout + [int]$counters.Aborted +
            [int]$counters.Inconclusive + [int]$counters.PassedButRunAborted +
            [int]$counters.NotRunnable
    }

    $failedRun =
        $aborted -or -not $trx -or $outcome -ne 'Completed' -or
        $total -le 0 -or $passed -le 0 -or $notPassed -gt 0 -or $process.ExitCode -ne 0

    if ($failedRun) {
        $failed++
    }

    $state = if ($aborted) { 'aborted' } elseif ($failedRun) { 'failed' } else { 'passed' }
    $trxPath = if ($trx) { $trx.FullName } else { 'none' }

    Write-Host ('Run {0}: {1} (exit {2}, outcome {3}, tests {4}, passed {5}); results {6}' -f ($i + 1), $state, $process.ExitCode, $outcome, $total, $passed, $trxPath)
}

Write-Host ('{0} runs in {1:N1} s; {2} failed. Results are under {3}.' -f $Runs, $clock.Elapsed.TotalSeconds, $failed, $Results)

if ($failed -gt 0) {
    Write-Host 'A run that fails, is aborted, wrote no results, or passed no test is a failure. Read its console log before the next invocation.' -ForegroundColor Red
    exit 1
}

exit 0
