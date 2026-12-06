#requires -Version 7.0
<#
.SYNOPSIS
    把 ECDICT 完整 CSV 生成为知微离线词典精简 TSV。

.DESCRIPTION
    ECDICT 原始数据（https://github.com/skywind3000/ECDICT，MIT 许可）与生成的 TSV 都
    不随仓库分发。请先自行下载 stardict.csv，再运行本脚本；默认输出到 artifacts/dict/（已被 .gitignore 忽略）。

.PARAMETER InputPath
    ECDICT 完整 CSV（stardict.csv）路径。

.PARAMETER OutputPath
    输出 TSV 路径，默认 artifacts/dict/dict.tsv。

.PARAMETER Limit
    最多输出词条数，默认 27000。

.EXAMPLE
    .\scripts\build-dict.ps1 -InputPath D:\data\ecdict\stardict.csv

.EXAMPLE
    .\scripts\build-dict.ps1 -InputPath .\stardict.csv -OutputPath .\artifacts\dict\dict.tsv -Limit 30000
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string] $InputPath,

    [string] $OutputPath = '',

    [ValidateRange(1, [int]::MaxValue)]
    [int] $Limit = 27000
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $repoRoot 'artifacts\dict\dict.tsv'
}

$inputFull = [System.IO.Path]::GetFullPath($InputPath, (Get-Location).Path)
if (-not (Test-Path -LiteralPath $inputFull -PathType Leaf)) {
    throw "找不到 ECDICT CSV：$inputFull。请先自行下载 ECDICT（仓库不分发大文件）。"
}

$outputFull = [System.IO.Path]::GetFullPath($OutputPath, (Get-Location).Path)
$outputDir = Split-Path -Parent $outputFull
if ($outputDir -and -not (Test-Path -LiteralPath $outputDir)) {
    New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
}

# 优先使用仓库内本地 SDK（.tools/，不入库）；没有则回退到 PATH 上的 dotnet。
$dotnet = Join-Path $repoRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet -PathType Leaf)) {
    $dotnet = 'dotnet'
}

$projectPath = Join-Path $repoRoot 'tools\EcdictImport\EcdictImport.csproj'
if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw "找不到导入工具项目：$projectPath"
}

Write-Host "ECDICT CSV : $inputFull"
Write-Host "输出 TSV   : $outputFull（上限 $Limit 条）"
Write-Host '提示：ECDICT 原始数据与生成的词典都不随仓库分发；分发生成的词典时请保留 ECDICT 的 MIT 许可与署名。'

& $dotnet run --project $projectPath -c Release -- --input $inputFull --output $outputFull --limit $Limit
if ($LASTEXITCODE -ne 0) {
    throw "词典生成失败（EcdictImport 退出码 $LASTEXITCODE）。"
}

Write-Host "完成：$outputFull"
