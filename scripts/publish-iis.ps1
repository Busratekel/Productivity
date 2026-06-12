# Productivity - IIS icin yayin paketi
# Kullanim:
#   .\scripts\publish-iis.ps1                    # Sunucuda .NET 10 Hosting Bundle gerekir
#   .\scripts\publish-iis.ps1 -SelfContained     # .NET runtime klasorde (sunucuya .NET kurulumu gerekmez)

param(
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"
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
Write-Host "appsettings.Production.json baglanti dizesini guncelleyin." -ForegroundColor Yellow
Write-Host "iisreset gerekmez; site veya Application Pool'u yeniden baslatmak yeterli." -ForegroundColor Cyan
