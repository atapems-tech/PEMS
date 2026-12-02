[CmdletBinding()]
param(
    [string]$SecretsFile,
    [string]$BaselineRoot,
    [int]$BaselinePort = 5102,
    [int]$CurrentPort = 5103,
    [switch]$SkipBuild,
    # Bind to 127.0.0.1 for a local agent or developer audit (no Tailscale); the private Tailscale address stays the default for a remote auditor.
    [switch]$Local,
    # Apply the shared fixture (tools/rebaseline/fixture) to both audit databases before starting; safe to repeat.
    [switch]$Seed,
    # How long each site may take to answer after it starts (a busy machine needs more than the default).
    [int]$StartTimeoutSeconds = 30
)

$ErrorActionPreference = "Stop"
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
$workspaceRoot = Split-Path $repositoryRoot -Parent

if ([string]::IsNullOrWhiteSpace($SecretsFile)) {
    $SecretsFile = Join-Path $repositoryRoot "env/local.secrets.env"
}
if ([string]::IsNullOrWhiteSpace($BaselineRoot)) {
    $BaselineRoot = Join-Path $workspaceRoot "wt-old"
}

$stateDirectory = Join-Path ([System.IO.Path]::GetTempPath()) "pems-rebaseline"
$stateFile = Join-Path $stateDirectory "audit-processes.json"
$referenceCommit = "1cb3670a8d9f48ef40f68bbd988eaf87aa20f510"
$baselineDll = Join-Path $BaselineRoot "PEMS.Web/bin/Release/net10.0/PEMS.Web.dll"
$currentProject = Join-Path $repositoryRoot "PEMS.Web/PEMS.Web.csproj"
$currentDll = Join-Path $repositoryRoot "PEMS.Web/bin/Debug/net10.0/PEMS.Web.dll"
$startedProcesses = New-Object System.Collections.Generic.List[System.Diagnostics.Process]

function Read-EnvFile {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Secrets file not found: $Path. Copy env/local.secrets.env.example to env/local.secrets.env and supply local values."
    }

    $values = @{}
    foreach ($rawLine in Get-Content -LiteralPath $Path) {
        $line = $rawLine.Trim()
        if ($line.Length -eq 0 -or $line.StartsWith("#")) { continue }
        if ($line.StartsWith("export ")) { $line = $line.Substring(7).Trim() }
        $separator = $line.IndexOf("=")
        if ($separator -lt 1) { continue }
        $name = $line.Substring(0, $separator).Trim()
        $value = $line.Substring($separator + 1).Trim()
        if (($value.StartsWith('"') -and $value.EndsWith('"')) -or
            ($value.StartsWith("'") -and $value.EndsWith("'"))) {
            $value = $value.Substring(1, $value.Length - 2)
        }
        $values[$name] = $value
    }
    return $values
}

function Set-DatabaseName {
    param(
        [Parameter(Mandatory = $true)][string]$ConnectionString,
        [Parameter(Mandatory = $true)][string]$DatabaseName
    )

    $pattern = '(?i)(?<key>Initial\s+Catalog|Database)\s*=\s*(?<value>[^;]*)'
    if (-not [regex]::IsMatch($ConnectionString, $pattern)) {
        throw "ConnectionStrings__PEMSConnection must contain Database= or Initial Catalog=."
    }
    return [regex]::Replace(
        $ConnectionString,
        $pattern,
        { param($match) "$($match.Groups['key'].Value)=$DatabaseName" },
        1)
}

function Assert-PortAvailable {
    param([Parameter(Mandatory = $true)][int]$Port)
    $inUse = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() |
        Where-Object { $_.Port -eq $Port } |
        Select-Object -First 1
    if ($null -ne $inUse) { throw "TCP port $Port is already in use. Run npm run rebaseline:stop or choose another port." }
}

