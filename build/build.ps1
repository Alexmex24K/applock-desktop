<#
.SYNOPSIS
    Builds, tests and publishes AppLock.

.DESCRIPTION
    Produces a self-contained, single-file x64 build so the end user does not need the .NET runtime
    installed. Optionally builds the Inno Setup installer.

.EXAMPLE
    pwsh -File build/build.ps1
    pwsh -File build/build.ps1 -Configuration Release -Installer
    pwsh -File build/build.ps1 -SkipTests
#>

[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',

    [switch] $SkipTests,

    [switch] $Integration,

    [switch] $Installer,

    [string] $OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts\publish' }

function Write-Step {
    param([string] $Text)
    Write-Host ''
    Write-Host "==> $Text" -ForegroundColor Cyan
}

function Invoke-Checked {
    param([string] $Description, [scriptblock] $Action)
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "$Description failed with exit code $LASTEXITCODE."
    }
}

# ---------------------------------------------------------------------------
Write-Step 'Checking the toolchain'
$sdk = (dotnet --version)
Write-Host "    .NET SDK $sdk"

# ---------------------------------------------------------------------------
Write-Step 'Generating the application icon'
& (Join-Path $PSScriptRoot 'make-icon.ps1')

# ---------------------------------------------------------------------------
Write-Step "Building the solution ($Configuration)"
Invoke-Checked 'Build' {
    dotnet build (Join-Path $root 'AppLock.sln') -c $Configuration --nologo -v minimal
}

# ---------------------------------------------------------------------------
if (-not $SkipTests) {
    Write-Step 'Running the test suite'
    # Building through the .sln sets Platform=x64, which adds an extra folder level, while building
    # the .csproj directly does not. Search for the runner instead of guessing its path.
    $testBin = Join-Path $root 'tests\AppLock.Tests\bin'
    $testExe = Get-ChildItem -Path $testBin -Filter 'AppLock.Tests.exe' -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like "*\$Configuration\*" } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName

    if (-not $testExe) { throw "Test runner not found under $testBin for configuration $Configuration." }
    Write-Host "    Runner: $testExe"

    $testArgs = @()
    if ($Integration) { $testArgs += '--integration' }

    Invoke-Checked 'Tests' { & $testExe @testArgs }
}

# ---------------------------------------------------------------------------
Write-Step "Publishing self-contained to $OutputDirectory"
if (Test-Path $OutputDirectory) { Remove-Item $OutputDirectory -Recurse -Force }

Invoke-Checked 'Publish' {
    dotnet publish (Join-Path $root 'src\AppLock.App\AppLock.App.csproj') `
        -c $Configuration `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -p:SatelliteResourceLanguages=en `
        -o $OutputDirectory `
        --nologo -v minimal
}

$exe = Join-Path $OutputDirectory 'AppLock.exe'
if (-not (Test-Path $exe)) { throw "Publish did not produce $exe" }

$sizeMb = [Math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "    AppLock.exe -> $sizeMb MB (self-contained, no runtime needed)"

# ---------------------------------------------------------------------------
# ReadyToRun and trimming are deliberately NOT enabled:
#   - PublishTrimmed breaks WPF reflection-based XAML loading.
#   - ReadyToRun roughly doubles the file size for a start-up gain that is irrelevant for an
#     application that starts once per session and then lives in the tray.
# ---------------------------------------------------------------------------

if ($Installer) {
    Write-Step 'Building the installer'

    $iscc = Get-Command 'iscc.exe' -ErrorAction SilentlyContinue
    if (-not $iscc) {
        # Inno Setup 6 can be installed machine-wide or per user (winget --scope user), so check
        # both locations before giving up.
        $candidates = @(
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
            "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
            "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
        )
        $found = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
        if (-not $found) {
            throw "Inno Setup 6 (ISCC.exe) not found. Install it from https://jrsoftware.org/isdl.php or skip -Installer."
        }
        $iscc = $found
    }
    else {
        $iscc = $iscc.Source
    }

    $script = Join-Path $root 'installer\AppLock.iss'
    Invoke-Checked 'Installer' {
        & $iscc "/DPublishDir=$OutputDirectory" "/DRepoRoot=$root" $script
    }

    Write-Host "    Installer -> $(Join-Path $root 'artifacts\installer')"
}

Write-Step 'Done'
Write-Host "    Run it with: $exe" -ForegroundColor Green
