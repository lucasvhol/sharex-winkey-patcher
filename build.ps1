# SPDX-License-Identifier: GPL-3.0-only
$ErrorActionPreference = "Stop"
Push-Location $PSScriptRoot
try {
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }

& $csc /nologo /optimize+ /target:winexe `
  /out:"ShareX.WinKeyPatcher.exe" `
  /win32icon:ShareX_Icon.ico `
  /win32manifest:app.manifest `
  /resource:lib\Mono.Cecil.dll,Mono.Cecil.dll `
  /resource:ShareX_Icon.ico,ShareX_Icon.ico `
  /resource:LICENSE,LICENSE `
  /resource:THIRD-PARTY-NOTICES.md,THIRD-PARTY-NOTICES.md `
  /reference:System.Core.dll `
  /reference:System.Drawing.dll `
  /reference:System.Windows.Forms.dll `
  /reference:lib\Mono.Cecil.dll `
  Program.cs PatcherCore.cs MainForm.cs

if ($LASTEXITCODE -ne 0) { throw "C# compiler exited with code $LASTEXITCODE." }
Write-Host "Built ShareX.WinKeyPatcher.exe"
}

finally { Pop-Location }
