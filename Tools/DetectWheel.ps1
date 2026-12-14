$ErrorActionPreference = 'Stop'
$library = (Resolve-Path -LiteralPath "$PSScriptRoot\..\Assets\Plugins\x86_64\SeoulWheel.dll").Path

Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
using System.Text;

public static class SeoulWheelCheck
{
    [DllImport(@"$library", CallingConvention = CallingConvention.Cdecl,
        CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern int WheelDetect(StringBuilder name, int capacity);
}
"@

$device = New-Object System.Text.StringBuilder 260
$state = [SeoulWheelCheck]::WheelDetect($device, $device.Capacity)

switch ($state) {
    1 { Write-Output "DirectInput OK. $device" }
    0 { Write-Output 'DirectInput OK. No matching Logitech wheel attached.' }
    default { throw 'DirectInput initialization failed.' }
}
