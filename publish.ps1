# Build and publish GameScore Windows desktop executable (.exe)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

Write-Host "Running unit tests..." -ForegroundColor Cyan
dotnet test GameScore.sln -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed." }

Write-Host "Publishing Windows x64 executable..." -ForegroundColor Cyan
dotnet publish src\GameScore.App\GameScore.App.csproj `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o publish\GameScore
if ($LASTEXITCODE -ne 0) { throw "Publish failed (if GameScore.exe is currently running, close it first)." }

Write-Host "Done! Executable is at: $PSScriptRoot\publish\GameScore\GameScore.exe" -ForegroundColor Green
