#Requires -Version 7.3
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$Version
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Packaging requires x64 PowerShell on Windows.'
}
$number = '(?:0|[1-9][0-9]*)'
$identifier = "(?:$number|[0-9]*[A-Za-z-][0-9A-Za-z-]*)"
if ($Version -cnotmatch "\A$number\.$number\.$number(?:-$identifier(?:\.$identifier)*)?\z" -or
    ($Version.Split('-')[0].Split('.') | Where-Object { $_.Length -gt 5 -or [int]$_ -gt 65534 })) {
    throw 'Expected a version such as 1.2.3 or 1.2.3-rc.1.'
}

function Assert-PlainPath([string]$Path) {
    for ($part = $Path; $part; $part = [IO.Path]::GetDirectoryName($part)) {
        if ([IO.Path]::Exists($part) -and ([IO.File]::GetAttributes($part) -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Unexpected link in a packaging path.'
        }
    }
}

function Assert-PlainTree([IO.DirectoryInfo]$Directory) {
    foreach ($item in $Directory.EnumerateFileSystemInfos()) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link in staging.' }
        if ($item -is [IO.DirectoryInfo]) { Assert-PlainTree $item }
    }
}

function Add-ZipText([IO.Compression.ZipArchive]$Zip, [string]$Name, [byte[]]$Bytes) {
    $stream = $Zip.CreateEntry($Name).Open()
    try { $stream.Write($Bytes, 0, $Bytes.Length) } finally { $stream.Dispose() }
}

function Get-ApacheLicense {
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect = $false
    $handler.UseCookies = $false
    $client = [Net.Http.HttpClient]::new($handler)
    $client.MaxResponseContentBufferSize = 11358
    try {
        $bytes = $client.GetByteArrayAsync('https://www.apache.org/licenses/LICENSE-2.0.txt').GetAwaiter().GetResult()
        if ($bytes.Length -ne 11358 -or [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) -ne
            'CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30') {
            throw 'Invalid Apache License 2.0 text.'
        }
        return ,$bytes
    } finally { $client.Dispose() }
}

