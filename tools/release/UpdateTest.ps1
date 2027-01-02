<#
.SYNOPSIS
  The test environment of updates: a real installation on this computer, updated by one file (docs/guidelines/05, "The test environment of updates").

.DESCRIPTION
  Prove     a clean first installation, about 8 minutes; one of before is removed. Without a licence PEMS opens only its setup page, so what comes next is
            done in the browser: the setup page shows the licence key, the vendor tool makes the licence file for it, and the setup page takes the file
            and makes the administrator.
  Updates   after that, about 15 minutes: keeps the installation as it is now, runs the three update files and brings what was kept back.
  Vendor    opens the vendor tool of this environment in the browser, with its own data and the key of this environment; it ends with Ctrl+C.
  Build     publishes the program of this checkout as its version, signs it with the key of this environment and makes its installer. Run it on
            origin/main first, then on the branch update-test: the second run also makes the update files between the two.
  Install   runs the installer of the origin, a clean first installation.
  Update    gives the installation an update file, as the page does, starts it, waits for the end and compares the data.
            good: a right file; damaged: one byte is different; broken: its program does not open, so the update goes back.
  Look      says what is installed and how the last update ended. It changes nothing.
  Again     brings back what Updates kept: program, database and data.
  Remove    removes the installation, its folders and what lies in its database, for a clean first installation.

  Every action says which step it is at, what goes on and for how long; the report at the end is also in report.txt of -Root.

  Only the folder -Root and databases whose name starts with PEMS_NEW_TRY are changed. Prove, Updates, Install, Update, Again and Remove need an administrator of Windows.

.EXAMPLE
  tools\release\UpdateTest.ps1 Update -File broken
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)][ValidateSet('Prove', 'Updates', 'Vendor', 'Build', 'Install', 'Update', 'Look', 'Again', 'Remove')][string]$Do,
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
$versions, $vendor, $keys, $installed, $data, $kept = 'versions', 'vendor', 'vendor\keys', 'program', 'data', 'origin' | ForEach-Object { Join-Path $Root $_ }
$stateFile = Join-Path $data 'updates\state.json'
$answers = Join-Path $Root 'answers.env'
$installLog = Join-Path $data 'logs\install.log'
$address = "https://localhost:$Port"
$vendorAddress = 'http://127.0.0.1:5290'

# ---------- what the person in front of the window sees
$script:at, $script:of, $script:since, $script:results, $script:lines = 0, 1, (Get-Date), @(), @()
function Get-Span([datetime]$From) { $t = (Get-Date) - $From; '{0}:{1:00}' -f [Math]::Floor($t.TotalMinutes), $t.Seconds }
function Say([string]$Line = '') { Write-Host $Line; $script:lines += $Line }
# The bar at the top of the window: what goes on right now and how long this step has been at work
function Show-Life([string]$Now) { Write-Progress -Activity "Step $script:at of $script:of - $(Get-Span $script:since) minutes" -Status $Now -PercentComplete (100 * ($script:at - 1) / $script:of) }

# One step: says what is expected, does it and keeps what came of it. The work gives @{ Passed; Happened }
function Invoke-Step([string]$What, [string]$Expected, [scriptblock]$Work) {
    $script:at++; $script:since = Get-Date
    Say "`nStep $script:at of $script:of`: $What"
    Say "  Expected:  $Expected"
    $result = [pscustomobject]@{ At = $script:at; What = $What; Passed = $false; Happened = ''; Time = '' }
    $script:results += $result
    try {
        $came = & $Work | Select-Object -Last 1
        $result.Passed, $result.Happened = $came.Passed, $came.Happened
    }
    catch { $result.Happened = "It stopped: $($_.Exception.Message)"; throw }
    finally {
        $result.Time = Get-Span $script:since
        Write-Progress -Activity 'x' -Completed
        Say "  Happened:  $($result.Happened)"
        Say "  $(if ($result.Passed) { 'PASSED' } else { 'NOT AS EXPECTED' }) after $($result.Time) minutes"
    }
}

