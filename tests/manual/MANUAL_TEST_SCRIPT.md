# Storage Pilot 1.0 manual test script

Source: FUNCTIONAL_SPEC §18 (acceptance criteria), TECHNICAL_SPEC §22.5 (layout), §22.6 (performance log lines), §23 Phase 10 (carried-over checks, display checks). Every expected result below comes from those documents. Steps marked `TODO (lab owner):` need a decision from whoever runs that VM lab.

---

## 1. How to use this script

- **Who runs it:** a human tester, on the disposable VMs listed in section 2 only. **Never** run cleaning, `Seed-TestData.ps1`, or the elevated steps on a development PC or a daily-use PC.
- **Result codes:**
  - `PASS`: every expected result of the procedure was observed.
  - `FAIL`: at least one expected result was not observed. Record the notes and the log file name.
  - `N/A` with a reason: the check does not apply to that VM. Write the reason in **Notes**.
- **Every result row records** the date (`YYYY-MM-DD`) and the tester's initials.
- A criterion passes only when **every** row it applies to is `PASS`.

---

## 2. Test machines

Acceptance (FUNCTIONAL_SPEC §18) is run on a clean Windows 11 24H2 or 25H2 VM.

| VM | Windows | What the VM has |
|---|---|---|
| VM 1 | Windows 11 25H2, standalone | Local standard account and local admin account. No management agents. |
| VM 2 | Windows 11 24H2, domain-joined | ConfigMgr client, and Patch My PC-published content in `C:\Windows\ccmcache`. Standard account and admin account. |
| VM 3 | Windows 11, Intune-enrolled | Intune Management Extension (IME). Standard account and admin account. |
| VM 4 | Windows 11 on ARM64 (device or VM) | Standard account. Used for the ARM64 build. |

**Display modes.** Run each VM in each mode:

1. Light theme.
2. Dark theme.
3. A high-contrast theme (Windows contrast theme).
4. 200% text size (Settings › Accessibility › Text size).

Record the mode in the **Display mode** column of each result table. The result table has one row per VM that the criterion applies to, so the same VM is recorded once per mode it was run in (add rows as needed).

**VM setup (once per VM, before the first checkpoint):**
- Accounts: a standard account (Dana in the journeys) and an administrator account (Sam). On VM 1 create them in Settings › Accounts › Other users; on VM 2 and VM 3 use a domain or Entra standard account plus an admin account.
- Microsoft Teams: install the Microsoft Teams (work or school) client and sign in once as Dana, so its cache folder exists.
- OneDrive: sign in to OneDrive as Dana with a test work or school account and add at least ten files, some of 100 MB or more.

---

## 3. Before each VM run

1. Take a VM checkpoint. Name it with the VM and the date.
2. Open PowerShell as a standard user on the VM. Set the test flag and seed the data:

   ```powershell
   $env:SP_TEST_VM = '1'
   .\tests\manual\Seed-TestData.ps1
   ```

   `Seed-TestData.ps1` refuses to run unless `SP_TEST_VM` equals `1`. It writes `before.csv` (every file path and size under `C:\Users`) to `C:\SP-Test` by default. It also starts a holder process that keeps `%TEMP%\sp-locked.tmp` open for two hours.
3. Copy the published `StoragePilot.exe` (`artifacts\win-x64` or `artifacts\win-arm64`) to `C:\SP-Bin\StoragePilot.exe` on the VM. Keep it outside `C:\Users`, so the before/after diff is not affected.
4. Run the procedures in sections 4 to 7.
5. After the run, restore the checkpoint.

---

## 4. Acceptance criteria

Each criterion is quoted from FUNCTIONAL_SPEC §18, in its order.

### AC-01

> A standard user can complete J1 end-to-end. Measured free space increases and nothing outside the selected findings is deleted (verified with a before/after file list diff of a seeded VM).

