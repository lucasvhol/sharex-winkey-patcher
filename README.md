<p align="center">
  <img src="assets/logo.png" width="96" alt="ShareX WinKey Patcher" />
</p>

<h1 align="center">ShareX WinKey Patcher</h1>

<p align="center">
  A lightweight, standalone Windows patcher that enables <strong>ShareX</strong> (v19+ / Avalonia) to natively intercept Windows-reserved key combinations such as <code>Win + Shift + S</code> without running external AutoHotkey scripts or background tools.
</p>

## Why?
Windows reserves system shortcuts like `Win + Shift + S` (Snipping Tool) at the OS shell level, causing Win32 `RegisterHotKey` to fail in ShareX.

This patcher injects a minimal `WH_KEYBOARD_LL` fallback directly into `ShareX.HelpersLib.dll` and hooks `ShareX.dll`'s Hotkey Settings capture mode:
- **Runtime interception:** When `RegisterHotKey` fails for a `Win` hotkey, `WindowsHotkeyHost` registers it via `WH_KEYBOARD_LL`, dispatches it on Avalonia's `Dispatcher.UIThread`, suppresses the Start Menu popup, and swallows the keystroke so Snipping Tool doesn't open.
- **Native UI capture:** Pressing `Win + Shift + S` inside ShareX's **Hotkey settings** window is captured directly in the UI.
- **Update-friendly:** Re-run `ShareX.WinKeyPatcher.exe` anytime after ShareX updates. Original `.bak` backups are created automatically and can be restored in one click.

## Quick Install (PowerShell)
Run in PowerShell (automatically downloads the latest release, prompts for UAC if needed, closes ShareX, patches, and relaunches it):
```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/lucasvhol/sharex-winkey-patcher/main/install.ps1)))
```

To restore original files or open the GUI via PowerShell:
```powershell
# Restore original ShareX files
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/lucasvhol/sharex-winkey-patcher/main/install.ps1))) -Restore

# Launch the GUI
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/lucasvhol/sharex-winkey-patcher/main/install.ps1))) -Gui
```

The installer waits for the executable to exit, uses a unique temporary download directory, and preserves diagnostic logs when supported by the release. For a custom installation, pass `-ShareXPath 'D:\Apps\ShareX'` to the script block. Pass `-Check` to inspect without modifying ShareX, or `-Sha256` with a trusted release hash to verify the download before launch. Check mode also requires elevation because the executable manifest requires it. The GUI invocation waits until the window closes.

The updated executable prepares both assemblies before changing either and rolls back completed replacements on ordinary write failures. Backups are tied to the original assembly identity and module ID; outdated backups are refused. This is not a crash-atomic multi-file transaction: after power loss or forced termination, inspect the installation before retrying.

CLI exit codes: 0 success/patched, 1 operation failed, 2 invalid arguments, 10 original, 11 missing/unreadable, 12 partially patched. Older releases use 10 for all non-patched statuses. Persistent CLI logs and the new status codes require a release built from the updated source.

## Usage (GUI)
1. Download **`ShareX.WinKeyPatcher.exe`** from [Releases](https://github.com/lucasvhol/sharex-winkey-patcher/releases).
2. Run `ShareX.WinKeyPatcher.exe` (prompts for Administrator rights to modify `C:\Program Files\ShareX`).
3. Click **Apply Patch** (or **Close ShareX & Patch** if ShareX is running).
4. Open ShareX **Hotkey settings** and bind `Win + Shift + S` (or any other `Win + ...` combination).

### CLI / Automation
For scripting or post-update automation:
```powershell
ShareX.WinKeyPatcher.exe --patch --close
ShareX.WinKeyPatcher.exe --restore --close
ShareX.WinKeyPatcher.exe --check
```

## Building from Source
Requires Windows `.NET Framework 4.x` (`csc.exe`, built into Windows 10/11) and `Mono.Cecil.dll` (`lib/Mono.Cecil.dll`):
```powershell
.\build.ps1
```
