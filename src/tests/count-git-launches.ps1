<#
    Counting the git programs the integration tests start, per test and per class.

    Why this is not a stopwatch. A test's cost is the work it does, and that work is the
    programs it starts. Seconds taken while another run shares the machine have been six
    to nineteen times what they are on a quiet one, so they cannot rank classes or show a
    before and after. The count of git programs can: it is the same on a busy machine as
    on a quiet one.

    Why git counts itself. One git call is often more than one program. A commit starts a
    second git program to see whether it should tidy up, and on Windows the named git is
    a small launcher that starts the real one. A counter inside the process runner would
    see the call, not the programs; a count made by git misses the launcher, which is not
    git. GIT_TRACE2_EVENT makes git write one file per program it starts, including the
    second kind, so that is what is counted here. The first record in each file names the
    program's session id, and the wrapper makes that id start with the test's token. The
    launcher is deliberately not counted.

    Why the wrapper. GIT_TRACE2_EVENT is one variable for the whole test process, and
    classes run side by side. The counting process runner adds GIT_TRACE2_PARENT_SID to
    each git call, so the trace file says which test started the program. A git program
    with no such mark is reported as unattributed, which is how a missed start shows.

    What the "other" column counts. Only calls handed to the git runner's process runner
    are seen, so a program a test starts through its own ProcessRunner does not appear.
    The column is that narrower count, not every program the suite starts.

    Why the machine must be quiet. Launch counts do not depend on it; seconds do. The
    seconds in the table are still read, so a busy machine makes them meaningless. The
    script refuses to start unless the average of five CPU readings is 10% or less.
    -NotQuiet goes ahead and stamps the result "not quiet".

    Run it by hand:
        powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1

    One class, before and after:
        powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 `
            -Filter "FullyQualifiedName~SomeTests.SomeTest"

    Write a count to a file (always a new one: a measured file is never written over):
        powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 `
            -Csv src/tests/launch-after-649.csv

    That also writes a per-test table beside it, at <Csv>.tests.csv. Name it yourself with
    -PerTest:
        powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 `
            -Csv src/tests/launch-after-649.csv `
            -PerTest src/tests/launch-after-649.by-test.csv

    The table holds one row per test method that ran: the launches it started and the count of
    each git verb. The verb comes from git's own trace, so a second program git starts for
    itself appears under its own verb (a commit, then the tidy-up check). A theory's cases fold
    into the method that runs them, because the call record names only the method. A test that
    ran and started no git keeps its row with a zero, which is how a move off real git is shown
    to have worked; a skipped test has no row, because it did not run.

    Compare a run with a baseline:
        powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 `
            -Against src/tests/launch-baseline.csv

    Check every test against its allowance:
        powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 `
            -Check src/tests/test-launch-exceptions.csv

    A test not in that file may start 20 git programs. Its rows name a test, the allowance it
    was given, why it still needs real git and the floor its subject needs. -Check fails the
    run when a test is over its allowance, and reports a test that is below its floor without
    failing: that is an improvement, and the floor is lowered in the same pull request. With
    -Check, -Update lowers a row's allowance and floor to the counted launches and prints each
    number it changed; it never raises one, adds a row or removes one. A listed test that did
    not run is reported, not failed, so a filtered run judges only what it chose.

    -Keep leaves the counted run's folder in %TEMP% for looking at. The script deletes
    only its own folder, named count-git-launches-<guid>; it never lists, reads or
    deletes any kn-* folder, which the live tool and the tests both make.

    Windows PowerShell 5.1 is the version every Windows has, so this is written for it
    rather than PowerShell 7, which is optional. That is also why the file is plain
    ASCII: 5.1 reads a script with no byte-order mark as ANSI, and anything fancier
    than ASCII would come out as rubbish in the very window meant to explain itself.
#>

[CmdletBinding()]
param(
    [string]$Filter = '',
    [string]$Csv = '',
    [string]$Against = '',
    [string]$Check = '',
    [string]$PerTest = '',
    [switch]$Update,
    [switch]$NotQuiet,
    [switch]$Keep
)

$ErrorActionPreference = 'Stop'
$invariant = [System.Globalization.CultureInfo]::InvariantCulture
$filterApplied = -not [string]::IsNullOrWhiteSpace($Filter)
$defaultAllowance = 20

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if ([string]::IsNullOrEmpty($repoRoot)) {
    $repoRoot = (Get-Location).Path
}

$project = Join-Path $PSScriptRoot 'KnowledgeNetworkCode.Orchestration.IntegrationTests\KnowledgeNetworkCode.Orchestration.IntegrationTests.csproj'

function Format-Number([double]$value, [int]$digits) {
    return $value.ToString('F' + $digits, $invariant)
}

