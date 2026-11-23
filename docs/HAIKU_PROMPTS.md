# Haiku agent prompts: Storage Pilot

This file is for the **human or orchestrating model** that launches Haiku coding agents. It contains:
- the checks to run before launching,
- which phases can run in parallel,
- the prompt each agent receives,
- what to verify when an agent finishes.

Haiku agents do **not** need to read this file. Their prompt tells them what to read.

---

## 1. Before launching any agent

| Check | Command | Expected |
|---|---|---|
| .NET 10 SDK is installed | `dotnet --list-sdks` | A line starting with `10.0.` |
| The folder is a git repository | `git status` | No "not a git repository" error |
| The working tree is clean (worktree lanes only) | `git status --porcelain` | No output |

**DO NOT** launch an agent when a check fails. Without the .NET 10 SDK, an agent will "fix" the build by retargeting to .NET 9, which breaks the spec.

Install the SDK (once per machine, needs admin):
```powershell
winget install Microsoft.DotNet.SDK.10
```

---

## 2. Lane plan

A **lane** is one Haiku agent working on one or more phases. A **wave** is a set of lanes that run at the same time. A wave starts only after the previous wave is merged, builds with zero warnings, and passes every test.

| Wave | Lane | Work | Runs in | Starts after |
|---|---|---|---|---|
| 1 | `P0` | Phase 0: Scaffolding | main folder | the checks in §1 pass |
| 2 | `P1` | Phase 1: Model, paths, native layer | main folder | wave 1 |
| 3 | `A` | Phase 2, then Phase 3 (scanner, classification, environment) | its own git worktree | wave 2 |
| 3 | `B` | Phase 4 (treemap core) | its own git worktree | wave 2 |
| 4 | `P5` | Phase 5: App shell, Home, Scan, Explore | main folder | wave 3 merged |
| 5 | `P6` | Phase 6: Rules and reclaim plan | main folder | wave 4 |
| 6 | `P7` | Phase 7: Safety guard and user cleanup | main folder | wave 5 |
| 7 | `P8` | Phase 8: Elevation and machine cleanup | main folder | wave 6 |
| 8 | `P9` | Phase 9: Policy, reports, history, CLI | main folder | wave 7 |
| 9 | `P10` | Phase 10: Hardening and release | main folder, with a human and VMs | wave 8 |

Why only wave 3 runs in parallel:
- Lane A writes `Scanning/` and `Platform/`. Lane B writes `Treemap/`. Both need only Phase 1's model types. They share no files.
- Phase 3 is in lane A because it builds on `IKnownPaths` and `UserProfileInfo`, which Phase 2 task 1 creates.
- Every other phase needs the phase before it, or edits shared files (`ServiceRegistration.cs`, `MainWindow.xaml`, `ScanResult.cs`). Running those in parallel creates merge conflicts that a small model cannot resolve safely.

This is the only overlap TECHNICAL_SPEC §23 allows (see G-01).

---

## 3. Rules for the orchestrator

| DO | DO NOT |
|---|---|
| Before launching a phase, read every spec section it lists and fix gaps first: code that calls types from a later phase, members the spec never names, and steps whose build cannot pass yet. In Phases 0–4 each gap cost one full stop-and-ask round trip. | Launch a phase and let the lane discover spec gaps one at a time. |
| Launch each lane with the prompt in §4, every `{PLACEHOLDER}` filled from the §5 table. | Paraphrase or shorten the prompt. |
| Use the `haiku` model for lanes. | Let a lane pick its own next phase. |
| Run wave 3 lanes with worktree isolation. Run every other lane in the main folder. | Run two lanes in the main folder at the same time. |
| When a lane finishes, do every step in §6 yourself before you commit or merge. | Trust the lane's report without rebuilding and retesting. |
| Answer a lane's "Questions for a human" yourself only when TECHNICAL_SPEC already answers them. Otherwise ask the human. | Let a lane resolve a stop-and-ask item (TECHNICAL_SPEC §0.3) on its own. |
| Hand every NEEDS HUMAN acceptance check (screen, VM, admin) to the human. | Mark a phase done in `AGENTS.md` while a check is NEEDS HUMAN or FAIL. |
| Update the `AGENTS.md` phase table in the same commit that completes the phase. | Let lanes edit `AGENTS.md`. |

