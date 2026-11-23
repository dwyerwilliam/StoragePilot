#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Installs Storage Pilot for all users: copies StoragePilot.exe to Program Files and adds a Start menu shortcut.

.DESCRIPTION
    Used by Intune Win32 apps, ConfigMgr applications and Patch My PC custom apps (TECHNICAL_SPEC 25.3).
    Writes nothing except the installed exe and the Start menu shortcut.
    Exit 0 on success, 1 on any error.

.PARAMETER SourceExe
    The exe to install. Defaults to StoragePilot.exe next to this script.
#>
[CmdletBinding()]
param(
    [string]$SourceExe = (Join-Path $PSScriptRoot 'StoragePilot.exe')
)

$ErrorActionPreference = 'Stop'

try {
    # Intune's agent can run scripts as a 32-bit process, where $env:ProgramFiles is the x86 folder.
    if ($env:ProgramW6432) {
        $programFiles = $env:ProgramW6432
    }
    else {
        $programFiles = $env:ProgramFiles
    }

    $installDir = Join-Path $programFiles 'Storage Pilot'
    $targetExe = Join-Path $installDir 'StoragePilot.exe'

    if (-not (Test-Path -LiteralPath $SourceExe -PathType Leaf)) {
        throw "Storage Pilot source file not found: $SourceExe"
    }

    New-Item -ItemType Directory -Path $installDir -Force | Out-Null
    Copy-Item -LiteralPath $SourceExe -Destination $targetExe -Force

    $shortcutFolder = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs'
    $shortcutPath = Join-Path $shortcutFolder 'Storage Pilot.lnk'

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $targetExe
    $shortcut.WorkingDirectory = $installDir
    $shortcut.Description = 'See what fills your C: drive and clean it up safely'
    $shortcut.Save()

    exit 0
}
catch {
    Write-Error -ErrorAction Continue -Message ("Storage Pilot could not be installed: " + $_.Exception.Message)
    exit 1
}
