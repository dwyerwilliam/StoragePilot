#Requires -Version 7.0
<#
.SYNOPSIS
    Runs INSIDE a throwaway Windows container as ContainerAdministrator (Run-WorkerInContainer.ps1 starts it).
    Exercises the elevated helper (StoragePilot.exe --elevated-worker, TECHNICAL_SPEC 16.5) for real.

.DESCRIPTION
    1. A plan outside the Work folder, an old plan and a mismatched progress path must be refused (exit 2).
    2. A valid plan must clean the Windows Update download cache and old Windows temp files, keep fresh files, refuse a
       user-scope action, leave wuauserv and bits in the state they had before, and write machine audit records.
    Refuses to run unless SP_TEST_VM=1. Never run it on a real machine: it deletes Windows Update downloads.
#>
$ErrorActionPreference = 'Stop'

if ($env:SP_TEST_VM -ne '1') {
    Write-Error 'Test-WorkerInside.ps1 refuses to run: set SP_TEST_VM=1 in a disposable container only.'
    exit 2
}

$exe = 'C:\app\StoragePilot.exe'
$failures = [System.Collections.Generic.List[string]]::new()
$work = Join-Path $env:LOCALAPPDATA 'StoragePilot\Work'
New-Item -ItemType Directory -Force -Path $work | Out-Null

function New-Plan([string]$Folder, [object[]]$Actions, [object]$WriteTime, [switch]$WrongProgressId) {
    $id = [guid]::NewGuid().ToString('N')
    $plan = [ordered]@{
        planId         = [guid]::NewGuid().ToString()
        createdUtc     = (Get-Date).ToUniversalTime().ToString('o')
        createdBySid   = 'S-1-5-21-0-0-0-1000'
        targetUserSid  = 'S-1-5-21-0-0-0-1000'
        actions        = $Actions
        userExclusions = @()
    }
    New-Item -ItemType Directory -Force -Path $Folder | Out-Null
    $path = Join-Path $Folder "plan-$id.json"
    ConvertTo-Json -InputObject $plan -Depth 6 | Set-Content -LiteralPath $path -Encoding utf8
    if ($WriteTime -is [datetime]) {
        (Get-Item -LiteralPath $path).LastWriteTime = $WriteTime
    }

    $progressId = if ($WrongProgressId) { [guid]::NewGuid().ToString('N') } else { $id }
    [pscustomobject]@{
        Plan     = $path
        Progress = Join-Path $Folder "progress-$progressId.jsonl"
        Cancel   = Join-Path $Folder "cancel-$id.flag"
    }
}

