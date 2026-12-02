param(
    [string]$Payload = (Join-Path $PSScriptRoot "payload.zip"),
    [string]$Output = (Join-Path $PSScriptRoot "..\WinTune-Setup.exe")
)

$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

# 先构建卸载器，安装包根目录必须带 Uninstall.exe。
& (Join-Path $PSScriptRoot "build-uninstaller.ps1")

if (-not (Test-Path -LiteralPath $csc)) { throw "找不到 $csc" }
if (-not (Test-Path -LiteralPath $Payload)) { throw "找不到 payload：$Payload" }

# 每次构建都把最新的 Uninstall.exe 写回 payload，避免安装包里的卸载器过期。
Add-Type -AssemblyName System.IO.Compression.FileSystem
$uninstaller = Join-Path $PSScriptRoot "Uninstall.exe"
$zip = [IO.Compression.ZipFile]::Open($Payload, [IO.Compression.ZipArchiveMode]::Update)
$entry = $zip.GetEntry("Uninstall.exe")
if ($entry) { $entry.Delete() }
[IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
    $zip, $uninstaller, "Uninstall.exe", [IO.Compression.CompressionLevel]::Optimal) | Out-Null
$zip.Dispose()

$setupInfo = Get-Content -LiteralPath (Join-Path $PSScriptRoot "SetupInfo.cs") -Raw
$m = [regex]::Match($setupInfo, 'AssemblyFileVersion\("([^"]+)"\)')
if (-not $m.Success) { throw "SetupInfo.cs 里没有 AssemblyFileVersion" }
$version = $m.Groups[1].Value

& $csc /nologo /target:winexe /optimize+ `
    ("/win32manifest:" + (Join-Path $PSScriptRoot "Setup.manifest")) `
    ("/out:" + $Output) `
    ("/resource:" + $Payload + ",payload.zip") `
    ("/r:" + (Join-Path $fw "System.IO.Compression.dll")) `
    ("/r:" + (Join-Path $fw "System.IO.Compression.FileSystem.dll")) `
    ("/r:" + (Join-Path $fw "System.Windows.Forms.dll")) `
    ("/r:" + (Join-Path $fw "System.Drawing.dll")) `
    (Join-Path $PSScriptRoot "Setup.cs") `
    (Join-Path $PSScriptRoot "SetupInfo.cs")
if ($LASTEXITCODE -ne 0) { throw "安装器编译失败，退出码 $LASTEXITCODE" }

$hash = (Get-FileHash -LiteralPath $Output -Algorithm SHA256).Hash
$size = (Get-Item -LiteralPath $Output).Length
[IO.File]::WriteAllText($Output + ".sha256", $hash + "  " + [IO.Path]::GetFileName($Output) + "`r`n", (New-Object Text.UTF8Encoding($false)))
"安装器：$Output"
"版本：$version"
"大小：$size 字节"
"SHA256：$hash"
