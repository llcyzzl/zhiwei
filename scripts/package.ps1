param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
# 优先使用仓库内本地 SDK（.tools/dotnet，不入库），否则用 PATH 中的 dotnet
$dotnet = Join-Path $root '.tools\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) {
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
}
if (-not $dotnet) { throw '.NET SDK not found: install .NET 10 SDK or run from a repo with .tools\dotnet.' }

$outDir = Join-Path $root 'artifacts'
Push-Location $root

try {
    if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }

    Write-Host "== publish single-file ($Runtime, framework-dependent) ==" -ForegroundColor Cyan
    & $dotnet publish 'src/Zhiwei.App/Zhiwei.App.csproj' -c $Configuration -r $Runtime `
        --self-contained false `
        -p:PublishSingleFile=true `
        -o $outDir
    if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

    # 发布物只保留 exe（pdb 属于调试符号，不随包分发）
    Get-ChildItem $outDir -Filter *.pdb -File -ErrorAction SilentlyContinue | Remove-Item -Force

    Get-ChildItem $outDir -File | ForEach-Object {
        '{0,-40} {1,8:N2} MB' -f $_.Name, ($_.Length / 1MB)
    }
}
finally {
    Pop-Location
}
