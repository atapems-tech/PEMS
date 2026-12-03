# SCRUM-931: the names of one session's rebaselining audit environment, shared by start-audit.ps1 and stop-audit.ps1.
# A session is one worktree (by default its folder name), so parallel sessions never share state, ports, the current database or host names.

function Get-AuditSessionName {
    param([string]$Session, [Parameter(Mandatory = $true)][string]$RepositoryRoot)
    if ([string]::IsNullOrWhiteSpace($Session)) { $Session = Split-Path $RepositoryRoot -Leaf }
    $name = ($Session.ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
    if ($name.Length -gt 30) { $name = $name.Substring(0, 30).TrimEnd('-') }
    if ([string]::IsNullOrWhiteSpace($name)) { throw "The session name '$Session' has no letters or digits." }
    return $name
}

function Get-AuditStateDirectory {
    param([Parameter(Mandatory = $true)][string]$Session)
    return Join-Path (Join-Path ([System.IO.Path]::GetTempPath()) "pems-rebaseline") $Session
}

function Get-AuditCurrentDatabase {
    param([Parameter(Mandatory = $true)][string]$Session)
    return "PEMS_AUDIT_REBASE_" + ($Session.ToUpperInvariant() -replace '-', '_')
}
