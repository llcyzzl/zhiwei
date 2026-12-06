param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
# 优先使用仓库内本地 SDK（.tools/dotnet，不入库），否则用 PATH 中的 dotnet
$dotnet = Join-Path $root '.tools\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) {
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
}
if (-not $dotnet) { throw '.NET SDK not found: install .NET 10 SDK or run from a repo with .tools\dotnet.' }

Push-Location $root

try {
    Write-Host '== restore ==' -ForegroundColor Cyan
    & $dotnet restore zhiwei.slnx
    if ($LASTEXITCODE -ne 0) { throw 'restore failed' }

    Write-Host '== build (warnings as errors) ==' -ForegroundColor Cyan
    & $dotnet build zhiwei.slnx -c $Configuration --no-restore -warnaserror
    if ($LASTEXITCODE -ne 0) { throw 'build failed' }

    Write-Host '== test ==' -ForegroundColor Cyan
    & $dotnet test zhiwei.slnx -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { throw 'test failed' }

    Write-Host '== check passed ==' -ForegroundColor Green
}
finally {
    Pop-Location
}
