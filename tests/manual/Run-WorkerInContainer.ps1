#Requires -Version 5.1
<#
.SYNOPSIS
    Tests the elevated helper (StoragePilot.exe --elevated-worker) in a throwaway Windows container (TECHNICAL_SPEC 22.5).

.DESCRIPTION
    Needs Docker Desktop in Windows-container mode. Publishes the app, then runs Test-WorkerInside.ps1 in a
    mcr.microsoft.com/dotnet/sdk:10.0-windowsservercore-ltsc2025 container as ContainerAdministrator (elevated, which the
    helper requires). The container is removed afterward (--rm), and tests\manual and the app are mounted READ-ONLY, so
    nothing on this machine is cleaned. Exit code 0 = PASS, 1 = FAIL.

    Not covered here: Disk Cleanup (cleanmgr is not in Server Core), ConfigMgr (no client) and the UAC prompt (no desktop).

.EXAMPLE
    .\tests\manual\Run-WorkerInContainer.ps1
#>
[CmdletBinding()]
param(
    [string]$Image = 'mcr.microsoft.com/dotnet/sdk:10.0-windowsservercore-ltsc2025'
)

$ErrorActionPreference = 'Stop'

$manual = $PSScriptRoot
$repo = Split-Path -Parent (Split-Path -Parent $manual)
$publish = Join-Path ([System.IO.Path]::GetTempPath()) ('SP-App-' + [guid]::NewGuid().ToString('N'))

& dotnet publish (Join-Path $repo 'src\StoragePilot.App\StoragePilot.App.csproj') -c Release -o $publish --nologo | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw 'Publishing the app failed.'
}

try {
    & docker run --rm --user ContainerAdministrator -e SP_TEST_VM=1 `
        -v "${manual}:C:\manual:ro" -v "${publish}:C:\app:ro" `
        $Image pwsh -NoProfile -ExecutionPolicy Bypass -File C:\manual\Test-WorkerInside.ps1 | Out-Host
    $code = $LASTEXITCODE
}
finally {
    Remove-Item -LiteralPath $publish -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "Container exit code: $code"
exit $code