# What PEMS says about itself; an error while it does not answer
function Get-Ready {
    [Net.ServicePointManager]::ServerCertificateValidationCallback = { $true }   # the own certificate of this installation, on localhost only
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    (New-Object Net.WebClient).DownloadString("$address/health/ready") | ConvertFrom-Json
}

# The setup page makes the licence and the first user together
function Test-Licensed { (Invoke-Sql 'SELECT COUNT(*) AS n FROM AspNetUsers' $Database).Rows[0].n -gt 0 }

# What stands now, in words
function Get-Standing {
    if (-not (Get-Service $instance -ErrorAction SilentlyContinue)) { return 'Nothing is installed.' }
    try { "Version $((Get-Ready).version) is open at $address. $(if (Test-Licensed) { 'It has its licence and its administrator.' } else { 'It waits for its licence and its administrator.' })" }
    catch { "The installation is there, but it is not open. Its log is in $data\logs." }
}

# Runs the steps of an action and closes with the report, also when one of them stops
function Invoke-All([string]$Intro, [int]$Steps, [scriptblock]$Work, [string[]]$Next = @()) {
    $begun = Get-Date; $script:of = $Steps; $stopped = $null
    Say $Intro
    Say "Nothing has to be done meanwhile. The bar at the top of the window moves while it works."
    try { & $Work } catch { $stopped = $_ }
    $bad = @($script:results | Where-Object { -not $_.Passed })
    Say "`n============ REPORT ============"
    foreach ($x in $script:results) { Say ("{0,-16} {1}. {2} ({3} minutes)" -f $(if ($x.Passed) { 'passed' } else { 'NOT AS EXPECTED' }), $x.At, $x.What, $x.Time); Say ("{0,-16}    {1}" -f '', $x.Happened) }
    if ($script:results.Count -lt $Steps) { Say "Not done any more: $($Steps - $script:results.Count) of $Steps steps." }
    Say "`nResult:   $(if ($bad.Count -eq 0 -and -not $stopped) { 'everything went as expected.' } else { "$($bad.Count) of $Steps steps did not go as expected." })"
    Say "Took:     $(Get-Span $begun) minutes"
    Say "Now:      $(Get-Standing)"
    if (-not $stopped) { foreach ($line in $Next) { Say "Next:     $line" } }
    else {
        Say "Next:     $(if (Test-Path "$kept\version.txt") { "'UpdateTest.ps1 Again' brings the version of before the updates back;" } else { '' }) 'UpdateTest.ps1 Prove' begins from nothing. Keep the report for the developer."
        $script:lines += "`nFor the developer: $($stopped | Out-String)$($stopped.ScriptStackTrace)"
    }
    $file = Join-Path $Root 'report.txt'
    [IO.File]::WriteAllLines($file, [string[]](@("$(Get-Date -Format 'yyyy-MM-dd HH:mm')  UpdateTest.ps1 $Do") + $script:lines))
    Write-Host "Report:   $file"
    if ($stopped -or $bad.Count) { exit 1 }
}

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

# Rows and a checksum of every table, and the hash of every file a user or the installer made; what an update or a start writes itself is left out
function Get-AllContent {
    $found, $script:rows = [ordered]@{}, 0
    $own = 'DatabaseUpdateRuns', 'AppliedPackages', '__EFMigrationsHistory', 'AuditLogs', 'SystemLogs', 'LicenseSeal', 'LicenseEvent'
    foreach ($t in (Invoke-Sql 'SELECT s.name + ''.'' + t.name AS n, ''['' + s.name + ''].['' + t.name + '']'' AS q FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name <> ''HangFire'' ORDER BY 1' $Database).Rows) {
        if ($own -contains ($t.n -split '\.')[-1]) { continue }
        $columns = (Invoke-Sql "SELECT '[' + name + ']' AS c FROM sys.columns WHERE object_id = OBJECT_ID(N'$($t.q)') AND system_type_id NOT IN (34, 35, 99, 241) AND is_computed = 0 AND system_type_id <> 189" $Database).Rows.c -join ','
        $row = (Invoke-Sql "SELECT COUNT_BIG(*) AS n, ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM($columns)), 0) AS c FROM $($t.q)" $Database).Rows[0]
        $found[$t.n] = "$($row.n) rows, $($row.c)"
        $script:rows += $row.n
        if ($found.Count % 25 -eq 0) { Show-Life "Reading every table to compare it: $($found.Count) so far" }
    }
    foreach ($part in 'settings', 'secrets', 'uploads') {
        foreach ($f in Get-ChildItem (Join-Path $data $part) -Recurse -File) { $found[$f.FullName.Substring($data.Length + 1)] = (Get-FileHash $f.FullName).Hash }
    }
    return $found
}
# Says what changed and gives the sentence for the report; new tables are what an update may bring
function Compare-Content($Before, $After) {
    $changed = @($Before.Keys | Where-Object { $After[$_] -ne $Before[$_] } | ForEach-Object { "  $_`: $($Before[$_]) -> $(if ($After[$_]) { $After[$_] } else { 'gone' })" })
    $new = @($After.Keys | Where-Object { -not $Before.Contains($_) })
    foreach ($line in $changed) { Say "  $line" }
    return @{ Changed = $changed.Count; Told = "$($Before.Count) tables and files with $('{0:N0}' -f $script:rows) rows were compared: $($changed.Count) changed or lost, $($new.Count) new$(if ($new) { " ($($new -join ', '))" })." }
}

