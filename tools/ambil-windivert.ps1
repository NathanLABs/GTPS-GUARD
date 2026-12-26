# Unduh WinDivert 2.2.2 dari rilis resminya ke lib\windivert.
# Hash dicek dulu, kalau beda filenya tidak dipakai.
param(
    [string] $Folder = (Join-Path $PSScriptRoot '..\lib\windivert')
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$url = 'https://github.com/basil00/WinDivert/releases/download/v2.2.2/WinDivert-2.2.2-A.zip'
$hash = '63CB41763BB4B20F600B6DE04E991A9C2BE73279E317D4D82F237B150C5F3F15'
$files = [ordered]@{
    'x64/WinDivert.dll'   = 'WinDivert.dll'
    'x64/WinDivert64.sys' = 'WinDivert64.sys'
    'LICENSE'             = 'WinDivert-LICENSE.txt'
}

$zip = Join-Path ([IO.Path]::GetTempPath()) "windivert-$([Guid]::NewGuid()).zip"
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing

    $actual = (Get-FileHash -Path $zip -Algorithm SHA256).Hash
    if ($actual -ne $hash) {
        throw "Hash tidak cocok, file tidak dipakai. Seharusnya $hash, yang didapat $actual"
    }

    New-Item -ItemType Directory -Force -Path $Folder | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($file in $files.GetEnumerator()) {
            $entry = $archive.GetEntry("WinDivert-2.2.2-A/$($file.Key)")
            if (-not $entry) { throw "$($file.Key) tidak ada di dalam ZIP" }

            $target = Join-Path $Folder $file.Value
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
            Write-Output ("{0}  {1}" -f (Get-FileHash -Path $target -Algorithm SHA256).Hash, $file.Value)
        }
    }
    finally { $archive.Dispose() }
}
finally { Remove-Item -Path $zip -ErrorAction SilentlyContinue }
