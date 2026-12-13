# MiniMonitorDeskBand 构建脚本
# 产物：MiniMonitorDeskBand.dll（桌面挂件本体）、MiniMonitorDeskBandHost.exe、MiniMonitorBandGuard.exe
#
# 几个必须点（改脚本前先读）：
#  1. CSDeskBand.cs 用了 C# 6 字符串插值，系统自带的 Framework csc 只到 C# 5，会报 CS1056，
#     所以必须用 Roslyn 的 csc.exe（放在本目录 roslyn\tools\，见下面 $csc 的探测顺序）。
#  2. 必须 /define:DESKBAND_WINFORMS，否则 CSDeskBandWin 整个类不参与编译，DLL 里就没有挂件。
#  3. StatusControl.cs 引用了 MiniMonitor 的 Shot / ShotUi / Snip / TempBus 四个源文件，
#     必须一起编进这个 DLL，不能只编 DeskBand 目录里的三个 .cs。
#  4. 三个产物都要用 MiniMonitorDeskBand.snk 签名，否则注册到任务栏会被拒。
#  5. PawnIOLib.dll 是原生库，不能当 /r: 引用，引用列表里只能放托管程序集。

param(
    [string]$OutDir = $PSScriptRoot
)

$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$mm  = Join-Path $dir '..\MiniMonitor'
$mm  = [IO.Path]::GetFullPath($mm)

# --- 编译器：优先仓库内 Roslyn，其次 VS 自带 Roslyn ---
# 缺 roslyn\tools 时自动从 nupkg 解出（先本地、再 NuGet），换台机器也能一条命令构建，
# 不用再手工去 NuGet 下载解压（1.5.53 之前这一步是文档里的一句话，实际没人照做）。
$roslynTools = Join-Path $dir 'roslyn\tools'
if (-not (Test-Path (Join-Path $roslynTools 'csc.exe'))) {
    $pkg = @(
        (Join-Path $dir 'roslyn.nupkg'),
        (Join-Path $dir '..\deps\tools\roslyn.nupkg'),
        (Join-Path $env:TEMP 'roslyn.nupkg')
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1

    if (-not $pkg) {
        $pkg = Join-Path $env:TEMP 'roslyn.nupkg'
        $url = 'https://www.nuget.org/api/v2/package/Microsoft.Net.Compilers.Toolset/3.11.0'
        Write-Host "本地没有 Roslyn 包，尝试从 NuGet 下载：$url"
        try {
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -Uri $url -OutFile $pkg -UseBasicParsing -TimeoutSec 120
        }
        catch {
            throw "拿不到 Roslyn 编译器：下载失败（$($_.Exception.Message)）。请手工把 Microsoft.Net.Compilers.Toolset 3.11.0 的 tasks\net472\ 内容放到 $roslynTools 下。"
        }
    }

    $zip = Join-Path $env:TEMP ('roslyn_' + [Guid]::NewGuid().ToString('N') + '.zip')
    Copy-Item -LiteralPath $pkg -Destination $zip -Force
    $expand = Join-Path $env:TEMP ('roslyn_' + [Guid]::NewGuid().ToString('N'))
    try { Expand-Archive -LiteralPath $zip -DestinationPath $expand -Force }
    catch { throw "Roslyn 包解压失败：$($_.Exception.Message)" }

    $src = Join-Path $expand 'tasks\net472'
    if (-not (Test-Path $src)) {
        $hit = Get-ChildItem -LiteralPath $expand -Recurse -Filter 'csc.exe' |
               Where-Object { $_.FullName -like '*net472*' } | Select-Object -First 1
        if ($hit) { $src = $hit.DirectoryName }
    }
    if (-not (Test-Path (Join-Path $src 'csc.exe'))) {
        throw "Roslyn 包里没找到 tasks\net472\csc.exe，包结构可能变了。"
    }

    New-Item -ItemType Directory -Force -Path $roslynTools | Out-Null
    Copy-Item -Path (Join-Path $src '*') -Destination $roslynTools -Recurse -Force
    Remove-Item -LiteralPath $zip -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $expand -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "已从包中解出 Roslyn：$roslynTools"
}

$cscCandidates = @(
    (Join-Path $dir 'roslyn\tools\csc.exe'),
    'C:\Program Files\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
)
$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    throw "找不到 Roslyn 编译器。请把 Microsoft.Net.Compilers.Toolset 的 tasks\net472\ 内容放到 $roslynTools 下（要有 csc.exe）。"
}

# --- 源码：DeskBand 四个 + MiniMonitor 四个 ---
$sources = @(
    (Join-Path $dir 'CSDeskBand.cs'),
    (Join-Path $dir 'MiniMonitorDeskBand.cs'),
    (Join-Path $dir 'StatusControl.cs'),
    (Join-Path $dir 'PopMenu.cs'),
    (Join-Path $mm  'Shot.cs'),
    (Join-Path $mm  'ShotUi.cs'),
    (Join-Path $mm  'Snip.cs'),
    (Join-Path $mm  'TempBus.cs')
)
foreach ($s in $sources) { if (-not (Test-Path $s)) { throw "缺少源文件：$s" } }

# --- 引用：系统程序集 + MiniMonitor 里的托管依赖 ---
$managed = @(
    'LibreHardwareMonitorLib.dll',
    'System.Buffers.dll',
    'System.Memory.dll',
    'System.Runtime.CompilerServices.Unsafe.dll'
) | ForEach-Object { Join-Path $mm $_ } | Where-Object { Test-Path $_ }

$refs = @('System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Xml.dll') + $managed
$refArgs = $refs | ForEach-Object { "/r:$_" }

# 源码统一存成 UTF-8 BOM，csc 读中文注释才不会乱码
foreach ($s in $sources) {
    $t = [IO.File]::ReadAllText($s)
    [IO.File]::WriteAllText($s, $t, (New-Object Text.UTF8Encoding($true)))
}

$snk = Join-Path $dir 'MiniMonitorDeskBand.snk'
if (-not (Test-Path $snk)) { throw "缺少签名文件：$snk" }

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# --- 1) 挂件本体 DLL ---
$dllOut = Join-Path $OutDir 'MiniMonitorDeskBand.dll'
& $csc /nologo /target:library /platform:x64 /optimize+ /define:DESKBAND_WINFORMS "/keyfile:$snk" "/out:$dllOut" $refArgs $sources
if ($LASTEXITCODE -ne 0) { throw "挂件 DLL 编译失败，退出码 $LASTEXITCODE" }

# --- 2) 宿主进程 ---
$hostOut = Join-Path $OutDir 'MiniMonitorDeskBandHost.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ "/keyfile:$snk" "/r:$dllOut" "/out:$hostOut" $refArgs (Join-Path $dir 'MiniMonitorDeskBandHost.cs')
if ($LASTEXITCODE -ne 0) { throw "宿主编译失败，退出码 $LASTEXITCODE" }

# --- 3) 守护进程 ---
$guardOut = Join-Path $OutDir 'MiniMonitorBandGuard.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ "/keyfile:$snk" "/out:$guardOut" $refArgs (Join-Path $dir 'MiniMonitorBandGuard.cs')
if ($LASTEXITCODE -ne 0) { throw "守护进程编译失败，退出码 $LASTEXITCODE" }

foreach ($f in @($dllOut, $hostOut, $guardOut)) {
    "编译完成：{0} {1} 字节" -f (Split-Path $f -Leaf), (Get-Item $f).Length
}