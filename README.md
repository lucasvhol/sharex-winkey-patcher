<div align="center">
  <img src="assets/logo.png" alt="ShareX WinKey Patcher logo" width="112" />

  <h1>ShareX WinKey Patcher</h1>

  <p><strong>Native Windows-key shortcuts for ShareX.</strong></p>
  <p>Use <kbd>Win</kbd> + <kbd>Shift</kbd> + <kbd>S</kbd> and other supported Windows-reserved hotkeys without AutoHotkey or additional background utilities.</p>

  <p>
    <a href="https://github.com/lucasvhol/sharex-winkey-patcher/releases"><img src="https://img.shields.io/github/v/release/lucasvhol/sharex-winkey-patcher?style=flat-square&label=version" alt="Latest release version" /></a>
    <a href="https://github.com/lucasvhol/sharex-winkey-patcher/actions/workflows/windows-validation.yml"><img src="https://img.shields.io/github/actions/workflow/status/lucasvhol/sharex-winkey-patcher/windows-validation.yml?branch=main&style=flat-square&label=build" alt="Windows validation" /></a>
    <img src="https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-0078D4?style=flat-square" alt="Windows 10 and 11" />
    <img src="https://img.shields.io/badge/ShareX-v19%2B%20%2F%20Avalonia-6478BE?style=flat-square" alt="ShareX v19+ Avalonia target" />
    <img src="https://img.shields.io/badge/language-C%23-512BD4?style=flat-square" alt="C sharp" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0--only-blue?style=flat-square" alt="GPL-3.0-only" /></a>
  </p>

  <p>
    <a href="#features">Features</a> ·
    <a href="#usage">Usage</a> ·
    <a href="#compatibility">Compatibility</a> ·
    <a href="#building-from-source">Build from source</a> ·
    <a href="#license">License</a>
  </p>
</div>

## Overview

Windows reserves certain global keyboard shortcuts at the operating-system level, preventing ShareX from registering combinations such as <kbd>Win</kbd> + <kbd>Shift</kbd> + <kbd>S</kbd> through the standard Win32 hotkey API.

ShareX WinKey Patcher modifies the relevant managed assemblies to provide a native low-level keyboard hook fallback. Supported shortcuts can then be configured directly in ShareX's **Hotkey settings**, without a separate hotkey manager.

## Features

- **Native hotkey interception** — handles supported Windows-key combinations when standard registration fails.
- **Integrated shortcut capture** — assign shortcuts directly in ShareX's settings.
- **Standalone operation** — no external scripts or companion processes required at runtime.
- **Reversible modifications** — preserves original assemblies for restoration.
- **Update-friendly** — reapply the patch after compatible ShareX updates.
- **Flexible interfaces** — graphical interface, PowerShell installer and CLI automation.
- **Recovery and diagnostics** — version-aware backups, diagnostic logs and rollback on ordinary replacement failures in the updated executable.

## Compatibility

| Component | Requirement |
| --- | --- |
| Operating system | Windows 10 or Windows 11 |
| ShareX | v19+ / Avalonia builds with compatible internal assembly structures |
| Runtime | .NET Framework 4.x |
| PowerShell | Windows PowerShell 5.1 or PowerShell 7 |
| Permissions | Administrator privileges |

> [!NOTE]
> Compatibility depends on ShareX's internal assembly structure. The v19+ designation is the target, not a guarantee that every future version will work. The installer uses the latest published executable; newer source-only features require a corresponding release.

## Usage

### PowerShell

