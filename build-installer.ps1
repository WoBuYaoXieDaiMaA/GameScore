# Build self-contained Windows Installer (GameScore_Setup_vX.Y.Z.exe) using Inno Setup 6
param(
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

Write-Host "1/4 Running unit tests..." -ForegroundColor Cyan
dotnet test GameScore.sln -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed." }

$stageDir = Join-Path $PSScriptRoot "publish\InstallerStage"
if (Test-Path $stageDir) {
    Remove-Item -Recurse -Force $stageDir
}

Write-Host "2/4 Publishing self-contained win-x64 app (zero .NET prerequisite)..." -ForegroundColor Cyan
dotnet publish src\GameScore.App\GameScore.App.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -o $stageDir
if ($LASTEXITCODE -ne 0) { throw "Self-contained publish failed." }

# Drop marker so installed builds always store Data cleanly in %LocalAppData%\GameScore
Set-Content -Path (Join-Path $stageDir ".installed") -Value "installed" -NoNewline

# Locate Inno Setup compiler (ISCC.exe)
$isccCandidates = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) }

$iscc = $isccCandidates | Select-Object -First 1
if (-not $iscc) {
    throw "未找到 Inno Setup 6 (ISCC.exe)。请先运行: winget install JRSoftware.InnoSetup"
}

Write-Host "3/4 Compiling installer with Inno Setup ($iscc)..." -ForegroundColor Cyan
& $iscc "/DMyAppVersion=$Version" (Join-Path $PSScriptRoot "installer\GameScore.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }

Write-Host "4/4 Cleaning staging folder..." -ForegroundColor Cyan
Remove-Item -Recurse -Force $stageDir

$outExe = Join-Path $PSScriptRoot "publish\Installer\GameScore_Setup_v$Version.exe"
$sizeMb = [Math]::Round((Get-Item $outExe).Length / 1MB, 2)
Write-Host "Done! Installer ready: $outExe ($sizeMb MB)" -ForegroundColor Green
