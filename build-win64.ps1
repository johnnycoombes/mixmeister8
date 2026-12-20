<#
.SYNOPSIS
    Builds MixMeister 8 for Windows x64 (C++20 native engine DLL + .NET 8 WPF app).
.EXAMPLE
    .\build-win64.ps1
    .\build-win64.ps1 -SelfContained
#>
[CmdletBinding()]
param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [switch]$SelfContained,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$RepoRoot = $PSScriptRoot
$EngineDir = Join-Path $RepoRoot "engine"
$EngineBuild = Join-Path $EngineDir "build-win64"
$DistDir = Join-Path $RepoRoot "dist\MixMeister8-win-x64"

Write-Host "==> 1. Configuring and building native C++20 engine (x64)..." -ForegroundColor Cyan
cmake -S $EngineDir -B $EngineBuild -A x64 -DCMAKE_BUILD_TYPE=$Configuration
cmake --build $EngineBuild --config $Configuration --parallel

$DllPath = Join-Path $EngineBuild "$Configuration\mmn_c.dll"
if (-not (Test-Path $DllPath)) {
    $DllPath = Join-Path $EngineBuild "mmn_c.dll"
}
if (-not (Test-Path $DllPath)) {
    throw "mmn_c.dll was not produced by CMake build."
}

if (-not $SkipTests) {
    Write-Host "==> 2. Running C++ engine unit tests..." -ForegroundColor Cyan
    $TestsExe = Join-Path $EngineBuild "$Configuration\mmn_tests.exe"
    if (-not (Test-Path $TestsExe)) { $TestsExe = Join-Path $EngineBuild "mmn_tests.exe" }
    & $TestsExe
    if ($LASTEXITCODE -ne 0) { throw "mmn_tests failed with exit code $LASTEXITCODE" }

    Write-Host "==> 3. Running .NET 8 integration tests..." -ForegroundColor Cyan
    $env:PATH = "$(Split-Path $DllPath);$env:PATH"
    dotnet run --project (Join-Path $RepoRoot "tests\MixMeister8.Tests\MixMeister8.Tests.csproj") -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "MixMeister8.Tests failed with exit code $LASTEXITCODE" }
}

Write-Host "==> 4. Publishing MixMeister 8 WPF app (win-x64)..." -ForegroundColor Cyan
if (Test-Path $DistDir) { Remove-Item $DistDir -Recurse -Force }
$PublishArgs = @(
    "publish",
    (Join-Path $RepoRoot "src\MixMeister8\MixMeister8.csproj"),
    "-c", $Configuration,
    "-r", "win-x64",
    "-o", $DistDir,
    "--self-contained", ($SelfContained.IsPresent.ToString().ToLowerInvariant())
)
dotnet @PublishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

Copy-Item $DllPath (Join-Path $DistDir "mmn_c.dll") -Force
$CliExe = Join-Path $EngineBuild "$Configuration\mmn.exe"
if (Test-Path $CliExe) { Copy-Item $CliExe (Join-Path $DistDir "mmn.exe") -Force }

Write-Host ""
Write-Host "Build complete! Launch:" -ForegroundColor Green
Write-Host "  $DistDir\MixMeister8.exe" -ForegroundColor Yellow
