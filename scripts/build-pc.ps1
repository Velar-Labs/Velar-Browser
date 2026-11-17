param(
    [string]$Configuration = "Release",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "pc/src/VelarBrowser/VelarBrowser.csproj"
$tests = Join-Path $root "pc/tests/VelarBrowser.Tests/VelarBrowser.Tests.csproj"
$output = Join-Path $root "dist/win-x64"

Write-Host "== Velar Browser (Windows) ==" -ForegroundColor Cyan

$pack = Join-Path $root "filters/out/pack"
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
$appFilters = Join-Path $root "pc/src/VelarBrowser/Filters"
if (Test-Path $appFilters) { Remove-Item $appFilters -Recurse -Force }
New-Item -ItemType Directory -Path $appFilters | Out-Null
Copy-Item (Join-Path $pack "*") $appFilters -Recurse -Force
Write-Host "Filtros copiados para o app." -ForegroundColor Yellow

if (-not $SkipTests) {
    Write-Host "Testes unitarios..." -ForegroundColor Yellow
    dotnet test $tests -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw "Testes falharam." }
}

Write-Host "Publicando build self-contained em $output" -ForegroundColor Yellow
if (Test-Path $output) { Remove-Item $output -Recurse -Force }
dotnet publish $project -c $Configuration -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -o $output --nologo
if ($LASTEXITCODE -ne 0) { throw "Publicacao falhou." }

$exe = Join-Path $output "VelarBrowser.exe"
if (-not (Test-Path $exe)) { throw "Executavel nao gerado." }
$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "OK: $exe ($size MB)" -ForegroundColor Green
Write-Host "Assets: $((Get-ChildItem (Join-Path $output 'Assets')).Count) arquivos"
Write-Host "Filtros: $((Get-ChildItem (Join-Path $output 'Filters')).Count) arquivos"
