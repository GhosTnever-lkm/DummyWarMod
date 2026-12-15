<#
.SYNOPSIS
  Convenience wrapper in src\ for safe DummyWarMod build, unit test, deploy, and AI_TEST_LAB verification.
.DESCRIPTION
  Delegates to "..\DummyWar Alpha 0.0.5 Hotfix1\run_tests.ps1" with default -Mode check
  (Release build with DeployToGame=false + all 131 standalone unit tests + structured report in src\TestReports\).
.EXAMPLE
  .\verify.ps1
  .\verify.ps1 -Mode build
  .\verify.ps1 -Mode unit
  .\verify.ps1 -Mode deploy
  .\verify.ps1 -Mode smoke -Deploy
#>
param(
    [ValidateSet("check", "build", "unit", "deploy", "smoke", "full", "custom")]
    [string]$Mode = "check",
    [string]$Scenario = "",
    [int]$Seed = 1337,
    [double]$TimeScale = 2.5,
    [int]$Duration = 18,
    [int]$RamLimitMb = 2200,
    [switch]$Visual,
    [switch]$SkipBuild,
    [switch]$Deploy,
    [switch]$IncludeNative,
    [switch]$AllowKillExisting,
    [int]$TimeoutSec = 360
)

$SrcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RootDir = Split-Path -Parent $SrcDir
$RunTestsPath = Join-Path $RootDir "DummyWar Alpha 0.0.5 Hotfix1\run_tests.ps1"

if (-not (Test-Path $RunTestsPath)) {
    Write-Host "FAIL: run_tests.ps1 not found at $RunTestsPath" -ForegroundColor Red
    exit 1
}

& $RunTestsPath @PSBoundParameters
exit $LASTEXITCODE
