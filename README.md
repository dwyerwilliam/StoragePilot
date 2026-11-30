# Storage Pilot

> See what is filling your C: drive, then clear it safely.

[![Build and release](https://github.com/dwyerwilliam/StoragePilot/actions/workflows/build-release.yml/badge.svg)](https://github.com/dwyerwilliam/StoragePilot/actions/workflows/build-release.yml)
[![Latest release](https://img.shields.io/github/v/release/dwyerwilliam/StoragePilot?label=latest)](https://github.com/dwyerwilliam/StoragePilot/releases/latest)
![Platform: Windows 11](https://img.shields.io/badge/platform-Windows%2011-0078D4.svg)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg)

Storage Pilot is a Windows 11 app that shows what fills the C: drive and guides you through cleaning it up. It draws a folder tree, a file-type list and a treemap, so you can see where the space went. Then a step-by-step cleanup explains each item in plain language and only deletes what you approve.

It is built for work PCs too. It recognises machines managed by Intune, Configuration Manager (ConfigMgr), Patch My PC, Windows Update and domain or Entra join, and it cleans IT-managed content only through the tool that owns it.

**Deleting the wrong file is the worst possible bug in this product.** The safety rules are written down, enforced in code and tested. See [How Storage Pilot keeps your files safe](#how-storage-pilot-keeps-your-files-safe).

---

## Download

Go to the [latest release](https://github.com/dwyerwilliam/StoragePilot/releases/latest) and download the zip for your PC:

| Your PC | Download |
|---|---|
| Windows 11 on Intel or AMD (x64) | `StoragePilot-<version>-win-x64.zip` |
| Windows 11 on ARM (Snapdragon and similar) | `StoragePilot-<version>-win-arm64.zip` |

Unzip it and run `StoragePilot.exe`. You do not need to install anything or to have .NET installed. It runs as a standard user; administrator rights are needed only for machine-wide cleanup, and the app asks for them only then.

> **Windows will warn you the first time.** The executable is not code-signed yet, so SmartScreen shows "Windows protected your PC". Choose **More info**, then **Run anyway**. Check the download against `SHA256SUMS.txt` on the release page if you want to be sure of it.

Each zip also contains `Install-StoragePilot.ps1` and `Uninstall-StoragePilot.ps1` for IT deployment. See [IT deployment](#it-deployment).

## What it does

### See where the space went
- **Folder tree** with sizes, sorted largest first.
- **File-type list** that shows which kinds of files take the most room.
- **Treemap** where each block is a file or folder. Select a block and the tree and the list follow.
- Scans read file metadata only. They never open file contents, so OneDrive files are not downloaded.

### Clean up in steps
1. **Check**: free space, and how the PC is managed.
2. **Scan**: finds cleanup candidates.
3. **Review plan**: every item has a plain-language explanation, a safety level and a preselected default.
4. **Clean**: deletes what you approved and nothing else.
5. **Results**: shows the free space before and after, measured rather than estimated.

Typical targets are browser and Teams caches, crash dumps, error reports, old temporary files, shader caches, Windows Update downloads, Delivery Optimization cache and the ConfigMgr client cache (cleaned through ConfigMgr, never by deleting its folder). The full list is in the catalog linked below.

### Managed PCs
- Shows the management state of the PC: domain, Entra, Intune, ConfigMgr, Patch My PC, WSUS and VDI.
- Helpdesk handoff: **Copy summary** and **Open helpdesk page**, with the helpdesk name and link set by policy.
- When a helpdesk technician elevates with another account, Storage Pilot cleans the right user's profile, not the admin's.

### For IT
- **Policy** from `HKLM\SOFTWARE\Policies\StoragePilot`: report-only mode, no elevation, disabled or default-off rules, helpdesk name and URL.
- **Command-line report** in JSON or HTML, for Intune Remediations, ConfigMgr scripts or Patch My PC.
- **Audit records**: per-session logs in each user's profile and machine-level records in `%ProgramData%\StoragePilot\Audit`.
- **Offline**: no telemetry, no update checks, no cloud services. Nothing leaves the device.

## How Storage Pilot keeps your files safe

- **Nothing is deleted without your approval.** You review every item before the Clean step, and only the items marked as preselected by default start ticked.
- **Never touched**: Windows system folders, `Program Files` and `ProgramData` (apart from named caches), security product folders, credential and certificate stores, Outlook `.pst` files, OneDrive folders, page and hibernation files, and other people's personal files.
- **Reparse points are never followed.** Junctions, symbolic links and mount points are treated as leaves, so cleanup cannot wander out of its target folder.
- **One deletion path.** All deletion goes through one guarded component that checks every path first. Tests fail the build if anything else tries to delete files.
- **Managed content goes through its owner.** ConfigMgr, Delivery Optimization, DISM and Windows Update cleanup run through their supported methods. Storage Pilot never deletes a `ccmcache` folder by hand, changes ACLs or kills processes.
- **Measured results.** The app reports free space before and after, not a guess.

The complete list of cleanup rules, with their paths and safety levels, is in [docs/FUNCTIONAL_SPEC.md](docs/FUNCTIONAL_SPEC.md) (section 11) and [docs/TECHNICAL_SPEC.md](docs/TECHNICAL_SPEC.md) (section 13).

## Requirements

- Windows 11, build 22000 or later, on x64 or ARM64.
- Windows 10, Windows Server, macOS and Linux are not supported.
- No internet connection is needed. The app never connects to the internet.

## IT deployment

The two scripts in each zip install Storage Pilot for all users and write nothing else:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-StoragePilot.ps1
```

Works with Intune Win32 apps, ConfigMgr applications and Patch My PC custom apps. The full guide (install and uninstall commands, detection rule, policy values, and the audit folder) is in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

## Build from source

You need Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download) (the version is pinned in [global.json](global.json)).

```powershell
dotnet build StoragePilot.sln -c Debug
dotnet test StoragePilot.sln -c Debug --no-build
```

To make the single-file release exe for one architecture:

```powershell
dotnet publish src/StoragePilot.App/StoragePilot.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true -o artifacts/win-x64
```

Use `-r win-arm64` and `-o artifacts/win-arm64` for ARM64.

## Repository layout

| Path | What is in it |
|---|---|
| `src/StoragePilot.Core` | Scanner, classification, rules, safety guard, deletion and worker protocol |
| `src/StoragePilot.App` | WPF app, treemap, command-line report |
| `tests/` | Unit tests. File-system tests run only inside a test sandbox |
| `tests/manual/` | Manual test script and scripts for disposable test VMs |
| `deploy/` | IT install and uninstall scripts |
| `assets/` | Icons and the installer badge |
| `docs/` | Functional and technical specs, deployment guide |
| `releases/` | Release notes, one file per version (`vX.Y.Z.md`) |
| `.github/workflows/` | Build, test and release workflow |

## Documentation

- [docs/FUNCTIONAL_SPEC.md](docs/FUNCTIONAL_SPEC.md): what the app does, screen by screen, with requirement IDs.
- [docs/TECHNICAL_SPEC.md](docs/TECHNICAL_SPEC.md): how it is built, normative.
- [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md): notes for IT administrators.
- [releases/](releases/): what changed in each version.

## Releasing

Releases are built by the **Build and release** workflow:

1. Open **Actions > Build and release > Run workflow** on `main`.
2. Tick **Publish a release**, choose the part of the version to raise (or type an exact version), and run it.
3. The workflow tests the app, builds the x64 and ARM64 zips, creates the tag and publishes the release with the notes from `releases/vX.Y.Z.md`.

Run it without ticking the box to build and test on any branch; the zips are then kept as workflow artifacts only.

## Status

Version 1.0.0 is the first release.

Still open:
- Code signing. The executables are not signed yet, so SmartScreen warns on first run.
- Checks on real managed machines: the full manual test script on a VM, and the ConfigMgr cache check.

## License

No license has been chosen yet. Until one is added, the code is shared for viewing and is not licensed for reuse.
