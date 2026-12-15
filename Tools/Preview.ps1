param(
    [string]$Ffmpeg = '',
    [int]$Width = 1920,
    [int]$Height = 1080,
    [switch]$WithExercises,
    [switch]$EncodeOnly
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$player = Join-Path $root 'Build\SeoulDrive.exe'
$output = Join-Path $root 'Artifacts\Preview'
$log = Join-Path $root 'Artifacts\Preview.log'

if (!$Ffmpeg) {
    $bundled = Get-ChildItem -LiteralPath "$PSScriptRoot\.deps\imageio_ffmpeg\binaries" -Filter 'ffmpeg*.exe' -ErrorAction SilentlyContinue |
        Select-Object -First 1

    if ($bundled) {
        $Ffmpeg = $bundled.FullName
    }
    else {
        $Ffmpeg = (Get-Command ffmpeg.exe -ErrorAction Stop).Source
    }
}

if (!$EncodeOnly) {
    if (!(Test-Path -LiteralPath "$root\Artifacts\Loop-Normal.sdt")) {
        throw 'Run Tools\Unity.ps1 -Task RouteTest before capturing the loop.'
    }

    $arguments = "-batchmode -driveCheck -drivePreview -force-d3d11 -screen-fullscreen 0 -screen-width $Width -screen-height $Height -logFile ""$log"""
    $process = Start-Process -FilePath $player -WorkingDirectory "$root\Build" -ArgumentList $arguments -WindowStyle Hidden -PassThru

    if (!$process.WaitForExit(300000)) {
        Stop-Process -InputObject $process
        throw 'Rendering took more than five minutes. Inspect Artifacts\Preview.log.'
    }

    if (Select-String -LiteralPath $log -Pattern 'Exception:|^Assertion failed|^Shader error|^Error:|Rendering stopped' -Quiet) {
        throw "Preview player reported an error. See $log"
    }

    Select-String -LiteralPath $log -Pattern 'Seoul Drive video|Exception|failed|error' |
        Select-Object -Last 12 -ExpandProperty Line

    if ($process.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -SimpleMatch 'Seoul Drive video ready' -Quiet)) {
        throw 'Capture failed. See Artifacts\Preview.log'
    }
}

$count = [int](Get-Content -LiteralPath "$output\frames.txt" -Raw)
$audio = Get-Item -LiteralPath "$output\sound.f32"

if ($count -lt 30 -or $audio.Length -ne $count * 1600 * 2 * 4) {
    throw 'Audio length does not match video.'
}

if (!$WithExercises) {
    $loop = Select-String -LiteralPath $log -Pattern 'video loop through frame (\d+)' |
        Select-Object -Last 1

    if (!$loop -or [int]$loop.Matches[0].Groups[1].Value -gt $count) {
        throw 'Missing loop segment. Capture the preview again.'
    }

    $count = [int]$loop.Matches[0].Groups[1].Value
}

$seconds = ($count / 30.0).ToString('F8', [System.Globalization.CultureInfo]::InvariantCulture)
$movie = Join-Path $root 'SeoulDrive-Preview.mp4'
$options = @(
    '-y', '-hide_banner', '-loglevel', 'error',
    '-framerate', '30', '-i', "$output\%05d.jpg",
    '-f', 'f32le', '-ar', '48000', '-ac', '2', '-i', $audio.FullName,
    '-t', $seconds, '-vf', 'scale=in_range=full:out_range=tv:out_color_matrix=bt709,format=yuv420p',
    '-c:v', 'libx264', '-crf', '17', '-preset', 'medium', '-threads', '8',
    '-color_primaries', 'bt709', '-color_trc', 'bt709', '-colorspace', 'bt709',
    '-c:a', 'aac', '-af', 'volume=4dB', '-b:a', '192k',
    '-movflags', '+faststart', '-metadata', 'title=Seoul Drive | Teheran-ro', $movie
)

& $Ffmpeg @options

if ($LASTEXITCODE -ne 0) {
    throw "Encoding failed with code $LASTEXITCODE"
}

& $Ffmpeg -hide_banner -loglevel error -xerror -i $movie -f null -

if ($LASTEXITCODE -ne 0) {
    throw 'The rendered movie did not decode successfully.'
}

$length = [math]::Round($count / 30, 2)
$size = [math]::Round((Get-Item -LiteralPath $movie).Length / 1MB, 1)

Write-Output "$count frames, $length seconds, $size MiB, $movie"