function Get-GitVerb($argv) {
    # A program started by its dashed name carries its verb there, not in the first argument:
    # git clone starts git-upload-pack.exe <path>. A commit starts a second program to see
    # whether it should tidy up, and that program has its own verb.
    $arguments = @($argv)

    if ($arguments.Count -lt 1) {
        return '(unknown)'
    }

    $program = [System.IO.Path]::GetFileName([string]$arguments[0]) -replace '\.exe$', ''

    if ($program -match '^git-(.+)$') {
        return $Matches[1]
    }

    if ($arguments.Count -lt 2) {
        return '(unknown)'
    }

    $i = 1

    while ($i -lt $arguments.Count) {
        $argument = [string]$arguments[$i]

        if (($argument -eq '-C') -or
            ($argument -eq '-c') -or
            ($argument -eq '--git-dir') -or
            ($argument -eq '--work-tree') -or
            ($argument -eq '--namespace')) {
            $i = $i + 2
            continue
        }

        if ($argument.StartsWith('--git-dir=') -or
            $argument.StartsWith('--work-tree=') -or
            $argument.StartsWith('--namespace=')) {
            $i = $i + 1
            continue
        }

        if ($argument.StartsWith('-')) {
            $i = $i + 1
            continue
        }

        if ($argument.Contains('\') -or $argument.Contains('/')) {
            return '(unknown)'
        }

        return $argument
    }

    return '(unknown)'
}

function Format-Verbs($counts) {
    if ($counts.Count -eq 0) {
        return ''
    }

    $parts = @()

    foreach ($verb in ($counts.Keys | Sort-Object -Property @{ Expression = { $counts[$_] }; Descending = $true }, @{ Expression = { $_ } })) {
        $parts += ('{0}:{1}' -f $verb, $counts[$verb])
    }

    return ($parts -join ' ')
}

function Split-CsvLine([string]$line) {
    # Import-Csv has no place for comments or line numbers, and a reason holds commas.
    $fields = New-Object System.Collections.Generic.List[string]
    $value = New-Object System.Text.StringBuilder
    $quoted = $false
    $i = 0

    while ($i -lt $line.Length) {
        $character = $line[$i]

        if ($quoted) {
            if ($character -eq '"') {
                if ((($i + 1) -lt $line.Length) -and ($line[$i + 1] -eq '"')) {
                    [void]$value.Append('"')
                    $i = $i + 2
                    continue
                }

                $quoted = $false
                $i = $i + 1
                continue
            }

            [void]$value.Append($character)
            $i = $i + 1
            continue
        }

        if ($character -eq '"') {
            $quoted = $true
            $i = $i + 1
            continue
        }

        if ($character -eq ',') {
            $fields.Add($value.ToString())
            [void]$value.Clear()
            $i = $i + 1
            continue
        }

        [void]$value.Append($character)
        $i = $i + 1
    }

    $fields.Add($value.ToString())

    return $fields.ToArray()
}

function Format-ExceptionRow([string]$test, [int]$allowance, [string]$reason, [int]$floor) {
    $reasonText = $reason

    if (($reasonText.IndexOf(',') -ge 0) -or ($reasonText.IndexOf('"') -ge 0)) {
        $reasonText = '"' + $reasonText.Replace('"', '""') + '"'
    }

    return ('{0}, {1}, {2}, {3}' -f $test, $allowance, $reasonText, $floor)
}

function Read-LaunchExceptions([string]$path) {
    $rows = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    $lineNumber = 0

    foreach ($line in [System.IO.File]::ReadAllLines($path)) {
        $lineNumber = $lineNumber + 1

        if ([string]::IsNullOrWhiteSpace($line) -or $line.TrimStart().StartsWith('#')) {
            continue
        }

        if ($line -match '^\s*test\s*,') {
            continue
        }

        if ($line -match '^\s*class\s*,') {
            throw ('{0}:{1}: this is a counted table, not an exceptions file. -Check takes a file with test, allowance, reason, floor.' -f $path, $lineNumber)
        }

        $fields = @(Split-CsvLine $line)

        if ($fields.Count -ne 4) {
            throw ('{0}:{1}: a row has {2} field(s); it needs test, allowance, reason, floor.' -f $path, $lineNumber, $fields.Count)
        }

        $test = $fields[0].Trim()
        $allowanceText = $fields[1].Trim()
        $reason = $fields[2].Trim()
        $floorText = $fields[3].Trim()

        if ([string]::IsNullOrEmpty($test)) {
            throw ('{0}:{1}: the test column is empty.' -f $path, $lineNumber)
        }

        if ([string]::IsNullOrEmpty($reason)) {
            throw ('{0}:{1}: {2} needs a reason naming what keeps it real and the git artifact it asserts.' -f $path, $lineNumber, $test)
        }

        $allowance = 0
        $floor = 0

        if (-not [int]::TryParse($allowanceText, [ref]$allowance)) {
            throw ('{0}:{1}: "{2}" is not a whole number of launches.' -f $path, $lineNumber, $allowanceText)
        }

        if (-not [int]::TryParse($floorText, [ref]$floor)) {
            throw ('{0}:{1}: "{2}" is not a whole number of launches.' -f $path, $lineNumber, $floorText)
        }

        if (($allowance -lt 0) -or ($floor -lt 0)) {
            throw ('{0}:{1}: {2} has a number below zero.' -f $path, $lineNumber, $test)
        }

        if ($floor -gt $allowance) {
            throw ('{0}:{1}: {2} has a floor of {3}, above its allowance of {4}.' -f $path, $lineNumber, $test, $floor, $allowance)
        }

        if ($seen.ContainsKey($test)) {
            throw ('{0}:{1}: {2} is already listed on line {3}.' -f $path, $lineNumber, $test, $seen[$test])
        }

        $seen[$test] = $lineNumber
        $rows.Add([pscustomobject]@{
            Test = $test
            Allowance = $allowance
            Reason = $reason
            Floor = $floor
            Line = $lineNumber
        })
    }

    return $rows
}

function Update-LaunchExceptions([string]$path, $exceptions, $testRows) {
    $counted = @{}

    foreach ($testRow in $testRows) {
        $counted[($testRow.Class + '.' + $testRow.Test)] = $testRow.Launches
    }

    $byLine = @{}

    foreach ($row in $exceptions) {
        $byLine[$row.Line] = $row
    }

    $changes = New-Object System.Collections.Generic.List[string]
    $lines = [System.IO.File]::ReadAllLines($path)
    $rewritten = New-Object System.Collections.Generic.List[string]

    for ($i = 0; $i -lt $lines.Count; $i++) {
        $lineNumber = $i + 1

        if (-not $byLine.ContainsKey($lineNumber)) {
            $rewritten.Add($lines[$i])
            continue
        }

        $row = $byLine[$lineNumber]
        $allowance = $row.Allowance
        $floor = $row.Floor

        if ($counted.ContainsKey($row.Test)) {
            $launches = $counted[$row.Test]

            if ($launches -lt $allowance) {
                $changes.Add(('{0}: allowance {1} -> {2}' -f $row.Test, $allowance, $launches))
                $allowance = $launches
            }

            if ($launches -lt $floor) {
                $changes.Add(('{0}: floor {1} -> {2}' -f $row.Test, $floor, $launches))
                $floor = $launches
            }
        }

        if (($allowance -eq $row.Allowance) -and ($floor -eq $row.Floor)) {
            $rewritten.Add($lines[$i])
            continue
        }

        $row.Allowance = $allowance
        $row.Floor = $floor
        $rewritten.Add((Format-ExceptionRow $row.Test $allowance $row.Reason $floor))
    }

    if ($changes.Count -eq 0) {
        Write-Host ''
        Write-Host ('Nothing in {0} was lowered.' -f $path)
        return
    }

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllLines($path, $rewritten.ToArray(), $utf8NoBom)

    Write-Host ''
    Write-Host ("Lowered numbers in {0}:" -f $path)

    foreach ($change in $changes) {
        Write-Host ('  ' + $change)
    }
}

function Test-LaunchAllowances($exceptions, $testRows) {
    $byTest = @{}

    foreach ($row in $exceptions) {
        $byTest[$row.Test] = $row
    }

    $ran = @{}
    $failures = New-Object System.Collections.Generic.List[object]
    $belowFloor = New-Object System.Collections.Generic.List[object]

    foreach ($testRow in $testRows) {
        $name = $testRow.Class + '.' + $testRow.Test
        $ran[$name] = $true
        $allowance = $defaultAllowance
        $floor = 0
        $listed = $byTest.ContainsKey($name)

        if ($listed) {
            $allowance = $byTest[$name].Allowance
            $floor = $byTest[$name].Floor
        }

        if ($testRow.Launches -gt $allowance) {
            $failures.Add([pscustomobject]@{
                Test = $name
                Launches = $testRow.Launches
                Allowance = $allowance
                Listed = $listed
            })
        } elseif ($listed -and ($testRow.Launches -lt $floor)) {
            $belowFloor.Add([pscustomobject]@{
                Test = $name
                Launches = $testRow.Launches
                Floor = $floor
            })
        }
    }

    $unused = @($exceptions | Where-Object { -not $ran.ContainsKey($_.Test) })

    Write-Host ''
    Write-Host ('Checked {0} counted test(s) against the {1}-launch default and {2} exception row(s).' -f $testRows.Count, $defaultAllowance, $exceptions.Count)

    if ($belowFloor.Count -gt 0) {
        Write-Host ''
        Write-Host 'Below their floor, which is an improvement; lower the floor in the same pull request:'

        foreach ($row in $belowFloor) {
            Write-Host ('  {0}: {1} launch(es), below its floor of {2}' -f $row.Test, $row.Launches, $row.Floor)
        }
    }

    if ($unused.Count -gt 0) {
        Write-Host ''

        if ($filterApplied) {
            Write-Host ('Listed but not run under this filter: {0} row(s); only the tests that ran are judged.' -f $unused.Count)
        } else {
            Write-Host 'Listed but not run here, so nothing is said about them:'

            foreach ($row in $unused) {
                Write-Host ('  {0}' -f $row.Test)
            }
        }
    }

    if ($failures.Count -gt 0) {
        Write-Host ''
        Write-Host 'Over their allowance:'

        foreach ($row in $failures) {
            if ($row.Listed) {
                Write-Host ('  {0}: {1} launches, over its allowance of {2}' -f $row.Test, $row.Launches, $row.Allowance) -ForegroundColor Red
            } else {
                Write-Host ('  {0}: {1} launches, over the {2}-launch default and with no exception row' -f $row.Test, $row.Launches, $defaultAllowance) -ForegroundColor Red
            }
        }

        throw ('{0} test(s) are over their launch allowance.' -f $failures.Count)
    }

    Write-Host 'Every counted test is within its allowance.'
}

function Show-BusiestPrograms {
    # Two snapshots, so a long-lived idle program does not hide what is busy now.
    try {
        $before = @{}

        foreach ($process in Get-Process) {
            if ($null -ne $process.CPU) {
                $before[$process.Id] = [double]$process.CPU
            }
        }

        Start-Sleep -Seconds 3

        $used = @()

        foreach ($process in Get-Process) {
            if (($null -eq $process.CPU) -or (-not $before.ContainsKey($process.Id))) {
                continue
            }

            $seconds = [double]$process.CPU - $before[$process.Id]

            if ($seconds -gt 0) {
                $used += [pscustomobject]@{
                    Name = $process.ProcessName
                    Cpu = $seconds
                }
            }
        }

        if ($used.Count -eq 0) {
            Write-Host '  (nothing used the CPU while it was sampled)'
            return
        }

        $used |
            Sort-Object -Property Cpu -Descending |
            Select-Object -First 5 |
            ForEach-Object {
                Write-Host ("  {0,-40} {1,12:N1}" -f $_.Name, $_.Cpu)
            }
    } catch {
        Write-Host '  (could not read the running programs)'
    }
}

function Read-CpuLoad {
    try {
        $loads = @(
            Get-CimInstance -ClassName Win32_Processor -ErrorAction Stop |
                Where-Object { $null -ne $_.LoadPercentage } |
                ForEach-Object { [double]$_.LoadPercentage }
        )

        if ($loads.Count -eq 0) {
            return $null
        }

        return ($loads | Measure-Object -Average).Average
    } catch {
        return $null
    }
}

# A measured file is never edited: a later count is a new file, so every path this run writes is
# checked before the build, and so is a baseline that would collide with one. Each path is
# resolved once here and used as that same full path when the file is written or read.
$csvFullPath = ''

if (-not [string]::IsNullOrWhiteSpace($Csv)) {
    try {
        $csvFullPath = $PSCmdlet.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Csv)
    } catch {
        Write-Host ("{0} is not a usable path." -f $Csv) -ForegroundColor Red
        exit 1
    }

    if (Test-Path -LiteralPath $csvFullPath) {
        Write-Host ("{0} is already there. Write a new count to a new file; a measured baseline is never edited." -f $csvFullPath) -ForegroundColor Red
        exit 1
    }
}

