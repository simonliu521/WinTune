$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $csc)) { throw "找不到 $csc" }

$out = Join-Path $PSScriptRoot "Uninstall.exe"
& $csc /nologo /target:winexe /optimize+ /platform:x64 `
    ("/win32manifest:" + (Join-Path $PSScriptRoot "Uninstaller.manifest")) `
    ("/out:" + $out) `
    (Join-Path $PSScriptRoot "Uninstall.cs") `
    (Join-Path $PSScriptRoot "UninstallInfo.cs")
if ($LASTEXITCODE -ne 0) { throw "卸载器编译失败，退出码 $LASTEXITCODE" }

$hash = (Get-FileHash -LiteralPath $out -Algorithm SHA256).Hash
"卸载器：$out"
"大小：$((Get-Item -LiteralPath $out).Length) 字节"
"SHA256：$hash"
