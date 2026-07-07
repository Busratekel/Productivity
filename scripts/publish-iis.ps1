# Productivity - IIS icin yayin paketi
# Kullanim:
#   .\scripts\publish-iis.ps1                    # Varsayilan: self-contained win-x64
#   .\scripts\publish-iis.ps1 -FrameworkDependent  # Sunucuda .NET 10 Hosting Bundle gerekir

param(
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$SelfContained = -not $FrameworkDependent
$repoRoot = Split-Path -Parent $PSScriptRoot
$apiProject = Join-Path $repoRoot "Backend\ProductivityAPI\ProductivityAPI.csproj"
$feDir = Join-Path $repoRoot "Frontend\productivity-webapp"
$outDir = Join-Path $repoRoot "publish\iis"

Write-Host "==> Frontend derleniyor..." -ForegroundColor Cyan
Push-Location $feDir
if (-not (Test-Path "node_modules")) {
    npm ci
}
npm run build
Pop-Location

Write-Host "==> API yayinlaniyor (Release)..." -ForegroundColor Cyan
if (Test-Path $outDir) {
    Remove-Item $outDir -Recurse -Force
}

if ($SelfContained) {
    Write-Host "    Mod: Self-contained (win-x64) - .NET sunucuya ayri kurulmaz" -ForegroundColor DarkCyan
    dotnet publish $apiProject -c Release -o $outDir -r win-x64 --self-contained true
} else {
    Write-Host "    Mod: Framework-dependent - sunucuda .NET 10 Hosting Bundle gerekir" -ForegroundColor DarkCyan
    dotnet publish $apiProject -c Release -o $outDir
}

Write-Host "==> Frontend wwwroot'a kopyalaniyor..." -ForegroundColor Cyan
$wwwroot = Join-Path $outDir "wwwroot"
New-Item -ItemType Directory -Force -Path $wwwroot | Out-Null
Copy-Item -Path (Join-Path $feDir "dist\*") -Destination $wwwroot -Recurse -Force

$logsDir = Join-Path $outDir "logs"
New-Item -ItemType Directory -Force -Path $logsDir | Out-Null

# Sunucuya kopyalanacak kontrol scripti
Copy-Item -Path (Join-Path $repoRoot "scripts\verify-iis-deploy.ps1") -Destination $outDir -Force

$startBat = @"
@echo off
cd /d "%~dp0"
set ASPNETCORE_ENVIRONMENT=Production
set ASPNETCORE_URLS=http://0.0.0.0:8080
echo Productivity API baslatiliyor (IIS olmadan) http://localhost:8080
ProductivityAPI.exe
"@
Set-Content -Path (Join-Path $outDir "start-standalone.bat") -Value $startBat -Encoding ASCII

$deployReadme = @"
PRODUCTIVITY - IIS DEPLOY
=========================
Bu paket SELF-CONTAINED (win-x64) dir.
Sunucuya .NET 10 AYRI KURULMAZ ama IIS icin ASP.NET Core Hosting Bundle 10.x GEREKIR.

1) Tum bu klasoru IIS site fiziksel yoluna kopyalayin (exe dahil, 300+ dosya).
2) Application Pool: .NET CLR = "No Managed Code"
3) Application Pool'u yeniden baslatin (Verimlilik).
4) Sorun olursa bu klasorde: powershell -File .\verify-iis-deploy.ps1
5) logs\stdout_*.log dosyasina bakin.

IIS calismiyorsa gecici test: start-standalone.bat (port 8080)
"@
Set-Content -Path (Join-Path $outDir "DEPLOY.txt") -Value $deployReadme -Encoding UTF8

$webConfigPath = Join-Path $outDir "web.config"
if (Test-Path $webConfigPath) {
    [xml]$webConfig = Get-Content $webConfigPath
    $aspNetCore = $webConfig.configuration.location.'system.webServer'.aspNetCore

    if ($SelfContained) {
        $aspNetCore.SetAttribute("processPath", ".\ProductivityAPI.exe")
        $aspNetCore.SetAttribute("arguments", "")
        # Out-of-process: uygulama kendi runtime'ini kullanir (eski ANCM ile daha uyumlu)
        $aspNetCore.SetAttribute("hostingModel", "outofprocess")
    }

    $aspNetCore.SetAttribute("stdoutLogEnabled", "true")
    $aspNetCore.SetAttribute("stdoutLogFile", ".\logs\stdout")
    $webConfig.Save($webConfigPath)
}

Write-Host ""
Write-Host "Hazir: $outDir" -ForegroundColor Green
if ($SelfContained) {
    Write-Host "Self-contained paket: Sunucuya .NET 10 kurmaniz gerekmez." -ForegroundColor Green
    Write-Host "IIS icin yine de 'ASP.NET Core Module' (Hosting Bundle) gerekir." -ForegroundColor Yellow
    Write-Host "Hosting Bundle yukleyemiyorsaniz: ProductivityAPI.exe'yi dogrudan calistirip port acabilirsiniz." -ForegroundColor Yellow
} else {
    Write-Host "Sunucuda .NET 10 ASP.NET Core Hosting Bundle kurulu olmali." -ForegroundColor Yellow
}
Write-Host "appsettings.Production.json: baglanti appsettings.json'dan gelir (Production'da ezilmez)." -ForegroundColor Yellow
Write-Host "Sunucuda verify-iis-deploy.ps1 ve DEPLOY.txt dosyalarina bakin." -ForegroundColor Yellow
Write-Host "iisreset gerekmez; site veya Application Pool'u yeniden baslatmak yeterli." -ForegroundColor Cyan