**Setup**
- VM seeded as in section 3. Standard user account (Dana in the spec's journeys) signed in.
- Note the free space of `C:` from File Explorer (Properties), before the scan.
- The after-cleanup file list comes from the same script: `.\tests\manual\Seed-TestData.ps1 -SnapshotOnly` (with `SP_TEST_VM=1`) seeds nothing and writes `C:\SP-Test\after.csv` with the same walk and columns as `before.csv`.

**Steps**
1. Sign in as the standard user. Do not elevate.
2. Start **Storage Pilot** from the Start menu.
3. On **Home**, read the drive card (the usage bar and the free-space status text).
4. Click **Analyze**.
5. Wait until the **Clean up** page appears.
6. Read the header ("Selected: …"). Check that the recommended items are preselected.
7. Open the section **Review**. Tick **Old installers and archives in Downloads**.
8. Leave the items marked **Needs administrator** unticked.
9. Click **Clean selected**.
10. On the confirmation dialog, read the grouped list, then click **Clean**.
11. If an item shows "Close Microsoft Teams to clean this", close Teams from its own window, then click **Retry**.
12. Wait for **Results**.
13. Read the **Before** and **After** bars and the headline ("Free space went from … to … (+…)").
14. Run `.\tests\manual\Seed-TestData.ps1 -SnapshotOnly`, then list the removed files:

    ```powershell
    Compare-Object (Import-Csv C:\SP-Test\before.csv) (Import-Csv C:\SP-Test\after.csv) -Property FullName |
        Where-Object SideIndicator -eq '<=' | Select-Object -ExpandProperty FullName
    ```

**Expected**
- The **After** bar shows more free space than the **Before** bar, and the headline reads "Free space went from … to … (+…)". The caption "Other apps also write to C:, so measured results can differ slightly." appears only when the measured gain differs by more than 10% from what the actions freed (Recycle Bin moves not counted).
- Every path that disappeared from `before.csv` lies inside a finding that was selected in steps 6 and 7.
- The seeded old installers in Downloads are gone from Downloads. They are in the Recycle Bin (they are not deleted permanently).
- The seeded old temp files (`sp-old-*.tmp`) are gone.
- These survive: the fresh temp files (`sp-fresh-*.tmp`), `sp-locked.tmp`, both hard-link copies in Downloads and Desktop, `Videos\SP-big.mp4`, and the `loop` junction.
- No file under `C:\Windows` was removed.

**Automated coverage:** `tests/manual/Run-J1InContainer.ps1` covers the deletion diff of J1 only. The screens (Confirm, Progress, Results) still need a VM.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-02

> The scan never follows a junction loop (`C:\Users\test\loop` → `C:\Users\test`) and finishes.

**Setup**
- VM seeded as in section 3. The seed creates the junction `%USERPROFILE%\loop` that points to `%USERPROFILE%`.

**Steps**
1. Start Storage Pilot. Click **Analyze**.
2. Wait for the scan to finish. The screen moves to the **Clean up** page.
3. Click **Explore**.
4. In the folder tree, open `C: › Users › <your user> › loop`.

**Expected**
- The scan finishes, and the progress reaches its end (the **Clean up** page appears).
- The `loop` item shows a link icon and the text "Link — not followed".
- The folder `loop` is not expanded into the user profile.

**Automated coverage:** None.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-03

> Hard links: a 100 MB file with 3 hard links in different folders adds 100 MB to the C: total, not 300 MB.

**Setup**
- Before running `Seed-TestData.ps1`, note the used space of `C:` (File Explorer › This PC › `C:` › Properties › Used space).

**Steps**
1. Run `Seed-TestData.ps1` (section 3). It creates `Documents\SP-Shared\big.bin` (100 MB) and two hard links to it, in `Downloads` and in `Desktop`.
2. Note the used space of `C:` again (Properties).
3. Subtract the first value from the second.

**Expected**
- The difference is about 100 MB, not about 300 MB.

**Automated coverage:** None.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-04

> OneDrive online-only files show 0 size on disk, and the scan triggers no downloads (verified in the OneDrive activity center).

**Setup**
- A signed-in OneDrive account with Files On-Demand turned on, and at least one file that is online-only (not stored on the PC).
- Make at least five large files online-only: in File Explorer, right-click each one in the OneDrive folder and choose **Free up space** (its status icon becomes a cloud).
- Open the OneDrive activity center before the scan.

**Steps**
1. Start Storage Pilot. Click **Analyze**. Wait for the scan to finish.
2. Click **Explore**.
3. Find the online-only file in the folder tree (in the OneDrive folder).
4. Read its **Size on disk** value.
5. Open the OneDrive activity center and check the list of transfers.

**Expected**
- The online-only file shows 0 for **Size on disk**.
- The OneDrive activity center shows no download started during the Storage Pilot scan.

**Automated coverage:** None.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-05

> A file in use (opened with an exclusive lock) inside `%TEMP%` is skipped and reported as "in use". The action still succeeds for other files.

**Setup**
- VM seeded as in section 3. The seed holds `%TEMP%\sp-locked.tmp` open with `FileShare.None` for two hours.

**Steps**
1. Start Storage Pilot. Click **Analyze**. Wait for the **Clean up** page.
2. Make sure the temp files item is selected (it is recommended).
3. Click **Clean selected**, then **Clean**.
4. Wait for **Results**.
5. On the Results page, expand the skipped items of the temp files action.

**Expected**
- `sp-locked.tmp` is not deleted.
- The action row reads "Skipped: 1 in use" (or a higher count), in words, never a code name such as "InUse".
- The other temp files of that action are deleted, and the action is shown as done.
- The **Progress** screen does not stop because of the skipped file. The skip is counted, not shown as an error.

**Automated coverage:** None.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-06

> With Teams running, `user.teams-cache` shows Blocked. After closing Teams, Retry makes it available.

**Setup**
- Microsoft Teams installed and its cache present (section 2, VM setup).

**Steps**
1. Start Microsoft Teams and leave it running.
2. Start Storage Pilot. Click **Analyze**. Wait for the **Clean up** page.
3. Find the Teams cache row. Read its chip and reason text.
4. Close Teams from its own window or from its tray menu. Do not use Task Manager.
5. In Storage Pilot, click **Retry** on the Teams cache row.

**Expected**
- Before step 4: the Teams cache row shows the chip **Blocked** and the text "Close Microsoft Teams, then click Retry."
- Before step 4: the row's checkbox is disabled.
- After step 5: the **Blocked** chip is gone and the row can be selected.

**Automated coverage:** None.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-07

> Elevated from a different admin account: the banner appears, and `user.downloads-installers` targets the interactive user's Downloads folder, not the admin's.

**Setup**
- Two accounts on the VM: a standard user (the interactive user, Dana in the spec's journeys) and a different admin account (`adm-sam` in the spec's journeys).
- Dana has old installers in her Downloads folder (seeded by `Seed-TestData.ps1` in her profile).
- The accounts from section 2 (VM setup).

**Steps**
1. Sign in as the standard user (Dana). Start Storage Pilot.
2. Click **Restart as administrator**. Read the dialog ("Storage Pilot will close and reopen with administrator rights. Your current scan will be lost."). Click **OK**.
3. At the Windows UAC prompt, the tester enters the credentials of the admin account, personally.
4. After the app restarts, read the banner on **Home**.
5. Click **Analyze**. Wait for the **Clean up** page.
6. Open **Review**, then **Details** on **Old installers and archives in Downloads**.
7. Read the item list paths.

**Expected**
- The banner reads: "Running as CONTOSO\adm-sam. Signed-in user: CONTOSO\dana. Cleanups of personal files target Dana's profile only." (Use the names of the test accounts on the VM.)
- Every path in the item list is under the interactive user's Downloads folder (`C:\Users\<standard user>\Downloads`). None is under the admin account's profile.

**Automated coverage:** None.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |

### AC-08

> Declining UAC marks machine actions "Not run" and lists them in the IT handoff card.

**Setup**
- Standard user signed in. Not elevated.

**Steps**
1. Start Storage Pilot. Click **Analyze**. Wait for the **Clean up** page.
2. Find an item with the chip **Needs administrator** (for example **Windows Update download cache**). Tick it.
3. Click **Clean selected**, then **Clean**.
4. At the Windows UAC prompt, click **No**.
5. Wait for **Results**.
6. Read the IT handoff card ("Some items need an administrator. Contact …").

**Expected**
- The machine action shows the status **Not run** with the message "Administrator approval wasn't given."
- The dialog or message reads: "Administrator approval wasn't given, so N items were skipped. You can ask your IT team about them."
- The card lists the skipped items and shows **Copy summary**.
- **Open helpdesk page** is shown only when the policy sets `HelpdeskUrl`.

**Automated coverage:** None on a VM. Phase 8 worker refusals are covered by `tests/manual/Run-WorkerInContainer.ps1` (not the UAC prompt, which needs a desktop).

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-09

> Report-only policy hides **Clean selected** and still allows **Export report**.

**Setup**
- As an administrator on the VM, the tester sets the policy value `HKLM\SOFTWARE\Policies\StoragePilot`, DWORD `ReportOnly` = `1`. Remove it after the run (or restore the checkpoint).

**Steps**
1. Start Storage Pilot. Click **Analyze**. Wait for the **Clean up** page.
2. Read the banner at the top of the page.
3. Look for the button **Clean selected**.
4. Look at the finding checkboxes.
5. On the **Clean up** page, click **Export report**. In the save dialog, keep the default file name and click **Save**.

**Expected**
- The banner reads: "Your organization turned off cleaning on this PC. Storage Pilot shows what uses space, but it doesn't remove anything."
- **Clean selected** is not shown.
- The finding checkboxes are disabled.
- **Export report** is shown and saves a file `report-<COMPUTERNAME>-<yyyyMMdd-HHmmss>.html`.

**Automated coverage:** `tests/manual/Run-J1InContainer.ps1 -ReportOnly` covers that no files are removed. The hidden button still needs a VM.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-10

> `machine.configmgr-cache` removes only unreferenced items older than the threshold, through the client API. The ConfigMgr client still installs a deployment afterward (re-downloads content).

**Setup**
- **VM 2 only** (domain-joined, ConfigMgr client, Patch My PC content in `ccmcache`).
- `TODO (lab owner):` how to produce cache items older than the threshold, and how to tell which items the client references. The tester records the method in **Notes**. Keep a copy of the list of `ccmcache` items (name, size, date) before the run.
- `TODO (lab owner):` the test deployment to install afterward, and how to start it (for example Software Center).

**Steps**
1. Start Storage Pilot. Click **Restart as administrator**, then **OK**. Approve the UAC prompt.
2. Click **Analyze**. Wait for the **Clean up** page.
3. Tick **Configuration Manager cache (unused content)**.
4. Click **Clean selected**, then **Clean**. Approve the Windows administrator prompt once.
5. Wait for **Results**.
6. Compare the `ccmcache` item list with the list from Setup.
7. Install the test deployment through the ConfigMgr client (`TODO (lab owner)`: tool and deployment name).

**Expected**
- The action shows the way it is cleaned as "Removed through the Configuration Manager client". It is not deleted by a file operation.
- Only items that are not referenced and older than 7 days (the default) are removed.
- Referenced items and items newer than the threshold are still there.
- The deployment installs in step 7, and the client downloads its content again.

**Automated coverage:** None.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 2 | | | | | |

### AC-11

> `machine.windows-update-cache` leaves `wuauserv` and `bits` in their original state even if deletion throws (fault injection test).

**Setup**
- Administrator session on VM 1.
- Record the state of the services before the run (PowerShell):

  ```powershell
  Get-Service -Name wuauserv, bits | Select-Object Name, Status, StartType
  ```

**Steps**
1. Start Storage Pilot as administrator (**Restart as administrator**, then **OK**, and approve the UAC prompt).
2. Click **Analyze**. Tick **Windows Update download cache** on the **Clean up** page (it is shown as **Needs administrator** and is already elevated here).
3. Click **Clean selected**, then **Clean**. Wait for **Results**.
4. Record the services again with the command from Setup.

**Expected**
- Both services have the same **Status** and **StartType** as before the run.
- The fault injection (deletion throws) is covered by automated tests only. A VM run does not inject a fault.

**Automated coverage:** `tests/manual/Run-WorkerInContainer.ps1` and the `WindowsUpdateCacheExecutor` fault-injection tests.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-12

> Explore: clicking a treemap block selects the same item in the tree and vice versa. Double-click zooms. Resizing re-renders within 500 ms.

**Setup**
- A completed scan. Click **Explore**.

**Steps**
1. Click a large block in the treemap. Read the tree.
2. Click a row in the folder tree. Read the treemap.
3. Double-click a folder block in the treemap.
4. Read the breadcrumb. Click **Zoom out**.
5. Drag the window edge to resize the window. Note the time the new layout appears (stopwatch or screen recording).
6. Open the app log (**Settings** › **Privacy** › **Open log folder**, file `app-*.log`) and read the line `Treemap drawn in … ms` written after the resize.

The time to compare with 500 ms is the `Treemap drawn in … ms` line written after the resize.

**Expected**
- Step 1: the same item is selected in the folder tree, and the tree scrolls to it. A selection outline is drawn on the treemap.
- Step 2: the same item is selected in the treemap.
- Step 3: the treemap zooms into the folder. The breadcrumb shows the folder path.
- Step 4: the view returns to the parent folder.
- Step 5 and 6: the re-render takes 500 ms or less.

**Automated coverage:** None.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-13

> The CLI report writes valid JSON and returns exit code 4 when below the threshold.

**Setup**
- A standard user PowerShell window on the VM (not elevated). The executable is the copy from section 3, or the installed copy in `C:\Program Files\Storage Pilot`.

**Steps**
1. Create the folder for the reports (`C:\SP-Reports`).
2. Run the report command and read its exit code:

   ```powershell
   $p = Start-Process -FilePath '<path to StoragePilot.exe>' -ArgumentList '--report', 'C:\SP-Reports', '--format', 'json' -Wait -PassThru
   $p.ExitCode
   ```
3. Check that the JSON file parses:

   ```powershell
   Get-ChildItem C:\SP-Reports -Filter 'report-*.json' | Get-Content -Raw | ConvertFrom-Json | Out-Null
   ```
4. Run the threshold command. The threshold of 99 is above the free percentage of almost any disk:

   ```powershell
   $p = Start-Process -FilePath '<path to StoragePilot.exe>' -ArgumentList '--report', 'C:\SP-Reports', '--threshold-percent', '99' -Wait -PassThru
   $p.ExitCode
   ```
5. Run the version command. Read `C:\SP-Reports\version.txt`:

   ```powershell
   $p = Start-Process -FilePath '<path to StoragePilot.exe>' -ArgumentList '--version', '--report', 'C:\SP-Reports' -Wait -PassThru
   $p.ExitCode
   ```

**Expected**
- Step 2: exit code `0`. A file `report-<COMPUTERNAME>-<yyyyMMdd-HHmmss>.json` exists in `C:\SP-Reports`.
- Step 3: no error. The JSON parses.
- Step 4: exit code `4`.
- Step 5: exit code `0`. `version.txt` is written.
- No window or text is written to the console. The app is a GUI app.
- Nothing is deleted. The CLI never deletes.

**Automated coverage:** None. Run the exe as described.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### AC-14

> No outbound network connections during a full session (verified with a firewall log or Process Monitor).

**Setup**
- VM with the Storage Pilot exe copied in (section 3).
- Use the rule from TECHNICAL_SPEC §23 (Phase 10, item 10): no TCP connection owned by the process at any sample, and no `System.Net.Http.dll` or `System.Net.Sockets.dll` loaded by the process. A firewall log or Process Monitor is an alternative (FUNCTIONAL_SPEC §18).

**Steps**
1. Start Storage Pilot. Note its process id.
2. Start a sampler. Every 250 ms, run `Get-NetTCPConnection -OwningProcess <id>` and write the results with a timestamp to a file.
3. In the app, run a full session without cleaning: **Analyze**, **Explore**, open a finding's **Details**, and **Export report**.
4. Stop the sampler. Close the app.
5. Check the loaded modules of the process (while it runs) for `System.Net.Http.dll` and `System.Net.Sockets.dll`.

**Expected**
- The sample file has no TCP connection row for the process at any time.
- Neither module is loaded.

**Automated coverage:** None on the VM. The development PC check is a separate task (TECHNICAL_SPEC §23, item 10).

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| Development PC | Dark | PASS | 2026-11-23 | Claude (orchestrator) | Debug build; 81 samples over a full session (scan, Details, Explore, Settings, History, Export report): no TCP connection or UDP socket owned by the process. `System.Net.Http.dll` and `System.Net.Sockets.dll` not loaded. WPF itself loads `System.Net.Requests`, `System.Net.WebClient`, `System.Net.Primitives` and `System.Net.WebHeaderCollection` for its `pack://` resources; Storage Pilot's code uses none of them. |
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

---

## 5. Checks carried over from earlier phases

These checks come from the Phase 10 "Carried over" list (TECHNICAL_SPEC §23). Each must pass in this release. Format as in section 4.

### CO-1 (Phase 2): elevated scan of a real C: is within 10% of used space

**Setup:** VM 1 or VM 2, administrator session.

**Steps**
1. Note the used space of `C:` (File Explorer › Properties).
2. Click **Restart as administrator**, then approve the UAC prompt. Click **Analyze**.
3. After the scan, click **Explore**. Read the **Size on disk** of the `C:` root row.
4. Compare the two values.

**Expected:** the size in step 3 is within 10% of the used space in step 1.

The value compared with the used space is the **Size on disk** of the `C:` root row in Explore (step 3).

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |

### CO-2 (Phase 8): declining the UAC prompt gives "Not run"

**Setup:** standard user session. See AC-08.

**Expected:** the machine action shows "Not run" with "Administrator approval wasn't given."

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### CO-3 (Phase 8): on VM 2, the ConfigMgr cache is cleaned through the client API and the client still installs a deployment

**Setup:** VM 2 only. See AC-10. Run AC-10 and CO-3 in the same session. Record the result in both tables.

**Expected:** the ConfigMgr cache is cleaned through the client API, and the client installs a deployment afterward.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 2 | | | | | |

### CO-4 (SCR-07): the treemap legend lists the category colors

**Setup:** a completed scan, Explore open in category mode (**Color by file type** off).

**Steps**
1. Click **Legend** in the Explore toolbar (it is right after **Color by file type**).
2. Read the popup, titled "Treemap colors".
3. Press **Esc**.
4. Click **Color by file type**. Read the toolbar.

**Expected**
- Step 2: the popup lists the category colors, one row per category (colour square and category name).
- Step 3: the popup closes.
- Step 4: the **Legend** button is not shown in file-type mode.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

---

## 6. Display and accessibility checks

These checks run on every VM in each display mode (section 2).

### DA-1: every page in light, dark and high contrast

**Steps**
1. Set the app theme in **Settings › Appearance** (System, Light, or Dark). For high contrast, turn on a theme in Windows Settings › Accessibility › Contrast themes.
2. Visit every page: **Home**, **Scanning your drive**, **Clean up**, the **Clean the selected items?** dialog, **Progress**, **Results**, **Explore**, **History**, **Settings**.
3. Tab through the controls on each page.

**Expected:** text is readable on every page. Nothing is invisible. Focus is visible on each control.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### DA-2: every page at 200% text size

**Steps**
1. Set **Settings › Accessibility › Text size** to 200%. Restart Storage Pilot.
2. Visit every page listed in DA-1.

**Expected:** nothing is clipped. Every button can be reached by scrolling.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### DA-3: keyboard only through J1

**Steps**
1. Without the mouse, run J1 (section 4, AC-01) with **Tab**, **Enter**, **Space**, and **Esc**.
2. On **Explore**, press **F6** to cycle the panes (folder tree, file types, treemap), and **Ctrl+F** to focus the search box.
3. Press **Esc** to close the details panel and any dialog.

**Expected:** every step is possible by keyboard. Tab order follows the visual order. **Space** toggles checkboxes. **F6** cycles the panes. **Ctrl+F** focuses search. **Esc** closes panels and dialogs.

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

### DA-4: Narrator reads sizes as words on Plan, Home and Results

**Steps**
1. Start Narrator (Ctrl + Windows logo key + Enter).
2. On **Home**, move to the drive card. On the **Clean up** page, move to a finding row and to the "Selected:" total. On **Results**, move to the headline.

**Expected:** sizes are read as words, for example "2.4 gigabytes", "about 2.4 gigabytes", "Size unknown", "Selected: 2.4 gigabytes", "Free space went from 6.2 gigabytes to 19.4 gigabytes, plus 13.2 gigabytes"

| VM | Display mode | Result | Date | Initials | Notes |
|---|---|---|---|---|---|
| VM 1 | | | | | |
| VM 2 | | | | | |
| VM 3 | | | | | |
| VM 4 | | | | | |

---

## 7. Performance

Read each value from the log file `app-*.log`, in the user log folder (`%LOCALAPPDATA%\StoragePilot\Logs`), on the reference machine (NVMe, 8 or more logical CPUs, about 1M files on C:). Log lines are in TECHNICAL_SPEC §22.6. Do not copy file paths from the log into this document.

| Measure | Target | Where to read it | Result | Machine | Date |
|---|---|---|---|---|---|
| NFR-01 scan time (not elevated) | 60 s or less | `Scan finished in {Seconds} s` | 11.8–18.1 s (3 runs) | Development PC (Release x64 1.0.0+44dfc48, 2.0 million files, not elevated) | 2026-11-23 |
| NFR-02 peak working set (2M-file scan) | 600 MB or less | `peak working set {PeakMb} MB` (same line as NFR-01) | 549–555 MB at the end of the scan; at most 580 MB for the whole session | Development PC (Release x64 1.0.0+44dfc48, 2.0 million files, not elevated) | 2026-11-23 |
| NFR-04 treemap render (1920×1080) | 500 ms or less | `Treemap drawn in {Ms} ms at {Width}x{Height}` | 221–228 ms at 3249x637 (about the pixel count of 1920x1080) | Development PC (Release x64 1.0.0+44dfc48, 2.0 million files, not elevated) | 2026-11-23 |
| NFR-05 startup to Home | 2 s or less | `Home shown {Ms} ms after the process started` | 511–615 ms; about 6 s once, on the very first start of a newly built exe | Development PC (Release x64 1.0.0+44dfc48, 2.0 million files, not elevated) | 2026-11-23 |
| NFR-03 no UI freeze over 200 ms | No freeze | Observation during scan, render and cleanup | | | |

NFR-02 needs a machine with about 2 million files on C: (the **Scanning your drive** page shows the file count). The development PC rows above come from the orchestrator (TECHNICAL_SPEC §23, item 9: a non-elevated, read-only scan, then Explore). Measure only Release builds: a Debug build draws the treemap about 3 times slower and uses more memory. Add a row for the reference laptop and NFR-03 by observation.

---

## 8. Release checklist

Copied from TECHNICAL_SPEC §25.5.

- [ ] All tests pass on a clean clone (`dotnet test -c Release`).
- [ ] `ForbiddenApiTests` passes.
- [ ] `rules.json` matches §13.2 (or the spec was updated in the same change).
- [ ] The manual test script passed on every VM in §22.5, with results attached.
- [ ] Performance numbers recorded (§22.6).
- [ ] Both architectures published and signed.
- [ ] Version, release notes and third-party notices updated.
- [ ] No network connections observed during a full session (Process Monitor or firewall log).

`TODO (product owner):` the signing certificate is not decided (FUNCTIONAL_SPEC §19, question 2). The signing item cannot be completed until it is.