$perTestPath = $PerTest

if ([string]::IsNullOrWhiteSpace($perTestPath) -and (-not [string]::IsNullOrWhiteSpace($Csv))) {
    $perTestPath = $Csv + '.tests.csv'
}

$perTestFullPath = ''

if (-not [string]::IsNullOrWhiteSpace($perTestPath)) {
    try {
        $perTestFullPath = $PSCmdlet.SessionState.Path.GetUnresolvedProviderPathFromPSPath($perTestPath)
    } catch {
        Write-Host ("{0} is not a usable path." -f $perTestPath) -ForegroundColor Red
        exit 1
    }

    if (($csvFullPath -ne '') -and ($perTestFullPath -eq $csvFullPath)) {
        Write-Host '-Csv and -PerTest name the same file.' -ForegroundColor Red
        exit 1
    }

    if (Test-Path -LiteralPath $perTestFullPath) {
        Write-Host ("{0} is already there. Write a new count to a new file; a measured baseline is never edited." -f $perTestFullPath) -ForegroundColor Red
        exit 1
    }
}

$againstFullPath = ''

if (-not [string]::IsNullOrWhiteSpace($Against)) {
    try {
        $againstFullPath = $PSCmdlet.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Against)
    } catch {
        Write-Host ("{0} is not a usable path." -f $Against) -ForegroundColor Red
        exit 1
    }

    if (($againstFullPath -eq $perTestFullPath) -or
        (($csvFullPath -ne '') -and ($againstFullPath -eq $csvFullPath))) {
        Write-Host '-Against must name a baseline, not a file this run writes.' -ForegroundColor Red
        exit 1
    }

    if (-not (Test-Path -LiteralPath $againstFullPath -PathType Leaf)) {
        Write-Host ("The baseline {0} does not exist, or is not a file." -f $againstFullPath) -ForegroundColor Red
        exit 1
    }

    foreach ($line in [System.IO.File]::ReadAllLines($againstFullPath)) {
        if ($line -match '^class,test,') {
            Write-Host ("{0} is a per-test table; -Against takes the class table beside it." -f $againstFullPath) -ForegroundColor Red
            exit 1
        }

        if ((-not $line.StartsWith('#')) -and (-not [string]::IsNullOrWhiteSpace($line))) {
            break
        }
    }
}

