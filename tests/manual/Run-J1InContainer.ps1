#Requires -Version 5.1
<#
.SYNOPSIS
    Runs journey J1 headlessly in a throwaway Windows container (TECHNICAL_SPEC 22.5): seed, scan, clean, diff.

.DESCRIPTION
    Needs Docker Desktop in Windows-container mode. The container runs as ContainerUser (a standard user) and is removed
    afterward (--rm), so nothing it deletes exists outside it. The repository's tests\manual folder and the published
    harness are mounted READ-ONLY. Nothing on this machine is seeded or cleaned.

    Inside the container: Seed-TestData.ps1 (SP_TEST_VM=1), then J1Harness, which scans C:, runs the real cleanup for
    the J1 selection and checks the before/after diff. Exit code 0 = PASS, 1 = FAIL.

.EXAMPLE
    .\tests\manual\Run-J1InContainer.ps1
#>
[CmdletBinding()]
param(
    [string]$Image = 'mcr.microsoft.com/dotnet/sdk:10.0-windowsservercore-ltsc2025',

    # Sets HKLM\SOFTWARE\Policies\StoragePilot\ReportOnly = 1 inside the container first, then expects nothing to be
    # removed. Writing that key needs admin rights, so this mode runs as ContainerAdministrator.
    [switch]$ReportOnly
)

$ErrorActionPreference = 'Stop'

$manual = $PSScriptRoot
$publish = Join-Path ([System.IO.Path]::GetTempPath()) ('SP-J1Harness-' + [guid]::NewGuid().ToString('N'))

& dotnet publish (Join-Path $manual 'J1Harness\J1Harness.csproj') -c Release -o $publish --nologo | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw 'Building J1Harness failed.'
}

$inside = '& C:\manual\Seed-TestData.ps1; if (-not $?) { exit 3 }; dotnet C:\harness\J1Harness.dll; exit $LASTEXITCODE'
$user = 'ContainerUser'
if ($ReportOnly) {
    $inside = 'reg add HKLM\SOFTWARE\Policies\StoragePilot /v ReportOnly /t REG_DWORD /d 1 /f | Out-Null; ' +
              '& C:\manual\Seed-TestData.ps1; if (-not $?) { exit 3 }; dotnet C:\harness\J1Harness.dll C:\SP-Test --expect-report-only; exit $LASTEXITCODE'
    $user = 'ContainerAdministrator'
}

try {
    & docker run --rm --user $user -e SP_TEST_VM=1 `
        -v "${manual}:C:\manual:ro" -v "${publish}:C:\harness:ro" `
        $Image pwsh -NoProfile -ExecutionPolicy Bypass -Command $inside | Out-Host
    $code = $LASTEXITCODE
}
finally {
    Remove-Item -LiteralPath $publish -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "Container exit code: $code"
exit $code
