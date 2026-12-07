<#
    Full integration suites, run a capped number at a time.

    Why. The suite's cost is the git programs its tests start, and one run at a time hides what
    happens when several runs share the machine: a step held open, a port taken twice, a temp
    folder still held. This script starts several normal suites, each with its own results folder,
    and fails if any run fails or is aborted. It does not set a thread count and does not turn off
    the suite's parallel collections: it is the tool's normal load, several times over.

    Several suites are started at once, capped, with each run given a port block of its own and a
    temp root of its own, so no two runs share either. The suite holds up its end: LocalAddresses
    claims its block with an exclusive file under %TEMP%\kn-tests-port-blocks, and TempFolder makes
    its folders under KN_TEST_TEMP_ROOT. A collision is named, not retried.

    Why the cap. Five suites at once was measured on 2026-10-27 and 2026-10-28. The 2026-10-27
    five-at-once run passed all five, but slowly: 1,672 s, against 125 s for the same code on a
    quiet machine (below). The 25-run sample taken on 2026-10-28 failed in every batch:
    RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt hit the suite's
    two-minute wait in all 25 runs, and
    RetryAsync_RetryCommitFails_PutsTheFilesBackAndRetriesCleanlyNextTime in 3 of 25. Two at once
    was measured the same day and was still not reliable: three of five runs passed, and the same
    test failed in the other two at the two-minute wait while the run sat at Decide (Waiting) on a
    locked-file pause. A pause the run was already waiting at carried no start time for the test to
    see; that is its own bug, fixed in #738.

    Those timings came from a machine that was doing other work, and cannot be compared with one
    that is quiet. The same code was run again on 2026-10-29 with nothing else running: five suites
    at once passed in 125 s where the 2026-10-27 result said 1,672 s, and one suite alone passed in
    42 s where the record said 395 s per run. The three runs of that code kept from the same
    evening differ by 4.6 times in total test time. So the old numbers measure the load, not the
    suite: a test that starts git programs and touches files waited minutes for each, while the
    ordinary tests were no slower than today.

    This is card #656's check: one invocation of five runs. The 25-run sample is five invocations
    back to back, each with a fresh -Results folder. It was taken on 2026-10-29 at commit e2f6e39a,
    on a machine that was idle when it started (5.5% average over five readings): 25 runs, every
    one passed - 965 tests and 955 passed in each, 0 failed. The invocations took 166.9, 165.8,
    175.3, 178.0 and 180.7 s; the 38% CPU average measured while they ran is the five suites' own
    load. The numbers above come from the script's console output; the results themselves were not
    kept. The check therefore runs five at once (-AtOnce, default 5); ten is the most -Runs takes,
    because each run is handed its own block and there are ten.

    Run this on an otherwise idle machine. On a busy one, a failure may be the machine rather than
    the change: re-run on an idle one before treating it as the change. The 1,672 s run above
    passed but was slow, and the sample that failed was taken on a busy machine too. The code
    behind that slow run passed here in 125 s.

    Run it by hand once, from the repository root:
        powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/five-at-once.ps1

    All five runs must pass. A run the blame collector aborts is a failure, not a flake: both
    console streams are checked for "Test Run Aborted" because dotnet can print "Passed!" after
    one. A run that wrote no TRX, a TRX with no tests, a TRX whose outcome is anything other
    than Completed, or a run with no passing test counts as a failure. A results folder is never
    reused: a run folder that already holds files stops the script before any run starts.

    A failure whose message starts "Test resource collision:" is a finding, not a flake: the
    script prints the named resource and says not to retry it. That path was checked on 2026-10-28
    by holding all ten block files and running one filtered suite through this script, which
    printed "Run 1: collision (no free port block in 20000-20099 ...)" and exited 1. A run temp
    root that holds files after its run is named as a leftover and kept, not deleted.

    A different number of runs, a different cap, a folder of your own, or one filtered test while
    working on the script:
        ... -File src/tests/five-at-once.ps1 -Runs 3 -AtOnce 3 -Results C:\Temp\five-at-once
        ... -File src/tests/five-at-once.ps1 -Runs 1 -Filter "FullyQualifiedName~SomeTests"
