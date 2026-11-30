[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$stateDirectory = Join-Path ([System.IO.Path]::GetTempPath()) "pems-rebaseline"
$stateFile = Join-Path $stateDirectory "audit-processes.json"

if (-not (Test-Path -LiteralPath $stateFile -PathType Leaf)) {
    Write-Host "No rebaselining audit environments are recorded as running."
    exit 0
}

$state = Get-Content -LiteralPath $stateFile -Raw | ConvertFrom-Json
foreach ($name in @("baseline", "current")) {
    $record = $state.$name
    if ($null -eq $record) { continue }
    $process = Get-Process -Id ([int]$record.pid) -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        Write-Host "$name is already stopped."
        continue
    }

    $actualStart = $process.StartTime.ToUniversalTime()
    $recordedStart = [DateTime]::Parse([string]$record.startTimeUtc).ToUniversalTime()
    if ([Math]::Abs(($actualStart - $recordedStart).TotalSeconds) -gt 1) {
        Write-Warning "PID $($record.pid) now belongs to another process; it was not stopped."
        continue
    }

    Stop-Process -Id $process.Id -Force
    Write-Host "Stopped $name (PID $($process.Id))."
}

Remove-Item -LiteralPath $stateFile -Force
Write-Host "Rebaselining audit environments are stopped. Logs remain in $stateDirectory."
