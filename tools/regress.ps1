# 一键回归：把 testdata 里每个样本开一遍、解一遍、算 MD5，跟基线比。
#
#   .\tools\regress.ps1            跑一遍并比对基线（有变化返回码 1）
#   .\tools\regress.ps1 -Update    跑一遍并把当前结果记成新基线
#   .\tools\regress.ps1 -Build     先重新编译工具再跑
#
# 改完读取路径以后跑这一条，就知道有没有把别的格式砍坏。

param(
    [switch]$Update,
    [switch]$Build
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet8\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

$exe = Join-Path $root "src\Regress\bin\Release\net8.0\Quiddre.Regress.exe"
if ($Build -or -not (Test-Path $exe)) {
    Write-Host "编译回归工具…"
    & $dotnet build (Join-Path $root "src\Regress") -c Release | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host "编译失败"; exit 2 }
}

$data = Join-Path $root "testdata"
$result = Join-Path $data "regress-result.json"
$baseline = Join-Path $data "baseline.json"

$runArgs = @($data, "--out", $result)
if (-not $Update) { $runArgs += @("--baseline", $baseline) }

& $exe @runArgs
$code = $LASTEXITCODE

if ($Update) {
    Copy-Item -LiteralPath $result -Destination $baseline -Force
    Write-Host "基线已更新：$baseline"
    exit 0
}

if ($code -eq 0) { Write-Host "回归通过。" } else { Write-Host "回归有差异，见过上面列出的条目。" }
exit $code
