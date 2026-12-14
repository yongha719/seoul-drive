param(
    [string]$CompilerTools = 'C:\Program Files\Microsoft Visual Studio\18\Community\Common7\Tools\Launch-VsDevShell.ps1'
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$artifacts = Join-Path $root 'Artifacts'
$plugins = Join-Path $root 'Assets\Plugins\x86_64'

New-Item -ItemType Directory -Force -Path $artifacts,$plugins | Out-Null
& $CompilerTools -Arch amd64 -HostArch amd64 -SkipAutomaticLocation

$arguments = @(
    '/nologo', '/std:c++17', '/EHsc', '/O2', '/MT', '/LD', '/W4', '/WX', '/utf-8',
    '/DUNICODE', '/D_UNICODE', '/guard:cf',
    "/Fo$artifacts\Wheel.obj",
    "$root\Native\Wheel.cpp",
    'dinput8.lib', 'dxguid.lib', 'user32.lib',
    '/link', '/DYNAMICBASE', '/NXCOMPAT',
    "/OUT:$plugins\SeoulWheel.dll", "/IMPLIB:$artifacts\SeoulWheel.lib"
)

& cl.exe @arguments
exit $LASTEXITCODE
