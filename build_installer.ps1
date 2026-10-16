# =====================================================================
# DoubleShoter POS - 1-Click Installer Builder
# =====================================================================

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "  Olmerta Cafe POS - Building Release Package & Installer" -ForegroundColor Green
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Publish self-contained win-x64 Release build
Write-Host "`n[1/3] Publishing .NET 10 Self-Contained Release Build..." -ForegroundColor Yellow
dotnet publish DoubleShoter.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o .\PublishOutput

if ($LASTEXITCODE -ne 0) {
    Write-Host "Build failed! Please check errors." -ForegroundColor Red
    exit 1
}

# 2. Ensure all Images are synced to PublishOutput
Write-Host "`n[2/3] Bundling all 230+ Product Images..." -ForegroundColor Yellow
if (Test-Path "$env:LOCALAPPDATA\DoubleShoter\Images") {
    New-Item -ItemType Directory -Force -Path .\PublishOutput\Images | Out-Null
    Copy-Item -Path "$env:LOCALAPPDATA\DoubleShoter\Images\*" -Destination .\PublishOutput\Images -Force -Recurse
    $imgCount = (Get-ChildItem -Path .\PublishOutput\Images).Count
    Write-Host "  -> Bundled $imgCount images successfully." -ForegroundColor Green
} else {
    Write-Host "  -> Images directory checked." -ForegroundColor Green
}

# Ensure Icon and License are in PublishOutput
Copy-Item -Path .\ICON.ico -Destination .\PublishOutput\ICON.ico -Force -ErrorAction SilentlyContinue
Copy-Item -Path .\LICENSE.txt -Destination .\PublishOutput\LICENSE.txt -Force -ErrorAction SilentlyContinue

# 3. Check for Inno Setup compiler
Write-Host "`n[3/3] Building Inno Setup Installer..." -ForegroundColor Yellow
$isccPaths = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
    "C:\Users\zaidb.ZAIDDRG\AppData\Local\Programs\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 7\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 7\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 5\ISCC.exe"
)

$compiled = $false
foreach ($iscc in $isccPaths) {
    if (Test-Path $iscc) {
        Write-Host "  -> Found Inno Setup Compiler at: $iscc" -ForegroundColor Green
        & $iscc .\DoubleShoter_Setup.iss
        if ($LASTEXITCODE -eq 0) {
            $compiled = $true
            Write-Host "`n==========================================================" -ForegroundColor Green
            Write-Host "  SUCCESS: Installer created in .\InstallerOutput\" -ForegroundColor Green
            Write-Host "==========================================================" -ForegroundColor Green
            break
        }
    }
}

if (-not $compiled) {
    Write-Host "`n[NOTE] Inno Setup compiler is not in standard path." -ForegroundColor Yellow
    Write-Host "You can open 'DoubleShoter_Setup.iss' inside Inno Setup Compiler and click 'Build / Compile' to generate the setup file!" -ForegroundColor Cyan
}
