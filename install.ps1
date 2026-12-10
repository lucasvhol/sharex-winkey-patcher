# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [switch]$Restore,
    [switch]$Check,
    [switch]$Gui,
    [string]$ShareXPath,
    [ValidatePattern('^[a-fA-F0-9]{64}$')]
    [string]$Sha256
)

$ErrorActionPreference = "Stop"
if (@(@($Restore, $Check, $Gui) | Where-Object { $_ }).Count -gt 1) {
    throw "Specify only one of -Restore, -Check or -Gui."
}
if ($Gui -and $ShareXPath) { throw "Select the installation directory in the GUI." }

if ($PSVersionTable.PSEdition -eq "Desktop") {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
}

$releaseUrl = "https://github.com/lucasvhol/sharex-winkey-patcher/releases/latest/download/ShareX.WinKeyPatcher.exe"
$runId = [Guid]::NewGuid().ToString("N")
$tempDir = Join-Path ([IO.Path]::GetTempPath()) "ShareX.WinKeyPatcher-$runId"
$tempExe = Join-Path $tempDir "ShareX.WinKeyPatcher.exe"
$logPath = Join-Path ([IO.Path]::GetTempPath()) "ShareX.WinKeyPatcher-$runId.log"
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if ($ShareXPath) {
    $ShareXPath = (Resolve-Path -LiteralPath $ShareXPath).ProviderPath
    if (-not (Test-Path -LiteralPath $ShareXPath -PathType Container)) {
        throw "ShareXPath must be an existing installation directory."
    }
    # Trim trailing separators for Windows command-line quoting.
    $ShareXPath = $ShareXPath.TrimEnd('\')
    if ($ShareXPath -match '^[A-Za-z]:$') { $ShareXPath += '\.' }
}

try {
    New-Item -ItemType Directory -Path $tempDir | Out-Null
    Write-Host "Downloading ShareX.WinKeyPatcher.exe..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $releaseUrl -OutFile $tempExe -UseBasicParsing -TimeoutSec 120
    if ($Sha256 -and (Get-FileHash -LiteralPath $tempExe -Algorithm SHA256).Hash -ne $Sha256) {
        throw "Release checksum mismatch. The executable was not launched."
    }

    $startArgs = @{
        FilePath = $tempExe
        Wait = $true
        PassThru = $true
        ErrorAction = "Stop"
    }
    if (-not $isAdmin) {
        Write-Host "Requesting Administrator privileges..." -ForegroundColor Yellow
        $startArgs.Verb = "RunAs"
    }

    if ($Gui) {
        $process = Start-Process @startArgs
        if ($process.ExitCode -ne 0) { throw "GUI exited with code $($process.ExitCode)." }
        return
    }

    $modeArg = if ($Check) { "--check" } elseif ($Restore) { "--restore" } else { "--patch" }
    $arguments = @($modeArg)
    if (-not $Check) { $arguments += "--close" }
    $arguments += ('"--log=' + $logPath + '"')
    if ($ShareXPath) { $arguments += ('"' + $ShareXPath + '"') }
    $startArgs.ArgumentList = $arguments

    $runningExe = $null
    if (-not $Check) {
        foreach ($candidate in @(Get-Process -Name ShareX -ErrorAction SilentlyContinue)) {
            try {
                $path = $candidate.MainModule.FileName
                if ($path -and (-not $ShareXPath -or (Split-Path -Parent $path) -eq $ShareXPath)) {
                    $runningExe = $path
                    break
                }
            } catch { Write-Verbose "Could not inspect ShareX process: $_" }
        }
    }

    $process = Start-Process @startArgs
    $exitCode = $process.ExitCode

    if (Test-Path -LiteralPath $logPath) {
        Get-Content -LiteralPath $logPath | ForEach-Object { Write-Host $_ }
        Write-Host "Diagnostic log: $logPath"
    }
    if ($Check -and $exitCode -eq 10) {
        Write-Host "ShareX is not fully patched (legacy releases also use this code for missing installations)." -ForegroundColor Yellow
        return
    }
    if ($exitCode -ne 0) {
        throw "ShareX.WinKeyPatcher exited with code $exitCode. See the output above and diagnostic log if present."
    }

    if ($Check) {
        Write-Host "ShareX is patched." -ForegroundColor Green
        return
    }

    if ($runningExe -and (Test-Path -LiteralPath $runningExe)) {
        $stillRunning = @(Get-Process -Name ShareX -ErrorAction SilentlyContinue)
        if ($stillRunning.Count -eq 0) {
            Write-Host "Relaunching ShareX..." -ForegroundColor Cyan
            if ($isAdmin) {
                # Use the interactive shell to avoid starting ShareX elevated.
                Start-Process -FilePath explorer.exe -ArgumentList ('"' + $runningExe + '"')
            } else {
                Start-Process -FilePath $runningExe -ArgumentList "-silent"
            }
        }
    }
    Write-Host $(if ($Restore) { "ShareX restored to original." } else { "ShareX patched! You can now bind Win + Shift + S in Hotkey Settings." }) -ForegroundColor Green
} catch {
    throw "ShareX WinKey Patcher failed: $($_.Exception.Message) (diagnostic log, if created: $logPath)"
} finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
