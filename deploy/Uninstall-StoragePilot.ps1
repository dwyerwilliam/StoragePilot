#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Uninstalls Storage Pilot: removes the Start menu shortcut and the installed exe, and the install folder if it is empty.

.DESCRIPTION
    Removes only the shortcut, <Program Files>\Storage Pilot\StoragePilot.exe, and that folder if it is empty.
    It never stops a running Storage Pilot, never uses -Recurse, and never touches %ProgramData%\StoragePilot
    (the audit records stay for IT, TECHNICAL_SPEC 25.3).
    Exit 0 on success, 1 on any error.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

try {
    # Same Program Files rule as Install-StoragePilot.ps1.
    if ($env:ProgramW6432) {
        $programFiles = $env:ProgramW6432
    }
    else {
        $programFiles = $env:ProgramFiles
    }

    $installDir = Join-Path $programFiles 'Storage Pilot'
    $targetExe = Join-Path $installDir 'StoragePilot.exe'
    $shortcutPath = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Storage Pilot.lnk'

    # The exe first: if it is in use, nothing is removed and the install stays complete.
    if (Test-Path -LiteralPath $targetExe -PathType Leaf) {
        try {
            Remove-Item -LiteralPath $targetExe -Force
        }
        catch {
            Write-Error -ErrorAction Continue -Message 'Close Storage Pilot and run the uninstall again.'
            exit 1
        }
    }

    if (Test-Path -LiteralPath $shortcutPath) {
        Remove-Item -LiteralPath $shortcutPath -Force
    }

    if (Test-Path -LiteralPath $installDir -PathType Container) {
        $remaining = @(Get-ChildItem -LiteralPath $installDir -Force)
        if ($remaining.Count -eq 0) {
            Remove-Item -LiteralPath $installDir -Force
        }
    }

    exit 0
}
catch {
    Write-Error -ErrorAction Continue -Message ("Storage Pilot could not be uninstalled: " + $_.Exception.Message)
    exit 1
}
