# Storage Pilot — Technical Specification and Build Guide

| | |
|---|---|
| **Document version** | 1.0 (draft for build) |
| **Date** | 2026-11-21 |
| **Companion document** | [FUNCTIONAL_SPEC.md](FUNCTIONAL_SPEC.md), which covers *what* to build. This document covers *how*. |
| **Audience** | AI coding agents (including smaller models) and human developers |

> **If you are an AI coding agent:** read §0 completely before writing any code. Then go to §23 (phased plan), find the current phase, and read only the sections that phase lists. Do not skip ahead, and do not improvise features that are not in this document.

---

## Table of contents

0. [Read this first](#0-read-this-first)
1. [Technology stack](#1-technology-stack)
2. [Repository layout](#2-repository-layout)
3. [Build configuration](#3-build-configuration)
4. [Architecture](#4-architecture)
5. [Coding standards](#5-coding-standards)
6. [Core data model](#6-core-data-model)
7. [Native interop](#7-native-interop)
8. [Scanner](#8-scanner)
9. [Classification and colors](#9-classification-and-colors)
10. [Environment detection and user resolution](#10-environment-detection-and-user-resolution)
11. [Path tokens and target expansion](#11-path-tokens-and-target-expansion)
12. [Rules engine](#12-rules-engine)
13. [Rule catalog v1](#13-rule-catalog-v1)
14. [Safety guard](#14-safety-guard)
15. [Cleanup execution](#15-cleanup-execution)
16. [Elevation and the worker process](#16-elevation-and-the-worker-process)
17. [Treemap](#17-treemap)
18. [UI implementation](#18-ui-implementation)
19. [Policy](#19-policy)
20. [Logging, audit and history](#20-logging-audit-and-history)
21. [Reports and command line](#21-reports-and-command-line)
22. [Testing](#22-testing)
23. [Phased implementation plan](#23-phased-implementation-plan)
24. [Common mistakes and how to avoid them](#24-common-mistakes-and-how-to-avoid-them)
25. [Packaging and release](#25-packaging-and-release)

---

## 0. Read this first

### 0.1 How to use this document
1. Work **one phase at a time** (§23). Each phase lists the sections to read, the tasks, and the acceptance checks.
2. Do the tasks **in the order listed**. Each task names the exact files to create or change.
3. After **every** task, run:
   ```powershell
   dotnet build StoragePilot.sln -c Debug
   dotnet test StoragePilot.sln -c Debug --no-build
   ```
   Both must succeed with **zero warnings and zero failing tests** before you start the next task.
4. When a phase's acceptance checks pass, commit with the message format `P<phase>.<task>: <summary> (<requirement IDs>)`, for example `P2.3: hard link resolver (FR-SCN-05)`.
5. Requirement IDs (`FR-…`, `NFR-…`) come from the functional spec. Quote them in commit messages and in test names where useful.

### 0.2 Golden rules

These rules override anything you think is a good idea. **Bold DO NOT** items are the ones that cause data loss or broken machines if ignored.

| # | DO | DO NOT |
|---|---|---|
| G-01 | Follow the phase order in §23. | Start a phase before the previous phase's acceptance checks pass. The only exception is the orchestrated overlap described at the top of §23. |
| G-02 | Route **every** file or folder deletion through `FileDeleter` or `RecycleBin` (§15.3), which only act on a `PathSafetyGuard` verdict. The single exception is `AppPaths.DeleteOwnFile` (§20.1), which deletes only Storage Pilot's own files in its `Work` and `Logs` folders. | **Call `File.Delete`, `Directory.Delete`, `FileSystemInfo.Delete`, `SHFileOperation`, `SHEmptyRecycleBin`, or `Microsoft.VisualBasic.FileIO` anywhere else.** A test enforces this (§22.4). |
| G-03 | Treat junctions, symbolic links and mount points as leaves (§8.4). | **Follow, traverse or delete *through* a reparse point.** Never pass `RecurseSubdirectories = true` to any .NET enumeration API. |
| G-04 | Read only metadata during scans. | **Open file contents** (`File.OpenRead`, `FileStream`, hashing) during a scan. This would download OneDrive files and trigger antivirus scans. |
| G-05 | Use only the rules in §13, with exactly the paths, filters and actions given. | **Invent new rules, new paths, or new action types.** If you think one is missing, stop and ask (§0.3). |
| G-06 | Use `TestSandbox` (§22.2) for every test that touches the file system. | **Write a test that deletes, moves or modifies anything outside the sandbox folder**, including real `%TEMP%` contents. |
| G-07 | Compare paths with `StringComparison.OrdinalIgnoreCase` through `PathUtil` helpers. | Compare paths with `==`, `ToLower()`, `ToUpper()`, `CurrentCulture` or `InvariantCulture`. |
| G-08 | Join paths with `Path.Join` or `PathUtil.Join`. | Use `Path.Combine` with a second argument that might be rooted, or build paths by concatenating `"\\"` in many places. |
| G-09 | Keep the UI thread free: `await` long work, `Task.Run` CPU work. | Call `.Result`, `.Wait()` or `Thread.Sleep` on the UI thread. Never use `async void` except for event handlers, and wrap those in `try/catch`. |
| G-10 | Modify `ObservableCollection`s and WPF objects on the UI thread only. | Touch WPF objects (`WriteableBitmap`, controls, bound collections) from a background thread. |
| G-11 | Use absolute paths to Windows tools: `Path.Join(Environment.SystemDirectory, "cleanmgr.exe")`. | Rely on `PATH`, run `cmd.exe /c …`, run `pwsh`, or build command lines from rule data or file names. |
| G-12 | Read results from exit codes and APIs. | **Parse localized text output** of `dism.exe`, `cleanmgr.exe`, `vssadmin`, `powercfg` or any other tool. Windows may be in any language. |
| G-13 | Ask the user to close an app when a precondition fails. | **Kill processes**, stop services (except as specified in §15.6.4), take ownership, change ACLs, or schedule delete-on-reboot. |
| G-14 | Write to the registry only in `DiskCleanupHandlerExecutor` (§15.6.6) and only the `StateFlags7391` values. | **Write anywhere else in the registry**, especially HKLM. |
| G-15 | Keep the app fully offline. | Add any `HttpClient`, telemetry, update check, crash upload, or web font. |
| G-16 | Keep `app.manifest` at `asInvoker`. | Set `requireAdministrator` or `highestAvailable`. |
| G-17 | Use only the NuGet packages in §1.2. | Add packages, especially UI control suites, treemap libraries, or FluentAssertions. |
| G-18 | Implement the treemap from the algorithm in §17. | **Copy code from WinDirStat** (GPL-3.0) or any other GPL/LGPL project. Copying would force this product's license to change. |
| G-19 | Use explicit `Stack<T>` / `Queue<T>` loops to walk the scan tree. | Use recursion to walk the scan tree (paths can be thousands of levels deep and overflow the stack). Recursion is allowed only in the treemap layout, with a depth guard. |
| G-20 | Log every caught exception with context (`_log.Warning(ex, "…{Path}", path)`). | Write an empty `catch { }`, or catch `Exception` and continue silently. |
| G-21 | One public type per file, file name = type name. Keep files under ~400 lines. Exception: small records and enums used only as parameters or results of one interface or class may live in that file (e.g. `ToolResult` in `ISystemToolRunner.cs`). | Create "Utils.cs" or "Helpers.cs" grab-bags or files with several unrelated classes. |
| G-22 | Keep `StoragePilot.Core` free of WPF. | Reference `PresentationFramework`, `System.Windows.*` or `WindowsBase` from Core. |
| G-23 | Use UTC for all stored timestamps and comparisons (`DateTime.UtcNow`, FILETIME UTC). Log lines carry the UTC offset (§20.2). Convert to local time only for display. | Use `DateTime.Now` for comparisons, ages, audit records or file names. |
| G-24 | Match the public type and member names in this document exactly. | Rename spec'd types or change their contracts without updating this document in the same commit. |
| G-25 | Fix warnings properly. | Suppress warnings with `#pragma warning disable` or `<NoWarn>`, except the suppressions listed in §3. |

### 0.3 Stop and ask a human when…
Stop work and write a clear question (what you tried, what failed, what you propose) if any of these happen:
1. You want to add a NuGet package, a rule, a deny-list exception, or an action type.
2. A requirement in this document conflicts with another requirement or with observed Windows behavior.
3. A P/Invoke call still fails after two careful attempts that follow §7 exactly.
4. You cannot make a test pass without weakening `PathSafetyGuard` or the deny list.
5. A test would need admin rights, a real ConfigMgr client, or real system folders.
6. You are unsure whether something is safe to delete. The answer is "don't" until a human confirms.

### 0.4 Definition of done (every task)
- [ ] Code compiles with zero warnings (`TreatWarningsAsErrors` is on).
- [ ] All tests pass, and new behavior has new tests (§22.3 lists required tests).
- [ ] No forbidden API usage (the architecture test passes).
- [ ] Public types and members match this document's names.
- [ ] No `TODO` left without an issue reference.
- [ ] Logging added for errors and important decisions.

---

## 1. Technology stack

### 1.1 Platform and runtime
| Item | Choice | Notes |
|---|---|---|
| Operating system | Windows 11, build ≥ 22000 | Checked at startup (§18.2). The app refuses to run on older builds. |
| CPU | x64 and ARM64 | Native ARM64 build, no emulation. |
| SDK | .NET 10 SDK (LTS, 10.0.1xx) | Pinned in `global.json`. |
| Target framework | `net10.0-windows` | **Do not** use a versioned TFM such as `net10.0-windows10.0.22000.0`. It pulls in WinRT projections we don't need. |
| Language | C# (the .NET 10 default) | Do not set `LangVersion` to `preview`. |
| UI | WPF with the built-in Fluent theme (`ThemeMode`) | `ThemeMode` is marked experimental (`WPF0001`). We suppress that one diagnostic. |
| Single exe | One executable runs the UI, the elevated worker, and the CLI | Selected by command-line switch (§18.2). |

### 1.2 Allowed NuGet packages (complete list)
| Package | Version | Used by | Purpose |
|---|---|---|---|
| `CommunityToolkit.Mvvm` | 8.4.0 | App | `ObservableObject`, `[ObservableProperty]`, `[RelayCommand]` |
| `Microsoft.Extensions.DependencyInjection` | 10.0.0 | App | Service container |
| `System.Management` | 10.0.0 | Core | WMI: domain join, user profiles |
| `System.ServiceProcess.ServiceController` | 10.0.0 | Core | Detect and stop/start services |
| `Serilog` | 4.2.0 | Core | Logging |
| `Serilog.Sinks.File` | 6.0.0 | Core | Rolling log files (Core configures logging for the UI, worker and CLI via `AppLogging`) |
| `xunit` | 2.9.3 | Tests | Test framework |
| `xunit.runner.visualstudio` | 3.1.0 | Tests | Test runner |
| `Microsoft.NET.Test.Sdk` | 17.14.1 | Tests | Test host |

Version rule: if a pinned version fails to restore, use the newest **stable** version with the **same major version** and record the change in this table. Never change the major version.

### 1.3 Forbidden dependencies and techniques
| Forbidden | Why | Use instead |
|---|---|---|
| FluentAssertions | v8+ has a commercial license | xUnit `Assert` |
| Newtonsoft.Json | Not needed | `System.Text.Json` with source generation |
| MahApps, WPF-UI, Telerik, Syncfusion, MaterialDesign, ModernWpf | Extra surface and styling conflicts | Built-in Fluent theme |
| LiveCharts, OxyPlot, any treemap/chart library | We draw our own treemap | §17 |
| SkiaSharp, Win2D | Not needed | `WriteableBitmap` |
| Microsoft.Windows.CsWin32 | Hides interop from reviewers | Hand-written `NativeMethods` (§7) |
| Microsoft.PowerShell.SDK | Huge, and constrained language mode issues | `powershell.exe` for the single cmdlet in §15.6.5 |
| Costura / ILMerge | Not needed | `PublishSingleFile` |
| Trimming (`PublishTrimmed`) and Native AOT | WPF does not support them | Self-contained, ReadyToRun |
| `unsafe` code | Not needed | `Span<T>`, `BinaryPrimitives`, `MemoryMarshal` |
| `dynamic` | Error-prone | Allowed **only** in `ConfigMgrCacheClient` (§15.6.3) |
| Reflection-based JSON | Slower, trimming-hostile | `StoragePilotJsonContext` (§12.2) |

---

## 2. Repository layout

Create exactly this structure. File names are normative.

```
StoragePilot/
├─ global.json
├─ Directory.Build.props
├─ StoragePilot.sln
├─ .editorconfig
├─ .gitignore
├─ AGENTS.md                         (instructions for AI coding agents)
├─ docs/
│  ├─ FUNCTIONAL_SPEC.md
│  ├─ TECHNICAL_SPEC.md
│  ├─ HAIKU_PROMPTS.md               (for the orchestrator that launches agents)
│  └─ DEPLOYMENT.md                  (for IT: packaging, policy, command line; Phase 10)
├─ deploy/                            (Phase 10, §25.3)
│  ├─ Install-StoragePilot.ps1
│  └─ Uninstall-StoragePilot.ps1
├─ assets/
│  └─ icons/                          (icon art and installer icons, §3.9)
│     ├─ StoragePilot.svg
│     ├─ StoragePilot-32.svg
│     ├─ StoragePilot-24.svg
│     ├─ StoragePilot-16.svg
│     ├─ SetupBadge.svg
│     ├─ SetupBadge-16.svg
│     ├─ Build-Icons.ps1
│     ├─ StoragePilot-Setup.ico       (generated)
│     └─ StoragePilot-512.png         (generated)
├─ src/
│  ├─ StoragePilot.Core/
│  │  ├─ StoragePilot.Core.csproj
│  │  ├─ Model/
│  │  │  ├─ Category.cs
│  │  │  ├─ DirectoryNode.cs
│  │  │  ├─ FileRecord.cs
│  │  │  ├─ NodeFlags.cs              (NodeFlags and FileFlags enums)
│  │  │  ├─ NodeRef.cs                (NodeKind enum and NodeRef struct)
│  │  │  ├─ ExtensionTable.cs
│  │  │  ├─ ExtensionStat.cs
│  │  │  ├─ VolumeInfo.cs
│  │  │  └─ ScanResult.cs
│  │  ├─ Native/
│  │  │  ├─ NativeMethods.cs
│  │  │  ├─ Win32Constants.cs
│  │  │  ├─ RawEntry.cs
│  │  │  ├─ DirectoryEnumerator.cs
│  │  │  └─ PrivilegeHelper.cs
│  │  ├─ Scanning/
│  │  │  ├─ ScanOptions.cs
│  │  │  ├─ ScanProgress.cs
│  │  │  ├─ ScanCounters.cs
│  │  │  ├─ NamePool.cs                (Phase 10: one string per distinct name, §8.3)
│  │  │  ├─ TraversalPolicy.cs
│  │  │  ├─ Scanner.cs
│  │  │  ├─ TreeSorter.cs
│  │  │  ├─ HardLinkResolver.cs
│  │  │  ├─ ClassificationRules.cs
│  │  │  ├─ Classifier.cs
│  │  │  ├─ Aggregator.cs
│  │  │  └─ ExtensionStatsBuilder.cs
│  │  ├─ Treemap/
│  │  │  ├─ RectD.cs
│  │  │  ├─ Squarifier.cs
│  │  │  ├─ CushionSurface.cs
│  │  │  ├─ CushionRenderer.cs
│  │  │  ├─ TreemapCell.cs
│  │  │  ├─ TreemapOptions.cs
│  │  │  ├─ TreemapResult.cs
│  │  │  ├─ ITreemapColorProvider.cs
│  │  │  ├─ CategoryColorProvider.cs
│  │  │  ├─ ExtensionColorProvider.cs
│  │  │  ├─ HighlightColorProvider.cs
│  │  │  ├─ ColorPalette.cs
│  │  │  ├─ TreemapColorMode.cs
│  │  │  └─ TreemapLayoutEngine.cs
│  │  ├─ Platform/                     (NOT "Environment": that name collides with System.Environment)
│  │  │  ├─ EnvironmentInfo.cs
│  │  │  ├─ ManagementSignals.cs
│  │  │  ├─ EnvironmentDetector.cs
│  │  │  ├─ UserProfileInfo.cs
│  │  │  ├─ ProfileEnumerator.cs
│  │  │  ├─ InteractiveUserResolver.cs
│  │  │  ├─ OneDriveAccount.cs
│  │  │  ├─ OneDriveLocator.cs
│  │  │  ├─ IKnownPaths.cs
│  │  │  └─ SystemKnownPaths.cs
│  │  ├─ Rules/
│  │  │  ├─ RuleEnums.cs
│  │  │  ├─ RuleDefinition.cs          (RuleDefinition and nested definition records)
│  │  │  ├─ RuleCatalog.cs
│  │  │  ├─ RuleCatalogLoader.cs
│  │  │  ├─ RuleCatalogValidator.cs
│  │  │  ├─ RuleCatalogException.cs
│  │  │  ├─ RuleOverrides.cs
│  │  │  ├─ PathTokenResolver.cs
│  │  │  ├─ TargetExpander.cs
│  │  │  ├─ FileFilter.cs
│  │  │  ├─ PreconditionChecker.cs
│  │  │  ├─ ISystemProbe.cs
│  │  │  ├─ SystemProbe.cs
│  │  │  ├─ Finding.cs
│  │  │  ├─ FindingItem.cs
│  │  │  ├─ RuleEvaluator.cs
│  │  │  └─ rules.json                (EmbeddedResource)
│  │  ├─ Safety/
│  │  │  ├─ PathUtil.cs
│  │  │  ├─ DenyList.cs
│  │  │  ├─ SafetyVerdict.cs          (also DeleteIntent)
│  │  │  └─ PathSafetyGuard.cs
│  │  ├─ Cleanup/
│  │  │  ├─ CleanupPlan.cs
│  │  │  ├─ CleanupAction.cs           (also ApprovedItem)
│  │  │  ├─ CleanupPlanBuilder.cs
│  │  │  ├─ ActionResult.cs            (also ActionOutcome, SkipReason, SkippedItem)
│  │  │  ├─ ActionProgress.cs
│  │  │  ├─ CleanupSessionResult.cs
│  │  │  ├─ ICleanupExecutor.cs
│  │  │  ├─ CleanupExecutionContext.cs
│  │  │  ├─ ExecutorRegistry.cs
│  │  │  ├─ IMachineActionHost.cs
│  │  │  ├─ InProcessMachineActionHost.cs
│  │  │  ├─ CleanupRunner.cs
│  │  │  ├─ CleanupMutex.cs
│  │  │  ├─ FileDeleter.cs             (also DeleteOutcome; ONLY place for File.Delete / Directory.Delete)
│  │  │  ├─ RecycleBin.cs              (ONLY place for SHFileOperationW / SHEmptyRecycleBinW)
│  │  │  ├─ SafeTreeWalker.cs          (also WalkedFile)
│  │  │  ├─ SystemAbstractions/
│  │  │  │  ├─ ISystemToolRunner.cs
│  │  │  │  ├─ SystemToolRunner.cs     (ONLY place for Process.Start in Core)
│  │  │  │  ├─ IServiceControl.cs
│  │  │  │  ├─ ServiceControl.cs
│  │  │  │  ├─ IConfigMgrCacheClient.cs
│  │  │  │  ├─ ConfigMgrCacheClient.cs (ONLY place for `dynamic`)
│  │  │  │  ├─ IRegistryWriter.cs
│  │  │  │  ├─ RegistryWriter.cs       (ONLY place for registry writes)
│  │  │  │  ├─ IProfileRemover.cs
│  │  │  │  └─ ProfileRemover.cs
│  │  │  └─ Executors/
│  │  │     ├─ ExecutorSupport.cs      (internal helpers: live roots, directory cleaning, tallies, progress)
│  │  │     ├─ DeleteMatchingFilesExecutor.cs
│  │  │     ├─ RecycleItemsExecutor.cs
│  │  │     ├─ DeleteItemsExecutor.cs
│  │  │     ├─ EmptyRecycleBinExecutor.cs
│  │  │     ├─ WindowsUpdateCacheExecutor.cs
│  │  │     ├─ DeliveryOptimizationExecutor.cs
│  │  │     ├─ ConfigMgrCacheExecutor.cs
│  │  │     ├─ DiskCleanupHandlerExecutor.cs
│  │  │     ├─ DismComponentCleanupExecutor.cs
│  │  │     ├─ OneDriveFreeUpSpaceExecutor.cs
│  │  │     └─ RemoveUserProfilesExecutor.cs
│  │  ├─ Worker/
│  │  │  ├─ WorkerProtocol.cs          (also WorkerMessage, WorkerMessageType)
│  │  │  ├─ WorkerHost.cs
│  │  │  └─ WorkerClient.cs            (implements IMachineActionHost)
│  │  ├─ Policy/
│  │  │  ├─ PolicySettings.cs
│  │  │  ├─ IPolicySource.cs
│  │  │  ├─ RegistryPolicySource.cs
│  │  │  └─ PolicyReader.cs
│  │  ├─ Reporting/
│  │  │  ├─ ReportModel.cs             (also the Report* helper records)
│  │  │  ├─ ReportBuilder.cs
│  │  │  ├─ JsonReportWriter.cs
│  │  │  ├─ HtmlReportWriter.cs
│  │  │  └─ TicketSummaryWriter.cs
│  │  ├─ Logging/
│  │  │  ├─ AppPaths.cs
│  │  │  ├─ AppLogging.cs
│  │  │  ├─ AuditRecords.cs            (AuditRecord and SessionSummaryRecord)
│  │  │  └─ AuditLog.cs
│  │  ├─ Formatting/
│  │  │  ├─ SizeFormatter.cs
│  │  │  └─ TextShortener.cs
│  │  └─ Json/
│  │     └─ StoragePilotJsonContext.cs
│  └─ StoragePilot.App/
│     ├─ StoragePilot.App.csproj
│     ├─ app.manifest
│     ├─ THIRD-PARTY-NOTICES.txt       (embedded resource, shown in Settings › About; §25.4)
│     ├─ Program.cs
│     ├─ App.xaml
│     ├─ App.xaml.cs
│     ├─ AssemblyInfo.cs               (from the WPF template: the ThemeInfo attribute; keep it)
│     ├─ Composition/ServiceRegistration.cs
│     ├─ Cli/CliArguments.cs
│     ├─ Cli/CliRunner.cs
│     ├─ Services/
│     │  ├─ AppState.cs
│     │  ├─ INavigationAware.cs
│     │  ├─ NavigationService.cs
│     │  ├─ DialogService.cs
│     │  ├─ ElevationService.cs
│     │  ├─ ShellService.cs
│     │  ├─ SelectionService.cs
│     │  ├─ SettingsService.cs
│     │  ├─ UserSettings.cs
│     │  ├─ AppJsonContext.cs
│     │  ├─ ThemeService.cs
│     │  ├─ CleanupSessionFactory.cs   (also CleanupSession)
│     │  ├─ ReportExporter.cs          (Phase 10: saves a report for the Plan and Results pages)
│     │  └─ FileTypeDescriptionService.cs
│     ├─ ViewModels/
│     │  ├─ MainViewModel.cs
│     │  ├─ BannerViewModel.cs
│     │  ├─ FindingRootIndex.cs
│     │  ├─ HomeViewModel.cs
│     │  ├─ ScanViewModel.cs
│     │  ├─ PlanViewModel.cs
│     │  ├─ PlanSectionViewModel.cs
│     │  ├─ FindingViewModel.cs
│     │  ├─ FindingItemViewModel.cs
│     │  ├─ ConfirmViewModel.cs
│     │  ├─ ProgressViewModel.cs
│     │  ├─ ActionRowViewModel.cs
│     │  ├─ ResultsViewModel.cs
│     │  ├─ ExploreViewModel.cs
│     │  ├─ TreeGridViewModel.cs
│     │  ├─ TreeRowViewModel.cs
│     │  ├─ ExtensionListViewModel.cs
│     │  ├─ HistoryViewModel.cs
│     │  └─ SettingsViewModel.cs
│     ├─ Views/
│     │  ├─ MainWindow.xaml(.cs)
│     │  ├─ HomeView.xaml(.cs)
│     │  ├─ ScanView.xaml(.cs)
│     │  ├─ PlanView.xaml(.cs)
│     │  ├─ FindingDetailsPanel.xaml(.cs)
│     │  ├─ ConfirmDialog.xaml(.cs)
│     │  ├─ ProgressView.xaml(.cs)
│     │  ├─ ResultsView.xaml(.cs)
│     │  ├─ ExploreView.xaml(.cs)
│     │  ├─ HistoryView.xaml(.cs)
│     │  └─ SettingsView.xaml(.cs)
│     ├─ Controls/
│     │  ├─ TreemapView.xaml(.cs)
│     │  └─ DriveUsageBar.xaml(.cs)
│     ├─ Converters/
│     │  ├─ SizeToTextConverter.cs
│     │  ├─ SafetyToTextConverter.cs
│     │  ├─ SafetyToBrushConverter.cs
│     │  ├─ CategoryToBrushConverter.cs
│     │  ├─ DepthToIndentConverter.cs
│     │  └─ InverseBooleanConverter.cs
│     └─ Resources/
│        ├─ Theme.xaml
│        ├─ Styles.xaml
│        ├─ Icons.xaml
│        └─ StoragePilot.ico          (generated by assets/icons/Build-Icons.ps1, §3.9)
└─ tests/
   ├─ StoragePilot.Core.Tests/
   │  ├─ StoragePilot.Core.Tests.csproj
   │  ├─ Infrastructure/TestSandbox.cs
   │  ├─ Infrastructure/SandboxKnownPaths.cs
   │  ├─ Infrastructure/FsTestHelpers.cs
   │  ├─ Infrastructure/Fakes.cs
   │  ├─ Architecture/ForbiddenApiTests.cs
   │  ├─ Native/…Tests.cs
   │  ├─ Scanning/…Tests.cs
   │  ├─ Treemap/…Tests.cs
   │  ├─ Rules/…Tests.cs
   │  ├─ Safety/…Tests.cs
   │  ├─ Cleanup/…Tests.cs
   │  ├─ Worker/…Tests.cs
   │  ├─ Policy/…Tests.cs
   │  ├─ Reporting/…Tests.cs
   │  └─ Formatting/…Tests.cs
   └─ manual/
      ├─ Seed-TestData.ps1
      ├─ Run-J1InContainer.ps1     (headless J1 in a throwaway Windows container)
      ├─ Run-WorkerInContainer.ps1 (the elevated helper in a throwaway Windows container)
      ├─ Test-WorkerInside.ps1     (runs inside that container; never on a real machine)
      ├─ J1Harness/                (console app, NOT in StoragePilot.sln: J1Harness.csproj, Program.cs)
      └─ MANUAL_TEST_SCRIPT.md
```

`Fakes.cs` is the one allowed exception to G-21. It may hold several small fake classes used only by tests.

---

## 3. Build configuration

### 3.1 `global.json`
```json
{
  "sdk": {
    "version": "10.0.100",
    "rollForward": "latestFeature"
  }
}
```

### 3.2 `Directory.Build.props` (repository root)
```xml
<Project>
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <Deterministic>true</Deterministic>
    <Product>Storage Pilot</Product>
    <Version>1.0.0</Version>
    <!-- WPF0001: Application.ThemeMode is experimental. This is the ONLY global suppression allowed. -->
    <NoWarn>$(NoWarn);WPF0001</NoWarn>
  </PropertyGroup>
</Project>
```
**DO NOT** add `SupportedOSPlatformVersion` with a Windows 11 build number. With an unversioned `net10.0-windows` TFM it fails with `NETSDK1135`. The Windows 11 check is done at runtime (§18.2).

If `MVVMTK0045` appears (it should not with an unversioned TFM), stop and ask. Do not suppress it on your own.

### 3.3 `src/StoragePilot.Core/StoragePilot.Core.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>StoragePilot.Core</RootNamespace>
    <AssemblyName>StoragePilot.Core</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="System.Management" Version="10.0.0" />
    <PackageReference Include="System.ServiceProcess.ServiceController" Version="10.0.0" />
    <PackageReference Include="Serilog" Version="4.2.0" />
    <PackageReference Include="Serilog.Sinks.File" Version="6.0.0" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="StoragePilot.Core.Tests" />
    <InternalsVisibleTo Include="StoragePilot" />   <!-- the App assembly: ShellService and FileTypeDescriptionService call NativeMethods. Phase 5 adds this line. -->
  </ItemGroup>
</Project>
```
**Phase 6 adds** this item group to the file above, in the same task that creates `Rules/rules.json`:
```xml
  <ItemGroup>
    <EmbeddedResource Include="Rules\rules.json" LogicalName="StoragePilot.Core.Rules.rules.json" />
  </ItemGroup>
```
- **DO NOT** add it before Phase 6. While `rules.json` is missing, the build fails with `CS1566`.
- **DO NOT** create a placeholder `rules.json` to make an earlier build pass. A placeholder can be mistaken for the real catalog.

### 3.4 `src/StoragePilot.App/StoragePilot.App.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <UseWPF>true</UseWPF>
    <RootNamespace>StoragePilot.App</RootNamespace>
    <AssemblyName>StoragePilot</AssemblyName>
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <ApplicationIcon>Resources\StoragePilot.ico</ApplicationIcon>
    <StartupObject>StoragePilot.App.Program</StartupObject>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\StoragePilot.Core\StoragePilot.Core.csproj" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.0" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.0" />
  </ItemGroup>
  <ItemGroup>
    <!-- added in Phase 10 (§25.4): read by SettingsViewModel for Settings › About -->
    <EmbeddedResource Include="THIRD-PARTY-NOTICES.txt" LogicalName="StoragePilot.App.THIRD-PARTY-NOTICES.txt" />
  </ItemGroup>
  <ItemGroup>
    <!-- added in Phase 10: the UTC build date, shown in Settings › About -->
    <AssemblyAttribute Include="System.Reflection.AssemblyMetadataAttribute">
      <_Parameter1>BuildDate</_Parameter1>
      <_Parameter2>$([System.DateTime]::UtcNow.ToString("yyyy-MM-dd"))</_Parameter2>
    </AssemblyAttribute>
  </ItemGroup>
</Project>
```
- `ApplicationIcon` embeds the app icon (§3.9) in the exe. Windows shows it in File Explorer, shortcuts, the taskbar and the UAC prompt. WPF windows with no `Icon` set use the exe's icon, so the main window and every dialog get it too.
- **DO NOT** set `Window.Icon`, or add `StoragePilot.ico` as a WPF `Resource`. It would embed the icon twice for no gain.
- `StartupObject` makes our `Program.Main` the entry point instead of the generated `App.Main`. Keep `App.xaml` as the `ApplicationDefinition` (the default).

### 3.5 `tests/StoragePilot.Core.Tests/StoragePilot.Core.Tests.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\src\StoragePilot.Core\StoragePilot.Core.csproj" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.0" />
  </ItemGroup>
</Project>
```

### 3.6 `src/StoragePilot.App/app.manifest`
```xml
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="StoragePilot.App"/>
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2">
    <security>
      <requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
        <requestedExecutionLevel level="asInvoker" uiAccess="false" />
      </requestedPrivileges>
    </security>
  </trustInfo>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application>
      <!-- Windows 10 and Windows 11 -->
      <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}" />
    </application>
  </compatibility>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <longPathAware xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">true</longPathAware>
      <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
    </windowsSettings>
  </application>
</assembly>
```

### 3.7 `.editorconfig` (minimum)
```ini
root = true

[*.cs]
indent_style = space
indent_size = 4
charset = utf-8
end_of_line = crlf
insert_final_newline = true
csharp_style_namespace_declarations = file_scoped:warning
dotnet_sort_system_directives_first = true
csharp_prefer_braces = true:warning

[*.{xaml,xml,csproj,props,json}]
indent_style = space
indent_size = 2
```

### 3.8 `.gitignore`
Use the standard Visual Studio `.gitignore` (`dotnet new gitignore`), plus `artifacts/` and `*.intunewin`.

### 3.9 Icons
The icon follows the LabelMakerWD style: a vivid blue rounded tile holding one device. Here the device is a graphite drive. Its top face is a cushion treemap in the §9 category colors, and a blue activity LED glows on the front.

| File | Purpose |
|---|---|
| `assets/icons/StoragePilot.svg` | Master art, 1024 × 1024. Used for icon sizes 40 px and up, and for the 512 px logo. |
| `assets/icons/StoragePilot-32.svg` | Simplified art on a 32 px grid. Used for 32 px. |
| `assets/icons/StoragePilot-24.svg` | Simplified art on a 24 px grid. Used for 24 px (the taskbar at 100% scale). |
| `assets/icons/StoragePilot-16.svg` | Simplified art on a 16 px grid. Used for 16 and 20 px. |
| `assets/icons/SetupBadge.svg` | Green down-arrow badge, drawn over the master art for the installer icon. |
| `assets/icons/SetupBadge-16.svg` | The same badge for installer icon sizes 16 to 32 px. |
| `assets/icons/Build-Icons.ps1` | Regenerates the three generated files below. |
| `src/StoragePilot.App/Resources/StoragePilot.ico` | **Generated.** App icon (§3.4). Frames: 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 px, each a 32-bit PNG. |
| `assets/icons/StoragePilot-Setup.ico` | **Generated.** Installer icon (§25.3). Same frames, with the badge. |
| `assets/icons/StoragePilot-512.png` | **Generated.** 512 px app logo for Software Center, Company Portal and Patch My PC (§25.3). |

- To change the icon, edit the SVG files, then run the script. It renders every size from the vector art with headless Microsoft Edge (offline) and packs the PNGs into the `.ico` files:
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File assets/icons/Build-Icons.ps1
  ```
- Commit the SVG files and the generated files together. The build never runs the script.
- **DO NOT** produce sizes of 32 px and below by shrinking the master art. They have their own pixel-aligned art.
- **DO NOT** name the folder `assets/icon`. The `.gitignore` line `Icon` (a macOS pattern) matches it on Windows, and git silently ignores the folder.

---

## 4. Architecture

### 4.1 Layers
```
┌──────────────────────────────── StoragePilot.App (WPF, WinExe) ────────────────────────────────┐
│  Views (XAML)  ──binds──▶  ViewModels  ──calls──▶  Services (AppState, Navigation, Dialog,       │
│                                                     Elevation, Selection, Settings, Shell)       │
│  Controls/TreemapView ──uses──▶ Core.Treemap                                                      │
│  Program.Main ──dispatches──▶ UI | Cli.CliRunner | Core.Worker.WorkerHost                         │
└───────────────────────────────────────────────┬──────────────────────────────────────────────────┘
                                                │ project reference (one direction only)
┌───────────────────────────────────── StoragePilot.Core (no WPF) ─────────────────────────────────┐
│  Native ◀── Scanning ──▶ Model ◀── Treemap                                                        │
│  Platform ──▶ Rules ──▶ Cleanup ──▶ Safety                                                        │
│                  │          └──▶ Cleanup.SystemAbstractions (tools, services, registry, COM, WMI) │
│  Policy   Reporting   Logging   Worker   Formatting   Json                                        │
└───────────────────────────────────────────────────────────────────────────────────────────────────┘
```

Dependency rules:
- App → Core only. Core never references App.
- ViewModels never call P/Invoke, `Process.Start`, the registry, or the file system directly. They call Core services.
- Only `Cleanup` (through `FileDeleter` and `RecycleBin`) deletes anything.
- Only `Cleanup.SystemAbstractions` runs processes, touches services, writes the registry, or uses COM/WMI for actions.
- `Platform` may read the registry and WMI (read-only).

### 4.2 Process model
```
                    ┌───────────────────────────────┐
 User starts app ─▶ │ StoragePilot.exe  (asInvoker)  │  UI process, runs as the interactive user
                    │  • scan, explore, plan         │
                    │  • user-scope cleanup          │
                    └──────┬────────────────────────┘
                           │ machine actions needed and not elevated
                           │ 1. writes plan-<id>.json to %LOCALAPPDATA%\StoragePilot\Work
                           │ 2. ShellExecute "runas": StoragePilot.exe --elevated-worker <plan> <progress>
                           ▼
                    ┌───────────────────────────────┐
                    │ StoragePilot.exe (elevated)    │  Worker: no window, re-validates everything,
                    │  --elevated-worker             │  runs machine actions, appends progress-<id>.jsonl
                    └──────┬────────────────────────┘
                           │ UI polls the progress file every 300 ms
                           ▼
                    UI shows results

 IT script ─▶ StoragePilot.exe --report <folder>   (headless; no window; exit code)
```
- **Restart as administrator** (FR-ELV-02) relaunches the *whole UI* elevated, with no worker. In that mode, machine actions run in-process.
- The UI process and the worker never run cleanup at the same time. `CleanupMutex` (§15.2) guarantees one cleanup per machine.

---

## 5. Coding standards

### 5.1 Naming and structure
- File-scoped namespaces matching folders: `StoragePilot.Core.Scanning`, `StoragePilot.App.ViewModels`, and so on.
- `PascalCase` for types, members and constants. `_camelCase` for private fields. `camelCase` for locals and parameters.
- Interfaces start with `I`. Async methods end with `Async` and take a `CancellationToken` as the last parameter.
- Mark classes `sealed` unless designed for inheritance.
- Prefer `record` / `record struct` for immutable data. Model types in §6 are specified explicitly; follow them exactly.

### 5.2 Nullability and errors
- Nullable reference types are on. Never use `!` (null-forgiving) to silence a warning unless you can explain in a comment why it can't be null.
- Validate public method arguments with `ArgumentNullException.ThrowIfNull` and `ArgumentException.ThrowIfNullOrEmpty`.
- Expected failures (access denied, file in use, file vanished) are **not exceptions to the user**. Convert them into result values (`SafetyVerdict`, `ActionResult`, `EnumStatus`).
- Catch the narrowest exception: `IOException`, `UnauthorizedAccessException`, `Win32Exception`, `ManagementException`, `COMException`. Catch `Exception` only at top-level boundaries (executor entry, worker entry, CLI entry, UI command handlers) and always log it.

### 5.3 Async and threading
- CPU-bound work (scan, aggregation, treemap layout and render, rule evaluation): `await Task.Run(...)`.
- Progress: report via `IProgress<T>`. Create `Progress<T>` on the UI thread so callbacks marshal back automatically. Throttle reports to at most 10 per second (§8.6).
- Every long operation accepts a `CancellationToken` and checks it at least once per directory or per item.
- In Core, use `ConfigureAwait(false)` on every `await`. In App ViewModels, do **not** use `ConfigureAwait(false)` (you need to come back to the UI thread).

### 5.4 Paths
- Internal paths are **normalized, fully qualified, without a trailing backslash** (except the drive root `C:\`). Use `PathUtil.Normalize` (§14.2).
- Use the `\\?\` prefix only when calling Win32 APIs directly (`PathUtil.ToLongPathForm`). Never show it to users or store it in models.
- The system drive root is `PathUtil.SystemDriveRoot` (for example `C:\`), computed from `Environment.GetEnvironmentVariable("SystemDrive")`. Never hard-code `"C:\"` in code. Rules use the `{SystemDrive}` token.

### 5.5 Logging
- Inject `Serilog.ILogger` via constructors. In tests, pass `Serilog.Core.Logger.None`.
- Use message templates: `_log.Information("Scan finished: {Files} files in {Elapsed}", files, elapsed)`. Never use string interpolation inside log calls.
- Log levels: `Debug` for per-directory detail (off by default), `Information` for milestones, `Warning` for skipped items and recoverable errors, `Error` for failed actions, `Fatal` for crashes.
- **Never** log file *contents*. Paths are allowed.

### 5.6 Comments
- Every public type gets a one-line `/// <summary>`.
- Comment *why*, not *what*. Every safety-related decision gets a comment that references this spec, for example `// §8.4: never traverse junctions`.

---

## 6. Core data model

All types in this section live in `src/StoragePilot.Core/Model/`, namespace `StoragePilot.Core.Model`. **Copy these definitions exactly.** You may add private helpers, but do not remove or rename members.

### 6.1 `Category.cs`
```csharp
namespace StoragePilot.Core.Model;

/// <summary>What kind of content a folder or file is. Drives treemap colors and plan grouping.</summary>
public enum Category : byte
{
    Other = 0,
    WindowsSystem = 1,
    Applications = 2,
    ManagedContent = 3,      // ConfigMgr, Intune, Windows Update, Delivery Optimization, Patch My PC
    CachesTemp = 4,
    UpgradeLeftovers = 5,    // Windows.old, $WINDOWS.~BT, $Windows.~WS, ESD, $GetCurrent
    UserDocuments = 6,
    Media = 7,
    InstallersArchives = 8,
    CloudSync = 9,           // OneDrive folders
    MailData = 10,           // .ost / .pst
    VirtualDisks = 11,
    Developer = 12,
    AppData = 13,
    SystemFiles = 14,        // pagefile.sys, hiberfil.sys, swapfile.sys
}
```

### 6.2 `NodeFlags.cs`
```csharp
namespace StoragePilot.Core.Model;

/// <summary>State flags for a directory node.</summary>
[Flags]
public enum NodeFlags
{
    None = 0,
    AccessDenied = 1 << 0,            // could not open the directory
    Vanished = 1 << 1,                // deleted while scanning
    EnumerationError = 1 << 2,        // other error while listing
    ReparsePointNotFollowed = 1 << 3, // junction / symlink / mount point: shown, not traversed
    CloudFolder = 1 << 4,             // OneDrive (cloud files) placeholder folder: traversed
    Removed = 1 << 5,                 // removed by a cleanup or manual delete after the scan
}

/// <summary>State flags for a file record.</summary>
[Flags]
public enum FileFlags : byte
{
    None = 0,
    HardLinkDuplicate = 1 << 0,  // another link to this file was counted first (§8.8)
    CloudOnlineOnly = 1 << 1,    // OneDrive online-only (RECALL_ON_DATA_ACCESS or OFFLINE)
    CloudPinned = 1 << 2,        // "Always keep on this device"
    Removed = 1 << 3,            // removed after the scan
    ReparsePoint = 1 << 4,       // file is a reparse point (symlink file, app execution alias, …)
}
```

### 6.3 `FileRecord.cs`
```csharp
namespace StoragePilot.Core.Model;

/// <summary>Compact per-file record. Stored in arrays on DirectoryNode to keep memory low (NFR-02).</summary>
public struct FileRecord
{
    public string Name;               // file name only, never a path
    public long Logical;              // EndOfFile in bytes
    public long Allocated;            // AllocationSize in bytes ("size on disk")
    public long CreationFileTime;     // FILETIME UTC (100 ns since 1601-01-01); 0 = unknown
    public long LastWriteFileTime;    // FILETIME UTC; 0 = unknown
    public long FileId;               // NTFS file reference number; equal for all hard links of one file
    public uint Attributes;           // raw FILE_ATTRIBUTE_* bits
    public ushort ExtensionId;        // index into ExtensionTable; 0 = no extension
    public Category Category;
    public FileFlags Flags;

    /// <summary>Size on disk counted toward totals. 0 for hard-link duplicates and removed files.</summary>
    public readonly long AttributedAllocated =>
        (Flags & (FileFlags.HardLinkDuplicate | FileFlags.Removed)) != 0 ? 0 : Allocated;

    /// <summary>Logical size counted toward totals. 0 for hard-link duplicates and removed files.</summary>
    public readonly long AttributedLogical =>
        (Flags & (FileFlags.HardLinkDuplicate | FileFlags.Removed)) != 0 ? 0 : Logical;

    /// <summary>Age reference: the newer of creation and last-write time (§12.5).</summary>
    public readonly long NewestTimestamp => Math.Max(CreationFileTime, LastWriteFileTime);
}
```
**Why FILETIME longs instead of `DateTime`:** they come straight from the API with no conversion cost. Convert for display only, with `DateTime.FromFileTimeUtc(value)` when `value > 0`.

### 6.4 `DirectoryNode.cs`
```csharp
namespace StoragePilot.Core.Model;

/// <summary>A folder in the scan tree.</summary>
public sealed class DirectoryNode
{
    private Dictionary<string, DirectoryNode>? _childIndex;

    public DirectoryNode(string name, DirectoryNode? parent, uint attributes, uint reparseTag,
                         long creationFileTime, long lastWriteFileTime)
    {
        Name = name;
        Parent = parent;
        Depth = parent is null ? 0 : parent.Depth + 1;
        Attributes = attributes;
        ReparseTag = reparseTag;
        CreationFileTime = creationFileTime;
        LastWriteFileTime = lastWriteFileTime;
    }

    /// <summary>The scan root path for the root ("C:\" in the app, a sandbox folder in tests); otherwise the folder name only.</summary>
    public string Name { get; }
    public DirectoryNode? Parent { get; }
    public int Depth { get; }
    public uint Attributes { get; }
    public uint ReparseTag { get; }
    public long CreationFileTime { get; }
    public long LastWriteFileTime { get; }

    /// <summary>Written only by the scanner worker that enumerated this directory (§8.5).</summary>
    public List<DirectoryNode> Children { get; } = new();

    /// <summary>Written only by the scanner worker that enumerated this directory (§8.5).</summary>
    public FileRecord[] Files { get; set; } = Array.Empty<FileRecord>();

    public NodeFlags Flags { get; set; }
    public Category Category { get; set; }

    // ---- Aggregates: written ONLY by Aggregator (§8.10) and ScanResult.ApplyRemoval (§6.8). ----
    public long TotalAllocated { get; set; }
    public long TotalLogical { get; set; }
    public long OwnAllocated { get; set; }
    public long FileCount { get; set; }
    public long DirCount { get; set; }
    public long NewestWriteFileTime { get; set; }

    public bool IsRoot => Parent is null;

    /// <summary>Builds the full path by walking up to the root. Example: "C:\Windows\Temp".</summary>
    public string GetFullPath()
    {
        if (Parent is null)
        {
            return Name;
        }

        var parts = new string[Depth];
        DirectoryNode node = this;
        for (int i = Depth - 1; i >= 0; i--)
        {
            parts[i] = node.Name;
            node = node.Parent!; // non-null: Depth counts the ancestors
        }

        // A drive root ("C:\") already ends with '\'. A test sandbox root ("C:\...\SPTests\abc") does not.
        string rest = string.Join('\\', parts);
        return node.Name.EndsWith('\\') ? node.Name + rest : node.Name + "\\" + rest;
    }

    /// <summary>Finds a direct child folder by name (case-insensitive). Call only after the scan completes.</summary>
    public DirectoryNode? FindChild(string name)
    {
        if (Children.Count <= 32)
        {
            foreach (DirectoryNode child in Children)
            {
                if (string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return child;
                }
            }

            return null;
        }

        _childIndex ??= BuildIndex();
        return _childIndex.TryGetValue(name, out DirectoryNode? found) ? found : null;
    }

    /// <summary>Must be called whenever Children changes after the scan.</summary>
    internal void InvalidateChildIndex() => _childIndex = null;

    private Dictionary<string, DirectoryNode> BuildIndex()
    {
        var index = new Dictionary<string, DirectoryNode>(Children.Count, StringComparer.OrdinalIgnoreCase);
        foreach (DirectoryNode child in Children)
        {
            index.TryAdd(child.Name, child);
        }

        return index;
    }
}
```

### 6.5 `NodeRef.cs`
```csharp
namespace StoragePilot.Core.Model;

public enum NodeKind : byte { Directory, File, FreeSpace, Unaccounted }

/// <summary>Points at a directory, a file (directory + index), or a pseudo block. Value type, cheap to copy.</summary>
public readonly record struct NodeRef(NodeKind Kind, DirectoryNode? Directory, int FileIndex)
{
    public static NodeRef ForDirectory(DirectoryNode directory) => new(NodeKind.Directory, directory, -1);
    public static NodeRef ForFile(DirectoryNode parent, int fileIndex) => new(NodeKind.File, parent, fileIndex);
    public static NodeRef FreeSpace { get; } = new(NodeKind.FreeSpace, null, -1);
    public static NodeRef Unaccounted { get; } = new(NodeKind.Unaccounted, null, -1);

    public bool IsDirectory => Kind == NodeKind.Directory && Directory is not null;
    public bool IsFile => Kind == NodeKind.File && Directory is not null && FileIndex >= 0;

    public FileRecord GetFile() => IsFile ? Directory!.Files[FileIndex] : throw new InvalidOperationException("Not a file.");

    public string GetName() => Kind switch
    {
        NodeKind.Directory => Directory!.Name,
        NodeKind.File => Directory!.Files[FileIndex].Name,
        NodeKind.FreeSpace => "Free space",
        _ => "Unknown space",
    };

    public string? GetFullPath() => Kind switch
    {
        NodeKind.Directory => Directory!.GetFullPath(),
        NodeKind.File => Path.Join(Directory!.GetFullPath(), Directory.Files[FileIndex].Name),
        _ => null,
    };
}
```
Equality is generated by `record struct`. `DirectoryNode` does not override `Equals`, so it compares by reference. That is what we want.

### 6.6 `ExtensionTable.cs` and `ExtensionStat.cs`
```csharp
namespace StoragePilot.Core.Model;

/// <summary>Maps lower-case extensions (".dll") to small ids. Thread-safe for concurrent GetOrAdd during scans.</summary>
public sealed class ExtensionTable
{
    public const ushort NoExtensionId = 0;
    private const int MaxExtensionLength = 16;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ushort> _ids =
        new(StringComparer.Ordinal);
    private readonly List<string> _names = new() { string.Empty };
    private readonly object _gate = new();

    public int Count { get { lock (_gate) { return _names.Count; } } }

    public string GetName(ushort id) { lock (_gate) { return id < _names.Count ? _names[id] : string.Empty; } }

    /// <summary>Returns the id for a file name's extension. Never throws.</summary>
    public ushort GetOrAddForFileName(string fileName)
    {
        string key = GetExtensionKey(fileName);
        if (key.Length == 0) return NoExtensionId;
        if (_ids.TryGetValue(key, out ushort existing)) return existing;

        lock (_gate)
        {
            if (_ids.TryGetValue(key, out existing)) return existing;
            if (_names.Count >= ushort.MaxValue) return NoExtensionId; // overflow: treat as no extension
            ushort id = (ushort)_names.Count;
            _names.Add(key);
            _ids[key] = id;
            return id;
        }
    }

    /// <summary>".DLL" → ".dll". No dot, leading dot only ("." files), trailing dot, or length over 16 → "".</summary>
    public static string GetExtensionKey(string fileName)
    {
        int dot = fileName.LastIndexOf('.');
        if (dot <= 0 || dot == fileName.Length - 1) return string.Empty;
        int length = fileName.Length - dot;
        if (length > MaxExtensionLength) return string.Empty;
        return fileName.Substring(dot).ToLowerInvariant();
    }
}

/// <summary>Totals for one extension across the scan.</summary>
public sealed record ExtensionStat(ushort Id, string Extension, long Bytes, long FileCount);
```
(Put `ExtensionStat` in its own file, `ExtensionStat.cs`, per G-21.)

### 6.7 `VolumeInfo.cs`
```csharp
namespace StoragePilot.Core.Model;

/// <summary>Capacity snapshot of the scanned volume.</summary>
public sealed record VolumeInfo(string RootPath, string FileSystem, string Label, long TotalBytes, long FreeBytes)
{
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double FreePercent => TotalBytes <= 0 ? 0 : FreeBytes * 100.0 / TotalBytes;

    /// <summary>Reads live values. Use DriveInfo.TotalFreeSpace (volume free), NOT AvailableFreeSpace (quota-limited).</summary>
    public static VolumeInfo Read(string rootPath)
    {
        var drive = new DriveInfo(rootPath);
        return new VolumeInfo(rootPath, drive.DriveFormat, drive.VolumeLabel, drive.TotalSize, drive.TotalFreeSpace);
    }
}
```

### 6.8 `ScanResult.cs`
```csharp
namespace StoragePilot.Core.Model;

/// <summary>Everything a scan produced. Immutable after post-processing except ApplyRemoval and IsStale.</summary>
public sealed class ScanResult
{
    public required DirectoryNode Root { get; init; }
    public required VolumeInfo Volume { get; init; }
    public required ExtensionTable Extensions { get; init; }
    public required IReadOnlyList<ExtensionStat> ExtensionStats { get; init; }
    public required DateTime StartedUtc { get; init; }
    public required TimeSpan Duration { get; init; }
    public required bool WasElevated { get; init; }
    public required bool HardLinksResolved { get; init; }
    public required long FilesScanned { get; init; }
    public required long DirectoriesScanned { get; init; }
    public required long AccessDeniedCount { get; init; }
    public required long ErrorCount { get; init; }
    public required IReadOnlyList<string> AccessDeniedPaths { get; init; } // first 500 only

    /// <summary>Set to true after any cleanup or manual delete (FR-CLN-11).</summary>
    public bool IsStale { get; set; }

    /// <summary>Used space the scan could not attribute (FR-SCN-10). Never negative.</summary>
    public long UnaccountedBytes => Math.Max(0, Volume.UsedBytes - Root.TotalAllocated);

    /// <summary>Finds a directory by full path. Returns null if not in the tree.</summary>
    public DirectoryNode? FindDirectory(string fullPath) { /* see rules below */ throw new NotImplementedException(); }

    /// <summary>Finds a file or directory by full path.</summary>
    public NodeRef? FindNode(string fullPath) { throw new NotImplementedException(); }

    /// <summary>Marks a node removed and subtracts its sizes from all ancestors.</summary>
    public void ApplyRemoval(NodeRef node) { throw new NotImplementedException(); }
}
```
Implementation rules:
- `FindDirectory`: normalize with `PathUtil.Normalize`. If `PathUtil.PathEquals(normalized, Root.Name)`, return `Root`. If `!PathUtil.IsSameOrUnder(normalized, Root.Name)`, return `null`. Otherwise take the remainder (`normalized.Substring(Root.Name.Length)`), split it on `'\\'` with `StringSplitOptions.RemoveEmptyEntries`, and walk `FindChild` per segment. Return `null` at the first miss. This must work both for a drive root (`C:\`) and for a root without a trailing backslash (a test sandbox).
- `FindNode`: try `FindDirectory`. If that fails, find the parent directory and search its `Files` for the name (`OrdinalIgnoreCase`).
- `ApplyRemoval` (file): set `Flags |= FileFlags.Removed` on that array element (`dir.Files[i].Flags |= …`; the array element is a struct, so modify it in place through the array index, not a copy). Then subtract the file's *previous* `AttributedAllocated` and `AttributedLogical` from `dir` and every ancestor's `TotalAllocated` / `TotalLogical`, subtract it from `OwnAllocated` of `dir`, and decrement `FileCount` up the chain.
- `ApplyRemoval` (directory): remove it from `Parent.Children`, call `Parent.InvalidateChildIndex()`, set `Flags |= Removed`, and subtract its totals (`TotalAllocated`, `TotalLogical`, `FileCount`, `DirCount + 1`) from every ancestor.
- Always set `IsStale = true`.

---

## 7. Native interop

All P/Invoke declarations live in `src/StoragePilot.Core/Native/NativeMethods.cs` (namespace `StoragePilot.Core.Native`, class `internal static partial class NativeMethods`). Constants live in `Win32Constants.cs`. **Copy these declarations exactly.** Every declaration uses `DllImport` with `ExactSpelling = true`. Use `SetLastError = true` where shown and read errors with `Marshal.GetLastPInvokeError()`.

The analyzer may suggest converting to `LibraryImport` (SYSLIB1054). That suggestion is informational. **DO NOT** convert, and do not suppress it globally. If it appears as a warning that fails the build, add `[System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "SYSLIB1054")]` on the `NativeMethods` class only. This is the one allowed local suppression.

### 7.1 `Win32Constants.cs`
```csharp
namespace StoragePilot.Core.Native;

internal static class Win32Constants
{
    // Access rights
    public const uint FILE_LIST_DIRECTORY = 0x0001;
    public const uint FILE_READ_ATTRIBUTES = 0x0080;
    public const uint FILE_WRITE_ATTRIBUTES = 0x0100;

    // Share modes
    public const uint FILE_SHARE_READ = 0x1;
    public const uint FILE_SHARE_WRITE = 0x2;
    public const uint FILE_SHARE_DELETE = 0x4;
    public const uint FILE_SHARE_ALL = FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE;

    // Creation / flags
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    public const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;

    // FILE_INFO_BY_HANDLE_CLASS
    public const int FileAttributeTagInfo = 9;
    public const int FileIdBothDirectoryInfo = 10;

    // File attributes
    public const uint FILE_ATTRIBUTE_READONLY = 0x1;
    public const uint FILE_ATTRIBUTE_HIDDEN = 0x2;
    public const uint FILE_ATTRIBUTE_SYSTEM = 0x4;
    public const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    public const uint FILE_ATTRIBUTE_ARCHIVE = 0x20;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    public const uint FILE_ATTRIBUTE_TEMPORARY = 0x100;
    public const uint FILE_ATTRIBUTE_SPARSE_FILE = 0x200;
    public const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
    public const uint FILE_ATTRIBUTE_COMPRESSED = 0x800;
    public const uint FILE_ATTRIBUTE_OFFLINE = 0x1000;
    public const uint FILE_ATTRIBUTE_RECALL_ON_OPEN = 0x40000;
    public const uint FILE_ATTRIBUTE_PINNED = 0x80000;
    public const uint FILE_ATTRIBUTE_UNPINNED = 0x100000;
    public const uint FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS = 0x400000;

    // Reparse tags
    public const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;   // junctions and volume mount points
    public const uint IO_REPARSE_TAG_SYMLINK = 0xA000000C;
    public const uint IO_REPARSE_TAG_CLOUD = 0x9000001A;         // base cloud tag (OneDrive etc.)
    public const uint IO_REPARSE_TAG_CLOUD_MASK = 0xFFFF0FFF;    // (tag & mask) == IO_REPARSE_TAG_CLOUD for CLOUD_1..CLOUD_F
    public const uint IO_REPARSE_TAG_APPEXECLINK = 0x8000001B;
    public const uint IO_REPARSE_TAG_PROJFS = 0x9000001C;
    public const uint IO_REPARSE_TAG_WOF = 0x80000017;
    public const uint IO_REPARSE_TAG_DEDUP = 0x80000013;

    // Win32 errors
    public const int ERROR_SUCCESS = 0;
    public const int ERROR_FILE_NOT_FOUND = 2;
    public const int ERROR_PATH_NOT_FOUND = 3;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_NO_MORE_FILES = 18;
    public const int ERROR_SHARING_VIOLATION = 32;
    public const int ERROR_NOT_ALL_ASSIGNED = 1300;
    public const int ERROR_CANCELLED = 1223;

    // Recycle bin
    public const uint SHERB_NOCONFIRMATION = 0x1;
    public const uint SHERB_NOPROGRESSUI = 0x2;
    public const uint SHERB_NOSOUND = 0x4;
    public const int E_UNEXPECTED = unchecked((int)0x8000FFFF); // returned when the bin is already empty

    // SHFileOperation
    public const uint FO_DELETE = 0x0003;
    public const ushort FOF_SILENT = 0x0004;
    public const ushort FOF_NOCONFIRMATION = 0x0010;
    public const ushort FOF_ALLOWUNDO = 0x0040;
    public const ushort FOF_NOERRORUI = 0x0400;
    public const ushort FOF_WANTNUKEWARNING = 0x4000;

    // Cloud files
    public const int CF_PIN_STATE_UNPINNED = 2;
    public const int CF_SET_PIN_FLAG_NONE = 0;

    // WTS
    public const int WTS_CURRENT_SESSION = -1;
    public const int WTSUserName = 5;
    public const int WTSDomainName = 7;

    // Token privileges
    public const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
    public const uint TOKEN_QUERY = 0x0008;
    public const uint SE_PRIVILEGE_ENABLED = 0x00000002;

    // Shell
    public const uint SHGFI_TYPENAME = 0x400;
    public const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    public const uint SHOP_FILEPATH = 0x2;
}
```

### 7.2 `NativeMethods.cs`
```csharp
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace StoragePilot.Core.Native;

internal static partial class NativeMethods
{
    // ---------- kernel32 ----------
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    internal static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetFileInformationByHandleEx(
        SafeFileHandle hFile, int fileInformationClass, byte[] lpFileInformation, uint dwBufferSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetFileAttributesW(string lpFileName, uint dwFileAttributes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes); // tests only

    // ---------- shell32 ----------
    [StructLayout(LayoutKind.Sequential)] // default packing is correct for x64 and ARM64 (cbSize = 24)
    internal struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int SHQueryRecycleBinW(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int SHEmptyRecycleBinW(IntPtr hwnd, string pszRootPath, uint dwFlags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;   // MUST end with "\0" (double-null terminated)
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int SHFileOperationW(ref SHFILEOPSTRUCTW lpFileOp);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int SHGetKnownFolderPath(in Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SHFILEINFOW
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern IntPtr SHGetFileInfoW(string pszPath, uint dwFileAttributes, ref SHFILEINFOW psfi, uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SHObjectProperties(IntPtr hwnd, uint shopObjectType, string pszObjectName, string? pszPropertyPage);

    // Added in Phase 5 for ShellService.OpenFolderAndSelect (no explorer.exe command line, G-11).
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern IntPtr ILCreateFromPathW(string pszPath);

    [DllImport("shell32.dll", ExactSpelling = true)]
    internal static extern void ILFree(IntPtr pidl);

    [DllImport("shell32.dll", ExactSpelling = true)]
    internal static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint dwFlags);

    // ---------- cldapi (cloud files) ----------
    [DllImport("cldapi.dll", ExactSpelling = true)]
    internal static extern int CfSetPinState(SafeFileHandle fileHandle, int pinState, int pinFlags, IntPtr overlapped);

    // ---------- wtsapi32 ----------
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool WTSQuerySessionInformationW(IntPtr hServer, int sessionId, int wtsInfoClass, out IntPtr ppBuffer, out int pBytesReturned);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    internal static extern void WTSFreeMemory(IntPtr pMemory);

    // ---------- advapi32 (privileges) ----------
    [StructLayout(LayoutKind.Sequential)]
    internal struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TOKEN_PRIVILEGES_SINGLE
    {
        public uint PrivilegeCount;   // always 1
        public LUID Luid;
        public uint Attributes;
    }

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out SafeAccessTokenHandle tokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool LookupPrivilegeValueW(string? lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle tokenHandle, [MarshalAs(UnmanagedType.Bool)] bool disableAllPrivileges,
        ref TOKEN_PRIVILEGES_SINGLE newState, uint bufferLength, IntPtr previousState, IntPtr returnLength);
}
```
`SafeAccessTokenHandle` is in `Microsoft.Win32.SafeHandles` (available in .NET on Windows).

### 7.3 `RawEntry.cs`
```csharp
namespace StoragePilot.Core.Native;

/// <summary>One directory entry as returned by the OS, before it becomes a DirectoryNode or FileRecord.</summary>
internal readonly record struct RawEntry(
    string Name, uint Attributes, uint ReparseTag, long Logical, long Allocated,
    long CreationFileTime, long LastWriteFileTime, long FileId)
{
    public bool IsDirectory => (Attributes & Win32Constants.FILE_ATTRIBUTE_DIRECTORY) != 0;
    public bool IsReparsePoint => (Attributes & Win32Constants.FILE_ATTRIBUTE_REPARSE_POINT) != 0;
}
```

### 7.4 `DirectoryEnumerator.cs`, the fast directory listing
We list directories with `GetFileInformationByHandleEx(FileIdBothDirectoryInfo)`. One call returns many entries, including **size, size on disk, attributes, times, and file ID**, without opening any file.

**`FILE_ID_BOTH_DIR_INFO` byte layout** (x64 and ARM64; entries are 8-byte aligned):

| Offset | Size | Field | Use |
|---|---|---|---|
| 0 | 4 | `NextEntryOffset` | bytes to the next entry; 0 = last entry in this buffer |
| 4 | 4 | `FileIndex` | ignore |
| 8 | 8 | `CreationTime` | FILETIME |
| 16 | 8 | `LastAccessTime` | ignore (unreliable) |
| 24 | 8 | `LastWriteTime` | FILETIME |
| 32 | 8 | `ChangeTime` | ignore |
| 40 | 8 | `EndOfFile` | logical size |
| 48 | 8 | `AllocationSize` | size on disk |
| 56 | 4 | `FileAttributes` | attributes |
| 60 | 4 | `FileNameLength` | name length in **bytes** (not chars) |
| 64 | 4 | `EaSize` | **for reparse points this holds the reparse tag** |
| 68 | 1 | `ShortNameLength` | ignore |
| 70 | 24 | `ShortName[12]` | ignore |
| 96 | 8 | `FileId` | file reference number |
| 104 | n | `FileName` | UTF-16, **not** null-terminated |

```csharp
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static StoragePilot.Core.Native.Win32Constants;

namespace StoragePilot.Core.Native;

internal enum EnumStatus { Ok, AccessDenied, NotFound, Error }

/// <summary>Lists one directory (non-recursive) using GetFileInformationByHandleEx.</summary>
internal static class DirectoryEnumerator
{
    public const int BufferSize = 64 * 1024;

    /// <param name="path">Normalized Win32 path, e.g. "C:\Users". NOT prefixed.</param>
    /// <param name="buffer">Reusable buffer of exactly BufferSize bytes, one per thread.</param>
    /// <param name="results">Cleared, then filled with entries (never "." or "..").</param>
    /// <param name="names">Phase 10: the scan's NamePool (§8.3), so equal names share one string. Null = a new string per entry.</param>
    public static EnumStatus Enumerate(string path, byte[] buffer, List<RawEntry> results, out int win32Error,
                                       Scanning.NamePool? names = null)
    {
        results.Clear();
        using SafeFileHandle handle = NativeMethods.CreateFileW(
            Safety.PathUtil.ToLongPathForm(path),
            FILE_LIST_DIRECTORY,
            FILE_SHARE_ALL,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS, // required to open a directory; with SeBackupPrivilege it also bypasses ACLs
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            win32Error = Marshal.GetLastPInvokeError();
            return MapError(win32Error);
        }

        while (true)
        {
            if (!NativeMethods.GetFileInformationByHandleEx(handle, FileIdBothDirectoryInfo, buffer, (uint)buffer.Length))
            {
                win32Error = Marshal.GetLastPInvokeError();
                if (win32Error == ERROR_NO_MORE_FILES)
                {
                    win32Error = ERROR_SUCCESS;
                    return EnumStatus.Ok;
                }

                return MapError(win32Error);
            }

            ParseBuffer(buffer, results, names);
        }
    }

    private static void ParseBuffer(byte[] buffer, List<RawEntry> results, Scanning.NamePool? names)
    {
        ReadOnlySpan<byte> all = buffer;
        int offset = 0;
        while (true)
        {
            ReadOnlySpan<byte> e = all.Slice(offset);
            uint next = BinaryPrimitives.ReadUInt32LittleEndian(e);
            long creation = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(8));
            long lastWrite = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(24));
            long endOfFile = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(40));
            long allocation = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(48));
            uint attributes = BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(56));
            int nameBytes = (int)BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(60));
            uint eaSize = BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(64));
            long fileId = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(96));
            ReadOnlySpan<char> chars = MemoryMarshal.Cast<byte, char>(e.Slice(104, nameBytes));
            string name = names is null ? new string(chars) : names.Get(chars);

            if (name != "." && name != "..")
            {
                uint tag = (attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0 ? eaSize : 0;
                results.Add(new RawEntry(name, attributes, tag, endOfFile, allocation,
                    Math.Max(0, creation), Math.Max(0, lastWrite), fileId));
            }

            if (next == 0)
            {
                break;
            }

            offset += (int)next;
        }
    }

    private static EnumStatus MapError(int error) => error switch
    {
        ERROR_ACCESS_DENIED => EnumStatus.AccessDenied,
        ERROR_FILE_NOT_FOUND or ERROR_PATH_NOT_FOUND => EnumStatus.NotFound,
        _ => EnumStatus.Error,
    };
}
```
DO:
- Allocate **one** 64 KB buffer per scanner worker and reuse it.
- Dispose the handle (`using`) before the method returns, even on error.

DO NOT:
- Use `FILE_FLAG_OPEN_REPARSE_POINT` when opening a directory for listing. We decide *before* opening whether a directory may be traversed (§8.4), and cloud folders must be listed through the cloud filter.
- Use `FindFirstFileW` / `Directory.EnumerateFiles` in the scanner. They don't return size on disk or file IDs.
- Read `LastAccessTime`. It is often disabled or stale.

If a reparse point reports `tag == 0` (rare), call `ReadReparseTag(fullPath)`. Signature, in `DirectoryEnumerator`:
```csharp
/// <returns>The reparse tag, or 0 if it could not be read (treat 0 as non-traversable).</returns>
public static uint ReadReparseTag(string fullPath)
```
It opens the entry (through `PathUtil.ToLongPathForm`) with `FILE_READ_ATTRIBUTES` and `FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT`, and calls `GetFileInformationByHandleEx(FileAttributeTagInfo)` (struct: `uint FileAttributes; uint ReparseTag;`, 8 bytes). If that fails too, treat the entry as a **non-traversable** reparse point.

### 7.5 `PrivilegeHelper.cs`
```csharp
namespace StoragePilot.Core.Native;

/// <summary>Enables SeBackupPrivilege for the current process when elevated (FR-SCN-11).</summary>
internal static class PrivilegeHelper
{
    /// <returns>true if the privilege is now enabled.</returns>
    public static bool TryEnableBackupPrivilege(Serilog.ILogger log)
    {
        // 1. OpenProcessToken(Process.GetCurrentProcess().Handle, TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token)
        // 2. LookupPrivilegeValueW(null, "SeBackupPrivilege", out luid)
        // 3. var tp = new TOKEN_PRIVILEGES_SINGLE { PrivilegeCount = 1, Luid = luid, Attributes = SE_PRIVILEGE_ENABLED };
        //    AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero)
        // 4. AdjustTokenPrivileges returns true even when the privilege was NOT assigned.
        //    You MUST also check Marshal.GetLastPInvokeError() != ERROR_NOT_ALL_ASSIGNED.
        // 5. Dispose the token handle. Log the outcome at Information level.
        throw new NotImplementedException();
    }
}
```
Call it **only** when the process is elevated, once, before scanning. **DO NOT** enable `SeRestorePrivilege`, `SeTakeOwnershipPrivilege`, or any other privilege.

---

## 8. Scanner

Namespace `StoragePilot.Core.Scanning`. Requirements: FR-SCN-01 … FR-SCN-13, NFR-01, NFR-02.

### 8.1 Pipeline overview
```
ScanAsync
 ├─ 1. Read VolumeInfo (before)            VolumeInfo.Read(root)
 ├─ 2. If elevated: enable SeBackupPrivilege PrivilegeHelper (§7.5)
 ├─ 3. Parallel enumeration                N workers pull directories from a Channel (§8.3)
 ├─ 4. Post-processing (single thread, in this exact order):
 │     a. TreeSorter.SortByName            deterministic order (§8.9)
 │     b. HardLinkResolver.Resolve         only if FileSystem == "NTFS" (§8.8)
 │     c. ClassificationRules.Create +     categories (§9). Rules are built HERE, because they need the
 │        Classifier.Classify              profile folders found by the scan (children of {UsersRoot})
 │     d. Aggregator.Aggregate             totals (§8.10)
 │     e. ExtensionStatsBuilder.Build      per-extension totals (§8.11)
 │     f. Read VolumeInfo (after)          used for UnaccountedBytes
 └─ 5. Return ScanResult
```

### 8.2 Options, progress and counters
```csharp
namespace StoragePilot.Core.Scanning;

/// <summary>Inputs for one scan.</summary>
public sealed class ScanOptions
{
    public required string RootPath { get; init; }                  // PathUtil.SystemDriveRoot, e.g. "C:\"
    public required bool IsElevated { get; init; }
    public required IKnownPaths KnownPaths { get; init; }             // used to build ClassificationRules after enumeration (§9.2)
    public IReadOnlyList<string> OneDriveRoots { get; init; } = [];   // optional; OneDrive folders are also detected by name (§9.2.3)
    public int WorkerCount { get; init; } = Math.Clamp(Environment.ProcessorCount, 2, 8);
}

/// <summary>Snapshot sent to the UI at most 10 times per second.</summary>
public sealed record ScanProgress(
    long Files, long Directories, long AllocatedBytes, long AccessDenied,
    string CurrentPath, TimeSpan Elapsed, long VolumeUsedBytes)
{
    /// <summary>0..0.99. Allocated-so-far divided by used space (FR-SCN in SCR-02).</summary>
    public double Fraction => VolumeUsedBytes <= 0 ? 0 : Math.Min(0.99, (double)AllocatedBytes / VolumeUsedBytes);
}

/// <summary>Shared mutable counters. Fields (not properties) so Interlocked can use them.</summary>
internal sealed class ScanCounters
{
    public long Files;
    public long Directories;
    public long AllocatedBytes;
    public long AccessDenied;
    public long Errors;
    public int Pending;                 // directories queued or in progress
    public volatile string CurrentPath = string.Empty;
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> AccessDeniedPaths = new();
    private int _deniedRecorded;

    public void RecordDenied(string path)
    {
        if (Interlocked.Increment(ref _deniedRecorded) <= 500)
        {
            AccessDeniedPaths.Enqueue(path);
        }
    }
}
```

### 8.3 Parallel enumeration algorithm
The scanner uses a `System.Threading.Channels.Channel<DirectoryNode>` as a work queue plus a **pending counter** to know when all work is done.

```csharp
public sealed class Scanner
{
    private readonly Serilog.ILogger _log;

    public Scanner(Serilog.ILogger log) => _log = log;

    public async Task<ScanResult> ScanAsync(ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        DateTime startedUtc = DateTime.UtcNow;
        VolumeInfo volumeBefore = VolumeInfo.Read(options.RootPath);
        if (options.IsElevated)
        {
            PrivilegeHelper.TryEnableBackupPrivilege(_log);
        }

        var root = new DirectoryNode(options.RootPath, null, Win32Constants.FILE_ATTRIBUTE_DIRECTORY, 0, 0, 0);
        var extensions = new ExtensionTable();
        var counters = new ScanCounters { Pending = 1 };   // 1 = the root, written below
        var channel = Channel.CreateUnbounded<DirectoryNode>(
            new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });
        channel.Writer.TryWrite(root);
        var names = new NamePool();   // Phase 10: one per scan, shared by the workers, dropped after the scan

        using var progressCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task progressTask = ReportProgressLoopAsync(counters, volumeBefore.UsedBytes, stopwatch, progress, progressCts.Token);

        var workers = new Task[options.WorkerCount];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = Task.Run(() => WorkerLoopAsync(channel, counters, extensions, names, cancellationToken), cancellationToken);
        }

        try
        {
            await Task.WhenAll(workers).ConfigureAwait(false); // throws OperationCanceledException on cancel
        }
        finally
        {
            progressCts.Cancel();
            try { await progressTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await Task.Run(
            () => PostProcess(root, extensions, counters, options, startedUtc, stopwatch),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task WorkerLoopAsync(Channel<DirectoryNode> channel, ScanCounters counters,
                                       ExtensionTable extensions, NamePool names, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[DirectoryEnumerator.BufferSize];   // one per worker, reused
        var entries = new List<RawEntry>(512);
        var files = new List<FileRecord>(512);

        await foreach (DirectoryNode dir in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            try
            {
                ProcessDirectory(dir, buffer, entries, files, channel.Writer, counters, extensions, names);
            }
            catch (Exception ex) // boundary: one bad directory must never stop the scan (G-20: logged)
            {
                dir.Flags |= NodeFlags.EnumerationError;
                Interlocked.Increment(ref counters.Errors);
                _log.Warning(ex, "Unexpected error scanning {Path}", dir.GetFullPath());
            }
            finally
            {
                // Decrement AFTER the children of this directory were queued (they incremented Pending first).
                if (Interlocked.Decrement(ref counters.Pending) == 0)
                {
                    channel.Writer.TryComplete();
                }
            }
        }
    }
}
```

**`Scanning/NamePool.cs` (Phase 10, NFR-02).** Many names repeat across a drive (`index.js`, `LICENSE`, manifest files), and a separate string per entry cost about 88 MB of 379 MB on a 2.0 million-file drive. Sharing one instance per distinct name took the Release app's peak working set from 624–627 MB to 540–552 MB in a prototype, with the same scan and treemap times.
```csharp
namespace StoragePilot.Core.Scanning;

/// <summary>
/// One string instance per distinct file or folder name during a scan (many names repeat: index.js, LICENSE, ...).
/// Thread-safe: 64 shards, each a HashSet locked on its own. Created per scan and dropped after it.
/// </summary>
internal sealed class NamePool
{
    private const int ShardCount = 64;
    private readonly HashSet<string>[] _shards = new HashSet<string>[ShardCount];

    public NamePool()
    {
        for (int i = 0; i < ShardCount; i++)
        {
            _shards[i] = new HashSet<string>(StringComparer.Ordinal);
        }
    }

    /// <summary>The pooled string equal to name (ordinal), creating it on first use.</summary>
    public string Get(ReadOnlySpan<char> name)
    {
        HashSet<string> shard = _shards[(int)((uint)string.GetHashCode(name) % ShardCount)];
        lock (shard)
        {
            HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = shard.GetAlternateLookup<ReadOnlySpan<char>>();
            if (lookup.TryGetValue(name, out string? existing))
            {
                return existing;
            }

            string created = new(name);
            shard.Add(created);
            return created;
        }
    }
}
```
- Equality is **ordinal** (case-sensitive): `Setup.exe` and `setup.exe` stay two strings, so names are never changed, only shared.
- **DO NOT** keep the pool after the scan (it would hold every name for the app's lifetime), make it static, or use `string.Intern` (process-wide and never freed).

`ProcessDirectory` steps (implement exactly):
1. `string path = dir.GetFullPath(); counters.CurrentPath = path;`
2. Call `DirectoryEnumerator.Enumerate(path, buffer, entries, out int error, names)` (`ProcessDirectory` takes `NamePool names` as its last parameter, Phase 10).
3. If the status is not `Ok`:
   - `AccessDenied` → `dir.Flags |= NodeFlags.AccessDenied`, `Interlocked.Increment(ref counters.AccessDenied)`, `counters.RecordDenied(path)`.
   - `NotFound` → `dir.Flags |= NodeFlags.Vanished`.
   - `Error` → `dir.Flags |= NodeFlags.EnumerationError`, increment `Errors`, and log at `Debug` with the Win32 error code.
   - Return.
4. `Interlocked.Increment(ref counters.Directories)`, then `files.Clear()` and `long allocatedHere = 0`.
5. For each entry:
   - **Directory:**
     - If `entry.IsReparsePoint && entry.ReparseTag == 0`, read the real tag with `DirectoryEnumerator.ReadReparseTag(Path.Join(path, entry.Name))` (§7.4). Use 0 on failure.
     - Create `new DirectoryNode(entry.Name, dir, entry.Attributes, tag, entry.CreationFileTime, entry.LastWriteFileTime)` and add it to `dir.Children`.
     - `TraversalPolicy.Decide(attributes, tag)` (§8.4):
       - `Traverse` → `Interlocked.Increment(ref counters.Pending)` **then** `writer.TryWrite(child)`.
       - `TraverseCloud` → set `child.Flags |= NodeFlags.CloudFolder`, then the same as `Traverse`.
       - `DoNotTraverse` → set `child.Flags |= NodeFlags.ReparsePointNotFollowed`. Do **not** queue it.
   - **File:** `files.Add(CreateFileRecord(entry, extensions))` and `allocatedHere += entry.Allocated`.
6. `dir.Files = files.Count == 0 ? Array.Empty<FileRecord>() : files.ToArray();`
7. `Interlocked.Add(ref counters.Files, files.Count); Interlocked.Add(ref counters.AllocatedBytes, allocatedHere);`

`CreateFileRecord`:
```csharp
private static FileRecord CreateFileRecord(in RawEntry e, ExtensionTable extensions)
{
    FileFlags flags = FileFlags.None;
    if ((e.Attributes & (Win32Constants.FILE_ATTRIBUTE_OFFLINE | Win32Constants.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS)) != 0)
        flags |= FileFlags.CloudOnlineOnly;
    if ((e.Attributes & Win32Constants.FILE_ATTRIBUTE_PINNED) != 0)
        flags |= FileFlags.CloudPinned;
    if (e.IsReparsePoint)
        flags |= FileFlags.ReparsePoint;

    return new FileRecord
    {
        Name = e.Name,
        Logical = e.Logical,
        Allocated = e.Allocated,      // keep the reported value even for online-only files (it is real, usually 0)
        CreationFileTime = e.CreationFileTime,
        LastWriteFileTime = e.LastWriteFileTime,
        FileId = e.FileId,
        Attributes = e.Attributes,
        ExtensionId = extensions.GetOrAddForFileName(e.Name),
        Category = Category.Other,    // set by Classifier
        Flags = flags,
    };
}
```

### 8.4 Traversal policy (FR-SCN-04)
```csharp
namespace StoragePilot.Core.Scanning;

internal enum TraversalDecision { Traverse, TraverseCloud, DoNotTraverse }

/// <summary>Decides whether a child directory may be entered. §8.4 is the single source of truth.</summary>
internal static class TraversalPolicy
{
    public static TraversalDecision Decide(uint attributes, uint reparseTag)
    {
        if ((attributes & Win32Constants.FILE_ATTRIBUTE_REPARSE_POINT) == 0)
        {
            return TraversalDecision.Traverse;
        }

        // OneDrive / cloud files folders: tags CLOUD and CLOUD_1..CLOUD_F. Listing them does not download files.
        if ((reparseTag & Win32Constants.IO_REPARSE_TAG_CLOUD_MASK) == Win32Constants.IO_REPARSE_TAG_CLOUD)
        {
            return TraversalDecision.TraverseCloud;
        }

        // Junctions, symlinks, volume mount points, ProjFS, unknown tags: never enter.
        return TraversalDecision.DoNotTraverse;
    }
}
```
Required tests (§22.3): a junction to a parent folder is **not** traversed; a normal folder is traversed; tag `0x9000601A` (CLOUD_6) gives `TraverseCloud`; tag `0xA0000003` gives `DoNotTraverse`; reparse attribute with tag 0 gives `DoNotTraverse`.

### 8.5 Concurrency rules
- A `DirectoryNode`'s `Children` and `Files` are written **only** by the one worker that dequeued that node. No locks are needed for them.
- A worker creates child nodes and adds them to *its own* node's `Children` before queuing them. Children are then processed by any worker, which writes only to the child's own lists.
- Counters are updated **only** with `Interlocked`.
- `ExtensionTable.GetOrAddForFileName` is thread-safe (§6.6).
- **DO NOT** read `Children` / `Files` / aggregates from the UI until `ScanAsync` has returned.
- **DO NOT** call `FindChild` during the scan (its lazy index is not thread-safe).

### 8.6 Progress reporting
```csharp
private static async Task ReportProgressLoopAsync(ScanCounters c, long volumeUsed, Stopwatch sw,
    IProgress<ScanProgress>? progress, CancellationToken token)
{
    if (progress is null) return;
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(150));
    try
    {
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            progress.Report(new ScanProgress(
                Interlocked.Read(ref c.Files), Interlocked.Read(ref c.Directories),
                Interlocked.Read(ref c.AllocatedBytes), Interlocked.Read(ref c.AccessDenied),
                c.CurrentPath, sw.Elapsed, volumeUsed));
        }
    }
    catch (OperationCanceledException) { /* normal end */ }
}
```
**DO NOT** call `progress.Report` per file or per directory. It floods the UI thread.

### 8.7 Error handling summary
| Situation | Behavior |
|---|---|
| Access denied on a directory | Flag `AccessDenied`, count it, record the path (first 500), continue. |
| Directory deleted during scan | Flag `Vanished`, continue silently. |
| Other Win32 error | Flag `EnumerationError`, count it, log at Debug, continue. |
| Unexpected exception in one directory | Flag `EnumerationError`, log at Warning, continue. |
| Cancellation | `OperationCanceledException` propagates out of `ScanAsync`. The partial tree is discarded. |
| Volume not NTFS | Skip hard-link resolution and set `HardLinksResolved = false`. |

### 8.8 Hard links (FR-SCN-05)
Hard links share the same `FileId`. We count each `FileId` once, giving its size to the **first occurrence in a deterministic depth-first, name-sorted walk**. Because `"System32"` sorts before `"WinSxS"`, shared component files are attributed to System32 and WinSxS shows only its exclusive content.

```csharp
namespace StoragePilot.Core.Scanning;

internal static class HardLinkResolver
{
    /// <summary>Marks every non-first occurrence of a FileId as HardLinkDuplicate. Requires TreeSorter first.</summary>
    public static void Resolve(DirectoryNode root, long fileCountHint)
    {
        var seen = new HashSet<long>((int)Math.Min(fileCountHint, 50_000_000));
        var stack = new Stack<DirectoryNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            DirectoryNode dir = stack.Pop();
            FileRecord[] files = dir.Files;
            for (int i = 0; i < files.Length; i++)
            {
                long id = files[i].FileId;
                if (id != 0 && !seen.Add(id))
                {
                    files[i].Flags |= FileFlags.HardLinkDuplicate; // modify the array element in place
                }
            }

            // Push in reverse so children pop in ascending name order (deterministic pre-order DFS).
            for (int c = dir.Children.Count - 1; c >= 0; c--)
            {
                stack.Push(dir.Children[c]);
            }
        }
    }
}
```
**DO NOT** write `var f = files[i]; f.Flags |= …;`. That modifies a *copy* of the struct and does nothing.

### 8.9 `TreeSorter`
`internal static class TreeSorter` with `public static void SortByName(DirectoryNode root)`. Sorts every directory's `Children` by `Name` and every `Files` array by `Name`, both with `StringComparer.OrdinalIgnoreCase`, using an explicit stack. Run it once, right after enumeration. Views sort *copies* by size (§18). They never re-sort the model.

### 8.10 `Aggregator`
```csharp
namespace StoragePilot.Core.Scanning;

internal static class Aggregator
{
    public static void Aggregate(DirectoryNode root)
    {
        // 1) Pre-order list. 2) Walk it backwards: every child is processed before its parent.
        var order = new List<DirectoryNode>();
        var stack = new Stack<DirectoryNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            DirectoryNode d = stack.Pop();
            order.Add(d);
            foreach (DirectoryNode child in d.Children)
            {
                stack.Push(child);
            }
        }

        for (int i = order.Count - 1; i >= 0; i--)
        {
            DirectoryNode d = order[i];
            long ownAllocated = 0, ownLogical = 0, fileCount = 0, dirCount = 0;
            long newest = d.LastWriteFileTime;

            foreach (ref readonly FileRecord f in d.Files.AsSpan())
            {
                if ((f.Flags & FileFlags.Removed) != 0) continue;
                ownAllocated += f.AttributedAllocated;
                ownLogical += f.AttributedLogical;
                fileCount++;
                if (f.LastWriteFileTime > newest) newest = f.LastWriteFileTime;
            }

            long totalAllocated = ownAllocated, totalLogical = ownLogical;
            foreach (DirectoryNode child in d.Children)
            {
                if ((child.Flags & NodeFlags.Removed) != 0) continue;
                totalAllocated += child.TotalAllocated;
                totalLogical += child.TotalLogical;
                fileCount += child.FileCount;
                dirCount += 1 + child.DirCount;
                if (child.NewestWriteFileTime > newest) newest = child.NewestWriteFileTime;
            }

            d.OwnAllocated = ownAllocated;
            d.TotalAllocated = totalAllocated;
            d.TotalLogical = totalLogical;
            d.FileCount = fileCount;
            d.DirCount = dirCount;
            d.NewestWriteFileTime = newest;
        }
    }
}
```

### 8.11 `ExtensionStatsBuilder`
`internal static class ExtensionStatsBuilder` with `public static IReadOnlyList<ExtensionStat> Build(DirectoryNode root, ExtensionTable extensions)`. Walk the tree with an explicit stack.
- Create `long[] bytes` and `long[] counts` of length `extensions.Count`.
- For every file that is not `HardLinkDuplicate` and not `Removed`: `bytes[f.ExtensionId] += f.Allocated; counts[f.ExtensionId]++`.
- Produce `ExtensionStat` for every id with `counts[id] > 0`, sorted by `Bytes` descending. Id 0 is shown as `(no extension)` in the UI.

### 8.12 Performance rules
- Allocate per **directory**, never per **entry**, wherever possible (reuse `entries` and `files` lists).
- Never compute full paths for files during the scan. Directories compute theirs once, when processed.
- Do not log per entry. `Debug` logging per directory is allowed but off by default.
- Expected throughput on NVMe with 8 workers: 50,000–150,000 entries per second.

---

## 9. Classification and colors

Namespace `StoragePilot.Core.Scanning` (`ClassificationRules`, `Classifier`) and `StoragePilot.Core.Treemap` (colors).

### 9.1 How classification works
1. Every directory inherits its parent's category.
2. If the directory's full path is in the **path map**, the mapped category replaces the inherited one (and is inherited by its descendants).
3. **Name rules** apply anywhere under `{UsersRoot}`: a directory named `node_modules` or `.git` becomes `Developer`. A directory flagged `CloudFolder` whose inherited category is `UserDocuments` becomes `CloudSync`.
4. Files take their directory's category, then **file overrides** apply (§9.2.4).

### 9.2 `ClassificationRules`
```csharp
namespace StoragePilot.Core.Scanning;

internal sealed class ClassificationRules
{
    public static ClassificationRules Create(IKnownPaths paths, IEnumerable<string> profileFolderPaths,
                                             IEnumerable<string> oneDriveRoots);
    public string SystemDrive { get; }   // paths.SystemDrive, for the pagefile override (§9.2.4)
    public string UsersRoot { get; }     // paths.UsersRoot, for the name rules (§9.1 step 3)
    public bool TryGetMappedCategory(string fullPath, out Category category);   // path map lookup
}
```
`Create` builds a `Dictionary<string, Category>` with `StringComparer.OrdinalIgnoreCase`. Keys are normalized full paths (`PathUtil.Normalize`). Entries come from §9.2.1, §9.2.2, §9.2.3, and every path in `oneDriveRoots` (`ScanOptions.OneDriveRoots`) as `CloudSync`. The scanner computes `profileFolderPaths` **before** classification by taking the children of the `{UsersRoot}` node, excluding `Public`, `Default`, `Default User` and `All Users`. If the `{UsersRoot}` node is not in the tree (for example a test that scans a folder without one), `profileFolderPaths` is empty.

#### 9.2.1 Absolute path map
| Path | Category |
|---|---|
| `{WinDir}` | WindowsSystem |
| `{WinDir}\Temp` | CachesTemp |
| `{WinDir}\Logs` | CachesTemp |
| `{WinDir}\Minidump` | CachesTemp |
| `{WinDir}\LiveKernelReports` | CachesTemp |
| `{WinDir}\ccmcache` | ManagedContent |
| `{WinDir}\ccmsetup` | ManagedContent |
| `{WinDir}\CCM` | ManagedContent |
| `{WinDir}\IMECache` | ManagedContent |
| `{WinDir}\SoftwareDistribution` | ManagedContent |
| `{WinDir}\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization` | ManagedContent |
| `{ProgramFiles}` | Applications |
| `{ProgramFilesX86}` | Applications |
| `{ProgramFilesX86}\Microsoft Intune Management Extension` | ManagedContent |
| `{ProgramFilesX86}\Tanium` | ManagedContent |
| `{ProgramFilesX86}\BigFix Enterprise` | ManagedContent |
| `{ProgramData}` | Applications |
| `{ProgramData}\PatchMyPC` | ManagedContent |
| `{ProgramData}\Microsoft\Windows\WER` | CachesTemp |
| `{SystemDrive}\Windows.old` | UpgradeLeftovers |
| `{SystemDrive}\$WINDOWS.~BT` | UpgradeLeftovers |
| `{SystemDrive}\$Windows.~WS` | UpgradeLeftovers |
| `{SystemDrive}\ESD` | UpgradeLeftovers |
| `{SystemDrive}\$GetCurrent` | UpgradeLeftovers |
| `{SystemDrive}\$SysReset` | UpgradeLeftovers |
| `{SystemDrive}\$Recycle.Bin` | CachesTemp |
| `{SystemDrive}\System Volume Information` | WindowsSystem |
| `{SystemDrive}\Recovery` | WindowsSystem |
| `{UsersRoot}` | UserDocuments |

#### 9.2.2 Profile-relative map (added once per profile folder `<P>`)
| Relative path under `<P>` | Category |
|---|---|
| `AppData` | AppData |
| `AppData\Local\Temp` | CachesTemp |
| `AppData\Local\CrashDumps` | CachesTemp |
| `AppData\Local\D3DSCache` | CachesTemp |
| `AppData\Local\Microsoft\Windows\WER` | CachesTemp |
| `AppData\Local\Microsoft\Windows\INetCache` | CachesTemp |
| `AppData\Local\Microsoft\Outlook` | MailData |
| `AppData\Local\Packages\MSTeams_8wekyb3d8bbwe\LocalCache` | CachesTemp |
| `AppData\Roaming\Microsoft\Teams` | CachesTemp |
| `AppData\Local\npm-cache` | Developer |
| `AppData\Local\pip\Cache` | Developer |
| `AppData\Local\Yarn\Cache` | Developer |
| `.nuget` | Developer |
| `.gradle` | Developer |
| `.m2` | Developer |

#### 9.2.3 OneDrive folders
For each profile folder, every **direct child** whose name starts with `OneDrive` (`OrdinalIgnoreCase`, e.g. `OneDrive - Contoso`) is added to the map as `CloudSync`.

#### 9.2.4 File overrides (applied in this order; the first match wins)
1. A file directly in `{SystemDrive}` named `pagefile.sys`, `hiberfil.sys` or `swapfile.sys` → `SystemFiles`.
2. Extension `.ost` or `.pst` → `MailData` (any location).
3. Extension in `.vhd .vhdx .avhdx .vmdk .vdi` → `VirtualDisks` (any location except `WindowsSystem`).
4. Only if the file's directory category is `UserDocuments`, `CloudSync` or `Other`:
   - `.jpg .jpeg .png .gif .bmp .heic .tif .tiff .raw .cr2 .nef .mp4 .mov .avi .mkv .wmv .m4v .webm .mp3 .wav .flac .m4a .aac .wma` → `Media`
   - `.exe .msi .msix .msixbundle .appx .appxbundle .zip .7z .rar .iso .img .cab .tar .gz` → `InstallersArchives`

### 9.3 `Classifier.Classify(DirectoryNode root, ClassificationRules rules)`
- Iterative DFS with a stack of `(DirectoryNode node, string fullPath)`. Child path = `fullPath + name` if `fullPath` ends with `\` (a drive root), otherwise `fullPath + "\\" + name`.
- For each directory: `category = parent?.Category ?? Category.Other`. Map lookup override, then name rules (§9.1 step 3). Assign `node.Category`.
- For each file: compute the category per §9.2.4 and assign it **through the array index** (`node.Files[i].Category = …`).

### 9.4 Colors
`ColorPalette` holds base colors as `uint` 0x00RRGGBB. The treemap renderer shades them (§17.4).

| Category | Light & dark base color | Legend label |
|---|---|---|
| WindowsSystem | `#4A78C2` | Windows |
| Applications | `#8E5CC4` | Apps |
| ManagedContent | `#E07B39` | IT-managed content |
| CachesTemp | `#D9B43A` | Caches & temp |
| UpgradeLeftovers | `#C8553D` | Windows upgrade leftovers |
| UserDocuments | `#4FA35A` | Your files |
| Media | `#2BA6A4` | Photos, music & video |
| InstallersArchives | `#A0785A` | Installers & archives |
| CloudSync | `#3FA7E0` | OneDrive |
| MailData | `#5B5FC7` | Outlook data |
| VirtualDisks | `#C04A86` | Virtual disks |
| Developer | `#8AB833` | Developer files |
| AppData | `#B07A9E` | App data |
| SystemFiles | `#6E7781` | Page & hibernation files |
| Other | `#9AA0A6` | Other |
| Free space (pseudo) | light `#E6E6E6`, dark `#3A3A3A` (flat, no cushion) | Free space |
| Unaccounted (pseudo) | `#505050` (flat, no cushion) | Unknown space |

**File-type mode palette** (the 12 largest extensions by bytes, in order): `#4A78C2 #E07B39 #4FA35A #C04A86 #D9B43A #2BA6A4 #8E5CC4 #C8553D #3FA7E0 #8AB833 #A0785A #5B5FC7`. All other extensions: `#8A8F98`.

---

## 10. Environment detection and user resolution

Namespace `StoragePilot.Core.Platform`. Requirements FR-ENV-01 … FR-ENV-04.

### 10.1 Models
```csharp
namespace StoragePilot.Core.Platform;

/// <summary>Everything we know about this device and session.</summary>
public sealed record EnvironmentInfo
{
    public required int OsBuild { get; init; }
    public required int OsUbr { get; init; }
    public required string OsDisplayVersion { get; init; }   // e.g. "24H2"
    public required string OsEdition { get; init; }          // e.g. "Enterprise"
    public required string ComputerName { get; init; }
    public required bool IsElevated { get; init; }
    public required string ProcessUserName { get; init; }    // "CONTOSO\adm-sam"
    public required string ProcessUserSid { get; init; }
    public required InteractiveUser? InteractiveUser { get; init; }
    public required ManagementSignals Management { get; init; }
    public required IReadOnlyList<UserProfileInfo> Profiles { get; init; }
    public required IReadOnlyList<OneDriveAccount> OneDriveAccounts { get; init; } // interactive user only
    public required bool CleanmgrAvailable { get; init; }

    /// <summary>True when an admin elevated with a different account than the signed-in user (FR-ENV-02).</summary>
    public bool IsOverTheShoulder =>
        InteractiveUser is not null &&
        !string.Equals(InteractiveUser.Sid, ProcessUserSid, StringComparison.OrdinalIgnoreCase);

    /// <summary>The profile that "your files" rules target: the interactive user, never the elevated admin.</summary>
    public UserProfileInfo? TargetUserProfile => Profiles.FirstOrDefault(p => p.IsInteractiveUser)
                                                  ?? Profiles.FirstOrDefault(p => p.IsProcessUser);
}

public sealed record InteractiveUser(string Domain, string UserName, string Sid, string ProfilePath)
{
    public string DisplayName => string.IsNullOrEmpty(Domain) ? UserName : $"{Domain}\\{UserName}";
}

public sealed record UserProfileInfo(string Sid, string AccountName, string ProfilePath, bool IsInteractiveUser, bool IsProcessUser);

public sealed record OneDriveAccount(string AccountKey, string DisplayName, string UserFolder, bool IsBusiness);

/// <summary>Management tooling detected on the device.</summary>
public sealed record ManagementSignals
{
    public bool DomainJoined { get; init; }
    public string? DomainName { get; init; }
    public bool EntraJoined { get; init; }
    public string? EntraTenantName { get; init; }
    public bool IntuneEnrolled { get; init; }
    public bool IntuneManagementExtension { get; init; }
    public bool ConfigMgrClient { get; init; }
    public string? ConfigMgrCachePath { get; init; }
    public bool PatchMyPc { get; init; }
    public IReadOnlyList<string> PatchMyPcEvidence { get; init; } = Array.Empty<string>();
    public bool WsusConfigured { get; init; }
    public bool FsLogixProfiles { get; init; }
    public bool CitrixVda { get; init; }
    public bool AzureVirtualDesktop { get; init; }
    public bool Tanium { get; init; }
    public bool BigFix { get; init; }

    public bool IsManaged => DomainJoined || EntraJoined || IntuneEnrolled || ConfigMgrClient;
}
```

### 10.2 Detection checks (`EnvironmentDetector.DetectAsync`)
Public surface of the Phase 3 classes (constructor parameters and methods; everything else is private):
```csharp
public sealed class EnvironmentDetector
{
    public EnvironmentDetector(IKnownPaths paths, Serilog.ILogger log);
    public Task<EnvironmentInfo> DetectAsync(CancellationToken cancellationToken);   // runs the work in Task.Run
}

public sealed class InteractiveUserResolver
{
    public InteractiveUserResolver(Serilog.ILogger log);
    public InteractiveUser? Resolve();                                             // §10.3
}

public sealed class ProfileEnumerator
{
    public ProfileEnumerator(IKnownPaths paths, Serilog.ILogger log);
    public IReadOnlyList<UserProfileInfo> GetProfiles(bool isElevated, string processUserSid, InteractiveUser? interactiveUser);   // §10.4
}

public sealed class OneDriveLocator
{
    public OneDriveLocator(Serilog.ILogger log);
    public IReadOnlyList<OneDriveAccount> GetAccounts(UserProfileInfo? targetUser); // §10.6; empty list when targetUser is null
}
```
`EnvironmentDetector` creates the other three itself (no DI needed) and fills `EnvironmentInfo` in this order: OS and process user, interactive user, profiles, OneDrive accounts (for `TargetUserProfile`), management signals, cleanmgr.

Run on a background thread. **Every check is wrapped in its own `try/catch`** that logs a Warning and returns the "not detected" value (FR-ENV-04). WMI queries use `new EnumerationOptions { Timeout = TimeSpan.FromSeconds(10) }`.

| Signal | Exact check |
|---|---|
| OS build | `Environment.OSVersion.Version.Build` |
| UBR / version / edition | `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion`: `UBR` (DWORD), `DisplayVersion` (SZ), `EditionID` (SZ) |
| Elevated | `new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)`. This is true only with an elevated token. |
| Process user | `WindowsIdentity.GetCurrent().Name` and `.User!.Value` |
| Domain joined | WMI `root\cimv2`: `SELECT PartOfDomain, Domain FROM Win32_ComputerSystem`. Use `Domain` only when `PartOfDomain` is true. |
| Entra joined | `HKLM\SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo` has at least one subkey. Tenant: the first subkey of `…\CloudDomainJoin\TenantInfo`, value `DisplayName`. |
| Intune enrolled | Any subkey of `HKLM\SOFTWARE\Microsoft\Enrollments` whose `ProviderID` value equals `MS DM Server` |
| Intune Mgmt Extension | Service `IntuneManagementExtension` exists (`ServiceController.GetServices()`, compare `ServiceName` with `OrdinalIgnoreCase`) |
| ConfigMgr client | Service `CcmExec` exists |
| ConfigMgr cache path | WMI `root\ccm\SoftMgmtAgent`: `SELECT Location FROM CacheConfig`. It may fail without admin, in which case fall back to `{WinDir}\ccmcache`. |
| Patch My PC | Evidence list (any one is enough): directory `{ProgramData}\PatchMyPC` exists; any file matches `{WinDir}\CCM\Logs\PatchMyPC*.log`; any uninstall entry under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall` or `HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall` has a `DisplayName` starting with `Patch My PC` |
| WSUS | `HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate`, value `WUServer` non-empty **and** `…\WindowsUpdate\AU`, value `UseWUServer` = 1 |
| FSLogix | `HKLM\SOFTWARE\FSLogix\Profiles`, value `Enabled` = 1 |
| Citrix VDA | Service `BrokerAgent` exists |
| Azure Virtual Desktop | Service `RDAgentBootLoader` exists |
| Tanium | Service `Tanium Client` exists (display only) |
| BigFix | Service `BESClient` exists (display only) |
| cleanmgr available | `File.Exists(Path.Join(Environment.SystemDirectory, "cleanmgr.exe"))` |

Registry access: use `RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)`, so a 64-bit view is used even if someone runs an x86 build. **Read-only** (`OpenSubKey(name, writable: false)`).

### 10.3 Interactive user (`InteractiveUserResolver`)
1. Call `WTSQuerySessionInformationW(IntPtr.Zero, WTS_CURRENT_SESSION, WTSUserName, …)` and the same with `WTSDomainName`. Read with `Marshal.PtrToStringUni`, and **always** `WTSFreeMemory` the buffer in a `finally`.
2. If the user name is empty, return `null`. The caller then uses the process user.
3. SID: `new NTAccount(domain, user).Translate(typeof(SecurityIdentifier)).Value`, inside `try/catch (IdentityNotMappedException)` and `catch (SystemException)`.
4. If translation fails, search `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\*` for a `ProfileImagePath` whose last path segment equals the user name (`OrdinalIgnoreCase`). If **exactly one** matches, use that SID. Otherwise return `null` and log a Warning.
5. `ProfilePath` = `ProfileList\<SID>\ProfileImagePath`, expanded with `Environment.ExpandEnvironmentVariables`.

### 10.4 Profiles (`ProfileEnumerator`)
- Read subkeys of `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList`.
- Skip SIDs `S-1-5-18`, `S-1-5-19`, `S-1-5-20`, any key ending with `.bak`, any profile whose `ProfileImagePath` is not under `{UsersRoot}`, and any profile whose folder doesn't exist.
- Account name: `new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value`. On failure, use the folder name.
- **Not elevated:** return only the process user's profile (marked `IsProcessUser` and `IsInteractiveUser` when they match).
- **Elevated:** return all profiles. Mark the interactive user and the process user.

### 10.5 Known paths (`IKnownPaths`)
```csharp
namespace StoragePilot.Core.Platform;

/// <summary>System and per-profile folder locations. Tests substitute a sandbox implementation.</summary>
public interface IKnownPaths
{
    string SystemDrive { get; }      // "C:\"
    string WinDir { get; }           // "C:\Windows"
    string ProgramData { get; }      // "C:\ProgramData"
    string ProgramFiles { get; }     // "C:\Program Files"
    string ProgramFilesX86 { get; }  // "C:\Program Files (x86)"
    string UsersRoot { get; }        // "C:\Users"
    UserFolders GetUserFolders(UserProfileInfo profile);
}

public sealed record UserFolders(string UserProfile, string LocalAppData, string RoamingAppData, string Downloads, string Temp);
```
`SystemKnownPaths` implementation:
- `SystemDrive` = `Environment.GetEnvironmentVariable("SystemDrive") + "\\"`.
- `WinDir` = `Environment.GetFolderPath(Environment.SpecialFolder.Windows)`.
- `ProgramData` = `SpecialFolder.CommonApplicationData`; `ProgramFiles` = `SpecialFolder.ProgramFiles`; `ProgramFilesX86` = `SpecialFolder.ProgramFilesX86`.
- `UsersRoot` = the value `ProfilesDirectory` of `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList` (64-bit view, read-only), expanded with `Environment.ExpandEnvironmentVariables` and normalized. It is normally `%SystemDrive%\Users`, i.e. `C:\Users`. **Not** its parent. If the value is missing or empty, use `Path.Join(SystemDrive, "Users")`.
- `GetUserFolders(profile)`:
  - `UserProfile` = `profile.ProfilePath`
  - `LocalAppData` = `Path.Join(UserProfile, "AppData", "Local")`
  - `RoamingAppData` = `Path.Join(UserProfile, "AppData", "Roaming")`
  - `Temp` = `Path.Join(LocalAppData, "Temp")`
  - `Downloads` = if `profile.IsProcessUser && profile.IsInteractiveUser`, then `SHGetKnownFolderPath(FOLDERID_Downloads = {374DE290-123F-4565-9164-39C4925E467B})`, freed with `Marshal.FreeCoTaskMem`. Otherwise `Path.Join(UserProfile, "Downloads")`.

**DO NOT** use `Environment.GetFolderPath(SpecialFolder.LocalApplicationData)` (or `%LOCALAPPDATA%`, `Path.GetTempPath()`) for **rule targets**. Under over-the-shoulder elevation those return the *admin's* folders, and we would clean the wrong profile. They are fine for the app's own log and settings folder (§20.1).

### 10.6 OneDrive (`OneDriveLocator`)
- Only for the **interactive user** (`EnvironmentInfo.TargetUserProfile`).
- Open `Registry.Users.OpenSubKey($"{sid}\\Software\\Microsoft\\OneDrive\\Accounts")`. This works for your own SID without admin and for any loaded hive with admin.
- For each subkey (`Business1`, `Business2`, …, `Personal`): read `UserFolder` (path) and `DisplayName`. Skip if `UserFolder` is empty or doesn't exist. `IsBusiness` = key name starts with `Business`.
- **DO NOT** read or log `UserEmail` or other account identifiers.
- Files On-Demand is considered **on** for an account if the scan node for `UserFolder` has `NodeFlags.CloudFolder`.

---

## 11. Path tokens and target expansion

Namespace `StoragePilot.Core.Rules`.

### 11.1 Tokens
| Token | Needs a profile | Resolves to |
|---|---|---|
| `{SystemDrive}` | no | The drive letter and colon only, e.g. `C:` (templates always follow it with `\…`) |
| `{WinDir}` | no | `IKnownPaths.WinDir` |
| `{ProgramData}` | no | `IKnownPaths.ProgramData` |
| `{ProgramFiles}` | no | `IKnownPaths.ProgramFiles` |
| `{ProgramFilesX86}` | no | `IKnownPaths.ProgramFilesX86` |
| `{UsersRoot}` | no | `IKnownPaths.UsersRoot` |
| `{UserProfile}` | yes | `UserFolders.UserProfile` |
| `{LocalAppData}` | yes | `UserFolders.LocalAppData` |
| `{RoamingAppData}` | yes | `UserFolders.RoamingAppData` |
| `{Downloads}` | yes | `UserFolders.Downloads` |
| `{Temp}` | yes | `UserFolders.Temp` |
| `{OneDrive}` | yes (interactive user only) | Each `OneDriveAccount.UserFolder`. **Expands to several paths.** |

### 11.2 `PathTokenResolver`
```csharp
public sealed class PathTokenResolver
{
    public PathTokenResolver(IKnownPaths paths, IReadOnlyList<OneDriveAccount> oneDriveAccounts) { … }

    /// <summary>Replaces tokens. Returns 0..n normalized paths. Throws RuleCatalogException for unknown tokens
    /// or for user tokens with profile == null.</summary>
    public IReadOnlyList<string> Resolve(string template, UserProfileInfo? profile) { … }

    public static bool UsesUserToken(string template) { … }
}
```
Rules:
- Tokens are case-sensitive and must match the table exactly. A literal `{` anywhere else is an error.
- After substitution, the result must be fully qualified and on the system drive. Otherwise throw.
- Normalize with `PathUtil.Normalize` (§14.2).
- A resolved path that equals the drive root (`C:\`) is **always** an error. No rule may target the root itself.

### 11.3 `TargetExpander`, wildcard segments
A resolved path may contain `*` or `?` inside **directory segments**, e.g. `C:\Users\dana\AppData\Local\Microsoft\Edge\User Data\*\Cache\Cache_Data`.

Validation (enforced by `RuleCatalogValidator`, §12.4):
- At most **2** wildcard segments per path.
- No wildcard in the first **3** segments after the drive (blocks things like `C:\*` or `C:\Users\*\…` from token-less paths). Wildcards may appear only after a token's fixed prefix: `{LocalAppData}\…\*\…` is fine, and `{UsersRoot}\*` is **not allowed**.
- The final segment may be a wildcard only when the target mode is `Directories` (§12.2).

Two expansion modes:
```csharp
public sealed class TargetExpander
{
    /// <summary>Live mode: returns existing directories (or the file, for File targets). Never enters reparse points.</summary>
    public IReadOnlyList<string> ExpandLive(string resolvedPath) { … }

    /// <summary>Scan mode: returns matching DirectoryNodes from the scan tree (skips ReparsePointNotFollowed nodes).</summary>
    public IReadOnlyList<DirectoryNode> ExpandInScan(string resolvedPath, ScanResult scan) { … }
}
```
- **Fail safe on links.** Decide "is this a reparse point?" from the `FILE_ATTRIBUTE_REPARSE_POINT` attribute, not from the tag. If the attributes cannot be read, treat the item as a reparse point (do not enter it, do not return it). A tag of 0 or an unreadable tag never makes an item traversable (§7.4).
- Live mode enumerates candidate subdirectories with `Directory.EnumerateDirectories(current, "*", new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })` and filters with `FileSystemName.MatchesSimpleExpression(segment, name, ignoreCase: true)`.
- **DO NOT** use `Regex` for globbing. **DO NOT** use `FileSystemName.MatchesWin32Expression` (it has legacy DOS quirks).
- File-name patterns in filters (§12.2 `include` / `exclude`) also use `FileSystemName.MatchesSimpleExpression`.

---

## 12. Rules engine

Namespace `StoragePilot.Core.Rules`. Requirements FR-PLN-01 … FR-PLN-09.

### 12.1 Concepts
- **`RuleDefinition`**: static data from `rules.json`. It never changes at runtime.
- **`Finding`**: a rule evaluated against one scan and environment: status, size estimate, items.
- **`FindingItem`**: one row in a finding's details list (a file, a folder, a ConfigMgr cache element, a profile, or an aggregate).
- **Executor** (§15): the code that performs a rule's action. One executor per `ActionType`.

### 12.2 Definitions (C#) and JSON schema
```csharp
namespace StoragePilot.Core.Rules;

public enum SafetyLevel { Safe, Review, Advanced, InfoOnly }
public enum RuleScope { User, Machine }
public enum ProfileMode { TargetUser, AllProfilesWhenElevated }
public enum TargetMode { Directory, File, WholeFolder }
public enum ActionType
{
    DeleteMatchingFiles, DeleteItems, RecycleItems, EmptyRecycleBin, WindowsUpdateCache,
    DeliveryOptimizationCache, ConfigMgrCache, DiskCleanupHandlers, DismComponentCleanup,
    OneDriveFreeUpSpace, RemoveUserProfiles, InfoOnly,
}
public enum DeleteMode { Permanent, RecycleBin }
public enum ItemSelection { Bulk, PerItem }
public enum EstimateSource { Scan, Api, Special, None }
public enum FindingStatus { Available, NeedsAdmin, Blocked, DisabledByPolicy, NotApplicable, NothingFound }
public enum SizeConfidence { Exact, Approximate, Unknown }
public enum FindingItemKind { File, FolderContents, WholeFolder, CacheElement, Profile, Aggregate }
```
(All enums go in `RuleEnums.cs`.)

Target modes:
| Mode | Meaning |
|---|---|
| `Directory` | Act on files *inside* the directory that pass the filter. The directory itself is kept. Empty subfolders are removed afterward. |
| `File` | The path is a single file. |
| `WholeFolder` | The folder and everything in it are one item. The folder itself is removed at the end if empty. |

```csharp
namespace StoragePilot.Core.Rules;

public sealed record RuleCatalogDocument(int SchemaVersion, IReadOnlyList<RuleDefinition> Rules);

public sealed record RuleDefinition
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Summary { get; init; }
    public required string Description { get; init; }
    public required string WhySafe { get; init; }
    public required string Consequence { get; init; }
    public required SafetyLevel Safety { get; init; }
    public required RuleScope Scope { get; init; }
    public ProfileMode ProfileMode { get; init; } = ProfileMode.TargetUser;
    public required Category Category { get; init; }
    public bool DefaultSelected { get; init; }
    public IReadOnlyList<string> RequiresSignals { get; init; } = [];
    public string? OwnedBy { get; init; }
    public IReadOnlyList<TargetDefinition> Targets { get; init; } = [];
    public required ActionDefinition Action { get; init; }
    public PreconditionDefinition Preconditions { get; init; } = new();
    public EstimateSource Estimate { get; init; } = EstimateSource.Scan;
    public bool LongRunning { get; init; }
    public string? SettingsUri { get; init; }
}

public sealed record TargetDefinition
{
    public required string Path { get; init; }
    public TargetMode Mode { get; init; } = TargetMode.Directory;
    public IReadOnlyList<string> Include { get; init; } = ["*"];
    public IReadOnlyList<string> Exclude { get; init; } = [];
    public IReadOnlyList<string> ExcludeFolders { get; init; } = []; // path templates (tokens allowed)
    public int MinAgeDays { get; init; }
    public bool Recurse { get; init; } = true;
    public long MinFileBytes { get; init; }
}

public sealed record ActionDefinition
{
    public required ActionType Type { get; init; }
    public DeleteMode DeleteMode { get; init; } = DeleteMode.Permanent;
    public ItemSelection ItemSelection { get; init; } = ItemSelection.Bulk;
    public Dictionary<string, string> Parameters { get; init; } = new();
}

public sealed record ProcessRequirement(string Name, string DisplayName);

public sealed record PreconditionDefinition
{
    public IReadOnlyList<ProcessRequirement> ProcessesNotRunning { get; init; } = [];
    public bool WindowsUpdateIdle { get; init; }
    public bool RequiresCleanmgr { get; init; }
    public bool RequiresInteractiveUserProcess { get; init; } // must run as the signed-in user (not over-the-shoulder)
}
```

**JSON source generation** (`Json/StoragePilotJsonContext.cs`):
```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StoragePilot.Core.Json;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Rules.RuleCatalogDocument))]          // Phase 6
[JsonSerializable(typeof(Cleanup.CleanupPlan))]                 // added in Phase 7
[JsonSerializable(typeof(Logging.AuditRecord))]                 // added in Phase 7
[JsonSerializable(typeof(Logging.SessionSummaryRecord))]        // added in Phase 7
[JsonSerializable(typeof(Worker.WorkerMessage))]                // added in Phase 8
[JsonSerializable(typeof(Reporting.ReportModel))]               // added in Phase 9
internal sealed partial class StoragePilotJsonContext : JsonSerializerContext
{
}
```
Always deserialize with `JsonSerializer.Deserialize(json, StoragePilotJsonContext.Default.RuleCatalogDocument)`. **DO NOT** call the reflection overloads (`JsonSerializer.Deserialize<T>(json)`).

### 12.3 `RuleCatalogLoader`
1. Read the embedded resource `StoragePilot.Core.Rules.rules.json` with `typeof(RuleCatalogLoader).Assembly.GetManifestResourceStream(...)`. If it is null, throw `InvalidOperationException`; this is a packaging bug.
2. Deserialize to `RuleCatalogDocument`. Throw if `SchemaVersion != 1`.
   **Defaults for omitted members.** With source generation, `System.Text.Json` sets every omitted `init` property to `default(T)`, which **overwrites** the record initializers in §12.2 (`Recurse` would become `false`, `Include` and the lists `null`). So before deserializing, parse the text into a `JsonNode` tree and add each omitted member with its §12.2 default: rule → `requiresSignals: []`, `targets: []`, `preconditions: {}`; target → `include: ["*"]`, `exclude: []`, `excludeFolders: []`, `recurse: true`; action → `parameters: {}`; preconditions → `processesNotRunning: []`. Members whose default is the type's default (`false`, `0`, the first enum value, `null`) need nothing. Never change `rules.json` to work around this. Test `RuleCatalog_OmittedMembersGetSpecDefaults`: a minimal rule JSON that omits all of these loads with `Recurse == true`, `Include == ["*"]` and empty, non-null lists.
3. Validate with `RuleCatalogValidator` (§12.4). Any error throws `RuleCatalogException` listing *all* errors. The app shows a fatal error dialog and logs it: a broken catalog is a release blocker, never a runtime condition to work around.
4. Return `RuleCatalog` (an immutable list plus a `Dictionary<string, RuleDefinition>` by id, `OrdinalIgnoreCase`).

```csharp
public static class RuleCatalogLoader
{
    public static RuleCatalog Load();                                   // embedded resource; validates with SystemKnownPaths(Logger.None)
    internal static RuleCatalog LoadFromJson(string json, IKnownPaths paths);   // the testable core of Load
}

public sealed class RuleCatalog
{
    public RuleCatalog(IReadOnlyList<RuleDefinition> rules);
    public IReadOnlyList<RuleDefinition> Rules { get; }                 // catalog order
    public RuleDefinition? Find(string id);                             // OrdinalIgnoreCase
}

public sealed class RuleCatalogException : Exception
{
    public RuleCatalogException(IReadOnlyList<string> errors);          // Message = all errors joined with newlines
    public IReadOnlyList<string> Errors { get; }
}
```

Custom rules from policy (`CustomRulesFile`) are **v1.1**. Do not implement them in v1.

### 12.4 `RuleCatalogValidator`
`public static class RuleCatalogValidator` with `public static IReadOnlyList<string> Validate(RuleCatalogDocument document, IKnownPaths paths)`. Phase 6 implements checks 1–8 (`paths` is unused until then). **Phase 7** adds check 9, because it needs `DenyList`. It returns a list of error strings and checks:
1. Ids are unique and match `^(user|machine|info)\.[a-z0-9-]+$`. Check this with a simple character loop, not `Regex`, to keep it obvious.
2. `Safety == InfoOnly` if and only if `Action.Type == InfoOnly`.
3. `Safety` is `Review` or `Advanced` ⇒ `DefaultSelected == false`.
4. `Scope == Machine` ⇒ no target uses a user token (§11.1). `Scope == User` ⇒ every target uses at least one user token.
5. Every token is known. Wildcard rules from §11.3 hold.
6. `ItemSelection == PerItem` for `DeleteItems`, `RecycleItems`, `OneDriveFreeUpSpace`, `RemoveUserProfiles`. `ItemSelection == Bulk` for `DeleteMatchingFiles`.
7. `DeleteMode == RecycleBin` only with `RecycleItems`.
8. Required parameters exist and parse:
   | Action | Required parameters |
   |---|---|
   | `ConfigMgrCache` | `minDaysSinceReference` (int ≥ 1) |
   | `DiskCleanupHandlers` | `handlers` (non-empty, `|`-separated) |
   | `OneDriveFreeUpSpace` | `minDaysSinceWrite` (int ≥ 1) |
   | `RemoveUserProfiles` | `minDaysUnused` (int ≥ 30) |
9. **Deny-list check:** for actions that delete files (`DeleteMatchingFiles`, `DeleteItems`, `RecycleItems`, `WindowsUpdateCache`), every target, resolved with the `paths` argument (`SystemKnownPaths` in production) and a dummy profile `{UsersRoot}\__validator__` (wildcards replaced with `x`), must pass `DenyList.IsRootAllowed` (§14.3). Build that `DenyList` with the dummy profile in its profile-folder list, so the profile-relative entries apply. This catches a rule that accidentally points into a protected area. Exact steps:
   - Dummy profile: `new UserProfileInfo("S-1-5-21-0-0-0-1000", "__validator__", Path.Join(paths.UsersRoot, "__validator__"), IsInteractiveUser: false, IsProcessUser: false)`.
   - Resolver: `new PathTokenResolver(paths, [])` (no OneDrive accounts; no file-deleting rule uses `{OneDrive}`).
   - For each target: `template = target.Path.Replace('*', 'x').Replace('?', 'x')`, then `resolver.Resolve(template, dummyProfile)`. Each resolved path must pass `IsRootAllowed`. Error text: `"{ruleId}: target '{target.Path}' resolves to protected location '{resolved}'"`.
   - The real catalog passes this check (the orchestrator verified all 48 file-deleting targets against §14.3 by hand).

A unit test loads the real embedded catalog and asserts zero validation errors (§22.3).

### 12.5 Age, size and filter semantics (`FileFilter`)
```csharp
public sealed class FileFilter
{
    public FileFilter(TargetDefinition target, IReadOnlyList<string> resolvedExcludeFolders,
                      IReadOnlyList<string> userExclusions, DateTime nowUtc) { … }

    public bool Matches(string fullPath, string fileName, long allocated, long creationFileTime,
                        long lastWriteFileTime, uint attributes) { … }
}
```
A file matches only if **all** of these hold:
1. `fileName` matches at least one `Include` pattern and no `Exclude` pattern (`FileSystemName.MatchesSimpleExpression`, ignore case).
2. **Age:** `max(creationFileTime, lastWriteFileTime) <= (nowUtc - MinAgeDays days).ToFileTimeUtc()`. Use the *newer* of the two because installers often extract files with old modified dates. If both are 0 (unknown), the file matches only when `MinAgeDays == 0`.
3. `allocated >= MinFileBytes`.
4. Not a reparse point (`FILE_ATTRIBUTE_REPARSE_POINT`), and not online-only (`OFFLINE` or `RECALL_ON_DATA_ACCESS`).
5. Not under any `resolvedExcludeFolders` or `userExclusions` (`PathUtil.IsSameOrUnder`).

### 12.6 Preconditions (`PreconditionChecker`)
```csharp
public interface ISystemProbe
{
    bool IsProcessRunning(string processName);     // name without ".exe"
    bool HklmKeyExists(string subKeyPath);          // 64-bit view, read-only
}

public sealed record PreconditionResult(bool Satisfied, string? BlockReason);

public sealed class PreconditionChecker
{
    public PreconditionChecker(ISystemProbe probe);
    public PreconditionResult Check(RuleDefinition rule, EnvironmentInfo env);   // the checks below, first failure wins
}
```
(`PreconditionResult` lives in `PreconditionChecker.cs`; `ISystemProbe` in `ISystemProbe.cs`.)
`SystemProbe.IsProcessRunning` uses `Process.GetProcessesByName(name)`, checks `Length > 0`, and **disposes every returned `Process`**.

Checks, in order:
1. Each `ProcessesNotRunning` entry running ⇒ `BlockReason = "Close {DisplayName}, then click Retry."`
2. `WindowsUpdateIdle` ⇒ blocked if `TiWorker` is running, or the key `SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending` exists, or the key `SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired` exists. Reason: `"Windows Update is installing or waiting for a restart. Restart your PC, then scan again."`
3. `RequiresCleanmgr` and `!env.CleanmgrAvailable` ⇒ `"Disk Cleanup isn't available on this PC. Use Settings › System › Storage › Temporary files instead."` (The UI shows an **Open Settings** button using the rule's `SettingsUri`.)
4. `RequiresInteractiveUserProcess` and `env.IsOverTheShoulder` ⇒ `"This can only be done by the signed-in user. Ask them to run Storage Pilot without administrator rights."`

### 12.7 `Finding` and `FindingItem`
```csharp
namespace StoragePilot.Core.Rules;

public sealed record Finding
{
    public required RuleDefinition Rule { get; init; }
    public required FindingStatus Status { get; init; }
    public string? BlockReason { get; init; }
    public required long EstimatedBytes { get; init; }
    public required SizeConfidence Confidence { get; init; }
    public required long ItemCount { get; init; }
    public required IReadOnlyList<FindingItem> Items { get; init; }
    public required IReadOnlyList<UserProfileInfo> Profiles { get; init; }
    public required bool DefaultSelected { get; init; }
}

public sealed record FindingItem
{
    public required FindingItemKind Kind { get; init; }
    public required string Path { get; init; }          // file/folder path; cache element folder; profile folder
    public required string DisplayName { get; init; }
    public required long Bytes { get; init; }           // size on disk
    public long LogicalBytes { get; init; }             // for change detection (files)
    public long FileCount { get; init; }
    public long LastWriteFileTime { get; init; }        // for change detection (files)
    public string? ExternalId { get; init; }            // ConfigMgr CacheElementId or profile SID
    public string? ProfileSid { get; init; }
    public string? Note { get; init; }                  // e.g. "Main file: GoogleChromeStandaloneEnterprise64.msi"
    public bool DefaultSelected { get; init; }          // PerItem rules: always false in v1
}
```

### 12.8 `RuleEvaluator`
```csharp
public sealed class RuleEvaluator
{
    public RuleEvaluator(RuleCatalog catalog, IKnownPaths paths, PolicySettings policy,
                         PreconditionChecker preconditions, IConfigMgrCacheClient configMgr,
                         RecycleBin recycleBin, IProfileRemover profileRemover, Serilog.ILogger log) { … }   // profileRemover: machine.stale-profiles estimator (§13.4)

    public Task<IReadOnlyList<Finding>> EvaluateAsync(ScanResult scan, EnvironmentInfo env,
        EvaluationOptions options, CancellationToken cancellationToken) { … }
}

/// <summary>User choices that affect evaluation. Lives in RuleEvaluator.cs (G-21).</summary>
public sealed record EvaluationOptions
{
    public IReadOnlyList<string> UserExclusions { get; init; } = [];                                   // normalized full paths
    public IReadOnlyDictionary<string, int> MinAgeOverrides { get; init; } = new Dictionary<string, int>();
    public long LargeFileThresholdBytes { get; init; } = 1L << 30;
}
```
Before step 4, every rule goes through `RuleOverrides.Apply(rule, options.MinAgeOverrides, options.LargeFileThresholdBytes)` (§18.6.1). The App builds `EvaluationOptions` from `UserSettings`.
Evaluation steps for each rule, in order:
1. **Policy:** `policy.DisabledRules` contains the id ⇒ `DisabledByPolicy` (no further work).
2. **Signals:** any name in `RequiresSignals` is false in `env.Management` ⇒ `NotApplicable`. Names map to `ManagementSignals` properties by exact name (`ConfigMgrClient`, `IntuneManagementExtension`, `PatchMyPc`, `FsLogixProfiles`, …). Use a `switch` expression, not reflection.
3. **Profiles:** `Scope == User`: `ProfileMode == AllProfilesWhenElevated && env.IsElevated` ⇒ all `env.Profiles`. Otherwise only `env.TargetUserProfile`. If null ⇒ `NotApplicable`. `Scope == Machine` ⇒ none.
4. **Estimate**, by `Estimate`:
   - `Scan`: for each profile and target, resolve (§11.2), expand in scan (§11.3), and walk the subtree (respect `Recurse`, skip `ReparsePointNotFollowed`) applying `FileFilter` to each `FileRecord` (use `AttributedAllocated`). Confidence: `Exact`, but `Approximate` if any visited node has `AccessDenied`, and `Unknown` if a target root node itself is `AccessDenied`. If the target is missing from the tree, it contributes 0.
   - `Api`: rule-specific (`user.recycle-bin` → `RecycleBin.Query`; `machine.configmgr-cache` → `IConfigMgrCacheClient` when elevated, else fall back to `Scan` of the cache path with `Approximate`).
   - `Special`: a named estimator in `RuleEvaluator`, selected by rule id with a `switch` (§13.4).
   - `None`: `EstimatedBytes = 0`, `Confidence = Unknown`.
5. **Items:**
   - `Bulk` rules: one `FolderContents` item per expanded target root (bytes and file count). Never list individual files for bulk rules.
   - `PerItem` rules: one item per file (`File`), per folder (`FolderContents` / `WholeFolder`), per cache element, or per profile, as defined in §13. Sort items by `Bytes` descending. Cap at **2,000** items, with a final `Aggregate` item "N more items" if exceeded.
6. **Status** (first match wins):
   - `EstimatedBytes == 0 && Confidence != Unknown && Items.Count == 0` ⇒ `NothingFound` (InfoOnly rules too).
   - Preconditions fail ⇒ `Blocked` with `BlockReason`.
   - `Scope == Machine && !env.IsElevated && Safety != InfoOnly` ⇒ `NeedsAdmin`. InfoOnly rules never get `NeedsAdmin`.
   - Otherwise `Available`.
7. **DefaultSelected** = `rule.DefaultSelected && rule.Safety == Safe && Status is Available or NeedsAdmin && !policy.ForceDefaultOffRules.Contains(id) && !(Status == NeedsAdmin && policy.DisableElevation)`.

Evaluation runs on a background thread (`Task.Run`). Rules are independent: one rule throwing must be caught, logged, and turned into `NotApplicable` without affecting other rules.

---

## 13. Rule catalog v1

This is the **authoritative** content of `src/StoragePilot.Core/Rules/rules.json`. Copy it exactly. Text fields are user-facing and must not be reworded without product approval.

### 13.1 Rule summary
| Id | Safety | Scope | Action | Default | Profiles |
|---|---|---|---|---|---|
| user.temp | Safe | User | DeleteMatchingFiles | on | all when elevated |
| user.crash-dumps | Safe | User | DeleteMatchingFiles | on | all when elevated |
| user.error-reports | Safe | User | DeleteMatchingFiles | on | all when elevated |
| user.edge-cache | Safe | User | DeleteMatchingFiles | on | all when elevated |
| user.chrome-cache | Safe | User | DeleteMatchingFiles | on | all when elevated |
| user.teams-cache | Safe | User | DeleteMatchingFiles | on | all when elevated |
| user.teams-classic | Safe | User | DeleteMatchingFiles | on | all when elevated |
| user.shader-cache | Safe | User | DeleteMatchingFiles | on | all when elevated |
| user.recycle-bin | Review | User | EmptyRecycleBin | off | target user |
| user.downloads-installers | Review | User | RecycleItems | off | target user |
| user.large-files | Review | User | RecycleItems | off | target user |
| user.old-outlook-ost | Review | User | DeleteItems | off | target user |
| user.dev-caches | Review | User | DeleteItems | off | target user |
| user.onedrive-free-up-space | Review | User | OneDriveFreeUpSpace | off | target user |
| machine.windows-temp | Safe | Machine | DeleteMatchingFiles | on | — |
| machine.error-reports | Safe | Machine | DeleteMatchingFiles | on | — |
| machine.windows-update-cache | Safe | Machine | WindowsUpdateCache | on | — |
| machine.delivery-optimization | Safe | Machine | DeliveryOptimizationCache | on | — |
| machine.cbs-logs | Safe | Machine | DeleteMatchingFiles | on | — |
| machine.configmgr-cache | Safe | Machine | ConfigMgrCache | on | — |
| machine.memory-dumps | Review | Machine | DeleteMatchingFiles | off | — |
| machine.previous-windows | Review | Machine | DiskCleanupHandlers | off | — |
| machine.setup-leftovers | Review | Machine | DeleteItems | off | — |
| machine.office-update-downloads | Advanced | Machine | DeleteMatchingFiles | off | — |
| machine.intune-leftovers | Advanced | Machine | DeleteMatchingFiles | off | — |
| machine.patchmypc-logs | Advanced | Machine | DeleteMatchingFiles | off | — |
| machine.component-store | Advanced | Machine | DismComponentCleanup | off | — |
| machine.driver-packages | Advanced | Machine | DiskCleanupHandlers | off | — |
| machine.stale-profiles | Advanced | Machine | RemoveUserProfiles | off | — |
| info.* (14 rules) | InfoOnly | mixed | InfoOnly | — | — |

### 13.2 `rules.json`
```json
{
  "schemaVersion": 1,
  "rules": [
    {
      "id": "user.temp",
      "title": "Your temporary files",
      "summary": "Files apps left behind in your Temp folder.",
      "description": "Apps and installers put working files in your Temp folder and often forget to remove them.",
      "whySafe": "Only files older than 2 days are removed. Files that are in use are skipped automatically.",
      "consequence": "Nothing you will notice. Apps create new temporary files when they need them.",
      "safety": "Safe", "scope": "User", "profileMode": "AllProfilesWhenElevated", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [ { "path": "{LocalAppData}\\Temp", "minAgeDays": 2 } ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "user.crash-dumps",
      "title": "App crash dumps",
      "summary": "Memory snapshots apps saved when they crashed.",
      "description": "When an app crashes, Windows can save a memory snapshot (a .dmp file) so the problem can be investigated.",
      "whySafe": "Crash dumps are only used to investigate past crashes.",
      "consequence": "Details of old app crashes are gone. New crashes still create new dumps.",
      "safety": "Safe", "scope": "User", "profileMode": "AllProfilesWhenElevated", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [ { "path": "{LocalAppData}\\CrashDumps", "include": [ "*.dmp" ] } ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "user.error-reports",
      "title": "Your Windows error reports",
      "summary": "Problem reports waiting to be sent or already sent.",
      "description": "Windows Error Reporting keeps copies of problem reports about apps on this PC.",
      "whySafe": "Reports older than 1 day are removed. Windows creates new reports if problems happen again.",
      "consequence": "Old problem history in Reliability Monitor may show fewer details.",
      "safety": "Safe", "scope": "User", "profileMode": "AllProfilesWhenElevated", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [
        { "path": "{LocalAppData}\\Microsoft\\Windows\\WER\\ReportArchive", "minAgeDays": 1 },
        { "path": "{LocalAppData}\\Microsoft\\Windows\\WER\\ReportQueue", "minAgeDays": 1 },
        { "path": "{LocalAppData}\\Microsoft\\Windows\\WER\\Temp", "minAgeDays": 1 }
      ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "user.edge-cache",
      "title": "Microsoft Edge cache",
      "summary": "Copies of web pages and images Edge keeps to load sites faster.",
      "description": "Edge stores copies of web pages, images and scripts so websites open faster.",
      "whySafe": "Only cache folders are cleaned. Your history, passwords, cookies, favorites and settings are not touched. Files Edge is using are skipped.",
      "consequence": "Websites may load a little slower the first time you visit them again.",
      "safety": "Safe", "scope": "User", "profileMode": "AllProfilesWhenElevated", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [
        { "path": "{LocalAppData}\\Microsoft\\Edge\\User Data\\*\\Cache\\Cache_Data" },
        { "path": "{LocalAppData}\\Microsoft\\Edge\\User Data\\*\\Code Cache" },
        { "path": "{LocalAppData}\\Microsoft\\Edge\\User Data\\*\\GPUCache" },
        { "path": "{LocalAppData}\\Microsoft\\Edge\\User Data\\*\\Service Worker\\CacheStorage" }
      ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "user.chrome-cache",
      "title": "Google Chrome cache",
      "summary": "Copies of web pages and images Chrome keeps to load sites faster.",
      "description": "Chrome stores copies of web pages, images and scripts so websites open faster.",
      "whySafe": "Only cache folders are cleaned. Your history, passwords, cookies, bookmarks and settings are not touched. Files Chrome is using are skipped.",
      "consequence": "Websites may load a little slower the first time you visit them again.",
      "safety": "Safe", "scope": "User", "profileMode": "AllProfilesWhenElevated", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [
        { "path": "{LocalAppData}\\Google\\Chrome\\User Data\\*\\Cache\\Cache_Data" },
        { "path": "{LocalAppData}\\Google\\Chrome\\User Data\\*\\Code Cache" },
        { "path": "{LocalAppData}\\Google\\Chrome\\User Data\\*\\GPUCache" },
        { "path": "{LocalAppData}\\Google\\Chrome\\User Data\\*\\Service Worker\\CacheStorage" }
      ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "user.teams-cache",
      "title": "Microsoft Teams cache",
      "summary": "Local cache of the Teams app.",
      "description": "The Microsoft Teams app keeps a local cache of images, messages and settings so it starts faster.",
      "whySafe": "Microsoft recommends clearing this folder to fix Teams problems. Your chats and files are stored in Microsoft 365, not here.",
      "consequence": "Teams takes longer to start the first time and may ask you to sign in again.",
      "safety": "Safe", "scope": "User", "profileMode": "AllProfilesWhenElevated", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [ { "path": "{LocalAppData}\\Packages\\MSTeams_8wekyb3d8bbwe\\LocalCache\\Microsoft\\MSTeams" } ],
      "action": { "type": "DeleteMatchingFiles" },
      "preconditions": { "processesNotRunning": [ { "name": "ms-teams", "displayName": "Microsoft Teams" } ] }
    },
    {
      "id": "user.teams-classic",
      "title": "Classic Teams leftovers",
      "summary": "Data left behind by the retired classic Teams app.",
      "description": "Microsoft retired classic Teams. Its cache often stays behind after the switch to the new Teams.",
      "whySafe": "Your chats and files are stored in Microsoft 365. Classic Teams is no longer used.",
      "consequence": "If classic Teams is still installed, it rebuilds its cache and asks you to sign in.",
      "safety": "Safe", "scope": "User", "profileMode": "AllProfilesWhenElevated", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [ { "path": "{RoamingAppData}\\Microsoft\\Teams" } ],
      "action": { "type": "DeleteMatchingFiles" },
      "preconditions": { "processesNotRunning": [ { "name": "Teams", "displayName": "Microsoft Teams (classic)" } ] }
    },
    {
      "id": "user.shader-cache",
      "title": "Graphics shader caches",
      "summary": "Compiled graphics data that games and apps rebuild automatically.",
      "description": "DirectX and graphics drivers save compiled shaders so games and apps draw faster.",
      "whySafe": "Shader caches are rebuilt automatically when needed.",
      "consequence": "Some games or apps may stutter briefly the first time they start again.",
      "safety": "Safe", "scope": "User", "profileMode": "AllProfilesWhenElevated", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [
        { "path": "{LocalAppData}\\D3DSCache" },
        { "path": "{LocalAppData}\\NVIDIA\\DXCache" },
        { "path": "{LocalAppData}\\NVIDIA\\GLCache" },
        { "path": "{LocalAppData}\\AMD\\DxCache" },
        { "path": "{LocalAppData}\\AMD\\GLCache" }
      ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "user.recycle-bin",
      "title": "Your Recycle Bin",
      "summary": "Files you deleted that still use space on C:.",
      "description": "Files you delete on C: stay in the Recycle Bin and still use space until it is emptied.",
      "whySafe": "These are files you already chose to delete.",
      "consequence": "Items in the Recycle Bin can no longer be restored.",
      "safety": "Review", "scope": "User", "category": "CachesTemp",
      "action": { "type": "EmptyRecycleBin" },
      "preconditions": { "requiresInteractiveUserProcess": true },
      "estimate": "Api"
    },
    {
      "id": "user.downloads-installers",
      "title": "Old installers and archives in Downloads",
      "summary": "Setup files and archives you downloaded more than 30 days ago.",
      "description": "Once an app is installed, its installer is rarely needed again. The same goes for archives you have already unpacked.",
      "whySafe": "Nothing is selected automatically, and files go to the Recycle Bin so you can restore them.",
      "consequence": "You would need to download an installer again to reinstall that app.",
      "safety": "Review", "scope": "User", "category": "InstallersArchives",
      "targets": [ {
        "path": "{Downloads}", "minAgeDays": 30,
        "include": [ "*.exe", "*.msi", "*.msix", "*.msixbundle", "*.appx", "*.appxbundle", "*.zip", "*.7z", "*.rar", "*.iso", "*.img", "*.cab" ]
      } ],
      "action": { "type": "RecycleItems", "deleteMode": "RecycleBin", "itemSelection": "PerItem" }
    },
    {
      "id": "user.large-files",
      "title": "Large files in your profile",
      "summary": "Files of 1 GB or more. Review each one; they may be important.",
      "description": "These are the biggest files in your user folder. Some may be old videos, backups or exports you no longer need.",
      "whySafe": "Nothing is selected automatically, and files go to the Recycle Bin so you can restore them.",
      "consequence": "Deleted files must be restored from the Recycle Bin or a backup.",
      "safety": "Review", "scope": "User", "category": "UserDocuments",
      "targets": [ {
        "path": "{UserProfile}", "minFileBytes": 1073741824,
        "exclude": [ "*.ost", "*.pst", "*.vhd", "*.vhdx", "*.avhdx", "*.vmdk", "*.vdi" ],
        "excludeFolders": [ "{UserProfile}\\AppData", "{OneDrive}" ]
      } ],
      "action": { "type": "RecycleItems", "deleteMode": "RecycleBin", "itemSelection": "PerItem" }
    },
    {
      "id": "user.old-outlook-ost",
      "title": "Old Outlook offline files",
      "summary": "Outlook offline mailbox files not updated for 30 days.",
      "description": "Outlook keeps an offline copy of a mailbox in an .ost file. A file not updated for 30 days usually belongs to an old Outlook profile or a mailbox you no longer use.",
      "whySafe": "An .ost file is a copy of mail stored on the server. Outlook downloads it again if it is needed. Don't select files you aren't sure about.",
      "consequence": "If the file belonged to an account you still use, Outlook downloads that mail again, which can take a while.",
      "safety": "Review", "scope": "User", "category": "MailData",
      "targets": [ { "path": "{LocalAppData}\\Microsoft\\Outlook", "include": [ "*.ost" ], "minAgeDays": 30, "recurse": false } ],
      "action": { "type": "DeleteItems", "itemSelection": "PerItem" }
    },
    {
      "id": "user.dev-caches",
      "title": "Developer package caches",
      "summary": "npm, NuGet, pip, Yarn and Gradle download caches.",
      "description": "Package managers keep downloaded packages so builds are faster.",
      "whySafe": "Packages are downloaded again automatically when a project needs them.",
      "consequence": "The next build of your projects takes longer and needs internet access.",
      "safety": "Review", "scope": "User", "category": "Developer",
      "targets": [
        { "path": "{LocalAppData}\\npm-cache" },
        { "path": "{UserProfile}\\.nuget\\packages" },
        { "path": "{LocalAppData}\\pip\\Cache" },
        { "path": "{LocalAppData}\\Yarn\\Cache" },
        { "path": "{UserProfile}\\.gradle\\caches" }
      ],
      "action": { "type": "DeleteItems", "itemSelection": "PerItem" },
      "preconditions": { "processesNotRunning": [ { "name": "devenv", "displayName": "Visual Studio" } ] }
    },
    {
      "id": "user.onedrive-free-up-space",
      "title": "Free up OneDrive space",
      "summary": "Make OneDrive files you haven't changed in 30 days online-only.",
      "description": "These OneDrive files are stored both in the cloud and on this PC.",
      "whySafe": "Nothing is deleted. Files become online-only: they stay in OneDrive and download again when you open them. Files set to 'Always keep on this device' are not changed.",
      "consequence": "You need an internet connection to open these files. OneDrive frees the space over the next few minutes.",
      "safety": "Review", "scope": "User", "category": "CloudSync",
      "targets": [ { "path": "{OneDrive}" } ],
      "action": { "type": "OneDriveFreeUpSpace", "itemSelection": "PerItem", "parameters": { "minDaysSinceWrite": "30" } },
      "preconditions": { "requiresInteractiveUserProcess": true },
      "estimate": "Special"
    },
    {
      "id": "machine.windows-temp",
      "title": "Windows temporary files",
      "summary": "Temporary files from Windows, installers and services.",
      "description": "Windows, installers and system services put working files in the Windows Temp folder.",
      "whySafe": "Only files older than 7 days are removed. Files that are in use are skipped.",
      "consequence": "Nothing you will notice.",
      "safety": "Safe", "scope": "Machine", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [ { "path": "{WinDir}\\Temp", "minAgeDays": 7 } ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "machine.error-reports",
      "title": "System error reports",
      "summary": "Problem reports Windows collected for the whole PC.",
      "description": "Windows Error Reporting keeps problem reports for system components and services.",
      "whySafe": "Reports older than 1 day are removed. Windows creates new reports if problems happen again.",
      "consequence": "Older problem history is gone.",
      "safety": "Safe", "scope": "Machine", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [
        { "path": "{ProgramData}\\Microsoft\\Windows\\WER\\ReportArchive", "minAgeDays": 1 },
        { "path": "{ProgramData}\\Microsoft\\Windows\\WER\\ReportQueue", "minAgeDays": 1 },
        { "path": "{ProgramData}\\Microsoft\\Windows\\WER\\Temp", "minAgeDays": 1 }
      ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "machine.windows-update-cache",
      "title": "Windows Update download cache",
      "summary": "Update files Windows already downloaded.",
      "description": "Windows Update downloads updates here before installing them. Old downloads often stay behind.",
      "whySafe": "Windows downloads files again if it still needs them. Storage Pilot pauses the update services briefly and restarts them afterwards.",
      "consequence": "If an update was waiting to install, Windows downloads it again.",
      "safety": "Safe", "scope": "Machine", "category": "ManagedContent",
      "defaultSelected": true, "ownedBy": "Windows Update",
      "targets": [ { "path": "{WinDir}\\SoftwareDistribution\\Download" } ],
      "action": { "type": "WindowsUpdateCache" },
      "preconditions": { "windowsUpdateIdle": true }
    },
    {
      "id": "machine.delivery-optimization",
      "title": "Delivery Optimization cache",
      "summary": "Update and app files kept to share with other PCs.",
      "description": "Windows keeps update and app files so other PCs on your network can download them from this PC.",
      "whySafe": "Cleaned with Windows' own Delete-DeliveryOptimizationCache command.",
      "consequence": "Other PCs can't get those files from this PC until it downloads new ones.",
      "safety": "Safe", "scope": "Machine", "category": "ManagedContent",
      "defaultSelected": true, "ownedBy": "Windows Delivery Optimization",
      "targets": [ { "path": "{WinDir}\\ServiceProfiles\\NetworkService\\AppData\\Local\\Microsoft\\Windows\\DeliveryOptimization\\Cache" } ],
      "action": { "type": "DeliveryOptimizationCache" }
    },
    {
      "id": "machine.cbs-logs",
      "title": "Old servicing logs",
      "summary": "Archived Windows servicing logs older than 14 days.",
      "description": "Windows writes detailed servicing logs while installing updates. Archived copies can grow very large.",
      "whySafe": "Only archives and persisted logs older than 14 days are removed. The current log is kept.",
      "consequence": "Older update troubleshooting history is gone.",
      "safety": "Safe", "scope": "Machine", "category": "CachesTemp",
      "defaultSelected": true,
      "targets": [ {
        "path": "{WinDir}\\Logs\\CBS", "minAgeDays": 14, "recurse": false,
        "include": [ "*.cab", "CbsPersist_*.log" ], "exclude": [ "CBS.log" ]
      } ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "machine.configmgr-cache",
      "title": "Configuration Manager cache (unused content)",
      "summary": "Software your IT team deployed that is no longer needed on this PC.",
      "description": "Software and updates deployed through Configuration Manager, including third-party updates such as those published by Patch My PC, are downloaded here before they install.",
      "whySafe": "Only content that isn't in use and wasn't used in the last 7 days is removed, through the Configuration Manager client itself. This is the method Microsoft supports.",
      "consequence": "If the same software is needed again, the client downloads it again.",
      "safety": "Safe", "scope": "Machine", "category": "ManagedContent",
      "defaultSelected": true, "ownedBy": "Configuration Manager client",
      "requiresSignals": [ "ConfigMgrClient" ],
      "targets": [ { "path": "{WinDir}\\ccmcache" } ],
      "action": { "type": "ConfigMgrCache", "parameters": { "minDaysSinceReference": "7" } },
      "estimate": "Api"
    },
    {
      "id": "machine.memory-dumps",
      "title": "System memory dumps",
      "summary": "Snapshots Windows saved after a system crash.",
      "description": "After a blue screen or a hardware problem, Windows saves memory snapshots so the cause can be found.",
      "whySafe": "They are only used to diagnose past crashes.",
      "consequence": "If your IT team is investigating crashes on this PC, they may need these files. Keep them if you have an open ticket.",
      "safety": "Review", "scope": "Machine", "category": "CachesTemp",
      "targets": [
        { "path": "{WinDir}\\MEMORY.DMP", "mode": "File" },
        { "path": "{WinDir}\\Minidump", "include": [ "*.dmp" ] },
        { "path": "{WinDir}\\LiveKernelReports", "include": [ "*.dmp" ] }
      ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "machine.previous-windows",
      "title": "Previous Windows installation",
      "summary": "Windows.old and leftovers from Windows setup.",
      "description": "After a Windows upgrade, your previous version of Windows and setup files are kept for a while.",
      "whySafe": "Removed with Windows' own Disk Cleanup. Windows also removes them automatically after about 10 days.",
      "consequence": "You can no longer go back to the previous version of Windows.",
      "safety": "Review", "scope": "Machine", "category": "UpgradeLeftovers",
      "targets": [
        { "path": "{SystemDrive}\\Windows.old", "mode": "WholeFolder" },
        { "path": "{SystemDrive}\\$WINDOWS.~BT", "mode": "WholeFolder" },
        { "path": "{SystemDrive}\\$Windows.~WS", "mode": "WholeFolder" },
        { "path": "{SystemDrive}\\ESD", "mode": "WholeFolder" }
      ],
      "action": { "type": "DiskCleanupHandlers", "parameters": { "handlers": "Previous Installations|Temporary Setup Files|Windows Upgrade Log Files|Windows ESD installation files" } },
      "preconditions": { "requiresCleanmgr": true },
      "longRunning": true, "settingsUri": "ms-settings:storagesense"
    },
    {
      "id": "machine.setup-leftovers",
      "title": "Leftover setup and driver folders",
      "summary": "Folders left by update tools, PC reset and driver installers.",
      "description": "Windows update tools, PC reset, and graphics or HP driver installers leave extracted files in folders on C:.",
      "whySafe": "These folders hold extracted setup files and logs that aren't needed after installation. Choose each folder yourself.",
      "consequence": "Driver installers extracted here would need to be downloaded again for a reinstall.",
      "safety": "Review", "scope": "Machine", "category": "UpgradeLeftovers",
      "targets": [
        { "path": "{SystemDrive}\\$GetCurrent", "mode": "WholeFolder" },
        { "path": "{SystemDrive}\\$SysReset", "mode": "WholeFolder" },
        { "path": "{SystemDrive}\\NVIDIA", "mode": "WholeFolder" },
        { "path": "{SystemDrive}\\AMD", "mode": "WholeFolder" },
        { "path": "{SystemDrive}\\SWSetup", "mode": "WholeFolder" }
      ],
      "action": { "type": "DeleteItems", "itemSelection": "PerItem" }
    },
    {
      "id": "machine.office-update-downloads",
      "title": "Office update downloads",
      "summary": "Staged Microsoft 365 Apps update files older than 7 days.",
      "description": "Microsoft 365 Apps download update files here before installing them.",
      "whySafe": "Only files older than 7 days are removed, and only when Office isn't updating.",
      "consequence": "If an update was waiting, Office downloads it again.",
      "safety": "Advanced", "scope": "Machine", "category": "ManagedContent",
      "ownedBy": "Microsoft 365 Apps (Click-to-Run)",
      "targets": [ { "path": "{ProgramFiles}\\Microsoft Office\\Updates\\Download\\PackageFiles", "minAgeDays": 7 } ],
      "action": { "type": "DeleteMatchingFiles" },
      "preconditions": { "processesNotRunning": [ { "name": "OfficeC2RClient", "displayName": "the Office update" } ] }
    },
    {
      "id": "machine.intune-leftovers",
      "title": "Intune app install leftovers",
      "summary": "Old files from Intune app downloads and installs.",
      "description": "When Intune installs apps (including third-party apps published by Patch My PC), it downloads and unpacks them here. Failed or interrupted installs can leave files behind.",
      "whySafe": "Only files older than 7 days are removed, and only when no Intune installation is running. Intune downloads content again if it needs it.",
      "consequence": "An app that Intune retries is downloaded again.",
      "safety": "Advanced", "scope": "Machine", "category": "ManagedContent",
      "ownedBy": "Microsoft Intune Management Extension",
      "requiresSignals": [ "IntuneManagementExtension" ],
      "targets": [
        { "path": "{WinDir}\\IMECache", "minAgeDays": 7 },
        { "path": "{ProgramFilesX86}\\Microsoft Intune Management Extension\\Content\\Incoming", "minAgeDays": 7 },
        { "path": "{ProgramFilesX86}\\Microsoft Intune Management Extension\\Content\\Staging", "minAgeDays": 7 }
      ],
      "action": { "type": "DeleteMatchingFiles" },
      "preconditions": { "processesNotRunning": [ { "name": "AgentExecutor", "displayName": "an Intune app installation" } ] }
    },
    {
      "id": "machine.patchmypc-logs",
      "title": "Old Patch My PC logs",
      "summary": "Patch My PC client logs older than 60 days.",
      "description": "The Patch My PC client writes logs when it installs or updates apps.",
      "whySafe": "Only logs older than 60 days are removed. Recent logs your IT team may need are kept.",
      "consequence": "Older Patch My PC troubleshooting history is gone.",
      "safety": "Advanced", "scope": "Machine", "category": "ManagedContent",
      "ownedBy": "Patch My PC",
      "requiresSignals": [ "PatchMyPc" ],
      "targets": [ { "path": "{ProgramData}\\PatchMyPC\\Logs", "include": [ "*.log", "*.lo_" ], "minAgeDays": 60, "recurse": false } ],
      "action": { "type": "DeleteMatchingFiles" }
    },
    {
      "id": "machine.component-store",
      "title": "Windows component store cleanup",
      "summary": "Remove superseded Windows components with DISM.",
      "description": "Windows keeps older versions of system components after updates.",
      "whySafe": "Uses Windows' own DISM cleanup, the same cleanup Windows runs on a schedule. Storage Pilot does not use the /ResetBase option.",
      "consequence": "Takes 10 to 30 minutes and can't be stopped once started. Recently installed updates can still be uninstalled.",
      "safety": "Advanced", "scope": "Machine", "category": "WindowsSystem",
      "action": { "type": "DismComponentCleanup" },
      "estimate": "None", "longRunning": true
    },
    {
      "id": "machine.driver-packages",
      "title": "Old driver packages",
      "summary": "Older versions of drivers Windows kept after updates.",
      "description": "Windows keeps older versions of drivers after newer ones are installed.",
      "whySafe": "Removed with Windows' own Disk Cleanup, which keeps the drivers currently in use.",
      "consequence": "You can't roll a device back to an older driver version.",
      "safety": "Advanced", "scope": "Machine", "category": "WindowsSystem",
      "action": { "type": "DiskCleanupHandlers", "parameters": { "handlers": "Device Driver Packages" } },
      "preconditions": { "requiresCleanmgr": true },
      "estimate": "None", "longRunning": true, "settingsUri": "ms-settings:storagesense"
    },
    {
      "id": "machine.stale-profiles",
      "title": "Unused user profiles",
      "summary": "Profiles on this PC that haven't been used for 90 days or more.",
      "description": "User profiles from former staff or one-time sign-ins can stay on a PC for years.",
      "whySafe": "Profiles are removed through Windows' own profile management, which also cleans up the registry. Profiles that are signed in, or that your IT team protects, are never offered.",
      "consequence": "Everything stored in those profiles on this PC is deleted, including files that were never backed up. The person gets a new profile if they sign in again.",
      "safety": "Advanced", "scope": "Machine", "category": "UserDocuments",
      "action": { "type": "RemoveUserProfiles", "itemSelection": "PerItem", "parameters": { "minDaysUnused": "90" } },
      "estimate": "Special"
    },

    { "id": "info.hibernation", "title": "Hibernation file", "summary": "Lets your PC hibernate and start quickly.",
      "description": "hiberfil.sys stores memory contents when your PC hibernates or uses Fast Startup.",
      "whySafe": "Storage Pilot never deletes it.", "consequence": "Its size is controlled by your power settings, usually managed by IT.",
      "safety": "InfoOnly", "scope": "Machine", "category": "SystemFiles",
      "targets": [ { "path": "{SystemDrive}\\hiberfil.sys", "mode": "File" } ], "action": { "type": "InfoOnly" } },
    { "id": "info.pagefile", "title": "Page file and swap file", "summary": "Used by Windows memory management.",
      "description": "pagefile.sys and swapfile.sys extend your PC's memory. Windows sizes them automatically.",
      "whySafe": "Storage Pilot never deletes them.", "consequence": "Don't delete these files.",
      "safety": "InfoOnly", "scope": "Machine", "category": "SystemFiles",
      "targets": [ { "path": "{SystemDrive}\\pagefile.sys", "mode": "File" }, { "path": "{SystemDrive}\\swapfile.sys", "mode": "File" } ],
      "action": { "type": "InfoOnly" } },
    { "id": "info.system-restore", "title": "System protection and shadow copies", "summary": "Restore points and shadow copies.",
      "description": "Restore points and shadow copies are kept in a protected folder that Windows manages.",
      "whySafe": "Storage Pilot never touches them.", "consequence": "Ask your IT team if you think restore points use too much space.",
      "safety": "InfoOnly", "scope": "Machine", "category": "WindowsSystem",
      "targets": [ { "path": "{SystemDrive}\\System Volume Information", "mode": "WholeFolder" } ], "action": { "type": "InfoOnly" } },
    { "id": "info.unaccounted", "title": "Space we couldn't see", "summary": "Used space not linked to any file we could read.",
      "description": "This includes file system data, shadow copies, and folders Storage Pilot didn't have permission to read.",
      "whySafe": "Nothing to clean here.", "consequence": "Restart as administrator to see more of your drive.",
      "safety": "InfoOnly", "scope": "Machine", "category": "Other",
      "action": { "type": "InfoOnly" }, "estimate": "Special" },
    { "id": "info.installer-cache", "title": "Windows Installer cache", "summary": "Needed to repair, update and uninstall apps.",
      "description": "C:\\Windows\\Installer holds copies of installers that Windows needs to repair, update and remove apps.",
      "whySafe": "Storage Pilot never deletes it.", "consequence": "Never delete this folder. Apps could no longer be updated or removed.",
      "safety": "InfoOnly", "scope": "Machine", "category": "WindowsSystem",
      "targets": [ { "path": "{WinDir}\\Installer", "mode": "WholeFolder" } ], "action": { "type": "InfoOnly" } },
    { "id": "info.package-cache", "title": "App package cache", "summary": "Needed to repair and uninstall apps.",
      "description": "C:\\ProgramData\\Package Cache holds installers that apps need for repair and removal.",
      "whySafe": "Storage Pilot never deletes it.", "consequence": "Never delete this folder.",
      "safety": "InfoOnly", "scope": "Machine", "category": "Applications",
      "targets": [ { "path": "{ProgramData}\\Package Cache", "mode": "WholeFolder" } ], "action": { "type": "InfoOnly" } },
    { "id": "info.winsxs", "title": "Windows component store", "summary": "Shared Windows system components.",
      "description": "WinSxS looks huge in File Explorer because most of its files are shared with other Windows folders. The size here counts shared files only once.",
      "whySafe": "Storage Pilot never deletes it directly.", "consequence": "Use 'Windows component store cleanup' (Advanced) to reduce it safely.",
      "safety": "InfoOnly", "scope": "Machine", "category": "WindowsSystem",
      "targets": [ { "path": "{WinDir}\\WinSxS", "mode": "WholeFolder" } ], "action": { "type": "InfoOnly" } },
    { "id": "info.outlook-active", "title": "Outlook offline mailbox", "summary": "Offline copy of the mailbox you use now.",
      "description": "Outlook keeps your mailbox offline in an .ost file so it works without internet.",
      "whySafe": "Storage Pilot never deletes an active mailbox file.", "consequence": "To shrink it, reduce 'Download email for the past' in Outlook account settings, if your IT team allows it.",
      "safety": "InfoOnly", "scope": "User", "category": "MailData",
      "targets": [ { "path": "{LocalAppData}\\Microsoft\\Outlook", "include": [ "*.ost" ], "recurse": false } ],
      "action": { "type": "InfoOnly" }, "estimate": "Special" },
    { "id": "info.virtual-disks", "title": "Virtual disks", "summary": "Disk files used by WSL, Docker and virtual machines.",
      "description": "Virtual disk files (.vhdx, .vhd, .vmdk, .vdi) grow as the system inside them uses space, and rarely shrink on their own.",
      "whySafe": "Storage Pilot never deletes virtual disks.", "consequence": "Compact or remove them with the tool that owns them: WSL, Docker Desktop or Hyper-V Manager.",
      "safety": "InfoOnly", "scope": "Machine", "category": "VirtualDisks",
      "action": { "type": "InfoOnly" }, "estimate": "Special" },
    { "id": "info.onedrive-pinned", "title": "OneDrive files kept on this device", "summary": "Files set to 'Always keep on this device'.",
      "description": "These OneDrive files are kept on this PC at all times.",
      "whySafe": "Storage Pilot doesn't change them.", "consequence": "In File Explorer, right-click a folder and choose 'Free up space' to make it online-only.",
      "safety": "InfoOnly", "scope": "User", "category": "CloudSync",
      "targets": [ { "path": "{OneDrive}" } ], "action": { "type": "InfoOnly" }, "estimate": "Special" },
    { "id": "info.managed-content", "title": "IT-managed software content", "summary": "Folders that belong to your IT team's management tools.",
      "description": "Configuration Manager, Intune, Windows Update, Patch My PC and other IT tools keep content in these folders.",
      "whySafe": "Storage Pilot cleans these only through each tool's supported method (see the related items).", "consequence": "Ask your IT team about anything not covered by a cleanup item.",
      "safety": "InfoOnly", "scope": "Machine", "category": "ManagedContent",
      "targets": [
        { "path": "{WinDir}\\ccmcache", "mode": "WholeFolder" },
        { "path": "{WinDir}\\IMECache", "mode": "WholeFolder" },
        { "path": "{ProgramFilesX86}\\Microsoft Intune Management Extension\\Content", "mode": "WholeFolder" },
        { "path": "{WinDir}\\SoftwareDistribution", "mode": "WholeFolder" },
        { "path": "{ProgramData}\\PatchMyPC", "mode": "WholeFolder" },
        { "path": "{ProgramFilesX86}\\Tanium", "mode": "WholeFolder" },
        { "path": "{ProgramFilesX86}\\BigFix Enterprise", "mode": "WholeFolder" }
      ],
      "action": { "type": "InfoOnly" } },
    { "id": "info.other-profiles", "title": "Other people's profiles", "summary": "Other user profiles on this PC that we can't measure.",
      "description": "Other people who signed in to this PC have their own profiles. Storage Pilot can't read them without administrator rights.",
      "whySafe": "Nothing to clean here.", "consequence": "Restart as administrator, or ask your IT team, to see and clean unused profiles.",
      "safety": "InfoOnly", "scope": "Machine", "category": "UserDocuments",
      "action": { "type": "InfoOnly" }, "estimate": "Special" },
    { "id": "info.fslogix", "title": "Profile container in use", "summary": "Your profile is stored in an FSLogix container.",
      "description": "On this PC your user profile lives in a profile container, not directly on C:.",
      "whySafe": "Nothing to clean here.", "consequence": "Cleaning your profile frees space in the container, which your IT team manages.",
      "safety": "InfoOnly", "scope": "Machine", "category": "Other",
      "requiresSignals": [ "FsLogixProfiles" ], "action": { "type": "InfoOnly" }, "estimate": "Special" },
    { "id": "info.reserved-storage", "title": "Reserved storage", "summary": "Space Windows keeps free for updates.",
      "description": "Windows reserves some space so updates can always install.",
      "whySafe": "Managed by Windows.", "consequence": "Don't turn reserved storage off unless your IT team tells you to.",
      "safety": "InfoOnly", "scope": "Machine", "category": "WindowsSystem",
      "action": { "type": "InfoOnly" }, "estimate": "None" }
  ]
}
```
Notes:
- `info.*` rules with `Scope: Machine` are still shown to standard users. The `NeedsAdmin` status does **not** apply to `InfoOnly` rules (§12.8 step 6).
- `user.*` InfoOnly rules (`info.outlook-active`, `info.onedrive-pinned`) are listed under `info.*` ids by design. The validator's rule 4 applies to `Scope`, not the id prefix.

### 13.3 Item rules for `PerItem` findings
| Rule | Item kind | One item per | Note text |
|---|---|---|---|
| user.downloads-installers | File | matching file | — |
| user.large-files | File | matching file | `.pst` never appears (excluded); OneDrive excluded |
| user.old-outlook-ost | File | matching `.ost` | "Last updated {date}" |
| user.dev-caches | FolderContents | existing target folder | the tool name (npm, NuGet, pip, Yarn, Gradle) |
| user.onedrive-free-up-space | FolderContents | each **top-level folder** in each OneDrive root, plus one item for files directly in the root | "{n} files" |
| machine.setup-leftovers | WholeFolder | existing target folder | — |
| machine.stale-profiles | Profile | eligible profile (§15.6.9) | "Last used {date}" |
| machine.configmgr-cache (Bulk, items for display only) | CacheElement | eligible element | "Main file: {largest file name in the element folder}" when the folder is in the scan tree |

### 13.4 Special estimators (`EstimateSource.Special`)
| Rule | How to compute |
|---|---|
| user.onedrive-free-up-space | For each OneDrive root node: files where `!CloudOnlineOnly && !CloudPinned && Allocated > 0 && NewestTimestamp <= now - minDaysSinceWrite`. Sum `AttributedAllocated`. |
| machine.stale-profiles | `IProfileRemover.GetCandidates(...)` (elevated only; when not elevated → `NotApplicable`). Bytes per profile = scan node `TotalAllocated` of its `LocalPath` (0 and `Approximate` if unreadable). |
| info.unaccounted | `scan.UnaccountedBytes`. Items: first 20 `AccessDeniedPaths` as `Aggregate` items. |
| info.outlook-active | `.ost` files in the target with `LastWriteFileTime` within 30 days. |
| info.virtual-disks | All files in the whole tree with `Category == VirtualDisks`. Items: each file. |
| info.onedrive-pinned | Files under OneDrive roots with `CloudPinned`. |
| info.other-profiles | When not elevated: count children of the `{UsersRoot}` node with `AccessDenied` (excluding `Public`, `Default`, `All Users`, `Default User`). Bytes unknown. `NothingFound` if the count is 0 or the app is elevated. |
| info.fslogix | No size. Status `Available` when the signal is true. |

---

## 14. Safety guard

Namespace `StoragePilot.Core.Safety`. This is the most important code in the product. Requirements FR-CLN-04, FR-POL-04, NFR-12.

### 14.1 Principle
A deletion is allowed only if **all** of these are true:
1. The path is **inside an allowed root** that came from a rule target resolved at execution time (allow list).
2. The path is **not inside a protected location** (deny list), unless an explicit, narrow **exception** covers it.
3. The path passes **shape checks**: fully qualified, normalized, on the system drive, no streams, no 8.3 short names, no links on the way.
4. It is not excluded by the user or by policy, and policy is not report-only.

### 14.2 `PathUtil`
```csharp
namespace StoragePilot.Core.Safety;

/// <summary>Path helpers. ALL path comparisons in the product go through these methods (G-07).</summary>
public static class PathUtil
{
    /// <summary>"C:\" (from %SystemDrive%).</summary>
    public static string SystemDriveRoot { get; } =
        (System.Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\";

    /// <summary>Full path, no trailing backslash except for a drive root ("C:\").</summary>
    public static string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string full = Path.GetFullPath(path);
        if (full.Length > 3 && full.EndsWith('\\'))
        {
            full = full.TrimEnd('\\');
        }

        return full;
    }

    /// <summary>"C:\x" → "\\?\C:\x". Use ONLY for direct Win32 calls.</summary>
    public static string ToLongPathForm(string normalizedPath) =>
        normalizedPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? normalizedPath : @"\\?\" + normalizedPath;

    /// <summary>True if path equals root or is inside it. "C:\Windows" does NOT contain "C:\WindowsApps".</summary>
    public static bool IsSameOrUnder(string path, string root)
    {
        if (path.Length < root.Length) return false;
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
        if (path.Length == root.Length) return true;
        return root.EndsWith('\\') || path[root.Length] == '\\';
    }

    /// <summary>True if path is inside root and not equal to it.</summary>
    public static bool IsStrictlyUnder(string path, string root) =>
        path.Length > root.Length && IsSameOrUnder(path, root);

    public static string Join(string first, string second) => Path.Join(first, second);

    public static bool PathEquals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>True if any segment looks like an 8.3 short name (e.g. "PROGRA~1").</summary>
    public static bool ContainsShortNameSegment(string path)
    {
        foreach (string segment in path.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            int tilde = segment.IndexOf('~');
            if (tilde > 0 && tilde < segment.Length - 1 && char.IsAsciiDigit(segment[tilde + 1]) && segment.Length <= 12)
            {
                return true;
            }
        }

        return false;
    }
}
```
Note: inside `StoragePilot.Core.*`, write `System.Environment` (fully qualified) if any folder or namespace named `Environment` could be in scope. We named the folder `Platform` to avoid this.

### 14.3 `DenyList`
`DenyList` is built from `IKnownPaths`, the list of profile folders under `{UsersRoot}`, and the OneDrive roots. All entries are normalized full paths.

**A. Absolute deny (no exception can ever override these):**
| Entry |
|---|
| `{WinDir}\Installer` |
| `{WinDir}\WinSxS` |
| `{WinDir}\System32` |
| `{WinDir}\SysWOW64` |
| `{WinDir}\Boot` |
| `{ProgramData}\Package Cache` |
| `{ProgramData}\Microsoft\Windows Defender` |
| `{ProgramData}\Microsoft\Crypto` |
| `{SystemDrive}\System Volume Information` |
| `{SystemDrive}\Recovery` |
| `{SystemDrive}\Boot` |
| `{SystemDrive}\EFI` |
| `{SystemDrive}\$WinREAgent` |
| `{SystemDrive}\$Recycle.Bin` (emptied only via `SHEmptyRecycleBinW`, never by path) |
| `{SystemDrive}\Config.Msi` |
| `{SystemDrive}\Documents and Settings` |
| `{UsersRoot}\Default`, `{UsersRoot}\Default User`, `{UsersRoot}\All Users`, `{UsersRoot}\Public` |
| For every profile `P`: `P\AppData\Roaming\Microsoft\Protect`, `P\AppData\Roaming\Microsoft\Credentials`, `P\AppData\Local\Microsoft\Credentials`, `P\AppData\Roaming\Microsoft\SystemCertificates`, `P\AppData\Roaming\Microsoft\Crypto`, `P\AppData\Local\Microsoft\Vault`, `P\AppData\Local\Microsoft\Office`, `P\AppData\Local\Microsoft\OneDrive` |
| Every OneDrive root (`OneDriveAccount.UserFolder`) |

**B. Protected prefixes (deny unless an exception in C covers the path):**
| Entry |
|---|
| `{WinDir}` |
| `{ProgramFiles}` |
| `{ProgramFilesX86}` |
| `{ProgramData}` |
| For every profile `P`: `P\AppData\Roaming\Microsoft\Windows`, `P\AppData\Local\Microsoft\Windows`, `P\AppData\Local\Packages` |

**C. Exceptions (allowed roots inside B):**
| Exception | Used by |
|---|---|
| `{WinDir}\Temp` | machine.windows-temp |
| `{WinDir}\SoftwareDistribution\Download` | machine.windows-update-cache |
| `{WinDir}\Logs\CBS` | machine.cbs-logs |
| `{WinDir}\Minidump` | machine.memory-dumps |
| `{WinDir}\LiveKernelReports` | machine.memory-dumps |
| `{WinDir}\MEMORY.DMP` (file) | machine.memory-dumps |
| `{WinDir}\IMECache` | machine.intune-leftovers |
| `{ProgramFilesX86}\Microsoft Intune Management Extension\Content\Incoming` | machine.intune-leftovers |
| `{ProgramFilesX86}\Microsoft Intune Management Extension\Content\Staging` | machine.intune-leftovers |
| `{ProgramFiles}\Microsoft Office\Updates\Download\PackageFiles` | machine.office-update-downloads |
| `{ProgramData}\Microsoft\Windows\WER\ReportArchive`, `…\ReportQueue`, `…\Temp` | machine.error-reports |
| `{ProgramData}\PatchMyPC\Logs` | machine.patchmypc-logs |
| `P\AppData\Local\Microsoft\Windows\WER\ReportArchive`, `…\ReportQueue`, `…\Temp` | user.error-reports |
| `P\AppData\Local\Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams` | user.teams-cache |

**D. Protected file names (anywhere), matched with `FileSystemName.MatchesSimpleExpression`, ignore case:**
`pagefile.sys`, `hiberfil.sys`, `swapfile.sys`, `bootmgr`, `BOOTNXT`, `ntuser.*`, `UsrClass.dat*`, `*.pst`.

**E. Protected root-level folder names** (direct children of `{SystemDrive}`; used by manual recycle, §14.6):
`Windows`, `Program Files`, `Program Files (x86)`, `ProgramData`, `Users`, `Recovery`, `Boot`, `EFI`, `System Volume Information`, `$Recycle.Bin`, `$WinREAgent`, `$WINDOWS.~BT`, `$Windows.~WS`, `Windows.old`, `ESD`, `Config.Msi`, `Documents and Settings`, `PerfLogs`, `$SysReset`, `$GetCurrent`.

```csharp
public sealed class DenyList
{
    public DenyList(IKnownPaths paths, IReadOnlyList<string> profileFolders, IReadOnlyList<string> oneDriveRoots) { … }

    public bool IsAbsolutelyDenied(string normalizedPath, bool includeOneDriveRoots = true); // false only for manual recycle (§14.6)
    public bool IsProtectedWithoutException(string normalizedPath);   // in B and not covered by C
    public bool IsProtectedFileName(string fileName);                 // D
    public bool IsProtectedRootFolder(string normalizedPath);         // E: path is or is under one of these
    public bool IsRootAllowed(string normalizedRoot);                 // for the validator: !A && !B-without-C
}
```
Unit tests must also verify that **no exception in C lies inside an entry of A** (a startup self-check, §22.3).

### 14.4 `SafetyVerdict` and `PathSafetyGuard`
```csharp
namespace StoragePilot.Core.Safety;

public readonly record struct SafetyVerdict(bool Allowed, string Reason)
{
    public static SafetyVerdict Allow() => new(true, "OK");
    public static SafetyVerdict Deny(string reason) => new(false, reason);
}

public enum DeleteIntent { FileUnderRoot, ExactFile, EmptyDirectoryUnderRoot, WholeFolderRoot }

public sealed class PathSafetyGuard
{
    public PathSafetyGuard(DenyList denyList, PolicySettings policy, IReadOnlyList<string> userExclusions, Serilog.ILogger log) { … }

    public SafetyVerdict CheckDelete(string fullPath, IReadOnlyList<string> allowedRoots, DeleteIntent intent);
    public SafetyVerdict CheckManualRecycle(string fullPath, EnvironmentInfo env, out string? warning);
}
```

**`CheckDelete` algorithm (implement in this exact order; return at the first failure):**
1. `policy.ReportOnly` ⇒ Deny `"Cleaning is turned off by your organization"`.
2. Null or empty, or `!Path.IsPathFullyQualified(fullPath)` ⇒ Deny `"Not a full path"`.
3. Starts with `\\` (UNC, device or `\\?\` path) ⇒ Deny `"Unsupported path form"`.
4. `fullPath.IndexOf(':', 2) >= 0` ⇒ Deny `"Alternate data streams are not allowed"`.
5. `PathUtil.ContainsShortNameSegment(fullPath)` ⇒ Deny `"Short (8.3) path names are not allowed"`.
6. `normalized = PathUtil.Normalize(fullPath)`. If `!PathUtil.PathEquals(normalized, fullPath.TrimEnd('\\'))` ⇒ Deny `"Path is not normalized"` (catches `..`, `.`, double slashes, and forward slashes).
7. `!PathUtil.IsStrictlyUnder(normalized, PathUtil.SystemDriveRoot)` ⇒ Deny `"Not on the system drive"`.
8. `denyList.IsProtectedFileName(Path.GetFileName(normalized))` ⇒ Deny `"Protected file"`.
9. `denyList.IsAbsolutelyDenied(normalized)` ⇒ Deny `"Protected system location"`.
10. Allowed root check:
    - `FileUnderRoot` / `EmptyDirectoryUnderRoot`: some root with `IsStrictlyUnder(normalized, root)`.
    - `ExactFile` / `WholeFolderRoot`: some root with `PathEquals(normalized, root)` **or** `IsStrictlyUnder(normalized, root)`.
    - None ⇒ Deny `"Outside the cleanup location"`.
11. `denyList.IsProtectedWithoutException(normalized)` ⇒ Deny `"Protected location"`.
12. Under any user exclusion or `policy.ExcludedPaths` ⇒ Deny `"Excluded"`.
13. **Link check:** for each directory from the matched allowed root (inclusive) down to the path's parent, if it exists and has `FileAttributes.ReparsePoint` ⇒ Deny `"Path goes through a link"`. The target itself being a reparse point ⇒ Deny `"Links are never deleted"`. Cache verified directories in a `ConcurrentDictionary<string, bool>` (`OrdinalIgnoreCase`) for the guard's lifetime, which is one cleanup session.
14. Allow.

Log every Deny at `Debug` (bulk) or `Warning` (per-item rules and manual recycle) with the path and reason.

### 14.5 Mandatory guard tests
Each must exist as a separate `[Fact]` or `[InlineData]` case (§22.3):
- `C:\Windows\System32\kernel32.dll` with root `C:\Windows\Temp` → denied.
- `C:\Windows\Temp\..\System32\x.dll` → denied (not normalized).
- `C:\WINDOWS\TEMP\a.tmp` with root `C:\Windows\Temp` → allowed (case-insensitive).
- `C:\Windows\TempX\a.tmp` with root `C:\Windows\Temp` → denied (prefix trick).
- `C:\Windows\Temp` itself with `FileUnderRoot` → denied.
- `C:\PROGRA~1\x` → denied (short name).
- `C:\Windows\Temp\a.txt:stream` → denied.
- `\\server\share\x`, `\\?\C:\Windows\Temp\x` → denied.
- `D:\Temp\x` → denied (not system drive).
- `C:\Users\dana\AppData\Roaming\Microsoft\Protect\x` even with that folder as root → denied (absolute).
- `C:\Users\dana\Documents\mail.pst` → denied (protected file name).
- Report-only policy → everything denied.
- A junction inside the root pointing to `C:\Windows` → files reached "through" it are denied.

### 14.6 Manual recycle (`CheckManualRecycle`, Explore context menu)
Steps 1–9 and 12–13 of `CheckDelete` apply (absolute denies, protected names, links, exclusions). Then the path must satisfy **one** of:
- **A.** It is strictly inside a profile folder `P` that is the interactive user's profile (or any profile when elevated). Inside `P\AppData` (approved change: human request after Phase 8), it must be **strictly under** `P\AppData\Local`, `P\AppData\Roaming` or `P\AppData\LocalLow`; it must not be `P\AppData\Local\Temp` itself (apps expect `%TEMP%` to exist; its contents are fine); and it must not be protected without an exception (`DenyList.IsProtectedWithoutException`: `…\Microsoft\Windows` and `P\AppData\Local\Packages`, where Windows manages Store apps and WSL distros). The absolute deny entries inside AppData (credentials, keys, Office, OneDrive) are already refused by steps 1–9. A path allowed inside AppData sets `warning` to: "This is app data. The app that owns it may lose its settings or data, or stop working until you reinstall it. You can restore it from the Recycle Bin." (joined with a blank line to the OneDrive warning when both apply).
- **B.** It is under a direct child `X` of `{SystemDrive}` where `X` is **not** in list E (§14.3) and `X` is not under list B. This allows recycling `X` itself (e.g. `C:\Temp`).

Otherwise Deny `"Protected location"`.

If the path is under a OneDrive root, the check **allows** it but sets `warning` to the FR-CLN-12 text, which the UI must show in the confirmation. (OneDrive roots are in the absolute deny list for *rule-based* deletion only. `CheckManualRecycle` evaluates list A without the OneDrive entries.)

---

## 15. Cleanup execution

Namespace `StoragePilot.Core.Cleanup`. Requirements FR-CLN-01 … FR-CLN-13.

### 15.1 Plan and results
```csharp
namespace StoragePilot.Core.Cleanup;

public sealed record CleanupPlan
{
    public required Guid PlanId { get; init; }
    public required DateTime CreatedUtc { get; init; }
    public required string CreatedBySid { get; init; }
    public required string TargetUserSid { get; init; }
    public required IReadOnlyList<CleanupAction> Actions { get; init; }
    public IReadOnlyList<string> UserExclusions { get; init; } = [];   // can only restrict deletion
}

public sealed record CleanupAction
{
    public required string RuleId { get; init; }
    public required ActionType ActionType { get; init; }    // re-checked against the catalog
    public required RuleScope Scope { get; init; }
    public required DeleteMode DeleteMode { get; init; }
    public IReadOnlyList<string> ProfileSids { get; init; } = [];
    public IReadOnlyList<ApprovedItem>? ApprovedItems { get; init; } // PerItem rules only
}

public sealed record ApprovedItem(FindingItemKind Kind, string Path, long Bytes, long LogicalBytes,
                                  long LastWriteFileTime, string? ExternalId);

public enum ActionOutcome { Succeeded, PartiallySucceeded, Failed, Blocked, NotRun, Cancelled, NothingToDo }
public enum SkipReason { InUse, AccessDenied, ChangedSinceScan, Protected, NotFound, PathTooLong, CancelledByUser, Other }

public sealed record SkippedItem(string Path, SkipReason Reason, string? Detail);

public sealed record ActionResult
{
    public required string RuleId { get; init; }
    public required ActionOutcome Outcome { get; init; }
    public long BytesFreed { get; init; }
    public long ItemsDone { get; init; }
    public long ItemsSkipped { get; init; }
    public Dictionary<SkipReason, long> SkipCounts { get; init; } = new();
    public IReadOnlyList<SkippedItem> SkippedSamples { get; init; } = [];   // first 100
    public IReadOnlyList<ApprovedItem> DoneItems { get; init; } = [];      // PerItem executors only: the items that were removed (for audit Item records)
    public string? Message { get; init; }                                    // user-facing
    public TimeSpan Duration { get; init; }
}

public sealed record ActionProgress(string RuleId, long ItemsDone, long ItemsTotal, long BytesFreed, string? CurrentItem);

public sealed record CleanupSessionResult
{
    public required Guid SessionId { get; init; }
    public required DateTime StartedUtc { get; init; }
    public required DateTime FinishedUtc { get; init; }
    public required long FreeBytesBefore { get; init; }
    public required long FreeBytesAfter { get; init; }
    public required IReadOnlyList<ActionResult> Results { get; init; }
    public long MeasuredBytesFreed => Math.Max(0, FreeBytesAfter - FreeBytesBefore);
}
```
`ItemsTotal = -1` means unknown (indeterminate progress).

**`CleanupPlanBuilder`** (Core, static) turns the user's selection into a plan:
```csharp
public static class CleanupPlanBuilder
{
    public static CleanupPlan Build(
        IEnumerable<(Finding Finding, IReadOnlyList<FindingItem>? SelectedItems)> selections,
        EnvironmentInfo environment, DeleteMode personalFilesMode, IReadOnlyList<string> userExclusions);
}
```
- One `CleanupAction` per selected finding. Skip any finding whose status is not `Available` or `NeedsAdmin`, and any `InfoOnly` finding.
- `PlanId = Guid.NewGuid()`, `CreatedUtc = DateTime.UtcNow`, `CreatedBySid = environment.ProcessUserSid`.
- `ProfileSids` = the SIDs in `finding.Profiles`. `TargetUserSid` = `environment.TargetUserProfile?.Sid ?? environment.ProcessUserSid`.
- `PerItem` rules: `ApprovedItems` = the selected items (`Kind`, `Path`, `Bytes`, `LogicalBytes`, `LastWriteFileTime`, `ExternalId`). A PerItem finding with no selected items is skipped.
- `DeleteMode` = the catalog's value, except `RecycleItems` with `personalFilesMode == Permanent` (§18.6.1).

Outcome rules: all items done and none skipped → `Succeeded`; some done and some skipped → `PartiallySucceeded`; none done and some skipped, or an exception → `Failed`; zero items → `NothingToDo`.

### 15.2 `CleanupRunner` and machine-action hosts
```csharp
public interface IMachineActionHost
{
    /// <summary>Runs machine-scope actions: in-process when elevated, or through the elevated worker.</summary>
    Task<IReadOnlyList<ActionResult>> RunAsync(IReadOnlyList<CleanupAction> actions, CleanupPlan plan,
        IProgress<ActionProgress> progress, CancellationToken stopToken);
}

public sealed class CleanupRunner
{
    public CleanupRunner(ExecutorRegistry executors, RuleCatalog catalog, IMachineActionHost machineHost,
                         PreconditionChecker preconditions, AuditLog audit, Serilog.ILogger log,
                         string mutexName = CleanupMutex.DefaultName) { … }   // tests pass a unique mutexName

    public Task<CleanupSessionResult> RunAsync(CleanupPlan plan, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopAfterCurrentItem) { … }

    /// <summary>Executes actions directly (used by RunAsync for user actions, and by the worker / elevated UI).</summary>
    internal Task<IReadOnlyList<ActionResult>> ExecuteDirectAsync(IReadOnlyList<CleanupAction> actions,
        CleanupExecutionContext context, IProgress<ActionProgress> progress, CancellationToken stopToken) { … }
}
```
`RunAsync` steps:
1. Acquire `CleanupMutex` (named `Global\StoragePilot.Cleanup`, `TryAcquire` with zero timeout). If it is not acquired, return a session whose every result is `NotRun` with the message `"Another cleanup is in progress."` The **worker does not take the mutex**: the UI holds it for the whole session, including the worker phase (FR-CLN-09).
2. Validate each action: the rule exists in the catalog, `ActionType` and `Scope` match the catalog, it is not disabled by policy, and it is not `InfoOnly`. Invalid ⇒ `NotRun`, logged as Error.
3. Order: user-scope actions first, then machine actions, with `LongRunning` rules last within each group. Use a stable sort.
4. `FreeBytesBefore = VolumeInfo.Read(...).FreeBytes`.
5. Run user actions with `ExecuteDirectAsync`. For each: check `stopAfterCurrentItem` (if set → `NotRun`), **re-check preconditions** (fail → `Blocked`), run the executor, and catch any `Exception` → `Failed` (logged).
6. Machine actions: `context.Environment.IsElevated` ⇒ `ExecuteDirectAsync`. Otherwise `machineHost.RunAsync` (§16). **Phase 7:** machine executors do not exist yet, so **every** machine action goes to `machineHost` (the temporary `PendingMachineActionHost`, below), even when elevated. **Phase 8** adds the elevated branch and deletes `PendingMachineActionHost`.
7. `FreeBytesAfter = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes`, write audit records (§20.3), and release the mutex in `finally`.

**Audit (Phase 8).** The private audit code of `RunAsync` becomes `internal void WriteAudit(CleanupSessionResult session, IReadOnlyList<CleanupAction> actions, EnvironmentInfo env, bool machine, bool workerUsed)`, where `session.Results[i]` belongs to `actions[i]`. `RunAsync` calls it once with `machine: false` for the whole plan (`workerUsed` = machine actions went to `machineHost`). When elevated, it calls it **again** with `machine: true` for the machine actions only (a session built from those results). `WorkerHost` calls it with `machine: true` (§16.5).

**`InProcessMachineActionHost`** (`Cleanup/InProcessMachineActionHost.cs`, Phase 8, `public InProcessMachineActionHost(Serilog.ILogger log)`): the host for elevated sessions and for the worker's own runner. The runner never calls it when elevated (step 6 runs machine actions directly). If it is called anyway, it returns, for each action, `Failed` with the message `"Machine actions should have run directly."` and logs an Error. It runs nothing.

In `ExecuteDirectAsync`, `executors.Find(action.ActionType)` returning `null` ⇒ `NotRun` with the message `"Not available in this build."`, logged as Error.

**`CleanupMutex`** (`Cleanup/CleanupMutex.cs`). It is a named **`Semaphore`**, not a `Mutex`: a `Mutex` must be released on the thread that acquired it, and `RunAsync` resumes on other threads after each `await` (releasing it would throw `ApplicationException`).
```csharp
public sealed class CleanupMutex : IDisposable
{
    public const string DefaultName = @"Global\StoragePilot.Cleanup";
    private readonly Semaphore _semaphore;
    private bool _held;

    public CleanupMutex(string name = DefaultName)
    {
        _semaphore = new Semaphore(initialCount: 1, maximumCount: 1, name);   // opens the existing one if another process created it
    }

    /// <summary>Zero timeout: true if this session may run.</summary>
    public bool TryAcquire()
    {
        _held = _semaphore.WaitOne(0);
        return _held;
    }

    public void Dispose()
    {
        if (_held)
        {
            _semaphore.Release();
            _held = false;
        }

        _semaphore.Dispose();
    }
}
```
`RunAsync` does `using var mutex = new CleanupMutex(_mutexName);` and returns the all-`NotRun` session when `TryAcquire()` is false.

**`ExecutorRegistry`** (`Cleanup/ExecutorRegistry.cs`):
```csharp
public sealed class ExecutorRegistry
{
    /// <summary>Throws InvalidOperationException if two executors share an ActionType.</summary>
    public ExecutorRegistry(IEnumerable<ICleanupExecutor> executors) { … }

    public ICleanupExecutor? Find(ActionType type);
}
```

**`PendingMachineActionHost`** (`Cleanup/PendingMachineActionHost.cs`, Phase 7 only; Phase 8 deletes it): `RunAsync` returns, for each action, `new ActionResult { RuleId = action.RuleId, Outcome = ActionOutcome.NotRun, Message = "Needs administrator." }`. It runs nothing.

### 15.3 The only two deleters
**`FileDeleter`** (the only class allowed to call `File.Delete` / `Directory.Delete`):
```csharp
public sealed class FileDeleter
{
    public FileDeleter(PathSafetyGuard guard, bool dryRun, Serilog.ILogger log) { … }

    public DeleteOutcome DeleteFile(string fullPath, IReadOnlyList<string> allowedRoots, DeleteIntent intent);
    public DeleteOutcome DeleteEmptyDirectory(string fullPath, IReadOnlyList<string> allowedRoots, DeleteIntent intent);
}

public readonly record struct DeleteOutcome(bool Deleted, SkipReason? Reason, string? Detail);
```
Both are `public` because the public `CleanupExecutionContext` exposes `Deleter` as a `required` member (C# rejects a public type with a less visible `required` member, CS9032/CS0053). Every call still goes through the guard in step 1, so this adds no way around it.
`DeleteFile` steps:
1. `guard.CheckDelete(fullPath, allowedRoots, intent)`. Denied ⇒ `(false, Protected, reason)`.
2. If `dryRun` ⇒ `(true, null, "dry run")`.
3. `try`: read attributes. If `ReadOnly` is set, clear **only** that bit with `File.SetAttributes`. Then `File.Delete(fullPath)`. Return `(true, …)`.
4. `catch (FileNotFoundException or DirectoryNotFoundException)` ⇒ `NotFound`.
   `catch (UnauthorizedAccessException)` ⇒ `AccessDenied`.
   `catch (PathTooLongException)` ⇒ `PathTooLong`.
   `catch (IOException ex)` ⇒ `InUse` if `ex.HResult` is `unchecked((int)0x80070020)` (sharing violation) or `unchecked((int)0x80070021)` (lock violation), otherwise `Other`.
5. Never retry. Never schedule delete-on-reboot. Never change ACLs or ownership.

`DeleteEmptyDirectory`: guard check (intent `EmptyDirectoryUnderRoot` or `WholeFolderRoot`). If `Directory.EnumerateFileSystemEntries(path).Any()` ⇒ return not deleted (no skip counted). Otherwise `Directory.Delete(path, recursive: false)` with the same catches. **Never** call `Directory.Delete(path, recursive: true)`.

**`RecycleBin`** (the only class allowed to call `SHFileOperationW`, `SHEmptyRecycleBinW`, `SHQueryRecycleBinW`):
```csharp
public sealed class RecycleBin
{
    public RecycleBin(bool dryRun, Serilog.ILogger log) { … }   // no guard: callers pass the guard's verdict

    internal DeleteOutcome MoveToRecycleBin(string fullPath, SafetyVerdict verdict, IntPtr ownerWindow);
    public (long Bytes, long Items) Query(string driveRoot);
    public bool Empty(string driveRoot, IntPtr ownerWindow);
}
```
- `MoveToRecycleBin` requires a verdict the caller obtained from `CheckDelete` or `CheckManualRecycle`. If `!verdict.Allowed` ⇒ `Protected`.
- **Dry run:** after the verdict and length checks, `dryRun` ⇒ return `(true, null, "dry run")` without calling `SHFileOperationW`. `Empty` with `dryRun` ⇒ return `true` without calling `SHEmptyRecycleBinW`. `Query` always runs (it changes nothing).
- **Tests:** no test may construct `RecycleBin` with `dryRun: false`. That would move sandbox files into, or empty, the developer's real Recycle Bin.
- If `fullPath.Length >= 260` ⇒ `PathTooLong` (`SHFileOperationW` doesn't support long paths).
- Run `SHFileOperationW` on a **dedicated STA thread** (`new Thread(…) { IsBackground = true }` with `SetApartmentState(ApartmentState.STA)`, then `Join()`), with `wFunc = FO_DELETE`, `pFrom = fullPath + "\0"` (the marshaller adds the second null), and `fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_WANTNUKEWARNING`.
- A return value of 0 with `fAnyOperationsAborted == false` ⇒ deleted. If `fAnyOperationsAborted` is true ⇒ `CancelledByUser` (the user answered "No" to the "too big for the Recycle Bin" warning). Non-zero ⇒ log the code in hex (these are legacy shell codes, not Win32 codes), then **check whether the item is still there**: gone ⇒ deleted (Windows Defender's Controlled folder access was seen returning `0x78` after the folder was already in the Recycle Bin); still there and `0x78` (`DE_ACCESSDENIEDSRC`) ⇒ `AccessDenied` with "Windows security blocked the move. If Controlled folder access is on, allow Storage Pilot in Windows Security, or move the item in File Explorer."; otherwise `Other`. The mapping is `internal static DeleteOutcome InterpretShellResult(int resultCode, bool anyAborted, bool sourceStillExists)`, tested without the shell.
- `Query`: `SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() }`. A result of 0 means success.
- `Empty`: `SHEmptyRecycleBinW(owner, driveRoot, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND)`. Treat `0` **and** `E_UNEXPECTED` (bin already empty) as success.
- `RecycleBin` must only be used in the **UI process running as the interactive user**. The worker never recycles.

### 15.4 `SafeTreeWalker`
```csharp
internal readonly record struct WalkedFile(string FullPath, string Name, long Allocated, long Logical,
                                           uint Attributes, long CreationFileTime, long LastWriteFileTime);

internal static class SafeTreeWalker
{
    /// <summary>Yields files under root. Never enters reparse-point directories (unless allowCloudFolders and the tag is cloud).</summary>
    public static IEnumerable<WalkedFile> EnumerateFiles(string root, bool recurse, bool allowCloudFolders, CancellationToken ct);

    /// <summary>Directories under root (excluding root), deepest first. Never enters reparse points.</summary>
    public static IEnumerable<string> EnumerateDirectoriesDeepestFirst(string root, CancellationToken ct);
}
```
Implement with `DirectoryEnumerator` (§7.4) and an explicit `Stack<string>`, using one buffer per call. That way deletion sees exactly the same attributes and allocated sizes as the scan. A directory is entered only if `TraversalPolicy.Decide` returns `Traverse`, or `TraverseCloud` when `allowCloudFolders` is true (OneDrive executor only).

### 15.5 Executor contract
```csharp
public interface ICleanupExecutor
{
    ActionType Type { get; }

    Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken);
}

public sealed class CleanupExecutionContext
{
    public required EnvironmentInfo Environment { get; init; }
    public required IKnownPaths Paths { get; init; }
    public required PolicySettings Policy { get; init; }
    public required PathTokenResolver Tokens { get; init; }
    public required TargetExpander Targets { get; init; }
    public required PathSafetyGuard Guard { get; init; }
    public required FileDeleter Deleter { get; init; }
    public RecycleBin? RecycleBin { get; init; }            // null in the worker
    public required IReadOnlyList<string> UserExclusions { get; init; }
    public required DateTime NowUtc { get; init; }
    public IntPtr OwnerWindow { get; init; }                // 0 in the worker / CLI
    public bool DryRun { get; init; }
}
```
`ExecutorRegistry` maps `ActionType` → executor. It is built in DI (App) or manually (worker, CLI). An unknown type throws at startup.

**Resolving allowed roots at execution** (every file-deleting executor does this):
1. Profiles = `action.ProfileSids` mapped to `context.Environment.Profiles` by SID. Unknown SIDs are skipped and logged.
2. For each profile (or once for machine rules) and target: `Tokens.Resolve(target.Path, profile)` → `Targets.ExpandLive(...)` → the allowed roots.
3. Each root must pass `DenyList.IsRootAllowed`. If it doesn't, skip the root and log an **Error**. This means a catalog bug.

Progress: report at most every 200 items or 250 ms, whichever comes first. Check `stopToken.IsCancellationRequested` before each item. If set, stop and return `Cancelled` with what was done.

### 15.6 Executors

#### 15.6.1 `DeleteMatchingFilesExecutor` (`DeleteMatchingFiles`)
For each allowed root and its target:
- `Mode == File`: if the file exists and `FileFilter.Matches`, then `Deleter.DeleteFile(path, [root], ExactFile)`.
- `Mode == Directory`: for each `SafeTreeWalker.EnumerateFiles(root, target.Recurse, allowCloudFolders: false)` that passes the filter, call `Deleter.DeleteFile(file, [root], FileUnderRoot)`. Then, **only when `target.Recurse` is true**, for each directory from `EnumerateDirectoriesDeepestFirst(root)`, call `Deleter.DeleteEmptyDirectory(dir, [root], EmptyDirectoryUnderRoot)` (a non-recursive target never touches subfolders, not even empty ones). Never delete `root` itself. The shared walking, tally and progress code lives in the internal `Executors/ExecutorSupport.cs`.
- `BytesFreed` = sum of `Allocated` for deleted files.

#### 15.6.2 `DeleteItemsExecutor` and `RecycleItemsExecutor` (`DeleteItems`, `RecycleItems`)
For each `ApprovedItem` (an action with null or empty `ApprovedItems` ⇒ `NothingToDo`):
1. Compute the rule's live allowed roots for the **target user** profile (machine roots for machine rules). The item path must be `IsSameOrUnder` one of them, or ⇒ skip `Protected`.
2. `File`: `var fi = new FileInfo(path)`. If it doesn't exist ⇒ `NotFound`. If `fi.Length != item.LogicalBytes` or `fi.LastWriteTimeUtc.ToFileTimeUtc() != item.LastWriteFileTime` ⇒ `ChangedSinceScan`. Otherwise:
   - `DeleteItems` → `Deleter.DeleteFile(path, roots, FileUnderRoot)`.
   - `RecycleItems` → `verdict = Guard.CheckDelete(path, roots, FileUnderRoot)`, then `RecycleBin.MoveToRecycleBin(path, verdict, OwnerWindow)`.
3. `FolderContents`: run the §15.6.1 `Directory` logic on that one folder, using the matching target's filter.
4. `WholeFolder`: delete every file under it (no filter) with `FileUnderRoot` against root = the folder. Remove empty directories deepest first. Finally call `DeleteEmptyDirectory(folder, [folder], WholeFolderRoot)`.

`FileInfo` reads metadata only. It does not open the file.

#### 15.6.3 `ConfigMgrCacheExecutor` (`ConfigMgrCache`)
```csharp
public interface IConfigMgrCacheClient
{
    bool IsAvailable();                                   // ProgID resolves
    IReadOnlyList<ConfigMgrCacheElement> GetElements();   // admin required
    void DeleteElement(string cacheElementId);            // admin required
}

public sealed record ConfigMgrCacheElement(string CacheElementId, string ContentId, string Location,
                                           long SizeBytes, DateTime LastReferenceTimeUtc, int ReferenceCount);
```
`ConfigMgrCacheClient` (the only file allowed to use `dynamic`). All calls run on one STA thread:
```csharp
Type? type = Type.GetTypeFromProgID("UIResource.UIResourceMgr");
if (type is null) return Array.Empty<ConfigMgrCacheElement>();
dynamic? manager = null;
dynamic? cacheInfo = null;
try
{
    manager = Activator.CreateInstance(type);
    cacheInfo = manager!.GetCacheInfo();
    var result = new List<ConfigMgrCacheElement>();
    foreach (dynamic element in cacheInfo.GetCacheElements())
    {
        result.Add(new ConfigMgrCacheElement(
            (string)element.CacheElementId,
            (string)element.ContentId,
            (string)element.Location,
            (long)element.ContentSize * 1024L,                     // ContentSize is in KB
            ((DateTime)element.LastReferenceTime).ToUniversalTime(),
            (int)element.ReferenceCount));
    }
    return result;
}
finally
{
    if (cacheInfo is not null) Marshal.FinalReleaseComObject(cacheInfo);
    if (manager is not null) Marshal.FinalReleaseComObject(manager);
}
```
If `foreach` over the dynamic collection throws `RuntimeBinderException` or `InvalidCastException`, iterate `(System.Collections.IEnumerable)cacheInfo.GetCacheElements()` instead. If that also fails, **stop and ask**. Do not switch to PowerShell or WMI on your own.

`DeleteElement` calls `cacheInfo.DeleteCacheElement(id)`. **DO NOT** call `DeleteCacheElementEx` with the force flag. **DO NOT** delete folders inside `ccmcache` directly: Microsoft does not support it, and it corrupts the client's cache tracking.

Executor (`public ConfigMgrCacheExecutor(IConfigMgrCacheClient client, Serilog.ILogger log)`) steps:
1. Not elevated ⇒ `NotRun`, `"Needs administrator."`
2. `minDays = Math.Max(int.Parse(rule.Action.Parameters["minDaysSinceReference"]), policy.ConfigMgrCacheMinDays ?? 0)` (policy can only raise it, §19.2). `RuleEvaluator`'s ConfigMgr estimate uses the same formula.
3. Eligible = `ReferenceCount == 0 && LastReferenceTimeUtc <= NowUtc.AddDays(-minDays)`.
4. For each eligible element (unless `DryRun`): `DeleteElement`. Add `SizeBytes` on success. A `COMException` ⇒ skip `Other`, logged.

#### 15.6.4 `WindowsUpdateCacheExecutor` (`WindowsUpdateCache`)
```csharp
public enum ServiceState { NotFound, Stopped, Running, Other }

public interface IServiceControl
{
    ServiceState GetState(string serviceName);
    bool Stop(string serviceName, TimeSpan timeout);
    bool Start(string serviceName, TimeSpan timeout);
}
```
Steps:
1. Not elevated ⇒ `NotRun`. `WindowsUpdateIdle` precondition re-check ⇒ `Blocked`.
2. `string[] services = ["wuauserv", "bits"]`. Record which were `Running`.
3. `try`:
   - Stop each running service (60 s timeout). If any stop fails ⇒ `Failed`, `"Couldn't pause Windows Update. Try again later."` (still runs `finally`).
   - Delete every file under `{WinDir}\SoftwareDistribution\Download` (`FileUnderRoot`), then empty subdirectories deepest first. Keep the `Download` folder itself.
4. `finally`: start every service that was running before (60 s timeout). If a start fails, log an **Error** and set the message `"Windows Update will restart automatically when it's needed."`

**DO NOT** stop `cryptsvc`, `msiserver`, `dosvc` or `TrustedInstaller`. **DO NOT** change service start types. **DO NOT** touch `SoftwareDistribution\DataStore` or rename `SoftwareDistribution`.

A required test injects a fake `IServiceControl` and a deleter that throws, and asserts that both services are started again (FR acceptance #11).

Constructor: `public WindowsUpdateCacheExecutor(IServiceControl services, Serilog.ILogger log)`. `FileDeleter` never throws (it returns skip reasons), so the test seam is an internal property: `internal Action? DeleteStepOverride { get; init; }`. When set, the executor calls it **instead of** the real delete step (inside the same `try`). The test sets it to `() => throw new IOException("test")`, uses an elevated `EnvironmentInfo` and a fake whose `GetState` returns `Running` for both services, expects the exception from `ExecuteAsync` (the executor does not catch it; the runner turns it into `Failed`), and asserts that `Start` was called for `wuauserv` and `bits`. The delete step itself reuses `ExecutorSupport.ResolveRoots` and `ExecutorSupport.CleanDirectory(root, recurse: true, matches: null, removeEmptyFolders: true, …)`.

#### 15.6.5 `DeliveryOptimizationExecutor` (`DeliveryOptimizationCache`)
```csharp
public interface ISystemToolRunner
{
    Task<ToolResult> RunAsync(string executablePath, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct);
}

public sealed record ToolResult(int ExitCode, bool TimedOut, string StandardOutput, string StandardError);
```
`SystemToolRunner` rules:
- `executablePath` must be fully qualified and `IsStrictlyUnder(Environment.SystemDirectory)`, or throw `ArgumentException`.
- Use `ProcessStartInfo.ArgumentList` (never a single `Arguments` string), `UseShellExecute = false`, `CreateNoWindow = true`, and redirect both output streams, read asynchronously (to avoid deadlock).
- On timeout: return `TimedOut = true` **without killing** the process (G-13), and log a Warning.
- Output is for **logs only**. Never parse it (G-12).

Executor (`public DeliveryOptimizationExecutor(ISystemToolRunner tools, Serilog.ILogger log)`): not elevated ⇒ `NotRun`. Then run `Path.Join(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe")` with arguments `["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "Delete-DeliveryOptimizationCache -Force"]` and a timeout of 15 min. Exit code 0 ⇒ `Succeeded`, with `BytesFreed` = free-space delta measured around this action (clamped ≥ 0). Anything else ⇒ `Failed` (message `"Windows couldn't clear the Delivery Optimization cache."`).

#### 15.6.6 `DiskCleanupHandlerExecutor` (`DiskCleanupHandlers`)
```csharp
public interface IRegistryWriter
{
    IReadOnlyList<string> GetVolumeCacheHandlerNames();
    void SetStateFlag(string handlerName);    // HKLM\...\VolumeCaches\<handler> : StateFlags7391 = 2 (DWORD)
    void ClearStateFlag(string handlerName);  // delete StateFlags7391 if present
}
```
`RegistryWriter` hard-codes the base key `SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches` (64-bit view) and the value name `StateFlags7391`. It rejects handler names that contain `\`. It is the **only** code in the product that writes to the registry.

Executor: `public DiskCleanupHandlerExecutor(IRegistryWriter registry, ISystemToolRunner tools, Serilog.ILogger log)`. Steps:
1. Not elevated ⇒ `NotRun`. `RequiresCleanmgr` precondition ⇒ `Blocked`.
2. `handlers = rule.Action.Parameters["handlers"].Split('|')`.
3. `try`:
   - Clear `StateFlags7391` on **all** handlers (clean slate).
   - Set it on each requested handler that exists. If one is missing on this build, log a Warning and skip it.
   - None set ⇒ `NothingToDo`.
   - Measure free space, then run `Path.Join(Environment.SystemDirectory, "cleanmgr.exe")` with `["/sagerun:7391"]` and a timeout of 120 min. Measure free space again.
   - `BytesFreed` = delta, clamped ≥ 0. A non-zero exit code or a timeout ⇒ `Failed`, message `"Windows Disk Cleanup couldn't finish."`
4. `finally`: clear `StateFlags7391` on all handlers.

#### 15.6.7 `DismComponentCleanupExecutor` (`DismComponentCleanup`)
`public DismComponentCleanupExecutor(ISystemToolRunner tools, Serilog.ILogger log)`. Not elevated ⇒ `NotRun`. Run `Path.Join(Environment.SystemDirectory, "Dism.exe")` with `["/Online", "/Cleanup-Image", "/StartComponentCleanup", "/NoRestart"]` and `Timeout.InfiniteTimeSpan`. The stop token is **not** passed to the process wait, because DISM must not be interrupted. Exit code 0 or 3010 ⇒ `Succeeded` (3010 adds the message `"Restart your PC to finish."`). Any other exit code ⇒ `Failed`, message `"Windows couldn't finish the component store cleanup."` `BytesFreed` = free-space delta. **DO NOT** add `/ResetBase`, `/SPSuperseded` or `/RestoreHealth`.

#### 15.6.8 `OneDriveFreeUpSpaceExecutor` (`OneDriveFreeUpSpace`)
1. `env.IsOverTheShoulder` ⇒ `NotRun` (precondition `RequiresInteractiveUserProcess`).
2. Each approved item's path must be `IsSameOrUnder` one of the interactive user's OneDrive roots. Otherwise skip `Protected`.
3. Walk files with `SafeTreeWalker.EnumerateFiles(path, recurse: true, allowCloudFolders: true, ct)`. A file qualifies if it is **hydrated** (no `OFFLINE`, no `RECALL_ON_DATA_ACCESS`), **not** `PINNED`, `Allocated > 0`, `max(creation, lastWrite)` is older than `minDaysSinceWrite`, and it is not excluded.
4. For each qualifying file (unless `DryRun`): open it with `CreateFileW(longPath, FILE_READ_ATTRIBUTES | FILE_WRITE_ATTRIBUTES, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero)` and call `CfSetPinState(handle, CF_PIN_STATE_UNPINNED, CF_SET_PIN_FLAG_NONE, IntPtr.Zero)`. HRESULT 0 ⇒ count `Allocated` as requested bytes. Non-zero ⇒ skip `Other` with the HRESULT in hex.
5. Message: `"OneDrive frees this space over the next few minutes."` `BytesFreed` holds the **requested** bytes (the sum above); the session's measured free-space delta stays authoritative.

This executor deletes nothing, so it does not use `FileDeleter`. **DO NOT** call `CfDehydratePlaceholder`; only the sync provider should.

#### 15.6.9 `RemoveUserProfilesExecutor` (`RemoveUserProfiles`)
```csharp
public interface IProfileRemover
{
    IReadOnlyList<RemovableProfile> GetCandidates(int minDaysUnused, IReadOnlySet<string> protectedSids,
                                                  string interactiveSid, string processSid);
    void Remove(string sid);
}

public sealed record RemovableProfile(string Sid, string AccountName, string LocalPath, DateTime LastUseUtc);
```
`ProfileRemover.GetCandidates`:
- WMI `root\cimv2`: `SELECT SID, LocalPath, LastUseTime, Loaded, Special FROM Win32_UserProfile`.
- Exclude a profile if any of these hold: `Special == true`; `Loaded == true`; SID is `S-1-5-18/19/20`; SID ends with `-500` (built-in Administrator, often LAPS-managed); SID is the interactive or process SID; SID is in `protectedSids` (from policy, account names translated to SIDs); `LocalPath` is not under `{UsersRoot}`.
- Last use = the later of `LastUseTime` (via `ManagementDateTimeConverter.ToDateTime`, then `.ToUniversalTime()`) and the `LastWriteTimeUtc` of `<LocalPath>\NTUSER.DAT`. Candidate if that is older than `minDaysUnused` days.

`ProfileRemover.Remove(sid)`:
- Validate the SID with a character check: it starts with `S-1-` and contains only digits and `-`. Otherwise throw. This prevents WMI query injection.
- `using var profile = new ManagementObject($"root\\cimv2:Win32_UserProfile.SID='{sid}'"); profile.Delete();`

**DO NOT** delete profile folders with file APIs. **DO NOT** edit `ProfileList` in the registry.

Executor (`public RemoveUserProfilesExecutor(IProfileRemover remover, Serilog.ILogger log)`): not elevated ⇒ `NotRun`. Re-fetch candidates exactly as `RuleEvaluator` does (`minDays = Math.Max(int.Parse(parameters["minDaysUnused"]), policy.StaleProfileDays ?? 0)`; `protectedSids` = the SIDs of `env.Profiles` whose `AccountName` matches an entry of `policy.ProtectedProfiles`, ignoring case; interactive SID = `env.InteractiveUser?.Sid ?? ""`). For each approved item (`ExternalId` = SID): not a candidate any more ⇒ `ChangedSinceScan`. Otherwise `Remove`, adding `item.Bytes` to `BytesFreed` and the item to `DoneItems` (the session's measured delta is the authoritative number). An exception from `Remove` ⇒ skip `Other`, logged.

#### 15.6.10 `EmptyRecycleBinExecutor` (`EmptyRecycleBin`)
Over-the-shoulder ⇒ `NotRun`. Otherwise `(bytes, items) = RecycleBin.Query(SystemDriveRoot)`, then `RecycleBin.Empty(SystemDriveRoot, OwnerWindow)`. Success ⇒ `BytesFreed = bytes`.

---

## 16. Elevation and the worker process

Namespace `StoragePilot.Core.Worker` (protocol, host, client) and `StoragePilot.App.Services.ElevationService`. Requirements FR-ELV-01 … FR-ELV-06.

### 16.1 When the worker is used
| UI process | Plan contains machine actions | What happens |
|---|---|---|
| Not elevated | no | Everything runs in the UI process. |
| Not elevated | yes, `DisableElevation = 0` | User actions run in the UI. Machine actions go to the worker (one UAC prompt). |
| Not elevated | yes, `DisableElevation = 1` | Machine actions can't be selected (they are shown as "Ask your IT team"). |
| Elevated ("Restart as administrator") | any | Everything runs in the UI process. No worker. |

### 16.2 Files and locations
- Work folder: `Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StoragePilot", "Work")`. The UI process runs as the interactive user here, so this is correct.
- Per session `id` (a GUID, format `N`):
  - `plan-{id}.json`: written by the UI before launch. Contains machine actions only.
  - `progress-{id}.jsonl`: appended by the worker, one `WorkerMessage` per line.
  - `cancel-{id}.flag`: created by the UI to request "stop after current item".
- The UI deletes these files after the session through `AppPaths.DeleteOwnFile` (§20.1). Files older than 1 day are removed at app startup.

### 16.3 Protocol messages
```csharp
namespace StoragePilot.Core.Worker;

public enum WorkerMessageType { Started, Progress, ActionResult, Done, Error }

public sealed record WorkerMessage
{
    public required WorkerMessageType Type { get; init; }
    public required DateTime TimestampUtc { get; init; }
    public ActionProgress? Progress { get; init; }
    public ActionResult? Result { get; init; }
    public string? Error { get; init; }
    public int ExitCode { get; init; }
}
```
`CleanupPlan.UserExclusions` (§15.1) carries the user's exclusions so the worker honors them. Exclusions can only *restrict* what is deleted.

**`WorkerProtocol`** (`Worker/WorkerProtocol.cs`, also holding `WorkerMessage` and `WorkerMessageType`): every name, path rule and line format both sides share.
```csharp
public static class WorkerProtocol
{
    public const string Argument = "--elevated-worker";
    public static string PlanFileName(string id) => $"plan-{id}.json";       // id: Guid.ToString("N")
    public static string ProgressFileName(string id) => $"progress-{id}.jsonl";
    public static string CancelFileName(string id) => $"cancel-{id}.flag";

    /// <summary>One compact JSON line, no newline. The shared context is indented, so this uses a compact copy:
    /// new StoragePilotJsonContext(new JsonSerializerOptions(StoragePilotJsonContext.Default.Options) { WriteIndented = false }).</summary>
    public static string ToLine(WorkerMessage message);
    /// <summary>Null for a malformed line (logged by the caller).</summary>
    public static WorkerMessage? FromLine(string line);

    /// <summary>§16.5 step 4. usersRoot and nowUtc are parameters so tests can use a sandbox and a fixed clock.</summary>
    internal static bool ValidatePaths(string planPath, string progressPath, string cancelPath, string usersRoot,
                                       DateTime nowUtc, out string error);
}
```
The plan file is written with `JsonSerializer.Serialize(plan, StoragePilotJsonContext.Default.CleanupPlan)` (indented is fine: it is one document).

### 16.4 Launching the worker (`WorkerClient : IMachineActionHost`)
```csharp
var psi = new ProcessStartInfo(Environment.ProcessPath!)
{
    UseShellExecute = true,      // required for Verb = "runas"
    Verb = "runas",
};
psi.ArgumentList.Add("--elevated-worker");
psi.ArgumentList.Add(planPath);
psi.ArgumentList.Add(progressPath);
psi.ArgumentList.Add(cancelPath);

Process? worker;
try
{
    worker = Process.Start(psi);
}
catch (Win32Exception ex) when (ex.NativeErrorCode == Win32Constants.ERROR_CANCELLED)
{
    // UAC declined (FR-ELV-05): every machine action → NotRun, "Administrator approval wasn't given."
}
```
Polling loop (every 300 ms until `Done` or the process exits):
1. Open `progressPath` with `FileShare.ReadWrite | FileShare.Delete`, seek to the last offset read, and read **complete lines only** (ending in `\n`). Keep any partial last line for the next poll.
2. Deserialize each line with `StoragePilotJsonContext.Default.WorkerMessage`. Forward `Progress` to `IProgress<ActionProgress>` and collect `ActionResult`s.
3. When the stop token fires, create `cancelPath` (empty file).
4. If the process exits without a `Done` message, every action without a result becomes `Failed`, `"The administrator helper stopped unexpectedly."`

**DO NOT** use named pipes, sockets or WCF. The file protocol is deliberately simple.

`WorkerClient` API: `public WorkerClient(string workFolder, Serilog.ILogger log)` (the App passes `AppPaths.Work`). `RunAsync` writes `plan with { Actions = actions }` (machine actions only) to `plan-{id}.json`, launches, polls, and finally deletes the three files with `AppPaths.DeleteOwnFile` (ignoring `FileNotFoundException`). The read step of the polling loop is `internal static IReadOnlyList<string> ReadNewLines(string progressPath, ref long offset, ref string partial)`, so it can be tested without a worker: it returns the complete lines since `offset`, advances `offset`, and keeps an unfinished last line in `partial`.

### 16.5 Worker host (`WorkerHost.Run(string[] args) → int`)
`Program.Main` calls this **before** any WPF object is created. It shows no window. It blocks with `RunAsync(args).GetAwaiter().GetResult()`, which is acceptable because there is no UI thread here.

Steps:
1. `args.Length == 4 && args[0] == "--elevated-worker"`, or exit **2**.
2. Must be elevated, or exit **3**.
3. Configure logging to `%ProgramData%\StoragePilot\Logs\worker-.log` (§20.2).
4. **Validate the plan path** with `WorkerProtocol.ValidatePaths(…, paths.UsersRoot, DateTime.UtcNow, out error)` (any failure → log Error, exit **2**):
   - Fully qualified. The file name is exactly `plan-<32 hex>.json`.
   - The parent folder is `{UsersRoot}\<profile>\AppData\Local\StoragePilot\Work`, checked segment by segment with `PathUtil`.
   - Neither the file nor any folder in that chain is a reparse point.
   - `LastWriteTimeUtc` is within the last **10 minutes**, and the size is under **10 MB**.
   - `progressPath` and `cancelPath` are in the same folder with the same `<id>`.
5. Deserialize the plan.
6. Detect the environment fresh (`EnvironmentDetector`), read policy fresh (`PolicyReader`; **Phase 8** uses `new PolicySettings()` because `PolicyReader` arrives in Phase 9, exactly like the App's DI), and load the embedded catalog fresh (`RuleCatalogLoader.Load()`). **Nothing from the UI process is trusted except rule ids, approved item paths and exclusions**, and all of those are re-validated.
7. For each action: `Scope` must be `Machine`, the rule must exist with the same `ActionType` and `Scope`, it must not be disabled by policy, and it must not be `InfoOnly`. Otherwise ⇒ `NotRun` (logged as Error). **The worker never runs user-scope actions.**
8. Build `CleanupExecutionContext` with a new `DenyList` / `PathSafetyGuard` for this machine, `RecycleBin = null` and `OwnerWindow = IntPtr.Zero`.
9. Poll for `cancelPath` every 500 ms on a background task that cancels the stop token.
10. Write `Started`, then run `CleanupRunner.ExecuteDirectAsync` on a runner built with all executors, `new InProcessMachineActionHost(log)`, `new PreconditionChecker(new SystemProbe())` and `new AuditLog(AppPaths.UserAudit, policy.MachineAuditEnabled ? AppPaths.MachineAudit : null, log)`. Write `Progress` (throttled as in §15.5) and `ActionResult` messages: append one line (`WorkerProtocol.ToLine` + `"\n"`) and `Flush(true)` per message.
11. Write machine audit records: build a `CleanupSessionResult` (`SessionId` = the plan file's id, free space measured before and after in the worker) and call `runner.WriteAudit(session, actions, env, machine: true, workerUsed: true)` (§15.2). Write `Done` with exit code 0, then exit 0.
12. On an unexpected exception: write `Error`, log Fatal, exit **1**.

### 16.6 Restart as administrator (`ElevationService`)
1. Ask: *"Storage Pilot will close and reopen with administrator rights. Your current scan will be lost."* (Continue / Cancel).
2. `Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" })`.
3. Success ⇒ `Application.Current.Shutdown()`. `Win32Exception` with `ERROR_CANCELLED` ⇒ do nothing (the user cancelled UAC).
4. Hidden when `policy.DisableElevation` is set or the process is already elevated.

### 16.7 Security notes
- Elevation always requires a real UAC consent. The worker is not a privilege-escalation path, but it must still refuse plans it didn't expect (step 4) to avoid accidents and tampering by other processes.
- The worker never accepts executable names, command lines, registry paths or arbitrary target paths. It accepts only rule ids, item paths (re-checked against roots **it** resolves), profile SIDs (ignored for machine actions) and exclusions.

---

## 17. Treemap

Namespace `StoragePilot.Core.Treemap` (layout and rendering, pure .NET with no WPF) and `StoragePilot.App.Controls.TreemapView` (WPF host). Requirements FR-VIS-01 … FR-VIS-09, NFR-04.

### 17.1 Sources and licensing
Implement from these published algorithms:
- **Squarified layout:** M. Bruls, K. Huizing, J. J. van Wijk, *"Squarified Treemaps"*, 2000.
- **Cushion shading:** J. J. van Wijk, H. van de Wetering, *"Cushion Treemaps: Visualization of Hierarchical Information"*, 1999.

WinDirStat (the visual reference) is GPL-3.0. **Read nothing from its source code while implementing this section** (G-18). Everything you need is below.

### 17.2 `RectD`
```csharp
namespace StoragePilot.Core.Treemap;

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double Area => Width * Height;

    /// <summary>Half-open containment: [X, Right) × [Y, Bottom). Adjacent rectangles never both contain a point.</summary>
    public bool Contains(double px, double py) => px >= X && px < Right && py >= Y && py < Bottom;
}
```

### 17.3 `Squarifier`
```csharp
namespace StoragePilot.Core.Treemap;

internal static class Squarifier
{
    /// <param name="sizes">Strictly positive values sorted in DESCENDING order.</param>
    /// <param name="bounds">Rectangle to fill.</param>
    /// <param name="output">Receives one rectangle per size, same order. Must have sizes.Length elements.</param>
    public static void Layout(ReadOnlySpan<double> sizes, RectD bounds, Span<RectD> output)
    {
        if (sizes.Length == 0) return;

        double total = 0;
        foreach (double s in sizes) total += s;
        if (total <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
        {
            output.Fill(new RectD(bounds.X, bounds.Y, 0, 0));
            return;
        }

        double scale = bounds.Width * bounds.Height / total;   // pixel area per size unit
        RectD free = bounds;
        int start = 0;
        while (start < sizes.Length)
        {
            double shortSide = Math.Min(free.Width, free.Height);
            int end = start;
            double rowArea = 0;
            double worst = double.PositiveInfinity;
            while (end < sizes.Length)
            {
                double candidateArea = rowArea + sizes[end] * scale;
                double candidateWorst = WorstAspect(sizes[start] * scale, sizes[end] * scale, candidateArea, shortSide);
                if (end > start && candidateWorst > worst)
                {
                    break; // adding this item would make the row less square
                }

                worst = candidateWorst;
                rowArea = candidateArea;
                end++;
            }

            free = LayoutRow(sizes, start, end, rowArea, scale, free, output);
            start = end;
        }
    }

    /// <summary>Worst aspect ratio in a row. maxArea = first item, minArea = last item (input is sorted descending).</summary>
    private static double WorstAspect(double maxArea, double minArea, double rowArea, double side)
    {
        double side2 = side * side;
        double row2 = rowArea * rowArea;
        return Math.Max(side2 * maxArea / row2, row2 / (side2 * minArea));
    }

    private static RectD LayoutRow(ReadOnlySpan<double> sizes, int start, int end, double rowArea,
                                   double scale, RectD free, Span<RectD> output)
    {
        if (free.Width >= free.Height)
        {
            // Wide space: the row is a vertical column on the left.
            double thickness = rowArea / free.Height;
            double y = free.Y;
            for (int i = start; i < end; i++)
            {
                double h = i == end - 1 ? free.Bottom - y : sizes[i] * scale / thickness; // last item absorbs rounding
                output[i] = new RectD(free.X, y, thickness, h);
                y += h;
            }

            return new RectD(free.X + thickness, free.Y, Math.Max(0, free.Width - thickness), free.Height);
        }
        else
        {
            // Tall space: the row is a horizontal strip at the top.
            double thickness = rowArea / free.Width;
            double x = free.X;
            for (int i = start; i < end; i++)
            {
                double w = i == end - 1 ? free.Right - x : sizes[i] * scale / thickness;
                output[i] = new RectD(x, free.Y, w, thickness);
                x += w;
            }

            return new RectD(free.X, free.Y + thickness, free.Width, Math.Max(0, free.Height - thickness));
        }
    }
}
```

### 17.4 Cushion shading
Each rectangle adds a parabolic "ridge" in x and y to a surface `f(x, y) = A·x² + B·x + C·y² + D·y`. A child inherits its parent's surface and adds its own ridge, with height `h` shrinking by `HeightScale` per level. Only **leaves** are drawn. The light is diffuse plus ambient, coming from the top-left.

```csharp
namespace StoragePilot.Core.Treemap;

/// <summary>Coefficients of the cushion surface. Value type: each child gets its own copy.</summary>
internal struct CushionSurface
{
    public double A; // x²
    public double B; // x
    public double C; // y²
    public double D; // y

    public void AddRidge(RectD r, double h)
    {
        if (r.Width > 0)
        {
            A -= 4 * h / r.Width;
            B += 4 * h * (r.Right + r.X) / r.Width;
        }

        if (r.Height > 0)
        {
            C -= 4 * h / r.Height;
            D += 4 * h * (r.Bottom + r.Y) / r.Height;
        }
    }
}

/// <summary>Rendering parameters. Defaults are tuned for a WinDirStat-like look.</summary>
public sealed record TreemapOptions
{
    public double InitialHeight { get; init; } = 0.40;   // ridge height at depth 0
    public double HeightScale { get; init; } = 0.75;     // multiplier per level
    public double Ambient { get; init; } = 0.20;         // 0..1
    public double Brightness { get; init; } = 1.10;      // overall multiplier
    public double LightX { get; init; } = -0.0990147543; // normalize(-1, -1, 10): light from top-left
    public double LightY { get; init; } = -0.0990147543;
    public double LightZ { get; init; } = 0.9901475430;
    public double MinRecurseSidePx { get; init; } = 2.0; // stop descending below this rectangle side
    public int MaxDepth { get; init; } = 64;
    public bool ShowFreeSpace { get; init; }
    public bool ShowUnaccounted { get; init; }
    public uint BackgroundRgb { get; init; } = 0x202020;
    public uint FreeSpaceRgb { get; init; } = ColorPalette.FreeSpaceLight;   // the UI passes FreeSpaceDark in dark mode
}

internal static class CushionRenderer
{
    /// <summary>Shades every pixel whose CENTER lies inside r. Pixels are 0xFFRRGGBB ints (Bgr32 in memory).</summary>
    public static void RenderLeaf(int[] pixels, int width, int height, RectD r, in CushionSurface s,
                                  uint baseRgb, TreemapOptions o)
    {
        int x0 = Math.Max(0, (int)Math.Ceiling(r.X - 0.5));
        int x1 = Math.Min(width, (int)Math.Ceiling(r.Right - 0.5));   // exclusive
        int y0 = Math.Max(0, (int)Math.Ceiling(r.Y - 0.5));
        int y1 = Math.Min(height, (int)Math.Ceiling(r.Bottom - 0.5)); // exclusive
        if (x0 >= x1 || y0 >= y1) return;

        double baseR = (baseRgb >> 16) & 0xFF, baseG = (baseRgb >> 8) & 0xFF, baseB = baseRgb & 0xFF;
        for (int iy = y0; iy < y1; iy++)
        {
            double py = iy + 0.5;
            double ny = -(2 * s.C * py + s.D);
            int row = iy * width;
            for (int ix = x0; ix < x1; ix++)
            {
                double px = ix + 0.5;
                double nx = -(2 * s.A * px + s.B);
                double cos = (nx * o.LightX + ny * o.LightY + o.LightZ) / Math.Sqrt(nx * nx + ny * ny + 1.0);
                if (cos < 0) cos = 0;
                double f = (o.Ambient + (1 - o.Ambient) * cos) * o.Brightness;
                uint red = ClampByte(baseR * f), green = ClampByte(baseG * f), blue = ClampByte(baseB * f);
                pixels[row + ix] = unchecked((int)(0xFF000000u | (red << 16) | (green << 8) | blue));
            }
        }
    }

    /// <summary>Flat fill (free space / unknown space blocks).</summary>
    public static void RenderFlat(int[] pixels, int width, int height, RectD r, uint rgb) { /* same pixel range, constant color */ }

    private static uint ClampByte(double v) => v <= 0 ? 0u : v >= 255 ? 255u : (uint)v;
}
```
**Pixel ownership rule:** pixel `(ix, iy)` belongs to the rectangle that contains its center `(ix + 0.5, iy + 0.5)` under half-open containment. Adjacent rectangles therefore never draw the same pixel, and no pixel inside the treemap is left unpainted.

### 17.5 `TreemapLayoutEngine`
```csharp
namespace StoragePilot.Core.Treemap;

public readonly record struct TreemapCell(RectD Rect, NodeRef Node, int Depth, int ParentIndex);

public interface ITreemapColorProvider
{
    uint GetColor(NodeRef node); // 0x00RRGGBB
}

public sealed class TreemapResult
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int[] Pixels { get; init; }
    public required IReadOnlyList<TreemapCell> Cells { get; init; }

    /// <summary>Deepest cell containing the pixel point, or -1. Cells are in pre-order, so scan BACKWARD.</summary>
    public int HitTest(double px, double py)
    {
        for (int i = Cells.Count - 1; i >= 0; i--)
        {
            if (Cells[i].Rect.Contains(px, py)) return i;
        }

        return -1;
    }

    /// <summary>Index of the cell for node, or -1. Builds a Dictionary on first use.</summary>
    public int FindCell(NodeRef node) { … }
}

public sealed class TreemapLayoutEngine
{
    public TreemapResult Render(DirectoryNode root, ScanResult scan, int widthPx, int heightPx,
                                TreemapOptions options, ITreemapColorProvider colors, CancellationToken ct) { … }
}
```
Algorithm:
1. `pixels = new int[w * h]`, filled with `0xFF000000 | BackgroundRgb`. `cells = new List<TreemapCell>(4096)`.
2. If `root.IsRoot` and (`ShowFreeSpace` or `ShowUnaccounted`): lay out a synthetic top level `[root.TotalAllocated, FreeBytes?, UnaccountedBytes?]` (skip zero sizes, sort descending, keep track of which is which) in the full bounds. Render the pseudo blocks with `RenderFlat` (free space in `options.FreeSpaceRgb`, unknown space in `ColorPalette.Unaccounted`; the color provider is never asked for pseudo nodes) and add their cells (`NodeRef.FreeSpace` / `NodeRef.Unaccounted`, depth 0, parent -1). Then lay out `root` in its rectangle. Otherwise lay out `root` in the full bounds.
3. `LayoutNode(NodeRef node, RectD rect, int depth, CushionSurface surface, double h, int parentIndex)`:
   ```
   every 1024 calls: ct.ThrowIfCancellationRequested()
   surface.AddRidge(rect, h)                  // surface is a copy (struct parameter)
   myIndex = -1
   if rect.Area >= 1: myIndex = cells.Count; cells.Add(new TreemapCell(rect, node, depth, parentIndex))
   isLeaf = node.IsFile || rect.Width < MinRecurseSidePx || rect.Height < MinRecurseSidePx || depth >= MaxDepth
   if !isLeaf:
       items = child directories with TotalAllocated > 0 and not Removed
             + files with AttributedAllocated > 0
       sort items by size DESC, ties by name (OrdinalIgnoreCase) for determinism
       if items is empty: isLeaf = true
       else:
           Squarifier.Layout(sizes, rect, rects)            // rent arrays from ArrayPool<T>.Shared
           for each item i with rects[i].Area > 0:
               LayoutNode(item, rects[i], depth + 1, surface, h * HeightScale, myIndex >= 0 ? myIndex : parentIndex)
   if isLeaf: CushionRenderer.RenderLeaf(pixels, w, h, rect, surface, colors.GetColor(node), options)
   ```
4. Return a `TreemapResult`.

Recursion is allowed here (exception to G-19) because depth is bounded by `MaxDepth` and by the shrinking rectangles.

### 17.6 Color providers
```csharp
namespace StoragePilot.Core.Treemap;

public enum TreemapColorMode { Category, FileType }

/// <summary>The §9.4 colors as 0x00RRGGBB.</summary>
public static class ColorPalette
{
    public static uint ForCategory(Category category) { … }        // §9.4 table; unknown values → the Other color
    public static string LegendLabel(Category category) { … }      // §9.4 "Legend label" column
    public static IReadOnlyList<uint> FileTypes { get; } = [ /* the 12 file-type colors, in §9.4 order */ ];
    public const uint OtherFileType = 0x8A8F98;
    public const uint FreeSpaceLight = 0xE6E6E6;
    public const uint FreeSpaceDark = 0x3A3A3A;
    public const uint Unaccounted = 0x505050;
}

public sealed class CategoryColorProvider : ITreemapColorProvider { public CategoryColorProvider(); }
public sealed class ExtensionColorProvider : ITreemapColorProvider { public ExtensionColorProvider(IReadOnlyList<ExtensionStat> stats); }
public sealed class HighlightColorProvider : ITreemapColorProvider { public HighlightColorProvider(ITreemapColorProvider inner, ushort extensionId); }
```
Each type above goes in its own file, as §2 lists (`TreemapColorMode.cs`, `ColorPalette.cs`, …).
- `CategoryColorProvider`: directory → `ColorPalette.ForCategory(dir.Category)`; file → `ColorPalette.ForCategory(file.Category)`.
- `ExtensionColorProvider`: the first 12 ids in `stats` (largest first) map to `ColorPalette.FileTypes` in order. Other files and all directories map to `ColorPalette.OtherFileType`.
- `HighlightColorProvider`: files with that extension keep `inner`'s color. Everything else is blended 70% toward gray `#808080`, per channel: `c + (0x80 - c) * 0.7`, rounded to the nearest integer.
- Pseudo nodes (free and unknown space) never reach a color provider. `TreemapLayoutEngine` colors them itself (§17.5 step 2).

### 17.7 `TreemapView` (WPF control)
XAML structure:
```xml
<UserControl x:Class="StoragePilot.App.Controls.TreemapView" … Focusable="True">
  <Grid x:Name="RootGrid" Background="Transparent">
    <Image x:Name="TreemapImage" Stretch="Fill" RenderOptions.BitmapScalingMode="NearestNeighbor" />
    <Canvas x:Name="Overlay" IsHitTestVisible="False">
      <Rectangle x:Name="SelectionOuter" Stroke="Black" StrokeThickness="3" Visibility="Collapsed" />
      <Rectangle x:Name="SelectionInner" Stroke="White" StrokeThickness="1" Visibility="Collapsed" />
    </Canvas>
  </Grid>
</UserControl>
```
Dependency properties: `Root` (`DirectoryNode?`), `Scan` (`ScanResult?`), `SelectedNode` (`NodeRef?`, two-way by default), `ColorMode` (`TreemapColorMode { Category, FileType }`), `HighlightExtensionId` (`int`, -1 = none), `ShowFreeSpace` (`bool`), `ShowUnaccounted` (`bool`), `IsDarkTheme` (`bool`, picks the free-space color), `ZoomCommand` (`ICommand?`, invoked with a `DirectoryNode` on double-click).

The control owns one private `TreemapLayoutEngine` (it is stateless). It does **not** resolve anything from DI. The tooltip's category text is `ColorPalette.LegendLabel(category)`.

Render pipeline:
1. Any render-affecting property change, or `SizeChanged`, calls `RequestRender()`. This restarts a 150 ms `DispatcherTimer` (debounce).
2. On tick: cancel the previous render's `CancellationTokenSource`. `var dpi = VisualTreeHelper.GetDpi(this)`; `w = (int)Math.Round(ActualWidth * dpi.DpiScaleX)`, `h` likewise. If `w < 4 || h < 4`, return.
3. Capture all inputs into locals (never read DPs from the background thread). Build the color provider: `CategoryColorProvider` or `ExtensionColorProvider(scan.ExtensionStats)` by `ColorMode`; wrap it in `HighlightColorProvider(inner, (ushort)HighlightExtensionId)` **only** when `HighlightExtensionId >= 0`. Set `TreemapOptions.FreeSpaceRgb` to `ColorPalette.FreeSpaceDark` in dark mode, otherwise `FreeSpaceLight`. Then `var result = await Task.Run(() => engine.Render(...), token);`. Catch `OperationCanceledException` and return.
4. Back on the UI thread: if the bitmap is null or its pixel size changed, create `new WriteableBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Bgr32, null)`. Then `bitmap.WritePixels(new Int32Rect(0, 0, w, h), result.Pixels, w * 4, 0)`, set `TreemapImage.Source = bitmap`, store `result`, and call `UpdateSelectionOverlay()`.

Interaction:
- **Mouse move** (throttle to 30 Hz): `p = e.GetPosition(TreemapImage)`; `px = p.X * dpi.DpiScaleX`, `py = p.Y * dpi.DpiScaleY`; `i = result.HitTest(px, py)`. Show a tooltip after 400 ms of no movement: name, size on disk, full path, category.
- **Left click:** set `SelectedNode = cells[i].Node`. Focus the control.
- **Double click** (`e.ClickCount == 2`): if the node is a directory, execute `ZoomCommand` with it.
- **Selection overlay:** `i = result.FindCell(node)`. If -1, walk up (file → its directory, directory → parent) until a cell is found. Convert to DIPs (divide by DPI scale), then position both rectangles (inner rectangle inset by 1 DIP).

**DO NOT** re-render the bitmap to show selection; only move the overlay. **DO NOT** create or touch the `WriteableBitmap` off the UI thread.

### 17.8 Required treemap tests
- Squarifier: areas proportional to sizes (within 0.5%), no overlaps (pairwise intersection area < 1e-6), the union of areas equals the bounds area, and a single item fills the bounds.
- CushionRenderer: for one rectangle, the average brightness of the top-left quadrant is greater than the bottom-right quadrant, and the center is brighter than the corners. Pixel partition: two adjacent rectangles with a fractional shared edge (e.g. x = 10.3) paint each pixel exactly once.
- LayoutEngine: on a synthetic tree rendered with `BackgroundRgb = 0xFF00FF` (magenta, which no palette color can produce), no magenta pixel remains when free/unknown are off; `HitTest` returns the deepest cell; for a file too small to get a cell, `FindCell` returns -1 and `FindCell` of its parent directory returns a valid index. (`FindCell` itself never walks up; `TreemapView` does that, §17.7.)
- Synthetic trees are built by hand from the §6 model types. Set `TotalAllocated` (and `FileCount`) on every `DirectoryNode` yourself, consistent with the files' sizes. **Do not** call `Scanner`, `Aggregator` or `Classifier` from treemap tests.
- A test writes a `.bmp` of a synthetic tree to `%TEMP%\SPTests\treemap-inspection.bmp` (overwritten each run; not inside a per-test `TestSandbox`, which is deleted on dispose) and prints its path with `ITestOutputHelper` for visual inspection. A BMP writer is about 30 lines: a 54-byte header plus rows written bottom-up.

---

## 18. UI implementation

Project `StoragePilot.App`. MVVM with CommunityToolkit.Mvvm. Requirements: functional spec §8–§9, §14–§15.

### 18.1 MVVM rules
- ViewModels derive from `ObservableObject` and are `partial`. Use **field-based** `[ObservableProperty] private string _title = "";` and `[RelayCommand] private async Task AnalyzeAsync() { … }`.
- Every async command body is wrapped in `try/catch (Exception ex)`, which logs and calls `DialogService.ShowError(...)`. Never let an exception escape a command.
- ViewModels do not reference `System.Windows.Controls`. They may use `ObservableCollection<T>` and `ICommand`. `Visibility` conversion happens in XAML with converters (`BooleanToVisibilityConverter` is built in).
- Code-behind is allowed only for pure view glue: scrolling into view, focus, keyboard shortcuts that call ViewModel methods, and window-closing prompts.
- Views locate ViewModels through implicit `DataTemplate`s (§18.4). **DO NOT** use a ViewModel-locator library.

### 18.2 Entry point
```csharp
namespace StoragePilot.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (System.Environment.OSVersion.Version.Build < 22000)
        {
            System.Windows.MessageBox.Show("Storage Pilot requires Windows 11.", "Storage Pilot",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            return 1;
        }

        AppPaths.EnsureUserFolders();
        AppPaths.CleanOldWorkFiles();                     // added in Phase 8

        if (args.Length > 0 && args[0] == "--elevated-worker")   // added in Phase 8
        {
            return Core.Worker.WorkerHost.Run(args);
        }

        if (args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal))   // added in Phase 9
        {
            return Cli.CliRunner.Run(args);
        }

        AppLogging.ConfigureForUi();   // §20.2
        // Required: Serilog creates the log file only on the first event.
        Log.Information("Storage Pilot {Version} started on Windows build {Build}",
            typeof(Program).Assembly.GetName().Version, System.Environment.OSVersion.Version.Build);
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
```
`App.xaml` has **no** `StartupUri`. It always contains an `Application.Resources` element with a `ResourceDictionary` inside:
```xml
<Application x:Class="StoragePilot.App.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Application.Resources>
    <ResourceDictionary>
      <!-- Phase 5 adds ResourceDictionary.MergedDictionaries here: Resources/Theme.xaml, Styles.xaml, Icons.xaml -->
    </ResourceDictionary>
  </Application.Resources>
</Application>
```
**DO NOT** remove the `ResourceDictionary`, even while it is empty. Without `StartupUri` and without resources, WPF does not generate `App.InitializeComponent()`, and `Program.Main` fails to compile (`CS1061`). An empty `<Application.Resources/>` is not enough.

`App.OnStartup`:
1. Hook `DispatcherUnhandledException` (log Fatal, show a friendly error, `e.Handled = true`), `TaskScheduler.UnobservedTaskException` (log, `SetObserved()`), and `AppDomain.CurrentDomain.UnhandledException` (log Fatal).
2. Build the service provider (§18.3), then resolve `SettingsService` and `ThemeService` from it: load `UserSettings` and apply the theme (§18.7).
3. Use the service provider for everything else. Load the rule catalog **now**: a catalog error shows a fatal dialog and exits with code 1.
4. Create `MainWindow` with `DataContext = MainViewModel`, restore its placement, and show it. Navigate to Home.
5. Start `EnvironmentDetector.DetectAsync` in the background. Home shows "Checking this PC…" until it completes.

### 18.3 Dependency injection (`Composition/ServiceRegistration.cs`)
| Lifetime | Registrations |
|---|---|
| Singleton | `Serilog.ILogger` (`Log.Logger`), `AppState`, `NavigationService`, `DialogService`, `ElevationService`, `ShellService`, `SelectionService`, `SettingsService`, `ThemeService`, `FileTypeDescriptionService`, `CleanupSessionFactory` |
| Singleton | `IKnownPaths → SystemKnownPaths`, `EnvironmentDetector`, `Scanner`, `RuleCatalog` (factory: `RuleCatalogLoader.Load()`), `PolicySettings` (factory: `PolicyReader.Read()`), `ISystemProbe → SystemProbe`, `PreconditionChecker`, `IConfigMgrCacheClient → ConfigMgrCacheClient`, `ISystemToolRunner → SystemToolRunner`, `IServiceControl → ServiceControl`, `IRegistryWriter → RegistryWriter`, `IProfileRemover → ProfileRemover`, `RecycleBin` (`dryRun: false`), `RuleEvaluator`, every `ICleanupExecutor`, `ExecutorRegistry`, `AuditLog`, `ReportBuilder`, `TreemapLayoutEngine` |
| Singleton (pages that keep state) | `MainViewModel`, `HomeViewModel`, `PlanViewModel`, `ExploreViewModel`, `HistoryViewModel`, `SettingsViewModel` |
| Transient | `ScanViewModel`, `ConfirmViewModel`, `ProgressViewModel`, `ResultsViewModel` |

`CleanupSessionFactory` builds the per-session objects that depend on the detected environment: `DenyList`, `PathSafetyGuard`, `FileDeleter`, `PathTokenResolver`, `TargetExpander`, `CleanupExecutionContext`, `IMachineActionHost` (`InProcessMachineActionHost` when elevated, otherwise `WorkerClient`) and `CleanupRunner`. It also provides `CreateManualGuard()` for Explore.
```csharp
namespace StoragePilot.App.Services;

public sealed record CleanupSession(CleanupRunner Runner, CleanupExecutionContext Context);

public sealed class CleanupSessionFactory
{
    public CleanupSessionFactory(IKnownPaths paths, PolicySettings policy, RuleCatalog catalog, ExecutorRegistry executors,
                                 PreconditionChecker preconditions, RecycleBin recycleBin, AuditLog audit,
                                 SettingsService settings, Serilog.ILogger log) { … }

    /// <summary>A fresh guard (its link cache lives for one session), deleter, resolver, expander, context and runner.</summary>
    public CleanupSession Create(EnvironmentInfo env, IntPtr ownerWindow);

    /// <summary>A guard for Explore's manual Move to Recycle Bin (§14.6).</summary>
    public PathSafetyGuard CreateManualGuard(EnvironmentInfo env);
}
```
- `DenyList`: `paths`, `env.Profiles.Select(p => p.ProfilePath).ToList()`, `env.OneDriveAccounts.Select(a => a.UserFolder).ToList()`.
- User exclusions: `settings.Load().Exclusions` (read at session start, so a new exclusion applies to the next cleanup).
- `PathTokenResolver(paths, env.OneDriveAccounts)`, `TargetExpander(log)`, `FileDeleter(guard, dryRun: false, log)`, `NowUtc = DateTime.UtcNow`, `OwnerWindow = ownerWindow`, `RecycleBin = recycleBin`.
- **Phase 7:** the machine host is always `new PendingMachineActionHost()` (§15.2). **Phase 8** replaces it: `env.IsElevated ? new InProcessMachineActionHost(log) : new WorkerClient(AppPaths.Work, log)`.
- **Phase 8 DI additions:** `ISystemToolRunner → SystemToolRunner`, `IServiceControl → ServiceControl`, `IRegistryWriter → RegistryWriter`, the six machine executors as `ICleanupExecutor` (`ConfigMgrCache`, `WindowsUpdateCache`, `DeliveryOptimization`, `DiskCleanupHandler`, `DismComponentCleanup`, `RemoveUserProfiles`), and `AuditLog` with `machineAuditFolder = policy.MachineAuditEnabled ? AppPaths.MachineAudit : null`.
- The runner gets a per-session catalog: `new RuleCatalog(catalog.Rules.Select(r => RuleOverrides.Apply(r, settings.MinAgeOverrides, settings.LargeFileThresholdBytes)).ToList())`, so executors delete with the same (raise-only) filters the evaluator used.

### 18.4 Shell and navigation
- `MainWindow.xaml`: a two-column grid. On the left, a `ListBox` of nav items (icon and text: Home, Clean up, Explore, History; Settings pinned at the bottom). On the right, a banner `ItemsControl` (top) plus `ContentControl Content="{Binding CurrentPage}"`. A status bar sits at the bottom.
- `MainWindow.Resources` holds one implicit `DataTemplate` per page ViewModel, for example `<DataTemplate DataType="{x:Type vm:HomeViewModel}"><views:HomeView /></DataTemplate>`.

**Nav list (exact):**
- `ViewModels/NavSection.cs`: `public enum NavSection { Home, CleanUp, Explore, History, Settings }`.
- The `ListBox` (`x:Name="NavList"`, `Style="{StaticResource SP.NavList}"`, `AutomationProperties.Name="Navigation"`) holds five explicit `ListBoxItem`s, in this order: Home, Clean up, Explore, History, Settings. Each has `Tag="{x:Static vm:NavSection.…}"`, `AutomationProperties.Name` = its text, and content = a `SP.NavIcon` glyph `TextBlock` plus a text `TextBlock`. Settings has `DockPanel.Dock="Bottom"`. Explore has `IsEnabled="{Binding CanOpenExplore}"`.
- The `ListBox` binds `SelectedValuePath="Tag"` and `SelectedValue="{Binding CurrentSection}"`.
- `MainViewModel.CurrentSection` (`[ObservableProperty] NavSection`). When the user picks an item, `OnCurrentSectionChanged` navigates there (the Clean up rules below still apply). When `Navigation.CurrentPage` changes, the shell sets `CurrentSection` to the page's section **without** navigating (a `_syncingSection` guard). After a refused or failed navigation it selects the section of the page still on screen.

| Page ViewModel | Selected nav item |
|---|---|
| `HomeViewModel` | Home |
| `ScanViewModel`, `PlanViewModel`, `ProgressViewModel`, `ResultsViewModel` | Clean up |
| `ExploreViewModel` | Explore |
| `HistoryViewModel` | History |
| `SettingsViewModel` | Settings |

- Keys (`MainWindow.xaml.cs`, `OnNavListPreviewKeyDown`, view glue): Up and Down only move focus (`MoveFocus` Up/Down). Enter and Space select the focused item.
- Picking the item that is already selected does nothing. Results offers "Scan again" for the next round.
- Look (Windows 11 navigation pane, `Styles.xaml`): `SP.NavItem` is 36 px high with a 4 px corner radius. Hover fill is `SP.NavHoverBrush`. Selected fill is `SP.NavSelectedBrush`, plus a 3 × 16 px pill in `SP.NavIndicatorBrush` on the left, which grows in over 167 ms, and text in `SP.NavSelectedTextBrush`. Other items use `SP.TextBrush`. Disabled items have opacity 0.45. The keyboard focus ring is `SP.NavFocusVisual`.
- Content layer: a `Border` behind banners and page with `SP.LayerBrush`, `SP.LayerBorderBrush`, `BorderThickness="1,1,0,1"`, `CornerRadius="8,0,0,8"`. Banners use `SP.Banner`: an info glyph in `SP.InfoBrush`, or a warning glyph in `SP.ReviewBrush` for `StaleScan`, `FsLogix` and `VirtualDesktop`. The banner list collapses when empty.
- Status bar: one `TextBlock` bound to `MainViewModel.StatusText`, 12 px, `SP.SubtleTextBrush`, transparent background. `RefreshStatus()` builds it on every `AppState` change from the parts that are known, joined with `"  ·  "`: `"C: {free} free of {total}"` (`SizeFormatter.Format`), `"Standard user"` or `"Administrator"` (`Environment.IsElevated`), and `"No scan yet"` or `"Last scan {StartedUtc local, "g"}"` + `" (out of date)"` when stale. This is the line from functional spec §8.

| DO | DO NOT |
|---|---|
| Keep nav items as a `ListBox`, so screen readers announce "selected". | Use `Button`s for nav items. They cannot show or announce which page is open. |
| Set `Foreground` on shell parts explicitly (`SP.TextBrush`). `MainWindow` does not get Fluent's text color, so inherited text is black in dark mode. | Rely on an inherited `Foreground` in `MainWindow.xaml` or in a style that replaces a Fluent style. |
| Give a style for a Fluent control `BasedOn="{StaticResource {x:Type …}}"` unless it supplies a full `Template`. | Write `<Style TargetType="Button">` without `BasedOn`. It drops back to the classic Windows look (light gray boxes in dark mode). |
- `NavigationService.NavigateTo<TViewModel>()` resolves the VM from DI, sets `NavigationService.CurrentPage`, and awaits `INavigationAware.OnNavigatedToAsync()` if implemented. `MainWindow` binds its `ContentControl` to `Navigation.CurrentPage` through `MainViewModel.Navigation` (this avoids a DI cycle between `MainViewModel` and `NavigationService`).
- Nav items for Clean up and Explore are disabled while `AppState.Scan` is null. Clicking Clean up starts a scan when there is no scan, when `AppState.Findings` is null, or when `Scan.IsStale` is true (a cleanup ran since the scan). **DO NOT** reopen the old Plan after a cleanup: a human check found the same items still ticked and cleanable.
- `MainViewModel.Banners` (`ObservableCollection<BannerViewModel>`) shows: over-the-shoulder elevation, report-only policy, a stale scan, FSLogix, and virtual desktop notices.

#### 18.4.1 Service contracts (`StoragePilot.App.Services`)
Public members only. Everything else (private fields, XAML layout, extra view-model properties needed for binding) is the implementer's choice.
```csharp
public interface INavigationAware { Task OnNavigatedToAsync(); }

public sealed partial class NavigationService : ObservableObject
{
    public NavigationService(IServiceProvider services);
    [ObservableProperty] private object? _currentPage;
    public Task NavigateTo<TViewModel>() where TViewModel : class;
}

public sealed class DialogService
{
    public void ShowError(string message);            // MessageBox, Error icon, owner = the main window, title "Storage Pilot"
    public void ShowInfo(string message);
    public bool Confirm(string title, string message); // MessageBox OK/Cancel; true on OK
    public string? AskFolder();                       // Phase 10: Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder to exclude", Multiselect = false },
                                                      // owner = the main window; returns FolderName, or null when cancelled
}

public sealed class ShellService
{
    public void OpenFolderAndSelect(string path);     // ILCreateFromPathW + SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) + ILFree in finally
    public void OpenFolder(string folderPath);        // Process.Start(new ProcessStartInfo(folderPath) { UseShellExecute = true })
    public void CopyPath(string path);                // Clipboard.SetText on the UI thread
    public void ShowProperties(string path);          // SHObjectProperties(main window hwnd, SHOP_FILEPATH, path, null)
}

public sealed partial class SelectionService : ObservableObject
{
    [ObservableProperty] private NodeRef? _selected;  // the generated setter already ignores equal values (loop guard)
}

public sealed class ThemeService
{
    public bool IsDark { get; }                        // the theme actually shown (false in high contrast)
    public event EventHandler? ThemeChanged;
    public void Apply(UserSettings settings);          // §18.7
}

public sealed class SettingsService
{
    public SettingsService(Serilog.ILogger log);
    public UserSettings Current { get; }
    public UserSettings Load();                        // once at startup; corrupt file → logged, renamed to settings.bad.json, defaults
    public void Save(UserSettings settings);           // sets Current; writes settings.json.tmp, then File.Move(tmp, settings.json, overwrite: true)
}

public sealed class FileTypeDescriptionService
{
    public string GetDescription(string extension);    // §18.6 ExtensionListViewModel; cached; UI thread only
}

public sealed class ElevationService
{
    public bool CanRestartElevated { get; }            // false when already elevated (Phase 9 also checks policy.DisableElevation)
    public void RestartElevated();                     // §16.6
}
```

Guided flow:
```
Home ──Analyze──▶ Scan ──done──▶ (evaluate rules) ──▶ Plan ──Clean──▶ Confirm dialog ──OK──▶ Progress ──▶ Results
  ▲                 └─cancel──▶ Home                    └──Explore──▶ Explore
  └────────────────────────────────────────── Scan again ◀──────────────────────────────┘
```

### 18.5 `AppState`
```csharp
public sealed partial class AppState : ObservableObject
{
    [ObservableProperty] private EnvironmentInfo? _environment;
    [ObservableProperty] private VolumeInfo? _volume;
    [ObservableProperty] private ScanResult? _scan;
    [ObservableProperty] private IReadOnlyList<Finding>? _findings;
    [ObservableProperty] private CleanupSessionResult? _lastCleanup;
    [ObservableProperty] private bool _isCleanupRunning;
    [ObservableProperty] private string? _focusRuleId;    // set by Explore "Why is this here?"; the Plan opens that finding, then clears it (Phase 6)
    [ObservableProperty] private NodeRef? _focusNode;     // set by Plan "Show in Explore"; Explore focuses that node, then clears it (Phase 6)
    [ObservableProperty] private CleanupPlan? _pendingPlan; // set by Plan after Confirm; Progress takes it, then clears it (Phase 7)
    [ObservableProperty] private IReadOnlyList<Finding>? _reportFindings; // the findings of the last cleanup's plan, for the Results export (Phase 9)

    /// <summary>The running session's stop request. Progress creates it; MainWindow.Closing and Stop cancel it (Phase 7).</summary>
    public CancellationTokenSource? CleanupStop { get; set; }
}
```
`NavigationService.NavigateTo<T>()` takes no arguments, so pages hand data to the next page through `AppState` (`FocusRuleId`, `FocusNode`, `PendingPlan`).

### 18.6 Pages
**HomeView / HomeViewModel (SCR-01)**
- Properties: `Volume`, `Health` (`DriveHealth { Healthy, Low, Critical }`), `HealthText`, `ManagementLines` (`ObservableCollection<string>`), `AccountText`, `CanRestartElevated`, `IsDetecting`, `HasScan`, `LastScanText`.
- Health: Critical if `free < 10 GB` or `freePercent < policy.CriticalSpacePercent`; Low if `free < 25 GB` or `freePercent < policy.LowSpaceWarningPercent`; otherwise Healthy.
- Management lines are built from `ManagementSignals` in this order: domain, Entra, Intune, Intune Management Extension, ConfigMgr, Patch My PC, WSUS, Tanium, BigFix, FSLogix, VDI. If none: "Personal or unmanaged PC".
- Commands: `AnalyzeCommand` (navigate to Scan), `ExploreCommand`, `RestartElevatedCommand`.
- `DriveUsageBar` control: DPs `TotalBytes`, `FreeBytes`, `ProjectedFreeBytes` (optional, a lighter segment). Use a `Grid` with star-sized columns computed in code-behind on property change, with text below.

**ScanView / ScanViewModel (SCR-02)**
- On navigated: create `Progress<ScanProgress>` (UI thread), build `ScanOptions`, then `scan = await _scanner.ScanAsync(…)`, `findings = await _evaluator.EvaluateAsync(…)`, set `AppState`, and navigate to Plan.
- `OperationCanceledException` ⇒ navigate Home. Other exceptions ⇒ error dialog, then Home.
- Display: `Fraction` (progress bar), `FilesText`, `FoldersText`, `SizeFoundText`, `ElapsedText`, `CurrentPathText` (`TextShortener.MiddleEllipsis(path, 80)`), `DeniedText`.

**PlanView / PlanViewModel (SCR-03)**
- `Sections`: four `PlanSectionViewModel` instances (Recommended = Safe, Review, Advanced, Explains your space = InfoOnly), each with `Title`, `TotalText`, `Findings`, `IsExpanded` (the first three expanded by default) and `NoteText`.
- Hidden findings: `DisabledByPolicy` and `NotApplicable` are never shown. If any are `DisabledByPolicy`, show the footer text "N items are turned off by your organization". `NothingFound` is hidden unless `ShowNothingFound` is on.
- `FindingViewModel`: `Finding`, `IsSelected`, `IsSelectable`, `Title`, `Summary`, `SizeText` ("Size unknown" when `Confidence == Unknown`, prefix "about " when `Approximate`), `ItemCountText`, `SafetyText`, `Chips` (`IReadOnlyList<string>`, in this order, each only when it applies: "Needs administrator" when `Status == NeedsAdmin`; "IT-managed: {rule.OwnedBy}" when `OwnedBy` is set; "Blocked" when `Status == Blocked`; "Moves to Recycle Bin" when the action's `DeleteMode` is `RecycleBin`), `BlockReason`, `Items` (created lazily when details open), `SelectedBytes`, `RetryCommand`, `DetailsCommand`.
- `IsSelectable` = status `Available` or `NeedsAdmin` (with elevation allowed), and not `InfoOnly`, and not report-only.
- **PerItem findings** (every finding whose rule has `ItemSelection == PerItem`; approved redesign after a human check found the old row checkbox dead): the row checkbox and the item checkboxes in the details panel are **one selection**.
  - `FindingViewModel` creates its `Items` in the constructor (not lazily), each with `IsSelected = Finding.DefaultSelected` (PerItem rules are Review or Advanced, so this is false: nothing is preselected, FR-PLN-05).
  - The row checkbox binds `IsChecked` to `public bool? CheckState` (TwoWay) with `IsThreeState="False"`. Getter: `true` when every item is selected, `false` when none is, `null` (shown as partly checked) otherwise. Setter: `true` selects **every** item, `false` clears every item, **except** that any write while the row is partly selected selects every item. Reason: WPF's `ToggleButton.OnToggle` turns a click on a partly checked box into `false` (not `true`, as one might expect), and the human chose "a click on a partly checked row selects all". So one click on a partly checked row **selects all items** again; the next click (from checked) clears them. A `null` write is treated as `true`.
  - Ticking or unticking an item in the details panel updates `CheckState`, `IsSelected`, the row's size and count texts, and the page header at once (`OnPropertyChanged` for `CheckState`, `IsSelected`, `SizeText`, `ItemCountText`, then the header recalculation).
  - `IsSelected` (used by the header and `CleanCommand`) = at least one item selected. `SelectedBytes` = the sum of the selected items' `Bytes`.
  - Row texts while **partly** selected: `SizeText` = "{selected} of {total}" (for example "1.8 GB of 2.2 GB", with "about " kept for approximate sizes) and `ItemCountText` = "{selected:N0} of {total:N0} items". Otherwise they keep their normal form.
  - Opening **Details** never changes the selection: a checked row shows every item checked; a partly checked row shows exactly the items that will be cleaned.
  - Item checkboxes are enabled only for PerItem findings that are `IsSelectable` (bind to a `FindingViewModel.CanSelectItems` = `IsPerItem && IsSelectable`). Bulk findings show their items with the checkbox column disabled, as now. A finding that is not selectable keeps its row checkbox disabled.
  - `CleanCommand` sends only the selected items (`ApprovedItems`). The Confirm dialog, the typed `REMOVE` for profiles and the Recycle Bin chips are unchanged.
  - Bulk (non-PerItem) findings keep the plain two-state row checkbox.
- Header: `TotalSelectedBytes`, `HasUnknownSelected` ("+ more"), `ProjectedFreeBytes`, and a footnote when Recycle Bin items are included: "Includes {X} moved to the Recycle Bin. Empty it to free that space."
- `CleanCommand`: builds a `CleanupPlan` with `CleanupPlanBuilder` (Core, §15.1) and opens `ConfirmDialog` through `DialogService.ShowConfirmCleanup(new ConfirmViewModel(plan, selectedFindings))` (`selectedFindings`: the `Finding` of every action in the plan, for titles, sizes, `Consequence` and `LongRunning`). On OK: `AppState.PendingPlan = plan`, then navigate to Progress. Disabled while nothing is selected or `AppState.IsCleanupRunning`.
- `DialogService.ShowConfirmCleanup(ConfirmViewModel vm)` returns `new ConfirmDialog { Owner = Application.Current.MainWindow, DataContext = vm }.ShowDialog() == true`.
- `RetryCommand` re-runs `PreconditionChecker` for that finding and updates its status in place.
- **Keeping the user's choices (Phase 10 fix).** `PlanViewModel` is a singleton and keeps its rows between visits. It remembers the findings list it loaded (`private IReadOnlyList<Finding>? _loadedFindings`) and the `ShowNothingFound` value it used. `OnNavigatedToAsync` calls `Load` **only** when `!ReferenceEquals(_state.Findings, _loadedFindings)` or `ShowNothingFound` changed; otherwise it keeps every row as it is (row ticks, item ticks, retried status, the open details panel) and only calls `RecalculateHeader()` (free space may have changed). When `_state.Findings` is null it clears the sections as now and sets `_loadedFindings = null`. The `FocusRuleId` handling stays. **DO NOT** rebuild the rows on every visit: a human check found a row the user had unticked ticked again after a visit to Explore, so **Clean selected** would have cleaned it.
- **Export report (Phase 10 fix, FUNCTIONAL_SPEC SCR-10).** A button **Export report** after **Clean selected** in the header, visible while `HasFindings` (also in report-only mode, where **Clean selected** is hidden). `ExportReportCommand`: if `AppState.Scan` or `AppState.Environment` is null, `ShowInfo("Scan your PC before you export a report.")`; otherwise `_exporter.Export(_reports.Build(scan, env, _state.Findings ?? [], null, DateTime.UtcNow))` (a report with findings and no cleanup, like the CLI's).
- `Services/ReportExporter.cs` (Phase 10, DI singleton), used by the Plan and Results pages:
```csharp
public sealed class ReportExporter
{
    public ReportExporter(DialogService dialogs, Serilog.ILogger log);
    /// <summary>The body of the Phase 9 ResultsViewModel.ExportReport, moved here unchanged: AskSavePath("report-{ComputerName}-{yyyyMMdd-HHmmss}.html",
    /// "Web page (*.html)|*.html|JSON (*.json)|*.json"); ".json" → JsonReportWriter, anything else → HtmlReportWriter; UTF-8 without BOM;
    /// IOException or UnauthorizedAccessException → log Error and ShowError("The report could not be saved. Choose another location.").</summary>
    public void Export(ReportModel report);
}
```
  `ResultsViewModel.ExportReport` keeps its null check and then calls `_exporter.Export(report)`.

**FindingDetailsPanel (part of PlanView, a right-hand column, visible when a finding is open)**
- Width: 520 px by default. A `Thumb` (style `SP.ResizeGrip`) on its left edge resizes it. `PlanView.xaml.cs` clamps the width between 360 px and the page width minus 360 px (so the findings list keeps at least 360 px), on every drag and on `SizeChanged`. **DO NOT** use a `GridSplitter` with an `Auto` column here: after a drag the column keeps its pixel width when the panel collapses.
- Header, safety chip, scope text, the three explanation blocks, owned-by line, "how it's cleaned" line (derived from `ActionType` and `DeleteMode`).
- Items `ListView` (virtualized, `GridView` columns: checkbox for PerItem, Name, Folder, Size on disk, Modified, Note).
- Buttons: **Show in Explore** and **Open folder** (`ShellService.OpenFolderAndSelect(path)`).
- **Show in Explore**: `ShowInExploreCommand(FindingItemViewModel? item)`, with `CommandParameter="{Binding SelectedItem, ElementName=ItemsList}"`. It uses the item selected in the Items list, else the finding's first item. It sets `AppState.FocusNode = scan.FindNode(path)` and navigates to Explore. **DO NOT** set `SelectionService.Selected` here: on the first visit Explore's `LoadScan` resets the selection to the scan root.

**ConfirmDialog / ConfirmViewModel (SCR-04)**: a modal `Window` (`Owner = MainWindow`, `WindowStartupLocation = CenterOwner`, `ResizeMode = NoResize`, `SizeToContent = Height`, `Width = 560`). Groups: Permanent, Recycle Bin, Administrator, Long-running. `Acknowledgements` (one per Advanced finding, each with `Text = "I understand: " + rule.Consequence` and `IsChecked`). `RequiresTypedConfirmation` (stale profiles) with `TypedText`. `CanConfirm` = all acknowledged and (`!RequiresTypedConfirmation` or `TypedText == "REMOVE"`, case-sensitive).

**ProgressView / ProgressViewModel (SCR-05)**: `Rows` (`ActionRowViewModel`: title, status, freed text, items text, message), `OverallFraction`, `FreedSoFarText`, `StopCommand`. On navigated: take `AppState.PendingPlan` (null ⇒ navigate to Plan) and clear it, set `AppState.CleanupStop = new CancellationTokenSource()` and `AppState.IsCleanupRunning = true`, create the session with `CleanupSessionFactory.Create(env, shell.MainWindowHandle)`, `await session.Runner.RunAsync(plan, session.Context, progress, AppState.CleanupStop.Token)`, then set `AppState.LastCleanup` and navigate to Results. In `finally`: `IsCleanupRunning = false`, dispose and clear `CleanupStop`. Then, **whether the session finished or failed**, set `AppState.ReportFindings = AppState.Findings` (Phase 9), then `AppState.Findings = null` and `Scan.IsStale = true`: files changed, so the old plan must never run again. The Plan's empty state then reads "You cleaned up since the last scan. Analyze again to see what is left." with an **Analyze again** button (`PlanViewModel.AnalyzeCommand`, navigates to Scan); `CanClean` is also false while `Scan.IsStale`; Explore clears its rule badges (`FindingRootIndex.Empty`) when it sees `Findings == null`. `StopCommand` calls `AppState.CleanupStop?.Cancel()` (stop after the current item).
- `ShellService.MainWindowHandle` (`IntPtr`): `new WindowInteropHelper(Application.Current.MainWindow).Handle`, read on the UI thread; `IntPtr.Zero` if there is no window.

`MainWindow.Closing`: `MainWindow.OnClosing` first asks `MainViewModel.CanClose()`. If it returns false, set `e.Cancel = true` and return **without** saving the window placement. `CanClose()`: if `!AppState.IsCleanupRunning` ⇒ true. Otherwise ask `DialogService.Confirm("Storage Pilot", "Cleaning is in progress. Stop after the current item?")`; on Yes call `AppState.CleanupStop?.Cancel()`; return false either way. The window can be closed once cleanup ends.

**ResultsView / ResultsViewModel (SCR-06)**: before/after `DriveUsageBar`s, `HeadlineText`, `Results` rows with expandable skip reasons, and next-step cards:
- **Headline and footnote (Phase 10 fix, FUNCTIONAL_SPEC SCR-06).** With `before = LastCleanup.FreeBytesBefore`, `after = FreeBytesAfter`, `gain = MeasuredBytesFreed`: `HeadlineText` = "Free space went from {Format(before)} to {Format(after)} (+{Format(gain)})" when `gain > 0`, else "No space was freed." `HeadlineSpeechText` uses `FormatForSpeech` and "plus" ("Free space went from 6.2 gigabytes to 19.4 gigabytes, plus 13.2 gigabytes"). A `Caption` under the headline, `FootnoteText` = "Other apps also write to C:, so measured results can differ slightly.", visible (`ShowFootnote`) when `expected > 0` and `Math.Abs(gain - expected) > expected / 10`. `expected` = the sum of `BytesFreed` of the results whose catalog rule's `Action.DeleteMode` is not `RecycleBin`, plus those that are when `SettingsService.Current.PersonalFilesMode == DeleteMode.Permanent` (moving files to the Recycle Bin frees no space, so those bytes never show up in the measurement).
- **Skip reasons in words (Phase 10 fix, FR-CLN-10).** `ActionRowViewModel.SkipText` = "Skipped: " + the counts joined with ", ", each "{count:N0} {words}", with `public static string SkipReasonText(SkipReason reason)`: `InUse` "in use", `AccessDenied` "access denied", `ChangedSinceScan` "changed since scan", `Protected` "protected", `NotFound` "already gone", `PathTooLong` "path too long", `CancelledByUser` "stopped", `Other` "other". **DO NOT** show enum names to users (a check found "Skipped: 1 InUse").
- **Empty Recycle Bin**: visible if the process user is the interactive user and `RecycleBin.Query` > 0. Confirm, then run a one-action plan for the catalog rule `user.recycle-bin` (`EmptyRecycleBin`) through `CleanupSessionFactory.Create(...).Runner` (so it gets the mutex, validation and audit), and refresh the Results numbers.
- **IT handoff**: visible if any result is `NotRun` because of elevation or UAC, or any machine finding was unselectable because of `DisableElevation`. `CopySummaryCommand` (`TicketSummaryWriter` → `Clipboard.SetText` on the UI thread). `OpenHelpdeskCommand` is visible only if `policy.HelpdeskUrl` starts with `https://`.
- `RescanCommand` and `ExportReportCommand`.

**ExploreView / ExploreViewModel (SCR-07)**
Layout grid: row 0 toolbar (Auto), row 1 top panes (`2*`, `MinHeight="120"`), row 2 `GridSplitter` (8 px, style `SP.RowSplitter`), row 3 treemap (`3*`, `MinHeight="120"`), row 4 status bar (Auto). The top panes form a two-column grid (tree `2*` with `MinWidth="320"`, an 8 px `GridSplitter` with style `SP.ColumnSplitter`, file types `1*` with `MinWidth="200"`).
- The splitter styles live in `Resources/Styles.xaml`: an 8 px transparent hit area with a 4 px rounded grip bar (`SP.CardBorderBrush`, `SP.SubtleTextBrush` on mouse-over) and the tooltip "Drag to resize". **DO NOT** rely on the Fluent theme's default `GridSplitter`: it is fully transparent, so users cannot find it.

**Focus from the Plan.** In `OnNavigatedToAsync`, after `LoadScan` (if the scan changed), if `AppState.FocusNode` is set: clear it, then `FocusOn(node)`. `FocusOn` checks that the node belongs to the scan on screen (walk `Parent` to the top and compare with `scan.Root`), sets `TreemapRoot` to the folder (`node.Directory`: the folder itself, or a file's parent folder) so its neighbours are visible, and then sets `SelectedNode`, which reveals the tree row. The view is created again on each navigation, so `ExploreView` also calls `TreeList.ScrollIntoView(TreeList.SelectedItem)` on `Loaded`.

`TreeGridViewModel`: a **flattened tree** in one `ObservableCollection<TreeRowViewModel>`. **DO NOT** use WPF `TreeView`, which is unusably slow for large trees.
```csharp
public sealed partial class TreeRowViewModel : ObservableObject
{
    public required NodeRef Node { get; init; }
    public required int Depth { get; init; }
    [ObservableProperty] private bool _isExpanded;
    public bool HasChildren { get; init; }
    public required string Name { get; init; }
    public long SizeOnDisk { get; init; }
    public long Size { get; init; }
    public double PercentOfParent { get; init; }      // 0..1
    public long Items { get; init; }
    public long Files { get; init; }
    public DateTime? LastModifiedLocal { get; init; }
    public string CategoryText { get; init; } = "";
    public string? RuleBadge { get; init; }
    public TreeRowIcon Icon { get; init; }            // Folder, File, Locked, Link, Cloud, Aggregate
}
```
- `Load(DirectoryNode root)`: one row for the root, expanded.
- `Expand(row)`: build child rows (directories and files together), sort with the current sort column (default size on disk, descending), and insert them after `row`. If a directory has more than 1,000 files, include the 1,000 largest plus one `Aggregate` row: "{n} more files ({size})".
- `Collapse(row)`: remove the following rows while `Depth > row.Depth`.
- `RevealNode(NodeRef node)`: expand ancestors from the root and return the row. The view scrolls it into view (code-behind handles the `RowRevealed` event with `ListView.ScrollIntoView`).
- `Sort(column, descending)`: remember the expanded set, reload, and re-expand.
- `ListView` with `GridView`, `VirtualizingPanel.IsVirtualizing="True"`, `VirtualizingPanel.VirtualizationMode="Recycling"`, `ScrollViewer.CanContentScroll="True"`. The name cell indents by `Depth * 16` (`DepthToIndentConverter`) and holds an expander `ToggleButton` (command `ToggleCommand`, parameter = row), an icon glyph, and the name.
- Keyboard: Right expands, Left collapses or moves to the parent, Enter zooms the treemap to a folder.

`ExtensionListViewModel`: rows with swatch, extension (`(no extension)` for id 0), description (`FileTypeDescriptionService`: `SHGetFileInfoW("x" + ext, FILE_ATTRIBUTE_NORMAL, …, SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES)` on the UI thread, cached), bytes, percent, files. Selecting a row sets `HighlightExtensionId`. Selecting it again clears it.
- The swatch is visible **only** while `ColorMode == FileType` (`Visibility` bound to `IsFileTypeColor` through `BoolToVis`). **DO NOT** show it in Category mode: the file-type palette reuses the category colors (for example, the 5th largest type gets `#D9B43A`, the same gold as Caches & temp), so a human check read the swatches as a treemap legend.

**Legend (Phase 10, SCR-07).** In the Explore toolbar, right after **Color by file type**, a `ToggleButton` `x:Name="LegendButton"` with the text "Legend" and `AutomationProperties.Name="Show the treemap colors"`, visible only while `IsFileTypeColor` is false (Category mode). A `Popup` with `PlacementTarget="{Binding ElementName=LegendButton}"`, `Placement="Bottom"`, `StaysOpen="False"`, and `IsOpen` bound two-way to `LegendButton.IsChecked`. Its content: a `Border` (`SP.CardBrush` background, `SP.CardBorderBrush` border, padding 12, corner radius 8) with the title "Treemap colors" and an `ItemsControl` over `ExploreViewModel.LegendRows`; each row is a 14 × 14 `Rectangle` (`Fill="{Binding ColorHex}"`, `Stroke` = `SP.CardBorderBrush`) and the `Label`, margin `0,2`.
- `public sealed record LegendRow(string Label, string ColorHex);` nested in `ExploreViewModel` (a "#RRGGBB" string; WPF converts it to a `Brush` in the binding). `public IReadOnlyList<LegendRow> LegendRows` holds the 15 categories in the §9.4 table order (`ColorPalette.LegendLabel(c)`, `ColorPalette.ForCategory(c)` formatted `$"#{rgb:X6}"`), then "Free space" (`ColorPalette.FreeSpaceDark` when `IsDarkTheme`, else `FreeSpaceLight`) and "Unknown space" (`ColorPalette.Unaccounted`). Rebuild it (and raise `PropertyChanged`) when `IsDarkTheme` changes.
- `ExploreView`'s key handler closes the legend on Esc (`LegendButton.IsChecked = false`, `e.Handled = true`) when it is open.
- **Closing by a click on the button (Phase 10 fix).** Name the popup `x:Name="LegendPopup"` and give the toggle `IsHitTestVisible="{Binding IsOpen, ElementName=LegendPopup, Converter={StaticResource Inverse}}"`. Reason: with `StaysOpen="False"` the click on the open toggle first closes the popup, then toggles it open again, so a check found the legend could not be closed by its own button.
- **DO NOT** show the legend in File type mode: there, the swatches in the file types list are the key (see the swatch rule above).

**Toolbar, zoom and breadcrumbs** (`ExploreViewModel`):
- `TreemapRoot` (`DirectoryNode`, starts at `scan.Root`) is what the treemap shows. `Breadcrumbs` (`ObservableCollection<DirectoryNode>`) holds the chain from `scan.Root` to `TreemapRoot`.
- `ZoomCommand(DirectoryNode)` sets `TreemapRoot`. `ZoomOutCommand` goes to the parent (disabled at the scan root). `NavigateBreadcrumbCommand(DirectoryNode)` jumps to that crumb.
- `ZoomCommand` (double-click, Enter) changes **only** the treemap. The tree keeps its rows; selection still syncs.
- `ZoomOutCommand` and `NavigateBreadcrumbCommand` also select the folder they go to (`SelectedNode = NodeRef.ForDirectory(folder)`, helper `ZoomAndSelect`). The tree then scrolls to that folder's row, so the breadcrumbs, the tree and the treemap all show the same place. The tree keeps its expanded rows. **DO NOT** leave the old selection when going up: a human check found the tree then still shows the deeper folder while the breadcrumbs show its ancestor.
- `ColorMode` toggle (Category / File type). `ShowFreeSpace` and `ShowUnknownSpace` toggles are visible only while `TreemapRoot == scan.Root`; elsewhere the treemap gets `false` for both. Defaults: `ShowUnknownSpace = true` (it is part of used space), `ShowFreeSpace = false` (on a mostly empty drive it would dwarf the content).
- `IsDarkTheme` mirrors `ThemeService.IsDark` (update on `ThemeChanged`) and binds to the treemap.

**Search** (`TreeGridViewModel.ApplyFilter(string? text)`, debounced 300 ms in `ExploreViewModel`):
- Empty or whitespace: `Load(scan.Root)` again (restoring the previous expanded set).
- Otherwise walk the whole tree on a background thread with an explicit stack, collect up to **500** directories and files whose name contains the text (`OrdinalIgnoreCase`), then show those rows together with their ancestor rows (expanded). If the cap was hit, add one info row: "Showing the first 500 matches".

Selection sync: `SelectionService.Selected` (`NodeRef?`) is the single source of truth. The tree, the treemap (`SelectedNode` binding) and the status bar subscribe. Guard against loops by ignoring a set that equals the current value.

`FindingRootIndex` (in ExploreViewModel): after evaluation, collect `(rootPath, Finding)` pairs for every expanded target root of every finding that is not `NotApplicable` or `DisabledByPolicy`. A row's `RuleBadge` = "Cleanable: {title}" (or "Explains: {title}" for InfoOnly) for the longest root that `IsSameOrUnder` matches the row's path.

Context menu: Open in File Explorer, Copy path, Properties (`SHObjectProperties(hwnd, SHOP_FILEPATH, path, null)`), Why is this here?, Move to Recycle Bin…, Exclude from cleanup.
- **Move to Recycle Bin** is enabled when `guard.CheckManualRecycle(...)` is allowed (computed on selection change, with the reason as a tooltip when disabled). The tooltip is `ExploreViewModel.MoveToRecycleBinTip`, bound with `ToolTipService.ShowOnDisabled="True"` (a disabled `MenuItem` shows no tooltip otherwise): "Moves this to the Recycle Bin. You can restore it from there." when allowed; "Not available: Windows or an app manages this location." for protected locations; "Not available: Windows needs this file."; "Not available: you excluded this from cleanup."; "Not available: this is a link to another folder."; otherwise "Not available: {reason}.". Confirm with path, size and any OneDrive warning. Then `RecycleBin.MoveToRecycleBin`. On success: `scan.ApplyRemoval(node)`, refresh the tree rows (reload while preserving the expanded set), re-render the treemap, and write an audit record of type `ManualRecycle`. The guard comes from `CleanupSessionFactory.CreateManualGuard(env)`, built once per scan.
- **Exclude from cleanup**: adds the selected path to `UserSettings.Exclusions` (if not already there, compared with `PathUtil.PathEquals`) and saves the settings. Then show the info "Storage Pilot will never clean this. Plan sizes update after the next scan." The next cleanup session reads the new exclusion (§18.3).

**HistoryView / HistoryViewModel (SCR-08)**: `Sessions` from `AuditLog.ReadSessions()` (newest first). Selecting one shows its results. Export and Open log folder.
- `Sessions`: `ObservableCollection<HistorySessionViewModel>` (a small row class in `HistoryViewModel.cs`: `Started` local time, `FreedText` = `SizeFormatter.Format(FreeBytesAfter - FreeBytesBefore, clamped ≥ 0)`, `SummaryText` = "{n} cleaned, {m} skipped or not run", `Elevated`, and the `SessionSummaryRecord`). Loaded on every navigation; the newest session is selected.
- The selected session's results show in a `ListView` (`GridView`: rule title from the catalog, or the rule id when the rule is gone; outcome; freed; items; message).
- **Export** saves the selected `SessionSummaryRecord` with `JsonSerializer.Serialize(record, StoragePilotJsonContext.Default.SessionSummaryRecord)` to a path from `DialogService.AskSavePath("session-{yyyyMMdd-HHmmss}.json", "JSON (*.json)|*.json")`. **Open log folder** calls `ShellService.OpenFolder(AppPaths.UserLogs)`.
- The **History** navigation item is enabled from Phase 9. With no sessions: "No cleanups yet. Results appear here after you clean."

**SettingsView / SettingsViewModel (SCR-09)**: bound to `UserSettings`:
```csharp
public enum ThemeChoice { System, Light, Dark }

public sealed record WindowPlacementSettings(double Left, double Top, double Width, double Height, bool IsMaximized);

public sealed record UserSettings
{
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;
    public DeleteMode PersonalFilesMode { get; init; } = DeleteMode.RecycleBin;   // added in Phase 6 (DeleteMode is a rule enum)
    public Dictionary<string, int> MinAgeOverrides { get; init; } = new(); // ruleId → days (raise-only, §18.6.1)
    public long LargeFileThresholdBytes { get; init; } = 1L << 30;         // 100 MB .. 10 GB
    public List<string> Exclusions { get; init; } = new();
    public bool ShowNothingFound { get; init; }
    public WindowPlacementSettings? Window { get; init; }
}
```
**Defaults when loading settings.** The same source-generation rule as §12.3 applies: omitted `init` members become `default(T)`. That is dangerous here, because `DeleteMode`'s first value is `Permanent`: a `settings.json` written before Phase 6 has no `personalFilesMode` and would load as permanent delete. So `SettingsService.Load` fills omitted members in the `JsonNode` tree before deserializing: `personalFilesMode: "RecycleBin"`, `theme: "System"`, `largeFileThresholdBytes: 1073741824`, `exclusions: []`, `minAgeOverrides: {}`.

**Window placement.** Save in `MainWindow.OnClosing` (not `OnClosed`: after the window is destroyed `RestoreBounds` is always `Rect.Empty`) from `Window.RestoreBounds` plus `WindowState == Maximized`, but **only** if `Left`, `Top`, `Width` and `Height` are all finite (`double.IsFinite`) and `Width > 0 && Height > 0`. `RestoreBounds` is `Rect.Empty` (infinite values) for a window that was never moved or resized, and `System.Text.Json` throws on infinity or NaN. Otherwise keep the previous `Window` value. On restore, apply the saved rectangle only if it is finite, at least `MinWidth` × `MinHeight`, and intersects `SystemParameters.VirtualScreenLeft/Top/Width/Height`; otherwise use the default size and center on screen. Saving settings on close must never throw: wrap it in `try/catch`, log a Warning, and continue closing.

**Settings cards (Phase 10, SCR-09, FR-POL-03).** The page shows these cards in this order: Appearance, Your files, Excluded folders, Scanning, Privacy, About. `SettingsViewModel` also takes `ShellService` and `PolicySettings` in its constructor (both are already registered in DI).
- **Excluded folders:** the caption becomes "Storage Pilot never cleans these folders and never shows them as cleanable." Add a **Browse…** button before **Add**: `BrowseExclusionCommand` calls `_dialogs.AskFolder()`; on `null` it does nothing; otherwise it sets `NewExclusion` to the folder and runs the existing `AddExclusion()` (same validation and messages).
- **Scanning:** a `CheckBox` "Show items with nothing to clean" bound to `[ObservableProperty] bool _showNothingFound`. `LoadFromSettings` sets it from `UserSettings.ShowNothingFound`; `OnShowNothingFoundChanged` calls `Save()` unless loading; `Save()` writes `ShowNothingFound = ShowNothingFound`. Caption: "Applies the next time you open Clean up." (`PlanViewModel.Load` already reads it.)
- **Privacy:** the fixed text "Storage Pilot never connects to the internet. Logs and reports stay on this PC unless you share them." and a button **Open log folder** (`OpenLogFolderCommand` → `_shell.OpenFolder(AppPaths.UserLogs)`).
- **About:** read-only text, computed once in the constructor:
  - `VersionText` = "Version " + the App assembly's `AssemblyInformationalVersionAttribute.InformationalVersion`, or "Version unknown". The SDK appends `+<40-character commit id>`: show the part before `+`, then, when a suffix exists, " (" + its first 7 characters + ")". Example: "Version 1.0.0 (e4896cf)".
  - `BuildDateText` = "Built " + the value of the `AssemblyMetadataAttribute` whose `Key` is `BuildDate` (§3.4), or "Build date unknown".
  - `PolicyText` = `policy.IsManaged` ? "Managed by your organization" : "No organization policy is set."
  - The fixed text "Command line: StoragePilot.exe --report <folder> writes reports and returns an exit code. It shows nothing in a console window."
  - An `Expander` "Open-source notices" holding a read-only `TextBox` (`TextWrapping="Wrap"`, `VerticalScrollBarVisibility="Auto"`, `MaxHeight="300"`, `FontFamily="Consolas"`) bound to `NoticesText`. `NoticesText` is read once from the embedded resource `StoragePilot.App.THIRD-PARTY-NOTICES.txt` (`Assembly.GetManifestResourceStream` + `StreamReader`). If the stream is null or reading throws `IOException`, log a Warning and use "The notices could not be loaded."
- **DO NOT** show the policy's helpdesk phone or any other policy value on the About card. Only managed or not.

`ThemeChoice` and `WindowPlacementSettings` live in `UserSettings.cs` (small types used only with it, G-21). Stored as `%LOCALAPPDATA%\StoragePilot\settings.json` (`AppPaths.SettingsFile`) via an App-level `AppJsonContext` (source-generated, in `Services/AppJsonContext.cs`). A corrupt file is logged, renamed to `settings.bad.json`, and defaults are used.

#### 18.6.1 How settings affect rules
- `MinAgeOverrides` can only **raise** a target's `MinAgeDays` (`effective = Math.Max(catalog, override)`). Allowed for `user.temp`, `user.downloads-installers`, `user.old-outlook-ost` and `user.onedrive-free-up-space` (the last applies to `minDaysSinceWrite`). Use `RuleOverrides.Apply(rule, minAgeOverrides, largeFileThresholdBytes)` in `Rules/RuleOverrides.cs` (`public static RuleDefinition Apply(RuleDefinition rule, IReadOnlyDictionary<string, int> minAgeOverrides, long largeFileThresholdBytes)`), which returns a new `RuleDefinition` using `with` expressions. It takes plain values, not `UserSettings`, because Core cannot reference the App. The evaluator and executors both use it.
- `LargeFileThresholdBytes` replaces `MinFileBytes` for `user.large-files` (clamped 100 MB to 10 GB).
- `PersonalFilesMode = Permanent` sets `CleanupAction.DeleteMode = Permanent` for `RecycleItems` rules. `RecycleItemsExecutor` then uses `FileDeleter` instead of the Recycle Bin. This is the **only** allowed difference between a plan's `DeleteMode` and the catalog's (the runner checks this).
- Exclusions are normalized on save and passed to the evaluator, guard and plan.

### 18.7 Theme, styles and icons
- `ThemeService.Apply(UserSettings)`: if `SystemParameters.HighContrast` is true, **do not set** `Application.ThemeMode` (a known issue with Fluent plus high contrast) and use `SystemColors` for the `SP.*` brushes. Otherwise set `Application.Current.ThemeMode` to `ThemeMode.System`, `ThemeMode.Light` or `ThemeMode.Dark`.
- Dark detection for `System`: `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`, `AppsUseLightTheme` = 0 ⇒ dark. Re-apply on `Microsoft.Win32.SystemEvents.UserPreferenceChanged` (marshal to the UI thread).
- `Resources/Theme.xaml` defines our own brushes. `ThemeService` replaces their values for light, dark or high contrast. Views reference them only with `{DynamicResource …}`.

| Key | Light | Dark | High contrast |
|---|---|---|---|
| `SP.SafeBrush` | `#2E7D32` | `#81C784` | `SystemColors.HighlightBrush` |
| `SP.ReviewBrush` | `#B26A00` | `#FFB74D` | `SystemColors.HighlightBrush` |
| `SP.AdvancedBrush` | `#B3261E` | `#F28B82` | `SystemColors.HighlightBrush` |
| `SP.InfoBrush` | `#5F6368` | `#BDC1C6` | `SystemColors.GrayTextBrush` |
| `SP.CardBrush` | `#FFFFFF` | `#2B2B2B` | `SystemColors.WindowBrush` |
| `SP.CardBorderBrush` | `#E0E0E0` | `#3D3D3D` | `SystemColors.WindowTextBrush` |
| `SP.SubtleTextBrush` | `#5F6368` | `#A8A8A8` | `SystemColors.GrayTextBrush` |
| `SP.FreeSpaceBrush` | `#E6E6E6` | `#3A3A3A` | `SystemColors.ControlBrush` |
| `SP.TextBrush` | `#E4000000` | `#FFFFFF` | `SystemColors.WindowTextBrush` |
| `SP.NavHoverBrush` | `#08000000` | `#0BFFFFFF` | `SystemColors.WindowBrush` |
| `SP.NavSelectedBrush` | `#0F000000` | `#15FFFFFF` | `SystemColors.HighlightBrush` |
| `SP.NavSelectedTextBrush` | `#E4000000` | `#FFFFFF` | `SystemColors.HighlightTextBrush` |
| `SP.NavIndicatorBrush` | `SystemColors.AccentColorDark1` | `SystemColors.AccentColorLight2` | `SystemColors.HighlightTextBrush` |
| `SP.LayerBrush` | `#80FFFFFF` | `#4C3A3A3A` | `SystemColors.WindowBrush` |
| `SP.LayerBorderBrush` | `#0F000000` | `#19000000` | `SystemColors.WindowTextBrush` |
| `SP.FocusBrush` | `#E4000000` | `#FFFFFF` | `SystemColors.WindowTextBrush` |

- `SP.NavIndicatorBrush` follows the Windows accent color, so `ThemeService` sets it apart from the hex palette (`NavIndicatorKey`). All other rows live in `ThemeService.Palette` and in `Theme.xaml` (light values).
- Primary actions use the Fluent accent button: Home "Analyze", Plan "Clean selected", Results "Scan again". Write `Style="{DynamicResource AccentButtonStyle}"`. **DO NOT** write `{StaticResource AccentButtonStyle}` or `StaticResource` for any Fluent key: high contrast does not load Fluent, so the window would fail to load. With `DynamicResource` the button falls back to the default style.

- Icons: font `Segoe Fluent Icons, Segoe MDL2 Assets`, with glyphs stored as string resources in `Icons.xaml`. Suggested glyphs (verify each one in Character Map before use): Home `E80F`, Settings `E713`, History `E81C`, Folder `E8B7`, Document `E8A5`, Lock `E72E`, Link `E71B`, Cloud `E753`, Warning `E7BA`, Info `E946`, Checkmark `E73E`, Cancel `E711`, Delete `E74D`, Search `E721`, Refresh `E72C`, Zoom out `E71F`.
- Sizes: page padding 24, card padding 16, corner radius 8, spacing 8/12/16. Font sizes: page title 28 (SemiBold), section title 20 (SemiBold), body 14, caption 12.

### 18.8 Accessibility checklist
- `AutomationProperties.Name` on every icon-only button and every chip.
- Progress text uses `AutomationProperties.LiveSetting="Polite"`.
- Explore: F6 cycles focus tree → file types → treemap. Ctrl+F focuses search. Esc closes the details panel and dialogs.
- Size text read by screen readers uses words: `SizeFormatter.FormatForSpeech(bytes)` → "2.4 gigabytes".
- Test at 200% text scaling and in a high-contrast theme (§22.5).

**Phase 10 pass (exact changes):**
| Where | Change |
|---|---|
| Esc, Plan | `PlanView` gets `<UserControl.InputBindings><KeyBinding Key="Escape" Command="{Binding CloseDetailsCommand}"/></UserControl.InputBindings>`. |
| Esc, Explore | Closes the legend popup (§18.6 Legend). Dialogs already close on Esc (`MessageBox`, `ConfirmDialog`'s `IsCancel` button). |
| Plan row size | `FindingViewModel.SizeSpeechText`: the `SizeText` rules with `FormatForSpeech` ("Size unknown", "about 2.4 gigabytes", "1.8 gigabytes of 2.2 gigabytes"). Raised wherever `SizeText` is raised. The row's size `TextBlock` gets `AutomationProperties.Name="{Binding SizeSpeechText}"`. |
| Plan header | `PlanViewModel.TotalSelectedSpeechText` = "Selected: " + `FormatForSpeech(selected)`, set next to `TotalSelectedText`. On the "Selected:" `TextBlock`. |
| Home drive card | `HomeViewModel.DriveSpeechText` = "{FormatForSpeech(FreeBytes)} free of {FormatForSpeech(TotalBytes)}", set in `Refresh` next to `TotalBytes`/`FreeBytes`. On the `DriveUsageBar` element. |
| Results headline | `ResultsViewModel.HeadlineSpeechText` (wording in §18.6 Results "Headline and footnote"), set next to `HeadlineText`. On the headline `TextBlock`. |
| Icon-only buttons | Every `Button` or `ToggleButton` in `Views/*.xaml` and `Controls/*.xaml` whose visible content has no text (only a glyph from `Icons.xaml` or an image) gets `AutomationProperties.Name` (its tooltip text, or the action in 2–4 words). |
| Chips | The Plan chip template's root element gets `AutomationProperties.Name="{Binding}"` (the chip text). |
- **DO NOT** change any visible text, layout or color in this pass. **DO NOT** hard-code colors; views use `SP.*` brushes or the theme's (§18.7), which is what makes high contrast work.

### 18.9 `SizeFormatter` (Core, `Formatting/SizeFormatter.cs`)
```csharp
namespace StoragePilot.Core.Formatting;

public static class SizeFormatter
{
    public static string Format(long bytes) { … }           // "12.4 GB"
    public static string FormatForSpeech(long bytes) { … }  // "12.4 gigabytes"
}
```
- `FormatForSpeech` uses the same numbers and rules as `Format`, with the words `bytes`, `kilobytes`, `megabytes`, `gigabytes`, `terabytes` (`1` → `"1 byte"`).
- Tests that check the decimal separator set `CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US")` inside `try` and restore the old culture in `finally`.

Binary units with Explorer labels: `bytes`, `KB`, `MB`, `GB`, `TB` (1 KB = 1024 bytes).
- `< 1024` → `"{n} bytes"` (`"0 bytes"`, `"512 bytes"`).
- Otherwise divide until `< 1024` (stop at TB). If the value is `< 100`, show 1 decimal (`"1.0 KB"`, `"12.4 GB"`). Otherwise 0 decimals (`"820 MB"`, `"128 GB"`).
- Use `CultureInfo.CurrentCulture` for the decimal separator. Never pass sizes through `double.ToString()` without a format.

`TextShortener` (Core, `Formatting/TextShortener.cs`, added in Phase 5):
```csharp
public static class TextShortener
{
    /// <summary>"C:\Users\dana\AppData\…\Teams\Cache" style: keeps the start and the end, "…" in the middle, total length = maxChars.</summary>
    public static string MiddleEllipsis(string text, int maxChars);
}
```
- If `text.Length <= maxChars`, return `text`. If `maxChars < 5`, return `text[..maxChars]`.
- Otherwise keep `(maxChars - 1) / 2` characters from the start and the rest of the budget (minus 1 for `…`) from the end.
- Test `TextShortener_MiddleEllipsis`: short text unchanged; a 100-character text with `maxChars = 80` returns exactly 80 characters that start with the original start, end with the original end, and contain one `…`.

---

## 19. Policy

Namespace `StoragePilot.Core.Policy`. Requirements FR-POL-01 … FR-POL-04.

### 19.1 Registry values
Key: `HKLM\SOFTWARE\Policies\StoragePilot` (64-bit view, read-only). Every value is optional.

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
| `ConfigMgrCacheMinDays` | DWORD | 7 | 1–365 | **Raises** (never lowers) `minDaysSinceReference`: `Math.Max(catalog, policy)`. A smaller value is ignored, because policy never weakens safety (§19.2). |
| `ExcludedPaths` | MULTI_SZ | empty | full paths (env vars expanded) | Never deleted, never shown as cleanable. |
| `MachineAuditEnabled` | DWORD | 1 | 0/1 | 0 = skip the ProgramData audit copy. |
| `AllowCliClean` | DWORD | 0 | 0/1 | **v1.1**. Read and stored, but unused in v1. |
| `CustomRulesFile` | SZ | empty | path | **v1.1**. Read and stored, but unused in v1. |

### 19.2 Implementation
```csharp
namespace StoragePilot.Core.Policy;

public sealed record PolicySettings
{
    public bool ReportOnly { get; init; }
    public bool DisableElevation { get; init; }
    public IReadOnlySet<string> DisabledRules { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlySet<string> ForceDefaultOffRules { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public string HelpdeskName { get; init; } = "your IT team";
    public string? HelpdeskUrl { get; init; }
    public string? HelpdeskPhone { get; init; }
    public int LowSpaceWarningPercent { get; init; } = 15;
    public int CriticalSpacePercent { get; init; } = 5;
    public int? StaleProfileDays { get; init; }
    public IReadOnlyList<string> ProtectedProfiles { get; init; } = [];
    public int? ConfigMgrCacheMinDays { get; init; }
    public IReadOnlyList<string> ExcludedPaths { get; init; } = [];
    public bool MachineAuditEnabled { get; init; } = true;
    public bool AllowCliClean { get; init; }
    public string? CustomRulesFile { get; init; }
    public bool IsManaged { get; init; }        // true if ANY value was present
}

public interface IPolicySource
{
    object? GetValue(string name);              // null when missing
}
```
- `PolicyReader.Read(IPolicySource source, Serilog.ILogger log)` converts and validates each value. A wrong type or out-of-range value is logged as a Warning and the default is used.
- `RegistryPolicySource` reads the real key. Tests use a dictionary-backed fake.
- Policy is read **once** at startup (UI), and again fresh in the worker and the CLI.
- **Policy never weakens safety** (FR-POL-04): no value can add deny-list exceptions, lower age limits below the catalog, or enable an action type that isn't in the catalog.

**Exact API (Phase 9).**
```csharp
public static class PolicyReader
{
    public static PolicySettings Read(IPolicySource source, Serilog.ILogger log);
}

public sealed class RegistryPolicySource : IPolicySource
{
    public const string KeyPath = @"SOFTWARE\Policies\StoragePilot";
    /// <summary>HKLM, 64-bit view, opened read-only (writable: false). A missing key or value returns null.
    /// DWORD → int, MULTI_SZ → string[], SZ/EXPAND_SZ → string (the raw value).</summary>
    public object? GetValue(string name);
}
```
Conversion in `PolicyReader.Read` (each value on its own; a wrong type or bad value logs a Warning naming the value and keeps the default; a value whose read throws `IOException`, `UnauthorizedAccessException` or `SecurityException` also logs a Warning and keeps the default, so an unreadable key never stops the App, the worker or the CLI from starting):
- DWORD values must be `int`. `ReportOnly`, `DisableElevation`, `MachineAuditEnabled`, `AllowCliClean` accept only 0 or 1.
- Ranges as in §19.1. `CriticalSpacePercent` must also be below the final `LowSpaceWarningPercent`, or both thresholds fall back to their defaults (15 and 5).
- `HelpdeskName` 1–80 characters, `HelpdeskPhone` 1–40 characters (trimmed). `HelpdeskUrl` must parse as an absolute `https://` URI, or it is ignored.
- MULTI_SZ values must be `string[]`. Empty and whitespace entries are dropped. `DisabledRules` and `ForceDefaultOffRules` become `HashSet<string>(StringComparer.OrdinalIgnoreCase)`.
- `ExcludedPaths`: each entry goes through `Environment.ExpandEnvironmentVariables`, must then be fully qualified, and is stored as `PathUtil.Normalize(entry)`. Other entries are logged and dropped.
- `ProtectedProfiles`: an entry starting with `S-1-` is a SID; any other entry is an account name. **Both** `RuleEvaluator` and `RemoveUserProfilesExecutor` add an entry's SID directly when it is a SID, and otherwise match it against `UserProfileInfo.AccountName` ignoring case.
- `IsManaged` = at least one value was present (even an invalid one).
- Log one Information line with the values that were set (never the helpdesk phone number), so support can see the effective policy.

**Where each value takes effect (Phase 9 wiring).**
| Value | Where |
|---|---|
| all | App DI: `services.AddSingleton(sp => PolicyReader.Read(new RegistryPolicySource(), sp.GetRequiredService<Serilog.ILogger>()))`. Worker (§16.5 step 6) and CLI: `PolicyReader.Read(new RegistryPolicySource(), log)`. |
| `ReportOnly` | Guard step 1 (exists). Banner `BannerKind.ReportOnly`: "Your organization turned off cleaning on this PC. Storage Pilot shows what uses space, but it doesn't remove anything." Plan: **Clean selected** hidden (`PlanViewModel.IsCleaningAllowed = !policy.ReportOnly`). Explore's manual recycle is already refused by the guard. |
| `DisableElevation` | `HomeViewModel.CanRestartElevated = !env.IsElevated && !policy.DisableElevation` and the same check in `ElevationService`. Machine findings are already unselectable (`FindingViewModel`). Defense in depth: `CleanupRunner` step 2 turns a machine action into `NotRun` "Turned off by your organization." when the session is not elevated and `DisableElevation` is set, so the worker never starts. |
| `HelpdeskName`, `HelpdeskUrl`, `HelpdeskPhone` | Results IT handoff card ("Some items need an administrator. Contact {HelpdeskName} {HelpdeskPhone}."), **Copy summary** (`TicketSummaryWriter`), **Open helpdesk**. |
| `LowSpaceWarningPercent`, `CriticalSpacePercent` | `HomeViewModel.ComputeHealth(volume, policy)` and `ReportBuilder.HealthOf(volume, policy)`: Critical if free < 10 GB or free % < Critical; Low if free < 25 GB or free % < Low; otherwise Healthy. |
| `ExcludedPaths` | Guard step 12 (exists), and `ScanViewModel`'s `EvaluationOptions.UserExclusions` = user exclusions plus `policy.ExcludedPaths`, so they are never shown as cleanable. |
| `StaleProfileDays`, `ConfigMgrCacheMinDays` | Raise-only, `Math.Max(catalog, policy)` (§15.6.3, §15.6.9, `RuleEvaluator`). |
| `ProtectedProfiles` | SIDs and account names, as above. |
| `DisabledRules`, `ForceDefaultOffRules`, `MachineAuditEnabled` | Already wired (evaluator, runner, worker, audit). |

---

## 20. Logging, audit and history

### 20.1 `AppPaths` (Core, `Logging/AppPaths.cs`)
| Name | Location | Written by |
|---|---|---|
| `UserRoot` | `%LOCALAPPDATA%\StoragePilot` (via `Environment.GetFolderPath(SpecialFolder.LocalApplicationData)`) | UI |
| `UserLogs` | `UserRoot\Logs` | UI, non-elevated CLI |
| `UserAudit` | `UserRoot\Audit` | UI |
| `Work` | `UserRoot\Work` | UI (plan), worker (progress) |
| `SettingsFile` | `UserRoot\settings.json` | UI |
| `MachineRoot` | `%ProgramData%\StoragePilot` | elevated only |
| `MachineLogs` | `MachineRoot\Logs` | worker, elevated CLI |
| `MachineAudit` | `MachineRoot\Audit` | worker, elevated UI |
| `DefaultReports` | `MachineRoot\Reports` | CLI default output |

```csharp
namespace StoragePilot.Core.Logging;

public static class AppPaths
{
    public static string UserRoot { get; } =
        Path.Join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "StoragePilot");
    public static string UserLogs { get; } = Path.Join(UserRoot, "Logs");
    public static string UserAudit { get; } = Path.Join(UserRoot, "Audit");
    public static string Work { get; } = Path.Join(UserRoot, "Work");
    public static string SettingsFile { get; } = Path.Join(UserRoot, "settings.json");
    public static string MachineRoot { get; } =
        Path.Join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData), "StoragePilot");
    public static string MachineLogs { get; } = Path.Join(MachineRoot, "Logs");
    public static string MachineAudit { get; } = Path.Join(MachineRoot, "Audit");
    public static string DefaultReports { get; } = Path.Join(MachineRoot, "Reports");

    public static void EnsureUserFolders() { /* Directory.CreateDirectory for UserRoot, UserLogs, UserAudit, Work */ }
    public static void DeleteOwnFile(string path) { … }   // added in Phase 8 (needs PathUtil)
    public static void CleanOldWorkFiles() { … }          // added in Phase 8
}
```
- `EnsureUserFolders()` creates the user folders. Machine folders are created only by elevated code.
- `DeleteOwnFile(string path)` deletes a file **only** if it is strictly under `Work` or `UserLogs`, and it is the single allowed `File.Delete` outside `FileDeleter` (G-02). Anything else throws `InvalidOperationException`.
- `CleanOldWorkFiles()` runs at startup and deletes `Work` files older than 1 day.
- App-owned paths may use `SpecialFolder.LocalApplicationData`. **Rule targets** may not (§10.5).

### 20.2 Serilog configuration (`AppLogging`)
```csharp
namespace StoragePilot.Core.Logging;

public static class AppLogging
{
    public static void ConfigureForUi() => Configure(AppPaths.UserLogs, "app");
    public static void ConfigureForWorker() => Configure(AppPaths.MachineLogs, "worker");
    public static void ConfigureForCli(bool elevated) =>
        Configure(elevated ? AppPaths.MachineLogs : AppPaths.UserLogs, "cli");

    private static void Configure(string logFolder, string prefix)
    {
        // 1. Directory.CreateDirectory(logFolder).
        // 2. Minimum level: Debug if File.Exists(Path.Join(AppPaths.UserRoot, "debug.flag")), otherwise Information.
        // 3. Build Log.Logger exactly as below, with that minimum level.
    }
}
```
```csharp
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .Enrich.WithProperty("Pid", Environment.ProcessId)
    .WriteTo.File(
        path: Path.Join(logFolder, $"{prefix}-.log"),          // prefix: app | worker | cli
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 14,
        outputTemplate: "{Timestamp:yyyy-MM-ddTHH:mm:ss.fffzzz} [{Level:u3}] ({Pid}) {SourceContext}: {Message:lj}{NewLine}{Exception}")
    .CreateLogger();
```
The timestamp includes the UTC offset, which satisfies G-23 for logs. Call `Log.CloseAndFlush()` on exit (in `App.OnExit`, at the end of `WorkerHost.Run` and `CliRunner.Run`). The minimum level can be raised to Debug by a human by creating an empty file `UserRoot\debug.flag`. This is a support aid, not a setting.

### 20.3 Audit records
```csharp
namespace StoragePilot.Core.Logging;

public sealed record AuditRecord
{
    public required DateTime TimestampUtc { get; init; }
    public required Guid SessionId { get; init; }
    public required string RecordType { get; init; }     // "Action" | "Item" | "ManualRecycle"
    public required string ProcessUser { get; init; }
    public string? TargetUser { get; init; }
    public bool Elevated { get; init; }
    public string? RuleId { get; init; }
    public string? ActionType { get; init; }
    public string? Path { get; init; }
    public long Bytes { get; init; }
    public string? Outcome { get; init; }
    public string? Reason { get; init; }
}

public sealed record SessionSummaryRecord
{
    public required Guid SessionId { get; init; }
    public required string ComputerName { get; init; }
    public required DateTime StartedUtc { get; init; }
    public required DateTime FinishedUtc { get; init; }
    public required string ProcessUser { get; init; }
    public string? TargetUser { get; init; }
    public bool Elevated { get; init; }
    public bool WorkerUsed { get; init; }
    public long FreeBytesBefore { get; init; }
    public long FreeBytesAfter { get; init; }
    public required IReadOnlyList<ActionResult> Results { get; init; }
}
```
Files (JSON Lines, UTF-8, one record per line):
- `UserAudit\audit-YYYYMM.jsonl`: `Action` records for every action; `Item` records for PerItem rules, Recycle Bin moves and profile removals (one per item); `ManualRecycle` records.
- `UserAudit\sessions.jsonl`: one `SessionSummaryRecord` per session.
- The worker and elevated sessions also write machine actions to `MachineAudit\audit-YYYYMM.jsonl` and `MachineAudit\sessions.jsonl` (unless `MachineAuditEnabled = 0`).

Bulk rules (`DeleteMatchingFiles`) write **one** `Action` record with totals plus up to 100 skipped samples, never one record per deleted temp file.

`AuditLog` writes with `FileMode.Append`, `FileShare.Read`, under a `lock`, flushing per record. `ReadSessions()` skips malformed lines, logging a Warning.

```csharp
namespace StoragePilot.Core.Logging;

public sealed class AuditLog
{
    /// <summary>machineAuditFolder is null until Phase 8 (and when MachineAuditEnabled is 0).</summary>
    public AuditLog(string userAuditFolder, string? machineAuditFolder, Serilog.ILogger log) { … }

    public void Write(AuditRecord record, bool machine = false);              // audit-YYYYMM.jsonl (UTC month of TimestampUtc)
    public void WriteSession(SessionSummaryRecord record, bool machine = false); // sessions.jsonl
    public IReadOnlyList<SessionSummaryRecord> ReadSessions();               // user folder, file order
}
```
- **One line per record.** The shared `StoragePilotJsonContext` has `WriteIndented = true`, which would split a record over many lines. `AuditLog` keeps one compact context: `private static readonly StoragePilotJsonContext Compact = new(new JsonSerializerOptions(StoragePilotJsonContext.Default.Options) { WriteIndented = false });` and serializes with `Compact.AuditRecord` / `Compact.SessionSummaryRecord`.
- `machine: true` with a null machine folder ⇒ write nothing (no exception).
- Create the folder (`Directory.CreateDirectory`) before the first write.
- App DI (Phase 7): `new AuditLog(AppPaths.UserAudit, null, log)`.

**What `CleanupRunner` writes** (step 7 of §15.2), with `ProcessUser = environment.ProcessUserName`, `TargetUser = environment.TargetUserProfile?.AccountName`, `Elevated = environment.IsElevated`:
- One `Action` record per `ActionResult`: `RuleId`, `ActionType`, `Bytes = BytesFreed`, `Outcome = Outcome.ToString()`, `Reason = Message`.
- For each item in `DoneItems`: an `Item` record with `Path`, `Bytes`, `Outcome = "Succeeded"`.
- For each `SkippedSamples` entry of a PerItem action: an `Item` record with `Path`, `Outcome = "Skipped"`, `Reason = Reason.ToString()`.
- One `SessionSummaryRecord` (`WorkerUsed = false` in Phase 7).

Explore's manual **Move to Recycle Bin** writes one `ManualRecycle` record itself (`Path`, `Bytes`, `Outcome`).

**DO NOT** write file contents, file hashes, or anything read from inside files to logs or audit records.

---

## 21. Reports and command line

### 21.1 `ReportModel`
```csharp
namespace StoragePilot.Core.Reporting;

public sealed record ReportModel
{
    public int SchemaVersion { get; init; } = 1;
    public required DateTime GeneratedUtc { get; init; }
    public required string AppVersion { get; init; }
    public required string ComputerName { get; init; }
    public string? UserName { get; init; }                         // interactive user
    public required string OsVersion { get; init; }                // "Windows 11 24H2 (26100.2605)"
    public required ManagementSignals Management { get; init; }
    public required ReportVolume Volume { get; init; }
    public required ReportScan Scan { get; init; }
    public required IReadOnlyList<ReportFolder> TopFolders { get; init; }
    public required IReadOnlyList<ReportCategory> Categories { get; init; }
    public required IReadOnlyList<ReportFinding> Findings { get; init; }
    public ReportCleanup? Cleanup { get; init; }
}

public sealed record ReportVolume(long TotalBytes, long FreeBytes, long UsedBytes, double FreePercent, string Health);
public sealed record ReportScan(long Files, long Directories, double DurationSeconds, bool Elevated, long UnaccountedBytes, long AccessDeniedCount);
public sealed record ReportFolder(string Path, long Bytes, string Category);
public sealed record ReportCategory(string Category, long Bytes);
public sealed record ReportFinding(string Id, string Title, string Safety, string Status, long EstimatedBytes, string Confidence, long ItemCount);
public sealed record ReportCleanup(DateTime StartedUtc, long MeasuredBytesFreed, IReadOnlyList<ActionResult> Results);
```
(The `Report*` helper records may share `ReportModel.cs`, per the G-21 exception for small result records.)

`ReportBuilder` rules:
- **TopFolders:** all directories with `1 <= Depth <= 3`, sorted by `TotalAllocated` descending, first 20.
- **Categories:** the sum of `AttributedAllocated` per file `Category`, plus `"Unknown space"` = `UnaccountedBytes`. Sorted descending.
- **Findings:** every finding except `DisabledByPolicy`.

Exact API (Phase 9):
```csharp
public sealed class ReportBuilder    // DI singleton (§18.3); the CLI constructs it directly
{
    public ReportBuilder(PolicySettings policy) { … }

    public ReportModel Build(ScanResult scan, EnvironmentInfo env, IReadOnlyList<Finding> findings,
                             CleanupSessionResult? cleanup, DateTime nowUtc);

    /// <summary>"Healthy", "Low" or "Critical" with the §19.2 thresholds (the same rule as Home).</summary>
    public static string HealthOf(VolumeInfo volume, PolicySettings policy);
}
```
- `AppVersion` = the Core assembly's `AssemblyInformationalVersionAttribute`, else its version. `UserName` = `env.InteractiveUser?.DisplayName`. `OsVersion` = `$"Windows 11 {env.OsDisplayVersion} ({env.OsBuild}.{env.OsUbr})"`.
- `ReportScan(scan.FilesScanned, scan.DirectoriesScanned, scan.Duration.TotalSeconds, scan.WasElevated, scan.UnaccountedBytes, scan.AccessDeniedCount)`; `ReportVolume` from `scan.Volume` plus `HealthOf`.
- `ReportFolder.Path` = `node.GetFullPath()`, `Category` = `ColorPalette.LegendLabel(node.Category)`. `ReportCategory.Category` = `ColorPalette.LegendLabel(category)`.
- `ReportFinding`: `Id` = rule id, `Title` = rule title, `Safety`, `Status` and `Confidence` = the enum names.
- `ReportCleanup` from `cleanup` (null when no cleanup ran in this session).

### 21.2 Writers
- `JsonReportWriter`: `JsonSerializer.Serialize(model, StoragePilotJsonContext.Default.ReportModel)`.
- `HtmlReportWriter`: one self-contained file. Inline `<style>`, **no** `<script>`, no external URLs, all text through `WebUtility.HtmlEncode`. Sections: header (computer, user, date), drive bar (two `div`s with percentage widths), top folders table, categories table, findings table, cleanup results (if any).
- `TicketSummaryWriter`: plain text, at most 25 lines:
```
Storage Pilot report: {ComputerName}, {local date time}
User: {user} | Windows 11 {DisplayVersion} ({build}.{ubr})
C: {free} free of {total} ({freePercent:0}% free): {Health}
Managed by: {comma-separated signals}
Largest folders:
  1. {path} ({size})
  2. …   (top 5)
Cleaned this session: {measured freed}   (only if a cleanup ran)
Needs IT:
  - {finding title} ({size or "size unknown"}): {reason}
Contact: {HelpdeskName} {HelpdeskPhone}
```
Writer API (static, pure: they return text; callers write the file with `File.WriteAllText(path, text, new UTF8Encoding(false))`):
```csharp
public static class JsonReportWriter { public static string ToJson(ReportModel model); }
public static class HtmlReportWriter { public static string ToHtml(ReportModel model); }
public static class TicketSummaryWriter { public static string ToText(ReportModel model, PolicySettings policy); }
```
Ticket rules: sizes with `SizeFormatter.Format`; dates with `ToLocalTime()` and the current culture; "Managed by" lists the true `ManagementSignals` names (or "none"); **Needs IT** = findings with `Status == "NeedsAdmin"` plus cleanup results that ended `NotRun` with a message mentioning administrator approval or the organization, largest first, at most 8 lines, reason = the result message or "needs an administrator"; omit the "Cleaned this session" and "Needs IT" blocks when empty; omit `{HelpdeskPhone}` when null. Never more than 25 lines.

**Export.** `DialogService.AskSavePath(string defaultFileName, string filter)` returns a path from `Microsoft.Win32.SaveFileDialog` (owner = main window) or null. The Results page's **Export report** saves `report-{COMPUTERNAME}-{yyyyMMdd-HHmmss}.html` by default (filter "Web page (*.html)|*.html|JSON (*.json)|*.json"; the chosen extension picks the writer), built from `AppState.Scan`, `Environment`, the findings used for the plan (kept in `AppState.ReportFindings` when Progress drops `AppState.Findings`), and `AppState.LastCleanup`. **Copy summary** puts `TicketSummaryWriter.ToText` on the clipboard (`Clipboard.SetText`, UI thread).

### 21.3 Command line (`Cli/CliArguments.cs`, `Cli/CliRunner.cs`)
The exe is a Windows (GUI-subsystem) app, so **nothing is written to a console**. Results go to files and exit codes. Document this in the About page and the deployment notes.

| Argument | Meaning |
|---|---|
| `--report <folder>` | Scan, evaluate, write report(s) to `<folder>` (fully qualified; created if missing). |
| `--format json\|html\|both` | Default `json`. |
| `--threshold-percent <N>` | 1–99. Exit code 4 if `FreePercent < N`. |
| `--version` | Writes `version.txt` (the informational version) to the `--report` folder if given. Exit 0. |
| `--clean …` | **v1.1.** In v1: log "not supported in this version" and exit 2. |

Parsing: a simple manual loop over `args` with no parsing library. Unknown arguments, missing values or invalid numbers ⇒ exit 2.

Exact API (Phase 9, App project, namespace `StoragePilot.App.Cli`):
```csharp
public enum ReportFormat { Json, Html, Both }

public sealed record CliArguments(string? ReportFolder, ReportFormat Format, int? ThresholdPercent, bool Version, bool Clean)
{
    /// <summary>Returns null (and an error text) for unknown arguments, a missing value, a repeated argument,
    /// a non-fully-qualified folder, a format other than json/html/both, or a threshold outside 1-99.</summary>
    public static CliArguments? Parse(string[] args, out string? error);
}

public static class CliRunner
{
    public static int Run(string[] args);   // never writes to a console
}
```
`CliRunner.Run` steps:
1. `AppLogging.ConfigureForCli(Environment.IsPrivilegedProcess)`; log the arguments.
2. `Parse` fails ⇒ log the error, exit **2**. `Clean` ⇒ log "--clean is not supported in this version.", exit **2**.
3. `Version` ⇒ if `ReportFolder` is set, create it and write `version.txt` (the informational version); exit **0**.
4. Only `ThresholdPercent` (no `ReportFolder`) ⇒ read `VolumeInfo.Read(PathUtil.SystemDriveRoot)` (no scan); exit **4** if `FreePercent < N`, else **0**.
5. `ReportFolder` ⇒ detect the environment, read policy, scan the system drive read-only (`Scanner`, progress `null`), load the catalog, evaluate (`RuleEvaluator` built as in the App's DI, with `EvaluationOptions.UserExclusions = policy.ExcludedPaths`), build the report (`cleanup: null`), create the folder, write `report-{COMPUTERNAME}-{yyyyMMdd-HHmmss}` `.json` and/or `.html` (UTC time). Then exit **4** if `ThresholdPercent` is set and `FreePercent < N`, else **0**.
6. Any unexpected exception ⇒ log Fatal, exit **1**. Always `Log.CloseAndFlush()`.
The CLI never deletes anything and never starts the worker.

File names: `report-{COMPUTERNAME}-{yyyyMMdd-HHmmss}.json` / `.html`, using UTC time.

Exit codes: `0` success, `1` unexpected error, `2` invalid arguments, `3` blocked by policy (reserved for `--clean`), `4` below threshold.

Logging: elevated → `MachineLogs\cli-.log`, otherwise `UserLogs\cli-.log`.

Example Intune Remediation detection script (for documentation; IT owns it):
```powershell
$exe = 'C:\Program Files\Storage Pilot\StoragePilot.exe'
$out = 'C:\ProgramData\StoragePilot\Reports'
$p = Start-Process -FilePath $exe -ArgumentList @('--report', $out, '--threshold-percent', '10') -Wait -PassThru
if ($p.ExitCode -eq 4) { Write-Output 'Low disk space'; exit 1 }   # non-compliant
exit 0
```

---

## 22. Testing

### 22.1 Strategy
| Layer | How it's tested |
|---|---|
| Core logic (paths, guard, rules, treemap, formatting) | xUnit unit tests, pure, fast |
| File-system behavior (enumerator, scanner, deleting executors) | xUnit tests in a `TestSandbox` under `%TEMP%` |
| System-tool executors (WU, DO, ConfigMgr, cleanmgr, DISM, profiles) | xUnit tests with fakes (`ISystemToolRunner`, `IServiceControl`, `IConfigMgrCacheClient`, `IRegistryWriter`, `IProfileRemover`) |
| Real system behavior | Manual script on **disposable Windows 11 VMs** (§22.5) |
| UI | Manual script (§22.5). No UI automation in v1. |

### 22.2 `TestSandbox`
```csharp
namespace StoragePilot.Core.Tests.Infrastructure;

public sealed class TestSandbox : IDisposable
{
    public string Root { get; }

    public TestSandbox()
    {
        Root = Path.Join(Path.GetTempPath(), "SPTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string PathOf(string relative) => Path.Join(Root, relative);
    public string CreateDirectory(string relative) { … }
    public string CreateFile(string relative, int sizeBytes = 0, DateTime? creationUtc = null, DateTime? lastWriteUtc = null) { … }
    public string CreateJunction(string relativeLink, string targetFullPath) { … }   // tests only: cmd.exe /c mklink /J
    public string CreateHardLink(string relativeNew, string existingFullPath) { … }  // NativeMethods.CreateHardLinkW. Added in Phase 1 task 3.
    public FileStream LockFile(string fullPath) =>
        new(fullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    // Added in Phase 1 task 2, once PathUtil exists.
    public void AssertInside(string path) =>
        Assert.True(PathUtil.IsSameOrUnder(PathUtil.Normalize(path), Root), $"Path escaped sandbox: {path}");

    public void Dispose()
    {
        // 1) Remove junctions first (Directory.Delete on a junction removes only the link).
        // 2) Then Directory.Delete(Root, recursive: true). Test code may use these APIs; product code may not.
    }
}
```
- `SandboxKnownPaths : IKnownPaths` maps `SystemDrive` to the real system drive (the guard requires it), and maps `WinDir`, `ProgramData`, `ProgramFiles`, `ProgramFilesX86` and `UsersRoot` to folders **inside the sandbox** (`Root\Windows`, `Root\ProgramData`, …). This lets deny lists and exceptions be tested with real file operations safely.
- If `%TEMP%` is not on the system drive, the affected tests call `Assert.Skip`-style early returns with a message (xUnit 2: return early and log via `ITestOutputHelper`).
- **Every** executor test calls `sandbox.AssertInside(...)` on every path it deletes (use a test-only decorator around `FileDeleter` that records paths).

### 22.3 Required tests (minimum list)
| Area | Test names |
|---|---|
| Architecture | `ForbiddenApiTests.NoForbiddenApisOutsideAllowedFiles` |
| Formatting | `SizeFormatter_Formats` (0 → "0 bytes", 512 → "512 bytes", 1024 → "1.0 KB", 1536 → "1.5 KB", 820 MiB → "820 MB", 12.4 GiB → "12.4 GB", 128 GiB → "128 GB", 1.2 TiB → "1.2 TB") |
| Paths | `PathUtil_IsSameOrUnder_*` (prefix trick, root, case), `PathUtil_Normalize_*`, `PathUtil_ContainsShortNameSegment_*` |
| Native | `DirectoryEnumerator_ListsFilesWithSizes`, `_AllocatedAtLeastLogicalForLargeFiles`, `_HandlesUnicodeNames`, `_HandlesPathsLongerThan260`, `_SpansMultipleBuffers` (3,000 files), `_ReturnsNotFoundForMissingDirectory`, `_ReportsJunctionAsReparsePointWithMountPointTag` |
| Scanning | `TraversalPolicy_Decides` (all §8.4 cases), `Scanner_DoesNotFollowJunctionLoop`, `Scanner_CountsHardLinksOnce`, `Scanner_TotalsEqualSumOfFiles`, `Scanner_CancelsWithinTwoSeconds`, `HardLinkResolver_FirstInNameOrderWins`, `Aggregator_ComputesTotalsAndCounts`, `Classifier_AssignsCategories` (pagefile, `.ost`, OneDrive child, `node_modules`, `{WinDir}\ccmcache`), `ExtensionTable_Keys` (".DLL"→".dll", "file."→"", ".gitignore"→"", 17-char extension→"") |
| Treemap | all §17.8 tests |
| Rules | `RuleCatalog_EmbeddedCatalogIsValid`, `Validator_RejectsReviewDefaultSelected`, `Validator_RejectsUnknownToken`, `Validator_RejectsEarlyWildcard`, `Validator_RejectsDeniedRoot` (Phase 7, with check 9), `PathTokenResolver_Resolves*`, `FileFilter_AgeUsesNewerTimestamp`, `FileFilter_SkipsReparseAndOnlineOnly`, `FileFilter_HonorsExcludeFolders`, `RuleEvaluator_EstimatesFromScan`, `RuleEvaluator_NeedsAdminWhenNotElevated`, `RuleEvaluator_BlockedWhenProcessRunning`, `RuleEvaluator_DisabledByPolicy`, `RuleEvaluator_OneRuleThrowingDoesNotBreakOthers`, `RuleOverrides_CanOnlyRaiseAges` |
| Safety | every case in §14.5, `DenyList_NoExceptionInsideAbsoluteDeny`, `ManualRecycle_InsideAppDataAllowedWithWarning`, `ManualRecycle_AppDataRootsDenied`, `ManualRecycle_AppDataWindowsAndPackagesDenied`, `ManualRecycle_AppDataCredentialsDenied`, `ManualRecycle_ProfileFileAllowed`, `ManualRecycle_OneDriveAllowedWithWarning`, `ManualRecycle_ProgramFilesDenied`, `ManualRecycle_RootCustomFolderAllowed` |
| Cleanup | `DeleteMatchingFiles_DeletesOnlyMatchingOldFiles`, `_KeepsTargetRoot`, `_RemovesEmptySubfolders`, `_SkipsLockedFileAsInUse`, `_NeverDeletesThroughJunction` (a junction inside the root points to a sandbox "precious" folder; precious files must survive), `_DryRunDeletesNothing`, `DeleteItems_SkipsChangedSinceScan`, `DeleteItems_WholeFolderRemovesFolder`, `WindowsUpdateCache_RestartsServicesWhenDeletionThrows`, `DiskCleanupHandler_ClearsFlagsWhenToolThrows`, `ConfigMgrCache_DeletesOnlyUnreferencedOldElements`, `RemoveProfiles_SkipsNoLongerEligible`, `ProfileRemover_RejectsMalformedSid`, `CleanupRunner_RunsUserBeforeMachine`, `CleanupRunner_RejectsActionTypeMismatch`, `CleanupRunner_SecondSessionGetsNotRun` (mutex), `SystemToolRunner_RejectsNonSystemExecutable` |
| Worker | `WorkerProtocol_RoundTrips`, `WorkerHost_RejectsPlanOutsideWorkFolder`, `WorkerHost_RejectsStalePlan`, `WorkerHost_IgnoresUserScopeActions`, `WorkerClient_ReadsOnlyCompleteLines` |
| Policy | `PolicyReader_DefaultsWhenEmpty`, `PolicyReader_ReadsEveryValue`, `PolicyReader_OutOfRangeUsesDefault`, `PolicyReader_WrongTypeUsesDefault`, `PolicyReader_IgnoresNonHttpsHelpdeskUrl`, `PolicyReader_CriticalNotBelowLowUsesDefaults`, `PolicyReader_ExpandsAndNormalizesExcludedPaths`, `PolicyReader_IsManagedWhenAnyValuePresent`, `ReportOnly_GuardDeniesEverything` |
| Reports | `ReportBuilder_TopFoldersAndCategories`, `HtmlReportWriter_EncodesText`, `TicketSummary_AtMost25Lines`, `CliArguments_Parses`, `CliArguments_RejectsUnknown` |

### 22.4 `ForbiddenApiTests`
Find the repository root by walking up from `AppContext.BaseDirectory` until `StoragePilot.sln` is found. Scan every `*.cs` file under `src/`. Ignore lines whose trimmed text starts with `//`, `///` or `*`. A forbidden token found outside its allowed files fails the test with file and line.

| Token | Allowed only in |
|---|---|
| `File.Delete(` | `Cleanup/FileDeleter.cs`, `Logging/AppPaths.cs` |
| `Directory.Delete(` | `Cleanup/FileDeleter.cs` |
| `SHFileOperationW`, `SHEmptyRecycleBinW` | `Native/NativeMethods.cs`, `Cleanup/RecycleBin.cs` |
| `Microsoft.VisualBasic` | nowhere |
| `.Delete()` | `Cleanup/SystemAbstractions/ProfileRemover.cs` |
| `Process.Start` | `Cleanup/SystemAbstractions/SystemToolRunner.cs`, `Worker/WorkerClient.cs`, `App/Services/ShellService.cs`, `App/Services/ElevationService.cs` |
| `dynamic ` | `Cleanup/SystemAbstractions/ConfigMgrCacheClient.cs` |
| `CreateSubKey(`, `DeleteValue(`, `DeleteSubKey`, `writable: true` | `Cleanup/SystemAbstractions/RegistryWriter.cs` |
| `.SetValue(` (Core files only; WPF uses `SetValue` for dependency properties) | `Cleanup/SystemAbstractions/RegistryWriter.cs` |
| `HttpClient`, `WebClient`, `WebRequest`, `System.Net.Sockets` | nowhere |
| `RecurseSubdirectories = true` | nowhere |
| `DateTime.Now` | nowhere |
| `#pragma warning disable` | nowhere |
| `async void` | `*.xaml.cs` files only |
| `Thread.Sleep(` | nowhere |

### 22.5 Manual test script and VM setup
Create `tests/manual/MANUAL_TEST_SCRIPT.md` containing one numbered procedure per acceptance criterion in FUNCTIONAL_SPEC §18, with expected results and a pass/fail column.

**Layout of `MANUAL_TEST_SCRIPT.md` (Phase 10).** Headings in this order:
1. **How to use this script**: who runs it (a human on disposable VMs only, never a daily-use PC), the result codes (`PASS`, `FAIL`, `N/A` with a reason), and that every result row records the date and the tester's initials.
2. **Test machines**: the §22.5 VM matrix as a table (VM 1–4, what each has), plus the four display modes (light, dark, a high-contrast theme, 200% text size from Settings › Accessibility › Text size).
3. **Before each VM run**: take a VM checkpoint; set `SP_TEST_VM=1`; run `Seed-TestData.ps1`; copy the published exe to the VM; after the run, restore the checkpoint.
4. **Acceptance criteria**: `AC-01` … `AC-14`, one `###` section each, in FUNCTIONAL_SPEC §18 order. Each section has: the criterion quoted exactly; **Setup**; **Steps** (numbered, one action each, naming the exact button and page texts from FUNCTIONAL_SPEC §9 and TECHNICAL_SPEC §18.6); **Expected** (observable results only); **Automated coverage** (one line, or "None"); and a result table with columns `VM`, `Display mode`, `Result`, `Date`, `Initials`, `Notes` and one empty row per VM it applies to. Automated coverage to state: AC-01 `Run-J1InContainer.ps1` (deletion diff only; the screens still need a VM); AC-09 `Run-J1InContainer.ps1 -ReportOnly` (no files removed; the hidden button still needs a VM); AC-11 `Run-WorkerInContainer.ps1` and the `WindowsUpdateCacheExecutor` fault-injection tests; AC-13 none automated (run the exe).
5. **Checks carried over from earlier phases**: `CO-1` … `CO-4`, from the Phase 10 "Carried over" list, same section format.
6. **Display and accessibility checks**: `DA-1` every page in light, dark and high contrast (text readable, nothing invisible, focus visible); `DA-2` every page at 200% text size (nothing clipped, every button reachable by scrolling); `DA-3` keyboard only through J1 (Tab, Enter, Space, Esc, F6 and Ctrl+F in Explore); `DA-4` Narrator reads sizes as words on the Plan, Home and Results pages.
7. **Performance**: a table with `Measure`, `Target`, `Where to read it`, `Result`, `Machine`, `Date`: NFR-01 scan time, NFR-02 peak working set, NFR-04 treemap render time, NFR-05 startup time, each read from the `app-*.log` line in §22.6; NFR-03 (no freeze over 200 ms) by observation.
8. **Release checklist**: §25.5 copied as checkboxes.
- **DO NOT** include steps that clean anything on a machine that is not a disposable VM. **DO NOT** invent behaviour: every expected result must come from FUNCTIONAL_SPEC or TECHNICAL_SPEC.

Create `tests/manual/Seed-TestData.ps1`, which seeds a **disposable VM** with:
- `%TEMP%` files dated 10 days old (set both `CreationTime` and `LastWriteTime`) plus fresh files that must survive.
- A junction loop: `New-Item -ItemType Junction -Path "$env:USERPROFILE\loop" -Target $env:USERPROFILE`.
- A 100 MB file with 3 hard links in different folders (`fsutil file createnew`, then `New-Item -ItemType HardLink`).
- Old installers in Downloads (`.msi`, `.zip`, `.iso` placeholders, dated 45 days old).
- A 2 GB file in Videos (`fsutil file createnew`).
- A locked file in `%TEMP%`: a second script opens it with `FileShare.None` and waits.
- A snapshot of all file paths and sizes under `C:\Users` before cleanup (`before.csv`), for diffing after.

The script must refuse to run unless the environment variable `SP_TEST_VM` equals `1`, so nobody seeds their real machine by accident.

**Report-only in a container.** `Run-J1InContainer.ps1 -ReportOnly` runs as `ContainerAdministrator`, sets `HKLM\SOFTWARE\Policies\StoragePilot\ReportOnly = 1` inside the throwaway container, seeds, and runs `J1Harness C:\SP-Test --expect-report-only`. The harness reads policy with `PolicyReader.Read(new RegistryPolicySource(), log)`, like the App. It fails if the policy is not report-only, if any file left `C:\Users`, or if an old temp file is gone.

**Headless J1 in a container.** `tests/manual/Run-J1InContainer.ps1` (Docker Desktop in Windows-container mode) publishes `tests/manual/J1Harness` and runs it in a throwaway `mcr.microsoft.com/dotnet/sdk:10.0-windowsservercore-ltsc2025` container (`--rm`) as `ContainerUser`, a standard user. `tests/manual` and the harness are mounted read-only. Inside: `Seed-TestData.ps1`, then `J1Harness`, which scans C:, evaluates, selects what J1 selects (every preselected user-scope bulk finding, plus every item of `user.downloads-installers`), runs the real `CleanupRunner` wired like `CleanupSessionFactory`, snapshots `C:\Users` again, and fails if: any removed file is outside the selected roots or approved items; a seeded survivor (fresh temp files, locked file, hard links, 2 GB video, junction loop) is gone; an old temp file remains; or measured free space did not grow. Exit code 0 = PASS. A container has no desktop, so this covers the deletion diff of J1 but **not** the Confirm, Progress and Results screens; those are checked on a desktop VM or Windows Sandbox (Phase 10).

**The elevated helper in a container.** `tests/manual/Run-WorkerInContainer.ps1` publishes the App and runs `tests/manual/Test-WorkerInside.ps1` in the same kind of throwaway container as `ContainerAdministrator` (the helper requires elevation). It checks that `StoragePilot.exe --elevated-worker` refuses (exit 2, no progress file) a plan outside the Work folder, a plan older than 10 minutes and a progress path with another id; and that a valid plan exits 0 with `Started … Done`, empties the seeded Windows Update download cache but keeps the `Download` folder, removes an old `{WinDir}\Temp` file but keeps a fresh one, answers a user-scope action with `NotRun`, leaves `wuauserv` and `bits` in the state they had before (both are started first; `wuauserv` is set to Manual in the container because the image disables it), and writes a machine audit session. Not covered: Disk Cleanup (no `cleanmgr` in Server Core), ConfigMgr (no client) and the UAC prompt (no desktop).

VM matrix: (1) Windows 11 25H2 standalone, (2) Windows 11 24H2 domain-joined with the ConfigMgr client and Patch My PC-published content in `ccmcache`, (3) an Intune-enrolled VM with the IME, (4) an ARM64 device or VM. Run each in light, dark, and a high-contrast theme, and once at 200% text size.

### 22.6 Performance checks
On a reference laptop (NVMe, 8+ logical CPUs, around 1M files on C:), record in the PR: scan time (non-elevated and elevated), peak working set, and treemap render time at full HD. Targets: NFR-01, NFR-02, NFR-04, NFR-05. Log these numbers at Information level so they appear in `app-*.log` (Phase 10, exact lines):
| Where | When | Line |
|---|---|---|
| `ScanViewModel`, right after `_state.Volume = result.Volume;` | every finished scan | `_log.Information("Scan finished in {Seconds:F1} s: {Files} files, {Folders} folders, elevated {Elevated}, peak working set {PeakMb} MB", result.Duration.TotalSeconds, result.FilesScanned, result.DirectoriesScanned, result.WasElevated, peakMb)` with `using Process self = Process.GetCurrentProcess(); long peakMb = self.PeakWorkingSet64 / (1024 * 1024);` |
| `TreemapView.RenderAsync` | every render that was not cancelled | A `Stopwatch` started before `Task.Run` and read after `UpdateSelectionOverlay()`: `Log.Information("Treemap drawn in {Ms} ms at {Width}x{Height}", ms, width, height)` (the control's existing static Serilog `Log`). |
| `MainWindow` | the first `ContentRendered` only | `using Process self = Process.GetCurrentProcess(); double ms = (DateTime.UtcNow - self.StartTime.ToUniversalTime()).TotalMilliseconds;` then `Log.Information("Home shown {Ms:F0} ms after the process started", ms)`. |
- **DO NOT** log paths or file names in these lines. **DO NOT** call `Process.Start` (G-11); `GetCurrentProcess` is allowed.

---

## 23. Phased implementation plan

Each phase ends with a working, tested increment. **Do not start phase N+1 until phase N's acceptance checks pass.** In every phase, the golden rules (§0.2) apply.

**The one allowed overlap:** an orchestrator may run Phase 4 at the same time as Phases 2 and 3, each in its own git worktree, as `docs/HAIKU_PROMPTS.md` §2 describes. Both start only after Phase 1 passes, and both must be merged and green before Phase 5 starts. No other phases may overlap.

### Phase 0: Scaffolding
**Read:** §0–§5, §18.2, the first bullet of §18.7, §18.9, §20.1, §20.2, §22.2, §22.4.

**Build timing (Phase 0 only):** there is nothing to build until task 4 is done. Run the first build and test after task 4, then after every task as usual. Until task 5 adds tests, `dotnet test` may print "No test is available". That is expected.

**Tasks:**
1. Create `global.json`, `Directory.Build.props`, `.editorconfig` and `.gitignore` exactly as in §3.
2. Create projects and solution:
   ```powershell
   dotnet new sln -n StoragePilot --format sln
   dotnet new classlib -n StoragePilot.Core -o src/StoragePilot.Core
   dotnet new wpf -n StoragePilot.App -o src/StoragePilot.App
   dotnet new xunit -n StoragePilot.Core.Tests -o tests/StoragePilot.Core.Tests
   dotnet sln add src/StoragePilot.Core src/StoragePilot.App tests/StoragePilot.Core.Tests
   ```
   **DO NOT** drop `--format sln`. The .NET 10 SDK creates `StoragePilot.slnx` by default, and every build command and `ForbiddenApiTests` (§22.4) expect `StoragePilot.sln`.
   Replace each `.csproj` with the §3 content (the Core project **without** the `rules.json` item; see §3.3). Delete the template files `Class1.cs`, `UnitTest1.cs`, `MainWindow.xaml` and `MainWindow.xaml.cs`. Keep the template `AssemblyInfo.cs` in the App project.
3. Add `Logging/AppPaths.cs` (§20.1: the properties and `EnsureUserFolders` only; `DeleteOwnFile` and `CleanOldWorkFiles` come in Phase 8) and `Logging/AppLogging.cs` (§20.2, all three methods).
4. Add the app files:
   - `app.manifest`, exactly as §3.6.
   - `Program.cs`: the §18.2 code **without** the three parts marked "added in Phase 8" or "added in Phase 9".
   - `App.xaml` exactly as the §18.2 XML block (no `StartupUri`, an empty `ResourceDictionary`), and `App.xaml.cs`. In Phase 0, `OnStartup` does only this: (a) step 1 of §18.2, where the friendly error is `MessageBox.Show("Storage Pilot hit an unexpected problem. Details are in the log file.", "Storage Pilot")`; (b) unless `SystemParameters.HighContrast` is true, set `ThemeMode = ThemeMode.System`; (c) `new MainWindow().Show()`. `OnExit` calls `Log.CloseAndFlush()`. Steps 2–5 of §18.2 come in Phases 5 and 6.
   - `Views/MainWindow.xaml` and `.xaml.cs` in namespace `StoragePilot.App.Views`: `Title="Storage Pilot"`, `MinWidth="1100"`, `MinHeight="700"`, and an empty `Grid`.
5. Add the test infrastructure and `SizeFormatter`:
   - `tests/StoragePilot.Core.Tests/Infrastructure/TestSandbox.cs`: §22.2 **without** `AssertInside` and `CreateHardLink` (Phase 1 adds them, once `PathUtil` and `NativeMethods` exist).
   - `tests/StoragePilot.Core.Tests/Architecture/ForbiddenApiTests.cs`: §22.4.
   - `src/StoragePilot.Core/Formatting/SizeFormatter.cs`: §18.9.
   - `tests/StoragePilot.Core.Tests/Formatting/SizeFormatterTests.cs`: `SizeFormatter_Formats` with every case listed in §22.3.

**Acceptance:** build has 0 warnings; tests pass; the app starts and shows an empty window that follows the Windows light/dark setting; `app-*.log` is written.
**DO NOT:** add packages beyond §1.2, or create any code for later phases.

### Phase 1: Model, paths and native layer
**Read:** §6, §7, §14.2, §22.2, and the Paths and Native rows of §22.3.
**Tasks:**
1. `PathUtil` (§14.2) and its tests (the `PathUtil_*` tests in §22.3). Then add `TestSandbox.AssertInside` (§22.2). `PathUtil` comes first because `ScanResult` and `DirectoryEnumerator` use it.
2. All model types in §6 (`ScanResult` methods fully implemented).
3. `Win32Constants`, `NativeMethods`, `RawEntry`. Then add `TestSandbox.CreateHardLink` (§22.2).
4. `DirectoryEnumerator` (including `ReadReparseTag`) and its tests (the `DirectoryEnumerator_*` tests in §22.3).
5. `PrivilegeHelper`, with the test `PrivilegeHelper_ReturnsFalseWhenNotElevated`. If `System.Environment.IsPrivilegedProcess` is true, the test only checks that the call does not throw. Otherwise it also asserts `false`. Pass `Serilog.Core.Logger.None` as the logger.

**Acceptance:** native tests pass; enumerator sizes equal `FileInfo.Length`; long paths and Unicode names work.
**DO NOT:** use `FindFirstFile` or `Directory.Enumerate*` in the enumerator.

### Phase 2: Scanner and classification
**Read:** §8, §9 (except §9.4), the `UserProfileInfo` record in §10.1, §10.5, §22.2, and the Scanning row of §22.3.
**Tasks:**
1. `IKnownPaths`, `UserFolders`, `UserProfileInfo`, `SystemKnownPaths` (needed by classification), and `SandboxKnownPaths` (tests).
2. `ScanOptions`, `ScanProgress`, `ScanCounters`, `TraversalPolicy` and their tests.
3. `Scanner` enumeration (§8.3).
4. `TreeSorter`, `HardLinkResolver`, `Aggregator`, `ExtensionStatsBuilder`.
5. `ClassificationRules`, `Classifier`.
6. A skipped manual test `Manual_ScanSystemDrive_LogsStats` (`[Fact(Skip = "manual")]`) that scans the real system drive **read-only** and prints stats, for developers to un-skip locally.

**Acceptance:** scanning tests pass; the manual scan of a real C: completes without exceptions; elevated, the scanned total is within 10% of used space.
**DO NOT:** call `progress.Report` per entry, or traverse reparse points.

### Phase 3: Environment detection
**Read:** §10.
**Tasks:** `EnvironmentInfo` and related records, `EnvironmentDetector`, `InteractiveUserResolver`, `ProfileEnumerator`, `OneDriveLocator`. A test `EnvironmentDetector_DoesNotThrow` runs against the real machine (read-only).
**Acceptance:** the detection summary is logged at Information level; every check is individually guarded.
**DO NOT:** write to the registry, or read `UserEmail`.

### Phase 4: Treemap core
**Read:** §9.4, §17.1–§17.6, §17.8.
**Tasks:** `RectD`, `Squarifier`, `CushionSurface`, `TreemapOptions`, `CushionRenderer`, `ColorPalette`, color providers, `TreemapCell`, `TreemapResult`, `TreemapLayoutEngine`, and all tests (including the BMP visual-inspection test).
**Acceptance:** tests pass; a human looks at the BMP and confirms cushions are lit from the top-left and folders are visible.
**DO NOT:** look at WinDirStat source code.

### Phase 5: App shell, Home, Scan, Explore
**Read:** §16.6, §17.7, §18 (except Plan, Confirm, Progress and Results pages), §20.1, and the "Phase 5 scope" table below. The Core types you bind to already exist (Phases 1–4); read their source files instead of the spec sections.
**Tasks:**
1. DI (§18.3, registering only what exists so far), `AppState`, `NavigationService`, `DialogService`, `MainWindow` navigation and banners. Complete `App.OnStartup` steps 2–5 of §18.2, except loading the rule catalog (Phase 6).
2. `ThemeService`, `Theme.xaml`, `Styles.xaml`, `Icons.xaml`, merged into the `ResourceDictionary` in `App.xaml` (§18.2).
3. Home page with `DriveUsageBar` and the environment card. Restart-as-admin button wired to `ElevationService` (§16.6).
4. Scan page.
5. `TreemapView` control.
6. Explore page: tree grid, file types, treemap, selection sync, breadcrumbs, zoom, search, and a context menu with **only** Open in File Explorer, Copy path, and Properties.
7. `SettingsService`, `UserSettings` (theme, window placement, exclusions UI), Settings page.

8. `TextShortener` (§18.9) and its test.

**Phase 5 scope.** Several §18 pages and members depend on later phases. In Phase 5, build them exactly like this, and leave clearly named gaps for later:

| Item | In Phase 5 | Completed in |
|---|---|---|
| Core `.csproj` | Add `<InternalsVisibleTo Include="StoragePilot" />` (§3.3). The only `.csproj` change allowed in Phase 5. | — |
| `NativeMethods` | Add `ILCreateFromPathW`, `ILFree`, `SHOpenFolderAndSelectItems` (§7.2). | — |
| `AppState` | `Environment`, `Volume`, `Scan`, `IsCleanupRunning` only. | `Findings` Phase 6, `LastCleanup` Phase 7 |
| `UserSettings` | Everything except `PersonalFilesMode`. Settings page: theme and exclusions only. | `PersonalFilesMode`, min-age and large-file controls Phase 6 |
| Navigation | Home, Explore and Settings work. **Clean up** and **History** are visible but disabled, tooltip "Available in a later build". | Clean up Phase 6, History Phase 9 |
| Scan page | After the scan: set `AppState.Scan` and `AppState.Volume`, then navigate to **Explore**. No rule evaluation. | Evaluation and Plan Phase 6 |
| Home health | Thresholds 15% (low) and 5% (critical), the `PolicySettings` defaults, as constants. `CanRestartElevated` = not elevated. | Policy values Phase 9 |
| Banners | Over-the-shoulder, stale scan, FSLogix, virtual desktop. | Report-only Phase 9 |
| Explore | Tree, file types, treemap, selection sync, breadcrumbs, zoom, search, color mode, free/unknown toggles. Context menu: **only** Open in File Explorer, Copy path, Properties. `RuleBadge` stays null. | Badges and "Why is this here?" Phase 6; Move to Recycle Bin and Exclude Phase 7 |
| Converters | `SizeToTextConverter`, `CategoryToBrushConverter`, `DepthToIndentConverter`, `InverseBooleanConverter`. | `SafetyToText/BrushConverter` Phase 6 |
| `MainWindow.Closing` prompt | Not needed yet. | Phase 7 |

**Acceptance (manual):** scan a real C:, then Explore. Selection syncs both ways, double-click zooms, a resize re-renders in under 500 ms, the UI never freezes, and dark and high-contrast modes are readable.
**DO NOT:** use `TreeView`, or touch `WriteableBitmap` off the UI thread.

### Phase 6: Rules and the reclaim plan (read-only)
**Read:** §11, §12, §13, §15.3 (`RecycleBin` constructor and `Query` only), §15.6.3 (the `IConfigMgrCacheClient` interface, `ConfigMgrCacheElement` and the `GetElements` code only), §15.6.9 (`IProfileRemover`, `RemovableProfile` and `GetCandidates` only), §18.4–§18.6 (Plan, FindingDetailsPanel, Explore badges), §18.6.1, §19.2 (the `PolicySettings` record only), the Rules row of §22.3, and the "Phase 6 scope" table below.
**Tasks:**
1. `RuleEnums.cs`, `RuleDefinition.cs` (§12.2), `StoragePilotJsonContext` with only the Phase 6 line (§12.2), `RuleCatalog`, `RuleCatalogException` (§12.3), and `Policy/PolicySettings.cs` (the record from §19.2 only).
2. `PathTokenResolver` and `TargetExpander` (§11) with `PathTokenResolver_Resolves*` tests.
3. `Rules/rules.json` copied **exactly** from §13.2 (the orchestrator may extract it with a script beforehand; then **do not edit it**, only verify it), its `EmbeddedResource` item in the Core `.csproj` (§3.3), `RuleCatalogValidator` (checks 1–8), `RuleCatalogLoader`, and the tests `RuleCatalog_EmbeddedCatalogIsValid`, `Validator_RejectsReviewDefaultSelected`, `Validator_RejectsUnknownToken`, `Validator_RejectsEarlyWildcard`.
4. `FileFilter` (§12.5) and `RuleOverrides` (§18.6.1) with their §22.3 tests.
5. `ISystemProbe`, `SystemProbe`, `PreconditionChecker` (§12.6); `IConfigMgrCacheClient`, `ConfigMgrCacheClient`; `IProfileRemover`, `ProfileRemover`; `RecycleBin` (constructor and `Query`).
6. `RuleEvaluator`, `EvaluationOptions` and the special estimators (§12.8, §13.4) with the `RuleEvaluator_*` tests.
7. App wiring: load the catalog in `App.OnStartup` (§18.2 step 3; a `RuleCatalogException` shows a fatal dialog and exits with code 1), the DI registrations that now exist, `AppState.Findings`, `UserSettings.PersonalFilesMode`, the Scan page evaluates and then navigates to Plan (§18.6), **Clean up** navigation enabled (it starts a scan when there is none), and the Settings controls for minimum ages, large-file threshold and personal-files mode.
8. Plan page: `PlanViewModel`, `PlanSectionViewModel`, `FindingViewModel`, `FindingItemViewModel`, `PlanView`, `FindingDetailsPanel`, `SafetyToTextConverter`, `SafetyToBrushConverter`.
9. Explore: `FindingRootIndex` badges and the **Why is this here?** context-menu item (opens Plan with that finding's details).

**Phase 6 scope.** This phase is **read-only**: nothing may delete, move, recycle or change anything on the machine.

| Item | In Phase 6 | Completed in |
|---|---|---|
| `RuleCatalogValidator` | Checks 1–8. | Check 9 (deny list) and `Validator_RejectsDeniedRoot` in Phase 7 |
| `StoragePilotJsonContext` | `RuleCatalogDocument` only. | Phases 7–9 add their lines |
| `PolicySettings` | The record only, with its defaults. DI registers `new PolicySettings()`. | `IPolicySource`, `RegistryPolicySource`, `PolicyReader` in Phase 9 |
| `ConfigMgrCacheClient` | `IsAvailable` and `GetElements`. `DeleteElement` throws `NotSupportedException("Arrives in Phase 8.")`. | Phase 8 |
| `ProfileRemover` | `GetCandidates` (read-only WMI query). `Remove` throws `NotSupportedException("Arrives in Phase 8.")`. Protected profiles come from `PolicySettings.ProtectedProfiles` (empty for now). | Phase 8 |
| `RecycleBin` | Constructor and `Query`. | `MoveToRecycleBin` and `Empty` in Phase 7 |
| Plan page | Everything in §18.6 for Plan and the details panel, except: **Clean selected** is visible but disabled, tooltip "Available in the next build". | Phase 7 |
| Explore context menu | Adds **Why is this here?** | Move to Recycle Bin and Exclude in Phase 7 |
| Tests | Use fakes (`Infrastructure/Fakes.cs`) for `ISystemProbe`, `IConfigMgrCacheClient` and `IProfileRemover`. No test may need ConfigMgr, admin rights or real system folders (§0.3). | — |

**Acceptance:** catalog and rules tests pass; on a dev machine the plan lists sensible findings whose sizes match Explore for the same folders (human check).
**DO NOT:** edit the catalog text or paths, or add any code that deletes, moves or recycles.

### Phase 7: Safety guard and user-scope cleanup
**Read:** §12.4 (check 9), §14, §15 (except §15.6.3–§15.6.7 and §15.6.9), §18.3 (`CleanupSessionFactory`), §18.5, §18.6 (Plan `CleanCommand`, Confirm, Progress, Results, the Explore context menu), §20.3, §22.2, §22.5 (`Seed-TestData.ps1` only), the Safety and Cleanup rows of §22.3, and the "Phase 7 scope" table below. The Phase 1–6 types you call already exist; read their source files.
**Tasks:**
1. **Write all §14.5 guard tests and the Safety-row tests of §22.3 first** (they fail to compile or fail until the code exists; that is expected), then implement `DenyList`, `SafetyVerdict`, `DeleteIntent` and `PathSafetyGuard` until they pass. Then add `RuleCatalogValidator` check 9 (§12.4) and `Validator_RejectsDeniedRoot`. Guard tests that use literal `C:\…` paths use `FakeKnownPaths` (no file is created or deleted; step 13 only reads attributes).
2. `FileDeleter`, `DeleteOutcome`, `RecycleBin` (`MoveToRecycleBin`, `Empty`, dry run), `SafeTreeWalker`.
3. `ICleanupExecutor`, `CleanupExecutionContext`, `ExecutorRegistry`, and the executors `DeleteMatchingFiles`, `DeleteItems`, `RecycleItems`, `EmptyRecycleBin`, `OneDriveFreeUpSpace`, with the Phase 7 tests of the Cleanup row: `DeleteMatchingFiles_*` and `DeleteItems_*`.
4. `CleanupPlanBuilder`, `CleanupMutex`, `PendingMachineActionHost`, `IMachineActionHost`, `CleanupRunner`, with `CleanupRunner_RunsUserBeforeMachine`, `CleanupRunner_RejectsActionTypeMismatch` and `CleanupRunner_SecondSessionGetsNotRun`.
5. `AuditLog`, `AuditRecord`, `SessionSummaryRecord`, the three Phase 7 lines of `StoragePilotJsonContext` (§12.2), and the tests `AuditLog_WritesOneLinePerRecord` and `AuditLog_ReadSessionsSkipsMalformedLines`.
6. App: `CleanupSessionFactory`, DI registrations (the five executors as `ICleanupExecutor`, `ExecutorRegistry`, `AuditLog`, `CleanupSessionFactory`), `AppState.PendingPlan` / `CleanupStop` / `LastCleanup`, `ShellService.MainWindowHandle`, `DialogService.ShowConfirmCleanup`, **Clean selected** enabled, `ConfirmDialog` + `ConfirmViewModel`, Progress page, Results page, and `MainViewModel.CanClose()` used by `MainWindow.OnClosing` (§18.6).
7. Explore context menu: **Move to Recycle Bin…** and **Exclude from cleanup** (§18.6).
8. `tests/manual/Seed-TestData.ps1` (§22.5). Write it; **never run it** on the development machine (it refuses unless `SP_TEST_VM=1`).

**Phase 7 scope.**
| Item | In Phase 7 | Completed in |
|---|---|---|
| Machine actions | Every machine action goes to `PendingMachineActionHost` and ends `NotRun` / "Needs administrator.", even when elevated. No machine executor exists. | Phase 8 |
| Executors | `DeleteMatchingFiles`, `DeleteItems`, `RecycleItems`, `EmptyRecycleBin`, `OneDriveFreeUpSpace` only. | The rest in Phase 8 |
| Cleanup-row tests | `DeleteMatchingFiles_*`, `DeleteItems_*`, `CleanupRunner_*`. | `WindowsUpdateCache_*`, `DiskCleanupHandler_*`, `ConfigMgrCache_*`, `RemoveProfiles_*`, `ProfileRemover_*`, `SystemToolRunner_*` in Phase 8 |
| `AuditLog` | User folder only (`machineAuditFolder: null`). | Machine audit in Phase 8 |
| Results page | Before/after bars, headline, result rows, **Empty Recycle Bin**, **Scan again**. IT handoff card: visible by the §18.6 rule, showing "Some items need an administrator. Contact {policy.HelpdeskName}." and `OpenHelpdeskCommand` (hidden while `HelpdeskUrl` is null). | **Copy summary** (`TicketSummaryWriter`) and **Export report** in Phase 9 (hidden until then) |
| History | Navigation item stays disabled. | Phase 9 |
| `OneDriveFreeUpSpaceExecutor` | Built as §15.6.8. No automated test (it needs a real OneDrive). | Checked on a VM in Phase 10 |

**Test rules for this phase (in addition to §0.3):**
- Every executor and runner test uses `TestSandbox` + `SandboxKnownPaths`, and asserts with `TestSandbox.AssertInside` that every deleted path was inside the sandbox.
- **No test constructs `RecycleBin` with `dryRun: false`** (§15.3). Recycle and empty tests use `dryRun: true`.
- Every `CleanupRunner` test passes its own `mutexName`, for example `@"Local\SP.Test." + Guid.NewGuid().ToString("N")`, so tests running in parallel never share the semaphore. `CleanupRunner_SecondSessionGetsNotRun` holds a `CleanupMutex` with that same name while it runs the session.
- Use `PreconditionChecker(new FakeSystemProbe())` and an `EnvironmentInfo` whose single profile points into the sandbox.

**Acceptance:** all safety and cleanup tests pass; journey J1 on VM 1 with seeded data shows that nothing outside the selected findings was deleted (diff `before.csv` against an after snapshot). The VM run is a **human** step; an agent finishes when the build and tests are green.
**DO NOT:** test cleanup on your own development profile. Use the VM. **DO NOT** run `Seed-TestData.ps1` or the app's **Clean selected** on the development machine.

### Phase 8: Elevation and machine cleanup
**Read:** §15.2 (the Phase 8 notes: step 6, audit, `InProcessMachineActionHost`), §15.6.3–§15.6.7, §15.6.9, §16, §18.2 (the two "added in Phase 8" parts), §18.3 (`CleanupSessionFactory`, Phase 8 notes), §20.1, §20.3, the Cleanup row of §22.3, and the "Phase 8 scope" table below. The Phase 1–7 types you call already exist; read their source files.
**Tasks:**
1. `ISystemToolRunner`, `ToolResult`, `SystemToolRunner`; `ServiceState`, `IServiceControl`, `ServiceControl` (`System.ServiceProcess.ServiceController`, `WaitForStatus` with the timeout); `IRegistryWriter`, `RegistryWriter`; `ConfigMgrCacheClient.DeleteElement`; `ProfileRemover.Remove`. Tests: `SystemToolRunner_RejectsNonSystemExecutable`, `ProfileRemover_RejectsMalformedSid`.
2. The six machine executors (§15.6.3–§15.6.7, §15.6.9) with `WindowsUpdateCache_RestartsServicesWhenDeletionThrows`, `DiskCleanupHandler_ClearsFlagsWhenToolThrows`, `ConfigMgrCache_DeletesOnlyUnreferencedOldElements`, `RemoveProfiles_SkipsNoLongerEligible`. Add fakes for `IServiceControl`, `ISystemToolRunner` and `IRegistryWriter` to `Infrastructure/Fakes.cs`.
3. `CleanupRunner` Phase 8 changes (§15.2: elevated branch, `WriteAudit`), `InProcessMachineActionHost`, and delete `PendingMachineActionHost.cs` (update every reference).
4. `AppPaths.DeleteOwnFile` and `AppPaths.CleanOldWorkFiles` (§20.1), with `AppPaths_DeleteOwnFileRefusesOutsideWork` (a path outside `Work`/`UserLogs` throws `InvalidOperationException`; the test never creates or deletes a real file outside a `TestSandbox`).
5. `WorkerProtocol` (with `WorkerMessage`, `WorkerMessageType`), the Phase 8 line of `StoragePilotJsonContext` (§12.2), and the tests `WorkerProtocol_RoundTripsOneLinePerMessage`, `WorkerProtocol_RejectsPlanWithWrongName`, `WorkerProtocol_RejectsPlanOutsideWorkFolder`, `WorkerProtocol_RejectsOldPlan`, `WorkerProtocol_RejectsMismatchedProgressPath`, `WorkerProtocol_AcceptsFreshPlan` (sandbox `usersRoot`, fixed `nowUtc`).
6. `WorkerHost` (§16.5) and `WorkerClient` (§16.4, UAC declined ⇒ `NotRun` "Administrator approval wasn't given."), with `WorkerClient_ReadsOnlyCompleteLines` (uses `ReadNewLines` on a sandbox file).
7. App: the Phase 8 parts of `Program.Main` (§18.2), `CleanupSessionFactory` host choice and the Phase 8 DI additions (§18.3).

**Phase 8 scope.**
| Item | In Phase 8 | Completed in |
|---|---|---|
| Policy | `new PolicySettings()` everywhere, including the worker (§16.5 step 6). | `PolicyReader` in Phase 9 |
| Tests | Fakes only. **No test** starts a process (other than the argument check in `SystemToolRunner_RejectsNonSystemExecutable`, which throws before starting), writes the registry, stops or starts a service, deletes through WMI, or needs admin rights. The real `ServiceControl`, `RegistryWriter`, `SystemToolRunner.RunAsync`, `ProfileRemover.Remove`, `ConfigMgrCacheClient.DeleteElement`, `WorkerHost.Run` and `WorkerClient.RunAsync` are never called by tests. | — |
| Manual checks | Every VM acceptance check below is a **human** step. An agent finishes when the build and tests are green. | Human, on VMs |

**Acceptance:** fake-based tests pass; on the VMs: the WU cache is cleaned and services return to their original state; the ConfigMgr cache is cleaned through the API and the client still installs a deployment afterward; `StateFlags7391` values are gone after a run; a tampered or old plan is rejected by the worker; declining UAC gives "Not run".
**DO NOT:** delete `ccmcache` folders directly, stop other services, or add `/ResetBase`. **DO NOT** run the app elevated, click **Restart as administrator**, accept a UAC prompt, or run `--elevated-worker` on the development machine.

### Phase 9: Policy, reports, history and CLI
**Read:** §15.6.3 (step 2), §15.6.9 (the executor paragraph), §18.2 (the "added in Phase 9" part), §18.5, §18.6 (Home, Results, History), §19, §20.3, §21, and the "Phase 9 scope" table below. The Phase 1–8 types you call already exist; read their source files.
**Tasks:**
1. `IPolicySource`, `RegistryPolicySource`, `PolicyReader` (§19.2), and a dictionary-backed `FakePolicySource` in `Infrastructure/Fakes.cs`. Tests: `PolicyReader_DefaultsWhenEmpty`, `PolicyReader_ReadsEveryValue`, `PolicyReader_OutOfRangeUsesDefault`, `PolicyReader_WrongTypeUsesDefault`, `PolicyReader_IgnoresNonHttpsHelpdeskUrl`, `PolicyReader_CriticalNotBelowLowUsesDefaults`, `PolicyReader_ExpandsAndNormalizesExcludedPaths`, `PolicyReader_IsManagedWhenAnyValuePresent`.
2. Raise-only ages and SID entries: `ConfigMgrCacheExecutor` and `RuleEvaluator`'s ConfigMgr estimate use `Math.Max` (§15.6.3); `RuleEvaluator` and `RemoveUserProfilesExecutor` accept SID entries in `ProtectedProfiles` (§19.2). Tests: `ConfigMgrCache_PolicyCannotLowerCatalogAge`, `RemoveProfiles_ProtectedBySid`.
3. `CleanupRunner` step 2: a machine action in a non-elevated session with `DisableElevation` ⇒ `NotRun` "Turned off by your organization." Test: `CleanupRunner_DisableElevationBlocksMachineActions` (its own `mutexName`).
4. `ReportModel` (with the `Report*` records), `ReportBuilder`, `JsonReportWriter`, `HtmlReportWriter`, `TicketSummaryWriter` (§21), and the Phase 9 line of `StoragePilotJsonContext` (§12.2). Tests: `ReportBuilder_TopFoldersAreDepthOneToThree`, `ReportBuilder_CategoriesIncludeUnknownSpace`, `ReportBuilder_SkipsDisabledByPolicy`, `JsonReportWriter_ProducesValidJson`, `HtmlReportWriter_EncodesTextAndHasNoScript`, `TicketSummaryWriter_AtMost25Lines`. Build scan trees by hand from the model types, as the Treemap tests do.
5. App policy wiring (the §19.2 table): DI, `BannerKind.ReportOnly`, `PlanViewModel.IsCleaningAllowed`, `HomeViewModel.ComputeHealth(volume, policy)` and `CanRestartElevated`, `ElevationService`, `ScanViewModel` exclusions, and the worker's `PolicyReader` call (§16.5 step 6).
6. Results page: helpdesk phone in the handoff text, **Copy summary**, **Export report** (`DialogService.AskSavePath`), and `AppState.ReportFindings` (set by Progress before it drops `Findings`, §18.6).
7. History page (§18.6) and the **History** navigation item enabled.
8. CLI: `CliArguments`, `CliRunner` (§21.3) and the Phase 9 branch of `Program.Main` (§18.2). The CLI builds `RuleEvaluator` with `new RecycleBin(dryRun: true, log)` (it only calls `Query`). `CliArguments` lives in the App project (§2) and the test project references only Core, so there are **no** automated `CliArguments` tests. The orchestrator checks the CLI by running the built exe (acceptance below).

**Phase 9 scope.**
| Item | In Phase 9 | Note |
|---|---|---|
| Tests | No test writes the registry or reads the real policy key (use `FakePolicySource`). No test runs a full scan of the real drive. | The CLI is checked by running the exe (read-only scan). |
| About page | Not built. | The CLI's "no console output" note goes in the deployment notes in Phase 10. |
| Report-only on a VM | A human step. | Can be checked in the Windows container by setting the policy value inside it. |
**Acceptance:** policy and report tests pass; the CLI produces valid JSON, and exit code 4 below the threshold; report-only verified on a VM by setting the registry value.
**DO NOT:** write to the registry (`HKLM\SOFTWARE\Policies\StoragePilot` included) or change any policy on the development machine. An agent finishes when the build and tests are green; the orchestrator runs the CLI and the report-only check.

### Phase 10: Hardening and release
**Read:** §9.4, §18.4.1, §18.6 (Explore "Legend", Settings "Settings cards"), §18.7, §18.8, §19.1, §20.1, §21.3, §22.5, §22.6, §24, §25.

**Done by the orchestrator before the lanes start (in the spec commit):** `src/StoragePilot.App/THIRD-PARTY-NOTICES.txt` (§25.4) and the two Phase 10 `ItemGroup`s in `StoragePilot.App.csproj` (§3.4). Lanes do not edit any `.csproj`.

**Lane P10a (code, main folder). Tasks in order:**
1. Settings page: `DialogService.AskFolder` (§18.4.1) and the Settings cards (§18.6 "Settings cards"). Files: `Services/DialogService.cs`, `ViewModels/SettingsViewModel.cs`, `Views/SettingsView.xaml`.
2. Treemap legend (§18.6 "Legend"). Files: `ViewModels/ExploreViewModel.cs`, `Views/ExploreView.xaml(.cs)`.
3. Accessibility pass (§18.8 "Phase 10 pass"). Files: the view models and views that table names.
4. Performance log lines (§22.6). Files: `ViewModels/ScanViewModel.cs`, `Controls/TreemapView.xaml.cs`, `Views/MainWindow.xaml.cs`.

**Lane P10b (documents and scripts, worktree). Tasks in order:**
5. `tests/manual/MANUAL_TEST_SCRIPT.md` (§22.5 "Layout").
6. `deploy/Install-StoragePilot.ps1`, `deploy/Uninstall-StoragePilot.ps1` and `docs/DEPLOYMENT.md` (§25.3). Check both scripts parse: `[System.Management.Automation.Language.Parser]::ParseFile(path, [ref]$null, [ref]$errors)` with no errors. **DO NOT** run them: they need administrator rights and change Program Files.

**Orchestrator, after the lanes:**
7. Publish x64 and ARM64 (§25.1) with `-p:Version=1.0.0 -p:SourceRevisionId=<short git sha>`. Check that the x64 exe's `--version --report <temp folder>` writes `1.0.0+<sha>`.
8. Run both deploy scripts in a throwaway Windows container as `ContainerAdministrator`: install, check the exe and the shortcut exist, uninstall, check both are gone and a seeded `%ProgramData%\StoragePilot\Audit` file is untouched.
9. Performance numbers on the development PC (a non-elevated, read-only scan; no cleaning), recorded in `MANUAL_TEST_SCRIPT.md` "Performance".
10. Network (AC-14) on the development PC with the Debug build: a full session with no cleaning (scan, Explore, Plan details, Export report). Pass = no TCP connection owned by the process at any sample (`Get-NetTCPConnection -OwningProcess`, every 250 ms) and no `System.Net.Http.dll` or `System.Net.Sockets.dll` among its loaded modules.
11. A UI Automation walk of the new Settings cards and the legend on the Debug build.

**Lane P10c (fixes found by the orchestrator's check, approved by the human; code, main folder). Tasks in order:**
12. The Plan keeps the user's choices between visits (§18.6 Plan "Keeping the user's choices"). File: `ViewModels/PlanViewModel.cs`.
13. **Export report** on the Plan page and `ReportExporter` (§18.6 Plan "Export report"). Files: `Services/ReportExporter.cs` (new), `Composition/ServiceRegistration.cs` (register it), `ViewModels/PlanViewModel.cs`, `ViewModels/ResultsViewModel.cs`, `Views/PlanView.xaml`.
14. Results headline, footnote and skip reasons in words (§18.6 Results "Headline and footnote", "Skip reasons in words"). Files: `ViewModels/ResultsViewModel.cs`, `ViewModels/ActionRowViewModel.cs`, `Views/ResultsView.xaml`.
15. The legend closes on a click on its button (§18.6 Explore "Closing by a click on the button"). File: `Views/ExploreView.xaml`.

**Lane P10d (memory, NFR-02; approved by the human after the orchestrator measured 624–627 MB; code, main folder). One task:**
16. `NamePool` and its wiring (§8.3 "Scanning/NamePool.cs", the §7.4 `Enumerate` and `ParseBuffer` changes, and the §8.3 scanner changes: one pool per scan, passed to every worker, `ProcessDirectory` and `Enumerate`). Files: `src/StoragePilot.Core/Scanning/NamePool.cs` (new), `src/StoragePilot.Core/Native/DirectoryEnumerator.cs`, `src/StoragePilot.Core/Scanning/Scanner.cs`, and `tests/StoragePilot.Core.Tests/Scanning/NamePoolTests.cs` (new) with exactly these tests:
    - `NamePool_EqualNamesShareOneInstance`: two `Get` calls with equal spans from different `char[]` buffers return the same reference (`Assert.Same`) and the right text.
    - `NamePool_IsOrdinal`: `Get("Setup.exe")` and `Get("setup.exe")` return different instances with their exact text.
    - `NamePool_ParallelGetsShareOneInstance`: `Parallel.For(0, 10_000, …)` calling `Get` with `"index.js"` (a new `char[]` each time) on many threads; every result is the same reference.
    - `Scanner_SharesEqualFileNames`: in a `TestSandbox`, create `a\LICENSE` and `b\LICENSE`, scan the sandbox root, and assert the two `FileRecord.Name` values are the same reference (`Assert.Same`). The existing scanner tests must pass unchanged.

**Human checks (the procedures are in `MANUAL_TEST_SCRIPT.md`):** every AC on the VMs in the §22.5 matrix; DA-1 to DA-4 (high contrast and text size are system settings, so agents never change them); the carried-over checks below; code signing with the organization's certificate (§25.2, FUNCTIONAL_SPEC §19 question 2).

**Carried over from earlier phases (human checks, each must pass here):**
- Phase 2: the elevated scan of a real C: is within 10% of used space.
- Phase 8: declining the UAC prompt gives "Not run" with "Administrator approval wasn't given." (the worker path was approved, not declined, on the real PC).
- Phase 8: on VM 2, the ConfigMgr cache is cleaned through the client API and the client still installs a deployment afterward.
- FUNCTIONAL_SPEC SCR-07: the category legend for the treemap ("A legend popup lists the category colors") is not built yet.
**Acceptance:** every FUNCTIONAL_SPEC §18 acceptance criterion passes and is recorded.

---

## 24. Common mistakes and how to avoid them

| # | Mistake | What goes wrong | Do this instead |
|---|---|---|---|
| 1 | `var f = files[i]; f.Flags \|= X;` | Modifies a copy of the struct; nothing changes | `files[i].Flags \|= X;` |
| 2 | `Path.Combine(root, "\\Windows")` | Second rooted argument discards the first | `Path.Join`, and never start segments with `\` |
| 3 | `path.StartsWith(root)` for containment | `C:\Windows` "contains" `C:\WindowsApps` | `PathUtil.IsSameOrUnder` |
| 4 | `path.ToLower() == other.ToLower()` | Culture bugs (Turkish I) | `PathUtil.PathEquals` (OrdinalIgnoreCase) |
| 5 | Using `RecurseSubdirectories = true` | May walk into links; no control | Explicit stack + `TraversalPolicy` |
| 6 | Opening files to get their size | Downloads OneDrive files, slow, triggers antivirus | Directory info from `DirectoryEnumerator` |
| 7 | Counting `Logical` size as disk usage | Online-only files look huge | Use `Allocated` ("size on disk") |
| 8 | Counting hard links every time | WinSxS looks 3× too big | `HardLinkResolver` + `AttributedAllocated` |
| 9 | Reading `DriveInfo.AvailableFreeSpace` | Quota-limited value | `DriveInfo.TotalFreeSpace` |
| 10 | `Environment.GetFolderPath(LocalApplicationData)` for rule targets | Wrong profile under over-the-shoulder elevation | `IKnownPaths.GetUserFolders(profile)` |
| 11 | Checking "is admin" with group membership | True even when not elevated under UAC | `WindowsPrincipal.IsInRole(Administrator)` on the current token |
| 12 | `Process.Start` with `Verb = "runas"` and `UseShellExecute = false` | Exception | `UseShellExecute = true` |
| 13 | Building `Arguments` strings by concatenation | Quoting bugs, injection | `ProcessStartInfo.ArgumentList` |
| 14 | Parsing `dism` / `cleanmgr` output | Breaks on non-English Windows | Exit codes + free-space delta |
| 15 | Treating `E_UNEXPECTED` from `SHEmptyRecycleBinW` as failure | False error when the bin is already empty | Treat as success |
| 16 | Missing `"\0"` at the end of `pFrom` | `SHFileOperationW` reads garbage, may delete wrong items | `pFrom = path + "\0"` |
| 17 | Calling `SHFileOperationW` from an MTA thread pool thread | Random failures | Dedicated STA thread |
| 18 | Forgetting `\\?\` for `CreateFileW` | Fails on paths > 260 chars | `PathUtil.ToLongPathForm` |
| 19 | Not disposing `SafeFileHandle` / `Process` objects | Handle leaks over long scans | `using` everywhere |
| 20 | `AdjustTokenPrivileges` returning true assumed to mean success | Privilege silently not granted | Also check `ERROR_NOT_ALL_ASSIGNED` |
| 21 | Updating `ObservableCollection` from `Task.Run` | Cross-thread exception | Return data, then update on the UI thread |
| 22 | `async void` command handlers | Unobserved crashes | `[RelayCommand] async Task` with try/catch |
| 23 | Using `ActualWidth` as bitmap pixel width | Blurry treemap on high-DPI | Multiply by `DpiScaleX` |
| 24 | Creating `WriteableBitmap` in `Task.Run` | Cross-thread exception | Render to `int[]` off-thread; create bitmap on the UI thread |
| 25 | Re-rendering the treemap on every selection | Slow, flicker | Move the overlay rectangle only |
| 26 | WPF `TreeView` for the folder tree | Freezes with large folders | Flattened `ListView` (§18.6) |
| 27 | Setting `SupportedOSPlatformVersion` to 10.0.22000 | `NETSDK1135` build error | Runtime OS check in `Program.Main` |
| 28 | Naming a folder/namespace `Environment` | `Environment.ProcessorCount` stops compiling | Folder is `Platform` |
| 29 | Setting `ThemeMode` in high contrast | Known Fluent crash / unreadable UI | Skip `ThemeMode` when `SystemParameters.HighContrast` |
| 30 | `Directory.Delete(path, true)` in product code | Bypasses the guard; may hit links | `FileDeleter` per file + empty-folder removal |
| 31 | Deleting `ccmcache` subfolders directly | Corrupts ConfigMgr client cache tracking | `IConfigMgrCacheClient.DeleteElement` |
| 32 | Leaving `StateFlags7391` set after a crash | Future `cleanmgr /sagerun:7391` runs unexpectedly | Clear in `finally`, and clear all at the start |
| 33 | Leaving `wuauserv` stopped after an exception | Windows Update broken until reboot | Restart in `finally` |
| 34 | Using `DateTime.Now` for age checks | DST bugs | `DateTime.UtcNow` / FILETIME UTC |
| 35 | Using `Regex` for wildcards | Over-matching, escaping bugs | `FileSystemName.MatchesSimpleExpression` |
| 36 | Swallowing exceptions in `catch { }` | Invisible failures | Log with context, convert to a result |
| 37 | Trusting paths sent to the worker | Elevated deletion of unintended files | Worker recomputes roots and runs the guard |
| 38 | Calling `JsonSerializer.Deserialize<T>(json)` | Reflection path; options mismatch | `StoragePilotJsonContext.Default.X` |

---

## 25. Packaging and release

### 25.1 Publish
```powershell
dotnet publish src/StoragePilot.App/StoragePilot.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true -o artifacts/win-x64
```
```powershell
dotnet publish src/StoragePilot.App/StoragePilot.App.csproj -c Release -r win-arm64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true -o artifacts/win-arm64
```
- **DO NOT** set `PublishTrimmed` or `PublishAot` (WPF does not support them).
- Stamp the version: `-p:Version=1.0.0 -p:SourceRevisionId=<short git sha>`. The About page shows `AssemblyInformationalVersion`.

### 25.2 Code signing
Sign the final single-file exe with the organization's code-signing certificate (SHA-256, RFC 3161 timestamp):
```powershell
signtool sign /fd SHA256 /tr http://timestamp.example.com /td SHA256 /sha1 <thumbprint> artifacts\win-x64\StoragePilot.exe
```
Replace the timestamp URL with your CA's server. Signing is required for WDAC/AppLocker environments and to avoid SmartScreen warnings. It is a release blocker.

### 25.3 Deployment
- **Install location:** `C:\Program Files\Storage Pilot\StoragePilot.exe`, plus a Start menu shortcut "Storage Pilot".
- **Installer (decided in Phase 10):** an Intune Win32 / ConfigMgr / Patch My PC custom app built from two PowerShell scripts. No MSI in v1.
  - `deploy/Install-StoragePilot.ps1`: `#Requires -Version 5.1` and `#Requires -RunAsAdministrator`; parameter `[string]$SourceExe = (Join-Path $PSScriptRoot 'StoragePilot.exe')`. Program Files is `$env:ProgramW6432` when set, else `$env:ProgramFiles` (Intune's agent can run scripts as a 32-bit process, where `$env:ProgramFiles` is the x86 folder). Creates `<Program Files>\Storage Pilot`, copies the exe there as `StoragePilot.exe` (overwrite), and creates `$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Storage Pilot.lnk` with `WScript.Shell` (`TargetPath` = the installed exe, `WorkingDirectory` = its folder, `Description` = "See what fills your C: drive and clean it up safely"). Exit 0 on success; on any error, `Write-Error` the message and exit 1. It writes nothing else.
  - `deploy/Uninstall-StoragePilot.ps1`: the same `#Requires` lines and Program Files rule. Removes **only** `<Program Files>\Storage Pilot\StoragePilot.exe` (first, so an exe in use leaves the install complete), then the shortcut, then that folder **if it is empty**, each with `Remove-Item -LiteralPath` after a `Test-Path -LiteralPath`. A missing item is not an error. If the exe is in use, `Write-Error` "Close Storage Pilot and run the uninstall again." and exit 1. Exit 0 otherwise.
  - **DO NOT** stop or kill a running Storage Pilot, use `-Recurse` on any folder, or touch `%ProgramData%\StoragePilot` or `%LOCALAPPDATA%\StoragePilot` in either script.
  - Detection rule for all three tools: the file `<Program Files>\Storage Pilot\StoragePilot.exe` exists with file version ≥ the packaged version.
- **Deployment notes:** `docs/DEPLOYMENT.md`, for IT. Headings: What gets installed; Requirements (Windows 11 x64 or ARM64, no .NET install, standard users can run it, `asInvoker`); Packaging (Intune Win32 with the Microsoft Win32 Content Prep Tool: install command `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-StoragePilot.ps1`, uninstall command likewise, install behavior System, detection rule; ConfigMgr application with a script installer and the same detection; Patch My PC custom app with the same scripts and `assets/icons/StoragePilot-512.png` as the logo); Uninstall (what is left: the audit folder); Policy (the §19.1 table: value, type, default, effect; note that ADMX templates come in v1.1); Command line (§21.3 arguments and exit codes, that nothing is written to a console, and the example remediation script); Logs and audit records (the `AppPaths` folders from §20.1); Code signing (§25.2, a release blocker; WDAC/AppLocker); Network (none, ever: NFR-06).
- **Icons (§3.9):** a setup exe, if there is one, uses `assets/icons/StoragePilot-Setup.ico`. The Start menu shortcut and the Apps entry use the exe's own icon (WiX: point `ARPPRODUCTICON` at `StoragePilot.exe`). Intune, ConfigMgr Software Center and Patch My PC use `assets/icons/StoragePilot-512.png` as the app logo.
- **Uninstall** removes the exe and shortcut only. It leaves `%ProgramData%\StoragePilot\Audit` for IT records.
- No services, scheduled tasks, drivers or shell extensions are installed in v1.

### 25.4 Third-party notices
Embed `src/StoragePilot.App/THIRD-PARTY-NOTICES.txt` in the App (§3.4; shown in Settings › About) listing: CommunityToolkit.Mvvm (MIT), Microsoft.Extensions.DependencyInjection (MIT), System.Management (MIT), System.ServiceProcess.ServiceController (MIT), Serilog (Apache-2.0), Serilog.Sinks.File (Apache-2.0). Credit the published algorithms (Bruls et al. 2000; van Wijk and van de Wetering 1999) and note that the UI concept is inspired by WinDirStat, with **no** WinDirStat code included.

### 25.5 Release checklist
- [ ] All tests pass on a clean clone (`dotnet test -c Release`).
- [ ] `ForbiddenApiTests` passes.
- [ ] `rules.json` matches §13.2 (or the spec was updated in the same change).
- [ ] The manual test script passed on every VM in §22.5, with results attached.
- [ ] Performance numbers recorded (§22.6).
- [ ] Both architectures published and signed.
- [ ] Version, release notes and third-party notices updated.
- [ ] No network connections observed during a full session (Process Monitor or firewall log).