---

## 4. The lane prompt (template)

Copy everything inside the block. Replace each `{PLACEHOLDER}` with its value from §5.

````text
You are a coding agent building Storage Pilot, a Windows 11 WPF app on .NET 10. Your job in this session: {JOB}.

Working folder: {FOLDER}
Use the PowerShell tool to run commands. Paths below are relative to the working folder.

## Read first, in this order
1. AGENTS.md (the whole file).
2. docs/TECHNICAL_SPEC.md §0 (golden rules, stop-and-ask list, definition of done).
3. docs/TECHNICAL_SPEC.md §2 (repository layout: the exact file paths you must use).
4. docs/TECHNICAL_SPEC.md §23, the section for {PHASES}.
5. Only the sections that phase lists under "Read".

The spec is about 4,700 lines. Do NOT read it all at once. Find a section with Grep (for example the pattern `^### 8.3 `), then Read that line range with offset and limit.

## How to work
1. Do the phase's tasks in the listed order. Before each task, write one line: the task number and the files you will create or change, using the names in §2.
2. When the spec shows code, copy it exactly. When it describes behavior, implement exactly that and nothing more. Use the exact type and member names from the spec.
3. After EVERY task, run both commands:
   dotnet build StoragePilot.sln -c Debug
   dotnet test StoragePilot.sln -c Debug --no-build
   Both must pass with 0 warnings and 0 failed tests before you start the next task.
4. If the build or a test fails, read the FIRST error, fix the code and run both commands again. If the same error survives 3 fix attempts, stop and report it.

## Scope fence
DO create and edit only the files that your phase's tasks name, plus their tests.
DO NOT:
- edit anything in docs/, or AGENTS.md, global.json, Directory.Build.props or any .csproj file{CSPROJ_EXCEPTION}.
- add NuGet packages, change package versions, or change the target framework. If the .NET 10 SDK is missing, stop and report it. Do not retarget to another .NET version.
- write code for a later phase, or rewrite code from an earlier phase unless one of your tasks says so.
- suppress warnings with #pragma or NoWarn. Fix the cause.
- run anything that deletes, moves or changes files outside a TestSandbox folder. Never run cleanup code against this machine's real folders. Never run anything as administrator.
- skip, delete or weaken a test to make the build green.
{LANE_RULES}
## Known pitfalls
- Test files need `using Xunit;`. The test project in §3.5 has no global using for it.
- Join paths with Path.Join or PathUtil.Join, never Path.Combine. Compare paths only through PathUtil (OrdinalIgnoreCase).
- Walk trees with an explicit Stack<T> or Queue<T> loop, never recursion (the treemap layout is the only exception).
- One public type per file. The file name equals the type name.
- Use DateTime.UtcNow, never DateTime.Now.
- ForbiddenApiTests (§22.4) lists the only files where File.Delete, Directory.Delete, Process.Start, registry writes and similar calls are allowed. If it fails, move the code; never extend the allow list.

## When to stop and report (do not guess)
Stop at once, change nothing more, and write your report if:
- anything in TECHNICAL_SPEC §0.3 happens;
- the spec seems wrong, contradicts itself, or contradicts how Windows behaves;
- a type you need from an earlier phase is missing or has different members than the spec says;
- the same error survives 3 fix attempts;
- an acceptance check needs a human (looking at the screen, a VM, admin rights). Do all the automatic checks, then report the rest as NEEDS HUMAN.

## Finish
{FINISH}

## Your final message (the report)
Use exactly these headings:

### Result
DONE, PARTIAL or STOPPED, and one line saying why.

### Tasks
One line per task: number, status, files created or changed.

### Build and tests
The final build summary line (warning and error counts) and the test summary (passed, failed, skipped).

