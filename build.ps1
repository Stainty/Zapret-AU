param(
    [ValidateSet("All", "Lite", "Full")]
    [string]$Target = "All",
    [string]$Configuration = "Release",
    [string]$OutputDir = "./publish"
)

$ErrorActionPreference = "Stop"

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host " Zapret-AU Build & Publish Script (Single-File Native Bootstrapper)" -ForegroundColor Cyan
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

function Compress-ToGzip($sourceFile, $destFile) {
    $srcBytes = [System.IO.File]::ReadAllBytes($sourceFile)
    $destStream = [System.IO.File]::Create($destFile)
    $gz = New-Object System.IO.Compression.GZipStream($destStream, [System.IO.Compression.CompressionMode]::Compress)
    $gz.Write($srcBytes, 0, $srcBytes.Length)
    $gz.Close()
    $destStream.Close()
}

function Build-Standalone($projPath, $exeName, $iconPath, $isLite, $targetDir) {
    $tempBuild = Join-Path $env:TEMP ("ZapretAU_Build_" + [System.Guid]::NewGuid().ToString("N"))
    try {
        Write-Host "`n>>> [1/3] Publishing $projPath (Framework-Dependent SingleFile) ..." -ForegroundColor Yellow
        dotnet publish $projPath `
            -c $Configuration `
            -r win-x64 `
            --self-contained false `
            -p:PublishSingleFile=true `
            -o $tempBuild

        if ($LASTEXITCODE -ne 0) {
            Write-Error "Build failed for $projPath"
        }

        $payloadExeName = if ($isLite) { "ZapretAU.Lite.exe" } else { "ZapretAU.App.exe" }
        $appExe = Join-Path $tempBuild $payloadExeName
        if (-not (Test-Path $appExe)) {
            Write-Error "Expected published binary not found: $appExe"
        }

        $appSizeMb = [math]::Round(((Get-Item $appExe).Length / 1MB), 2)
        Write-Host ">>> Published core app: $appSizeMb MB" -ForegroundColor DarkGray

        # Compress payload
        Write-Host ">>> [2/3] Compressing payload with GZip ..." -ForegroundColor Yellow
        $payloadFile = Join-Path $tempBuild "payload.bin"
        Compress-ToGzip $appExe $payloadFile
        $gzSizeMb = [math]::Round(((Get-Item $payloadFile).Length / 1MB), 2)
        Write-Host ">>> Compressed payload: $gzSizeMb MB" -ForegroundColor DarkGray

        # Build bootstrapper embedding payload
        Write-Host ">>> [3/3] Compiling Single-File Native Bootstrapper with embedded payload ..." -ForegroundColor Yellow
        if (Test-Path $targetDir) {
            Remove-Item -Path $targetDir -Recurse -Force -ErrorAction SilentlyContinue
        }
        New-Item -ItemType Directory -Path $targetDir -Force | Out-Null

        $finalExe = Join-Path $targetDir $exeName
        $defineArg = if ($isLite) { "/define:LITE" } else { "" }
        $manifestPath = "src\ZapretAU.Bootstrapper\app.manifest"
        $sourcePath = "src\ZapretAU.Bootstrapper\Program.cs"

        $argsList = @(
            "/target:winexe",
            "/platform:anycpu",
            "/optimize+",
            "/win32manifest:$manifestPath",
            "/win32icon:$iconPath",
            "/resource:$payloadFile,AppPayload",
            "/r:System.dll,System.Windows.Forms.dll,System.Drawing.dll,System.Core.dll",
            "/out:$finalExe",
            $sourcePath
        )
        if ($defineArg) {
            $argsList = @($defineArg) + $argsList
        }

        & $cscPath $argsList
        if ($LASTEXITCODE -ne 0) {
            Write-Error "Bootstrapper compilation failed for $finalExe"
        }

        $finalSizeMb = [math]::Round(((Get-Item $finalExe).Length / 1MB), 2)
        $finalSizeKb = [math]::Round(((Get-Item $finalExe).Length / 1KB), 1)
        Write-Host "[SUCCESS] Single-File Executable ready: $finalExe" -ForegroundColor Green
        Write-Host "          Total size: $finalSizeMb MB ($finalSizeKb KB) - 100% Self-Contained Launcher!" -ForegroundColor Green
    }
    finally {
        if (Test-Path $tempBuild) {
            Remove-Item -Path $tempBuild -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

if ($Target -eq "All" -or $Target -eq "Lite") {
    Build-Standalone "src/ZapretAU.Lite/ZapretAU.Lite.csproj" "Zapret-AU-Lite.exe" "src\ZapretAU.Lite\Assets\app.ico" $true (Join-Path $baseOut "lite")
}

if ($Target -eq "All" -or $Target -eq "Full") {
    Build-Standalone "src/ZapretAU.App/ZapretAU.App.csproj" "Zapret-AU.exe" "src\ZapretAU.App\Assets\app.ico" $false (Join-Path $baseOut "full")
}

Write-Host "`n==========================================" -ForegroundColor Cyan
Write-Host " Build process completed successfully!" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan
