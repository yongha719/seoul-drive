param(
    [switch]$Extract
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$player = Join-Path $root 'Build'
$notes = Join-Path $player 'DataNotes'
$binary = Join-Path $root 'SeoulDrive-Windows.zip'
$project = Join-Path $root 'SeoulDrive-Source.zip'

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Write-SeoulArchive {
    param(
        [string]$Destination,
        [string]$Base,
        [string[]]$Items
    )

    $temporary = "$Destination.partial"
    $file = [System.IO.File]::Open($temporary, [System.IO.FileMode]::Create)
    $zip = [System.IO.Compression.ZipArchive]::new(
        $file,
        [System.IO.Compression.ZipArchiveMode]::Create,
        $false,
        [System.Text.Encoding]::UTF8
    )
    $level = [System.IO.Compression.CompressionLevel]::Optimal
    $index = @{}

    try {
        foreach ($relative in $Items) {
            $item = Get-Item -LiteralPath (Join-Path $Base $relative) -Force
            $files = if ($item.PSIsContainer) {
                Get-ChildItem -LiteralPath $item.FullName -File -Recurse -Force
            }
            else {
                $item
            }

            foreach ($source in $files) {
                $subpath = $source.FullName.Substring($Base.Length + 1).Replace('\', '/')
                $entry = "SeoulDrive/$subpath"

                if ($index.ContainsKey($entry)) {
                    throw "Duplicate archive entry $entry"
                }

                $index[$entry] = $source.Length

                [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $zip,
                    $source.FullName,
                    $entry,
                    $level
                ) | Out-Null
            }
        }
    }
    finally {
        $zip.Dispose()
        $file.Dispose()
    }

    $read = [System.IO.Compression.ZipFile]::OpenRead($temporary)

    try {
        if ($read.Entries.Count -ne $index.Count) {
            throw "File count did not match in $temporary"
        }

        foreach ($entry in $read.Entries) {
            if (!$index.ContainsKey($entry.FullName) -or $entry.Length -ne $index[$entry.FullName]) {
                throw "Invalid entry $($entry.FullName)"
            }
        }
    }
    finally {
        $read.Dispose()
    }

    Move-Item -LiteralPath $temporary -Destination $Destination -Force

    $hash = (Get-FileHash -LiteralPath $Destination -Algorithm SHA256).Hash
    $size = [Math]::Round((Get-Item -LiteralPath $Destination).Length / 1MB, 2)

    Write-Output "$Destination $size MiB, $($index.Count) files, SHA256 $hash"
}

New-Item -ItemType Directory -Force -Path $notes | Out-Null
Copy-Item -LiteralPath "$root\Docs\Start.txt" -Destination $player -Force

$documentation = Get-ChildItem -LiteralPath "$root\Docs" -File |
    Where-Object { $_.Extension -in '.txt', '.csv', '.md', '.json', '.jpg' }

foreach ($item in $documentation) {
    Copy-Item -LiteralPath $item.FullName -Destination $notes -Force
}

# Include the editable local street and building extracts with the attribution.
foreach ($name in 'City.json', 'Walkways.json', 'District.json', 'Blocks.json') {
    Copy-Item -LiteralPath "$root\Assets\Editor\GeometrySource\$name" -Destination $notes -Force
}

foreach ($name in 'Neighborhood.json', 'Parking.json') {
    Copy-Item -LiteralPath "$root\Assets\Resources\Route\$name" -Destination $notes -Force
}

$runtime = @(
    'SeoulDrive.exe', 'UnityPlayer.dll', 'UnityCrashHandler64.exe',
    'SeoulDrive_Data', 'MonoBleedingEdge', 'D3D12',
    'dstorage.dll', 'dstoragecore.dll', 'Start.txt', 'DataNotes',
    'Credits.txt', 'Pretendard-OFL.txt'
)
$source = @(
    'Assets', 'Models', 'Native', 'Packages', 'ProjectSettings',
    'README.md', 'Docs', '.gitignore', 'Tools\requirements.txt'
)
$headless = Get-ChildItem -LiteralPath "$root\Tools\Headless" -File |
    Where-Object { $_.Extension -in '.cs', '.csproj' }

foreach ($item in $headless) {
    $source += "Tools\Headless\$($item.Name)"
}

$scripts = Get-ChildItem -LiteralPath "$root\Tools" -File |
    Where-Object { $_.Extension -in '.ps1', '.py', '.csv' }

foreach ($script in $scripts) {
    $source += "Tools\$($script.Name)"
}

Write-SeoulArchive -Destination $binary -Base $player -Items $runtime
Write-SeoulArchive -Destination $project -Base $root -Items $source

if ($Extract) {
    $id = [DateTime]::Now.ToString('yyyyMMdd-HHmmss')
    $directory = Join-Path $root "Artifacts\Unpacked-$id"

    [System.IO.Compression.ZipFile]::ExtractToDirectory($binary, $directory)

    $copy = Join-Path $directory 'SeoulDrive'

    foreach ($item in 'SeoulDrive.exe', 'SeoulDrive_Data\Plugins\x86_64\SeoulWheel.dll', 'SeoulDrive_Data\Managed\Assembly-CSharp.dll',
        'SeoulDrive_Data\StreamingAssets\Seoul\Teheran.sdc', 'DataNotes\Architecture.md') {
        $before = Get-FileHash -LiteralPath (Join-Path $player $item)
        $after = Get-FileHash -LiteralPath (Join-Path $copy $item)

        if ($before.Hash -ne $after.Hash) {
            throw "The extracted file $item differs from the build."
        }
    }

    Write-Output "Validated extracted binaries in $copy"

    $path = "Artifacts\Unpacked-$id\SeoulDrive"
    & "$PSScriptRoot\CheckPlayer.ps1" -PlayerFolder $path -Width 1920 -Height 1080
    exit $LASTEXITCODE
}
