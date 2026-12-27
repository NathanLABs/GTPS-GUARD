# GTPS-GUARD

[![uji di Windows Server](https://github.com/NathanLABs/GTPS-GUARD/actions/workflows/uji-windows.yml/badge.svg)](https://github.com/NathanLABs/GTPS-GUARD/actions/workflows/uji-windows.yml)

Tool untuk membantu melindungi Growtopia Private Server (GTPS) dari DDoS, dibuat untuk Windows Server 2019/2022.

> **Versi beta.** Semua bagiannya diuji otomatis di Windows Server 2022, tetapi belum pernah dipakai di server GTPS dengan pemain sungguhan. Bacalah bagian [Batasan](#batasan) dan mulai dari mode `monitor`.

## Yang bisa dilakukan

- Membuang paket game yang bukan dari pemain, terlalu cepat, atau ukurannya tidak wajar.
- Melindungi slot server dari permintaan masuk palsu, supaya pemain asli tetap bisa login.
- Berdiri di depan web server GTPS: membatasi request dan koneksi per IP, menutup koneksi yang sengaja dibuat lambat, dan meneruskan login apa adanya.
- Under Attack Mode: saat web diserang, browser pengunjung harus mengerjakan soal hitungan singkat dulu. Login game tidak terganggu.
- Mengunci halaman tertentu dengan password, dan menolak program menurut User-Agent atau header Range-nya.
- Berbagi daftar ban dan alamat pemain lama antar server lewat Redis atau Memcached, terenkripsi.
- Memblokir alamat dengan `ban` dan `blacklist`, termasuk satu jaringan sekaligus, dan mengecualikan alamat dengan `whitelist`.
- Menampilkan jumlah pemain, paket per detik, bandwidth, dan alasan paket dibuang.
- Mencatat kapan serangan dimulai, kapan selesai, dan setinggi apa puncaknya, dan mengabarkannya ke Discord.

Pertama kali dijalankan, GTPS-GUARD memakai mode `monitor`: semuanya dihitung, tidak ada yang diblokir.

## Memasang

Anda perlu Windows Server 2019 atau 2022 (64-bit) dan hak Administrator. .NET tidak perlu dipasang.

1. Unduh ZIP dari halaman [Releases](https://github.com/NathanLABs/GTPS-GUARD/releases), lalu ekstrak semua isinya ke satu folder.
2. Buka PowerShell sebagai Administrator di folder itu, lalu jalankan:

   ```powershell
   powershell -ExecutionPolicy Bypass -File install.ps1
   ```

3. Buka `C:\GTPS-GUARD\config.json`. Isi `udpPorts` dengan port UDP server game Anda dan `slots` dengan jumlah koneksi maksimumnya. Simpan.
4. Buka jendela perintahnya dengan menjalankan `C:\GTPS-GUARD\GTPS-GUARD.exe` sebagai Administrator. Ketik `reload`, lalu `selftest`. Yang bertanda GAGAL harus dibereskan dulu, dan solusinya ikut ditampilkan. Baris "Server game" harus LULUS; kalau tidak, port-nya salah dan tidak ada yang disaring.
5. Biarkan berjalan di mode `monitor` selama beberapa hari. Lihat `status` atau log: berapa paket yang "akan dibuang kalau protect menyala", dan apa alasannya. Di hari biasa angkanya harus kecil, tetapi jumlah paket yang terlihat tidak boleh nol.

`install.ps1` memeriksa hash semua file, menyalinnya ke `C:\GTPS-GUARD`, dan memasang GTPS-GUARD sebagai layanan Windows. Layanan ini menyala sendiri setelah server restart, dan dinyalakan lagi oleh Windows kalau mati mendadak. Untuk folder lain, tambahkan `-Folder "D:\GTPS-GUARD"`. Folder itu harus kosong atau belum ada.

Untuk mencoba tanpa memasang, klik kanan `GTPS-GUARD.exe` di folder hasil ekstrak dan pilih **Run as administrator**. GTPS-GUARD berhenti kalau jendelanya ditutup.

Beberapa antivirus menandai [WinDivert](https://github.com/basil00/WinDivert) sebagai berisiko, karena driver yang sama juga dipakai program lain untuk mengubah trafik jaringan. Kalau `WinDivert.dll` atau `WinDivert64.sys` hilang sendiri, periksa karantina antivirus Anda.

### Memeriksa file unduhan

Di sebelah ZIP ada file `.sha256`. Hash di dalamnya harus sama dengan hasil perintah ini:

```powershell
Get-FileHash .\GTPS-GUARD-1.0.0-beta.1-win-x64.zip
```

### Memperbarui

Ekstrak ZIP yang baru, lalu jalankan `install.ps1`-nya seperti saat memasang. Pengaturan Anda tidak diubah, dan salinannya disimpan di `C:\GTPS-GUARD\backup`. Selama beberapa detik game tidak disaring dan proxy web terputus.

Untuk kembali ke versi lama, jalankan `install.ps1` dari ZIP yang lama.

### Mencopot

```powershell
powershell -ExecutionPolicy Bypass -File C:\GTPS-GUARD\uninstall.ps1
```

Layanan, driver, dan semua aturan firewall buatan GTPS-GUARD dihapus. Pengaturan dan log dibiarkan; tambahkan `-HapusData` untuk menghapusnya juga. Kalau tadinya memakai proxy web, kembalikan port web di `.exe` GTPS ke 80 atau 443. Setelah itu server Anda kembali seperti semula.

## Melindungi web dan login

Proxy web mati secara bawaan, karena port 80 dan 443 biasanya masih dipakai `.exe` GTPS. Cara memindahkan port, memasang sertifikat, dan membaca IP asli pemain ada di [docs/web.md](docs/web.md).

Setelah proxy menyala, `.exe` GTPS melihat semua permintaan web datang dari alamat lokal `127.x.x.x`. IP asli pemain ada di header `X-Forwarded-For`.

## Menyalakan perlindungan

Ketik `mode protect`, lalu minta beberapa pemain mencoba masuk dan bermain. Kalau lancar, ketik `confirm` dalam 5 menit.

Tanpa `confirm`, mode kembali ke `monitor`. `confirm` juga ditolak kalau filternya belum jalan. Kalau sebelumnya ada minimal 10 pemain dan jumlahnya turun lebih dari separuh dalam 5 menit itu, mode juga kembali sendiri. Setelah disetujui, `protect` dipakai lagi setiap kali GTPS-GUARD dijalankan.

Kalau ada masalah, ketik `panic`. Filter berhenti membuang paket, semua aturan firewall buatan GTPS-GUARD dihapus, dan mode tetap `monitor` sampai Anda mengetik `mode protect` lagi.

## Perintah

Jalankan `GTPS-GUARD.exe` sebagai Administrator, ketik perintahnya, lalu tekan Enter. Kalau GTPS-GUARD sudah jalan sebagai layanan, jendela itu tersambung ke sana, dan `exit` hanya menutup jendelanya.

| Perintah | Kegunaan |
|---|---|
| `status` | Trafik, pemain, apa yang dibuang, dan keadaan server |
| `mode`, `mode monitor`, `mode protect` | Melihat atau mengganti mode |
| `confirm` | Menyetujui mode `protect` setelah dicoba |
| `panic` | Mematikan semua pemblokiran sekarang juga |
| `attack`, `attack on`, `attack off`, `attack auto` | Melihat atau mengatur Under Attack Mode |
| `ban 203.0.113.7` | Memblokir alamat 10 menit, lalu 1 jam, lalu 24 jam kalau diulang |
| `ban 203.0.113.0/24 30` | Memblokir satu jaringan selama 30 menit |
| `ban` | Daftar ban yang sedang berjalan |
| `unban 203.0.113.7` | Mencabut ban |
| `whitelist`, `whitelist add <ip>`, `whitelist remove <ip>` | Alamat yang bebas dari ban, blacklist, dan batas per IP |
| `selftest` | Memeriksa apakah server siap dilindungi |
| `reload` | Membaca ulang `config.json` |
| `report` | Membuat ZIP laporan untuk dikirim saat ada masalah |
| `help` | Daftar perintah |
| `exit` | Menghentikan GTPS-GUARD, atau menutup jendela kalau jalan sebagai layanan |

Hati-hati dengan `ban` untuk alamat yang muncul di daftar "paling sering dibuang". Pengirim UDP bisa memalsukan alamat, jadi alamat itu bisa saja milik pemain Anda.

Satu perintah juga bisa dikirim dari skrip, contohnya `GTPS-GUARD.exe --command mode protect`. Layanannya dihentikan dan dinyalakan dengan `Stop-Service GTPS-GUARD` dan `Start-Service GTPS-GUARD`.

`report` menyamarkan alamat IP dan menghapus password, tetapi baca dulu isinya sebelum dikirim ke orang lain.

Untuk memakai file pengaturan di lokasi lain, jalankan `GTPS-GUARD.exe --config D:\gtps\config.json`. Pilihan lain bisa dilihat dengan `GTPS-GUARD.exe --help`.

## Pengaturan

Semua pengaturan ada di `config.json`. Penjelasan dan batas nilainya ada di [docs/konfigurasi.md](docs/konfigurasi.md).

Setelah mengubah file itu, ketik `reload`. Kalau ada yang salah, pengaturan lama tetap dipakai dan letak kesalahannya ditampilkan. GTPS-GUARD juga menyimpan `config.lastgood.json`, salinan terakhir yang berhasil dipakai. Salinan itu menyelamatkan Anda kalau `config.json` rusak dan server terlanjur dinyalakan ulang.

## Windows Firewall dan Remote Desktop

GTPS-GUARD hanya membuat aturan yang namanya diawali `GTPSGuard_`, dan hanya untuk port game dan web. Aturan yang memblokir hanya ada selama mode `protect`. Satu aturan izin, `GTPSGuard_Allow_Web`, dipasang selama proxy web menyala, dan tidak ikut dihapus `panic` supaya pemain tetap bisa login. Port Remote Desktop ditolak sejak config dibaca, jadi Anda tidak bisa terkunci dari VPS oleh tool ini.

Aturan itu dihapus saat GTPS-GUARD berhenti. Kalau VPS mati mendadak, sisanya dihapus saat GTPS-GUARD menyala lagi. `uninstall.ps1` juga menghapusnya. Kalau tidak memakai pemasang, tutup dulu programnya, lalu jalankan `GTPS-GUARD.exe --cleanup` sebagai Administrator.

Port game (UDP 17091) dan port web (TCP 80 dan 443) juga harus dibuka di firewall milik penyedia VPS. Untuk port game di Windows Firewall, aturan yang dulu Anda buat untuk server game tetap dipakai.

## Kalau filternya bermasalah

Trafik game harus tetap jalan walau GTPS-GUARD bermasalah:

- Paket yang tidak bisa dipahami diloloskan.
- Kalau driver gagal dibuka, trafik lewat tanpa disaring dan dicoba lagi berkala. `status` menampilkan alasannya.
- Kalau filter macet lebih dari 1 detik, drivernya dilepas paksa supaya pemain bisa lanjut.
- Kalau proxy web berhenti menerima koneksi, proxy dinyalakan ulang. Kalau seluruh programnya mati, Windows menyalakannya lagi dalam 5 detik.

## Log

Log ada di folder `logs`, satu file per hari, misalnya `gtps-guard-2026-12-26.log`. File lama dihapus otomatis menurut umur dan ukuran total yang Anda atur.

Di jendela console bawaan Windows Server, teks tidak bisa disorot dengan mouse. Fitur QuickEdit milik Windows sengaja dimatikan, karena satu klik saja bisa menahan semua tulisan ke layar. Untuk menyalin teks, buka file lognya, atau klik kanan judul jendela lalu pilih Edit > Mark.

## Batasan

- Tool di dalam VPS tidak bisa menahan serangan yang sudah memenuhi jaringan VPS. Kalau jaringan Anda 1 Gbps dan serangannya 5 Gbps, paketnya sudah macet sebelum sampai ke Windows. Serangan sebesar itu harus ditahan penyedia VPS.
- Proxy web membatasi per IP. Serangan dari ribuan IP yang masing-masing pelan masih bisa memenuhi antrean ke `.exe` GTPS. Alamat yang pernah main punya jalur sendiri, tetapi pemain baru bisa gagal login selama itu.
- Under Attack Mode menahan robot sederhana. Penyerang yang menjalankan browser sungguhan atau menulis pemecah soalnya sendiri tetap bisa lewat, dan setelah itu hanya batas per IP yang menahannya. Banjir ke alamat login juga tidak bisa diberi puzzle, karena client Growtopia tidak bisa mengerjakannya.
- Kalau proxy web dipakai, login lewat GTPS-GUARD. Selama GTPS-GUARD mati atau diperbarui, pemain tidak bisa login.
- Penyerang bisa memakai alamat palsu yang mengulang permintaan masuk persis seperti game. Kalau jumlahnya lebih banyak dari slot yang kosong, sebagian besar pemain dari alamat baru gagal masuk selama serangan itu, dengan atau tanpa GTPS-GUARD. Pemain yang sedang main dan alamat yang sudah pernah main tetap aman. Dalam simulasi 11 pola serangan pada server 128 slot, minimal 19 dari 20 pemain lama selalu berhasil masuk.
- Seperdelapan slot terakhir disimpan untuk pemain lama selama serangan. Jadi kalau server Anda hampir penuh, pemain baru bisa lebih sulit masuk daripada tanpa GTPS-GUARD.
- Tanpa Redis atau Memcached, alamat pemain lama hanya diingat selama GTPS-GUARD menyala. Alamat itu juga dilupakan setelah 7 hari tidak main.
- Driver WinDivert mungkin ditolak di VPS yang mengaktifkan Secure Boot. `selftest` akan memberi tahu. Dalam keadaan itu, isi `udpFilter.enabled` dengan `false`; yang tersisa hanya `ban` dan `blacklist`.
- Filter, aturan firewall, dan `.exe`-nya diuji otomatis di Windows Server 2022 milik GitHub, memakai server game tiruan. Belum pernah dicoba dengan server GTPS dan pemain sungguhan, dan belum pernah di Windows Server 2019.

## Membuat dari kode sumber

Anda perlu [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0) versi 10.0.405 atau lebih baru.

```powershell
git clone https://github.com/NathanLABs/GTPS-GUARD.git
```

```powershell
cd GTPS-GUARD
```

```powershell
powershell -ExecutionPolicy Bypass -File tools\buat-rilis.ps1
```

Hasilnya ZIP yang siap dipasang, di folder `artifacts`. Skrip itu juga mengunduh WinDivert 2.2.2 dan menolaknya kalau hash-nya tidak cocok dengan rilis resmi.

## Menjalankan tes

```powershell
dotnet test
```

Tutup dulu GTPS-GUARD kalau sedang berjalan di komputer yang sama, karena sebagian tes menjalankan `.exe` yang sebenarnya. Tes yang memakai driver dan Windows Firewall sungguhan hanya jalan sebagai Administrator, dan dilewati kalau tidak.

## Lisensi

GTPS-GUARD memakai [lisensi MIT](LICENSE): bebas dipakai, diubah, dan dibagikan, asalkan nama pembuatnya tetap dicantumkan. Tool ini diberikan apa adanya, tanpa jaminan.

Driver [WinDivert](https://reqrypt.org/windivert.html) buatan basil00 dipakai tanpa diubah, di bawah lisensi LGPLv3. Teksnya ada di `WinDivert-LICENSE.txt` di dalam ZIP. Komponen lain dan lisensinya ada di [LISENSI-PIHAK-KETIGA.txt](LISENSI-PIHAK-KETIGA.txt).
