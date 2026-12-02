# 版本记录

## WinTune 1.5.50 / MiniMonitor 1.6.21

发布日期：2026-12-02

### WinTune

- PawnIO 安装与启动拆成独立步骤，通过 UAC 助手提权；安装完成后重新加载温度传感器。
- 新增硬件异常提示、应用图标自愈和资源管理器重启入口。
- 系统优化新增 UAC 桌面提示、任务栏时钟等选项。
- 应用卸载改为 BCU 4.16 单引擎流程，支持单个/批量卸载、进度显示和可选深度清理应用数据与注册表残留。
- 清理页支持按已装软件列出可重建缓存目录，不再触碰账号、聊天记录、下载和文档。
- 修复 WinTune 关闭后影响 MiniMonitor 的问题；右键打开 WinTune 保持免 UAC。

### MiniMonitor

- 版本更新到 1.6.21。
- 任务栏状态改为纵向内存仪表，放大状态标签，内存占用使用动态进度条。
- 增加网络上下行、CPU/GPU 占用显示；挂件固定在任务栏时钟左侧，避免点击后被压到窗口后面。
- 保留截图、录屏、温度代理和 PawnIO 依赖提示。

### 任务栏 DeskBand

- 新增独立的 `MiniMonitorDeskBand` COM 组件，任务栏挂件不依赖 MiniMonitor 主窗口。
- `MiniMonitorDeskBandHost.exe` 只负责挂件生命周期和重绘，不再在开机阶段调用 `ShowDeskBand`，避免弹出 Windows 原生确认框。
- 新增 `MiniMonitorBandGuard.exe` 静默守卫：登录后等待 Explorer，调用 `ITrayDeskBand.ShowDeskBand` 恢复挂件；如果系统仍弹出「是否要在任务栏上显示 MiniMonitor 工具栏？」确认框，守卫会在后台隐藏并点击「是」，然后拉起宿主。
- 开机启动项只保留 `MiniMonitorBandGuard`，由守卫负责恢复挂件并启动宿主。

### 安装与修复

- 单文件安装器，`requireAdministrator`，内嵌完整 payload，不要求用户输入安装路径。
- 自动识别已有安装目录，优先沿用 `HKCU\Software\WinTune\InstallPath`，否则使用 `E:\Program Files\WinTune` 或 `C:\Program Files\WinTune`。
- 安装器已内嵌静默守卫，安装完成后写入守卫启动项并直接启动守卫。
- 提供独立修复器 `修复MiniMonitor启动.exe`，用于旧版升级后挂件缺失、启动项仍指向旧宿主的情况；会停止旧宿主和守卫、替换文件、把启动项改为只保留守卫，然后启动守卫。

### 说明

- 仓库只提交源码与构建文本，`exe / dll / zip / nupkg` 等构建产物通过 `.gitignore` 排除。
- 发布包中的安装器和修复器为本地构建产物，不上传到源码提交中。
