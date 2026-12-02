param(
    [string]$Payload = (Join-Path $PSScriptRoot "payload.zip"),
    [string]$Output = (Join-Path $PSScriptRoot "..\WinTune-Setup.exe")
)

$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

if (-not (Test-Path -LiteralPath $csc)) { throw "找不到 $csc" }
if (-not (Test-Path -LiteralPath $Payload)) { throw "找不到 payload：$Payload" }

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