function Invoke-Worker($Paths) {
    $process = Start-Process -FilePath $exe -ArgumentList @('--elevated-worker', $Paths.Plan, $Paths.Progress, $Paths.Cancel) `
        -Wait -PassThru -NoNewWindow
    return $process.ExitCode
}

function New-Action([string]$RuleId, [string]$ActionType, [string]$Scope) {
    [ordered]@{ ruleId = $RuleId; actionType = $ActionType; scope = $Scope; deleteMode = 'Permanent'; profileSids = @() }
}

function New-OldFile([string]$Path, [int]$Bytes, [int]$DaysOld) {
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Path) | Out-Null
    [System.IO.File]::WriteAllBytes($Path, [byte[]]::new($Bytes))
    if ($DaysOld -gt 0) {
        $when = (Get-Date).AddDays(-$DaysOld)
        $item = Get-Item -LiteralPath $Path
        $item.CreationTime = $when
        $item.LastWriteTime = $when
    }
}

$wuAction = New-Action 'machine.windows-update-cache' 'WindowsUpdateCache' 'Machine'

# 1. Refusals: nothing may run, and no progress file may appear.
$cases = @(
    @{ Name = 'plan outside the Work folder'; Paths = (New-Plan 'C:\SP-Tamper' @($wuAction) $null) },
    @{ Name = 'plan older than 10 minutes'; Paths = (New-Plan $work @($wuAction) ((Get-Date).AddMinutes(-20))) },
    @{ Name = 'progress path with another id'; Paths = (New-Plan $work @($wuAction) $null -WrongProgressId) }
)
foreach ($case in $cases) {
    $code = Invoke-Worker $case.Paths
    $wrote = Test-Path -LiteralPath $case.Paths.Progress
    Write-Host ("Refusal: {0,-32} exit {1}, progress file written: {2}" -f $case.Name, $code, $wrote)
    if ($code -ne 2) { $failures.Add("The worker did not refuse the $($case.Name) (exit $code, expected 2).") }
    if ($wrote) { $failures.Add("The worker wrote progress for the $($case.Name).") }
}

# 2. A valid run. Seed the Windows Update download cache and Windows temp.
$download = Join-Path $env:windir 'SoftwareDistribution\Download'
$wuFiles = @((Join-Path $download 'sp-test\a.bin'), (Join-Path $download 'sp-top.bin'))
foreach ($file in $wuFiles) { New-OldFile $file 1MB 0 }
$oldTemp = Join-Path $env:windir 'Temp\sp-old.tmp'
$freshTemp = Join-Path $env:windir 'Temp\sp-fresh.tmp'
New-OldFile $oldTemp 1MB 10
New-OldFile $freshTemp 1MB 0

# Start both services, so the executor has to pause and restart them. wuauserv is disabled in the container image, so
# its start type is set to Manual first (this changes only the throwaway container).
foreach ($name in 'wuauserv', 'bits') {
    try {
        if ((Get-Service -Name $name).StartType -eq 'Disabled') { Set-Service -Name $name -StartupType Manual }
        Start-Service -Name $name -ErrorAction Stop
    }
    catch { Write-Host "Could not start ${name}: $($_.Exception.Message)" }
}
$servicesBefore = @{}
foreach ($name in 'wuauserv', 'bits') { $servicesBefore[$name] = (Get-Service -Name $name).Status.ToString() }
Write-Host "Services before: wuauserv=$($servicesBefore['wuauserv']) bits=$($servicesBefore['bits'])"

$actions = @(
    $wuAction,
    (New-Action 'machine.windows-temp' 'DeleteMatchingFiles' 'Machine'),
    (New-Action 'user.temp' 'DeleteMatchingFiles' 'User')
)
$paths = New-Plan $work $actions $null
$code = Invoke-Worker $paths
Write-Host "Valid plan: exit $code"
if ($code -ne 0) { $failures.Add("The worker exited with $code for a valid plan (expected 0).") }

$messages = @()
if (Test-Path -LiteralPath $paths.Progress) {
    $messages = @(Get-Content -LiteralPath $paths.Progress | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
}
$types = @($messages | ForEach-Object { $_.type })
Write-Host "Messages: $($types -join ', ')"
if ($types.Count -eq 0 -or $types[0] -ne 'Started' -or $types[-1] -ne 'Done') {
    $failures.Add('The progress file does not start with Started and end with Done.')
}

$results = @{}
foreach ($message in $messages | Where-Object { $_.type -eq 'ActionResult' }) { $results[$message.result.ruleId] = $message.result }
foreach ($ruleId in 'machine.windows-update-cache', 'machine.windows-temp', 'user.temp') {
    $result = $results[$ruleId]
    if ($null -eq $result) { $failures.Add("No result for $ruleId."); continue }
    Write-Host ("  {0,-30} {1,-18} freed {2,10} done {3,5} skipped {4,5} {5}" -f $ruleId, $result.outcome, $result.bytesFreed, $result.itemsDone, $result.itemsSkipped, $result.message)
}

if ($results['machine.windows-update-cache'].outcome -notin @('Succeeded', 'PartiallySucceeded')) { $failures.Add('The Windows Update cache action did not succeed.') }
if ($results['user.temp'].outcome -ne 'NotRun') { $failures.Add('The worker ran a user-scope action.') }
foreach ($file in $wuFiles) { if (Test-Path -LiteralPath $file) { $failures.Add("Windows Update download file was not removed: $file") } }
if (-not (Test-Path -LiteralPath $download)) { $failures.Add('The Download folder itself was removed.') }
if (Test-Path -LiteralPath $oldTemp) { $failures.Add('The old Windows temp file was not removed.') }
if (-not (Test-Path -LiteralPath $freshTemp)) { $failures.Add('The fresh Windows temp file was removed.') }

$servicesAfter = @{}
foreach ($name in 'wuauserv', 'bits') { $servicesAfter[$name] = (Get-Service -Name $name).Status.ToString() }
Write-Host "Services after:  wuauserv=$($servicesAfter['wuauserv']) bits=$($servicesAfter['bits'])"
foreach ($name in 'wuauserv', 'bits') {
    if ($servicesAfter[$name] -ne $servicesBefore[$name]) { $failures.Add("$name was $($servicesBefore[$name]) before and $($servicesAfter[$name]) after.") }
}

$machineSessions = Join-Path $env:ProgramData 'StoragePilot\Audit\sessions.jsonl'
if (-not (Test-Path -LiteralPath $machineSessions)) { $failures.Add('No machine audit session was written.') }
else { Write-Host "Machine audit sessions: $(@(Get-Content -LiteralPath $machineSessions | Where-Object { $_ }).Count)" }

Write-Host ''
if ($failures.Count -eq 0) {
    Write-Host 'WORKER RESULT: PASS'
    exit 0
}

Write-Host "WORKER RESULT: FAIL ($($failures.Count))"
foreach ($failure in $failures) { Write-Host "  - $failure" }
Get-ChildItem (Join-Path $env:ProgramData 'StoragePilot\Logs') -Filter 'worker-*.log' -ErrorAction SilentlyContinue |
    Get-Content | Select-String -Pattern '\[(WRN|ERR|FTL)\]' | Select-Object -Last 15 | ForEach-Object { Write-Host "  log: $_" }
exit 1
