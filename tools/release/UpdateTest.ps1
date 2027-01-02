<#
.SYNOPSIS
  The test environment of updates: a real installation on this computer, updated by one file (docs/guidelines/05, "The test environment of updates").

.DESCRIPTION
  Build     publishes the program of this checkout as its version, signs it with the key of this environment and makes its installer. Run it on
            origin/main first, then on the branch update-test: the second run also makes the update files between the two.
  Install   runs the installer of the origin, a clean first installation, and keeps its database and data, to start again from them.
  Update    gives the installation an update file, as the page does, starts it, waits for the end and compares the data.
            good: a right file; damaged: one byte is different; broken: its program does not open, so the update goes back.
  Look      says what is installed and how the last update ended. It changes nothing.
  Again     brings back the origin: program, database and data.

  Only the folder -Root and databases whose name starts with PEMS_NEW_TRY are changed. Install, Update and Again need an administrator of Windows.

.EXAMPLE
  tools\release\UpdateTest.ps1 Update -File broken
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)][ValidateSet('Build', 'Install', 'Update', 'Look', 'Again')][string]$Do,
    [ValidateSet('good', 'damaged', 'broken')][string]$File = 'good',
    [string]$Root = 'C:\titan-wt\update-test',
    [string]$Server = 'localhost',
    [string]$Database = 'PEMS_NEW_TRY',
    [int]$Port = 8449,
    [string]$MakeNsis = 'C:\titan-wt\tools\nsis-3.13\app\nsis-3.13\makensis.exe'
)
$ErrorActionPreference = 'Stop'
if ($Database -notlike 'PEMS_NEW_TRY*') { throw 'Only a database whose name starts with PEMS_NEW_TRY belongs to this environment.' }
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$instance = 'PEMS-UpdateTest'
$versions, $keys, $installed, $data, $kept = 'versions', 'keys', 'program', 'data', 'origin' | ForEach-Object { Join-Path $Root $_ }
$stateFile = Join-Path $data 'updates\state.json'
$answers = Join-Path $Root 'answers.env'

function Invoke-Tool([string]$What, [scriptblock]$Run) {
    Write-Host "== $What"
    & $Run | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit $LASTEXITCODE)." }
}
function Invoke-Vendor { $env:VendorTool__Mode = 'true'; dotnet run --project tools/PemsVendorTool -- update-test @args }

function Assert-Administrator {
    $me = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw "Open PowerShell as an administrator for '$Do': it works on services of Windows." }
}

function Invoke-Sql([string]$Sql, [string]$On = 'master') {
    $connection = New-Object System.Data.SqlClient.SqlConnection "Server=$Server;Database=$On;Integrated Security=True;TrustServerCertificate=True;Pooling=False"
    $connection.Open()
    try {
        $command = $connection.CreateCommand(); $command.CommandText = $Sql; $command.CommandTimeout = 1800
        $table = New-Object System.Data.DataTable
        $table.Load($command.ExecuteReader())
        return , $table
    }
    finally { $connection.Close() }
}

