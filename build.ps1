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

# Stop any running instances to avoid file locks
Get-Process ZapretAU.App, ZapretAU.Lite, Zapret-AU, Zapret-AU-Lite -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

$baseOut = Resolve-Path $OutputDir -ErrorAction SilentlyContinue
if (-not $baseOut) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
    $baseOut = (Resolve-Path $OutputDir).Path
} else {
    $baseOut = $baseOut.Path
}

# Locate csc.exe (built-in Windows C# compiler for native zero-dependency bootstrapper)
$cscCandidates = @(
    "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "$env:SystemRoot\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)
$cscPath = $null
foreach ($cand in $cscCandidates) {
    if (Test-Path $cand) {
        $cscPath = $cand
        break
    }
}

if (-not $cscPath) {
    Write-Error "Could not find csc.exe in Windows .NET Framework directory."
}

function Build-Project($projPath, $outFolder) {
    Write-Host "`n>>> Publishing $projPath to $outFolder ..." -ForegroundColor Yellow
    dotnet publish $projPath `
        -c $Configuration `
        -r win-x64 `
        --self-contained false `
        -p:PublishSingleFile=true `
        -o $outFolder

    if ($LASTEXITCODE -ne 0) {
        Write-Error "Build failed for $projPath"
    }
}

function Build-Bootstrapper($outExe, $iconPath, $isLite) {
    Write-Host ">>> Compiling Native Bootstrapper to $outExe ..." -ForegroundColor Yellow
    $defineArg = if ($isLite) { "/define:LITE" } else { "" }
    $manifestPath = "src\ZapretAU.Bootstrapper\app.manifest"
    $sourcePath = "src\ZapretAU.Bootstrapper\Program.cs"

    $outDir = [System.IO.Path]::GetDirectoryName($outExe)
    if (-not (Test-Path $outDir)) {
        New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    }

    $argsList = @(
        "/target:winexe",
        "/platform:anycpu",
        "/optimize+",
        "/win32manifest:$manifestPath",
        "/win32icon:$iconPath",
        "/r:System.dll,System.Windows.Forms.dll,System.Drawing.dll,System.Core.dll",
        "/out:$outExe",
        $sourcePath
    )
    if ($defineArg) {
        $argsList = @($defineArg) + $argsList
    }

    & $cscPath $argsList
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Bootstrapper compilation failed for $outExe"
    }

    $sizeKb = [math]::Round(((Get-Item $outExe).Length / 1KB), 1)
    Write-Host "[OK] Native Bootstrapper compiled successfully: $outExe ($sizeKb KB)" -ForegroundColor Green
}

if ($Target -eq "All" -or $Target -eq "Lite") {
    $liteDir = Join-Path $baseOut "lite"
    if (Test-Path $liteDir) {
        Remove-Item -Path $liteDir -Recurse -Force -ErrorAction SilentlyContinue
    }
    $liteAppDir = Join-Path $liteDir "app"
    Build-Project "src/ZapretAU.Lite/ZapretAU.Lite.csproj" $liteAppDir
    Build-Bootstrapper (Join-Path $liteDir "Zapret-AU-Lite.exe") "src\ZapretAU.Lite\Assets\app.ico" $true
    Write-Host "[OK] Zapret-AU Lite complete package ready in $liteDir" -ForegroundColor Green
}

if ($Target -eq "All" -or $Target -eq "Full") {
    $fullDir = Join-Path $baseOut "full"
    if (Test-Path $fullDir) {
        Remove-Item -Path $fullDir -Recurse -Force -ErrorAction SilentlyContinue
    }
    $fullAppDir = Join-Path $fullDir "app"
    Build-Project "src/ZapretAU.App/ZapretAU.App.csproj" $fullAppDir
    Build-Bootstrapper (Join-Path $fullDir "Zapret-AU.exe") "src\ZapretAU.App\Assets\app.ico" $false
    Write-Host "[OK] Zapret-AU Full complete package ready in $fullDir" -ForegroundColor Green
}

Write-Host "`n==========================================" -ForegroundColor Cyan
Write-Host " Build process completed successfully!" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan
