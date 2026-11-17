param(
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"

Write-Host "== Velar Browser: build completo ==" -ForegroundColor Cyan
New-Item -ItemType Directory -Force $dist | Out-Null

$commonArgs = @{}
if ($SkipTests) { $commonArgs["SkipTests"] = $true }

& (Join-Path $PSScriptRoot "build-pc.ps1") @commonArgs
& (Join-Path $PSScriptRoot "build-android.ps1") @commonArgs

$winDir = Join-Path $dist "win-x64"
$exe = Join-Path $winDir "VelarBrowser.exe"
if (-not (Test-Path $exe)) { throw "Executavel Windows ausente em $winDir." }

$zip = Join-Path $dist "VelarBrowser-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Write-Host "Empacotando Windows em $zip" -ForegroundColor Yellow
Compress-Archive -Path (Join-Path $winDir "*") -DestinationPath $zip -CompressionLevel Optimal

$apk = Join-Path $dist "VelarBrowser-android.apk"
if (-not (Test-Path $apk)) { throw "APK Android ausente em $apk." }

Write-Host ""
Write-Host "Artefatos:" -ForegroundColor Green
foreach ($artifact in @($zip, $apk)) {
    $size = [math]::Round((Get-Item $artifact).Length / 1MB, 1)
    Write-Host ("  {0} ({1} MB)" -f $artifact, $size)
}
Write-Host ("  {0} ({1} MB)" -f $exe, [math]::Round((Get-Item $exe).Length / 1MB, 1))
