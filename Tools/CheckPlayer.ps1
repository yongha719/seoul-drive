param(
    [int]$Width = 1600,
    [int]$Height = 900,
    [string]$PlayerFolder = 'Build',
    [switch]$Windowed
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$folder = Join-Path $root $PlayerFolder
$player = Join-Path $folder 'SeoulDrive.exe'
$logName = if ($PlayerFolder -eq 'Build') { 'Player.log' } else { 'PackagePlayer.log' }
$log = Join-Path $root "Artifacts\$logName"
$arguments = "-driveCheck -force-d3d11 -screen-fullscreen 0 -screen-width $Width -screen-height $Height -logFile ""$log"""

New-Item -ItemType Directory -Force -Path "$root\Artifacts" | Out-Null

if (!$Windowed) {
    $arguments = "-batchmode $arguments"
}

$process = Start-Process -FilePath $player -WorkingDirectory $folder -ArgumentList $arguments -WindowStyle Hidden -PassThru

if (!$process.WaitForExit(145000)) {
    Stop-Process -InputObject $process
    throw 'Validation exceeded 145 seconds. Inspect the player log.'
}

Select-String -LiteralPath $log -Pattern 'Seoul Drive|Exception|failed|error|not supported' |
    Select-Object -Last 24 -ExpandProperty Line

if (!(Select-String -LiteralPath $log -SimpleMatch 'Seoul Drive checks complete' -Quiet)) {
    throw 'Player validation did not complete.'
}

if (Select-String -LiteralPath $log -Pattern 'Exception:|^Assertion failed|^Shader error|^Error:' -Quiet) {
    throw "Player reported an error. See $log"
}

exit $process.ExitCode
