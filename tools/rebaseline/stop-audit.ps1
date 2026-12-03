[CmdletBinding()]
param(
    # SCRUM-931: stop only the apps this session started (default: the session of this worktree); -All stops every recorded session.
    [string]$Session,
    [switch]$All,
    # Also drop this session's copy of the current database (PEMS_AUDIT_REBASE_<SESSION>); the shared reference and source databases are never dropped.
    [switch]$DropDatabase,
    [string]$SqlServer = "localhost"
)

$ErrorActionPreference = "Stop"
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
. (Join-Path $PSScriptRoot "audit-session.ps1")
$root = Join-Path ([System.IO.Path]::GetTempPath()) "pems-rebaseline"

function Stop-AuditSession {
    param([Parameter(Mandatory = $true)][string]$StateFile)

    if (-not (Test-Path -LiteralPath $StateFile -PathType Leaf)) { return $false }
    $state = Get-Content -LiteralPath $StateFile -Raw | ConvertFrom-Json
    $label = if ($state.session) { "session '$($state.session)'" } else { "the shared environment (before SCRUM-931)" }
    foreach ($name in @("baseline", "current")) {
        $record = $state.$name
        if ($null -eq $record) { continue }
        $process = Get-Process -Id ([int]$record.pid) -ErrorAction SilentlyContinue
        if ($null -eq $process) {
            Write-Host "$name of $label is already stopped."
            continue
        }

        # the PID must still be the process this session started: a reused PID belongs to someone else
        $actualStart = $process.StartTime.ToUniversalTime()
        $recordedStart = [DateTime]::Parse([string]$record.startTimeUtc).ToUniversalTime()
        if ([Math]::Abs(($actualStart - $recordedStart).TotalSeconds) -gt 1) {
            Write-Warning "PID $($record.pid) now belongs to another process; it was not stopped."
            continue
        }

        Stop-Process -Id $process.Id -Force
        Write-Host "Stopped $name of $label (PID $($process.Id))."
    }
    Remove-Item -LiteralPath $StateFile -Force
    return $true
}

if ($All) {
    $files = @(Get-ChildItem -LiteralPath $root -Filter "audit-processes.json" -Recurse -File -ErrorAction SilentlyContinue)
    if ($files.Count -eq 0) { Write-Host "No rebaselining audit environments are recorded as running." }
    foreach ($file in $files) { Stop-AuditSession -StateFile $file.FullName | Out-Null }
    exit 0
}

$Session = Get-AuditSessionName -Session $Session -RepositoryRoot $repositoryRoot
$stateDirectory = Get-AuditStateDirectory -Session $Session
if (-not (Stop-AuditSession -StateFile (Join-Path $stateDirectory "audit-processes.json"))) {
    Write-Host "No audit environment of session '$Session' is recorded as running."
}
else {
    Write-Host "The audit environments of session '$Session' are stopped. Logs remain in $stateDirectory."
}

if ($DropDatabase) {
    $database = Get-AuditCurrentDatabase -Session $Session
    $query = "IF DB_ID(N'$database') IS NOT NULL BEGIN ALTER DATABASE [$database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$database]; END"
    $output = & sqlcmd -S $SqlServer -E -d master -b -I -Q $query 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Dropping $database failed: $($output | Out-String)" }
    Write-Host "Dropped $database."
}
