WinTune 安装器源码
==================

安装器是单文件、要求管理员权限的 WinForms 程序，不要求用户输入安装路径。
它负责：解压 payload、停止旧进程、按需替换 DeskBand DLL、复制文件、校验关键文件、
注册 COM、检查 WebView2/PawnIO、写启动项和安装信息、创建计划任务和快捷方式、启动守卫。

目录
----
- Setup.cs         安装器主逻辑
- SetupInfo.cs     版本和程序集信息
- Setup.manifest   管理员权限 / DPI 清单
- Uninstall.cs     卸载器主逻辑
- UninstallInfo.cs 卸载器版本信息
- Uninstaller.manifest 卸载器管理员权限清单
- build.ps1        先构建卸载器，再把 payload.zip 编译进单文件安装器
- build-uninstaller.ps1 单独构建 Uninstall.exe

构建
----
1. 先构建 WinTune 主程序，并准备完整运行目录。
2. 把要安装的文件打成 payload.zip，根目录必须包含：
   WinTune.exe
   WinTune.config
   app\index.html
   MiniMonitor\MiniMonitor.exe
   MiniMonitorDeskBand\MiniMonitorDeskBand.dll
   MiniMonitorDeskBand\MiniMonitorDeskBandHost.exe
   MiniMonitorDeskBand\MiniMonitorBandGuard.exe
   Uninstall.exe 由 `.\build-uninstaller.ps1` 生成，`build.ps1` 会自动把它写回 payload。
3. 运行：
   .\build.ps1 -Payload .\payload.zip -Output ..\WinTune-1.5.51-Setup.exe

说明
----
安装完成后，安装器会再次核对上述关键文件；缺失或被截断就从 payload 重拷并报错，
不需要用户另跑修复工具。DeskBand DLL 内容没有变化时不会停止 Explorer。
WinTune 启动后由 `WinTune/src/DeskBandRepair.cs` 继续做运行期自愈。

安装器会写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\WinTune`，
“设置 → 应用”里可以直接卸载。Uninstall.exe 会清理进程、计划任务、开机启动项、
COM 注册、安装目录、快捷方式、缓存日志和卸载注册表项；如果 PawnIO 是安装器装的，
会按 `PawnIOManaged` 标记一并移除，WebView2 是共享运行时，保留不动。

