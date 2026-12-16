<#
.SYNOPSIS
    SCRUM-1282: self-test of the Python helpers and the G summary of Run-OptimisedTests.ps1. It loads their functions only, so no build and no test run starts.
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools/tests/Test-RunOptimisedTests.ps1
#>
$ErrorActionPreference = 'Continue'
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Run-OptimisedTests.ps1'), [ref]$null, [ref]$errors)
$script:Failed = 0
function Assert-Equal([string]$what, $expected, $actual) {
    if ("$expected" -eq "$actual") { Write-Host "ok   $what"; return }
    $script:Failed++; Write-Host "FAIL $what`n     expected: $expected`n     actual:   $actual" -ForegroundColor Red
}
Assert-Equal 'the runner parses' 0 @($errors).Count
foreach ($f in $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
    if ($f.Name -in @('Test-PythonRuns', 'Get-Python', 'Invoke-GuardStep')) { . ([scriptblock]::Create($f.Extent.Text)) }
}

$root = Join-Path ([IO.Path]::GetTempPath()) ("pems-runner-" + [guid]::NewGuid().ToString('N'))
$before = $env:PATH
try {
    # fakes: the store's placeholder (a hint on stderr, exit 9009), a store Python that runs, an ordinary Python
    $store = Join-Path $root 'stub\WindowsApps'; $works = Join-Path $root 'works\WindowsApps'; $plain = Join-Path $root 'plain'
    New-Item -ItemType Directory -Force $store, $works, $plain | Out-Null
    Set-Content (Join-Path $store 'python.cmd') "@echo Python was not found 1>&2`r`n@exit /b 9009" -Encoding ascii
    Set-Content (Join-Path $works 'python.cmd') "@echo pems-python-ok`r`n@exit /b 0" -Encoding ascii
    Set-Content (Join-Path $plain 'python.cmd') "@exit /b 0" -Encoding ascii
    $system = Join-Path $env:SystemRoot 'System32'

    $env:PATH = "$store;$system"; Assert-Equal 'the store placeholder is skipped' '' (Get-Python)
    $env:PATH = "$store;$works;$system"; Assert-Equal 'a store Python that runs is accepted' (Join-Path $works 'python.cmd') (Get-Python)
    $env:PATH = "$works;$plain;$system"; Assert-Equal 'an ordinary Python goes first' (Join-Path $plain 'python.cmd') (Get-Python)
    $env:PATH = $system; Assert-Equal 'no Python' '' (Get-Python)

    # the G line: the last line of stdout is the result, stderr is named apart
    $out = $root; $TimeoutMinutes = 1; $GuardBase = 'x'; $script:Said = @()
    $GuardChecks = @([pscustomobject]@{ Name = 'fake'; Script = 'fake.py'; Args = '' })
    function Get-Python { 'python' }
    function Add-Row($tier, $step, $result, $detail, $command) { $script:Said += "$result | $detail" }
    function Invoke-Proc($exe, $argLine, $logBase, $timeoutMs) {
        Set-Content "$logBase.log" $script:FakeOut -Encoding UTF8; Set-Content "$logBase.err.log" $script:FakeErr -Encoding UTF8
        return [pscustomobject]@{ Code = $script:FakeCode; TimedOut = $false; Minutes = 0 }
    }
    $script:FakeOut = @('first', '0 problems'); $script:FakeErr = @('a warning'); $script:FakeCode = 0; $null = Invoke-GuardStep
    $script:FakeOut = @('first', '2 problems'); $script:FakeErr = @(); $script:FakeCode = 1; $null = Invoke-GuardStep
    $script:FakeOut = @(); $script:FakeErr = @('Traceback', 'ValueError: x'); $script:FakeCode = 1; $null = Invoke-GuardStep
    Assert-Equal 'a passed check keeps its own last line' 'passed | exit 0, 0 min: 0 problems; stderr: a warning' $script:Said[0]
    Assert-Equal 'a failed check says where its lines are' 'failed | exit 1, 0 min: 2 problems (2 lines, see G-fake.log)' $script:Said[1]
    Assert-Equal 'a crash shows its error' 'failed | exit 1, 0 min: (no output); stderr: ValueError: x (2 lines, see G-fake.err.log)' $script:Said[2]
}
catch { $script:Failed++; Write-Host "FAIL $_" -ForegroundColor Red }
finally {
    $env:PATH = $before
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:Failed) { Write-Host "$($script:Failed) checks failed" -ForegroundColor Red; exit 1 }
Write-Host 'runner self-test ok'
