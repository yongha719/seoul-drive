param(
    [int]$Width = 1600,
    [int]$Height = 900,
    [string]$PlayerFolder = 'Build',
    [switch]$Traverse,
    [switch]$Compare,
    [switch]$Night,
    [switch]$Deliveries,
    [switch]$Uncapped,
    [switch]$Windowed
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$folder = Join-Path $root $PlayerFolder
$player = Join-Path $folder 'SeoulDrive.exe'
$logName = if ($PlayerFolder -eq 'Build') { 'Player.log' } else { 'PackagePlayer.log' }
if ($Traverse) {
    $logName = 'Traversal.log'
}

if ($Compare) {
    if ($Traverse) {
        throw 'Choose either Compare or Traverse.'
    }

    $logName = 'Comparison.log'
}

if ($Night) {
    if ($Traverse -or $Compare) {
        throw 'Night is a separate lighting check.'
    }

    $logName = 'Night.log'
}

if ($Deliveries) {
    if ($Traverse -or $Compare -or $Night) {
        throw 'Check delivery visits separately.'
    }

    $logName = 'Deliveries.log'
}

$log = Join-Path $root "Artifacts\$logName"
$arguments = "-driveCheck -force-d3d11 -screen-fullscreen 0 -screen-width $Width -screen-height $Height -logFile ""$log"""

New-Item -ItemType Directory -Force -Path "$root\Artifacts" | Out-Null

if ($Traverse) {
    $arguments = "-driveTraverse $arguments"
}

if ($Compare) {
    $arguments = "-driveCompare $arguments"
}

if ($Night) {
    $arguments = "-driveNight $arguments"
}

if ($Deliveries) {
    $arguments = "-driveDeliveries $arguments"
}

if ($Uncapped) {
    if (!$Traverse) {
        throw 'Uncapped is only available for a rendering traversal.'
    }

    $arguments = "-driveUncapped $arguments"
}

if (!$Windowed) {
    $arguments = "-batchmode $arguments"
}

$process = Start-Process -FilePath $player -WorkingDirectory $folder -ArgumentList $arguments -WindowStyle Hidden -PassThru

$timeout = if ($Compare) { 900000 } else { 300000 }

if (!$process.WaitForExit($timeout)) {
    Stop-Process -InputObject $process
    throw 'Validation timed out. Inspect the player log.'
}

Select-String -LiteralPath $log -Pattern 'Seoul Drive|Exception|failed|error|not supported' |
    Select-Object -Last 24 -ExpandProperty Line

if (!(Select-String -LiteralPath $log -SimpleMatch 'Seoul Drive checks complete' -Quiet)) {
    throw 'Player validation did not complete.'
}

if (Select-String -LiteralPath $log -Pattern 'Exception:|^Assertion failed|^Shader error|^Error:|Rendering stopped' -Quiet) {
    throw "Player reported an error. See $log"
}

exit $process.ExitCode
