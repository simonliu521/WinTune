# deps —— 仓库自带的依赖包

这些二进制以前被 `.gitignore` 排在外面，结果 `git clone` 之后既编不出程序、也打不出安装包。
现在统一收在这里，`build-all.ps1` 会自动把它们补进各工程目录（只补缺失，不覆盖本地改动）。

## 目录

```
deps/
  build/
    WinTune-runtime/       WebView2 托管库 + 原生 loader + 传感器依赖（WinTune\runtime 用）
    MiniMonitor/           LibreHardwareMonitor 及其托管依赖、PawnIO_setup.exe（编译与运行都要）
    MiniMonitorDeskBand/   挂件三件套的参考产物（用于对比自编译结果）
  payload/
    BCU/                   Bulk Crap Uninstaller（卸载引擎，安装目录必须带）
    WebView2/              WebView2 运行时安装器
    assets/                图标等静态资源
    使用说明.txt            随安装目录分发的说明文档
```

## 来源与版本

| 组件 | 来源 | 说明 |
| --- | --- | --- |
| Microsoft.Web.WebView2.Core / .WinForms / WebView2Loader | WebView2 SDK | 托管库 5.x，原生 loader x64 |
| LibreHardwareMonitorLib | LibreHardwareMonitor（MPL-2.0） | 传感器读取，随 MiniMonitor 分发 |
| PawnIOLib / PawnIO_setup.exe | PawnIO | 内核态传感器驱动与安装器，缺它就读不到 CPU 温度 |
| HidSharp / System.Buffers / System.Memory / System.Runtime.CompilerServices.Unsafe / RAMSPDToolkit / DiskInfoToolkit / BlackSharp.Core | 各自 NuGet 包 | LibreHardwareMonitor 的托管依赖 |
| BCU | Bulk Crap Uninstaller（Apache-2.0） | 独立的卸载引擎，以子进程方式调用 |

## 注意

- **不要再把 `deps/` 加回 `.gitignore`**，否则 clone 即不可构建。
- `MiniMonitorDeskBand/roslyn/`（Roslyn 编译器）**故意不进仓库**：它有 18MB，属于构建工具而不是运行依赖。
  拿到新机器后把 `Microsoft.Net.Compilers.Toolset` 的 `tasks\net472\` 解压到
  `MiniMonitorDeskBand\roslyn\tools\`（目录里要有 `csc.exe`）即可，`build.ps1` 会自动找到它。
- 参考产物与自编译产物字节数会有差异（版本资源、图标不同），判断是否可用请看功能行为，不要只比哈希。