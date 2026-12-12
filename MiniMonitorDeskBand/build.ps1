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

# --- 编译器：优先仓库内 Roslyn，其次 VS 自带 Roslyn，最后给明确提示 ---
$cscCandidates = @(
    (Join-Path $dir 'roslyn\tools\csc.exe'),
    'C:\Program Files\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
)
$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    throw "找不到 Roslyn 编译器。请把 Microsoft.Net.Compilers.Toolset 的 tasks\net472\ 内容放到 $dir\roslyn\tools\ 下（要有 csc.exe）。"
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