function Start-DotnetApp {
    param(
        [Parameter(Mandatory = $true)][string]$DllPath,
        [Parameter(Mandatory = $true)][string]$WorkingDirectory,
        [Parameter(Mandatory = $true)][hashtable]$Environment,
        [Parameter(Mandatory = $true)][string]$LogPrefix
    )

    $previous = @{}
    try {
        foreach ($entry in $Environment.GetEnumerator()) {
            $previous[$entry.Key] = [Environment]::GetEnvironmentVariable($entry.Key, "Process")
            [Environment]::SetEnvironmentVariable($entry.Key, [string]$entry.Value, "Process")
        }
        $stdout = Join-Path $stateDirectory "$LogPrefix.stdout.log"
        $stderr = Join-Path $stateDirectory "$LogPrefix.stderr.log"
        return Start-Process -FilePath "dotnet" -ArgumentList @("`"$DllPath`"") `
            -WorkingDirectory $WorkingDirectory -WindowStyle Hidden -PassThru `
            -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    }
    finally {
        foreach ($entry in $previous.GetEnumerator()) {
            [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, "Process")
        }
    }
}

function Wait-ForApp {
    param(
        [Parameter(Mandatory = $true)][System.Diagnostics.Process]$Process,
        [Parameter(Mandatory = $true)][string]$Url,
        [Parameter(Mandatory = $true)][string]$Name
    )

    $deadline = (Get-Date).AddSeconds([Math]::Max(10, $StartTimeoutSeconds))
    while ((Get-Date) -lt $deadline) {
        if ($Process.HasExited) {
            throw "$Name exited during startup. Read $stateDirectory/$($Name.ToLower()).stderr.log."
        }
        try {
            Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 2 | Out-Null
            return
        }
        catch {
            Start-Sleep -Seconds 1
        }
    }
    throw "$Name did not answer within $StartTimeoutSeconds seconds (try -StartTimeoutSeconds 120). Read the logs in $stateDirectory."
}

try {
    if (Test-Path -LiteralPath $stateFile) {
        throw "An audit state file already exists at $stateFile. Run npm run rebaseline:stop first."
    }

    if ($Local) {
        $tailscaleIp = "127.0.0.1"
    } else {
        $tailscale = Get-Command "tailscale" -ErrorAction SilentlyContinue
        if ($null -eq $tailscale) {
            throw "Tailscale is not installed or is not on PATH. Install it from https://tailscale.com/download/windows and sign in to the audit tailnet, or use -Local for an audit on this machine."
        }
        $tailscaleIp = (& $tailscale.Source ip -4 | Select-Object -First 1).Trim()
        $parsedIp = $null
        if (-not [System.Net.IPAddress]::TryParse($tailscaleIp, [ref]$parsedIp)) {
            throw "Tailscale is not connected. Sign in, confirm tailscale status, and retry."
        }
    }

    if ($Seed) {
        foreach ($database in @("PEMS_AUDIT_OLD", "PEMS_AUDIT_REBASE")) {
            & python (Join-Path $PSScriptRoot "seed-fixture.py") --database $database
            if ($LASTEXITCODE -ne 0) { throw "Seeding the fixture into $database failed." }
        }
    }

    Assert-PortAvailable -Port $BaselinePort
    Assert-PortAvailable -Port $CurrentPort
    if (-not (Test-Path -LiteralPath $baselineDll -PathType Leaf)) {
        throw "Baseline build not found: $baselineDll. Keep wt-old at 1cb3670a and build its PEMS.Web Release output once."
    }
    $baselineCommit = (& git -c "safe.directory=$BaselineRoot" -C $BaselineRoot rev-parse HEAD 2>$null).Trim()
    if ($LASTEXITCODE -ne 0 -or $baselineCommit -ne $referenceCommit) {
        throw "Baseline checkout must be exactly $referenceCommit; found '$baselineCommit'."
    }

    $secrets = Read-EnvFile -Path $SecretsFile
    if (-not $secrets.ContainsKey("ConnectionStrings__PEMSConnection") -or
        [string]::IsNullOrWhiteSpace($secrets["ConnectionStrings__PEMSConnection"])) {
        throw "ConnectionStrings__PEMSConnection is missing from $SecretsFile."
    }

    if (-not $SkipBuild) {
        Write-Host "Building the current PEMS.Web project..."
        # a fresh worktree has no restore output yet: restore once, later builds skip it
        $buildArguments = @("build", $currentProject, "--nologo", "-v:q", "-m:2", "-nodeReuse:false")
        if (Test-Path -LiteralPath (Join-Path (Split-Path $currentProject -Parent) "obj/project.assets.json")) { $buildArguments += "--no-restore" }
        & dotnet @buildArguments
        if ($LASTEXITCODE -ne 0) { throw "Current PEMS.Web build failed with exit code $LASTEXITCODE." }
    }
    if (-not (Test-Path -LiteralPath $currentDll -PathType Leaf)) {
        throw "Current build not found: $currentDll. Run without -SkipBuild."
    }

    New-Item -ItemType Directory -Path $stateDirectory -Force | Out-Null
    $commonEnvironment = @{}
    foreach ($entry in $secrets.GetEnumerator()) { $commonEnvironment[$entry.Key] = $entry.Value }
    $commonEnvironment["PEMS_ENV"] = "local"
    $commonEnvironment["ASPNETCORE_ENVIRONMENT"] = "Development"
    $commonEnvironment["DOTNET_ENVIRONMENT"] = "Development"
    $commonEnvironment["Database__CreateIfMissing"] = "false"
    $commonEnvironment["Database__MigrateOnStartup"] = "false"

    $baselineEnvironment = $commonEnvironment.Clone()
    $baselineEnvironment["ConnectionStrings__PEMSConnection"] = Set-DatabaseName `
        -ConnectionString $secrets["ConnectionStrings__PEMSConnection"] -DatabaseName "PEMS_AUDIT_OLD"
    $baselineEnvironment["ASPNETCORE_URLS"] = "http://${tailscaleIp}:$BaselinePort"

    $currentEnvironment = $commonEnvironment.Clone()
    $currentEnvironment["ConnectionStrings__PEMSConnection"] = Set-DatabaseName `
        -ConnectionString $secrets["ConnectionStrings__PEMSConnection"] -DatabaseName "PEMS_AUDIT_REBASE"
    $currentEnvironment["ASPNETCORE_URLS"] = "http://${tailscaleIp}:$CurrentPort"

    $baselineProcess = Start-DotnetApp -DllPath $baselineDll -WorkingDirectory (Split-Path $baselineDll -Parent) `
        -Environment $baselineEnvironment -LogPrefix "baseline"
    $startedProcesses.Add($baselineProcess)
    $currentProcess = Start-DotnetApp -DllPath $currentDll -WorkingDirectory (Split-Path $currentDll -Parent) `
        -Environment $currentEnvironment -LogPrefix "current"
    $startedProcesses.Add($currentProcess)

    Wait-ForApp -Process $baselineProcess -Url "http://${tailscaleIp}:$BaselinePort/" -Name "Baseline"
    Wait-ForApp -Process $currentProcess -Url "http://${tailscaleIp}:$CurrentPort/" -Name "Current"

    $currentCommit = (& git -c "safe.directory=$repositoryRoot" -C $repositoryRoot rev-parse HEAD).Trim()
    # SCRUM-925: on a detached HEAD git prints nothing; "$(...)" turns that into an empty string instead of null
    $currentBranch = "$(& git -c "safe.directory=$repositoryRoot" -C $repositoryRoot branch --show-current)".Trim()
    if ([string]::IsNullOrWhiteSpace($currentBranch)) {
        $currentBranch = "detached HEAD at $("$(& git -c "safe.directory=$repositoryRoot" -C $repositoryRoot rev-parse --short HEAD)".Trim())"
    }

    $state = @{
        startedAtUtc = [DateTime]::UtcNow.ToString("o")
        tailscaleIp = $tailscaleIp
        referenceCommit = $referenceCommit
        currentCommit = $currentCommit
        currentBranch = $currentBranch
        baseline = @{
            pid = $baselineProcess.Id
            startTimeUtc = $baselineProcess.StartTime.ToUniversalTime().ToString("o")
            url = "http://${tailscaleIp}:$BaselinePort/LetterCompose/Compose"
        }
        current = @{
            pid = $currentProcess.Id
            startTimeUtc = $currentProcess.StartTime.ToUniversalTime().ToString("o")
            url = "http://${tailscaleIp}:$CurrentPort/f/letter-compose"
        }
    }
    $state | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $stateFile -Encoding UTF8

    Write-Host ""
    Write-Host "Private audit environments are ready."
    Write-Host "Baseline commit: $referenceCommit"
    Write-Host "Baseline URL:    $($state.baseline.url)"
    Write-Host "Current branch:  $currentBranch"
    Write-Host "Current commit:  $currentCommit"
    Write-Host "Current URL:     $($state.current.url)"
    Write-Host "Share these URLs only with a colleague signed in to the same Tailscale network."
    Write-Host "Stop both environments with: npm run rebaseline:stop"
}
catch {
    foreach ($process in $startedProcesses) {
        if ($null -ne $process -and -not $process.HasExited) {
            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        }
    }
    throw
}
