# Storage Pilot: deployment notes for IT

For IT administrators. Storage Pilot 1.0 is deployed with two PowerShell scripts in `deploy\`: `Install-StoragePilot.ps1` and `Uninstall-StoragePilot.ps1`. There is no MSI in v1.

## What gets installed

- `C:\Program Files\Storage Pilot\StoragePilot.exe`: a single-file, self-contained exe. It runs on Windows 11 x64 and ARM64.
- A Start menu shortcut, **Storage Pilot**, in the all-users Start menu (`%ProgramData%\Microsoft\Windows\Start Menu\Programs\Storage Pilot.lnk`).
- Nothing else. No services, scheduled tasks, drivers or shell extensions.

The install script writes nothing else. The app writes its own logs and records at run time (see "Logs and audit records").

## Requirements

- Windows 11, x64 or ARM64.
- No .NET install. The exe is self-contained.
- Standard users can run it. The app's manifest is `asInvoker`, so it never requires administrator rights to start.
- Administrator rights are needed only to install or uninstall, and to clean machine-wide items (Windows Update cache, ConfigMgr cache, and similar). A standard user can clean their own profile without them.
- The app is offline. It never connects to the internet (NFR-06).

## Packaging

Both scripts take the exe from the same folder as the script (`StoragePilot.exe`), unless `-SourceExe` is given.

### Intune Win32 app

1. Create the package with the **Microsoft Win32 Content Prep Tool**. The source folder holds `StoragePilot.exe`, `Install-StoragePilot.ps1` and `Uninstall-StoragePilot.ps1`.
2. In Intune, add a **Windows app (Win32)** app with these settings:

| Setting | Value |
|---|---|
| Install command | `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-StoragePilot.ps1` |
| Uninstall command | `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Uninstall-StoragePilot.ps1` |
| Install behavior | System |
| Detection rule | See "Detection rule" below |
| Logo | `assets\icons\StoragePilot-512.png` |

### ConfigMgr application

Create an application with a **Script** installer type. Use the same install and uninstall scripts, and the same detection rule as below. The app logo is `assets\icons\StoragePilot-512.png`. The Software Center shows it.

### Patch My PC custom app

Create a custom app with the same two scripts and the same detection rule. Use `assets\icons\StoragePilot-512.png` as the logo.

### Detection rule

Use this rule in all three tools:

- File: `C:\Program Files\Storage Pilot\StoragePilot.exe`
- The file version is greater than or equal to the packaged version (`1.0.0` for version 1.0).

The installed copy is detected only when its file version is at least the packaged version.

On 32-bit agents, the scripts install to `$env:ProgramW6432` when it is set. Use the 64-bit Program Files path in the detection rule.

## Uninstall

The uninstall script removes:

- the Start menu shortcut;
- `C:\Program Files\Storage Pilot\StoragePilot.exe`;
- the `C:\Program Files\Storage Pilot` folder, only if it is empty.

It does not stop a running Storage Pilot. If the exe is in use, the script exits with code 1 and the message "Close Storage Pilot and run the uninstall again.". Run the uninstall again after the user closes the app.

**What is left after uninstall:** the audit folder `%ProgramData%\StoragePilot\Audit`. It holds the cleanup records for IT and is not removed by the script. Remove it only under your own retention rules.

## Policy

Settings are read from `HKLM\SOFTWARE\Policies\StoragePilot` (64-bit view, read-only to the app). Every value is optional. A wrong type or an out-of-range value is logged as a warning and the default is used.

| Value | Type | Default | Valid range | Effect |
|---|---|---|---|---|
| `ReportOnly` | DWORD | 0 | 0/1 | 1 = the guard denies every deletion. **Clean selected** is hidden and a banner is shown. |
| `DisableElevation` | DWORD | 0 | 0/1 | 1 = no **Restart as administrator**, no worker. Machine findings show "Ask your IT team". |
| `DisabledRules` | MULTI_SZ | empty | rule ids | These rules get `DisabledByPolicy` and are hidden. |
| `ForceDefaultOffRules` | MULTI_SZ | empty | rule ids | Never preselected. |
| `HelpdeskName` | SZ | `your IT team` | ≤ 80 chars | Used in handoff text. |
| `HelpdeskUrl` | SZ | empty | must start with `https://` | **Open helpdesk** button. Invalid ⇒ ignored. |
| `HelpdeskPhone` | SZ | empty | ≤ 40 chars | Shown in the handoff card and ticket summary. |
| `LowSpaceWarningPercent` | DWORD | 15 | 1–50 | Home health threshold. |
| `CriticalSpacePercent` | DWORD | 5 | 1–49, below Low | Home health threshold. |
| `StaleProfileDays` | DWORD | 90 | 30–3650 | **Raises** (never lowers) `minDaysUnused` for `machine.stale-profiles`: `Math.Max(catalog, policy)`. |
| `ProtectedProfiles` | MULTI_SZ | empty | SIDs or `DOMAIN\user` | Never offered for removal. |
| `ConfigMgrCacheMinDays` | DWORD | 7 | 1–365 | **Raises** (never lowers) `minDaysSinceReference`: `Math.Max(catalog, policy)`. A smaller value is ignored, because policy never weakens safety. |
| `ExcludedPaths` | MULTI_SZ | empty | full paths (env vars expanded) | Never deleted, never shown as cleanable. |
| `MachineAuditEnabled` | DWORD | 1 | 0/1 | 0 = skip the ProgramData audit copy. |
| `AllowCliClean` | DWORD | 0 | 0/1 | **v1.1**. Read and stored, but unused in v1. |
| `CustomRulesFile` | SZ | empty | path | **v1.1**. Read and stored, but unused in v1. |

