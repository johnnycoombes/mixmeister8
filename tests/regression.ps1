<#
.SYNOPSIS
    End-to-end regression suite for MixMeister 8 on Windows x64.
.EXAMPLE
    .\tests\regression.ps1
#>
$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path $PSScriptRoot -Parent
$Exe = Join-Path $RepoRoot "dist\MixMeister8-win-x64\MixMeister8.exe"
$EngineTests = Join-Path $RepoRoot "engine\build-win64\Release\mmn_tests.exe"

if (-not (Test-Path $Exe)) {
    throw "Build the Windows x64 app first with: .\build-win64.ps1"
}

Write-Host "1. C++ engine tests" -ForegroundColor Cyan
if (Test-Path $EngineTests) { & $EngineTests; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE } }

Write-Host "2. .NET 8 Core & native C API integration tests" -ForegroundColor Cyan
$env:PATH = "$(Split-Path $Exe);$env:PATH"
dotnet run --project (Join-Path $RepoRoot "tests\MixMeister8.Tests\MixMeister8.Tests.csproj") -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "3. WPF CLI smoke checks (--fxtest and .mmp lossless round-trip)" -ForegroundColor Cyan
& $Exe --fxtest
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $Exe --roundtrip (Join-Path $RepoRoot "engine\validacion\mmp-experimentos")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "All Windows x64 regression checks passed." -ForegroundColor Green