function Get-State { if (Test-Path $stateFile) { Get-Content $stateFile -Raw -Encoding UTF8 | ConvertFrom-Json } }
function Set-State($State) {
    [IO.File]::WriteAllText("$stateFile.half", ($State | ConvertTo-Json -Depth 5))
    Move-Item "$stateFile.half" $stateFile -Force
}
$told = @{
    uploaded = 'The file is there. PEMS checks its signature and every file in it.'
    checked = 'The file is right. The new version tries itself on a copy of the database.'
    tried = 'The trial lost nothing. The update begins and PEMS closes.'
    saved = 'The backup is made. The service changes over to the new version.'
    switched = 'The new version starts and brings the database to its state.'
    goingBack = 'The new version did not open. The old one and its data come back.'
    done = 'The new version is open.'
    wentBack = 'The old version and its data are back.'
    refused = 'PEMS refused the file and changed nothing.'
    needsHelp = 'The way back did not work either. Somebody has to look at the log.'
}
# How it ended: the reason in the words of the update page when there is one
function Get-End($State) {
    if (-not $State.fault) { return $told[$State.stage] }
    Add-Type -AssemblyName System.Web.Extensions   # ConvertFrom-Json stops at two names that differ only in their capitals
    $reader = New-Object Web.Script.Serialization.JavaScriptSerializer -Property @{ MaxJsonLength = 100MB }
    $texts = $reader.DeserializeObject([IO.File]::ReadAllText((Join-Path $repo 'PEMS.UI.Abstractions\default-texts.json')))['texts']
    ($texts["update.fault.$($State.fault)"]['en'] -f $State.detail, $State.from).Trim()
}
function Wait-State([string[]]$Stages, [int]$Minutes = 40) {
    $end = (Get-Date).AddMinutes($Minutes)
    while ((Get-Date) -lt $end) {
        $now = Get-State
        if ($now.stage -ne $script:last) { $script:last = $now.stage; Say ("  {0:HH:mm:ss}  {1}" -f (Get-Date), $told[$now.stage]) }
        if ($Stages -contains $now.stage) { return $now }
        Show-Life $told[$now.stage]
        Start-Sleep -Seconds 2
    }
    throw "For $Minutes minutes nothing went on after: $($told[$script:last])"
}
function Stop-Installation { foreach ($s in "$instance-Updater", $instance) { Stop-Service $s -Force } }
function Copy-Folder([string]$From, [string]$To) {
    robocopy $From $To /MIR /COPYALL /R:5 /W:2 /NFL /NDL /NJH /NJS | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "$From could not be copied to $To (robocopy $LASTEXITCODE)." }
}
function Wait-Open {
    $end = (Get-Date).AddMinutes(20)
    Show-Life 'Waiting for PEMS to open'
    while ((Get-Date) -lt $end) {
        try { $said = Get-Ready; if ($said.state -eq 'Ready') { return $said } } catch { }
        Start-Sleep -Seconds 2
    }
    throw 'The program did not open in 20 minutes; its log is in the folder logs of the data.'
}

