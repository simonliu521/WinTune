using System.Reflection;

[assembly: AssemblyTitle("WinTune 安装程序")]
[assembly: AssemblyDescription("WinTune 单文件安装程序")]
[assembly: AssemblyProduct("WinTune")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyFileVersion("1.7.0.0")]
[assembly: AssemblyVersion("1.7.0.0")]

namespace WinTuneSetup
{
    /// <summary>
    /// 安装程序对外显示的版本。Installer\build.ps1 每次构建前会用 WinTune\WinTune.config
    /// 里的 Version 覆盖这里，避免窗口标题、卸载项、注册表里写死旧版本号。
    /// </summary>
    internal static class BuildInfo
    {
        public const string AppVersion = "1.7.0";
    }
}