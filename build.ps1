$ErrorActionPreference = 'Stop'

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue)?.Source
if (-not $dotnet) {
    $local = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet8\dotnet.exe'
    if (Test-Path $local) { $dotnet = $local }
}
if (-not $dotnet) { throw '没有找到 .NET 8 SDK，请先安装：https://dotnet.microsoft.com/download/dotnet/8.0' }

Push-Location $PSScriptRoot
try {
    # 第一次构建：从 NuGet 缓存里把 7za.exe 取出来（不放进仓库）
    $za = Join-Path $PSScriptRoot 'tools\7za.exe'
    if (-not (Test-Path $za)) {
        Write-Host '准备 7za.exe…'
        & $dotnet restore src\App\Quiddre.App.csproj | Out-Null
        $pkg = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\7-zip.commandline') -Recurse -Filter '7za.exe' |
               Where-Object { $_.FullName -match 'x64' } | Select-Object -First 1
        if (-not $pkg) { throw '没有找到 7za.exe，请先执行 dotnet add package 7-Zip.CommandLine' }
        New-Item -ItemType Directory -Force (Split-Path $za) | Out-Null
        Copy-Item $pkg.FullName $za -Force
    }

    & $dotnet publish src\App\Quiddre.App.csproj `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:EnableCompressionInSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o dist
    Write-Host ''
    Write-Host ('生成完成：' + (Resolve-Path dist\Quiddre*.exe))
} finally {
    Pop-Location
}
