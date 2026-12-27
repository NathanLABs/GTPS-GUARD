# Memasang, mematikan paksa, memperbarui, lalu mencopot rilis yang sebenarnya.
# Dijalankan GitHub Actions, jangan di server yang sedang dipakai.
param([Parameter(Mandatory)] [string] $Zip)

$ErrorActionPreference = 'Stop'
$folder = 'C:\GTPS-GUARD-TES'
$exe = "$folder\GTPS-GUARD.exe"
$extracted = Join-Path ([IO.Path]::GetTempPath()) "rilis-$([Guid]::NewGuid())"
Expand-Archive $Zip $extracted

function Assert($Condition, [string] $Message) {
    if (-not $Condition) { throw "GAGAL: $Message" }
    Write-Output "ok: $Message"
}

function Invoke-Script([string] $Name, [string[]] $Arguments) {
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$extracted\$Name" @Arguments | Out-Host
    $LASTEXITCODE
}

function Wait-Until([scriptblock] $Condition, [int] $Seconds) {
    foreach ($i in 1..($Seconds * 2)) { if (& $Condition) { return $true }; Start-Sleep -Milliseconds 500 }
    return $false
}

function Get-Rules { @(Get-NetFirewallRule -Name '*' | Where-Object DisplayName -like 'GTPSGuard_*') }

New-Item -ItemType Directory $folder | Out-Null
Set-Content "$folder\punya-orang.txt" 'jangan disentuh'
$permissions = (Get-Acl $folder).Sddl
Assert ((Invoke-Script 'install.ps1' '-Folder', $folder) -eq 1 -and (Get-Acl $folder).Sddl -eq $permissions) 'folder yang berisi file lain ditolak dan tidak diubah'
Assert ((Invoke-Script 'install.ps1' '-Folder', 'C:\') -eq 1) 'akar drive ditolak'
Remove-Item $folder -Recurse

Assert ((Invoke-Script 'install.ps1' '-Folder', $folder) -eq 0) 'install.ps1 selesai'
$service = Get-CimInstance Win32_Service -Filter "Name='GTPS-GUARD'"
Assert ($service.State -eq 'Running' -and $service.StartMode -eq 'Auto') 'layanan jalan dan menyala otomatis'
Assert ((& $exe --command mode) -like '*monitor*') 'perintah dijawab, mode awalnya monitor'
Assert (-not ((icacls $folder) -match 'Users:.*\((F|M|W)\)')) 'akun biasa tidak bisa mengubah isi foldernya'
Assert (Test-Path "$folder\config.json") 'config.json dibuat'

& $exe --command 'ban 203.0.113.7 60' | Out-Host
Assert ((& $exe --command 'mode protect') -like '*protect menyala*') 'mode protect bisa dinyalakan'
Assert (Wait-Until { (Get-Rules).Count -ge 2 } 20) 'ban masuk ke Windows Firewall'

$before = (Get-Process GTPS-GUARD).Id
Stop-Process -Id $before -Force
Assert (Wait-Until { $p = Get-Process GTPS-GUARD -ErrorAction SilentlyContinue; $p -and $p.Id -ne $before } 30) 'Windows menyalakannya lagi setelah mati paksa'
Assert (Wait-Until { (& $exe --command mode 2>$null) -like '*protect*' } 20) 'mode protect masih dipakai sesudahnya'
Assert (Wait-Until { (Get-Rules).Count -eq 0 } 20) 'sisa aturan firewall dibersihkan, ban di memori memang hilang'

$config = Get-Content "$folder\config.json" -Raw
Set-Content "$folder\config.json" ($config -replace '"slots": 128', '"slots": 256') -NoNewline
Assert ((Invoke-Script 'install.ps1' '-Folder', $folder) -eq 0) 'install.ps1 kedua kalinya jadi pembaruan'
Assert ((Get-Content "$folder\config.json" -Raw) -match '"slots": 256') 'pengaturan tidak berubah'
Assert (@(Get-ChildItem "$folder\backup" -Directory).Count -eq 1) 'pengaturan lama dicadangkan'
Assert (-not ((icacls "$folder\backup" /T) -match 'Users:')) 'cadangannya hanya bisa dibuka Administrator'

Set-Content "$folder\config.json" '{ salah'
Remove-Item "$folder\config.lastgood.json"
Restart-Service GTPS-GUARD -ErrorAction SilentlyContinue
Assert (Wait-Until { (Test-Path "$folder\gagal-mulai.txt") -and (Get-Content "$folder\gagal-mulai.txt" -Raw) -match 'baris 1' } 20) 'alasan gagal mulai ditulis ke file'
Set-Content "$folder\config.json" $config -NoNewline
Start-Service GTPS-GUARD

Assert ((Invoke-Script 'uninstall.ps1') -eq 0) 'uninstall.ps1 selesai'
Assert (-not (Get-Service GTPS-GUARD -ErrorAction SilentlyContinue)) 'layanan sudah tidak ada'
Assert (-not (Test-Path $exe) -and (Test-Path "$folder\config.json")) 'program dihapus, pengaturan dibiarkan'
Assert ((Get-Rules).Count -eq 0) 'tidak ada aturan firewall yang tertinggal'

Assert ((Invoke-Script 'install.ps1' '-Folder', $folder) -eq 0) 'bisa dipasang lagi'
Push-Location $folder
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\uninstall.ps1 -HapusData | Out-Host
$code = $LASTEXITCODE
Pop-Location
Assert ($code -eq 0 -and -not (Test-Path $folder)) 'dicopot dari foldernya sendiri dengan -HapusData, tidak ada yang tersisa'