Run the following command directly in PowerShell to apply the patch without cloning the repository:

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/lucasvhol/sharex-winkey-patcher/main/install.ps1)))
```

<details>
<summary><strong>Remote check, restore and GUI commands</strong></summary>

```powershell
$patcher = [scriptblock]::Create((irm https://raw.githubusercontent.com/lucasvhol/sharex-winkey-patcher/main/install.ps1))

& $patcher -Check
& $patcher -Restore
& $patcher -Gui
```

</details>

Alternatively, from the repository directory, run:

```powershell
# Apply the patch
.\install.ps1

# Inspect patch status
.\install.ps1 -Check

# Restore the original assemblies
.\install.ps1 -Restore

# Open the graphical interface
.\install.ps1 -Gui
```

The [installer](install.ps1) uses the latest published executable, requests administrator privileges, waits for completion and attempts to relaunch ShareX after a successful patch or restore if it was previously running and its path was detected.

<details>
<summary><strong>Additional PowerShell options</strong></summary>

| Parameter | Description |
| --- | --- |
| `-ShareXPath <path>` | Specify a custom installation directory for CLI operations. |
| `-Sha256 <hash>` | Verify the executable against a trusted SHA-256 hash before launch. |

```powershell
.\install.ps1 -ShareXPath 'D:\Apps\ShareX'
```

The `-Check`, `-Restore` and `-Gui` modes are mutually exclusive. The executable manifest requires elevation even for check mode. GUI mode waits until the window closes.

</details>

### Graphical interface

1. Run `ShareX.WinKeyPatcher.exe` and approve the administrator prompt.
2. Select the ShareX installation directory if automatic detection fails.
3. Click **Apply Patch** (or **Close ShareX & Patch** if ShareX is running).
4. Open ShareX's **Hotkey settings** and assign your desired shortcut.

### Command-line interface

Use an elevated PowerShell session. Because the patcher is a Windows GUI executable, use `Start-Process -Wait -PassThru` to retrieve reliable exit codes.

```powershell
# Apply
Start-Process .\ShareX.WinKeyPatcher.exe -ArgumentList '--patch', '--close' -Wait -PassThru

# Check
Start-Process .\ShareX.WinKeyPatcher.exe -ArgumentList '--check' -Wait -PassThru

# Restore
Start-Process .\ShareX.WinKeyPatcher.exe -ArgumentList '--restore', '--close' -Wait -PassThru
```

<details>
<summary><strong>CLI reference</strong></summary>

| Option | Description |
| --- | --- |
| `--patch` | Apply the patch. |
| `--restore` | Restore original assemblies. |
| `--check` | Inspect patch status. |
| `--close` | Close ShareX before modifying assemblies. |
| `directory` | Optional installation directory argument. |
| `--log=path` | Write diagnostics to a file. |

| Exit code | Meaning |
| --- | --- |
| 0 | Success, or patched in check mode. |
| 1 | Operation failed. |
| 2 | Invalid arguments. |
| 10 | Original, unpatched installation. |
| 11 | Missing or unreadable installation. |
| 12 | Partially patched installation. |

Earlier releases use exit code 10 for all non-patched check statuses. Revised exit codes and file logging require the updated executable.

</details>

## How it works

The patcher uses [Mono.Cecil](https://github.com/jbevain/cecil) to rewrite two managed assemblies in the local ShareX installation.

| Assembly | Modification |
| --- | --- |
| `ShareX.HelpersLib.dll` | Injects a `WH_KEYBOARD_LL` fallback when Win32 `RegisterHotKey` fails for a Windows-key shortcut. |
| `ShareX.dll` | Integrates low-level capture with Avalonia's Hotkey settings interface. |

The runtime hook intercepts matching keystrokes, suppresses the corresponding shell behavior and dispatches the hotkey through Avalonia's `Dispatcher.UIThread`.

The updated patcher prepares and verifies both assemblies before replacing either, preserves matching originals using assembly identity and module ID (MVID), and attempts rollback if a replacement fails. Multi-file replacement is not crash-atomic.

## Updates and recovery

After a ShareX update, inspect the installation and reapply the patch if compatible. To undo the modifications, use **Restore** in the GUI or the equivalent PowerShell/CLI command.

| Issue | Recommended action |
| --- | --- |
| Installation not found | Specify the installation directory manually. |
| Hotkey stops working after an update | Check patch status and reapply if compatible. |
| Backup mismatch | Do not force restoration; reinstall ShareX if matching originals are unavailable. |
| PowerShell or patch error | Inspect the error output and diagnostic log, if created. |
| Partially patched installation | Inspect the status and restore matching originals before retrying. |

Report reproducible problems through [GitHub Issues](https://github.com/lucasvhol/sharex-winkey-patcher/issues), including the Windows version, ShareX version, patcher version and relevant error output.

## Building from source

Requires Windows, PowerShell, the .NET Framework 4.x C# compiler (`csc.exe`) and the bundled `lib/Mono.Cecil.dll`.

```powershell
git clone https://github.com/lucasvhol/sharex-winkey-patcher.git
cd sharex-winkey-patcher
.\build.ps1
.\tests\smoke.ps1
```

The build produces `ShareX.WinKeyPatcher.exe` in the repository root. The [Windows validation workflow](https://github.com/lucasvhol/sharex-winkey-patcher/actions/workflows/windows-validation.yml) builds and runs CLI smoke tests under Windows PowerShell 5.1 and PowerShell 7. Real ShareX patching, restoration and hotkey behavior require separate integration testing.

When publishing a binary release, include the [license](LICENSE), [third-party notices](THIRD-PARTY-NOTICES.md) and corresponding source at the release tag (including build scripts), in accordance with the applicable license terms.

## Contributing

Bug reports and pull requests are welcome. Keep changes focused, document the ShareX version tested and verify patching, restoration and hotkey behavior. Do not commit modified ShareX binaries.

## Acknowledgments

- [ShareX](https://github.com/ShareX/ShareX) — the application targeted by this utility.
- [Mono.Cecil](https://github.com/jbevain/cecil) — managed assembly inspection and rewriting.
- [Avalonia](https://github.com/AvaloniaUI/Avalonia) — the UI framework used by the targeted ShareX builds.

## License

The original source code of ShareX WinKey Patcher is licensed under the [GNU General Public License v3.0 only](LICENSE) (`GPL-3.0-only`).

Third-party components retain their respective licenses. The bundled Mono.Cecil library is licensed under MIT; see [Third-party notices](THIRD-PARTY-NOTICES.md) for its full license and attribution.

This is an independent utility, not an official ShareX project. ShareX names and artwork are associated with their respective owners; this project's software license does not grant separate trademark or branding rights.

---

<div align="center">
  Maintained by <a href="https://github.com/lucasvhol">@lucasvhol</a> · <a href="https://github.com/lucasvhol/sharex-winkey-patcher/issues">Issues</a>
</div>
