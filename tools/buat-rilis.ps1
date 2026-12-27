# Membuat ZIP siap dibagikan di folder artifacts.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
$name = "GTPS-GUARD-$version-win-x64"
$publish = Join-Path $root 'publish'
$artifacts = Join-Path $root 'artifacts'
$folder = Join-Path $artifacts $name

if (-not (Test-Path (Join-Path $root 'lib\windivert\WinDivert64.sys'))) { & (Join-Path $PSScriptRoot 'ambil-windivert.ps1') }

foreach ($old in $publish, $folder) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
dotnet publish (Join-Path $root 'src\GtpsGuard') -p:PublishProfile=win-x64
if ($LASTEXITCODE -ne 0) { throw 'Build gagal' }

New-Item -ItemType Directory -Force $folder | Out-Null
Copy-Item "$publish\*" $folder -Recurse
foreach ($file in 'README.md', 'CHANGELOG.md', 'LISENSI-PIHAK-KETIGA.txt', 'config.example.json', 'install.ps1', 'uninstall.ps1') {
    Copy-Item (Join-Path $root $file) $folder
}
if (Test-Path (Join-Path $root 'LICENSE')) { Copy-Item (Join-Path $root 'LICENSE') $folder }
Copy-Item (Join-Path $root 'docs') $folder -Recurse

$sums = Get-ChildItem $folder -Recurse -File | Sort-Object FullName | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.FullName.Substring($folder.Length + 1)
}
[IO.File]::WriteAllLines((Join-Path $folder 'SHA256SUMS.txt'), $sums)

$zip = "$folder.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive "$folder\*" $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
[IO.File]::WriteAllText("$zip.sha256", "$hash  $name.zip`n")
Write-Output "$zip"
Write-Output "SHA-256: $hash"
