# 版本记录

## WinTune 1.5.51 / MiniMonitor 1.6.21

发布日期：2026-12-02

### 启动自愈

- 新增 `DeskBandRepair.Ensure()`：WinTune 每次启动检查 `MiniMonitorDeskBand` 目录；DLL、宿主或守卫缺失、被截断时，从 WinTune.exe 内嵌资源恢复，不弹窗、不重启 Explorer。
- DeskBand 启动项统一为 `MiniMonitorBandGuard`；主程序启动时自动改写，并清理旧的 `MiniMonitor` 和 `MiniMonitorDeskBandHost` 启动项，避免旧宿主重新触发系统确认框。
- 守卫未运行时，主程序用 explorer 代启守卫；守卫恢复挂件并拉起宿主。MiniBoot 只负责 PawnIO 和 MiniMonitor 代理，不重复启动。
- 设置页“开机自启”改为只写守卫；点“启动/重启任务栏挂件”也启动守卫，不再直接启动宿主。
- 关闭自启会清理 guard / host / 旧 MiniMonitor 三种启动项并写入 `DeskBandAutoStartDisabled` 标记；启动自愈不会把用户关掉的自启重新打开。
- 自愈日志写入 `%LOCALAPPDATA%\WinTune\deskband-repair.log`，超过 512KB 自动轮转；已有且大小正常的文件不重写，启动项一致时不重复写注册表。

### 安装

- 单文件安装器，`requireAdministrator`，内嵌完整 payload，不要求用户输入安装路径。
- 自动识别已有安装目录，优先沿用 `HKCU\Software\WinTune\InstallPath`，否则使用 `E:\Program Files\WinTune` 或 `C:\Program Files\WinTune`。
- 安装器内嵌静默守卫，安装完成后写入守卫启动项并直接启动守卫。
- 安装完成后核对关键文件，缺失或被截断就从 payload 重拷；DeskBand DLL 内容未变化时不停 Explorer，只有确实要换 DLL 才短暂重启桌面。
- 安装包内置 `Uninstall.exe`，并写入“设置 → 应用”的卸载入口。卸载会清理进程、计划任务、开机启动项、COM 注册、安装目录、快捷方式、缓存日志和卸载注册表项；仅当 `PawnIOManaged` 标记存在时才移除 WinTune 自己装的 PawnIO，WebView2 共享运行时保留。
- 不再提供独立 `修复MiniMonitor启动.exe`。安装器只负责安装，启动自愈由主程序完成，发布包不再带额外修复工具。

### WinTune

- PawnIO 安装与启动拆成独立步骤，通过 UAC 助手提权；安装完成后重新加载温度传感器。
- 新增硬件异常提示、应用图标自愈和资源管理器重启入口。
- 系统优化新增 UAC 桌面提示、任务栏时钟等选项。
- 应用卸载改为 BCU 4.16 单引擎流程，支持单个/批量卸载、进度显示和可选深度清理应用数据与注册表残留。
- 清理页支持按已装软件列出可重建缓存目录，不再触碰账号、聊天记录、下载和文档。
- 修复 WinTune 关闭后影响 MiniMonitor 的问题；右键打开 WinTune 保持免 UAC。

### MiniMonitor

- 版本保持 1.6.21。
- 任务栏状态改为纵向内存仪表，放大状态标签，内存占用使用动态进度条。
- 增加网络上下行、CPU/GPU 占用显示；挂件固定在任务栏时钟左侧，避免点击后被压到窗口后面。
- 保留截图、录屏、温度代理和 PawnIO 依赖提示。

### 说明

- 仓库只提交源码与构建文本，`exe / dll / zip / nupkg` 等构建产物通过 `.gitignore` 排除。
- 发布包中的安装器为本地构建产物，不上传到源码提交中。

## WinTune 1.5.50 / MiniMonitor 1.6.21

发布日期：2026-12-02

- 首次加入独立任务栏 DeskBand、宿主和静默守卫。
- 安装器内嵌守卫。
- 该版本曾附带独立修复器，1.5.51 起取消。
