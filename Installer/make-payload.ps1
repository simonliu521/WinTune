# 组装 payload.zip：把构建产物和 deps\payload 里的整块资产打成一个安装载荷
# 产物：Installer\payload.zip（根目录布局见 Installer\README.txt）
#
# 为什么要这一步：Installer\build.ps1 只负责把 payload.zip 编进单文件安装器，
# 之前 payload.zip 是手工拼的、不在仓库里，所以 clone 下来根本打不出安装包。
# 现在改成脚本生成，谁都能一条命令复现。

param(
    [string]$Output = (Join-Path $PSScriptRoot 'payload.zip')
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$dep  = Join-Path $root 'deps'

function Copy-Dir([string]$from, [string]$to) {
    if (Test-Path $from) { Copy-Item (Join-Path $from '*') $to -Recurse -Force }
}

$stage = Join-Path ([IO.Path]::GetTempPath()) ('wintune-payload-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $stage | Out-Null

try {
    # 1) 主程序
    $wt = Join-Path $root 'WinTune'
    foreach ($f in @('WinTune.exe', 'WinTune.config')) {
        $p = Join-Path $wt $f
        if (-not (Test-Path $p)) { throw "缺少 $p，先构建 WinTune" }
        Copy-Item $p $stage -Force
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $stage 'app') | Out-Null
    Copy-Item (Join-Path $wt 'app\index.html') (Join-Path $stage 'app') -Force
    # 界面用到的位图素材（1.6.0 起有 app\assets：噪点纹理等）
    $assets = Join-Path $wt 'app\assets'
    if (Test-Path $assets) {
        New-Item -ItemType Directory -Force -Path (Join-Path $stage 'app\assets') | Out-Null
        Copy-Item (Join-Path $assets '*') (Join-Path $stage 'app\assets') -Force -Recurse
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $stage 'runtime') | Out-Null
    Copy-Dir (Join-Path $wt 'runtime') (Join-Path $stage 'runtime')

    # 2) MiniMonitor（exe + 配置 + 全部依赖）
    New-Item -ItemType Directory -Force -Path (Join-Path $stage 'MiniMonitor') | Out-Null
    $mm = Join-Path $root 'MiniMonitor'
    if (-not (Test-Path (Join-Path $mm 'MiniMonitor.exe'))) { throw '缺少 MiniMonitor.exe，先构建 MiniMonitor' }
    Copy-Dir $mm (Join-Path $stage 'MiniMonitor')
    foreach ($junk in @('*.cs', '*.ps1', '*.snk', 'build.*')) {
        Get-ChildItem (Join-Path $stage 'MiniMonitor') -Filter $junk -File -ErrorAction SilentlyContinue | Remove-Item -Force
    }
    Get-ChildItem (Join-Path $stage 'MiniMonitor') -Filter '*.bak*' -File -ErrorAction SilentlyContinue | Remove-Item -Force

    # 3) 桌面挂件三件套
    New-Item -ItemType Directory -Force -Path (Join-Path $stage 'MiniMonitorDeskBand') | Out-Null
    foreach ($f in @('MiniMonitorDeskBand.dll', 'MiniMonitorDeskBandHost.exe', 'MiniMonitorBandGuard.exe')) {
        $p = Join-Path $root (Join-Path 'MiniMonitorDeskBand' $f)
        if (-not (Test-Path $p)) { throw "缺少 $p，先构建 MiniMonitorDeskBand" }
        Copy-Item $p (Join-Path $stage 'MiniMonitorDeskBand') -Force
    }

    # 4) 整块资产：BCU / WebView2 / assets / 使用说明
    Copy-Dir (Join-Path $dep 'payload') $stage

    # 5) 打包（先删旧包，避免上一版残留条目）
    if (Test-Path $Output) { Remove-Item $Output -Force }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $Output -CompressionLevel Optimal

    "payload 完成：{0}（{1} MB，源文件 {2} 个）" -f $Output, [math]::Round((Get-Item $Output).Length / 1MB, 1), (Get-ChildItem $stage -Recurse -File).Count
}
finally {
    Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
}