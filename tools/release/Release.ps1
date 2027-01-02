<#
.SYNOPSIS
  Builds a version of PEMS, once (docs/guidelines/17). The same on an own computer and in GitHub.

.DESCRIPTION
  Checks that the version, the tag and the tree belong together, runs the light checks, publishes the program for Windows (64 bits, with its own .NET),
  keeps only the files a release holds, and writes the list of the version. The result is a folder:
    program\      the program with pems-list.unsigned.json
    symbols\      the debug symbols, for the library only
    changes.md    what is new, by issue
    trial\        the installer of the unsigned program, when it can be built here; only to try it
  Then the owner signs the program folder with the vendor tool, where the key is, and runs this script again with -SetupOnly for the installer that is
  handed out. No key is read or asked for here. Nothing is uploaded, and no database is touched.

.EXAMPLE
  tools\release\Release.ps1 -Version 2027.1.0
  tools\release\Release.ps1 -Version 2027.1.0 -SetupOnly
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$OutDir,        # default: deploy\artifacts
    [switch]$SkipTests,     # without the tests in .NET; the checks of the sources always run
    [switch]$SetupOnly,     # only the installer, of a program folder that is signed
    [string]$MakeNsis = @(@((Get-Command makensis -ErrorAction SilentlyContinue).Source, "${env:ProgramFiles(x86)}\NSIS\makensis.exe") | Where-Object { $_ -and (Test-Path $_) })[0]
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $OutDir) { $OutDir = Join-Path $repo 'deploy\artifacts' }
$release = Join-Path $OutDir "pems-$Version"
$program = Join-Path $release 'program'

function Invoke-Step([string]$What, [scriptblock]$Run) {
    Write-Host "== $What"
    & $Run | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit $LASTEXITCODE); there is no release." }
}

# The installer of the program folder as it is, signed or not. It is left out with a word when the free tool NSIS is not here.
function New-Setup([string]$Folder) {
    if (-not $MakeNsis) { Write-Warning 'No installer was made: NSIS (makensis.exe) is not here; give its path with -MakeNsis.'; return }
    Write-Host "== Installer in $Folder"
    & (Join-Path $repo 'deploy\installer\Build-Installer.ps1') -Version $Version -ProgramFolder $program -OutFile (Join-Path $Folder "PEMS-Setup-$Version.exe") `
        -MakeNsis $MakeNsis | Out-Host
}

if ($SetupOnly) {
    if (-not (Test-Path (Join-Path $program 'pems-list.json'))) { throw "The program folder is not signed yet: $program" }
    New-Setup $release
    return
}

# ---- the version, the tag and the tree belong together
Push-Location $repo
try {
    $said = ([xml](Get-Content (Join-Path $repo 'Directory.Build.props') -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
    if ($said -ne $Version) { throw "Directory.Build.props says version $said, not $Version." }
    if (git status --porcelain) { throw 'The tree has changes that are not committed. A release is built from a commit.' }
    $tags = @(git tag --points-at HEAD --list 'v[0-9]*')
    if ($tags.Count -gt 0 -and $tags -notcontains "v$Version") { throw "This commit has the tag $($tags -join ', '), not v$Version." }
    if ($tags.Count -eq 0 -and (git tag --list "v$Version")) {
        throw "v$Version is the tag of another commit. A version is never made again: take the next number."
    }
    if ($tags.Count -eq 0) { Write-Warning "This commit has no tag v$Version, so this is a trial: its list names no tag." }
    if (Test-Path $release) { throw "$release is there already. A version is built once; remove the folder if it was a trial." }

    # A version that is handed out checks its licence, so it needs the public key a licence is signed with
    if (-not @(Get-Content 'PEMS.Licensing\Crypto\trusted-keys.json' -Raw | ConvertFrom-Json | ForEach-Object { $_.keys }).Count) {
        $noKey = 'PEMS.Licensing\Crypto\trusted-keys.json holds no key, so this program accepts no licence (docs/process/KEY_MANAGEMENT.md).'
        if ($tags.Count -gt 0) { throw $noKey } else { Write-Warning $noKey }
    }

    # ---- the checks; a red one stops
    Invoke-Step 'Definitions' { python tools/unify/convert.py --check }
    Invoke-Step 'Versions of the modules' { python tools/definitions/module_versions.py }
    Invoke-Step 'Components of others' { python tools/release/notices.py --check }
    Invoke-Step 'State of the whole system' { python tools/definitions/score.py --check }
    Invoke-Step 'Tests of the release tools' { python -m unittest discover -s tools/release }
    if (-not $SkipTests) {
        $last = git tag --list 'v[0-9]*' --merged 'HEAD^' --sort=-v:refname | Select-Object -First 1
        Invoke-Step 'Light tests of what changed' { python tools/test-gates/gates.py --run --base $(if ($last) { $last } else { 'origin/main' }) }
    }

    # ---- one build
    # both lie in one folder and share their files; the web program is the last, so a file both have is its own
    foreach ($project in 'PEMS.Updater', 'PEMS.Web') {
        Invoke-Step "Program $project" {
            dotnet publish "$project/$project.csproj" -c Release -r win-x64 --self-contained true '-p:SatelliteResourceLanguages=en%3Bfa' -p:DebugType=portable -p:PemsEnv=production `
                -p:PemsRelease=true "-p:PathMap=$repo=/_/" -o $program --nologo -v minimal   # the folder of this computer stands in no library
        }
    }
    Copy-Item (Join-Path $repo 'THIRD-PARTY-NOTICES.txt') $program
    Invoke-Step 'Scan' { python tools/release/scan.py $program }
    Invoke-Step 'List' { python tools/release/release_list.py $program --symbols (Join-Path $release 'symbols') }
    $changes = python -X utf8 tools/release/changes.py
    if ($LASTEXITCODE -ne 0) { throw 'The list of changes could not be made.' }
    [System.IO.File]::WriteAllLines((Join-Path $release 'changes.md'), [string[]]$changes)
    New-Setup (Join-Path $release 'trial')
}
finally { Pop-Location }

Write-Host ''
Write-Host "Version $Version is built and not signed yet: $release"
Write-Host 'Next, on the computer that has the signing key:'
Write-Host "  1. dotnet run --project tools/PemsVendorTool -- sign `"$program`" --key <key file>"
Write-Host "  2. tools\release\Release.ps1 -Version $Version -SetupOnly"
