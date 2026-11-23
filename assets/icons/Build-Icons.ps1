#Requires -Version 5.1
<#
.SYNOPSIS
    Rebuilds the Storage Pilot icons from the SVG sources in this folder.

.DESCRIPTION
    Renders every icon size straight from the vector art with headless Microsoft Edge
    (installed on every Windows 11 PC), then packs the PNG frames into .ico files.
    Works offline. Writes only the three output files below and a temporary folder
    under %TEMP% that it removes at the end.

    Source art per size (TECHNICAL_SPEC 3.9):
      16, 20 px         StoragePilot-16.svg   (setup icon adds SetupBadge-16.svg)
      24 px             StoragePilot-24.svg   (setup icon adds SetupBadge-16.svg)
      32 px             StoragePilot-32.svg   (setup icon adds SetupBadge-16.svg)
      40 px and larger  StoragePilot.svg      (setup icon adds SetupBadge.svg)

    Outputs (commit them; the build does not run this script):
      src\StoragePilot.App\Resources\StoragePilot.ico   app icon: exe, windows, taskbar, shortcuts, UAC prompt
      assets\icons\StoragePilot-Setup.ico               installer icon (TECHNICAL_SPEC 25.3)
      assets\icons\StoragePilot-512.png                 logo for Software Center and Company Portal

    Keep this folder named "icons": the .gitignore line "Icon" (a macOS pattern)
    matches a folder named "icon" on Windows and git would silently ignore it.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File assets\icons\Build-Icons.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$here = $PSScriptRoot
$repo = Split-Path (Split-Path $here -Parent) -Parent
$iconSizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256

$edge = @(
    (Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application\msedge.exe'),
    (Join-Path $env:ProgramFiles 'Microsoft\Edge\Application\msedge.exe')
) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $edge) { throw 'Microsoft Edge (msedge.exe) was not found.' }

$work = Join-Path ([IO.Path]::GetTempPath()) ('StoragePilot-icons-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null

function Get-AppArt([int]$Size) {
    if ($Size -le 20) { return 'StoragePilot-16.svg' }
    if ($Size -le 24) { return 'StoragePilot-24.svg' }
    if ($Size -le 32) { return 'StoragePilot-32.svg' }
    return 'StoragePilot.svg'
}

function Get-BadgeArt([int]$Size) {
    if ($Size -le 32) { return 'SetupBadge-16.svg' }
    return 'SetupBadge.svg'
}

# Renders the given SVG layers (bottom first) at Size x Size and returns the PNG bytes.
function Invoke-Render([string[]]$Layers, [int]$Size) {
    $name = '{0}-{1}' -f ($Layers -join '+'), $Size
    $html = Join-Path $work ($name + '.html')
    $png = Join-Path $work ($name + '.png')

    $imgs = foreach ($layer in $Layers) {
        $uri = ([Uri](Join-Path $here $layer)).AbsoluteUri
        '<img src="{0}" width="{1}" height="{1}">' -f $uri, $Size
    }
    $page = '<!doctype html><html><head><meta charset="utf-8"><style>' +
        'html,body{margin:0;background:transparent;overflow:hidden}' +
        'img{position:absolute;left:0;top:0;display:block}' +
        '</style></head><body>' + ($imgs -join '') + '</body></html>'
    [IO.File]::WriteAllText($html, $page, (New-Object Text.UTF8Encoding $false))

    $edgeArgs = @(
        '--headless=new', '--disable-gpu', '--no-first-run', '--hide-scrollbars',
        ('--user-data-dir=' + (Join-Path $work 'edge-profile')),
        '--force-device-scale-factor=1', '--default-background-color=00000000',
        ('--window-size={0},{0}' -f $Size), ('--screenshot=' + $png), ([Uri]$html).AbsoluteUri
    )
    # Edge logs harmless messages to stderr; under 'Stop' Windows PowerShell 5.1 would turn them into errors.
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $edge @edgeArgs 2>$null | Out-Null }
    finally { $ErrorActionPreference = $previousPreference }

    # msedge.exe hands off to a browser process and can return before the file is written.
    $last = -1
    $deadline = (Get-Date).AddSeconds(60)
    while ($true) {
        if (Test-Path -LiteralPath $png) {
            $length = (Get-Item -LiteralPath $png).Length
            if ($length -gt 0 -and $length -eq $last) { break }
            $last = $length
        }
        if ((Get-Date) -gt $deadline) { throw "Edge did not write $png" }
        Start-Sleep -Milliseconds 250
    }

    $bytes = [IO.File]::ReadAllBytes($png)
    Assert-Png $bytes $Size $name
    return , $bytes
}

