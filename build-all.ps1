# WinTune 一键构建：补齐依赖 → 编 MiniMonitor → 编挂件 → 编 WinTune →（可选）打安装包
#
# 用法：
#   .\build-all.ps1                 只构建三个程序
#   .\build-all.ps1 -Package        额外生成 Installer\payload.zip 和 WinTune-<版本>-Setup.exe
#
# 依赖来源：仓库里的 deps\ 目录（第三方二进制没进 NuGet，只能随仓库走）。
# 之前这些 DLL 被 .gitignore 排掉，clone 下来编译直接失败，这个脚本是补这个洞的。

param(
    [switch]$Package,
    [switch]$Clean
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dep  = Join-Path $root 'deps'
$pwshExe = (Get-Process -Id $PID).Path

function Write-Step($t) { ""; "== $t" }

# ---------- 1) 依赖同步：缺什么补什么，不覆盖已有文件 ----------
Write-Step '同步 deps 依赖'

$wtRuntime = Join-Path $root 'WinTune\runtime'
New-Item -ItemType Directory -Force -Path $wtRuntime | Out-Null
$srcRt = Join-Path $dep 'build\WinTune-runtime'
if (Test-Path $srcRt) {
    Get-ChildItem $srcRt -File | ForEach-Object {
        $dst = Join-Path $wtRuntime $_.Name
        if (-not (Test-Path $dst)) { Copy-Item $_.FullName $wtRuntime -Force }
    }
}

$mmDir = Join-Path $root 'MiniMonitor'
$srcMm = Join-Path $dep 'build\MiniMonitor'
if (Test-Path $srcMm) {
    Get-ChildItem $srcMm -File | ForEach-Object {
        $dst = Join-Path $mmDir $_.Name
        if (-not (Test-Path $dst)) { Copy-Item $_.FullName $mmDir -Force }
    }
}

$dbDir = Join-Path $root 'MiniMonitorDeskBand'
$srcDb = Join-Path $dep 'build\MiniMonitorDeskBand'
if (Test-Path $srcDb) {
    Get-ChildItem $srcDb -File | ForEach-Object {
        $dst = Join-Path $dbDir $_.Name
        if (-not (Test-Path $dst)) { Copy-Item $_.FullName $dbDir -Force }
    }
}

$missing = @()
if (-not (Test-Path (Join-Path $wtRuntime 'Microsoft.Web.WebView2.Core.dll'))) { $missing += 'runtime\Microsoft.Web.WebView2.Core.dll' }
if (-not (Test-Path (Join-Path $mmDir 'LibreHardwareMonitorLib.dll'))) { $missing += 'MiniMonitor\LibreHardwareMonitorLib.dll' }
if ($missing.Count -gt 0) { throw ('deps 里缺依赖，无法构建：' + ($missing -join '、')) }
'依赖就位'

if ($Clean) {
    Write-Step '清理旧产物'
    Get-ChildItem $root -Recurse -Include 'WinTune.exe', 'MiniMonitor.exe' -File -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\deps\\' } | Remove-Item -Force
}

# ---------- 2) MiniMonitor ----------
Write-Step '构建 MiniMonitor'
& $pwshExe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'MiniMonitor\build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'MiniMonitor 构建失败' }

# ---------- 3) 桌面挂件（DLL 会被 WinTune 以 /resource 嵌进去，必须先编） ----------
Write-Step '构建 MiniMonitorDeskBand'
& $pwshExe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'MiniMonitorDeskBand\build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'MiniMonitorDeskBand 构建失败' }

# ---------- 4) WinTune 主程序 ----------
Write-Step '构建 WinTune'
& $pwshExe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'WinTune\build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'WinTune 构建失败' }

# ---------- 5) 安装包 ----------
if ($Package) {
    Write-Step '组装 payload'
    & $pwshExe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'Installer\make-payload.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'payload 组装失败' }

    $cfg = Get-Content (Join-Path $root 'WinTune\WinTune.config') -Raw
    $m = [regex]::Match($cfg, '<add key="Version"\s+value="([^"]+)"')
    $ver = if ($m.Success) { $m.Groups[1].Value } else { 'dev' }

    Write-Step "构建安装器（版本 $ver）"
    & $pwshExe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'Installer\build.ps1') `
        -Payload (Join-Path $root 'Installer\payload.zip') `
        -Output (Join-Path $root ("WinTune-{0}-Setup.exe" -f $ver))
    if ($LASTEXITCODE -ne 0) { throw '安装器构建失败' }
}

''
'全部完成：'
Get-ChildItem $root -Recurse -Include 'WinTune.exe', 'MiniMonitor.exe', 'WinTune-*-Setup.exe' -File -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -notmatch '\\deps\\' } |
    ForEach-Object { "  {0}  {1} 字节" -f $_.FullName.Replace("$root\", ''), $_.Length }