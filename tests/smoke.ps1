# SPDX-License-Identifier: GPL-3.0-only
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$tokens = $null
$errors = $null
[void][System.Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $root 'install.ps1'), [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) { throw ($errors | Out-String) }

$exe = Join-Path $root 'ShareX.WinKeyPatcher.exe'
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('ShareX patcher test ' + [Guid]::NewGuid())
New-Item -ItemType Directory -Path $fixture | Out-Null
try {
    foreach ($case in @(
        @{ Mode = '--check'; Expected = 11; Message = 'NotFound' },
        @{ Mode = '--patch'; Expected = 1; Message = 'DirectoryNotFoundException' },
        @{ Mode = '--restore'; Expected = 1; Message = 'DirectoryNotFoundException' },
        @{ Mode = '--invalid'; Expected = 2; Message = 'Usage:' }
    )) {
        $log = Join-Path $fixture 'diagnostic log.txt'
        $arguments = @($case.Mode, ('"' + $fixture + '"'), ('"--log=' + $log + '"'))
        $process = Start-Process -FilePath $exe -ArgumentList $arguments -Wait -PassThru
        if ($process.ExitCode -ne $case.Expected) {
            throw "Unexpected exit code for $($case.Mode): $($process.ExitCode)"
        }
        if (-not (Test-Path -LiteralPath $log)) { throw 'Diagnostic log missing' }
        if (-not (Select-String -LiteralPath $log -SimpleMatch $case.Message -Quiet)) {
            throw "Diagnostic log missing expected message: $($case.Message)"
        }
        Remove-Item -LiteralPath $log
    }
} finally {
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
Write-Host 'CLI smoke tests passed.'
