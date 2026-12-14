param(
    [ValidateSet('Prepare', 'Build', 'Test', 'RouteTest', 'TrafficTest', 'DensityTest', 'MixedTest',
        'MergeTest', 'JunctionTest', 'QueueTest')]
    [string]$Task = 'Build',
    [string]$Editor = 'C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Unity.exe'
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$artifacts = Join-Path $root 'Artifacts'
$log = Join-Path $artifacts "$Task.log"
$method = "SeoulDrive.EditorTools.Builder.$Task"
$arguments = "-batchmode -nographics -quit -projectPath ""$root"" -logFile ""$log"" -executeMethod $method"

New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$process = Start-Process -FilePath $Editor -ArgumentList $arguments -PassThru -Wait -WindowStyle Hidden

if (Test-Path -LiteralPath $log) {
    Select-String -LiteralPath $log -Pattern 'error CS|exception:|shader error|failed building|Seoul Drive |Build completed|Build Finished|Build Result|No valid Unity|Exiting batchmode' |
        Select-Object -Last 22 -ExpandProperty Line

    if ($process.ExitCode -ne 0) {
        Get-Content -LiteralPath $log -Tail 16
    }
}

exit $process.ExitCode
