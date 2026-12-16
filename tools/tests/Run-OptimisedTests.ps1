<#
.SYNOPSIS
    SCRUM-1276: the owner's "build and optimised tests" step (docs/testing/OPTIMISED_TESTS.md).

.DESCRIPTION
    Builds PEMS.slnx once (Release, warnings shown and counted), runs the module guard, then runs the tiers with --no-build:
      T0  the build only
      G   the module guard, must pass (SCRUM-1281), after the build and before T1, at every tier: guard.py --self-test and
          --base <GuardBase>, g3_literals.py --self-test and the check against its baseline, rest-inventory classify.py --check.
          The same checks as the "PEMS module guard" pull request workflow, so a red guard shows here before a merge.
      T1  the focused classes named by the PRs merged since the last green build (#1223..#1255), plus pems-slug.test.js
      T2  the light families: definitions, validation, expressions, plan, API, the ratchet and guard classes, PEMS.UI.Tests, node tests
      T3  the heavy families once: the PEMS.Tests.Web namespace, then the rest of the solution; SQL Server classes only with -IncludeSql
    -Tier N runs T1..TN in order with one build; a class or namespace that already ran is excluded from the later steps.
    -Only runs tier N alone (it then covers what the lower tiers would have run, so -Only -Tier 3 is the whole solution).
    Filters are built from fully qualified class or namespace names as "FullyQualifiedName~<name>." (the trailing dot stops a
    prefix match such as SlugTests matching SlugInputTests). -Filter is ANDed onto every step; with -Tier 0 it runs alone
    (without the SQL classes, unless -IncludeSql is given).
    SQL Server classes (found at run time by their helpers: DisposableSqlDatabase, ThrowawaySqlServer, CreateSqlServerOrThrow,
    UseSqlServer, SqlConnection, PEMS_TEST_CONNECTION, or a file name with Sql/LiveDb/RealSql) are excluded from every step and run,
    with -IncludeSql, in groups of at most 5 classes per dotnet test (guideline 05, SCRUM-1211).
    Guard (guideline 05): one test process at a time, a step does not start under -MinFreeGB of free RAM, a step that passes
    -TimeoutMinutes (the surface parity step: -SurfaceTimeoutMinutes) is killed; what did not run is written to the summary as "not done" lines with the exact command.
    Results: <ResultsRoot>/<yyyyMMdd-HHmmss>/ holds the build log, one TRX and one log per step, and summary.md.

.EXAMPLE
    ./tools/tests/Run-OptimisedTests.ps1 -Tier 1
.EXAMPLE
    ./tools/tests/Run-OptimisedTests.ps1 -Tier 2 -Filter "FullyQualifiedName!~ShippedWorkflowParityTests"
.EXAMPLE
    ./tools/tests/Run-OptimisedTests.ps1 -Tier 0 -Filter "FullyQualifiedName~PEMS.Tests.Definitions.SlugTests."
.EXAMPLE
    ./tools/tests/Run-OptimisedTests.ps1 -Tier 3 -Only -IncludeSql
#>
[CmdletBinding()]
param(
    [ValidateRange(0, 3)][int]$Tier = 1,
    [string]$Filter = '',
    [switch]$Only,
    [switch]$IncludeSql,
    [switch]$ContinueOnFailure,
    [switch]$Force,
    [int]$TimeoutMinutes = 20,
    [int]$SurfaceTimeoutMinutes = 35,
    [double]$MinFreeGB = 1.5,
    [string]$ResultsRoot = 'C:\titan-wt\test-results',
    [string]$GuardBase = 'origin/main',
    [string]$PrBodyFile = ''
)

$ErrorActionPreference = 'Continue'
# SCRUM-1283: PEMS_GOLDEN_RECORD=1 makes the surface parity tests write their goldens (and fail); a gate run never records
if ($env:PEMS_GOLDEN_RECORD) {
    Write-Host "PEMS_GOLDEN_RECORD is set ($env:PEMS_GOLDEN_RECORD): the runner does not run while goldens would be re-recorded. Remove it (Remove-Item Env:PEMS_GOLDEN_RECORD) and run again." -ForegroundColor Red
    exit 2
}
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$out = Join-Path $ResultsRoot $stamp
New-Item -ItemType Directory -Force -Path $out | Out-Null

# ---------------------------------------------------------------- tier contents (fully qualified names, see OPTIMISED_TESTS.md)

$T1Tests = @(
    # named in the PR bodies of #1224..#1255
    'PEMS.Tests.Definitions.SlugTests',
    'PEMS.Tests.Definitions.ModelSchemaTests',
    'PEMS.Tests.Definitions.DefinitionKindHarnessTests',
    'PEMS.Tests.Definitions.ModuleSwitchTests',
    'PEMS.Tests.Definitions.AdminModuleTests',
    'PEMS.Tests.Definitions.AdminDefinitionTablesTests',
    'PEMS.Tests.Definitions.ModelRecordsTests',
    'PEMS.Tests.Definitions.ChangeSetTablesTests',
    'PEMS.Tests.Definitions.ChangeSetServiceTests',
    'PEMS.Tests.Definitions.KindDesignerTests',
    'PEMS.Tests.Definitions.WorkflowDefinitionKindTests',
    'PEMS.Tests.Definitions.ModelDefaultsTests',
    'PEMS.Tests.Definitions.ModelPermissionsTests',
    'PEMS.Tests.Definitions.ChangeSetPagesTests',
    'PEMS.Tests.Definitions.ScreenFieldsTests',
    'PEMS.Tests.Definitions.ModelFieldRuntimeTests',
    'PEMS.Tests.Definitions.RecordViewTests',
    'PEMS.Tests.Definitions.ComponentDefinitionTests',
    'PEMS.Tests.Definitions.ShippedPageExpansionTests',
    'PEMS.Tests.Definitions.FormEngineTests',
    'PEMS.Tests.Definitions.ModelWorkflowRuntimeTests',
    'PEMS.Tests.Definitions.ChangeManifestCoverageTests',
    'PEMS.Tests.Definitions.ModelEnginesTests',
    'PEMS.Tests.Definitions.ActionConventionsTests',
    'PEMS.Tests.Definitions.RecordRulesTests',
    'PEMS.Tests.Definitions.RecordSearchTests',
    'PEMS.Tests.Definitions.RecordReminderTests',
    'PEMS.Tests.Definitions.RecordRollupTests',
    'PEMS.Tests.Definitions.StagedImportTests',
    'PEMS.Tests.Definitions.SetPublishRoutingTests',
    'PEMS.Tests.Definitions.DefinitionHistoryTests',
    'PEMS.Tests.Definitions.DefinitionsApiControllerTests',
    'PEMS.Tests.Definitions.DefinitionCutoverTests',
    'PEMS.Tests.Deployment.MigrationPackageTests',
    'PEMS.Tests.Deployment.DefinitionPackagesTests',
    'PEMS.Tests.Deployment.PackageBuilderTests',
    'PEMS.Tests.Deployment.PackageFeedApplierTests',
    # not named, but they build a changed constructor, use ShippedKinds.Build or validate the workflow and model kinds
    'PEMS.Tests.Definitions.DefinitionPublishGuardTests',
    'PEMS.Tests.Definitions.DefinitionEditorOperationsTests',
    'PEMS.Tests.Definitions.DesignerEditorsTests',
    'PEMS.Tests.Definitions.FileDefinitionStoreTests',
    'PEMS.Tests.Definitions.PageRendererTests',
    'PEMS.Tests.Definitions.PilotPagesTests',
    'PEMS.Tests.Definitions.BilingualRuleTests',
    'PEMS.Tests.Definitions.WorkflowResponsibleTests'
)
$T1Ui = @(
    'PEMS.UI.Tests.DataGridTests',
    'PEMS.UI.Tests.ComponentManifestTests',
    'PEMS.UI.Tests.ComponentSettingsTests',
    'PEMS.UI.Tests.SlugInputTests',
    'PEMS.UI.Tests.FormEngineRenderTests',
    'PEMS.UI.Tests.FieldInputsTests'
)
$T1Node = @('pems-slug.test.js')

# G needs the PR description for its `engine-change: SCRUM-n` rule. Order: -PrBodyFile, then $env:PR_BODY, else a body
# that declares the key of the current branch (feature/SCRUM-n-...). CI still checks the real PR description.
$GuardBodyNote = ''
if (-not $PrBodyFile -and -not $env:PR_BODY) {
    $branch = (git -C $repo rev-parse --abbrev-ref HEAD 2>$null)
    if ($branch -match 'SCRUM-(\d+)') {
        $PrBodyFile = Join-Path ([IO.Path]::GetTempPath()) ("pems-guard-body-" + $Matches[1] + ".md")
        Set-Content -Path $PrBodyFile -Value ("engine-change: SCRUM-" + $Matches[1]) -Encoding utf8
        $GuardBodyNote = "engine-change assumed from branch $branch (SCRUM-$($Matches[1])); the PR description must declare it, CI checks it"
    }
}
$GuardArgs = "--base $GuardBase" + $(if ($PrBodyFile) { " --body-file `"$PrBodyFile`"" } else { '' })

# G (SCRUM-1281): the module guard, run from the repository root with Python; every line must pass
$GuardChecks = @(
    [pscustomobject]@{ Name = 'guard self-test'; Script = 'tools/module-guard/guard.py'; Args = '--self-test' },
    [pscustomobject]@{ Name = 'guard'; Script = 'tools/module-guard/guard.py'; Args = $GuardArgs },
    [pscustomobject]@{ Name = 'g3 self-test'; Script = 'tools/module-guard/g3_literals.py'; Args = '--self-test' },
    [pscustomobject]@{ Name = 'g3 literals'; Script = 'tools/module-guard/g3_literals.py'; Args = '' },
    [pscustomobject]@{ Name = 'rest-inventory classification'; Script = 'tools/rest-inventory/classify.py'; Args = '--check' }
)

$T2Tests = @(
    'PEMS.Tests.Definitions',     # the definition engines, ratchets and guards (in memory or source scan; its SQL class is excluded)
    'PEMS.Tests.Validation',
    'PEMS.Tests.Expressions',
    'PEMS.Tests.Plan',
    'PEMS.Tests.Api',
    'PEMS.Tests.Web.LanguagePurityTests',
    'PEMS.Tests.Web.LocalizationKeyCoverageTests',
    'PEMS.Tests.Web.PersianMessagesAndTitlesTests',
    'PEMS.Tests.Web.UiStandardTests',
    'PEMS.Tests.Ui.SharedPartialsGoldenTests',
    'PEMS.Tests.Security.UploadGuardTests',
    'PEMS.Tests.Authorization.RoleCatalogTests',
    'PEMS.Tests.Rcm.RcmCatalogCoverageAndSearchTests'
)
# SCRUM-1283: the surface parity of every shipped group ("nothing lost" as a test) and its proof, the reference for the redesign rollout. In memory, but about 15 minutes
# (every group, every known role, three worlds), so it is a T2 step of its own with its own timeout (-SurfaceTimeoutMinutes, SCRUM-1301), not part of T1
$T2Surface = @('PEMS.Tests.Surface')

# ---------------------------------------------------------------- helpers

$script:Rows = New-Object System.Collections.ArrayList
$script:Stop = $null
$script:Ran = @{ 'PEMS.Tests' = @(); 'PEMS.UI.Tests' = @(); 'node' = @() }

function Get-FreeGB {
    try { return [math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1MB, 2) } catch { return 999 }
}

function Get-SqlClasses {
    $marker = 'DisposableSqlDatabase|ThrowawaySqlServer|CreateSqlServerOrThrow|UseSqlServer\(|new SqlConnection\(|PEMS_TEST_CONNECTION'
    $root = Join-Path $repo 'PEMS.Tests'
    $names = foreach ($f in Get-ChildItem -Path $root -Recurse -Filter *.cs) {
        if ($f.FullName -match '\\(TestSupport|bin|obj)\\') { continue }
        $text = [IO.File]::ReadAllText($f.FullName)
        if (($f.BaseName -notmatch 'Sql|LiveDb|RealSql') -and ($text -notmatch $marker)) { continue }
        $ns = [regex]::Match($text, '(?m)^\s*namespace\s+([\w.]+)').Groups[1].Value
        foreach ($m in [regex]::Matches($text, '(?m)^\s*public\s+(?:sealed\s+|partial\s+|abstract\s+)*class\s+(\w+)')) {
            if ($ns) { "$ns.$($m.Groups[1].Value)" } else { $m.Groups[1].Value }
        }
    }
    return @($names | Sort-Object -Unique)
}

function Test-Covered([string]$term, [object[]]$list) {
    foreach ($t in $list) {
        if ($t -eq '*' -or $term -eq $t -or $term.StartsWith("$t.")) { return $true }
    }
    return $false
}

function Get-Exclusions([string]$project, [object[]]$include, [bool]$all) {
    $cands = @($script:Ran[$project])
    if ($project -eq 'PEMS.Tests') { $cands += $script:SqlClasses }
    $cands = @($cands | Where-Object { $_ } | Sort-Object -Unique)
    $min = @()
    foreach ($c in $cands) {
        $others = @($cands | Where-Object { $_ -ne $c })
        if (-not (Test-Covered $c $others)) { $min += $c }
    }
    if (-not $all) {
        $min = @($min | Where-Object { $e = $_; @($include | Where-Object { $e -eq $_ -or $e.StartsWith("$_.") }).Count -gt 0 })
    }
    return $min
}

function Join-Filter([object[]]$include, [object[]]$exclude, [string]$extra) {
    $parts = @()
    if ($include -and $include.Count -gt 0) { $parts += '(' + ((@($include) | ForEach-Object { "FullyQualifiedName~$_." }) -join '|') + ')' }
    foreach ($e in $exclude) { $parts += "FullyQualifiedName!~$e." }
    if ($extra) { $parts += "($extra)" }
    return ($parts -join '&')
}

function Add-Row($tier, $step, $result, $detail, $command) {
    [void]$script:Rows.Add([pscustomobject]@{ Tier = $tier; Step = $step; Result = $result; Detail = $detail; Command = $command })
}

function Invoke-Proc([string]$exe, [string]$argLine, [string]$logBase, [int]$timeoutMs) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process -FilePath $exe -ArgumentList $argLine -WorkingDirectory $repo -NoNewWindow -PassThru `
        -RedirectStandardOutput "$logBase.log" -RedirectStandardError "$logBase.err.log"
    $null = $p.Handle   # Windows PowerShell 5.1 keeps ExitCode only when the handle was taken
    $timedOut = -not $p.WaitForExit($timeoutMs)
    if ($timedOut) { & taskkill.exe /T /F /PID $p.Id 2>$null | Out-Null; $p.WaitForExit() }
    $sw.Stop()
    return [pscustomobject]@{ Code = $p.ExitCode; TimedOut = $timedOut; Minutes = [math]::Round($sw.Elapsed.TotalMinutes, 1) }
}

function Read-Trx([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    try { [xml]$x = Get-Content -LiteralPath $path -Raw -Encoding UTF8 } catch { return $null }
    $c = $x.TestRun.ResultSummary.Counters
    $failed = @($x.TestRun.Results.UnitTestResult | Where-Object { $_ -and $_.outcome -eq 'Failed' } | ForEach-Object { $_.testName })
    return [pscustomobject]@{ Total = [int]$c.total; Passed = [int]$c.passed; Failed = [int]$c.failed; NotRun = [int]$c.notExecuted; FailedNames = $failed }
}

function Invoke-TestStep([string]$tier, [string]$name, [string]$project, [object[]]$include, [bool]$all, [bool]$sqlGroup, [int]$timeoutMin = $TimeoutMinutes) {
    if (-not $all) {
        $include = @($include | Where-Object { -not (Test-Covered $_ @($script:Ran[$project])) })
        if ($include.Count -eq 0) { Add-Row $tier $name 'skipped' 'already ran in a lower tier' ''; return $true }
    } elseif (Test-Covered '*' @($script:Ran[$project])) {
        Add-Row $tier $name 'skipped' 'already ran in a lower tier' ''; return $true
    }
    $exclude = if ($sqlGroup) { @() } else { Get-Exclusions $project $include $all }
    $filterText = Join-Filter $(if ($all) { @() } else { $include }) $exclude $Filter
    $trx = "$name.trx"
    $argList = @('test', "`"$(Join-Path $repo "$project\$project.csproj")`"", '-c', 'Release', '--no-build', '--nologo',
        '--results-directory', "`"$out`"", '--logger', "`"trx;LogFileName=$trx`"", '--logger', '"console;verbosity=minimal"')
    if ($filterText) { $argList += @('--filter', "`"$filterText`"") }
    $argLine = $argList -join ' '
    $command = "dotnet $argLine"

    if ($script:Stop) { Add-Row $tier $name 'not done' $script:Stop $command; return $false }
    $free = Get-FreeGB
    if ($free -lt $MinFreeGB) {
        $script:Stop = "free RAM $free GB under $MinFreeGB GB"
        Add-Row $tier $name 'not done' $script:Stop $command; return $false
    }

    Write-Host "[$tier] $name ($project) ..." -ForegroundColor Cyan
    $r = Invoke-Proc 'dotnet' $argLine (Join-Path $out $name) ($timeoutMin * 60000)
    $t = Read-Trx (Join-Path $out $trx)
    $script:Ran[$project] = @($script:Ran[$project]) + $(if ($all) { @('*') } else { $include })
    if ($r.TimedOut) {
        Add-Row $tier $name 'timeout' "killed after $timeoutMin min" $command; return $false
    }
    $counts = if ($t) { "$($t.Total) tests, $($t.Passed) passed, $($t.Failed) failed, $($t.NotRun) not run, $($r.Minutes) min" } else { "no TRX, exit $($r.Code), $($r.Minutes) min" }
    if ($t -and $t.FailedNames.Count -gt 0) {
        $counts += '; failed: ' + ((@($t.FailedNames) | Select-Object -First 30) -join ', ')
        if ($t.FailedNames.Count -gt 30) { $counts += " (+$($t.FailedNames.Count - 30) more, see $trx)" }
    }
    $ok = ($r.Code -eq 0)
    Add-Row $tier $name $(if ($ok) { 'passed' } else { 'failed' }) $counts $command
    Write-Host "    $counts" -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
    return $ok
}

function Invoke-NodeStep([string]$tier, [string[]]$files) {
    $files = @($files | Where-Object { $script:Ran['node'] -notcontains $_ })
    if ($files.Count -eq 0) { return $true }
    if ($Filter) { Add-Row $tier 'node' 'skipped' '-Filter given (it selects .NET tests only)' ''; return $true }
    $node = Get-Command node -ErrorAction SilentlyContinue
    $ok = $true
    foreach ($f in $files) {
        $path = Join-Path $repo "tools\js-tests\$f"
        $command = "node `"$path`""
        if (-not $node) { Add-Row $tier "node $f" 'not done' 'node is not on the PATH' $command; continue }
        if ($script:Stop) { Add-Row $tier "node $f" 'not done' $script:Stop $command; $ok = $false; continue }
        $r = Invoke-Proc $node.Source "`"$path`"" (Join-Path $out "node-$([IO.Path]::GetFileNameWithoutExtension($f))") ($TimeoutMinutes * 60000)
        $script:Ran['node'] += $f
        $passed = (-not $r.TimedOut) -and ($r.Code -eq 0)
        if (-not $passed) { $ok = $false }
        Add-Row $tier "node $f" $(if ($passed) { 'passed' } else { 'failed' }) "exit $($r.Code), $($r.Minutes) min" $command
    }
    return $ok
}

function Test-PythonRuns([string]$exe) {
    # SCRUM-1282: the Microsoft Store's placeholder under WindowsApps has the name of Python but only prints a hint and exits with an error; a real Python runs the line
    $ErrorActionPreference = 'Continue'
    try { $said = & $exe -c "print('pems-python-ok')" 2>$null } catch { return $false }
    return ($LASTEXITCODE -eq 0) -and ("$said".Trim() -eq 'pems-python-ok')
}

function Get-Python {
    $found = @(foreach ($name in @('python', 'python3', 'py')) {
        Get-Command $name -CommandType Application -All -ErrorAction SilentlyContinue | ForEach-Object { $_.Source }
    })
    foreach ($exe in $found) { if ($exe -notmatch 'WindowsApps') { return $exe } }
    # SCRUM-1282: a Python installed from the Microsoft Store lives under WindowsApps too; its file is empty there like the placeholder's, so only a run tells them apart
    foreach ($exe in $found) { if ($exe -match 'WindowsApps' -and (Test-PythonRuns $exe)) { return $exe } }
    return $null
}

function Invoke-GuardStep {
    # SCRUM-1281: must pass. A failed or missing check fails the run (exit 1) and, without -ContinueOnFailure, stops the tiers.
    $python = Get-Python
    $env:PYTHONUTF8 = '1'
    $env:PYTHONIOENCODING = 'utf-8'
    $passed = 0
    foreach ($g in $GuardChecks) {
        $argLine = ("`"$($g.Script)`" $($g.Args)").Trim()
        $command = "python $argLine"
        if (-not $python) { Add-Row 'G' $g.Name 'not done' 'Python is not on the PATH' $command; continue }
        $logBase = Join-Path $out ('G-' + ($g.Name -replace '[^A-Za-z0-9]+', '-'))
        Write-Host "[G] $command" -ForegroundColor Cyan
        $r = Invoke-Proc $python $argLine $logBase ($TimeoutMinutes * 60000)
        # SCRUM-1282: stdout and stderr apart, so a warning on stderr does not hide the check's own last line
        $stdout = @(Get-Content -LiteralPath "$logBase.log" -Encoding UTF8 -ErrorAction SilentlyContinue | Where-Object { $_.Trim() })
        $stderr = @(Get-Content -LiteralPath "$logBase.err.log" -Encoding UTF8 -ErrorAction SilentlyContinue | Where-Object { $_.Trim() })
        $last = if ($stdout.Count -gt 0) { $stdout[-1].Trim() } else { '(no output)' }
        $ok = (-not $r.TimedOut) -and ($r.Code -eq 0)
        if ($ok) { $passed++ }
        $detail = "exit $($r.Code), $($r.Minutes) min: $last"
        if (-not $ok -and $stdout.Count -gt 1) { $detail += " ($($stdout.Count) lines, see $(Split-Path -Leaf $logBase).log)" }
        if ($stderr.Count -gt 0) { $detail += "; stderr: $($stderr[-1].Trim())" + $(if ($stderr.Count -gt 1) { " ($($stderr.Count) lines, see $(Split-Path -Leaf $logBase).err.log)" } else { '' }) }
        Add-Row 'G' $g.Name $(if ($ok) { 'passed' } else { 'failed' }) $detail $command
        Write-Host "    $detail" -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
    }
    $script:GuardLine = if ($passed -eq $GuardChecks.Count) { "passed ($passed/$($GuardChecks.Count) checks, base $GuardBase)" } else { "FAILED ($passed/$($GuardChecks.Count) checks passed, base $GuardBase)" }
    return ($passed -eq $GuardChecks.Count)
}

function Write-Summary([string]$buildLine) {
    $lines = @("# Optimised tests $stamp", '',
        "- Repo: $repo (commit $(& git -C $repo rev-parse --short HEAD 2>$null))",
        "- Tier: $Tier$(if ($Only) { ' (only)' }), filter: $(if ($Filter) { $Filter } else { 'none' }), SQL: $(if ($IncludeSql) { 'included, groups of 5' } else { 'excluded' })",
        "- SQL Server classes found: $($script:SqlClasses.Count)",
        "- T0 build: $buildLine",
        "- G module guard (must pass): $script:GuardLine$(if ($GuardBodyNote) { '; ' + $GuardBodyNote })", '',
        '| Tier | Step | Result | Detail |', '|---|---|---|---|')
    foreach ($r in $script:Rows) { $lines += "| $($r.Tier) | $($r.Step) | $($r.Result) | $(($r.Detail -replace '\|', '/')) |" }
    $todo = @($script:Rows | Where-Object { $_.Result -in @('not done', 'timeout', 'failed') -and $_.Command })
    if ($todo.Count -gt 0) {
        $lines += ''; $lines += '## Not done or failed (exact commands)'
        foreach ($r in $todo) { $lines += "- [$($r.Result)] $($r.Tier) $($r.Step): ``$($r.Command)``" }
    }
    $lines | Set-Content -LiteralPath (Join-Path $out 'summary.md') -Encoding UTF8
    Write-Host ''
    $lines | ForEach-Object { Write-Host $_ }
    Write-Host ''
    Write-Host "Results: $out"
}

# ---------------------------------------------------------------- guard and T0 build

$running = @(Get-Process -Name testhost* -ErrorAction SilentlyContinue)
if ($running.Count -gt 0 -and -not $Force) {
    Write-Warning "$($running.Count) testhost process(es) already running; guideline 05 allows one test process at a time. Wait, or pass -Force."
    exit 2
}

$script:SqlClasses = Get-SqlClasses

$buildLog = Join-Path $out 'T0-build.log'
Write-Host "[T0] dotnet build PEMS.slnx -c Release" -ForegroundColor Cyan
$sw = [Diagnostics.Stopwatch]::StartNew()
& dotnet build (Join-Path $repo 'PEMS.slnx') -c Release -nologo -v minimal -m:2 -nodeReuse:false -clp:Summary -fl "-flp:logfile=$buildLog;verbosity=minimal;encoding=utf-8"
$buildCode = $LASTEXITCODE
$sw.Stop()
$warnings = @()
if (Test-Path -LiteralPath $buildLog) {
    $warnings = @(Select-String -LiteralPath $buildLog -Pattern ': warning [A-Z]+[0-9]+' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique)
}
$buildLine = "$(if ($buildCode -eq 0) { 'succeeded' } else { "FAILED (exit $buildCode)" }), $($warnings.Count) distinct warnings, $([math]::Round($sw.Elapsed.TotalMinutes, 1)) min, log T0-build.log"
if ($buildCode -ne 0) {
    $script:Stop = 'the T0 build failed'
}

# ---------------------------------------------------------------- tiers

$allOk = ($buildCode -eq 0)
$first = if ($Only) { $Tier } else { 1 }

# G: the module guard before T1 (it needs no build, so it runs even when the build failed)
$script:GuardLine = 'not run'
$guardOk = Invoke-GuardStep
$allOk = $allOk -and $guardOk
if (-not $guardOk -and -not $ContinueOnFailure -and -not $script:Stop) {
    $script:Stop = 'the module guard (G) failed (pass -ContinueOnFailure to go on)'
}

if ($Tier -eq 0) {
    if ($Filter) {
        $allOk = (Invoke-TestStep 'T0' 'T0-filter-pems-tests' 'PEMS.Tests' @() $true $IncludeSql.IsPresent) -and $allOk
        $allOk = (Invoke-TestStep 'T0' 'T0-filter-ui-tests' 'PEMS.UI.Tests' @() $true $IncludeSql.IsPresent) -and $allOk
    }
}

for ($n = [math]::Max($first, 1); $n -le $Tier; $n++) {
    $tierOk = $true
    switch ($n) {
        1 {
            $tierOk = (Invoke-TestStep 'T1' 'T1-pems-tests' 'PEMS.Tests' $T1Tests $false $false) -and $tierOk
            $tierOk = (Invoke-TestStep 'T1' 'T1-ui-tests' 'PEMS.UI.Tests' $T1Ui $false $false) -and $tierOk
            $tierOk = (Invoke-NodeStep 'T1' $T1Node) -and $tierOk
        }
        2 {
            $tierOk = (Invoke-TestStep 'T2' 'T2-pems-tests-light' 'PEMS.Tests' $T2Tests $false $false) -and $tierOk
            $tierOk = (Invoke-TestStep 'T2' 'T2-surface-parity' 'PEMS.Tests' $T2Surface $false $false $SurfaceTimeoutMinutes) -and $tierOk
            $tierOk = (Invoke-TestStep 'T2' 'T2-ui-tests' 'PEMS.UI.Tests' @() $true $false) -and $tierOk
            $js = @(Get-ChildItem -Path (Join-Path $repo 'tools\js-tests') -Filter *.test.js | ForEach-Object { $_.Name })
            $tierOk = (Invoke-NodeStep 'T2' $js) -and $tierOk
        }
        3 {
            $tierOk = (Invoke-TestStep 'T3' 'T3-pems-tests-web' 'PEMS.Tests' @('PEMS.Tests.Web') $false $false) -and $tierOk
            $tierOk = (Invoke-TestStep 'T3' 'T3-pems-tests-rest' 'PEMS.Tests' @() $true $false) -and $tierOk
            $tierOk = (Invoke-TestStep 'T3' 'T3-ui-tests' 'PEMS.UI.Tests' @() $true $false) -and $tierOk
            $js = @(Get-ChildItem -Path (Join-Path $repo 'tools\js-tests') -Filter *.test.js | ForEach-Object { $_.Name })
            $tierOk = (Invoke-NodeStep 'T3' $js) -and $tierOk
            if ($IncludeSql) {
                for ($i = 0; $i -lt $script:SqlClasses.Count; $i += 5) {
                    $group = @($script:SqlClasses[$i..([math]::Min($i + 4, $script:SqlClasses.Count - 1))])
                    $tierOk = (Invoke-TestStep 'T3' ("T3-sql-{0:D2}" -f ($i / 5 + 1)) 'PEMS.Tests' $group $false $true) -and $tierOk
                }
            } else {
                Add-Row 'T3' 'T3-sql' 'not done' "$($script:SqlClasses.Count) SQL Server classes need SQL Server; rerun with -IncludeSql" ''
            }
        }
    }
    $allOk = $allOk -and $tierOk
    if (-not $tierOk -and -not $ContinueOnFailure -and -not $script:Stop) {
        $script:Stop = "T$n failed (pass -ContinueOnFailure to go on)"
    }
}

Write-Summary $buildLine
if ($allOk) { exit 0 } else { exit 1 }
