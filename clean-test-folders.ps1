<#
    Cleans up the folders the test suite leaves in the temp folder.

    The suite now creates its throwaway folders under %TEMP%\kn-tests\, one per test.
    Folders made by older runs, before that parent existed, sit directly in %TEMP%.

    Nothing is deleted by default: it lists each folder it would remove, then the count
    and total size, and stops. Pass -Delete to remove them. Pass -Quiet to see only the
    count and total, which is what a pull request comment needs; a folder skipped because
    it holds a link is still named, since it is left for a person to look at.

    Run it by hand with:
        powershell -NoProfile -ExecutionPolicy Bypass -File clean-test-folders.ps1
        powershell -NoProfile -ExecutionPolicy Bypass -File clean-test-folders.ps1 -Quiet
        powershell -NoProfile -ExecutionPolicy Bypass -File clean-test-folders.ps1 -Delete

    Windows PowerShell 5.1 is the version every Windows has, so this is written for it
    rather than for PowerShell 7, which is optional. That is also why the file is plain
    ASCII: 5.1 reads a script with no byte-order mark as ANSI.
#>

[CmdletBinding()]
param(
    [switch]$Delete,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'

# A folder younger than this may belong to a test that is still running.
$Cutoff = (Get-Date).AddDays(-1)
$TempRoot = [System.IO.Path]::GetTempPath()
$TestRoot = Join-Path $TempRoot 'kn-tests'

# Every prefix TempFolder is given today, plus its default. This list is only for folders
# older runs left directly in %TEMP%; folders under the parent above need no prefix.
$TestPrefixes = @(
    'kn-agent-',
    'kn-agent-stream-',
    'kn-base-',
    'kn-claude-',
    'kn-claude-buttons-',
    'kn-clone-',
    'kn-coordinator-',
    'kn-copied-',
    'kn-copy-',
    'kn-gate-',
    'kn-in-memory-',
    'kn-judge-',
    'kn-landing-',
    'kn-markers-',
    'kn-not-a-repository-',
    'kn-npm-',
    'kn-opencode-',
    'kn-pretend-',
    'kn-process-',
    'kn-record-',
    'kn-repo-',
    'kn-retry-',
    'kn-run-',
    'kn-runs-',
    'kn-second-copy-',
    'kn-sweep-',
    'kn-template-',
    'kn-wipe-'
)

# The tool writes these directly in %TEMP%, and so does the real code the tests run.
# Nothing here may touch them, under either parent.
$RefusedPrefixes = @(
    'kn-merge-',
    'kn-step-',
    'kn-pr-',
    'kn-aside-'
)

function Test-RefusedName {
    param([string]$Name)

    foreach ($prefix in $RefusedPrefixes) {
        if ($Name.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }

    return $false
}

function Test-TestName {
    param([string]$Name)

    foreach ($prefix in $TestPrefixes) {
        if ($Name.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }

    return $false
}

# A link inside could take a recursive delete outside the test folder, so such a folder is left for
# a person to look at. Listing does not follow links, so this sees the link itself.
function Test-HoldsLink {
    param([System.IO.DirectoryInfo]$Folder)

    if ($Folder.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
        return $true
    }

    $links = @(Get-ChildItem -LiteralPath $Folder.FullName -Recurse -Force -Attributes ReparsePoint -ErrorAction SilentlyContinue)

    return $links.Count -gt 0
}

function Get-FolderSize {
    param([string]$Path)

    $measured = Get-ChildItem -LiteralPath $Path -Recurse -File -Force -ErrorAction SilentlyContinue |
        Measure-Object -Property Length -Sum

    if ($null -eq $measured.Sum) {
        return 0
    }

    return $measured.Sum
}

function Format-Size {
    param([long]$Bytes)

    if ($Bytes -ge 1GB) { return ('{0:0.0} GB' -f ($Bytes / 1GB)) }
    if ($Bytes -ge 1MB) { return ('{0:0.0} MB' -f ($Bytes / 1MB)) }
    if ($Bytes -ge 1KB) { return ('{0:0.0} KB' -f ($Bytes / 1KB)) }
    return ('{0} B' -f $Bytes)
}

$stale = New-Object System.Collections.Generic.List[System.IO.DirectoryInfo]

if (Test-Path -LiteralPath $TestRoot) {
    foreach ($folder in Get-ChildItem -LiteralPath $TestRoot -Directory -Force) {
        if ($folder.LastWriteTime -ge $Cutoff) { continue }
        if (Test-RefusedName $folder.Name) { continue }

        if (Test-HoldsLink $folder) {
            Write-Output ('Skipped {0}: it holds a link to somewhere else.' -f $folder.FullName)
            continue
        }

        $stale.Add($folder)
    }
}

foreach ($folder in Get-ChildItem -LiteralPath $TempRoot -Directory -Force) {
    if ($folder.Name -eq 'kn-tests') { continue }
    if ($folder.LastWriteTime -ge $Cutoff) { continue }
    if (Test-RefusedName $folder.Name) { continue }
    if (-not (Test-TestName $folder.Name)) { continue }

    if (Test-HoldsLink $folder) {
        Write-Output ('Skipped {0}: it holds a link to somewhere else.' -f $folder.FullName)
        continue
    }

    $stale.Add($folder)
}

$totalBytes = [long]0
foreach ($folder in $stale) {
    $bytes = Get-FolderSize $folder.FullName
    $totalBytes += $bytes

    if (-not $Quiet) {
        Write-Output ('{0,10}  {1}' -f (Format-Size $bytes), $folder.FullName)
    }
}

if ($stale.Count -eq 0) {
    Write-Output 'No test folders older than a day to remove.'
    return
}

Write-Output ''
Write-Output ('{0} folder(s), {1} in total, older than {2:yyyy-MM-dd HH:mm}.' -f $stale.Count, (Format-Size $totalBytes), $Cutoff)

if (-not $Delete) {
    Write-Output 'Dry run: nothing deleted. Pass -Delete to remove them.'
    return
}

foreach ($folder in $stale) {
    try {
        Remove-Item -LiteralPath $folder.FullName -Recurse -Force -ErrorAction Stop

        if (-not $Quiet) {
            Write-Output ('Deleted {0}' -f $folder.FullName)
        }
    }
    catch {
        Write-Output ('Could not delete {0}: {1}' -f $folder.FullName, $_.Exception.Message)
    }
}
