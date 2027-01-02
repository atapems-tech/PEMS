<#
.SYNOPSIS
  Makes the installer of PEMS (one exe, Persian and English) from a finished program folder.
.DESCRIPTION
  The program folder is a self-contained win-x64 publish with PEMS.Web.exe, PEMS.Updater.exe, env\production.env and the list of its files: pems-list.json when it is signed for
  handing out, or pems-list.unsigned.json for a trial, which the first page of the installer then says. NSIS 3 (https://nsis.sourceforge.io) has to be installed;
  this script downloads nothing. It holds no secret, and no certificate or private key comes into the installer.
.EXAMPLE
  ./Build-Installer.ps1 -Version 1.2.3 -ProgramFolder C:\out\program -OutFile C:\out\PEMS-Setup-1.2.3.exe
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][string]$ProgramFolder,
    [Parameter(Mandatory)][string]$OutFile,
    [string]$MakeNsis
)
$ErrorActionPreference = 'Stop'

# the library of the releases takes it only under this name
if ((Split-Path $OutFile -Leaf) -cne "PEMS-Setup-$Version.exe") { throw "-OutFile has to end with PEMS-Setup-$Version.exe." }
$program = (Resolve-Path -LiteralPath $ProgramFolder).ProviderPath
foreach ($needed in 'PEMS.Web.exe', 'PEMS.Updater.exe', 'env\production.env') {
    if (-not (Test-Path -LiteralPath (Join-Path $program $needed))) { throw "The program folder has no $needed." }
}
$signed = Test-Path -LiteralPath (Join-Path $program 'pems-list.json')
if (-not $signed -and -not (Test-Path -LiteralPath (Join-Path $program 'pems-list.unsigned.json'))) {
    throw 'The program folder has no list of its files (pems-list.json or pems-list.unsigned.json).'
}
$private = @(Get-ChildItem -LiteralPath $program -Recurse -File | Where-Object { $_.Name -like '*.secrets.env' -or $_.Extension -in '.pfx', '.p12', '.key' })
if ($private.Count -gt 0) { throw "These files are never handed out: $($private.FullName -join ', ')" }

if (-not $MakeNsis) {
    $places = @((Get-Command makensis.exe -ErrorAction SilentlyContinue).Source, "${env:ProgramFiles(x86)}\NSIS\makensis.exe", "$env:ProgramFiles\NSIS\makensis.exe")
    $MakeNsis = $places | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
    if (-not $MakeNsis) { throw 'NSIS 3 is not installed on this machine (makensis.exe was not found). Install it, or give its path with -MakeNsis.' }
}
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

# The agreement lies in the program, whose page shows it too; an installer reads a text with every letter only as UTF-16
$agreements = Join-Path ([IO.Path]::GetTempPath()) "pems-agreement-$PID"
New-Item -ItemType Directory -Force $agreements | Out-Null
foreach ($name in 'agreement.en.txt', 'agreement.fa.txt') {
    [IO.File]::WriteAllText((Join-Path $agreements $name), ([IO.File]::ReadAllText((Join-Path $program "wwwroot\agreement\$name")) -replace "\r?\n", "`r`n"), [Text.Encoding]::Unicode)
}

& $MakeNsis /V3 /INPUTCHARSET UTF8 "/DVERSION=$Version" "/DFILEVERSION=$Version.0" "/DPROGRAM=$program" "/DOUTFILE=$out" "/DSIGNED=$([int]$signed)" "/DAGREEMENTS=$agreements" `
    (Join-Path $PSScriptRoot 'PEMS.nsi')
$ended = $LASTEXITCODE
Remove-Item $agreements -Recurse -Force
if ($ended -ne 0) { throw "makensis ended with $ended." }

if (-not $signed) { Write-Warning 'The list of the files is not signed: this installer is for a trial, not for a client.' }
Get-FileHash -LiteralPath $out -Algorithm SHA256 | Select-Object Path, Hash