$checkFullPath = ''
$exceptions = @()

if (-not [string]::IsNullOrWhiteSpace($Check)) {
    try {
        $checkFullPath = $PSCmdlet.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Check)
    } catch {
        Write-Host ("{0} is not a usable path." -f $Check) -ForegroundColor Red
        exit 1
    }

    if (($checkFullPath -eq $perTestFullPath) -or
        (($csvFullPath -ne '') -and ($checkFullPath -eq $csvFullPath))) {
        Write-Host '-Check must name the exceptions file, not a file this run writes.' -ForegroundColor Red
        exit 1
    }

    if (-not (Test-Path -LiteralPath $checkFullPath -PathType Leaf)) {
        Write-Host ("The exceptions file {0} does not exist, or is not a file." -f $checkFullPath) -ForegroundColor Red
        exit 1
    }

    try {
        $exceptions = @(Read-LaunchExceptions $checkFullPath)
    } catch {
        Write-Host $_.Exception.Message -ForegroundColor Red
        exit 1
    }
} elseif ($Update) {
    Write-Host '-Update needs -Check, the exceptions file whose numbers it lowers.' -ForegroundColor Red
    exit 1
}

# The build must not count its own git calls, so both variables are out of this process
# for it. Any value the caller already had is put back after the counted run.
$savedCount = $env:KN_COUNT_LAUNCHES
$savedTrace = $env:GIT_TRACE2_EVENT

Remove-Item Env:KN_COUNT_LAUNCHES -ErrorAction SilentlyContinue
Remove-Item Env:GIT_TRACE2_EVENT -ErrorAction SilentlyContinue

Write-Host 'Building the integration tests without counting anything.'
& dotnet build $project

if ($LASTEXITCODE -ne 0) {
    Write-Host 'The build failed, so nothing was counted.' -ForegroundColor Red
    exit 1
}

Write-Host 'Taking five CPU readings ten seconds apart.'
$readings = @()

for ($i = 0; $i -lt 5; $i++) {
    if ($i -gt 0) {
        Start-Sleep -Seconds 10
    }

    $reading = Read-CpuLoad

    if ($null -ne $reading) {
        $readings += $reading
    }
}

$cpuAverage = $null

if ($readings.Count -gt 0) {
    $cpuAverage = ($readings | Measure-Object -Average).Average
}

$quiet = ($null -ne $cpuAverage) -and ($cpuAverage -le 10)

if ($null -eq $cpuAverage) {
    Write-Host 'The CPU load could not be read, so the machine cannot be called quiet.' -ForegroundColor Red

    if (-not $NotQuiet) {
        Write-Host 'The five busiest programs are:'
        Show-BusiestPrograms
        Write-Host ''
        Write-Host 'Nothing was counted. Run it again with -NotQuiet to go ahead anyway.'
        exit 1
    }
} elseif (-not $quiet -and -not $NotQuiet) {
    Write-Host ("The machine is busy: the average CPU load was {0}% over five readings." -f (Format-Number $cpuAverage 1)) -ForegroundColor Red
    Write-Host 'The five busiest programs are:'
    Show-BusiestPrograms
    Write-Host ''
    Write-Host 'Nothing was counted. Wait until the machine is doing nothing else, or run it again'
    Write-Host 'with -NotQuiet to go ahead and stamp the result "not quiet".'
    exit 1
}

if (-not $quiet) {
    Write-Host 'The machine is not quiet, so the result is stamped "not quiet"; seconds will mean little.' -ForegroundColor Yellow
}

$cpuAverageText = 'unknown'

if ($null -ne $cpuAverage) {
    $cpuAverageText = Format-Number $cpuAverage 1
}

$outputFolder = Join-Path $env:TEMP ('count-git-launches-' + [guid]::NewGuid().ToString('N'))
$traceFolder = Join-Path $outputFolder 'git'
$trxFolder = Join-Path $outputFolder 'trx'

New-Item -ItemType Directory -Path $traceFolder -Force | Out-Null
New-Item -ItemType Directory -Path $trxFolder -Force | Out-Null

Write-Host ("Running the integration tests, with the counts going to {0}." -f $outputFolder)
Write-Host ''

$testExit = 0

try {
    $env:KN_COUNT_LAUNCHES = $outputFolder
    $env:GIT_TRACE2_EVENT = $traceFolder

    $testArguments = @(
        'test',
        $project,
        '--no-build',
        '--logger', 'trx',
        '--results-directory', $trxFolder
    )

    if (-not [string]::IsNullOrWhiteSpace($Filter)) {
        $testArguments += @('--filter', $Filter)
    }

    $testArguments += @('--', 'xUnit.ParallelizeTestCollections=false')

    & dotnet @testArguments
    $testExit = $LASTEXITCODE
} finally {
    if ($null -eq $savedCount) {
        Remove-Item Env:KN_COUNT_LAUNCHES -ErrorAction SilentlyContinue
    } else {
        $env:KN_COUNT_LAUNCHES = $savedCount
    }

    if ($null -eq $savedTrace) {
        Remove-Item Env:GIT_TRACE2_EVENT -ErrorAction SilentlyContinue
    } else {
        $env:GIT_TRACE2_EVENT = $savedTrace
    }
}

if ($testExit -ne 0) {
    Write-Host ("dotnet test exited with {0}; its result file is still read below." -f $testExit) -ForegroundColor Yellow
}

$exitCode = 0

