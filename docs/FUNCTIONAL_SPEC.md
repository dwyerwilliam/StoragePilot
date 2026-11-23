# Storage Pilot — Functional Specification

| | |
|---|---|
| **Product** | Storage Pilot: a C: drive space visualizer and guided reclamation assistant |
| **Platform** | Windows 11 only (build 22000 or later), x64 and ARM64 |
| **Document version** | 1.0 (draft for build) |
| **Date** | 2026-11-21 |
| **Companion document** | [TECHNICAL_SPEC.md](TECHNICAL_SPEC.md), which covers how to build it |

---

## 1. Summary

Storage Pilot shows people what is filling their **C: drive** and walks them, step by step, through getting space back **safely**. It combines:

1. **A visual explorer** in the style of WinDirStat: a folder tree with sizes, a file-type list, and a cushion treemap, all kept in sync.
2. **A guided cleanup flow**: Check → Scan → Review plan → Clean → Results. It explains every item in plain language, sorts items by safety level, and measures the real result.
3. **Awareness of corporate devices.** It recognizes domain-joined, Entra-joined, Intune, Configuration Manager (ConfigMgr/SCCM) and Patch My PC managed machines. It cleans IT-managed content (ConfigMgr cache, Windows Update cache, Delivery Optimization, Intune leftovers, Patch My PC logs) only through supported methods. It also helps users hand off to their IT helpdesk when they lack admin rights.

Storage Pilot never deletes anything the user has not reviewed and approved. It never touches system-critical locations, and it works without administrator rights. Where admin rights would help, it can elevate for specific actions.

---

## 2. Problem statement

On corporate Windows 11 laptops, C: drives fill up for reasons users cannot see or control:

- Teams, Edge, and Outlook caches and offline mail files (OST) grow quietly.
- OneDrive Known Folder Move puts Desktop, Documents and Pictures inside OneDrive, and many of those files stay downloaded locally.
- IT tooling stages content on the device: the ConfigMgr client cache (`C:\Windows\ccmcache`), Windows Update downloads, Delivery Optimization cache, the Intune Management Extension content and IMECache, and third-party updates published by Patch My PC (delivered through those same channels).
- Feature updates leave `Windows.old` and setup folders behind.
- Crash dumps, error reports, CBS logs and temp files pile up.
- Shared or hot-desk machines collect old user profiles.

Existing tools fall into two groups. Visualizers such as WinDirStat show *where* the space is but do not say what is safe to remove. Cleaners such as Disk Cleanup and Storage Sense are generic and say nothing about corporate content, and Disk Cleanup is now treated as legacy by Microsoft. Users end up filing helpdesk tickets, and helpdesk staff repeat the same manual steps every time.

---

## 3. Goals and non-goals

### 3.1 Goals

| ID | Goal |
|---|---|
| G1 | A non-technical user can free meaningful space on C: in under 5 minutes without admin rights and without breaking anything. |
| G2 | Every cleanup item explains what it is, why it is safe (or not), and what happens after deletion. |
| G3 | Visual exploration matches WinDirStat's core experience: tree, type list, and cushion treemap with synchronized selection. |
| G4 | IT-managed content is recognized, attributed to the tool that owns it, and cleaned only through that tool's supported mechanism. |
| G5 | Helpdesk technicians can elevate, see the whole machine (all profiles), clean safely, and export a record for the ticket. |
| G6 | IT administrators can control the app with policy (disable rules, report-only mode, helpdesk branding) and collect reports. |
| G7 | Reclaimed space is **measured** (free space before and after), not just estimated. |

### 3.2 Non-goals for v1

- Scanning drives other than the system drive (C:). The system drive is always the target, and the UI calls it "C:".
- Windows 10, Windows Server, macOS, or Linux.
- Network shares, cloud storage browsing, or NAS.
- Registry cleaning, "PC optimization", startup managers, or uninstalling applications.
- Any network communication: no telemetry, update checks, or cloud services.
- Real-time monitoring and tray alerts (deferred to a later version).
- Sunburst or flame-graph visualizations (deferred).
- Undeleting files.
- Disabling hibernation, shrinking the page file, or deleting restore points automatically. These are explained only.

---

## 4. Users and personas

### P1 — Dana, corporate knowledge worker (primary)
- Standard user, no admin rights. Domain-joined or Entra-joined laptop managed by Intune and/or ConfigMgr.
- Sees "Low disk space" warnings and Teams or Outlook start misbehaving.
- Uses Teams, Outlook (cached mode), Edge, and OneDrive with Known Folder Move.
- **Needs:** one obvious button, clear safe choices, no jargon, and confidence that work files won't disappear.
- **Success:** frees 2–20 GB on their own and never calls the helpdesk.

### P2 — Sam, IT helpdesk / desktop support technician
- Connects remotely (Quick Assist, ConfigMgr Remote Control, Teams) and elevates with **their own admin account** ("over-the-shoulder" elevation).
- **Needs:** to see the whole machine (other profiles, system folders), clean machine-level items safely, avoid deleting the end user's personal files, and paste a summary into the ticket.
- **Success:** resolves a "disk full" ticket in under 10 minutes with an exported report.

### P3 — Priya, endpoint engineer (Intune / ConfigMgr / Patch My PC admin)
- Packages and deploys Storage Pilot, sets policy, and wants fleet insight.
- **Needs:** policy control (report-only, disabled rules, helpdesk link), a command-line report for Intune Remediations or ConfigMgr scripts, and assurance that the app won't corrupt the ccmcache, IME, or Patch My PC workflows.
- **Success:** deploys to the fleet with no incidents and can see the top space consumers across devices from collected JSON reports.

---

## 5. Key concepts and terminology

Builders must use these terms exactly in the UI and in code.