#>
[CmdletBinding()]
param(
    [ValidateRange(1, 10)]
    [int]$Runs = 5,

    # Five is the measured cap (the 25-run sample of 2026-10-29). More runs at once are allowed as
    # an experiment and are not the check.
    [ValidateRange(1, 10)]
    [int]$AtOnce = 5,
    [string]$Results = '',
    [string]$Filter = '',
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'

$tests = $PSScriptRoot
$project = Join-Path $tests 'KnowledgeNetworkCode.Orchestration.IntegrationTests/KnowledgeNetworkCode.Orchestration.IntegrationTests.csproj'

# The suite's port pool, which LocalAddresses.cs counts from the same first port in blocks of ten.
$FirstPort = 20000
$BlockSize = 10

if ($AtOnce -gt $Runs) {
    $AtOnce = $Runs
}

if (-not (Test-Path $project)) {
    Write-Host ("No integration project at {0}." -f $project) -ForegroundColor Red
    exit 1
}

if ([string]::IsNullOrWhiteSpace($Results)) {
    $Results = Join-Path $tests ('TestResults/five-at-once-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
}

# A short id, not a full GUID: these paths sit close to Windows' 260-character limit already.
$batch = Join-Path (
    Join-Path ([System.IO.Path]::GetTempPath()) 'kn-tests'
) ('five-at-once-' + [guid]::NewGuid().ToString('N').Substring(0, 8))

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
$pending = @()

# The runs not started yet, so a wave can hold the rest back while the cap is reached.
for ($i = 1; $i -le $Runs; $i++) {
    $folder = Join-Path $Results ('run-{0}' -f $i)
    [System.IO.Directory]::CreateDirectory($folder) | Out-Null
    $createdFolders += $folder

    $block = $i - 1

    $pending += [pscustomobject]@{
        Number = $i
        Folder = $folder
        Block = $block
        BlockRange = '{0}-{1}' -f ($FirstPort + ($block * $BlockSize)), ($FirstPort + (($block + 1) * $BlockSize) - 1)
        Temp = Join-Path $batch ('run-{0}' -f $i)
    }
}

try {
    $next = 0
    $running = @()

    while ($next -lt $pending.Count -or $running.Count -gt 0) {
        # Keep the machine's load at the cap while the rest wait their turn.
        while ($running.Count -lt $AtOnce -and $next -lt $pending.Count) {
            $spec = $pending[$next]
            $next++

            Write-Host ('Starting run {0} of {1} (preferred port block {2}, temp {3}).' -f $spec.Number, $Runs, $spec.BlockRange, $spec.Temp)

            $arguments = @(
                'test', $project, '--no-build', '--nologo',
                '--results-directory', $spec.Folder,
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
            $info.EnvironmentVariables['KN_TEST_PORT_BLOCK'] = [string]$spec.Block
            $info.EnvironmentVariables['KN_TEST_TEMP_ROOT'] = $spec.Temp

            $process = [System.Diagnostics.Process]::new()
            $process.StartInfo = $info
            [void]$process.Start()

            # Add the run before starting the pipes, so a failed read still leaves a process to kill.
            $run = [pscustomobject]@{
                Process = $process
                Folder = $spec.Folder
                Temp = $spec.Temp
                BlockRange = $spec.BlockRange
                Started = Get-Date
                Elapsed = $null
                Output = $null
                Error = $null
            }
            $started += $run
            $running += $run
            $run.Output = $process.StandardOutput.ReadToEndAsync()
            $run.Error = $process.StandardError.ReadToEndAsync()
        }

        # A poll is the only wait PowerShell 5.1 gives across several processes at once, and the run
        # that ends frees the next place and records its own elapsed time.
        $done = $null

        while ($null -eq $done -and $running.Count -gt 0) {
            foreach ($run in $running) {
                if ($run.Process.HasExited) {
                    $done = $run
                    break
                }
            }

            if ($null -eq $done) {
                Start-Sleep -Milliseconds 250
            }
        }

        if ($null -ne $done) {
            [void]$done.Process.WaitForExit()
            $done.Elapsed = (Get-Date) - $done.Started
            # By object, not by process id: Windows can reuse the id of a run that has just ended,
            # and that would drop a live run from the wave and start one suite too many.
            $running = @($running | Where-Object { -not [object]::ReferenceEquals($_, $done) })
        }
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
    [void]$run.Process.WaitForExit()
    [System.IO.File]::WriteAllText((Join-Path $run.Folder 'console.log'), $run.Output.Result)
    [System.IO.File]::WriteAllText((Join-Path $run.Folder 'console.err.log'), $run.Error.Result)
}

# A root that still holds files is evidence of a test that did not clean up, so it is named and
# left for a person rather than deleted.
foreach ($run in $started) {
    if (-not (Test-Path $run.Temp)) {
        continue
    }

    $held = Get-ChildItem -Path $run.Temp -Recurse -File -Force -ErrorAction SilentlyContinue | Select-Object -First 1

    if ($held) {
        Write-Host ('Run temp root left behind: {0}' -f $run.Temp) -ForegroundColor Yellow
    }
    else {
        Remove-Item -Path $run.Temp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if (Test-Path $batch) {
    $held = Get-ChildItem -Path $batch -Recurse -File -Force -ErrorAction SilentlyContinue | Select-Object -First 1

    if ($held) {
        Write-Host ('Batch temp root left behind: {0}' -f $batch) -ForegroundColor Yellow
    }
    else {
        Remove-Item -Path $batch -Recurse -Force -ErrorAction SilentlyContinue
    }
}

$clock.Stop()
$failed = 0

for ($i = 0; $i -lt $started.Count; $i++) {
    $run = $started[$i]
    $process = $run.Process
    $folder = $run.Folder
    $console = Join-Path $folder 'console.log'
    $errors = Join-Path $folder 'console.err.log'
    $trx = Get-ChildItem -Path $folder -Filter '*.trx' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1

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

    # A collision names a shared resource, so it is a finding even if the run would otherwise pass.
    $evidence = @()
    if (Test-Path $console) { $evidence += Get-Content -Path $console -Raw }
    if (Test-Path $errors) { $evidence += Get-Content -Path $errors -Raw }
    if ($trx) { $evidence += Get-Content -Path $trx.FullName -Raw }

    $collision = $null
    $found = [regex]::Match(($evidence -join "`n"), 'Test resource collision:[^<\r\n]*')

    if ($found.Success) {
        $collision = $found.Value.Substring('Test resource collision:'.Length).Trim()
    }

    $failedRun =
        ($null -ne $collision) -or $aborted -or -not $trx -or $outcome -ne 'Completed' -or
        $total -le 0 -or $passed -le 0 -or $notPassed -gt 0 -or $process.ExitCode -ne 0

    if ($failedRun) {
        $failed++
    }

    $state = if ($aborted) { 'aborted' } elseif ($failedRun) { 'failed' } else { 'passed' }
    $trxPath = if ($trx) { $trx.FullName } else { 'none' }

    Write-Host ('Run {0}: {1} (exit {2}, outcome {3}, tests {4}, passed {5}, {6:N1} s; preferred port block {7}, temp {8})' -f ($i + 1), $state, $process.ExitCode, $outcome, $total, $passed, $run.Elapsed.TotalSeconds, $run.BlockRange, $run.Temp)

    if ($collision) {
        Write-Host ('Run {0}: collision ({1})' -f ($i + 1), $collision) -ForegroundColor Red
        Write-Host '  A shared resource was not available. This is a finding, not a flake: do not retry; read the line above for the resource and where its claim lives.' -ForegroundColor Red
    }

    Write-Host ('  results {0}' -f $trxPath)
}

Write-Host ('{0} runs, at most {1} at once, in {2:N1} s on {3} logical processors; {4} failed. Results are under {5}.' -f $Runs, $AtOnce, $clock.Elapsed.TotalSeconds, [Environment]::ProcessorCount, $failed, $Results)

if ($failed -gt 0) {
    Write-Host 'A run that fails, is aborted, wrote no results, or passed no test is a failure. Read its console log before the next invocation. A collision is a finding: do not retry it.' -ForegroundColor Red
    exit 1
}

exit 0