# Rows and a checksum of every table, and the hash of every file a user or the installer made; what an update writes itself is left out
function Get-AllContent {
    $found = [ordered]@{}
    $own = 'DatabaseUpdateRuns', 'AppliedPackages', '__EFMigrationsHistory', 'AuditLogs', 'SystemLogs'
    foreach ($t in (Invoke-Sql 'SELECT s.name + ''.'' + t.name AS n, ''['' + s.name + ''].['' + t.name + '']'' AS q FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name <> ''HangFire'' ORDER BY 1' $Database).Rows) {
        if ($own -contains ($t.n -split '\.')[-1]) { continue }
        $columns = (Invoke-Sql "SELECT '[' + name + ']' AS c FROM sys.columns WHERE object_id = OBJECT_ID(N'$($t.q)') AND system_type_id NOT IN (34, 35, 99, 241) AND is_computed = 0 AND system_type_id <> 189" $Database).Rows.c -join ','
        $row = (Invoke-Sql "SELECT COUNT_BIG(*) AS n, ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM($columns)), 0) AS c FROM $($t.q)" $Database).Rows[0]
        $found[$t.n] = "$($row.n) rows, $($row.c)"
    }
    foreach ($part in 'settings', 'secrets', 'uploads') {
        foreach ($f in Get-ChildItem (Join-Path $data $part) -Recurse -File) { $found[$f.FullName.Substring($data.Length + 1)] = (Get-FileHash $f.FullName).Hash }
    }
    return $found
}
function Compare-Content($Before, $After) {
    $changed = @($Before.Keys | Where-Object { $After[$_] -ne $Before[$_] } | ForEach-Object { "  $_`: $($Before[$_]) -> $(if ($After[$_]) { $After[$_] } else { 'gone' })" })
    $new = @($After.Keys | Where-Object { -not $Before.Contains($_) } | ForEach-Object { "  $_`: new, $($After[$_])" })
    Write-Host "Compared $($Before.Count) tables and files: $($changed.Count) changed, $($new.Count) new."
    $changed + $new | Out-Host
}

function Get-State { if (Test-Path $stateFile) { Get-Content $stateFile -Raw -Encoding UTF8 | ConvertFrom-Json } }
function Set-State($State) {
    [IO.File]::WriteAllText("$stateFile.half", ($State | ConvertTo-Json -Depth 5))
    Move-Item "$stateFile.half" $stateFile -Force
}
function Wait-State([string[]]$Stages, [int]$Minutes = 40) {
    $end, $last = (Get-Date).AddMinutes($Minutes), ''
    while ((Get-Date) -lt $end) {
        $now = Get-State
        if ($now.stage -ne $last) { $last = $now.stage; Write-Host ("  {0:HH:mm:ss} {1} {2} {3}" -f (Get-Date), $now.stage, $now.fault, $now.detail) }
        if ($Stages -contains $now.stage) { return $now }
        Start-Sleep -Seconds 2
    }
    throw "The update stands at '$last' since $Minutes minutes."
}
function Stop-Installation { foreach ($s in "$instance-Updater", $instance) { Stop-Service $s -Force } }
function Copy-Folder([string]$From, [string]$To) {
    robocopy $From $To /MIR /COPYALL /R:5 /W:2 /NFL /NDL /NJH /NJS | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "$From could not be copied to $To (robocopy $LASTEXITCODE)." }
}
function Wait-Open {
    [Net.ServicePointManager]::ServerCertificateValidationCallback = { $true }   # the own certificate of this installation, on localhost only
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    $end = (Get-Date).AddMinutes(20)
    while ((Get-Date) -lt $end) {
        try { $said = (New-Object Net.WebClient).DownloadString("https://localhost:$Port/health/ready") | ConvertFrom-Json; if ($said.state -eq 'Ready') { return $said } } catch { }
        Start-Sleep -Seconds 2
    }
    throw 'The program did not open in 20 minutes; its log is in the folder logs of the data.'
}