try {
    $callsPath = Join-Path $outputFolder 'calls.tsv'

    # With -Filter, the chosen tests may start no git at all, which is the answer an audit wants
    # after moving a class off real git. A full run always starts git, so there a missing file
    # still means the counter was off; a filtered one is checked against the trace files below.
    $callsWritten = Test-Path -LiteralPath $callsPath

    if ((-not $callsWritten) -and (-not $filterApplied)) {
        throw 'No calls.tsv was written: the counting wrapper was not on, or no test ran.'
    }

    $tokenToClass = @{}
    $tokenToTest = @{}
    $gitTokens = @{}
    $otherCallsByClass = @{}

    $callLines = @()

    if ($callsWritten) {
        $callLines = [System.IO.File]::ReadAllLines($callsPath)
    }

    foreach ($line in $callLines) {
        if ([string]::IsNullOrEmpty($line)) {
            continue
        }

        $parts = $line -split "`t"

        if ($parts.Count -lt 4) {
            continue
        }

        $token = $parts[0]
        $className = $parts[1]
        $testName = $parts[2]
        $program = $parts[3]

        if (-not [string]::IsNullOrEmpty($className)) {
            $tokenToClass[$token] = $className
            $tokenToTest[$token] = $testName
        }

        if ($program -ieq 'git') {
            if ($token -ne 'count-0') {
                $gitTokens[$token] = $true
            }
        } elseif (-not [string]::IsNullOrEmpty($className)) {
            if (-not $otherCallsByClass.ContainsKey($className)) {
                $otherCallsByClass[$className] = 0
            }

            $otherCallsByClass[$className] = $otherCallsByClass[$className] + 1
        }
    }

    $traceFiles = @(Get-ChildItem -LiteralPath $traceFolder -Recurse -File -ErrorAction SilentlyContinue)

    # Every run has at least the toolchain's git --version probe, so no file at all means the
    # variable did not reach git, even when the chosen tests start none of their own.
    if ($traceFiles.Count -eq 0) {
        throw 'No git trace files were written: GIT_TRACE2_EVENT did not take, or git never ran.'
    }

    $unmarkedNotProbe = 0

    $launchesByClass = @{}
    $launchesByToken = @{}
    $verbsByToken = @{}
    $unattributed = 0

    foreach ($file in $traceFiles) {
        $sid = ''
        $verb = '(unknown)'
        $reader = $null

        try {
            $reader = [System.IO.File]::OpenText($file.FullName)

            # The file opens with a version record, then the start record that carries argv; the
            # start record is not always the first line, so a few are read.
            for ($lineIndex = 0; $lineIndex -lt 10; $lineIndex++) {
                $text = $reader.ReadLine()

                if ($null -eq $text) {
                    break
                }

                if ([string]::IsNullOrWhiteSpace($text)) {
                    continue
                }

                $record = $null

                try {
                    $record = $text | ConvertFrom-Json
                } catch {
                    continue
                }

                if ([string]::IsNullOrEmpty($sid) -and ($null -ne $record.sid)) {
                    $sid = [string]$record.sid
                }

                if ($null -ne $record.argv) {
                    $verb = Get-GitVerb $record.argv
                    break
                }
            }
        } catch {
            $sid = ''
        } finally {
            if ($null -ne $reader) {
                $reader.Dispose()
            }
        }

        if ([string]::IsNullOrEmpty($sid)) {
            # Some git versions name the file after the session id instead of putting it inside.
            $relative = $file.FullName.Substring($traceFolder.Length) -replace '^[\\/]+', ''
            $sid = ($relative -split '[\\/]')[0]
        }

        $first = ($sid -split '[\\/]')[0]

        if ((-not [string]::IsNullOrEmpty($first)) -and
            ($first -ne 'count-0') -and
            $gitTokens.ContainsKey($first) -and
            $tokenToClass.ContainsKey($first)) {
            $className = $tokenToClass[$first]

            if (-not $launchesByClass.ContainsKey($className)) {
                $launchesByClass[$className] = 0
            }

            $launchesByClass[$className] = $launchesByClass[$className] + 1

            if (-not $launchesByToken.ContainsKey($first)) {
                $launchesByToken[$first] = 0
            }

            $launchesByToken[$first] = $launchesByToken[$first] + 1

            if (-not $verbsByToken.ContainsKey($first)) {
                $verbsByToken[$first] = @{}
            }

            if (-not $verbsByToken[$first].ContainsKey($verb)) {
                $verbsByToken[$first][$verb] = 0
            }

            $verbsByToken[$first][$verb] = $verbsByToken[$first][$verb] + 1
        } else {
            $unattributed = $unattributed + 1

            # The toolchain's own probe is the one git start no test owns.
            $probe = $false

            try {
                $probe = [System.IO.File]::ReadAllText($file.FullName) -match '"event":"start".*"argv":\["[^"]*git(\.exe)?","--version"\]'
            } catch {
                $probe = $false
            }

            if (-not $probe) {
                $unmarkedNotProbe = $unmarkedNotProbe + 1
            }
        }
    }

    # Without calls.tsv no test was marked, so any git other than the probe ran uncounted.
    if ((-not $callsWritten) -and ($unmarkedNotProbe -gt 0)) {
        throw ('{0} git program(s) ran but no calls.tsv was written: the counting wrapper was not on for them.' -f $unmarkedNotProbe)
    }

    if (-not $callsWritten) {
        Write-Host 'No test in this filter started git through the git runner, so every class counts 0.'
    }

    $trxFiles = @(Get-ChildItem -LiteralPath $trxFolder -Recurse -File -Filter '*.trx' -ErrorAction SilentlyContinue)

    if ($trxFiles.Count -eq 0) {
        throw 'No TRX file was written, so there is no record of which tests ran.'
    }

    $trxPath = ($trxFiles | Sort-Object LastWriteTime | Select-Object -Last 1).FullName
    [xml]$trx = [System.IO.File]::ReadAllText($trxPath)

    if ($null -eq $trx.TestRun) {
        throw ('The TRX file {0} is not a test run.' -f $trxPath)
    }

    $namespaces = New-Object System.Xml.XmlNamespaceManager($trx.NameTable)
    $namespaces.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')

    $summary = $trx.SelectSingleNode('//t:ResultSummary', $namespaces)
    $summaryOutcome = ''
    $failedTests = 0

    if ($null -ne $summary) {
        $summaryOutcome = $summary.GetAttribute('outcome')
        $counters = $summary.SelectSingleNode('t:Counters', $namespaces)

        if ($null -ne $counters) {
            $failedText = $counters.GetAttribute('failed')

            if (-not [string]::IsNullOrWhiteSpace($failedText)) {
                $failedTests = [int]$failedText
            }
        }
    }

    # A finished run is "Completed", or "Failed" when a test failed; anything else stopped early.
    if (($null -eq $summary) -or (@('Completed', 'Failed') -notcontains $summaryOutcome)) {
        throw ('The test run did not finish (outcome "{0}", exit code {1}), so its timings and counts cannot be trusted.' -f $summaryOutcome, $testExit)
    }

    # A host that was killed or crashed can still leave "Failed" with no failed test in it.
    if (($testExit -ne 0) -and ($failedTests -eq 0)) {
        throw ('dotnet test exited with {0} but no test failed, so the run stopped early and its counts cannot be trusted.' -f $testExit)
    }

    if ($failedTests -gt 0) {
        Write-Host ("The run finished with {0} failed test(s); their timings are still in the table." -f $failedTests) -ForegroundColor Yellow
    }

    $definitions = @{}
    $testMethods = @{}

    foreach ($unitTest in $trx.SelectNodes('//t:TestDefinitions/t:UnitTest', $namespaces)) {
        $id = $unitTest.GetAttribute('id')
        $method = $unitTest.SelectSingleNode('t:TestMethod', $namespaces)
        $className = ''

        if ($null -ne $method) {
            $className = $method.GetAttribute('className')
            $testMethods[$id] = $method.GetAttribute('name')
        }

        $definitions[$id] = $className
    }

    $stats = @{}
    $ranTests = @{}

    foreach ($result in $trx.SelectNodes('//t:Results/t:UnitTestResult', $namespaces)) {
        $testId = $result.GetAttribute('testId')
        $className = ''

        if ($definitions.ContainsKey($testId)) {
            $className = $definitions[$testId]
        }

        if (-not $stats.ContainsKey($className)) {
            $stats[$className] = [pscustomobject]@{
                Tests = 0
                Seconds = 0.0
                Intervals = New-Object System.Collections.Generic.List[object]
            }
        }

        $entry = $stats[$className]
        $entry.Tests = $entry.Tests + 1

        $seconds = 0.0
        $duration = $result.GetAttribute('duration')

        if (-not [string]::IsNullOrWhiteSpace($duration)) {
            try {
                $seconds = [TimeSpan]::Parse($duration, $invariant).TotalSeconds
            } catch {
                $seconds = 0.0
            }
        }

        $entry.Seconds = $entry.Seconds + $seconds

        if ($result.GetAttribute('outcome') -ne 'NotExecuted') {
            $methodName = ''

            if ($testMethods.ContainsKey($testId)) {
                $methodName = $testMethods[$testId]
            }

            if ([string]::IsNullOrEmpty($methodName)) {
                $methodName = $result.GetAttribute('testName')
            }

            $ranTests[($className + "`t" + $methodName)] = $true

            $startText = $result.GetAttribute('startTime')
            $endText = $result.GetAttribute('endTime')

            if ((-not [string]::IsNullOrWhiteSpace($startText)) -and
                (-not [string]::IsNullOrWhiteSpace($endText))) {
                # Compared in UTC: in local time the hour repeated when the clocks go back
                # would put a later test before an earlier one and look like an overlap.
                try {
                    $start = [datetimeoffset]::Parse($startText, $invariant).UtcDateTime
                    $end = [datetimeoffset]::Parse($endText, $invariant).UtcDateTime

                    $entry.Intervals.Add([pscustomobject]@{
                        Class = $className
                        Test = $result.GetAttribute('testName')
                        Start = $start
                        End = $end
                    })
                } catch {
                    # A result without readable times is still counted, just not checked for overlap.
                }
            }
        }
    }

    if ($stats.Count -eq 0) {
        throw 'The TRX file records no test, so nothing ran.'
    }

    $allIntervals = New-Object System.Collections.Generic.List[object]

    foreach ($entry in $stats.Values) {
        foreach ($interval in $entry.Intervals) {
            $allIntervals.Add($interval)
        }
    }

    $latestEnd = $null
    $latestClass = ''
    $latestTest = ''

    foreach ($interval in ($allIntervals | Sort-Object Start)) {
        if (($null -ne $latestEnd) -and ($interval.Start -lt $latestEnd)) {
            throw ('Two tests overlapped in time ({0}.{1} and {2}.{3}), so the parallelism switch did not take and seconds mean nothing.' -f $latestClass, $latestTest, $interval.Class, $interval.Test)
        }

        if (($null -eq $latestEnd) -or ($interval.End -gt $latestEnd)) {
            $latestEnd = $interval.End
            $latestClass = $interval.Class
            $latestTest = $interval.Test
        }
    }

    $classNames = @{}

    foreach ($className in $stats.Keys) {
        $classNames[$className] = $true
    }

    foreach ($className in $launchesByClass.Keys) {
        $classNames[$className] = $true
    }

    foreach ($className in $otherCallsByClass.Keys) {
        $classNames[$className] = $true
    }

    $rows = @()

    foreach ($className in ($classNames.Keys | Sort-Object)) {
        $tests = 0
        $seconds = 0.0

        if ($stats.ContainsKey($className)) {
            $tests = $stats[$className].Tests
            $seconds = $stats[$className].Seconds
        }

        $launches = 0

        if ($launchesByClass.ContainsKey($className)) {
            $launches = $launchesByClass[$className]
        }

        $other = 0

        if ($otherCallsByClass.ContainsKey($className)) {
            $other = $otherCallsByClass[$className]
        }

        $launchesPerTest = 0.0

        if ($tests -gt 0) {
            $launchesPerTest = $launches / $tests
        }

        $display = $className

        if ([string]::IsNullOrEmpty($display)) {
            $display = '(no class)'
        }

        $rows += [pscustomobject]@{
            Key = $className
            Class = $display
            Tests = $tests
            Launches = $launches
            PerTest = $launchesPerTest
            Other = $other
            Seconds = $seconds
        }
    }

    $totalTests = 0
    $totalLaunches = 0
    $totalOther = 0
    $totalSeconds = 0.0

    foreach ($row in $rows) {
        $totalTests = $totalTests + $row.Tests
        $totalLaunches = $totalLaunches + $row.Launches
        $totalOther = $totalOther + $row.Other
        $totalSeconds = $totalSeconds + $row.Seconds
    }

    $totalPerTest = 0.0

    if ($totalTests -gt 0) {
        $totalPerTest = $totalLaunches / $totalTests
    }

    $testRows = @()
    $testByKey = @{}

    foreach ($token in $launchesByToken.Keys) {
        $className = $tokenToClass[$token]
        $testName = $tokenToTest[$token]
        $key = $className + "`t" + $testName

        if (-not $testByKey.ContainsKey($key)) {
            $testRow = [pscustomobject]@{
                Class = $className
                Test = $testName
                Launches = 0
                VerbCounts = @{}
            }

            $testByKey[$key] = $testRow
            $testRows += $testRow
        }

        $testRow = $testByKey[$key]
        $testRow.Launches = $testRow.Launches + $launchesByToken[$token]

        if ($verbsByToken.ContainsKey($token)) {
            foreach ($verb in $verbsByToken[$token].Keys) {
                if (-not $testRow.VerbCounts.ContainsKey($verb)) {
                    $testRow.VerbCounts[$verb] = 0
                }

                $testRow.VerbCounts[$verb] = $testRow.VerbCounts[$verb] + $verbsByToken[$token][$verb]
            }
        }
    }

    # A test that started no git still keeps its row: a zero is the answer an audit wants after
    # moving a class off real git.
    foreach ($key in $ranTests.Keys) {
        if ($testByKey.ContainsKey($key)) {
            continue
        }

        $parts = $key -split "`t", 2

        $testRow = [pscustomobject]@{
            Class = $parts[0]
            Test = $parts[1]
            Launches = 0
            VerbCounts = @{}
        }

        $testByKey[$key] = $testRow
        $testRows += $testRow
    }

    $testRows = @($testRows | Sort-Object -Property @{ Expression = 'Launches'; Descending = $true }, Class, Test)
    $top = @($testRows | Where-Object { $_.Launches -gt 0 } | Select-Object -First 10)

    Write-Host ''
    Write-Host ("{0,-70} {1,6} {2,13} {3,10} {4,18} {5,10}" -f 'Class', 'Tests', 'Git launches', 'Per test', 'Other (git runner)', 'Seconds')
    Write-Host ('{0,-70} {1,6} {2,13} {3,10} {4,18} {5,10}' -f ('-' * 70), ('-' * 6), ('-' * 13), ('-' * 10), ('-' * 18), ('-' * 10))

    foreach ($row in $rows) {
        Write-Host ("{0,-70} {1,6} {2,13} {3,10} {4,18} {5,10}" -f $row.Class, $row.Tests, $row.Launches, (Format-Number $row.PerTest 2), $row.Other, (Format-Number $row.Seconds 1))
    }

    Write-Host ('{0,-70} {1,6} {2,13} {3,10} {4,18} {5,10}' -f ('-' * 70), ('-' * 6), ('-' * 13), ('-' * 10), ('-' * 18), ('-' * 10))
    Write-Host ("{0,-70} {1,6} {2,13} {3,10} {4,18} {5,10}" -f 'TOTAL', $totalTests, $totalLaunches, (Format-Number $totalPerTest 2), $totalOther, (Format-Number $totalSeconds 1))
    Write-Host ''
    Write-Host 'Other counts only programs other than git started through the git runner; a test that'
    Write-Host 'starts its own programs through its own process runner does not appear there.'

    Write-Host ''
    Write-Host 'Ten costliest tests:'

    if ($top.Count -eq 0) {
        Write-Host '  (none)'
    } else {
        foreach ($test in $top) {
            Write-Host ("  {0,10}  {1}.{2}" -f $test.Launches, $test.Class, $test.Test)
        }
    }

    Write-Host ''
    Write-Host ("Unattributed git launches: {0}" -f $unattributed)
    Write-Host ("CPU average: {0}%" -f $cpuAverageText)

    if (-not $quiet) {
        Write-Host 'Result: not quiet.'
    }

    $commit = '(unknown)'
    $basedOn = '(unknown)'
    $gitVersion = '(unknown)'

    try {
        $commitText = (& git -C $repoRoot rev-parse --short HEAD 2>$null | Out-String).Trim()

        if (-not [string]::IsNullOrEmpty($commitText)) {
            $commit = $commitText
        }
    } catch {
        $commit = '(unknown)'
    }

    foreach ($reference in @('main', 'origin/main')) {
        try {
            $basedText = (& git -C $repoRoot merge-base HEAD $reference 2>$null | Out-String).Trim()

            if (-not [string]::IsNullOrEmpty($basedText)) {
                $basedOn = $basedText
                break
            }
        } catch {
            $basedOn = '(unknown)'
        }
    }

    try {
        $versionText = (& git --version 2>$null | Out-String).Trim()

        if (-not [string]::IsNullOrEmpty($versionText)) {
            $gitVersion = $versionText
        }
    } catch {
        $gitVersion = '(unknown)'
    }

    $date = Get-Date -Format 'yyyy-MM-dd'
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    if (-not [string]::IsNullOrWhiteSpace($Csv)) {
        $csvPath = $csvFullPath

        $csvFolder = Split-Path -Parent $csvPath

        if (-not [string]::IsNullOrEmpty($csvFolder)) {
            New-Item -ItemType Directory -Path $csvFolder -Force | Out-Null
        }

        $lines = New-Object System.Collections.Generic.List[string]
        $lines.Add(('# commit: {0}' -f $commit))
        $lines.Add(('# based on: {0}' -f $basedOn))
        $lines.Add(('# date: {0}' -f $date))
        $lines.Add(('# cpu average: {0}' -f $cpuAverageText))
        $lines.Add(('# quiet: {0}' -f $(if ($quiet) { 'quiet' } else { 'not quiet' })))
        $lines.Add(('# git version: {0}' -f $gitVersion))

        if ($failedTests -gt 0) {
            $lines.Add(('# failed tests: {0}' -f $failedTests))
        }
        $lines.Add('# other programs: only programs other than git started through the git runner; programs a test starts through its own process runner are not counted.')

        if ($filterApplied) {
            $lines.Add(('# filter: {0}' -f $Filter))
        }

        $lines.Add('class,tests,git_launches,launches_per_test,other_programs,quiet_seconds')

        foreach ($row in $rows) {
            $lines.Add(('{0},{1},{2},{3},{4},{5}' -f $row.Class, $row.Tests, $row.Launches, (Format-Number $row.PerTest 2), $row.Other, (Format-Number $row.Seconds 1)))
        }

        $lines.Add(('TOTAL,{0},{1},{2},{3},{4}' -f $totalTests, $totalLaunches, (Format-Number $totalPerTest 2), $totalOther, (Format-Number $totalSeconds 1)))
        $lines.Add(('# unattributed git launches: {0}' -f $unattributed))
        $lines.Add('# costliest tests:')

        foreach ($test in $top) {
            $lines.Add(('# {0}  {1}.{2}' -f $test.Launches, $test.Class, $test.Test))
        }

        [System.IO.File]::WriteAllLines($csvPath, $lines, $utf8NoBom)
        Write-Host ("Wrote {0}." -f $csvPath)
    }

    if (-not [string]::IsNullOrWhiteSpace($perTestPath)) {
        $perTestFolder = Split-Path -Parent $perTestFullPath

        if (-not [string]::IsNullOrEmpty($perTestFolder)) {
            New-Item -ItemType Directory -Path $perTestFolder -Force | Out-Null
        }

        $testSum = 0

        foreach ($testRow in $testRows) {
            $testSum = $testSum + $testRow.Launches
        }

        $testLines = New-Object System.Collections.Generic.List[string]
        $testLines.Add(('# commit: {0}' -f $commit))
        $testLines.Add(('# based on: {0}' -f $basedOn))
        $testLines.Add(('# date: {0}' -f $date))
        $testLines.Add(('# cpu average: {0}' -f $cpuAverageText))
        $testLines.Add(('# quiet: {0}' -f $(if ($quiet) { 'quiet' } else { 'not quiet' })))
        $testLines.Add(('# git version: {0}' -f $gitVersion))

        if ($failedTests -gt 0) {
            $testLines.Add(('# failed tests: {0}' -f $failedTests))
        }

        if ($filterApplied) {
            $testLines.Add(('# filter: {0}' -f $Filter))
        }

        $testLines.Add(('# attributed git launches: {0}' -f $totalLaunches))
        $testLines.Add(('# launches in these rows: {0}' -f $testSum))
        $testLines.Add(('# unattributed git launches: {0}' -f $unattributed))
        $testLines.Add('# verbs: the git program each launch started, read from git''s own trace; a program git starts for itself appears under its own verb, and (unknown) means the trace named no verb this script could read.')
        $testLines.Add('class,test,launches,verbs')

        foreach ($testRow in $testRows) {
            $testLines.Add(('{0},{1},{2},{3}' -f $testRow.Class, $testRow.Test, $testRow.Launches, (Format-Verbs $testRow.VerbCounts)))
        }

        [System.IO.File]::WriteAllLines($perTestFullPath, $testLines, $utf8NoBom)
        Write-Host ("Wrote {0}." -f $perTestFullPath)
    }

    if (-not [string]::IsNullOrWhiteSpace($Against)) {
        $againstPath = $againstFullPath

        $baseline = @{}

        foreach ($line in [System.IO.File]::ReadAllLines($againstPath)) {
            if ([string]::IsNullOrWhiteSpace($line)) {
                continue
            }

            if ($line.StartsWith('#')) {
                continue
            }

            if ($line.StartsWith('class,') -or $line.StartsWith('TOTAL,')) {
                continue
            }

            $parts = $line -split ','

            if ($parts.Count -ge 3) {
                $baseline[$parts[0]] = [int]$parts[2]
            }
        }

        $baselineClasses = @{}

        if ($filterApplied) {
            foreach ($row in $rows) {
                $baselineClasses[$row.Class] = $true
            }
        } else {
            foreach ($className in $baseline.Keys) {
                $baselineClasses[$className] = $true
            }

            foreach ($row in $rows) {
                $baselineClasses[$row.Class] = $true
            }
        }

        $baselineTotal = 0

        foreach ($className in $baselineClasses.Keys) {
            if ($baseline.ContainsKey($className)) {
                $baselineTotal = $baselineTotal + $baseline[$className]
            }
        }

        Write-Host ''
        Write-Host ("Compared with {0}:" -f $againstPath)

        if ($filterApplied) {
            Write-Host ("Only the classes that ran under the filter are compared: {0}" -f $Filter)
        }
        Write-Host ("{0,-70} {1,10} {2,10} {3,10}" -f 'Class', 'Baseline', 'Now', 'Change')
        Write-Host ('{0,-70} {1,10} {2,10} {3,10}' -f ('-' * 70), ('-' * 10), ('-' * 10), ('-' * 10))

        $rowsByClass = @{}

        foreach ($row in $rows) {
            $rowsByClass[$row.Class] = $row
        }

        foreach ($className in ($baselineClasses.Keys | Sort-Object)) {
            $before = 0

            if ($baseline.ContainsKey($className)) {
                $before = $baseline[$className]
            }

            $now = 0

            if ($rowsByClass.ContainsKey($className)) {
                $now = $rowsByClass[$className].Launches
            }

            Write-Host ("{0,-70} {1,10} {2,10} {3,10}" -f $className, $before, $now, ($now - $before))
        }

        Write-Host ('{0,-70} {1,10} {2,10} {3,10}' -f ('-' * 70), ('-' * 10), ('-' * 10), ('-' * 10))
        Write-Host ("{0,-70} {1,10} {2,10} {3,10}" -f 'TOTAL', $baselineTotal, $totalLaunches, ($totalLaunches - $baselineTotal))

        if (-not $filterApplied) {
            $change = $totalLaunches - $baselineTotal
            $changeText = if ($change -lt 0) { "{0} fewer" -f [math]::Abs($change) } elseif ($change -gt 0) { "{0} more" -f $change } else { 'the same' }

            Write-Host ''
            Write-Host ("Total now {0} against the baseline of {1}: {2}." -f $totalLaunches, $baselineTotal, $changeText)
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($Check)) {
        if ($Update) {
            Update-LaunchExceptions $checkFullPath $exceptions $testRows
        }

        Test-LaunchAllowances $exceptions $testRows
    }
} catch {
    Write-Host ''
    Write-Host ('FAILED: {0}' -f $_.Exception.Message) -ForegroundColor Red
    $exitCode = 1
} finally {
    if ($null -ne $outputFolder) {
        if ($Keep) {
            Write-Host ("Kept the counted run's folder at {0}." -f $outputFolder)
        } else {
            $leaf = Split-Path -Leaf $outputFolder

            if ($leaf.StartsWith('count-git-launches-')) {
                try {
                    Remove-Item -LiteralPath $outputFolder -Recurse -Force
                } catch {
                    Write-Host ("Could not delete {0}; it can be removed by hand." -f $outputFolder) -ForegroundColor Yellow
                }
            }
        }
    }
}

exit $exitCode