### Acceptance checks
Every acceptance check listed in §23 for your phase(s): PASS, FAIL or NEEDS HUMAN, with one line of evidence each.

### Questions for a human
For each: what you tried, what failed, and what you propose. Write "None" if you have none.

### Commit
The commit hash and message, or "Not committed" and why.
````

---

## 5. Values for each lane

### 5.1 Common values

| Placeholder | Value |
|---|---|
| `{FOLDER}` | The main repository folder, or the worktree path for wave 3 lanes. |
| `{CSPROJ_EXCEPTION}` | Phase 0: ` (except creating them in Phase 0 tasks 1 and 2, exactly as §3 shows)`. Phase 5: ` (except adding the InternalsVisibleTo line for StoragePilot that §3.3 shows)`. Phase 6: ` (except adding the rules.json EmbeddedResource item that §3.3 shows)`. Every other lane: empty. |

### 5.2 `{FINISH}`: pick one

**Orchestrated** (a model launched you and verifies your work):
```text
Do not commit and do not edit AGENTS.md. When all tasks are done and the automatic acceptance checks pass, stop and write your report. The orchestrator verifies your work and commits it.
```

**Solo** (a human pasted this prompt into a Haiku session):
```text
If every acceptance check is PASS, commit as AGENTS.md step 5 describes: update the AGENTS.md phase table and the "Current phase" line in the same commit, with the message format P<phase>.<task>: <summary> (<requirement IDs>). If any check is FAIL or NEEDS HUMAN, do not commit and do not edit AGENTS.md. Write your report and stop.
```

### 5.3 Per lane

| Lane | `{JOB}` | `{PHASES}` | `{LANE_RULES}` |
|---|---|---|---|
| `P0` | complete Phase 0 (Scaffolding) | Phase 0 | see 5.4 |
| `P1` | complete Phase 1 (Model, paths and native layer) | Phase 1 | empty |
| `A` | complete Phase 2 (Scanner and classification), then Phase 3 (Environment detection) | Phase 2 and Phase 3 | see 5.5 |
| `B` | complete Phase 4 (Treemap core) | Phase 4 | see 5.6 |
| `P5` to `P9` | complete Phase N (its name from §2 of this file) | Phase N | empty |
| `P10a` | do Phase 10 tasks 1 to 4 (Settings page, treemap legend, accessibility pass, performance log lines) | Phase 10 | see 5.7 |
| `P10b` | do Phase 10 tasks 5 and 6 (manual test script, deploy scripts, deployment notes) | Phase 10 | see 5.7 |
| `P10d` | do Phase 10 task 16 (NamePool: one string per distinct name during a scan) | Phase 10 | the `P10a` rules in 5.7, with "tasks 1 to 4" read as "task 16", plus: the four tests in task 16 are required; existing tests must pass unchanged |
| `P10c` | do Phase 10 tasks 12 to 15 (Plan keeps choices, Export report on the Plan, Results headline and skip reasons, legend click) | Phase 10 | the `P10a` rules in 5.7, with "tasks 1 to 4" read as "tasks 12 to 15" |

### 5.4 Lane `P0` rules
```text
- Create the solution with `dotnet new sln -n StoragePilot --format sln`. The .NET 10 default is the newer .slnx format, but every build command and ForbiddenApiTests expect StoragePilot.sln.
- Create .gitignore with `dotnet new gitignore`, then append the two lines that §3.8 lists.
- The acceptance check "the app starts and shows an empty window" is automatic only in part: start the built StoragePilot.exe, wait 5 seconds, confirm that an app-*.log file exists in the folder §20.1 names, then close the app. Report "follows the Windows light/dark setting" as NEEDS HUMAN.
```

### 5.5 Lane `A` rules
```text
- You work in a git worktree. Touch only src/StoragePilot.Core/Scanning/, src/StoragePilot.Core/Platform/, and their tests (tests/StoragePilot.Core.Tests/Scanning/, Infrastructure/SandboxKnownPaths.cs, and Platform tests). Another agent is writing src/StoragePilot.Core/Treemap/ at the same time. Do not create or edit anything there.
- Finish every Phase 2 task and its tests before you start Phase 3.
- The Phase 2 manual test stays skipped ([Fact(Skip = "manual")]). Do not un-skip it. Report its acceptance check as NEEDS HUMAN.
- EnvironmentDetector_DoesNotThrow only reads the machine (registry, WMI, services). It must never write anything.
```

