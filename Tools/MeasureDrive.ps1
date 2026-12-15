param(
    [string]$PlayerFolder = 'Build',
    [ValidatePattern('^[a-zA-Z0-9-]+$')]
    [string]$Tag = 'current',
    [ValidatePattern('^(Still|Tour|(Free|East|West|Loop)-(Normal|Light|Busy))$')]
    [string]$Course = 'Still',
    [int]$Width = 1920,
    [int]$Height = 1080
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$folder = (Resolve-Path -LiteralPath (Join-Path $root $PlayerFolder)).Path

if (!$folder.StartsWith("$root\", [System.StringComparison]::OrdinalIgnoreCase)) {
    throw 'Use a build within the project.'
}

$player = Join-Path $folder 'SeoulDrive.exe'
$path = Join-Path $root 'Artifacts'
$log = Join-Path $path "measure-$Tag.log"
$arguments = "-batchmode -driveCheck -force-d3d11 -screen-fullscreen 0 -screen-width $Width -screen-height $Height -logFile ""$log"""

$timeout = 270

if ($Course -ne 'Still') {
    $arguments = "-driveBench $Course $arguments"
    $timeout = if ($Course -eq 'Tour') { 3600 } else { 1400 }

    if ($PlayerFolder -ne 'Build') {
        throw 'Use the project Build folder for recorded driving.'
    }
}

New-Item -ItemType Directory -Force -Path $path | Out-Null

$watch = [Diagnostics.Stopwatch]::StartNew()
$process = Start-Process -FilePath $player -WorkingDirectory $folder -ArgumentList $arguments -WindowStyle Hidden -PassThru
$samples = [Collections.Generic.List[object]]::new()

while (!$process.WaitForExit(100)) {
    $process.Refresh()

    if ($watch.Elapsed.TotalSeconds -gt $timeout) {
        Stop-Process -InputObject $process
        throw "Benchmark exceeded $timeout seconds."
    }

    if (!$process.HasExited) {
        $samples.Add([PSCustomObject]@{
            Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 3)
            WorkingSetMiB = [math]::Round($process.WorkingSet64 / 1MB, 1)
            PrivateMiB = [math]::Round($process.PrivateMemorySize64 / 1MB, 1)
        })
    }
}

if ($process.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -SimpleMatch 'Seoul Drive checks complete' -Quiet)) {
    throw "Validation failed. See $log"
}

if (Select-String -LiteralPath $log -Pattern 'Exception:|^Assertion failed|^Shader error|^Error:|Rendering stopped' -Quiet) {
    throw "Player reported an error. See $log"
}

$samples | Export-Csv -NoTypeInformation -LiteralPath "$path\memory-$Tag.csv"
$peak = ($samples | Measure-Object -Property WorkingSetMiB -Maximum).Maximum
$commit = ($samples | Measure-Object -Property PrivateMiB -Maximum).Maximum
$lines = Select-String -LiteralPath $log -Pattern 'Seoul Drive (benchmark|validation|offscreen|world|residency|population|stream|CPU|active)' |
    Select-Object -ExpandProperty Line

Write-Output $lines
Write-Output "Sampled peak working set $peak MiB, peak private $commit MiB"