function Install-Origin {
    $origin = Get-ChildItem $versions -Directory | Sort-Object { [version]$_.Name } | Select-Object -First 1
    [IO.File]::WriteAllLines($answers, [string[]]@('Install__Agreement=accepted', "Install__Instance=$instance", 'Install__Test=yes', "Install__ProgramFolder=$installed", "Data__Directory=$data", "Install__Port=$Port",
        "Install__Address=$address", "Install__DatabaseServer=$Server", "Install__DatabaseName=$Database", "Install__Firewall=no"))
    Invoke-Step "Install version $($origin.Name) as a customer does, with the installer" 'PEMS opens on an empty database, and every address leads to the setup page.' {
        if (Get-Service $instance -ErrorAction SilentlyContinue) { throw "$instance is installed. 'Again' brings its origin back, 'Remove' makes room for a new one." }
        $tables = (Invoke-Sql "SELECT COUNT(*) AS n FROM sys.tables" $Database).Rows[0].n
        if ($tables -gt 0) { throw "$Database has $tables tables. A first installation needs it empty; 'Remove' empties it." }
        $setup = Start-Process (Join-Path $origin.FullName "PEMS-Setup-$($origin.Name).exe") -ArgumentList '/S', "/INSTANCE=$instance", "/ANSWERS=$answers", "/D=$installed" -PassThru
        $null = $setup.Handle   # without it the exit code is lost
        $shown, $now = 0, 'The installer unpacks the program'
        while ($true) {
            $ended = $setup.HasExited
            $log = @(if (Test-Path $installLog) { Get-Content $installLog -Encoding UTF8 })
            for (; $shown -lt $log.Count; $shown++) { Say "  $($log[$shown].Substring([Math]::Min(11, $log[$shown].Length)))"; $now = $log[$shown].Substring([Math]::Min(20, $log[$shown].Length)) }
            if ($ended) { break }
            Show-Life $now
            Start-Sleep -Seconds 1
        }
        if ($setup.ExitCode -ne 0) { throw "The installer ended with $($setup.ExitCode) and took its work back; its log is $installLog, or install.log in $env:TEMP." }
        $version = (Wait-Open).version
        @{ Passed = $version -eq $origin.Name -and -not (Test-Licensed); Happened = "Version $version is open at $address and waits for its licence and its administrator." }
    }
}

# The installation as it is now, with its licence, its users and their work
function Save-Origin {
    $version = (Wait-Open).version
    Invoke-Step "Keep version $version with its database and data" 'Everything of now is kept, to come back to it.' {
        if (-not (Test-Licensed)) { throw "PEMS takes no update without a licence. Open $address first: its page takes the licence file and makes the administrator." }
        Show-Life 'Keeping the database and the data'
        [IO.File]::WriteAllText((Join-Path $data 'uploads\update-test.txt'), 'A file of a user.')
        Stop-Installation
        New-Item $kept -ItemType Directory -Force | Out-Null
        $engine = (Invoke-Sql "SELECT TOP 1 service_account AS a FROM sys.dm_server_services WHERE servicename LIKE 'SQL Server (%'").Rows[0].a
        icacls $kept /grant "${engine}:(OI)(CI)M" | Out-Null
        Invoke-Sql "BACKUP DATABASE [$Database] TO DISK = N'$kept\database.bak' WITH COPY_ONLY, INIT, CHECKSUM" | Out-Null
        Copy-Folder $data "$kept\data"
        [IO.File]::WriteAllText("$kept\version.txt", $version)
        foreach ($s in $instance, "$instance-Updater") { Start-Service $s }
        $open = (Wait-Open).version
        @{ Passed = $open -eq $version; Happened = "Version $open is kept and open again." }
    }
}