# Checks the PNG signature and IHDR: Size x Size, 8-bit RGBA (color type 6).
function Assert-Png([byte[]]$Bytes, [int]$Size, [string]$Name) {
    $signature = 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A
    for ($i = 0; $i -lt 8; $i++) {
        if ($Bytes[$i] -ne $signature[$i]) { throw "$Name is not a PNG." }
    }
    $width = ([int]$Bytes[16] -shl 24) -bor ([int]$Bytes[17] -shl 16) -bor ([int]$Bytes[18] -shl 8) -bor [int]$Bytes[19]
    $height = ([int]$Bytes[20] -shl 24) -bor ([int]$Bytes[21] -shl 16) -bor ([int]$Bytes[22] -shl 8) -bor [int]$Bytes[23]
    if ($width -ne $Size -or $height -ne $Size) {
        throw "$Name is ${width}x${height}, expected ${Size}x${Size}. Check display scaling flags."
    }
    if ($Bytes[24] -ne 8 -or $Bytes[25] -ne 6) {
        throw "$Name is not 8-bit RGBA (bit depth $($Bytes[24]), color type $($Bytes[25]))."
    }
}

# Writes an .ico whose frames are PNG images (supported by Windows Vista and later).
function Write-Ico([string]$Path, [object[]]$Frames) {
    $stream = New-Object IO.MemoryStream
    $writer = New-Object IO.BinaryWriter $stream
    $writer.Write([uint16]0)                 # reserved
    $writer.Write([uint16]1)                 # type: icon
    $writer.Write([uint16]$Frames.Count)
    $offset = 6 + 16 * $Frames.Count
    foreach ($frame in $Frames) {
        $dimension = if ($frame.Size -ge 256) { 0 } else { $frame.Size }
        $writer.Write([byte]$dimension)      # width (0 = 256)
        $writer.Write([byte]$dimension)      # height (0 = 256)
        $writer.Write([byte]0)               # palette colors
        $writer.Write([byte]0)               # reserved
        $writer.Write([uint16]1)             # color planes
        $writer.Write([uint16]32)            # bits per pixel
        $writer.Write([uint32]$frame.Bytes.Length)
        $writer.Write([uint32]$offset)
        $offset += $frame.Bytes.Length
    }
    foreach ($frame in $Frames) { $writer.Write([byte[]]$frame.Bytes) }
    $writer.Flush()
    [IO.File]::WriteAllBytes($Path, $stream.ToArray())
    $writer.Dispose()
    Write-Host ('Wrote {0} ({1} frames, {2:N0} bytes)' -f $Path, $Frames.Count, $offset)
}

try {
    $appFrames = foreach ($size in $iconSizes) {
        [pscustomobject]@{ Size = $size; Bytes = (Invoke-Render @(Get-AppArt $size) $size) }
    }
    $setupFrames = foreach ($size in $iconSizes) {
        [pscustomobject]@{ Size = $size; Bytes = (Invoke-Render @((Get-AppArt $size), (Get-BadgeArt $size)) $size) }
    }

    Write-Ico (Join-Path $repo 'src\StoragePilot.App\Resources\StoragePilot.ico') $appFrames
    Write-Ico (Join-Path $here 'StoragePilot-Setup.ico') $setupFrames

    $logo = Join-Path $here 'StoragePilot-512.png'
    [IO.File]::WriteAllBytes($logo, (Invoke-Render @('StoragePilot.svg') 512))
    Write-Host "Wrote $logo"
}
finally {
    # Edge can hold its profile folder for a moment after the last screenshot.
    for ($attempt = 0; $attempt -lt 20 -and (Test-Path -LiteralPath $work); $attempt++) {
        try { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction Stop }
        catch { Start-Sleep -Milliseconds 500 }
    }
    if (Test-Path -LiteralPath $work) { Write-Warning "Could not remove the temporary folder $work" }
}
