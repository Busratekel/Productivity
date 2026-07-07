# Sunucuda site klasorunde calistirin: .\verify-iis-deploy.ps1
$ErrorActionPreference = "Continue"
$sitePath = $PSScriptRoot
if ($sitePath -match "scripts$") {
    $sitePath = Join-Path (Split-Path $sitePath -Parent) "publish\iis"
}

Write-Host "=== Productivity IIS Kontrol ===" -ForegroundColor Cyan
Write-Host "Klasor: $sitePath"

$exe = Join-Path $sitePath "ProductivityAPI.exe"
$webConfig = Join-Path $sitePath "web.config"
$logs = Join-Path $sitePath "logs"

$checks = @(
    @{ Name = "ProductivityAPI.exe"; Ok = (Test-Path $exe) },
    @{ Name = "web.config"; Ok = (Test-Path $webConfig) },
    @{ Name = "wwwroot\index.html"; Ok = (Test-Path (Join-Path $sitePath "wwwroot\index.html")) },
    @{ Name = "hostfxr.dll (self-contained)"; Ok = (Test-Path (Join-Path $sitePath "hostfxr.dll")) },
    @{ Name = "appsettings.json"; Ok = (Test-Path (Join-Path $sitePath "appsettings.json")) }
)

foreach ($c in $checks) {
    $color = if ($c.Ok) { "Green" } else { "Red" }
    $mark = if ($c.Ok) { "OK" } else { "EKSIK" }
    Write-Host "[$mark] $($c.Name)" -ForegroundColor $color
}

if (Test-Path $webConfig) {
    [xml]$xml = Get-Content $webConfig
    $ac = $xml.configuration.location.'system.webServer'.aspNetCore
    Write-Host ""
    Write-Host "web.config:" -ForegroundColor Yellow
    Write-Host "  processPath: $($ac.processPath)"
    Write-Host "  hostingModel: $($ac.hostingModel)"
    Write-Host "  stdoutLogEnabled: $($ac.stdoutLogEnabled)"
}

$ancm = "${env:ProgramFiles}\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll"
Write-Host ""
if (Test-Path $ancm) {
    Write-Host "[OK] ASP.NET Core Module V2 kurulu" -ForegroundColor Green
} else {
    Write-Host "[HATA] ASP.NET Core Module V2 YOK - Hosting Bundle kurun" -ForegroundColor Red
    Write-Host "       https://dotnet.microsoft.com/download/dotnet/10.0" -ForegroundColor Yellow
}

Write-Host ""
Write-Host "Son stdout loglari:" -ForegroundColor Yellow
if (Test-Path $logs) {
    Get-ChildItem $logs -Filter "stdout*.log" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 |
        ForEach-Object {
            Write-Host "--- $($_.Name) ---" -ForegroundColor DarkGray
            Get-Content $_.FullName -Tail 30
        }
} else {
    Write-Host "logs klasoru yok veya bos" -ForegroundColor Red
}

Write-Host ""
Write-Host "Exe dogrudan test (5 sn, port 5099):" -ForegroundColor Yellow
$env:ASPNETCORE_URLS = "http://127.0.0.1:5099"
$env:ASPNETCORE_ENVIRONMENT = "Production"
$p = Start-Process -FilePath $exe -WorkingDirectory $sitePath -PassThru -WindowStyle Hidden
Start-Sleep -Seconds 5
if (-not $p.HasExited) {
    try {
        $r = Invoke-WebRequest "http://127.0.0.1:5099" -UseBasicParsing -TimeoutSec 3
        Write-Host "[OK] Uygulama calisiyor - HTTP $($r.StatusCode)" -ForegroundColor Green
    } catch {
        Write-Host "[HATA] Exe ayakta ama HTTP yanit yok: $($_.Exception.Message)" -ForegroundColor Red
    }
    Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
} else {
    Write-Host "[HATA] Exe hemen kapandi (ExitCode $($p.ExitCode)) - logs\stdout*.log bakin" -ForegroundColor Red
}