$expected = @{
    good = @{ Stage = 'done'; What = 'Update with the right file'; Told = 'The new version is installed and no data is lost.' }
    damaged = @{ Stage = 'refused'; What = 'Update with a damaged file (one byte is different)'; Told = 'PEMS refuses the file and nothing changes.' }
    broken = @{ Stage = 'wentBack'; What = 'Update with a version that does not open'; Told = 'PEMS goes back to the version before by itself and no data is lost.' }
}
function Update-Installation([string]$With) {
    $wanted = $expected[$With]
    Invoke-Step $wanted.What $wanted.Told {
        if ((Get-State) -and (Get-State).stage -notin 'done', 'wentBack', 'refused') { throw 'An update is going on already.' }
        Wait-Open | Out-Null
        $before = Get-AllContent
        New-Item (Split-Path $stateFile) -ItemType Directory -Force | Out-Null
        Copy-Item (Join-Path $Root "files\$With.pemsupdate") (Join-Path (Split-Path $stateFile) 'update.pemsupdate') -Force
        $script:last = ''
        Set-State ([ordered]@{ file = 'update.pemsupdate'; stage = 'uploaded'; sinceUtc = [DateTime]::UtcNow.ToString('o'); by = 'update-test' })
        $state = Wait-State 'tried', 'refused'
        if ($state.stage -eq 'tried') {
            $state | Add-Member startAtUtc ([DateTime]::UtcNow.ToString('o')) -Force
            Set-State $state
            $state = Wait-State 'done', 'wentBack', 'needsHelp', 'refused'
        }
        $version = (Wait-Open).version
        $compared = Compare-Content $before (Get-AllContent)
        @{ Passed = $state.stage -eq $wanted.Stage -and $compared.Changed -eq 0; Happened = "$(Get-End $state) Version $version is open. $($compared.Told)" }
    }
}

