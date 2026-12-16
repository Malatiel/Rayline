#requires -Version 7.3
param(
    [string] $Executable = "$PSScriptRoot/../Client/bin/Release/net10.0-windows/Rayline.exe"
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath "$PSScriptRoot/../Client/AppIcon.ico").Path
$client = (Resolve-Path -LiteralPath $Executable).Path

# Read the same small and large resources as the tray and window without starting the client.
foreach ($size in 16, 20, 24, 28, 32, 40, 48, 64, 96, 128, 256) {
    $expectedIcon = $actualIcon = $expected = $actual = $null
    try {
        $expectedIcon = [System.Drawing.Icon]::ExtractIcon($source, 0, $size)
        $actualIcon = [System.Drawing.Icon]::ExtractIcon($client, 0, $size)
        $expected = $expectedIcon.ToBitmap()
        $actual = $actualIcon.ToBitmap()
        if ($actual.Width -ne $size -or $actual.Height -ne $size) {
            throw "Unexpected application icon dimensions for $size px."
        }
        for ($y = 0; $y -lt $size; $y++) {
            for ($x = 0; $x -lt $size; $x++) {
                if ($actual.GetPixel($x, $y).ToArgb() -ne $expected.GetPixel($x, $y).ToArgb()) {
                    throw "Embedded icon differs from AppIcon.ico at $size px ($x, $y)."
                }
            }
        }
    } finally {
        ${actual}?.Dispose()
        ${expected}?.Dispose()
        ${actualIcon}?.Dispose()
        ${expectedIcon}?.Dispose()
    }
}
Write-Output 'Application icon resources match AppIcon.ico.'
