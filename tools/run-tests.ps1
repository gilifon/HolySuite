# RUNS HOLYLOGGER'S OWN CHECKS.
#
#   powershell -ExecutionPolicy Bypass -File tools\run-tests.ps1
#
# Builds HolyLogger into a temporary folder (never into the project's own bin/obj, so it is safe
# while Visual Studio is open), builds HolyLogger.Tests into the same folder, and runs it.
# The tests work on throwaway files only - never on the operator's log, settings or holylogger.log.
# HolyLogger itself is not started.
#
# Exit code 0 = every test passed.
param(
    [string]$Only = "",          # run only the tests whose name contains this
    [switch]$SkipBuild           # reuse the last build of HolyLogger
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $env:TEMP "HolyLoggerTestBuild"
$bin  = Join-Path $work "bin"
$obj  = Join-Path $work "obj"
$tobj = Join-Path $work "tobj"

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -prerelease -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
if (-not $msbuild) { Write-Host "MSBuild was not found."; exit 2 }

$common = @("/p:Configuration=Debug", "/p:Platform=x64", "/nodeReuse:false", "/m:1", "/v:quiet", "/nologo", "/clp:ErrorsOnly")

if (-not $SkipBuild -or -not (Test-Path (Join-Path $bin "HolyLogger.exe"))) {
    Write-Host "Building HolyLogger..."
    & $msbuild (Join-Path $root "HolyLogger\HolyLogger.csproj") @common "/p:OutputPath=$bin\\" "/p:IntermediateOutputPath=$obj\\"
    if ($LASTEXITCODE -ne 0) { Write-Host "HolyLogger did not build."; exit 2 }
}

Write-Host "Building the tests..."
& $msbuild (Join-Path $root "HolyLogger.Tests\HolyLogger.Tests.csproj") @common "/p:HolyBin=$bin" "/p:IntermediateOutputPath=$tobj\\"
if ($LASTEXITCODE -ne 0) { Write-Host "The tests did not build."; exit 2 }

# Where the program's source is, for the tests that check how it is written (SourceRuleTests.cs).
$env:HOLY_SRC = Join-Path $root "HolyLogger"

Write-Host "Running the tests..."
Write-Host ""
if ($Only) { & (Join-Path $bin "HolyLogger.Tests.exe") $Only } else { & (Join-Path $bin "HolyLogger.Tests.exe") }
exit $LASTEXITCODE