Policy never weakens safety. No value can add exceptions to the deny list, lower the age limits below the catalog, or enable an action that is not in the catalog.

ADMX templates come in v1.1. In v1, set the values with your deployment tool (for example a registry preference or a script).

## Command line

The exe is a Windows (GUI-subsystem) app. **Nothing is written to a console.** Results go to files and exit codes. Use the arguments below from a script or an Intune Remediation.

| Argument | Meaning |
|---|---|
| `--report <folder>` | Scan, evaluate, and write report(s) to `<folder>` (a full path; created if missing). |
| `--format json\|html\|both` | Default `json`. |
| `--threshold-percent <N>` | 1–99. Exit code 4 if free space is below N percent. |
| `--version` | Writes `version.txt` (the version) to the `--report` folder if given. Exit 0. |
| `--clean …` | **v1.1.** In v1 it logs "not supported in this version" and exits 2. |

Report files are named `report-<COMPUTERNAME>-<yyyyMMdd-HHmmss>.json` or `.html` (UTC time).

The command line never deletes anything and never starts the elevated worker.

| Exit code | Meaning |
|---|---|
| 0 | Success. |
| 1 | Unexpected error. |
| 2 | Invalid arguments, or `--clean` (not supported in v1). |
| 3 | Blocked by policy (reserved for `--clean`). |
| 4 | Below the threshold given by `--threshold-percent`. |

### Example: Intune Remediation detection script

This example is for documentation. IT owns the script.

```powershell
$exe = 'C:\Program Files\Storage Pilot\StoragePilot.exe'
$out = 'C:\ProgramData\StoragePilot\Reports'
$p = Start-Process -FilePath $exe -ArgumentList @('--report', $out, '--threshold-percent', '10') -Wait -PassThru
if ($p.ExitCode -eq 4) { Write-Output 'Low disk space'; exit 1 }   # non-compliant
exit 0
```

## Logs and audit records

| Folder | Location | Written by |
|---|---|---|
| User root | `%LOCALAPPDATA%\StoragePilot` | The app (the user's own data). |
| User logs | `%LOCALAPPDATA%\StoragePilot\Logs` | The app, and the non-elevated CLI. |
| User audit | `%LOCALAPPDATA%\StoragePilot\Audit` | The app. |
| Work | `%LOCALAPPDATA%\StoragePilot\Work` | The app (cleanup plan) and the worker (progress). |
| Machine root | `%ProgramData%\StoragePilot` | Elevated code only. |
| Machine logs | `%ProgramData%\StoragePilot\Logs` | The worker, and the elevated CLI. |
| Machine audit | `%ProgramData%\StoragePilot\Audit` | The worker, and the elevated app. Kept after uninstall. |
| Reports | `%ProgramData%\StoragePilot\Reports` | The default report folder named in the design. The CLI uses the folder given by `--report`. |

Logs are rolling and kept for 14 days. The logs and audit records never contain the contents of personal files. The app's Settings page has an **Open log folder** button.

## Code signing

Release builds must be signed with the organization's code-signing certificate (SHA-256, RFC 3161 timestamp). Signing is required for WDAC and AppLocker environments, and avoids SmartScreen warnings. **A release is blocked until the exe is signed.** The certificate is not chosen yet.

## Network

The app makes **no network connections, ever** (NFR-06). It has no update check, telemetry, crash upload, or web fonts. The Settings page states this, and the installer needs no proxy or firewall rule.
