<#
    What this machine has, asked before anything is built.

    Why this is not left to the engine. The engine's own check
    (src/backend/KnowledgeNetworkCode.Orchestration/Startup/ToolchainCheck.cs) runs after
    the build, and the build is the step that needs the .NET SDK. A machine without
    the SDK therefore never reaches that check: it fails inside a compiler log, which
    is the wrong place to learn that a program is missing. This runs first, so the
    first thing said is a sentence rather than a build error.

    It reports and stops. Nothing is installed and nothing is changed - these are
    large programs, and where they go is the machine owner's decision, not a start
    script's. The lines below name the commands that would install them, for whoever
    wants to run them.

    Both .NET and Node are checked, because both must be here before a board can be
    seen: .NET builds and runs the engine, and Node serves the page. The GitHub CLI
    and the agent are not checked here - the engine reports those once it can run,
    and they are judged differently, because a missing agent still leaves you a board
    to look at.

    Run it by hand with:
        powershell -NoProfile -ExecutionPolicy Bypass -File check-toolchain.ps1

    The execution-policy argument is not optional in general: Windows PowerShell's own
    default refuses to run any script, and passing Bypass for this one process is
    cheaper than loosening the machine permanently.

    Windows PowerShell 5.1 is the version every Windows has, so this is written for it
    rather than for PowerShell 7, which is optional. That is also why the file is
    plain ASCII: 5.1 reads a script with no byte-order mark as ANSI, and anything
    fancier than ASCII would come out as rubbish in the very window meant to explain
    itself.
#>

[CmdletBinding()]
param()

$repoRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($repoRoot)) {
    # -File always sets $PSScriptRoot. This only guards an odd invocation, such as
    # piping the script into the interpreter, where there is no file to be relative to.
    $repoRoot = (Get-Location).Path
}

# The oldest Node the browser-side dev server will start on; Vite 7 asks for 20.19.
# Only a courtesy warning before a build, so it stays a single number rather than a
# second copy of the engine's rules. The authority is ToolchainCheck.OldestNodeMajor,
# which is the one to change first if this ever needs to move.
$OldestNodeMajor = 20

# The version .NET is asked for is pinned in global.json, so it is read from there
# rather than repeated here. Only the major and minor are taken: the roll-forward in
# that file accepts any patch on the same line, so "10.0" is exactly as precise as
# the message needs to be, and it keeps working when the pin is bumped.
$dotnetLine = '10.0'
try {
    $sdk = (Get-Content -LiteralPath (Join-Path $repoRoot 'global.json') -Raw | ConvertFrom-Json).sdk
    if ($sdk -and $sdk.version) {
        $parts = $sdk.version.Split('.')
        if ($parts.Count -ge 2) { $dotnetLine = "$($parts[0]).$($parts[1])" }
    }
} catch {
    # A missing or unreadable global.json is not this check's to report; the build
    # says so itself, and the fallback above is still an actionable line.
}

# --- .NET ---------------------------------------------------------------------
# Asked by running it rather than by looking for the file, because having the program
# is not the same as having an SDK it can build with. Run from the repository root so
# that dotnet reads global.json for itself: what comes back is then the real answer to
# "can this project be built here", with no version comparison written here to drift.
$dotnetPresent = $false
$dotnetDetail = 'not found'

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($null -ne $dotnet) {
    Push-Location -LiteralPath $repoRoot
    try {
        $output = (& dotnet --version 2>&1 | Out-String).Trim()
        $exited = $LASTEXITCODE
    } catch {
        $output = ''
        $exited = 1
    } finally {
        Pop-Location
    }

    if ($exited -eq 0 -and $output) {
        $dotnetPresent = $true
        $dotnetDetail = ($output -split "`r?`n")[0].Trim()
    } else {
        $dotnetDetail = 'installed, but not one this project can build with'
    }
}

# --- Node ---------------------------------------------------------------------
$nodePresent = $false
$nodeDetail = 'not found'

$node = Get-Command node -ErrorAction SilentlyContinue
if ($null -ne $node) {
    try {
        $nodeVersion = (& node --version 2>&1 | Out-String).Trim()
    } catch {
        $nodeVersion = ''
    }

    $major = $null
    $match = [regex]::Match($nodeVersion, '^v?(\d+)')
    if ($match.Success) { $major = [int]$match.Groups[1].Value }

    if ($null -eq $major) {
        # Installed but saying something unreadable. Let it through rather than guess:
        # the dev server complains in its own words if it truly cannot run.
        $nodePresent = $true
        $nodeDetail = $nodeVersion
    } elseif ($major -ge $OldestNodeMajor) {
        $nodePresent = $true
        $nodeDetail = $nodeVersion
    } else {
        $nodeDetail = "$nodeVersion (too old, needs $OldestNodeMajor or newer)"
    }
}

# --- What was found -----------------------------------------------------------
$dotnetColour = 'Gray'
if (-not $dotnetPresent) { $dotnetColour = 'Red' }

$nodeColour = 'Gray'
if (-not $nodePresent) { $nodeColour = 'Red' }

Write-Host ''
Write-Host 'Checking what this machine has.'
Write-Host ''
Write-Host ("  {0,-16}{1}" -f ".NET SDK $dotnetLine", $dotnetDetail) -ForegroundColor $dotnetColour
Write-Host ("  {0,-16}{1}" -f 'Node.js', $nodeDetail) -ForegroundColor $nodeColour
Write-Host ''

if ($dotnetPresent -and $nodePresent) {
    Write-Host 'The .NET SDK and Node are both here.'
    Write-Host ''
    exit 0
}

if (-not $dotnetPresent) {
    Write-Host 'The .NET SDK is what builds and runs this tool, so nothing starts without it.'
    Write-Host 'Install it, then run this again:'
    Write-Host ''
    Write-Host ("  winget install Microsoft.DotNet.SDK.{0}" -f $dotnetLine.Split('.')[0])
    Write-Host ("  https://dotnet.microsoft.com/download/dotnet/{0}" -f $dotnetLine)
    Write-Host ''
}

if (-not $nodePresent) {
    Write-Host 'Node is what serves the page you look at, so there is nothing to show without it.'
    Write-Host 'Install it, then run this again:'
    Write-Host ''
    Write-Host '  winget install OpenJS.NodeJS.LTS'
    Write-Host '  https://nodejs.org'
    Write-Host ''
}

Write-Host 'Nothing was installed and nothing was changed.'
Write-Host ''
exit 1
