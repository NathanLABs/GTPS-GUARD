# Memasang atau memperbarui GTPS-GUARD sebagai layanan Windows.
# Jalankan sebagai Administrator dari folder hasil ekstrak:
#   powershell -ExecutionPolicy Bypass -File install.ps1
param(
    [string] $Folder = 'C:\GTPS-GUARD'
)

$ErrorActionPreference = 'Stop'
$service = 'GTPS-GUARD'
$source = $PSScriptRoot
$Folder = [IO.Path]::GetFullPath($Folder).TrimEnd('\')
$exe = Join-Path $Folder 'GTPS-GUARD.exe'

function Stop-WithMessage([string] $Message) {
    Write-Host $Message -ForegroundColor Red
    exit 1
}

function Get-ServicePath {
    $found = Get-CimInstance Win32_Service -Filter "Name='$service'"
    if ($found) { $found.PathName.Trim('"') }
}

# izin folder ini nanti diubah, jadi jangan sampai kena folder milik program lain
function Test-Folder {
    $names = @(Get-ChildItem "$Folder\" -Force -ErrorAction SilentlyContinue | ForEach-Object Name)
    $others = @($names | Where-Object { $_ -notlike 'GTPS-GUARD-*' })
    if ($others -and $names -notcontains 'GTPS-GUARD.exe' -and $names -notcontains 'config.lastgood.json') {
        Stop-WithMessage "$Folder\ sudah berisi file lain, contohnya $($others[0]). Pilih folder yang kosong, contohnya: -Folder `"C:\GTPS-GUARD-SERVER`""
    }
}

function Test-Files {
    $list = Join-Path $source 'SHA256SUMS.txt'
    if (-not (Test-Path $list)) { Stop-WithMessage 'SHA256SUMS.txt tidak ada. Ekstrak lagi semua isi ZIP-nya ke satu folder.' }

    foreach ($line in Get-Content $list) {
        $hash, $name = $line -split '  ', 2
        $file = Join-Path $source $name
        if (-not (Test-Path -LiteralPath $file)) { Stop-WithMessage "$name tidak ada. Mungkin dikarantina antivirus, atau ZIP-nya belum diekstrak semua." }
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hash) { Stop-WithMessage "$name rusak atau sudah diubah. Unduh ulang ZIP-nya." }
        $name
    }
}

function Stop-Guard {
    if (Get-Service $service -ErrorAction SilentlyContinue) { Stop-Service $service -Force }

    # service dianggap berhenti sedikit lebih dulu daripada prosesnya
    foreach ($i in 1..50) {
        if (-not (Get-Process $service -ErrorAction SilentlyContinue)) { return }
        Start-Sleep -Milliseconds 200
    }
    Stop-WithMessage 'GTPS-GUARD masih jalan di jendela lain. Ketik exit di sana dulu, lalu ulangi.'
}

function Backup-Config {
    $files = Get-ChildItem $Folder -Filter 'config*.json' -File -ErrorAction SilentlyContinue
    if (-not $files) { return }

    $backups = Join-Path $Folder 'backup'
    $target = Join-Path $backups (Get-Date -Format 'yyyyMMdd-HHmmss')
    New-Item -ItemType Directory -Force $target | Out-Null
    # config.secrets.json ikut disalin, jadi yang ini cuma buat Administrator
    icacls.exe $backups /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE -ne 0) { Stop-WithMessage "Izin folder $backups tidak bisa diatur." }
    $files | Copy-Item -Destination $target
    Write-Host "Pengaturan lama disalin ke $target"

    # cukup sepuluh yang terakhir
    Get-ChildItem $backups -Directory | Where-Object Name -match '^\d{8}-\d{6}$' | Sort-Object Name -Descending |
        Select-Object -Skip 10 | Remove-Item -Recurse -Force
}

function Copy-Files([string[]] $Names) {
    foreach ($name in $Names) {
        $from = Join-Path $source $name
        $to = Join-Path $Folder $name
        if ((Test-Path -LiteralPath $to) -and (Get-FileHash -LiteralPath $from).Hash -eq (Get-FileHash -LiteralPath $to).Hash) { continue }

        New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
        try { Copy-Item -LiteralPath $from $to -Force }
        catch [IO.IOException] {
            # drivernya masih dimuat dari pemakaian sebelumnya
            sc.exe stop WinDivert | Out-Null
            Start-Sleep 2
            Copy-Item -LiteralPath $from $to -Force
        }
        Unblock-File -LiteralPath $to
    }
}

$user = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $user.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Stop-WithMessage 'Buka PowerShell sebagai Administrator, lalu jalankan lagi.'
}
if (-not [Environment]::Is64BitOperatingSystem) { Stop-WithMessage 'GTPS-GUARD butuh Windows 64-bit.' }

$installed = Get-ServicePath
if ($installed -and $installed -ne $exe) {
    Stop-WithMessage "GTPS-GUARD sudah terpasang di $(Split-Path $installed). Jalankan lagi dengan -Folder `"$(Split-Path $installed)`""
}

Test-Folder
$names = @(Test-Files)
Stop-Guard
New-Item -ItemType Directory -Force $Folder | Out-Null

# layanan ini jalan dengan hak penuh, jadi akun biasa jangan sampai bisa mengganti filenya
icacls.exe $Folder /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
if ($LASTEXITCODE -ne 0) { Stop-WithMessage "Izin folder $Folder tidak bisa diatur." }

Backup-Config
if ($source.TrimEnd('\') -ne $Folder) { Copy-Files ($names + 'SHA256SUMS.txt') }

if (-not $installed) {
    New-Service -Name $service -BinaryPathName "`"$exe`"" -DisplayName 'GTPS-GUARD' -StartupType Automatic `
        -Description 'Membantu melindungi Growtopia Private Server dari DDoS.' | Out-Null
}

# kalau mati sendiri, Windows menyalakannya lagi setelah 5, 10, lalu 60 detik
sc.exe failure $service reset= 86400 actions= restart/5000/restart/10000/restart/60000 | Out-Null
sc.exe failureflag $service 1 | Out-Null

try { Start-Service $service }
catch {
    $note = Join-Path $Folder 'gagal-mulai.txt'
    if (Test-Path $note) { Get-Content $note -Encoding UTF8 }
    Stop-WithMessage 'GTPS-GUARD sudah terpasang, tapi belum bisa mulai. Bereskan penyebabnya, lalu jalankan: Start-Service GTPS-GUARD'
}

foreach ($i in 1..20) {
    cmd.exe /c "`"$exe`" --command mode >nul 2>&1"
    if ($LASTEXITCODE -eq 0) { break }
    Start-Sleep -Milliseconds 500
}

Write-Host ''
Write-Host "GTPS-GUARD terpasang di $Folder dan menyala sendiri setiap kali server dinyalakan." -ForegroundColor Green
Write-Host ''
& $exe --command selftest
Write-Host ''
Write-Host "Selanjutnya buka $Folder\config.json, isi port game Anda, lalu jalankan $exe untuk membuka jendela perintahnya."
