# AGENTS.md — Storage Pilot

Instructions for AI coding agents working in this repository. Read this file first, every session.

## What this project is
Storage Pilot is a Windows 11-only WPF app (.NET 10) that shows what fills the C: drive (WinDirStat-style treemap) and guides users through **safe** cleanup. It is aware of corporate tooling: Intune, ConfigMgr, Patch My PC and Windows Update. Deleting the wrong file is the worst possible bug in this product.

## Source of truth
| Document | Use it for |
|---|---|
| [docs/TECHNICAL_SPEC.md](docs/TECHNICAL_SPEC.md) | **How** to build: exact files, types, code, rules, tests. Normative. |
| [docs/FUNCTIONAL_SPEC.md](docs/FUNCTIONAL_SPEC.md) | **What** to build: screens, requirement IDs (`FR-…`, `NFR-…`), acceptance criteria. |

If this file and the technical spec disagree, **the technical spec wins**. Tell the human about the conflict.

## Current phase
**Current phase: 10 (Hardening and release)**. See TECHNICAL_SPEC §23. Phase 10 is the last phase; it also holds the human checks carried over from Phases 2 and 8.

| Phase | Name | Status |
|---|---|---|
| 0 | Scaffolding | done |
| 1 | Model, paths, native layer | done |
| 2 | Scanner and classification | done (real C: scan passed non-elevated, 95.7% of used space accounted for; elevated run not yet done) |
| 3 | Environment detection | done |
| 4 | Treemap core | done (human checked the inspection BMP) |
| 5 | App shell, Home, Scan, Explore | done (human ran the §23 manual checks) |
| 6 | Rules and reclaim plan (read-only) | done (human checked the plan against Explore) |
| 7 | Safety guard and user cleanup | done (J1 diff passed in a throwaway Windows container via `tests/manual/Run-J1InContainer.ps1`; the human ran the real Clean flow and checked the screens) |
| 8 | Elevation and machine cleanup | done (worker refusals, WU cache and service restore passed in a Windows container via `tests/manual/Run-WorkerInContainer.ps1`; the human ran an elevated cleanup on a real PC: no `StateFlags7391` left. Moved to Phase 10 by the human: UAC-decline "Not run" and the ConfigMgr cache check on a managed VM) |
| 9 | Policy, reports, history, CLI | done (CLI checked by running the exe: valid JSON and HTML reports, exit code 4 below the threshold; report-only passed in a Windows container via `tests/manual/Run-J1InContainer.ps1 -ReportOnly`; the human checked History and the per-item selection on the Plan page) |
| 10 | Hardening and release | in progress (tasks 1-16 done and checked by the orchestrator: Settings cards, legend, accessibility, log lines, test script, deploy scripts (19 checks in a container), Plan fixes, NamePool; Release x64 and ARM64 published as 1.0.0; performance met on the dev PC; no network seen. Open, all human: the VM runs in `tests/manual/MANUAL_TEST_SCRIPT.md` (with DA-1..DA-4 and the carried-over checks), the ConfigMgr lab setup, and the code-signing certificate) |

When every acceptance check of the current phase passes, update this table and the "Current phase" line **in the commit that completes that phase**. Never mark a phase done with failing or skipped checks.

## How to work (every session)
1. Read TECHNICAL_SPEC **§0** (golden rules, stop-and-ask list, definition of done).
2. Read the current phase in **§23**, then **only** the sections that phase lists under "Read".
3. Do the phase's tasks **in order**. Each task names its files. Create exactly those files with exactly those type and member names.
4. After **every** task, run both commands. Both must pass with **zero warnings** before you continue:
   ```powershell
   dotnet build StoragePilot.sln -c Debug
   ```
   ```powershell
   dotnet test StoragePilot.sln -c Debug --no-build
   ```
5. When the phase's acceptance checks pass, commit (TECHNICAL_SPEC §0.1) using `P<phase>.<task>: <summary> (<requirement IDs>)`, for example `P2.3: hard link resolver (FR-SCN-05)`. Never commit with failing tests or warnings.

## The rules that prevent data loss
The full list is TECHNICAL_SPEC §0.2 (G-01 … G-25). These are the ones you must never break:

| DO | DO NOT |
|---|---|
| Delete only through `FileDeleter` / `RecycleBin`, which act on a `PathSafetyGuard` verdict (§14, §15.3). | Call `File.Delete`, `Directory.Delete`, `SHFileOperationW` or `SHEmptyRecycleBinW` anywhere else. `ForbiddenApiTests` will fail. |
| Treat junctions, symlinks and mount points as leaves (§8.4). | Follow or delete *through* a reparse point. Never use `RecurseSubdirectories = true`. |
| Use only the rules in TECHNICAL_SPEC §13.2, copied exactly. | Invent rules, paths, deny-list exceptions or action types. |
| Read metadata only while scanning. | Open file contents during a scan (it downloads OneDrive files). |
| Clean IT-managed content only through the owner's method (ConfigMgr API, DO cmdlet, DISM, Disk Cleanup, Win32_UserProfile). | Delete `ccmcache` folders directly, add DISM `/ResetBase`, kill processes, change ACLs, or take ownership. |
| Resolve rule targets with `IKnownPaths.GetUserFolders(profile)` (§10.5). | Use `%LOCALAPPDATA%` / `SpecialFolder.LocalApplicationData` for rule targets (wrong profile when an admin elevates). |
| Compare paths with `PathUtil` (OrdinalIgnoreCase, prefix-safe). | Use `==`, `ToLower()`, `StartsWith` alone, or `Path.Combine` with rooted segments. |
| Read results from exit codes and APIs. | Parse the text output of `dism`, `cleanmgr` or any Windows tool (Windows may be in any language). |
| Keep the app offline and `asInvoker`. | Add network calls, telemetry, or `requireAdministrator`. |
| Implement the treemap from TECHNICAL_SPEC §17. | Copy or read WinDirStat source code (GPL-3.0). |

## Testing rules
- Every file-system test uses `TestSandbox` (§22.2) and asserts every deleted path is inside it.
- **Never** run cleanup code against your own machine's real folders. Real-system checks happen only on disposable VMs (§22.5). `Seed-TestData.ps1` refuses to run unless `SP_TEST_VM=1`.
- Safety-guard tests (§14.5) are written **before** the guard code (Phase 7).
- Do not skip, delete or weaken a failing test to make the build green. Fix the code or stop and ask.

## Stop and ask a human when
- You want a new NuGet package, rule, deny-list exception or action type.
- A spec requirement conflicts with another one or with real Windows behavior.
- A P/Invoke call still fails after two careful attempts that follow §7 exactly.
- A test can only pass by weakening `PathSafetyGuard` or the deny list.
- A test would need admin rights, a real ConfigMgr client, or real system folders.
- You are unsure whether something is safe to delete. The default answer is **don't**.

Write the question with what you tried, what failed, and what you propose.

## Changing the spec
- Contracts in TECHNICAL_SPEC (type names, members, `rules.json`, deny list, protocol) change **only** with human approval. Update the spec in the same commit as the code.
- Keep the prescriptive style: exact names, code skeletons, DO / DO NOT tables.

## Handy references
| Need | Section |
|---|---|
| Allowed / forbidden packages | §1.2, §1.3 |
| Project files and folders | §2, §3 |
| Data model | §6 |
| P/Invoke declarations | §7 |
| Rule catalog (`rules.json`) | §13.2 |
| Safety guard algorithm and deny list | §14 |
| Executors | §15.6 |
| Worker (elevated helper) protocol | §16 |
| Common mistakes | §24 |
