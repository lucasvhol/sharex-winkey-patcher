param(
    [switch]$Restore,
    [switch]$Check,
    [switch]$Gui
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$releaseUrl = "https://github.com/lucasvhol/sharex-winkey-patcher/releases/latest/download/ShareX.WinKeyPatcher.exe"
$tempExe = Join-Path $env:TEMP "ShareX.WinKeyPatcher.exe"

Write-Host "Downloading ShareX.WinKeyPatcher.exe..." -ForegroundColor Cyan
Invoke-WebRequest -Uri $releaseUrl -OutFile $tempExe -UseBasicParsing

if ($Gui) {
    Start-Process -FilePath $tempExe -Verb RunAs
    return
}

if ($Check) {
    & $tempExe --check
    Remove-Item $tempExe -Force -ErrorAction SilentlyContinue
    return
}

$shareXRunning = $null -ne (Get-Process -Name "ShareX" -ErrorAction SilentlyContinue)
$shareXExe = $null
if ($shareXRunning) {
    try {
        $shareXExe = (Get-Process -Name "ShareX" | Select-Object -First 1).MainModule.FileName
    } catch { }
}

$modeArg = if ($Restore) { "--restore" } else { "--patch" }
$argList = "$modeArg --close"

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($isAdmin) {
    & $tempExe $modeArg --close
    $exitCode = $LASTEXITCODE
} else {
    Write-Host "Requesting Administrator privileges to modify ShareX..." -ForegroundColor Yellow
    $proc = Start-Process -FilePath $tempExe -ArgumentList $argList -Verb RunAs -Wait -PassThru
    $exitCode = $proc.ExitCode
}

Remove-Item $tempExe -Force -ErrorAction SilentlyContinue

if ($exitCode -ne 0) {
    throw "ShareX.WinKeyPatcher exited with code $exitCode."
}

if ($shareXRunning -and $shareXExe -and (Test-Path $shareXExe)) {
    Write-Host "Relaunching ShareX..." -ForegroundColor Cyan
    Start-Process -FilePath $shareXExe -ArgumentList "-silent"
}

Write-Host $(if ($Restore) { "ShareX restored to original." } else { "ShareX patched! You can now bind Win + Shift + S in Hotkey Settings." }) -ForegroundColor Green