function Restore-Origin {
    $version = (Get-Content "$kept\version.txt" -Raw).Trim()
    Invoke-Step "Bring version $version back, as it was kept" 'The version of before the updates is open again with its licence, its users and their work.' {
        Show-Life 'Stopping the services'
        Stop-Installation
        foreach ($s in @($instance, 'PEMS.Web.exe'), @("$instance-Updater", 'PEMS.Updater.exe')) {
            $set = Get-CimInstance Win32_Service -Filter "Name = '$($s[0])'" | Invoke-CimMethod -MethodName Change -Arguments @{ PathName = "`"$installed\versions\$version\$($s[1])`"" }
            if ($set.ReturnValue -ne 0) { throw "The service $($s[0]) keeps its version (Windows says $($set.ReturnValue))." }
        }
        if (-not (Test-Path "$installed\versions\$version")) { Copy-Item (Join-Path $versions "$version\program") "$installed\versions\$version" -Recurse }
        Get-ChildItem "$installed\versions" | Where-Object { $_.Name -ne $version } | Remove-Item -Recurse -Force
        Show-Life 'Bringing the database and the data back'
        Invoke-Sql "ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE [$Database] FROM DISK = N'$kept\database.bak' WITH REPLACE, CHECKSUM; ALTER DATABASE [$Database] SET MULTI_USER" | Out-Null
        Invoke-Sql "ALTER AUTHORIZATION ON DATABASE::[$Database] TO [NT SERVICE\$instance]" | Out-Null
        Copy-Folder "$kept\data" $data
        foreach ($s in $instance, "$instance-Updater") { Start-Service $s }
        $open = (Wait-Open).version
        @{ Passed = $open -eq $version; Happened = "Version $open is open." }
    }
}

function Remove-Installation {
    Invoke-Step 'Remove the test installation of before' 'The services and folders are gone and the test database is empty.' {
        if (Test-Path "$installed\uninstall.exe") {
            Show-Life 'Windows removes the program'
            Start-Process "$installed\uninstall.exe" -ArgumentList '/S', "/INSTANCE=$instance", "_?=$installed" -Wait   # _? comes last: it makes the removal wait for its end
        }
        if (Get-Service "$instance*") { throw "The services of $instance are still there; remove them in the settings of Windows." }
        Show-Life 'Deleting the folders of the test and emptying its database'
        foreach ($folder in $installed, $data, $kept) { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }
        Invoke-Sql "ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$Database]; CREATE DATABASE [$Database]" | Out-Null
        @{ Passed = $true; Happened = 'Everything of before is gone.' }
    }
}

switch ($Do) {
    'Build' {
        Push-Location $repo
        try {
            $version = ([xml](Get-Content 'Directory.Build.props' -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
            Invoke-Tool 'Key' { Invoke-Vendor keys $keys }
            [IO.File]::WriteAllLines((Join-Path $vendor 'vendor.env'), [string[]]@('# The vendor tool of the test environment', 'VendorTool__Mode=true', "VendorTool__DataDirectory=$vendor",
                'VendorTool__OperatorName=update-test', 'VendorTool__TransferCap=2', "VendorTool__Urls=$vendorAddress"))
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
            Add-Content (Join-Path $program 'env\production.env') "`nLicensing__Enforce=true" -Encoding ASCII   # a release checks its licence always; this one is none
            Invoke-Tool 'List' { python tools/release/release_list.py $program --symbols (Join-Path $versions "$version\symbols") }
            Invoke-Tool 'Signature' { Invoke-Vendor sign $keys $program }

            & 'deploy\installer\Build-Installer.ps1' -Version $version -ProgramFolder $program -OutFile (Join-Path $versions "$version\PEMS-Setup-$version.exe") -MakeNsis $MakeNsis | Out-Host

            $origin = Get-ChildItem $versions -Directory | Where-Object { [version]$_.Name -lt [version]$version } | Select-Object -First 1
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
    'Prove' {
        Assert-Administrator
        $there = (Get-Service $instance -ErrorAction SilentlyContinue) -or (Invoke-Sql 'SELECT COUNT(*) AS n FROM sys.tables' $Database).Rows[0].n -gt 0
        Invoke-All "This installs PEMS on this computer as at a customer, in $(1 + $there) steps and about 8 minutes. Only the test installation in $Root is touched." (1 + $there) {
            if ($there) { Remove-Installation }
            Install-Origin
        } @("Before a licence: only the setup page opens. In the browser, open $address and copy the licence key it shows.",
            "For the licence file: 'UpdateTest.ps1 Vendor' opens the vendor tool at $vendorAddress; its passphrase is in $keys\passphrase.txt.",
            'The same setup page takes the file and makes the administrator; then everything opens.',
            "After the licence: the updates, on the page of PEMS with the files in $Root\files, or all three at once with 'UpdateTest.ps1 Updates'.")
    }
    'Updates' {
        Assert-Administrator
        Invoke-All "This runs the three update files on the test installation, in 5 steps and about 15 minutes, and brings back what is there now." 5 {
            Save-Origin
            foreach ($one in 'damaged', 'broken', 'good') { Update-Installation $one }
            Restore-Origin
        }
    }
    'Vendor' {
        $env:VENDOR_ENV_FILE = Join-Path $vendor 'vendor.env'
        Push-Location (Join-Path $repo 'tools\PemsVendorTool')   # its pages take their styles from here
        try { Start-Process $vendorAddress; dotnet run } finally { Pop-Location }
    }
    'Install' { Assert-Administrator; Invoke-All 'This installs the first version, in about 4 minutes.' 1 { Install-Origin } }
    'Update' { Assert-Administrator; Invoke-All 'This updates the test installation, in about 5 minutes.' 1 { Update-Installation $File } }
    'Again' { Assert-Administrator; Invoke-All 'This brings the first version back, in about 1 minute.' 1 { Restore-Origin } }
    'Remove' { Assert-Administrator; Invoke-All "This removes the test installation, its folders in $Root and what is in the database $Database." 1 { Remove-Installation } }
    'Look' {
        Get-Service "$instance*" -ErrorAction SilentlyContinue | Format-Table Name, Status -AutoSize | Out-Host
        Get-ChildItem $versions, (Join-Path $installed 'versions') -Directory -ErrorAction SilentlyContinue | Select-Object -ExpandProperty FullName | Out-Host
        (Invoke-Sql 'SELECT d.name, SUSER_SNAME(d.owner_sid) AS owner, d.state_desc FROM sys.databases d WHERE d.name LIKE ''PEMS[_]NEW[_]TRY%''') | Format-Table -AutoSize | Out-Host
        Get-State | Format-List | Out-Host
        Get-Standing
    }
}