$repo = [IO.Path]::GetDirectoryName($PSScriptRoot)
if ($OutputDirectory -notmatch '\A[A-Za-z]:[\\/]' -or [IO.Path]::Exists($OutputDirectory) -or
    [IO.DriveInfo]::new($OutputDirectory).DriveType -ne 'Fixed') {
    throw 'Provide a new absolute output directory on a local drive.'
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
Assert-PlainPath $OutputDirectory
$temporary = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
Assert-PlainPath $temporary
if (($temporary + '\').StartsWith($repo + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Set TEMP outside the checkout.'
}
$stage = [IO.Directory]::CreateTempSubdirectory('rayline-publish-')
try {
    $publish = Join-Path $stage.FullName 'published'
    $artifacts = Join-Path $stage.FullName 'artifacts'
    $publishArgs = @(
        'publish', (Join-Path $repo 'Windows/Client'), '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        "-p:Version=$Version", '-p:RestoreLockedMode=true', '-p:DebugType=None', '-p:DebugSymbols=false',
        '-p:SatelliteResourceLanguages=ru', '--disable-build-servers', '--artifacts-path', $artifacts, '-o', $publish
    )
    & dotnet.exe @publishArgs
    if ($LASTEXITCODE -ne 0) { throw 'Windows publish failed.' }
    Assert-PlainTree $stage

    # Select binaries from the resolved runtime graph, never by zipping the whole publish directory.
    $files = @{}
    foreach ($name in 'Rayline.exe', 'Rayline.deps.json', 'Rayline.runtimeconfig.json') {
        $files[$name] = Join-Path $publish $name
    }
    $deps = Get-Content -LiteralPath $files['Rayline.deps.json'] -Raw | ConvertFrom-Json -AsHashtable
    if ($deps.runtimeTarget.name -cne '.NETCoreApp,Version=v10.0/win-x64') { throw 'Unexpected runtime target.' }
    $target = $deps.targets[$deps.runtimeTarget.name]
    $packs = @{}
    foreach ($dependency in $target.GetEnumerator()) {
        if ($dependency.Key -match '\A(?:runtimepack\.)?(Microsoft\.(?:NETCore|WindowsDesktop)\.App\.Runtime\.win-x64)/(10\.0\.[0-9]+)\z') {
            $packs[$Matches[1].ToLowerInvariant()] = $Matches[2]
        } elseif ($dependency.Key -notin "Rayline/$Version", "Rayline.Core/$Version", 'ZXing.Net/0.16.11') {
            throw "Unexpected runtime dependency '$($dependency.Key)'."
        }
        foreach ($kind in 'runtime', 'native', 'resources') {
            if (!$dependency.Value.Contains($kind)) { continue }
            foreach ($asset in $dependency.Value[$kind].GetEnumerator()) {
                $name = [IO.Path]::GetFileName($asset.Key)
                if ($name -notmatch '\A[A-Za-z0-9_.-]+\.(?:dll|exe)\z') { throw 'Unexpected runtime file type.' }
                if ($kind -eq 'resources') {
                    $locale = $asset.Value.locale
                    if ($locale -notmatch '\A[a-z]{2,3}(?:-[a-z]{2,4})?\z') { throw 'Invalid resource locale.' }
                    $name = "$locale/$name"
                }
                $files[$name] = Join-Path $publish $name
            }
        }
    }
    # Windows Desktop satellite assemblies are absent from the self-contained deps.json.
    foreach ($name in @($files.Keys)) {
        if ($name -notmatch '\A[A-Za-z0-9_.-]+\.dll\z') { continue }
        $resource = 'ru/' + [IO.Path]::ChangeExtension($name, 'resources.dll')
        $path = Join-Path $publish $resource
        if ([IO.File]::Exists($path)) { $files[$resource] = $path }
    }
    foreach ($name in 'Rayline.dll', 'Rayline.Core.dll', 'zxing.dll', 'System.Windows.Forms.dll',
             'ru/System.Windows.Forms.resources.dll',
             'System.Private.CoreLib.dll', 'coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll') {
        if (!$files.ContainsKey($name)) { throw "Missing runtime component '$name'." }
    }

    $assets = Get-ChildItem -LiteralPath $artifacts -Filter 'project.assets.json' -Recurse -File | Select-Object -First 1
    $restore = Get-Content -LiteralPath $assets.FullName -Raw | ConvertFrom-Json -AsHashtable
    $files['LICENSE'] = Join-Path $repo 'LICENSE'
    foreach ($pack in 'microsoft.netcore.app.runtime.win-x64', 'microsoft.windowsdesktop.app.runtime.win-x64') {
        if (!$packs.ContainsKey($pack)) { throw "Missing runtime pack '$pack'." }
        $notices = if ($pack -like 'microsoft.netcore.*') { 'LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT' } else { 'LICENSE' }
        foreach ($notice in $notices) {
            $path = $null
            foreach ($base in $restore.packageFolders.Keys) {
                $candidate = [IO.Path]::Combine($base, $pack, $packs[$pack], $notice)
                if ([IO.File]::Exists($candidate)) { $path = $candidate; break }
            }
            if (!$path) { throw "Missing $notice in $pack." }
            $files["licenses/$pack/$notice"] = $path
        }
    }

    $apache = Get-ApacheLicense
    $credits = 'ZXing.Net 0.16.11 by Michael Jahn, Apache-2.0. https://github.com/micjahn/ZXing.Net'
    $name = 'rayline-windows-x64.zip'
    $archive = Join-Path $stage.FullName $name
    $zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in ($files.Keys | Sort-Object)) {
            $path = $files[$entry]
            Assert-PlainPath $path
            if (![IO.File]::Exists($path) -or ([IO.FileInfo]::new($path)).Length -eq 0) {
                throw "Missing or empty release file '$entry'."
            }
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $path, $entry)
        }
        Add-ZipText $zip 'licenses/ZXing.Net/NOTICE.txt' ([Text.Encoding]::UTF8.GetBytes($credits))
        Add-ZipText $zip 'licenses/ZXing.Net/LICENSE-2.0.txt' $apache
    } finally { $zip.Dispose() }
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    $checksum = "$archive.sha256"
    $stream = [IO.File]::Open($checksum, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes("$hash  $name" + [Environment]::NewLine)
        $stream.Write($bytes, 0, $bytes.Length)
    } finally { $stream.Dispose() }
    $null = New-Item -ItemType Directory -Path $OutputDirectory
    Assert-PlainPath $OutputDirectory
    [IO.File]::Copy($archive, (Join-Path $OutputDirectory $name), $false)
    [IO.File]::Copy($checksum, (Join-Path $OutputDirectory "$name.sha256"), $false)
} finally {
    if ($stage.Parent.FullName -ne $temporary -or !$stage.Name.StartsWith('rayline-publish-')) {
        throw 'Refusing to remove an unexpected staging directory.'
    }
    Assert-PlainPath $stage.FullName
    Assert-PlainTree $stage
    Remove-Item -LiteralPath $stage.FullName -Recurse
}