| Term | Meaning |
|---|---|
| **Size on disk** | Bytes actually allocated on C: (the "allocated size"). Primary size metric everywhere. |
| **Size** | Logical file length. Shown as a secondary column. Online-only OneDrive files have a size but **0 size on disk**. |
| **Scan** | Reading the folder structure and file metadata of C:. A scan never opens or reads file contents. |
| **Rule** | A built-in definition of one kind of cleanable or explainable content, for example "Your temporary files". |
| **Finding** | A rule evaluated against this PC: what was found, how big it is, and whether it can run now. |
| **Reclaim plan** | The list of findings, grouped by safety level, from which the user picks what to clean. |
| **Safety level** | `Safe` (recommended, preselected), `Review` (user should look first, not preselected), `Advanced` (administrator and extra confirmation, not preselected), `Info only` (explains space and cannot be cleaned by the app). |
| **Scope** | `User` (the signed-in user's profile), `Machine` (system-wide, needs admin), `All profiles` (user caches for every profile, needs admin). |
| **IT-managed content** | Files owned by management tools: ConfigMgr, Intune, Windows Update / Delivery Optimization, Patch My PC. |
| **Unaccounted space** | Used space the scan could not attribute to files: NTFS metadata, shadow copies, and folders the app could not read. |
| **Over-the-shoulder elevation** | An admin types *their own* credentials into the UAC prompt, so the elevated app runs as a different account than the signed-in user. |
| **Interactive user** | The person signed in to the Windows session (the owner of the desktop), regardless of which account the app runs as. |

Sizes are displayed the way File Explorer shows them: 1 KB = 1,024 bytes, labeled **KB / MB / GB / TB**. This keeps numbers matching what users see in Explorer and Settings.

---

## 6. Product principles

1. **Safety beats savings.** If in doubt, the app does not clean. It never deletes system files, application installations, Windows Installer caches, or anything owned by a security agent.
2. **Explain everything.** Every finding answers three questions: *What is this?*, *Why is it safe?*, *What happens if I remove it?*
3. **Respect IT ownership.** Content that belongs to management tools is cleaned only through the tool's own supported mechanism (for example, the ConfigMgr client API, never deleting `ccmcache` folders directly) or not at all.
4. **Never surprise.** No automatic deletion. A confirmation screen lists exactly what will happen. Personal files go to the Recycle Bin by default.
5. **Measure, don't guess.** Show estimates before and measured results after.
6. **Works as a standard user.** Elevation is optional, per action, and explained.
7. **Private by design.** No network access. Reports are created only when the user asks and are saved where the user chooses.
8. **Plain language.** Write for Dana, and provide details on demand for Sam.

---

## 7. User journeys

### J1 — Standard user frees space (Dana)
1. Dana opens Storage Pilot from the Start menu. The **Home** screen shows that C: has 6.2 GB free of 237 GB (status: *Critical*), and that the PC is managed by Contoso with Intune and ConfigMgr detected.
2. Dana clicks **Analyze my C: drive**. The scan takes about 30 seconds and shows progress.
3. The **Reclaim plan** appears: "You can free up to **14.8 GB**." Recommended items are preselected: temp files, Edge cache, Teams cache, error reports, and so on.
4. Dana opens **Review before cleaning**, ticks **Old installers in Downloads (3.1 GB)**, and checks the file list.
5. A section shows 9.2 GB of administrator items (Windows Update cache, ConfigMgr cache) with **Needs administrator**. Dana has no admin rights and leaves them unticked.
6. Dana clicks **Clean selected**. A confirmation lists 5 permanent cache cleanups and 12 files moving to the Recycle Bin.
7. Teams is open, so the Teams cache row is blocked with *"Close Microsoft Teams, then click Retry."* Dana closes Teams and clicks **Retry**.
8. **Results:** "Free space went from 6.2 GB to 19.4 GB." Next steps: **Empty Recycle Bin (3.1 GB)** and **Ask IT about 9.2 GB more**, which copies a summary for the helpdesk or opens the configured helpdesk link.

### J2 — Helpdesk technician cleans the whole machine (Sam)
1. Sam connects remotely, launches Storage Pilot, and clicks **Restart as administrator** on the Home screen. Sam enters their own admin credentials.
2. A banner reads: *"Storage Pilot is running as CONTOSO\adm-sam, not as Dana. Your own files are cleaned in your profile. Machine cleanup uses this administrator account."*
3. The scan now reads all folders, so unaccounted space drops. The plan includes **All profiles** cache cleanup and stale profiles (two profiles unused for over 200 days).
4. Sam selects the recommended items, the ConfigMgr cache, Windows Update cache, and one stale profile. Sam confirms the profile removal by typing `REMOVE`.
5. On Results, Sam clicks **Export report**, saves the HTML file, and attaches it to the ticket.

### J3 — Visual exploration
1. From the plan or navigation, the user opens **Explore**.
2. The treemap shows C: colored by category. A large orange block (IT-managed content) is `C:\Windows\ccmcache`.
3. Clicking it selects the folder in the tree. The status bar shows *"IT-managed: Configuration Manager cache — 7.4 GB. Can be cleaned by rule **ConfigMgr cache (unused content)**."*
4. Double-clicking zooms in. The breadcrumb shows `C: › Windows › ccmcache`.
5. Right-clicking a large personal video in `Videos` offers **Move to Recycle Bin**. Right-clicking anything in `C:\Windows` shows the delete option disabled with "Protected system location".

### J4 — IT collects a fleet report (Priya)
1. Priya deploys an Intune Remediation script that runs `StoragePilot.exe --report "C:\ProgramData\StoragePilot\Reports" --format json`.
2. Storage Pilot scans silently, evaluates rules (no deletion), writes `report-<COMPUTERNAME>-<timestamp>.json`, and exits with code 0. If free space is below the threshold given by `--threshold-percent`, it exits with code 4, so the detection script can flag the device.

### J5 — A precondition blocks an item
1. The *Windows Update cache* finding shows **Blocked: Windows Update is installing or waiting for a restart.**
2. The fix text says: *"Restart your PC, then scan again."* The item cannot be selected until the condition clears.

---

## 8. App structure and navigation

Main window, minimum size 1100 × 700, resizable. It remembers size and position.

```
┌──────────────────────────────────────────────────────────────────────┐
│ Storage Pilot                                         [_] [□] [X]     │
├────────────┬─────────────────────────────────────────────────────────┤
│  Home      │                                                         │
│  Clean up  │                Current page content                     │
│  Explore   │                                                         │
│  History   │                                                         │
│            │                                                         │
│  Settings  │                                                         │
├────────────┴─────────────────────────────────────────────────────────┤
│ Status bar: C: 6.2 GB free of 237 GB · Standard user · Last scan 2 min │
└──────────────────────────────────────────────────────────────────────┘
```

- **Home**: drive health, environment, and the start of the guided flow.
- **Clean up**: the guided flow (Scan → Plan → Confirm → Progress → Results). Disabled until a scan exists. Clicking it with no scan starts a scan.
- **Explore**: WinDirStat-style visual explorer. Needs a scan.
- **History**: past cleanup sessions.
- **Settings**: preferences, exclusions, and About.

A persistent **banner area** under the title bar shows important context: running elevated as a different account, report-only mode set by policy, scan results out of date after a cleanup, or FSLogix / virtual desktop notices.

---

## 9. Screens

### SCR-01 Home
**Purpose:** Show drive health at a glance and start the guided flow.

Content, top to bottom:
1. **Drive health card**
   - Large horizontal bar: used versus free, with text such as "**6.2 GB free** of 237 GB".
   - Status chip: **Healthy** (green), **Low** (amber), or **Critical** (red). Default thresholds: Critical if free < 10 GB or < 5%; Low if free < 25 GB or < 15%. Both are policy-configurable.
   - Last scan time and size found, if a scan exists in this session.
2. **Primary action:** button **Analyze my C: drive**, or **Scan again** when a scan exists. A secondary link **Explore visually** is enabled after a scan.
3. **This PC card** (environment):
   - Management: "Managed by **CONTOSO** (domain)", "Entra ID joined (Contoso Ltd)", "Intune", "Configuration Manager client", "Patch My PC detected", "Updates from WSUS". Show only the ones detected. If none: "Personal or unmanaged PC".
   - Account: "Standard user" with a **Restart as administrator** button (hidden if policy disables elevation), or "Administrator" / "Administrator (as CONTOSO\adm-sam)".
   - Notices: FSLogix profile container detected, virtual desktop detected, OneDrive Files On-Demand on or off.
4. **How it works** strip: four numbered steps — *Scan*, *Review your plan*, *Clean*, *See results*.

### SCR-02 Scanning
- Title: "Analyzing C:…"
- Progress bar: *size found so far ÷ used space on C:*, capped at 99% until done. This gives a believable percentage without knowing the file count in advance.
- Live counters: files, folders, size found, elapsed time, and the current folder (path shortened in the middle with "…").
- Counter: "Folders we couldn't read: N", with a tooltip explaining that admin rights would let the app read them.
- **Cancel** button. Cancelling discards partial results and returns to Home.
- When complete: the rules are evaluated automatically and the app moves to **SCR-03 Reclaim plan**.

### SCR-03 Reclaim plan (the heart of the product)
**Header**
- "You can free up to **14.8 GB**". This is the sum of known estimates for the *currently selected* findings. If any selected finding has an unknown size, append "+ more" with a tooltip.
- Projection bar: current free space, plus the projected free space as a lighter segment.
- Buttons: **Clean selected (14.8 GB)** (primary), **Explore visually**, **Export report**.

**Sections** (collapsible, in this order):
1. **Recommended** — `Safe` findings, preselected.
2. **Review before cleaning** — `Review` findings, not preselected.
3. **Advanced** — `Advanced` findings. Not preselected. Each needs an extra confirmation.
4. **Explains your space** — `Info only` findings. No checkbox, just explanation and size.

Each section header shows the section total. If any finding in a section needs admin and the app is not elevated, show a section note: *"Some items need administrator approval. You'll be asked once when cleaning starts."* If policy disables elevation, the note reads: *"Some items need your IT team"*, with a **Contact IT** button.

**Finding row**
```
[✓] (icon) Your temporary files                         2.4 GB   Safe
           Files apps left behind in your Temp folder.   1,204 files
           [Details]                                     
```
- Checkbox. Disabled when blocked, not applicable, or when report-only policy is active.
- Icon by category, title, one-line summary, size (or "Size unknown"), item count, and safety chip.
- Status chips where relevant: **Needs administrator**, **IT-managed** (with the tool name, e.g. "Configuration Manager"), **Blocked**, **Moves to Recycle Bin**.
- Blocked rows show the reason and the fix, e.g. *"Close Microsoft Teams, then click Retry."* with a **Retry** button that re-checks preconditions.
- Findings with nothing found (0 bytes) are hidden by default. A toggle "Show items with nothing to clean" reveals them.

**Details panel** (opens at the right side on **Details** click; 520 px wide by default, and the user can drag its left edge to resize it):
- Title, safety chip, scope ("Your profile", "Whole PC", "All user profiles").
- **What is this?**, **Why it's safe**, and **What happens if I clean it?** (text from the rule).
- **Owned by:** e.g. "Configuration Manager client (IT-managed)", when relevant.
- **How it's cleaned:** e.g. "Deleted permanently", "Moved to Recycle Bin", "Removed through the Configuration Manager client", "Windows Disk Cleanup (Previous Windows installations)".
- **Items list** (virtualized): path, size on disk, modified date. For findings with item-level selection (Downloads, large files, old OSTs, developer caches, stale profiles, setup leftovers), each item has its own checkbox and the finding total updates live. Ticking the finding's main checkbox selects every item; unticking items in the list keeps them, and the main checkbox then shows as partly checked with "{selected} of {total}" for size and count, and the page's Selected total re-sums only the ticked items. One click on a partly checked main checkbox selects every item again; the next click clears them all. Nothing is preselected.
- Buttons: **Show in Explore** (opens Explore zoomed to the folder of the item selected in the list, or of the first item, with that folder or file selected) and **Open folder** (opens File Explorer at that location).

### SCR-04 Confirm (modal dialog)
- Title: "Ready to clean 14.8 GB?"
- Grouped list:
  - **Deleted permanently** — e.g. "Temporary files (2.4 GB)", "Edge cache (1.1 GB)".
  - **Moved to Recycle Bin** — "12 files from Downloads (3.1 GB)". Note: *"Space is freed when the Recycle Bin is emptied. You can empty it at the end."*
  - **Done with administrator approval** — "Windows Update cache", "ConfigMgr cache". Note: *"Windows will ask for administrator approval once."*
  - **Takes a long time** — e.g. component store cleanup: "may take 10–30 minutes. Don't turn off your PC."
- For each `Advanced` finding: a required checkbox "I understand: {consequence}".
- For stale profile removal: a text box where the user must type `REMOVE`.
- Buttons: **Cancel** and **Clean now**. **Clean now** stays disabled until all required confirmations are given.

### SCR-05 Cleaning (progress)
- One row per action: status icon (waiting / running / done / skipped / failed / blocked), title, live size freed, and items done out of total.
- Overall progress bar and a "Freed so far" counter.
- **Stop after current item** button. Long-running system tools (DISM, Disk Cleanup) cannot be interrupted, and the UI says so.
- Locked or in-use files are skipped silently and counted. Individual skips never stop an action.
- The window cannot be closed while cleaning without a warning dialog ("Cleaning is in progress. Stop after the current item?").

### SCR-06 Results
- Before/after drive bars. Headline: "**Free space went from 6.2 GB to 19.4 GB** (+13.2 GB)". This is measured by reading free space before and after. If the measured gain differs from the sum of action results by more than 10%, add a footnote: *"Other apps also write to C:, so measured results can differ slightly."*
- Per-action results: freed size, items deleted, and items skipped (expandable with grouped reasons: *in use*, *access denied*, *changed since scan*, *protected*).
- **Next steps** cards, shown when relevant:
  - **Empty Recycle Bin (X GB)**, which asks for confirmation.
  - **IT handoff card** ("Some items need an administrator. Contact {helpdesk name} {phone}."): shown when elevation was declined or disabled and something needed an administrator. Buttons: **Copy summary** (plain text to clipboard) and **Open helpdesk page** (the policy-configured URL).
  - **Scan again** to refresh the visual view.
- **Export report** button.

### SCR-07 Explore
WinDirStat-style layout:
```
┌───────────────────────────────────────────────────────────────────────┐
│ Toolbar: [Scan again] [Zoom out] C: › Users › dana › AppData   Color by:│
│          (Category | File type)  [✓] Show free space [✓] Show unknown   │
│          Search: [__________]                                           │
├─────────────────────────────────────────────┬─────────────────────────┤
│ Folder tree (grid)                           │ File types              │
│ Name                Size on disk  %   Files  │ ■ .vhdx  42.1 GB  18%   │
│ ▼ C:                198.3 GB    100% 812k    │ ■ .ost   12.0 GB   5%   │
│   ▶ Windows          31.2 GB     16% 210k    │ ■ .dll    9.8 GB   4%   │
│   ▼ Users           122.4 GB     62% 401k    │ ...                     │
├─────────────────────────────────────────────┴─────────────────────────┤
│                                                                       │
│                       Cushion treemap                                 │
│                                                                       │
├───────────────────────────────────────────────────────────────────────┤
│ C:\Users\dana\AppData\Local\Temp — 2.4 GB — Cleanable: Your temp files │
└───────────────────────────────────────────────────────────────────────┘
```

**Folder tree grid** columns: Name (with expander and icon), Size on disk (with an inline percentage bar), % of parent, Size, Items, Files, Last modified, Category. Click a column header to sort siblings; the default is size on disk, descending. Folders the app could not read show a lock icon and "Couldn't read". Links and junctions show a link icon and "Link — not followed".

**File types list** columns: color swatch (shown only while coloring by file type, so it is never mistaken for a category color), extension, description (e.g. "Outlook Data File"), size on disk, %, files. Selecting a type highlights all files of that type in the treemap and dims everything else. Clicking again clears the highlight.

**Treemap**
- Each file is a rectangle sized by size on disk. Folders nest. Shading uses cushions, so the folder structure is visible.
- **Color by Category** (default) or **Color by File type** (the 12 largest types get distinct colors, all others gray).
- A legend popup lists the category colors.
- Single click selects, and the tree scrolls to and highlights the same item. A selection outline is drawn on the treemap.
- Double-click on a folder zooms in. **Zoom out** or the breadcrumb navigates back.
- Hovering shows a tooltip after 400 ms: name, size on disk, path, and category.
- Toggles: **Show free space** and **Show unknown space**, shown only at drive root as separate blocks.

**Selection sync:** selecting in any of the three panes selects the same item in the other two. A file type selection highlights instead of selecting.

**Context menu** (tree and treemap):
- **Open in File Explorer** (selects the item).
- **Copy path**.
- **Properties** (the Windows properties dialog).
- **Why is this here?** (opens the matching finding's details, if a rule covers the item).
- **Move to Recycle Bin…** Enabled only for allowed locations (see §12.2). It asks for confirmation, and for files inside OneDrive it adds a warning (see FR-CLN-12).
- **Exclude from cleanup** (adds the path to exclusions).

**Search box:** filters the tree to items whose name contains the text, showing matches with their ancestor folders.

### SCR-08 History
- List of past cleanup sessions: date and time, account, measured space freed, and number of actions. Newest first.
- Selecting a session shows its actions and results (from the audit log).
- **Export** (HTML / JSON) and **Open log folder**.

### SCR-09 Settings
- **Appearance:** theme (System / Light / Dark).
- **Cleanup defaults:** "Personal files go to: Recycle Bin (recommended) / Delete permanently". Minimum ages, which can be raised but never lowered below these defaults: Temp files (2 days), Downloads installers (30 days), Old OST age (30 days), OneDrive free-up age (30 days). Large file threshold: 1 GB by default, adjustable from 100 MB to 10 GB.
- **Exclusions:** list of folders and files Storage Pilot must never clean or show as cleanable. Add, remove, browse.
- **Scanning:** "Show items with nothing to clean" (off by default).
- **Privacy:** a fixed statement: *"Storage Pilot never connects to the internet. Logs and reports stay on this PC unless you share them."* Plus **Open log folder**.
- **About:** version, build date, policy status ("Managed by your organization" if any policy value is present), open-source license notices.

### SCR-10 Dialogs and messages
- **UAC declined:** each machine action shows **Not run** with "Administrator approval wasn't given.", and the Results page shows the IT handoff card.
- **Restart as administrator:** "Storage Pilot will close and reopen with administrator rights. Your current scan will be lost." Buttons: Continue / Cancel.
- **Unsaved cleanup on close:** see SCR-05.
- **Policy report-only:** banner: "Your organization turned off cleaning on this PC. Storage Pilot shows what uses space, but it doesn't remove anything." **Clean selected** is hidden. **Export report** stays available on the Clean up page.
- **Not Windows 11:** "Storage Pilot requires Windows 11." The app then exits.

---

## 10. Functional requirements

Each requirement has an ID. Builders reference these IDs in commits and tests.

### 10.1 Scanning (FR-SCN)
| ID | Requirement |
|---|---|
| FR-SCN-01 | Scan the whole system drive (normally C:) starting at its root. |
| FR-SCN-02 | Record for every file: name, size, size on disk, created and modified time, attributes, and file ID. |
| FR-SCN-03 | Never open or read file contents. Never trigger OneDrive downloads (hydration). |
| FR-SCN-04 | Never follow junctions, symbolic links, or mount points. Show them as "Link — not followed" with 0 bytes. Do traverse OneDrive (cloud) folders. |
| FR-SCN-05 | Count hard-linked files once. The first occurrence in a fixed, name-sorted order keeps the size; duplicates show size on disk 0 and a "Hard link" note. This makes `WinSxS` show its true exclusive size. |
| FR-SCN-06 | Online-only cloud files count 0 size on disk. |
| FR-SCN-07 | Folders that can't be read are marked, counted, and listed (first 500) and do not stop the scan. |
| FR-SCN-08 | Show progress at least 5 times per second without slowing the scan. |
| FR-SCN-09 | Allow cancelling at any time. Cancellation completes within 2 seconds. |
| FR-SCN-10 | Compute **unaccounted space** = used space on C: − total size on disk found, never negative. |
| FR-SCN-11 | When running elevated, read folders that are restricted by permissions (backup semantics) so system folders are included. |
| FR-SCN-12 | Classify every folder and file into a category (TECHNICAL_SPEC §9) for treemap coloring and reports. |
| FR-SCN-13 | Build per-extension statistics: bytes, file count, and description. |

### 10.2 Visualization (FR-VIS)
| ID | Requirement |
|---|---|
| FR-VIS-01 | Three synchronized panes: folder tree grid, file types list, and cushion treemap. |
| FR-VIS-02 | Squarified treemap layout with cushion shading (light from the top-left). Implemented from the published algorithms. WinDirStat's GPL source code must not be copied. |
| FR-VIS-03 | Color by category (default) or by file type. |
| FR-VIS-04 | Click selects, double-click zooms into folders, breadcrumb and Zoom out navigate back. |
| FR-VIS-05 | Hover tooltip with name, size, path, and category. |
| FR-VIS-06 | Show free space and unknown space as blocks at the drive root (toggleable). |
| FR-VIS-07 | The treemap re-renders within 500 ms after a resize and stays sharp on high-DPI displays. |
| FR-VIS-08 | The tree grid opens with C: expanded one level, sorted by size on disk descending, and stays responsive with folders containing 100,000+ items. |
| FR-VIS-09 | Every treemap item has an equivalent row in the tree grid. The tree grid is the accessible alternative to the treemap. |

### 10.3 Environment detection (FR-ENV)
| ID | Requirement |
|---|---|
| FR-ENV-01 | Detect: Windows 11 build and version, elevated or not, domain join and domain name, Entra join and tenant name, Intune MDM enrollment, Intune Management Extension, ConfigMgr client and cache location, Patch My PC presence, WSUS configuration, OneDrive accounts and sync folders, FSLogix, virtual desktop agents (Citrix, Azure Virtual Desktop), and other management agents (Tanium, BigFix), the last for attribution only. |
| FR-ENV-02 | Identify the **interactive user** and detect over-the-shoulder elevation. Show the banner described in J2. |
| FR-ENV-03 | When elevated, list all user profiles. Never treat the elevated admin's own profile as "the user" when it differs from the interactive user. |
| FR-ENV-04 | Detection never fails the app. Each check is independent, and an unknown result is shown as "Not detected". |

### 10.4 Rules and the reclaim plan (FR-PLN)
| ID | Requirement |
|---|---|
| FR-PLN-01 | Rules are built-in data (a catalog), not ad-hoc code. Optional IT custom rules may be added by policy (limited to safe action types). |
| FR-PLN-02 | Evaluate all rules after each scan and produce findings with status: *Available*, *Needs administrator*, *Blocked* (precondition), *Disabled by policy*, *Not applicable*, or *Nothing found*. |
| FR-PLN-03 | Estimates come from the scan data where possible. If the data is unavailable (unreadable folder, API-only content), show "Size unknown". |
| FR-PLN-04 | Group findings by safety level as described in SCR-03. |
| FR-PLN-05 | `Safe` findings are preselected unless the rule says otherwise or policy forces them off. `Review` and `Advanced` findings are never preselected. |
| FR-PLN-06 | `Review` findings that list individual items allow per-item selection. |
| FR-PLN-07 | Preconditions (e.g. "Teams must be closed") are checked at evaluation and again immediately before execution. |
| FR-PLN-08 | User exclusions remove matching items from all findings. |
| FR-PLN-09 | Each finding provides What / Why safe / What happens text, plus "owned by" for IT-managed content. |

### 10.5 Cleaning (FR-CLN)
| ID | Requirement |
|---|---|
| FR-CLN-01 | Nothing is deleted without the Confirm screen. |
| FR-CLN-02 | Actions run one at a time, user-scope actions first, then machine actions, with long-running system tools last. |
| FR-CLN-03 | Bulk cache rules re-enumerate the live file system at execution time using the rule's filters. Item-level rules act only on the exact items the user approved. An item is skipped if it changed since the scan (different size or modified time). |
| FR-CLN-04 | Every path is checked by the central safety guard before deletion (§12). A failed check skips the item and logs the reason. |
| FR-CLN-05 | Files that are locked, in use, or access-denied are skipped and counted, never forced. No take-ownership, no permission changes, no reboot-time deletion. |
| FR-CLN-06 | Personal files (Downloads, large files) go to the Recycle Bin by default. Caches are deleted permanently. Users can change the personal-files default in Settings. |
| FR-CLN-07 | Measure free space before the first action and after the last. |
| FR-CLN-08 | The user can stop after the current item. Remaining actions are marked "Not run". |
| FR-CLN-09 | Only one cleanup can run at a time on the machine. A second instance shows "Another cleanup is in progress". |
| FR-CLN-10 | Results show per-action freed bytes, item counts, and skip reasons. |
| FR-CLN-11 | After cleaning, the scan is marked out of date. Explore shows a banner offering **Scan again**. |
| FR-CLN-12 | Manual **Move to Recycle Bin** in Explore warns for OneDrive files: *"This file is in OneDrive. Deleting it removes it from OneDrive on all your devices. To save space without deleting, use 'Free up space' instead."* |
| FR-CLN-13 | Processes are never killed. If an app must be closed, the user is asked to close it. |

### 10.6 Elevation (FR-ELV)
| ID | Requirement |
|---|---|
| FR-ELV-01 | The app always starts without admin rights and never forces elevation. |
| FR-ELV-02 | **Restart as administrator** relaunches the whole app elevated, for a full scan. |
| FR-ELV-03 | When not elevated, machine actions run through a separate elevated helper. The user sees one UAC prompt per cleanup session. |
| FR-ELV-04 | The elevated helper re-validates every action and path against its own built-in catalog and safety guard. It trusts nothing from the non-elevated process except rule IDs and paths, which it then checks itself. |
| FR-ELV-05 | If UAC is declined, those actions are marked "Not run — administrator approval wasn't given" and appear in the IT handoff card. |
| FR-ELV-06 | Policy can turn off all elevation features. |

### 10.7 Enterprise policy (FR-POL)
| ID | Requirement |
|---|---|
| FR-POL-01 | Read policy from `HKLM\SOFTWARE\Policies\StoragePilot` (values listed in the tech spec). Missing values use defaults. |
| FR-POL-02 | Supported policies: report-only mode, disable elevation, disabled rules, force rules off by default, helpdesk name / URL / phone, space thresholds, stale profile age, protected profiles, ConfigMgr cache minimum age, excluded paths, custom rules file, and allowing command-line cleaning. |
| FR-POL-03 | Show "Managed by your organization" in Settings › About when any policy is set. |
| FR-POL-04 | Policy can never *weaken* the built-in safety guard. Custom rules are still subject to the deny list. |

### 10.8 Reports, history and audit (FR-REP)
| ID | Requirement |
|---|---|
| FR-REP-01 | Export a report as HTML (human-readable, self-contained) and/or JSON (machine-readable). |
| FR-REP-02 | The report contains: computer name, user, OS version, management signals, drive capacity and free space, top 20 folders by size on disk, category totals, findings with estimates and status, and, if a cleanup ran, actions and measured results. |
| FR-REP-03 | **Copy summary** produces a short plain-text summary (under 25 lines) suitable for a ticket. |
| FR-REP-04 | Every cleanup session is written to an audit log: user, elevated or not, actions, paths (per file for Recycle Bin and item-level actions, aggregated for bulk caches), bytes, results, and skip reasons. |
| FR-REP-05 | Machine actions are also audited to `C:\ProgramData\StoragePilot\Audit` so IT can collect them. |
| FR-REP-06 | History lists sessions from the audit log. |

### 10.9 Command line for IT (FR-CLI)
| ID | Requirement |
|---|---|
| FR-CLI-01 | `--report <folder> [--format json|html|both] [--threshold-percent N]` scans silently and writes a report. No UI is shown. |
| FR-CLI-02 | `--clean --rules safe [--dry-run] --output <folder>` runs only `Safe` rules that are applicable without user input. It requires policy `AllowCliClean = 1`, and the process must be elevated for machine rules. |
| FR-CLI-03 | Exit codes: 0 success, 1 error, 2 invalid arguments, 3 blocked by policy, 4 free space below threshold (report mode). |
| FR-CLI-04 | `--version` writes the version to a file next to the output, or exits 0. No console is guaranteed because it is a Windows app. |

---

## 11. Cleanup catalog v1

This is the complete list of rules for v1. **No other rules may be added without updating both specs.** The exact paths, filters and parameters are in TECHNICAL_SPEC §13.

### 11.1 User rules (run as the signed-in user; no admin needed)
| Rule ID | Title (UI) | What it cleans | Safety | Preselected | Deletion | All profiles when elevated |
|---|---|---|---|---|---|---|
| `user.temp` | Your temporary files | Files in your Temp folder older than 2 days | Safe | Yes | Permanent | Yes |
| `user.crash-dumps` | App crash dumps | `.dmp` files apps wrote when they crashed | Safe | Yes | Permanent | Yes |
| `user.error-reports` | Your Windows error reports | Queued and archived error reports | Safe | Yes | Permanent | Yes |
| `user.edge-cache` | Microsoft Edge cache | Edge's cached web content for all Edge profiles (no history, passwords or cookies) | Safe | Yes | Permanent | Yes |
| `user.chrome-cache` | Google Chrome cache | Same as Edge, for Chrome | Safe | Yes | Permanent | Yes |
| `user.teams-cache` | Microsoft Teams cache | Cache of the new Teams app. Requires Teams to be closed. | Safe | Yes | Permanent | Yes |
| `user.teams-classic` | Classic Teams leftovers | Data from the retired classic Teams app. Requires classic Teams to be closed. | Safe | Yes | Permanent | Yes |
| `user.shader-cache` | Graphics shader caches | DirectX, NVIDIA and AMD shader caches. Rebuilt automatically. | Safe | Yes | Permanent | Yes |
| `user.recycle-bin` | Your Recycle Bin | Items you already deleted on C: | Review | No | Permanent (empty) | No |
| `user.downloads-installers` | Old installers and archives in Downloads | `.exe .msi .msix .zip .iso .7z .rar .cab` and similar files older than 30 days | Review | No | Recycle Bin | No |
| `user.large-files` | Large files in your profile | Files of 1 GB or more in your profile (excluding OneDrive, mail and virtual disks, which have their own items) | Review | No | Recycle Bin | No |
| `user.old-outlook-ost` | Old Outlook offline files | `.ost` files not modified in 30+ days (left over from old profiles or mailboxes) | Review | No | Permanent | No |
| `user.dev-caches` | Developer package caches | npm, NuGet, pip, Yarn and Gradle caches. Re-downloaded when needed. | Review | No | Permanent | No |
| `user.onedrive-free-up-space` | Free up OneDrive space | Makes downloaded OneDrive files not opened for 30+ days "online-only". Nothing is deleted. | Review | No | n/a (OneDrive) | No |

### 11.2 Machine rules (administrator needed)
| Rule ID | Title (UI) | What it cleans / how | Safety | Preselected | Condition |
|---|---|---|---|---|---|
| `machine.windows-temp` | Windows temporary files | `C:\Windows\Temp` files older than 7 days | Safe | Yes | — |
| `machine.error-reports` | System error reports | Machine-wide Windows Error Reporting queue and archive | Safe | Yes | — |
| `machine.windows-update-cache` | Windows Update download cache | Downloaded update files. Update services are stopped briefly and restarted. | Safe | Yes | Not while updates are installing or a restart is pending |
| `machine.delivery-optimization` | Delivery Optimization cache | Peer-to-peer update cache, via Windows' own cmdlet | Safe | Yes | — |
| `machine.cbs-logs` | Old servicing logs | `C:\Windows\Logs\CBS` archives and persisted logs older than 14 days | Safe | Yes | — |
| `machine.configmgr-cache` | Configuration Manager cache (unused content) | Cache items unused for 7+ days and not in use, removed **through the ConfigMgr client API** | Safe | Yes | ConfigMgr client present |
| `machine.memory-dumps` | System memory dumps | `MEMORY.DMP`, minidumps, live kernel reports. *Your IT team may need these if you have an open ticket about crashes.* | Review | No | — |
| `machine.previous-windows` | Previous Windows installation | `Windows.old` and setup leftovers, via Windows Disk Cleanup. *Removes the ability to go back to the previous Windows version.* | Review | No | Any of these folders exist |
| `machine.setup-leftovers` | Leftover setup and driver folders | Per-folder choice: `C:\$GetCurrent`, `C:\$SysReset`, `C:\NVIDIA`, `C:\AMD`, `C:\SWSetup` | Review | No | Folder exists |
| `machine.office-update-downloads` | Office update downloads | Staged Microsoft 365 Apps update files older than 7 days | Advanced | No | Office update client not running |
| `machine.intune-leftovers` | Intune app install leftovers | IMECache and IME content Incoming / Staging files older than 7 days | Advanced | No | Intune Management Extension present and no install running |
| `machine.patchmypc-logs` | Old Patch My PC logs | Patch My PC client logs older than 60 days | Advanced | No | Patch My PC detected |
| `machine.component-store` | Windows component store cleanup | Runs Windows' DISM component cleanup (no `/ResetBase`). 10–30 minutes. | Advanced | No | — |
| `machine.driver-packages` | Old driver packages | Old versions of drivers, via Windows Disk Cleanup | Advanced | No | — |
| `machine.stale-profiles` | Unused user profiles | Profiles not used for 90+ days, removed through Windows' profile API. Per-profile choice and typed confirmation. **Personal data in those profiles is deleted.** | Advanced | No | Elevated, eligible profiles exist |

### 11.3 Info-only findings ("Explains your space")
| Rule ID | Title | Explanation and guidance |
|---|---|---|
| `info.hibernation` | Hibernation file | `hiberfil.sys` lets your PC hibernate and start fast. Its size is set by your IT power policy. |
| `info.pagefile` | Page file and swap file | `pagefile.sys` / `swapfile.sys` are used by Windows memory management. Don't delete them. |
| `info.system-restore` | System protection and shadow copies | Restore points and shadow copies live in a protected folder. Managed by Windows and IT. |
| `info.unaccounted` | Space we couldn't see | Explains unaccounted space (NTFS metadata, shadow copies, unreadable folders) and suggests **Restart as administrator** to see more. |
| `info.installer-cache` | Windows Installer cache | `C:\Windows\Installer` is needed to repair, update and uninstall apps. **Never delete it.** |
| `info.package-cache` | App package cache | `C:\ProgramData\Package Cache` is needed to repair and uninstall apps. **Never delete it.** |
| `info.winsxs` | Windows component store | Shows WinSxS's true size (hard links counted once). Points to `machine.component-store`. |
| `info.outlook-active` | Outlook offline mailbox | Your active `.ost` file(s). Guidance: reduce *"Download email for the past"* in Outlook account settings if your IT allows it. |
| `info.virtual-disks` | Virtual disks | WSL, Docker and Hyper-V disk files (`.vhdx`, `.vhd`, `.vmdk`). Guidance on compacting through the owning tool. |
| `info.onedrive-pinned` | OneDrive files kept on this device | Files marked "Always keep on this device". Guidance on changing that in File Explorer. |
| `info.managed-content` | IT-managed software content | Sizes of the ConfigMgr cache, Intune content, Windows Update data, and Patch My PC, Tanium and BigFix folders when found. Names the tool that owns each. |
| `info.other-profiles` | Other people's profiles | When not elevated: other profiles exist but can't be measured. |
| `info.fslogix` | Profile container in use | FSLogix detected: your profile lives in a container, so profile cleanup affects the container, not C: directly. |
| `info.reserved-storage` | Reserved storage | Windows reserves space for updates. It's managed by Windows. |

### 11.4 How Patch My PC and other IT tools fit in
Patch My PC publishes third-party application updates through the organization's existing channels: **ConfigMgr** (content lands in `ccmcache`), **Intune** (content lands in IME Incoming / Staging and `C:\Windows\IMECache`), and **WSUS / Windows Update** (content lands in `SoftwareDistribution\Download`). The Patch My PC client itself keeps logs and settings in `C:\ProgramData\PatchMyPC` and writes some logs to `C:\Windows\CCM\Logs` (`PatchMyPC-*.log`).

Storage Pilot therefore:
- Detects Patch My PC and shows it in **This PC** and in the IT-managed content explanation.
- Reclaims Patch My PC-delivered content through `machine.configmgr-cache`, `machine.intune-leftovers` and `machine.windows-update-cache`, each using the owning tool's supported method.
- Offers `machine.patchmypc-logs` (Advanced, off by default) for old logs only.
- In the ConfigMgr finding details, shows the main installer file name in each eligible cache item (e.g. `GoogleChromeStandaloneEnterprise64.msi`). This helps technicians recognize third-party update content.

---

## 12. What Storage Pilot never touches

### 12.1 Never cleaned by any rule or action
- `C:\Windows` and everything in it, **except** these specific locations: `C:\Windows\Temp`, `C:\Windows\SoftwareDistribution\Download`, `C:\Windows\Logs\CBS`, `C:\Windows\Minidump`, `C:\Windows\LiveKernelReports`, `C:\Windows\MEMORY.DMP`, `C:\Windows\IMECache`, and the content that Windows' own tools clean (ConfigMgr API, Delivery Optimization cmdlet, DISM, Disk Cleanup).
- `C:\Windows\Installer`, `C:\Windows\WinSxS` (directly), `C:\Windows\System32`, the driver store, and the Prefetch folder.
- `C:\Program Files` and `C:\Program Files (x86)`, **except** the IME Incoming / Staging folders and the Office update download folder named in rules.
- `C:\ProgramData`, **except** the Windows Error Reporting folders and the Patch My PC logs folder named in rules. `C:\ProgramData\Package Cache` is always protected.
- Security product folders (Defender, CrowdStrike, SentinelOne, Zscaler, and others), even their caches.
- User credential, key and certificate stores (`AppData\Roaming\Microsoft\Protect`, `Credentials`, `SystemCertificates`, `Vault`).
- Outlook `.pst` files (local mail archives), Office upload cache (`OfficeFileCache`), and anything inside a OneDrive folder (except "free up space", which deletes nothing).
- `pagefile.sys`, `hiberfil.sys`, `swapfile.sys`, boot files, `System Volume Information`, `$Recycle.Bin` (only through the Windows API), `Recovery`, and `C:\Users\Default`.
- Other users' **personal** files (Downloads, Documents, large files). Only their caches, when elevated.

### 12.2 Manual "Move to Recycle Bin" in Explore
Allowed only for:
- Files and folders inside a user profile (`C:\Users\<name>\…`), excluding the protected stores listed above. Without elevation, only the interactive user's own profile is allowed. Inside `AppData`, only items **inside** `Local`, `Roaming` or `LocalLow` (not those folders themselves, and not the `Local\Temp` folder itself), never the areas Windows manages (`…\Microsoft\Windows` and `Local\Packages`, which holds Store apps and WSL distros), and the confirmation adds: *"This is app data. The app that owns it may lose its settings or data, or stop working until you reinstall it. You can restore it from the Recycle Bin."*
- Top-level folders directly under `C:\` that are **not** Windows, program, system or setup folders (for example `C:\Temp` or `C:\Data`), and their contents.

Everything else shows the menu item disabled, and its tooltip says why (for example "Not available: Windows or an app manages this location.").

If Windows Defender's Controlled folder access blocks a move, the message says so and suggests allowing Storage Pilot in Windows Security or moving the item in File Explorer. If Windows reports an error but the item did reach the Recycle Bin, it counts as moved.

---

## 13. Enterprise features summary

| Feature | Description |
|---|---|
| Environment card | Shows how the PC is managed (domain, Entra, Intune, ConfigMgr, Patch My PC, WSUS, VDI, FSLogix). |
| IT-managed content | Recognized, attributed, and cleaned only through supported tool mechanisms. |
| Over-the-shoulder aware | Correct target profile when a helpdesk admin elevates with a different account. |
| All-profile cache cleanup | When elevated, cleans caches (never personal files) in every profile. |
| Stale profiles | Elevated removal of unused profiles through the Windows profile API. |
| Helpdesk handoff | **Copy summary** and **Open helpdesk page**, with name, URL and phone from policy. |
| Policy | Registry-based (`HKLM\SOFTWARE\Policies\StoragePilot`). An ADMX template is a later deliverable. |
| Audit | Per-session audit logs per user, and machine-level audit in ProgramData. |
| CLI | Silent JSON / HTML report and policy-gated safe cleanup, for Intune Remediations, ConfigMgr scripts, or Patch My PC custom apps. |
| No network | Nothing leaves the device. |

---

## 14. UX writing guidelines

- Talk to the user as "you"; the app is "Storage Pilot". Never write "the user".
- Use plain words: "temporary files", not "transient data"; "cache", explained once as "copies apps keep to load faster".
- Every size uses the Explorer format: `0 bytes`, `512 bytes`, `4.0 KB`, `820 MB`, `12.4 GB`, `1.2 TB` (one decimal for KB and above under 100, no decimals at 100 or more: `128 GB`).
- Never say "safe" for `Review` or `Advanced` items. Use "Usually safe — review first" or state the consequence.
- Error messages say what happened and what to do: "Some files were in use and were skipped. Close open apps and try again."
- Never blame the user. Never use exclamation marks in warnings.
- Titles use sentence case ("Old installers and archives in Downloads").

---

## 15. Accessibility

- Full keyboard operation: Tab order follows the visual order, Enter activates, Space toggles checkboxes, arrow keys navigate the tree, F6 cycles the Explore panes, Ctrl+F focuses search, and Esc closes panels and dialogs.
- Every interactive element has an accessible name (`AutomationProperties.Name`). Sizes are read as "2.4 gigabytes".
- Respect Windows high contrast. In high contrast, use system colors. The treemap uses system colors for the selection outline, and the tree grid remains the accessible alternative.
- Color is never the only signal. Safety chips have text, and blocked rows have an icon and text.
- Text scales with Windows text-size settings up to 200% without clipped controls.
- Minimum contrast ratio of 4.5:1 for text.

---

## 16. Non-functional requirements

| ID | Requirement | Target |
|---|---|---|
| NFR-01 | Scan speed (NVMe SSD, 1M files, not elevated) | ≤ 60 s |
| NFR-02 | Memory use for a 2M-file scan | ≤ 600 MB working set |
| NFR-03 | UI responsiveness | No UI freeze over 200 ms during scan, render or cleanup |
| NFR-04 | Treemap render (1920×1080, 1M files) | ≤ 500 ms |
| NFR-05 | App startup to Home screen | ≤ 2 s |
| NFR-06 | Network access | None, ever |
| NFR-07 | Admin rights | Never required to start. Manifest `asInvoker`. |
| NFR-08 | Locale | Runs correctly on any Windows display language. The UI is English in v1. Never parses localized tool output. |
| NFR-09 | Reliability | A crash during cleanup never leaves services stopped or registry flags set (cleanup in `finally`). |
| NFR-10 | Packaging | Self-contained, single-file, code-signed exe. Deployable through Intune, ConfigMgr, or Patch My PC custom apps. |
| NFR-11 | Logging | Rolling app logs (14 days) plus audit logs. No personal file contents are ever logged. |
| NFR-12 | Security | The elevated helper accepts only rule IDs and paths, re-validates both, and never runs commands from data. |

---

## 17. Release scope

### v1.0 (MVP) includes
All of §9 screens; §10 requirements except FR-CLI-02 (CLI clean) and FR-POL custom rules; the full §11 catalog; policy (all values except `CustomRulesFile` and `AllowCliClean`); and the CLI report mode.

### v1.1
CLI clean mode, custom rules file, ADMX/ADML templates, and duplicate-file finder (user profile, ≥ 50 MB, never hydrating cloud files).

### Later
Tray low-space notifications, scheduled scans, refreshing a single folder in Explore, a sunburst view, and localization.

---

## 18. End-to-end acceptance criteria

The product is accepted for v1.0 when all of these pass on a clean Windows 11 24H2 or 25H2 VM (domain-joined test VM with the ConfigMgr client, plus a standalone VM):

1. A standard user can complete J1 end-to-end. Measured free space increases and nothing outside the selected findings is deleted (verified with a before/after file list diff of a seeded VM).
2. The scan never follows a junction loop (`C:\Users\test\loop` → `C:\Users\test`) and finishes.
3. Hard links: a 100 MB file with 3 hard links in different folders adds 100 MB to the C: total, not 300 MB.
4. OneDrive online-only files show 0 size on disk, and the scan triggers no downloads (verified in the OneDrive activity center).
5. A file in use (opened with an exclusive lock) inside `%TEMP%` is skipped and reported as "in use". The action still succeeds for other files.
6. With Teams running, `user.teams-cache` shows Blocked. After closing Teams, Retry makes it available.
7. Elevated from a different admin account: the banner appears, and `user.downloads-installers` targets the interactive user's Downloads folder, not the admin's.
8. Declining UAC marks machine actions "Not run" and lists them in the IT handoff card.
9. Report-only policy hides **Clean selected** and still allows **Export report**.
10. `machine.configmgr-cache` removes only unreferenced items older than the threshold, through the client API. The ConfigMgr client still installs a deployment afterward (re-downloads content).
11. `machine.windows-update-cache` leaves `wuauserv` and `bits` in their original state even if deletion throws (fault injection test).
12. Explore: clicking a treemap block selects the same item in the tree and vice versa. Double-click zooms. Resizing re-renders within 500 ms.
13. The CLI report writes valid JSON and returns exit code 4 when below the threshold.
14. No outbound network connections during a full session (verified with a firewall log or Process Monitor).

---

## 19. Open questions (for product owner)

1. **Distribution:** Intune Win32 app, ConfigMgr application, or a Patch My PC custom app? This affects installer type (MSI vs. EXE). **Decided:** all three, from the same install and uninstall PowerShell scripts that copy the exe and add a Start menu shortcut. No MSI in v1 (TECHNICAL_SPEC §25.3).
2. **Code-signing certificate:** which certificate signs releases, given WDAC/AppLocker environments?
3. **Branding:** final icon, colors and app name casing ("Storage Pilot" in the UI, "StoragePilot" for files and folders).
4. **Default thresholds:** confirm temp age (2 days), Downloads age (30 days), stale profile age (90 days), and ConfigMgr cache age (7 days).
5. **Recycle Bin rule preselection:** keep it off by default in corporate builds?
6. **CLI clean:** should v1.1 support unattended cleanup at all, or remain report-only?
7. **Helpdesk handoff:** is a URL enough, or should the app open a pre-filled email (`mailto:`)?
