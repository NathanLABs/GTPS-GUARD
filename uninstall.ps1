# Mencopot GTPS-GUARD. Pengaturan dan log dibiarkan, kecuali pakai -HapusData.
#   powershell -ExecutionPolicy Bypass -File uninstall.ps1
param(
    [string] $Folder,
    [switch] $HapusData
)

$ErrorActionPreference = 'Stop'
$service = 'GTPS-GUARD'

$user = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $user.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host 'Buka PowerShell sebagai Administrator, lalu jalankan lagi.' -ForegroundColor Red
    exit 1
}

$installed = Get-CimInstance Win32_Service -Filter "Name='$service'"
if (-not $Folder) { $Folder = if ($installed) { Split-Path $installed.PathName.Trim('"') } else { $PSScriptRoot } }
$Folder = [IO.Path]::GetFullPath($Folder).TrimEnd('\')
# folder yang sedang dipakai jendela ini tidak bisa dihapus
Set-Location $env:SystemRoot
[Environment]::CurrentDirectory = $env:SystemRoot
$exe = Join-Path $Folder 'GTPS-GUARD.exe'
$list = Join-Path $Folder 'SHA256SUMS.txt'
if (-not (Test-Path $exe) -or -not (Test-Path $list)) {
    Write-Host "GTPS-GUARD tidak ditemukan di $Folder. Sebutkan foldernya dengan -Folder." -ForegroundColor Red
    exit 1
}

if ($installed) {
    Stop-Service $service -Force
    sc.exe delete $service | Out-Null
}

foreach ($i in 1..50) {
    if (-not (Get-Process $service -ErrorAction SilentlyContinue)) { break }
    Start-Sleep -Milliseconds 200
}
if (Get-Process $service -ErrorAction SilentlyContinue) {
    Write-Host 'GTPS-GUARD masih jalan di jendela lain. Ketik exit di sana dulu, lalu ulangi.' -ForegroundColor Red
    exit 1
}

# jaga-jaga kalau tadi matinya tidak normal
& $exe --cleanup

# driver yang sama bisa dipakai program lain, jadi cuma yang dari folder ini
$driver = Get-CimInstance Win32_SystemDriver -Filter "Name='WinDivert'"
if ($driver -and $driver.PathName -like "*$Folder\*") {
    sc.exe stop WinDivert | Out-Null
    sc.exe delete WinDivert | Out-Null
    Start-Sleep 1
}

foreach ($line in Get-Content $list) {
    Remove-Item -LiteralPath (Join-Path $Folder ($line -split '  ', 2)[1]) -Force -ErrorAction SilentlyContinue
}
Remove-Item -LiteralPath $list -Force

if ($HapusData) {
    foreach ($name in 'config*.json', 'gagal-mulai.txt', 'logs', 'laporan', 'backup') {
        Get-ChildItem $Folder -Filter $name -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
    }
}

# folder yang sudah kosong saja, siapa tahu Anda menyimpan file lain di sini
Get-ChildItem $Folder -Directory -Recurse -ErrorAction SilentlyContinue | Sort-Object FullName -Descending |
    Where-Object { -not (Get-ChildItem $_.FullName -Force) } | Remove-Item -Force
$left = @(Get-ChildItem $Folder -Force)
if (-not $left) { Remove-Item $Folder -Force -ErrorAction SilentlyContinue }

Write-Host 'GTPS-GUARD sudah dicopot, dan semua aturan firewall buatannya sudah dihapus.' -ForegroundColor Green
if ($left) { Write-Host "Yang masih ada di ${Folder}: $($left.Name -join ', '). Hapus sendiri kalau sudah tidak perlu." }
elseif (Test-Path $Folder) { Write-Host "Folder $Folder sudah kosong dan boleh dihapus." }
Write-Host 'Kalau tadinya memakai proxy web, kembalikan port web di .exe GTPS ke 80 atau 443.'