switch ($Do) {
    'Build' {
        Push-Location $repo
        try {
            $version = ([xml](Get-Content 'Directory.Build.props' -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
            Invoke-Tool 'Key' { Invoke-Vendor keys $keys }
            Copy-Item (Join-Path $keys 'development-keys.json') 'PEMS.Licensing\Crypto' -Force   # git ignores it, and a release is built without it
            $program = Join-Path $versions "$version\program"
            if (Test-Path $program) { Remove-Item $program -Recurse -Force }
            foreach ($project in 'PEMS.Updater', 'PEMS.Web') {
                Invoke-Tool "Program $project $version" {
                    dotnet publish "$project/$project.csproj" -c Release -r win-x64 --self-contained true '-p:SatelliteResourceLanguages=en%3Bfa' -p:DebugType=portable -p:PemsEnv=production `
                        "-p:PathMap=$repo=/_/" -m:2 -o $program --nologo -v quiet
                }
            }
            Copy-Item 'THIRD-PARTY-NOTICES.txt' $program
            Invoke-Tool 'List' { python tools/release/release_list.py $program --symbols (Join-Path $versions "$version\symbols") }
            Invoke-Tool 'Signature' { Invoke-Vendor sign $keys $program }

            & 'deploy\installer\Build-Installer.ps1' -Version $version -ProgramFolder $program -OutFile (Join-Path $versions "$version\PEMS-Setup-$version.exe") -MakeNsis $MakeNsis | Out-Host

            $origin = Get-ChildItem $versions -Directory | Where-Object { $_.Name -ne $version } | Select-Object -First 1
            if (-not $origin) { Write-Host "The origin $version is built."; return }
            $files = New-Item (Join-Path $Root 'files') -ItemType Directory -Force
            $from, $made = (Join-Path $origin.FullName 'program'), (Join-Path $keys "pems-$($origin.Name)-$version.pemsupdate")
            Invoke-Tool 'Update file: good' { Invoke-Vendor file $keys $from $program }
            $bytes = [IO.File]::ReadAllBytes($made)
            [IO.File]::WriteAllBytes((Join-Path $files 'good.pemsupdate'), $bytes)
            $bytes[[int]($bytes.Length / 2)] = $bytes[[int]($bytes.Length / 2)] -bxor 1
            [IO.File]::WriteAllBytes((Join-Path $files 'damaged.pemsupdate'), $bytes)

            # the same version with an address no computer has: it passes the trial, which serves no page, and ends when it opens
            $broken = Join-Path $Root 'broken'
            if (Test-Path $broken) { Remove-Item $broken -Recurse -Force }
            Copy-Item $program $broken -Recurse
            Remove-Item (Join-Path $broken 'pems-list.json')
            Add-Content (Join-Path $broken 'env\production.env') "`nKestrel__Endpoints__Broken__Url=http://203.0.113.1:9" -Encoding ASCII
            Invoke-Tool 'List' { python tools/release/release_list.py $broken }
            Invoke-Tool 'Signature' { Invoke-Vendor sign $keys $broken }
            Invoke-Tool 'Update file: broken' { Invoke-Vendor file $keys $from $broken }
            Move-Item $made (Join-Path $files 'broken.pemsupdate') -Force
            Remove-Item $broken -Recurse -Force
        }
        finally { Pop-Location }
    }
    'Install' {
        Assert-Administrator
        $origin = Get-ChildItem $versions -Directory | Sort-Object { [version]$_.Name } | Select-Object -First 1
        [IO.File]::WriteAllLines($answers, [string[]]@("Install__Instance=$instance", 'Install__Test=yes', "Install__ProgramFolder=$installed", "Data__Directory=$data", "Install__Port=$Port",
            "Install__Address=https://localhost:$Port", "Install__DatabaseServer=$Server", "Install__DatabaseName=$Database", "Install__Firewall=no"))
        if (Get-Service $instance -ErrorAction SilentlyContinue) { throw "$instance is installed. 'Again' brings its origin back; for a new one remove it in the settings of Windows first." }
        $tables = (Invoke-Sql "SELECT COUNT(*) AS n FROM sys.tables" $Database).Rows[0].n
        if ($tables -gt 0) { throw "$Database has $tables tables. A first installation needs it empty." }
        Write-Host "== Install $($origin.Name)"
        $setup = Start-Process (Join-Path $origin.FullName "PEMS-Setup-$($origin.Name).exe") -ArgumentList '/S', "/INSTANCE=$instance", "/ANSWERS=$answers", "/D=$installed" -Wait -PassThru
        if ($setup.ExitCode -ne 0) { throw "The installer ended with $($setup.ExitCode); its log is install.log in $data\logs or the temporary files." }
        Wait-Open | Out-Null
        [IO.File]::WriteAllText((Join-Path $data 'uploads\update-test.txt'), 'A file of a user.')
        Stop-Installation
        New-Item $kept -ItemType Directory -Force | Out-Null
        $engine = (Invoke-Sql "SELECT TOP 1 service_account AS a FROM sys.dm_server_services WHERE servicename LIKE 'SQL Server (%'").Rows[0].a
        icacls $kept /grant "${engine}:(OI)(CI)M" | Out-Null
        Invoke-Sql "BACKUP DATABASE [$Database] TO DISK = N'$kept\database.bak' WITH COPY_ONLY, INIT, CHECKSUM" | Out-Null
        Copy-Folder $data "$kept\data"
        [IO.File]::WriteAllText("$kept\version.txt", $origin.Name)
        foreach ($s in $instance, "$instance-Updater") { Start-Service $s }
        Write-Host "Version $((Wait-Open).version) runs at https://localhost:$Port, and its origin is kept."
    }
    'Update' {
        Assert-Administrator
        if ((Get-State) -and (Get-State).stage -notin 'done', 'wentBack', 'refused') { throw "An update is going on: $((Get-State).stage)." }
        Wait-Open | Out-Null
        $before = Get-AllContent
        New-Item (Split-Path $stateFile) -ItemType Directory -Force | Out-Null
        Copy-Item (Join-Path $Root "files\$File.pemsupdate") (Join-Path (Split-Path $stateFile) 'update.pemsupdate') -Force
        Set-State ([ordered]@{ file = 'update.pemsupdate'; stage = 'uploaded'; sinceUtc = [DateTime]::UtcNow.ToString('o'); by = 'update-test' })
        $state = Wait-State 'tried', 'refused'
        if ($state.stage -eq 'tried') {
            $state | Add-Member startAtUtc ([DateTime]::UtcNow.ToString('o')) -Force
            Set-State $state
            $state = Wait-State 'done', 'wentBack', 'needsHelp', 'refused'
        }
        Write-Host "Ended: $($state.stage). Version $((Wait-Open).version) is open."
        Compare-Content $before (Get-AllContent)
    }
    'Look' {
        Get-Service "$instance*" -ErrorAction SilentlyContinue | Format-Table Name, Status -AutoSize | Out-Host
        Get-ChildItem $versions, (Join-Path $installed 'versions') -Directory -ErrorAction SilentlyContinue | Select-Object -ExpandProperty FullName | Out-Host
        (Invoke-Sql 'SELECT d.name, SUSER_SNAME(d.owner_sid) AS owner, d.state_desc FROM sys.databases d WHERE d.name LIKE ''PEMS[_]NEW[_]TRY%''') | Format-Table -AutoSize | Out-Host
        Get-State | Format-List | Out-Host
    }
    'Again' {
        Assert-Administrator
        $version = (Get-Content "$kept\version.txt" -Raw).Trim()
        Stop-Installation
        foreach ($s in @($instance, 'PEMS.Web.exe'), @("$instance-Updater", 'PEMS.Updater.exe')) {
            $set = Get-CimInstance Win32_Service -Filter "Name = '$($s[0])'" | Invoke-CimMethod -MethodName Change -Arguments @{ PathName = "`"$installed\versions\$version\$($s[1])`"" }
            if ($set.ReturnValue -ne 0) { throw "The service $($s[0]) keeps its version (Windows says $($set.ReturnValue))." }
        }
        if (-not (Test-Path "$installed\versions\$version")) { Copy-Item (Join-Path $versions "$version\program") "$installed\versions\$version" -Recurse }
        Get-ChildItem "$installed\versions" | Where-Object { $_.Name -ne $version } | Remove-Item -Recurse -Force
        Invoke-Sql "ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE [$Database] FROM DISK = N'$kept\database.bak' WITH REPLACE, CHECKSUM; ALTER DATABASE [$Database] SET MULTI_USER" | Out-Null
        Invoke-Sql "ALTER AUTHORIZATION ON DATABASE::[$Database] TO [NT SERVICE\$instance]" | Out-Null
        Copy-Folder "$kept\data" $data
        foreach ($s in $instance, "$instance-Updater") { Start-Service $s }
        Write-Host "Version $((Wait-Open).version) is back, as it was installed."
    }
}
