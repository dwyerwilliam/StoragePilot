#Requires -Version 5.1
<#
.SYNOPSIS
    Seeds a DISPOSABLE Windows 11 VM with test data for Storage Pilot's manual journeys (TECHNICAL_SPEC 22.5).

.DESCRIPTION
    Creates old and fresh temp files, a junction loop, a hard-linked 100 MB file, old installers in Downloads,
    a 2 GB file in Videos and a locked temp file. Then it writes before.csv, a snapshot of every file under C:\Users,
    so the after-cleanup state can be diffed.

    The script refuses to run unless the environment variable SP_TEST_VM equals 1. Never run it on a development
    or production machine.

.PARAMETER SnapshotFolder
    Folder for before.csv. Must not be inside a folder the cleanup targets.

.PARAMETER SnapshotOnly
    Seed nothing. Only write after.csv (same walk and columns as before.csv), to diff after a cleanup.

.EXAMPLE
    $env:SP_TEST_VM = '1'
    .\Seed-TestData.ps1

.EXAMPLE
    $env:SP_TEST_VM = '1'
    .\Seed-TestData.ps1 -SnapshotOnly
#>
[CmdletBinding()]
param(
    [string]$SnapshotFolder = 'C:\SP-Test',

    [switch]$SnapshotOnly
)

$ErrorActionPreference = 'Stop'

if ($env:SP_TEST_VM -ne '1') {
    Write-Error 'Seed-TestData.ps1 refuses to run: set SP_TEST_VM=1 on a disposable VM only.'
    exit 2
}

$now = Get-Date
$tenDaysAgo = $now.AddDays(-10)
$fortyFiveDaysAgo = $now.AddDays(-45)
$temp = $env:TEMP
$downloads = Join-Path $env:USERPROFILE 'Downloads'
$videos = Join-Path $env:USERPROFILE 'Videos'
$documents = Join-Path $env:USERPROFILE 'Documents'
$desktop = Join-Path $env:USERPROFILE 'Desktop'

function Ensure-Folder([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) {
        New-Item -ItemType Directory -Path $Path -Force | Out-Null
    }
}

function New-SizedFile([string]$Path, [int64]$Bytes) {
    Ensure-Folder (Split-Path -Parent $Path)
    & fsutil file createnew $Path $Bytes | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "fsutil could not create $Path"
    }
}

function Set-OldTimes([string]$Path, [datetime]$When) {
    $item = Get-Item -LiteralPath $Path -Force
    $item.CreationTime = $When
    $item.LastWriteTime = $When
}

if (-not $SnapshotOnly) {
    # 1. %TEMP%: five files dated 10 days old (they must go) and five fresh files (they must survive).
    Ensure-Folder $temp
    for ($i = 1; $i -le 5; $i++) {
        $old = Join-Path $temp ("sp-old-{0}.tmp" -f $i)
        New-SizedFile $old (1MB)
        Set-OldTimes $old $tenDaysAgo

        $fresh = Join-Path $temp ("sp-fresh-{0}.tmp" -f $i)
        New-SizedFile $fresh (1MB)
    }

    # 2. A junction loop: the walker must never follow it.
    $loop = Join-Path $env:USERPROFILE 'loop'
    if (-not (Test-Path -LiteralPath $loop)) {
        New-Item -ItemType Junction -Path $loop -Target $env:USERPROFILE | Out-Null
    }

    # 3. One 100 MB file with three hard links in different folders.
    $shared = Join-Path $documents 'SP-Shared\big.bin'
    New-SizedFile $shared (100MB)
    Ensure-Folder $downloads
    Ensure-Folder $desktop
    New-Item -ItemType HardLink -Path (Join-Path $downloads 'SP-link1.bin') -Target $shared | Out-Null
    New-Item -ItemType HardLink -Path (Join-Path $desktop 'SP-link2.bin') -Target $shared | Out-Null

    # 4. Old installers in Downloads, dated 45 days ago.
    foreach ($name in @('sp-old-setup.msi', 'sp-old-tool.zip', 'sp-old-disc.iso')) {
        $path = Join-Path $downloads $name
        New-SizedFile $path (1MB)
        Set-OldTimes $path $fortyFiveDaysAgo
    }

    # 5. A 2 GB file in Videos.
    New-SizedFile (Join-Path $videos 'SP-big.mp4') (2GB)

    # 6. A locked file in %TEMP%. A separate process holds it open with FileShare.None for two hours.
    $locked = Join-Path $temp 'sp-locked.tmp'
    New-SizedFile $locked (1MB)
    Set-OldTimes $locked $tenDaysAgo
    $holderScript = Join-Path $env:TEMP 'sp-hold-locked.ps1'
    $holderText = @'
$stream = [System.IO.File]::Open('__LOCKED__', 'Open', 'ReadWrite', 'None')
Start-Sleep -Seconds 7200
$stream.Close()
'@
    Set-Content -LiteralPath $holderScript -Value $holderText.Replace('__LOCKED__', $locked) -Encoding UTF8
    Start-Process -FilePath 'powershell.exe' -ArgumentList @('-NoProfile', '-File', $holderScript) -WindowStyle Hidden | Out-Null
}

# 7. before.csv: every file under C:\Users. The walk is explicit and skips reparse points, so the junction loop is not followed.
Ensure-Folder $SnapshotFolder
$rows = New-Object System.Collections.Generic.List[object]
$pending = New-Object System.Collections.Generic.Stack[string]
$pending.Push('C:\Users')
while ($pending.Count -gt 0) {
    $directory = $pending.Pop()
    # Listing a folder the user cannot read (another profile, for example) throws here, outside the per-child try below.
    try {
        $children = @([System.IO.Directory]::GetFileSystemEntries($directory))
    }
    catch [System.UnauthorizedAccessException] {
        continue
    }
    catch [System.IO.IOException] {
        continue
    }

    foreach ($child in $children) {
        try {
            $info = [System.IO.FileInfo]::new($child)
            if (($info.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                continue
            }

            if (($info.Attributes -band [System.IO.FileAttributes]::Directory) -ne 0) {
                $pending.Push($child)
            }
            else {
                $rows.Add([pscustomobject]@{
                    FullName = $info.FullName
                    Length = $info.Length
                    LastWriteTime = $info.LastWriteTime.ToString('o')
                })
            }
        }
        catch [System.UnauthorizedAccessException] {
            # Protected folders are skipped in the snapshot, as the scanner skips them.
        }
    }
}

$snapshotName = if ($SnapshotOnly) { 'after.csv' } else { 'before.csv' }
$snapshotCsv = Join-Path $SnapshotFolder $snapshotName
$rows | Export-Csv -LiteralPath $snapshotCsv -NoTypeInformation -Encoding UTF8
if ($SnapshotOnly) {
    Write-Host "Snapshot only. Snapshot: $snapshotCsv ($($rows.Count) files)."
}
else {
    Write-Host "Seeded test data. Snapshot: $snapshotCsv ($($rows.Count) files)."
}
