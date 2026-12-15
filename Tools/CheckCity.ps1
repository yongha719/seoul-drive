param(
    [ValidateSet('Verify', 'Sample', 'Signals', 'Departures', 'All', 'ArrivalTest', 'DeliveryTest', 'MetroBake', 'MetroTest', 'MetroTraffic')]
    [string]$Group = 'Sample',
    [ValidateRange(0, 4096)]
    [int]$Start = 0,
    [ValidateRange(0, 4096)]
    [int]$Count = 0,
    [string]$EditorData = 'C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Data'
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$project = "$root\Tools\Headless\CityChecks.csproj"
$artifacts = "$root\Artifacts\dotnet"

if (!(Test-Path -LiteralPath "$EditorData\Managed\UnityEngine\UnityEngine.CoreModule.dll")) {
    throw 'Set -EditorData to the Data directory of your installed Unity editor.'
}

Push-Location -LiteralPath $root

try {
    dotnet build $project -c Release --artifacts-path $artifacts "-p:EditorData=$EditorData" --nologo --verbosity quiet

    if ($LASTEXITCODE) {
        throw 'Console check build failed.'
    }

    dotnet "$artifacts\bin\CityChecks\release\CityChecks.dll" $Group $Start $Count

    if ($LASTEXITCODE) {
        throw "City check failed in $Group. Inspect the console and Artifacts directory."
    }
}
finally {
    Pop-Location
}
