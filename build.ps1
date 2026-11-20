param(
    [ValidateSet("All", "Lite", "Full")]
    [string]$Target = "All",
    [string]$Configuration = "Release",
    [string]$OutputDir = "./publish"
)

$ErrorActionPreference = "Stop"

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host " Zapret-AU Build & Publish Script" -ForegroundColor Cyan
Write-Host " Target: $Target | Config: $Configuration" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan

$baseOut = Resolve-Path $OutputDir -ErrorAction SilentlyContinue
if (-not $baseOut) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

function Build-Project($projPath, $outFolder) {
    Write-Host "`n>>> Publishing $projPath to $outFolder ..." -ForegroundColor Yellow
    dotnet publish $projPath `
        -c $Configuration `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -o $outFolder

    if ($LASTEXITCODE -ne 0) {
        Write-Error "Build failed for $projPath"
    }
}

if ($Target -eq "All" -or $Target -eq "Lite") {
    Build-Project "src/ZapretAU.Lite/ZapretAU.Lite.csproj" "$OutputDir/lite"
    Write-Host "[OK] Zapret-AU Lite built successfully in $OutputDir/lite/ZapretAU.Lite.exe" -ForegroundColor Green
}

if ($Target -eq "All" -or $Target -eq "Full") {
    Build-Project "src/ZapretAU.App/ZapretAU.App.csproj" "$OutputDir/full"
    Write-Host "[OK] Zapret-AU Full built successfully in $OutputDir/full/ZapretAU.App.exe" -ForegroundColor Green
}

Write-Host "`n==========================================" -ForegroundColor Cyan
Write-Host " Build process completed successfully!" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan
