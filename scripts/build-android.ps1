param(
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$android = Join-Path $root "android"
$dist = Join-Path $root "dist"
$pack = Join-Path $root "filters/out/pack"
$sdkDefault = "C:\Users\NTFIBRA\Documents\Qoder\2026-11-05\518914d1\tools\android-sdk"
$jdkDefault = "C:\Users\NTFIBRA\Documents\Qoder\2026-11-05\518914d1\tools\jdk21\jdk-21.0.13+9"
$keystoreSource = "C:\Users\NTFIBRA\Documents\Qoder\ntplay-kit\keystore\ntplayone-release.keystore"
$passwordFile = "C:\Users\NTFIBRA\Documents\Qoder\2026-11-05\518914d1\tools\android-signing-password.txt"

Write-Host "== Velar Browser (Android) ==" -ForegroundColor Cyan

if (-not (Test-Path (Join-Path $pack "hosts.txt"))) {
    Write-Host "Pacote de filtros ausente; compilando EasyList + EasyPrivacy..." -ForegroundColor Yellow
    Push-Location (Join-Path $root "filters")
    try {
        $offline = Test-Path (Join-Path $root "filters/cache")
        if ($offline) { node src/compile.mjs --offline } else { node src/compile.mjs }
        if ($LASTEXITCODE -ne 0) { throw "Compilacao dos filtros falhou." }
    }
    finally { Pop-Location }
}

$localPropsPath = Join-Path $android "local.properties"
$props = [ordered]@{}
if (Test-Path $localPropsPath) {
    foreach ($line in Get-Content $localPropsPath) {
        if ($line -match '^([^=]+)=(.*)$') { $props[$Matches[1]] = $Matches[2] }
    }
}
if (-not $props.Contains("sdk.dir")) {
    $props["sdk.dir"] = $sdkDefault -replace '\\', '/'
}

$keystore = Join-Path $android "keystore/ntplayone-release.keystore"
if (-not (Test-Path $keystore)) {
    if (-not (Test-Path $keystoreSource)) {
        throw "Keystore de release ausente. Coloque ntplayone-release.keystore em android/keystore/."
    }
    New-Item -ItemType Directory -Force (Split-Path $keystore) | Out-Null
    Copy-Item $keystoreSource $keystore
}

if (-not $props.Contains("velar.storePassword")) {
    if (-not (Test-Path $passwordFile)) {
        throw "Senha do keystore ausente. Defina velar.storePassword e velar.keyPassword em android/local.properties."
    }
    $password = (Get-Content $passwordFile -Raw).Trim()
    $props["velar.keystore"] = $keystore -replace '\\', '/'
    $props["velar.keyAlias"] = "ntplayone"
    $props["velar.storePassword"] = $password
    $props["velar.keyPassword"] = $password
}

$props.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" } |
    Set-Content $localPropsPath -Encoding ascii

$jdk = $jdkDefault
$gradleProps = Join-Path $android "gradle.properties"
if (Test-Path $gradleProps) {
    $match = Select-String -Path $gradleProps -Pattern '^org\.gradle\.java\.home=(.+)$' | Select-Object -First 1
    if ($match) { $jdk = $match.Matches[0].Groups[1].Value -replace '\\\\', '\' }
}
if (-not (Test-Path (Join-Path $jdk "bin/java.exe"))) {
    throw "JDK 21 nao encontrado em $jdk"
}
$env:JAVA_HOME = $jdk

Push-Location $android
try {
    if (-not $SkipTests) {
        Write-Host "Testes JVM..." -ForegroundColor Yellow
        & .\gradlew.bat :app:testDebugUnitTest --console=plain
        if ($LASTEXITCODE -ne 0) { throw "Testes falharam." }
    }
    Write-Host "Compilando APK de release..." -ForegroundColor Yellow
    & .\gradlew.bat :app:assembleRelease --console=plain
    if ($LASTEXITCODE -ne 0) { throw "Build Android falhou." }
}
finally { Pop-Location }

$apk = Join-Path $android "app/build/outputs/apk/release/app-release.apk"
if (-not (Test-Path $apk)) { throw "APK de release nao gerado." }
New-Item -ItemType Directory -Force $dist | Out-Null
$target = Join-Path $dist "VelarBrowser-android.apk"
Copy-Item $apk $target -Force

$sdk = $props["sdk.dir"]
$buildTools = Join-Path $sdk "build-tools/35.0.0"
$apksigner = Join-Path $buildTools "apksigner.bat"
$aapt = Join-Path $buildTools "aapt.exe"
if (Test-Path $apksigner) {
    Write-Host "Verificando assinatura..." -ForegroundColor Yellow
    & $apksigner verify --print-certs $target
    if ($LASTEXITCODE -ne 0) { throw "Assinatura do APK invalida." }
}
if (Test-Path $aapt) {
    & $aapt dump badging $target | Select-String 'package:|sdkVersion|targetSdkVersion|application-label:'
}

$size = [math]::Round((Get-Item $target).Length / 1MB, 1)
Write-Host "OK: $target ($size MB)" -ForegroundColor Green
