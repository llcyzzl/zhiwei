param(
    [string]$Configuration = 'Debug'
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
    & $dotnet run --project 'src/Zhiwei.App/Zhiwei.App.csproj' -c $Configuration
}
finally {
    Pop-Location
}