### 5.6 Lane `B` rules
```text
- You work in a git worktree. Touch only src/StoragePilot.Core/Treemap/ and tests/StoragePilot.Core.Tests/Treemap/. Another agent is writing Scanning/ and Platform/ at the same time. Do not create or edit anything there.
- Build test trees by hand from the Phase 1 model types (DirectoryNode, FileRecord), and set TotalAllocated and FileCount on every directory yourself (§17.8). Do not call Scanner, Aggregator or Classifier; they do not exist in your worktree.
- Never search for, open or read WinDirStat source code. Use only TECHNICAL_SPEC §17.
- Save the BMP visual-inspection image to the path §17.8 names (%TEMP%\SPTests\treemap-inspection.bmp), put the full path in your report, and report the visual check as NEEDS HUMAN.
```

### 5.7 Lanes `P10a` and `P10b` rules
`P10a` runs in the main folder; `P10b` runs in a worktree at the same time. Their files do not overlap.

`P10a`:
```text
- Do only Phase 10 tasks 1 to 4, in order. Tasks 5 to 11 belong to another agent or the orchestrator.
- THIRD-PARTY-NOTICES.txt and the .csproj changes already exist. Do not edit them.
- Do not start the app, and do not drive its windows. The orchestrator checks the screens. Report every on-screen check as NEEDS HUMAN.
- Change no visible text, layout or behaviour beyond what the four tasks name.
```

`P10b`:
```text
- You work in a git worktree. Do only Phase 10 tasks 5 and 6. Create exactly these files: tests/manual/MANUAL_TEST_SCRIPT.md, deploy/Install-StoragePilot.ps1, deploy/Uninstall-StoragePilot.ps1, docs/DEPLOYMENT.md. Edit nothing else; another agent is changing src/ at the same time. The docs/ rule in the scope fence has one exception: you create docs/DEPLOYMENT.md.
- NEVER run the deploy scripts. They need administrator rights and change Program Files. Check only that they parse, as task 6 says.
- Take every fact (criteria, button texts, registry values, arguments, exit codes, folders) from FUNCTIONAL_SPEC or TECHNICAL_SPEC. If a procedure needs a fact the specs do not give, write "TODO (spec gap): …" in that place and list it under "Questions for a human".
- Build and test still run after each task (nothing in src/ changes, so they must stay green).
```

---

## 6. When a lane finishes (orchestrator checklist)

Do every step. Stop at the first failure and send the lane back (same agent, with the failing output) or ask the human.

1. Read the report. If Result is STOPPED, or "Questions for a human" is not "None", deal with the questions first.
2. In the lane's folder, run both commands yourself. Both must pass with 0 warnings:
   ```powershell
   dotnet build StoragePilot.sln -c Debug
   ```
   ```powershell
   dotnet test StoragePilot.sln -c Debug --no-build
   ```
3. Run `git status` and the diff. Every new file must appear in TECHNICAL_SPEC §2 (or be a test file in the matching tests folder). Nothing outside the lane's scope fence may change.
4. Search the diff for `Path.Combine`, `DateTime.Now`, `#pragma`, `NoWarn`, `ToLower`, `catch { }` and `RecurseSubdirectories`. Each hit must be justified by the spec, or it goes back to the lane.
5. Spot-check two spec'd types: their names, members and signatures must match the spec exactly.
6. Hand NEEDS HUMAN checks to the human and wait for their answer.
7. Commit (main-folder lanes), or commit in the worktree and then merge into the main branch with `git merge --no-ff` (wave 3). After merging wave 3, run step 2 again on the main branch.
8. In the commit that completes a phase, update the `AGENTS.md` phase table and "Current phase" line.
