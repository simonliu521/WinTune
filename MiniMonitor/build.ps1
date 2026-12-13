# MiniMonitor 一键重编译（csc.exe，输出 MiniMonitor.exe 到本目录）
# 用法：先结束正在跑的 MiniMonitor，再在本目录执行 .\build.ps1

$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

# 要覆盖 exe 就得先结束它；记下原来在不在跑，编完原样拉回来。
# 1.5.54 之前这里只杀不管：构建一次，任务栏监控就静默消失（守护进程只管挂件，不管 MiniMonitor 本体）。
$wasRunning = @(Get-Process MiniMonitor -ErrorAction SilentlyContinue).Count -gt 0
Get-Process MiniMonitor -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

$src = @('MiniMonitor.cs', 'Shot.cs', 'ShotUi.cs', 'Snip.cs', 'LhmTemp.cs', 'TempBus.cs') |
       ForEach-Object { Join-Path $dir $_ } |
       Where-Object { Test-Path $_ }
foreach ($s in $src) { if (-not (Test-Path $s)) { throw "缺少源文件：$s" } }

$refs = @(
  'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Xml.dll',
  (Join-Path $dir 'LibreHardwareMonitorLib.dll'),
  (Join-Path $dir 'System.Buffers.dll'),
  (Join-Path $dir 'System.Memory.dll'),
  (Join-Path $dir 'System.Runtime.CompilerServices.Unsafe.dll')
) | ForEach-Object { '/r:' + $_ }

$out = Join-Path $dir 'MiniMonitor.exe'
$ico = Join-Path $dir 'assets\MiniMonitor.ico'
$icoArg = @()
if (Test-Path $ico) { $icoArg += ('/win32icon:' + $ico) }
& $csc /nologo /target:winexe /platform:x64 /optimize+ "/out:$out" $icoArg $refs $src
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

# 配置文件名固定为 MiniMonitor.config（和程序放在一起，永远不再叫 MiniMonitor.exe.config）
# 只存本程序自己的 appSettings；CLR 的版本重定向由 MiniMonitor.cs 里的 AssemblyResolve 完成。
$ver = ([regex]::Match((Get-Content (Join-Path $dir 'MiniMonitor.cs') -Encoding UTF8 -Raw),
        'AppVersion\s*=\s*"([^"]+)"')).Groups[1].Value
if ($ver.Length -eq 0) { throw '没在 MiniMonitor.cs 里找到 AppVersion' }

$build = (Get-Item $out).LastWriteTime.ToString('yyyy-MM-dd')
$cfg = Join-Path $dir 'MiniMonitor.config'
$text = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <appSettings>
    <add key="Version" value="$ver" />
    <add key="Build" value="$build" />
  </appSettings>
</configuration>
"@
# 版本没变就不重写：以前每次构建都把 Build 刷成当天日期，工作区永远脏一条，
# 而且拷文件时会让人以为配置真变了。只有版本变化才落盘。
$oldVer = ''
if (Test-Path $cfg) {
    $oldVer = ([regex]::Match((Get-Content $cfg -Raw -Encoding UTF8),
        'key="Version" value="([^"]+)"')).Groups[1].Value
}
if ($oldVer -ne $ver) {
    [IO.File]::WriteAllText($cfg, $text, (New-Object System.Text.UTF8Encoding($false)))
}

# 旧命名不再生成，顺手清掉历史遗留
$oldClr = Join-Path $dir 'MiniMonitor.exe.config'
if (Test-Path $oldClr) { Remove-Item -LiteralPath $oldClr -Force }

$len = (Get-Item $out).Length
"编译完成：MiniMonitor.exe {0} 字节，版本 {1}（写进 MiniMonitor.config 的 appSettings）" -f $len, $ver

# 构建前它在跑就拉回来，用的是这次编出来的新 exe，用户感知只是任务栏闪一下。
# 刚被杀掉的进程有个退出延迟，单例互斥量还没释放时立刻拉起会自己退掉，所以带重试并确认存活。
if ($wasRunning) {
    $back = $false
    for ($i = 1; $i -le 3 -and -not $back; $i++) {
        Start-Sleep -Milliseconds 700
        try { Start-Process -FilePath $out -WorkingDirectory $dir | Out-Null } catch { }
        Start-Sleep -Milliseconds 1500
        if (@(Get-Process MiniMonitor -ErrorAction SilentlyContinue).Count -gt 0) { $back = $true }
    }
    if ($back) {
        "已重新启动 MiniMonitor（PID {0}）" -f (Get-Process MiniMonitor | Select-Object -First 1).Id
    } else {
        "⚠ 重新启动 MiniMonitor 失败：请手动启动一次 $out"
    }
}
