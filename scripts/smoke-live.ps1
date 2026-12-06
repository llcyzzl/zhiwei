# 可选：真实接口冒烟，需要网络与知乎 Secret；CI 不运行本脚本。
# Secret 从环境变量 ZHIHU_ACCESS_SECRET 读取（优先），否则读 Windows 凭据管理器条目
# zhiwei/zhihu_access_secret；本脚本与工具都不会打印 Secret 值。
# 用法：
#   powershell -NoProfile -File scripts/smoke-live.ps1
#   powershell -NoProfile -File scripts/smoke-live.ps1 --search 固态电池
#   powershell -NoProfile -File scripts/smoke-live.ps1 --ask "用一句话解释固态电池"

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

Write-Host '可选：真实接口冒烟，需要网络与知乎 Secret。' -ForegroundColor Cyan
Write-Host '（CI 不运行；未传入参数时工具默认执行一次 --search 固态电池 示例）' -ForegroundColor DarkGray

# 优先使用仓库内本地 SDK（.tools/dotnet，不入库），否则用 PATH 中的 dotnet
$dotnet = Join-Path $root '.tools\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) {
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
}
if (-not $dotnet) {
    throw '.NET SDK not found: install .NET 10 SDK or run from a repo with .tools\dotnet.'
}

Push-Location $root

try {
    # 透传所有命令行参数给冒烟工具；工具退出码原样返回给调用方。
    & $dotnet run --project 'tools/ZhihuSmoke/ZhihuSmoke.csproj' -c Release -- @args
    $exitCode = $LASTEXITCODE
}
finally {
    Pop-Location
}

if ($exitCode -ne 0) {
    Write-Host "冒烟工具退出码：$exitCode（0 成功 / 2 参数 / 3 鉴权 / 4 额度或限流 / 5 网络 / 6 服务端 / 7 密钥链）。" -ForegroundColor Yellow
}

exit $exitCode
