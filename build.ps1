$ErrorActionPreference = 'Stop'

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue)?.Source
if (-not $dotnet) {
    $local = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet8\dotnet.exe'
    if (Test-Path $local) { $dotnet = $local }
}
if (-not $dotnet) { throw '没有找到 .NET 8 SDK，请先安装：https://dotnet.microsoft.com/download/dotnet/8.0' }

Push-Location $PSScriptRoot
try {
    # 第一次构建：下载 7-Zip 官方安装包，用 msiexec 解包取出 7z.exe 与 7z.dll
    $exe = Join-Path $PSScriptRoot 'tools\7z.exe'
    $dll = Join-Path $PSScriptRoot 'tools\7z.dll'
    if (-not (Test-Path $exe) -or -not (Test-Path $dll)) {
        Write-Host '准备 7-Zip 内核…'
        $msi = Join-Path $env:TEMP '7z2501-x64.msi'
        if (-not (Test-Path $msi)) {
            Invoke-WebRequest 'https://www.7-zip.org/a/7z2501-x64.msi' -OutFile $msi -UseBasicParsing
        }
        $tmp = Join-Path $env:TEMP 'quiddre-7z'
        if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
        $p = Start-Process msiexec -ArgumentList '/a', "`"$msi`"", '/qn', "TARGETDIR=`"$tmp`"" -Wait -PassThru
        if ($p.ExitCode -ne 0) { throw '解包 7-Zip 安装包失败' }
        New-Item -ItemType Directory -Force (Split-Path $exe) | Out-Null
        Copy-Item (Join-Path $tmp 'Files\7-Zip\7z.exe') $exe -Force
        Copy-Item (Join-Path $tmp 'Files\7-Zip\7z.dll') $dll -Force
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
