# GTPS-GUARD

[![uji di Windows Server](https://github.com/NathanLABs/GTPS-GUARD/actions/workflows/uji-windows.yml/badge.svg)](https://github.com/NathanLABs/GTPS-GUARD/actions/workflows/uji-windows.yml)

Tool untuk membantu melindungi Growtopia Private Server (GTPS) dari DDoS, dibuat untuk Windows Server 2019/2022.

> **Masih dalam pengembangan.** Versi ini sudah bisa menyaring paket game (UDP) dan membatasi permintaan web dan login. Bacalah bagian [Batasan](#batasan) sebelum memakainya di server sungguhan.

## Yang sudah bisa dilakukan

- Membuang paket game yang bukan dari pemain, terlalu cepat, atau ukurannya tidak wajar.
- Melindungi slot server dari permintaan masuk palsu, supaya pemain asli tetap bisa login.
- Berdiri di depan web server GTPS: membatasi request dan koneksi per IP, menutup koneksi yang sengaja dibuat lambat, dan meneruskan login apa adanya.
- Under Attack Mode: saat web diserang, browser pengunjung harus mengerjakan soal hitungan singkat dulu. Login game tidak terganggu.
- Mengunci halaman tertentu dengan password, dan menolak program menurut User-Agent atau header Range-nya.
- Berbagi daftar ban dan alamat pemain lama antar server lewat Redis atau Memcached, terenkripsi.
- Memblokir alamat dengan `ban` dan `blacklist`, termasuk satu jaringan sekaligus, dan mengecualikan alamat dengan `whitelist`.
- Menampilkan jumlah pemain, paket per detik, bandwidth, dan alasan paket dibuang.
- Mencatat kapan serangan dimulai, kapan selesai, dan setinggi apa puncaknya.

Pertama kali dijalankan, GTPS-GUARD memakai mode `monitor`: semuanya dihitung, tidak ada yang diblokir.

## Rencana

| Tahap | Isi | Status |
|---|---|---|
| 1 | Config, log, mode monitor | selesai |
| 2 | Filter paket game (UDP), ban, aturan firewall | selesai |
| 3 | Reverse proxy untuk web dan login, rate limit, anti-slowloris | selesai |
| 4 | Under Attack Mode, filter User-Agent dan Range, halaman berpassword | selesai |
| 5 | Redis, Memcached, enkripsi, kompresi | selesai |
| 6 | Windows Service, notifikasi Discord, installer | belum |

## Membuat file .exe

Anda perlu [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0) versi 10.0.405 atau lebih baru di komputer yang membuatnya. VPS tidak perlu memasang .NET.

```powershell
git clone https://github.com/NathanLABs/GTPS-GUARD.git
```

```powershell
cd GTPS-GUARD
```

```powershell
powershell -ExecutionPolicy Bypass -File tools\ambil-windivert.ps1
```

```powershell
dotnet publish src/GtpsGuard -p:PublishProfile=win-x64
```

Perintah ketiga mengunduh [WinDivert](https://github.com/basil00/WinDivert) 2.2.2, driver yang dipakai untuk membaca paket game. File yang hash-nya tidak cocok dengan rilis resmi ditolak.

Beberapa antivirus menandai WinDivert sebagai berisiko, karena driver yang sama juga dipakai program lain untuk mengubah trafik jaringan. Kalau `WinDivert.dll` atau `WinDivert64.sys` hilang sendiri, periksa karantina antivirus Anda.

## Memasang di VPS

1. Salin semua isi folder `publish` ke satu folder di VPS, misalnya `C:\GTPS-GUARD`. Isinya `GTPS-GUARD.exe`, `WinDivert.dll`, `WinDivert64.sys`, dan lisensi WinDivert.
2. Nyalakan server game Anda, lalu klik kanan `GTPS-GUARD.exe` dan pilih **Run as administrator**.
3. Buka `config.json`. Isi `udpPorts` dengan port UDP server game Anda dan `slots` dengan jumlah koneksi maksimumnya. Simpan, lalu ketik `reload` di jendela GTPS-GUARD.
4. Ketik `selftest`. Yang bertanda GAGAL harus dibereskan dulu, dan solusinya ikut ditampilkan. Baris "Server game" harus LULUS; kalau tidak, port-nya salah dan tidak ada yang disaring.
5. Biarkan berjalan di mode `monitor` selama beberapa hari. Lihat `status` atau log: berapa paket yang "akan dibuang kalau protect menyala", dan apa alasannya. Di hari biasa angkanya harus kecil, tetapi jumlah paket yang terlihat tidak boleh nol.

GTPS-GUARD belum bisa menyala sendiri. Biarkan jendelanya terbuka, tinggalkan Remote Desktop dengan **Disconnect** (bukan Sign out), dan jalankan lagi setelah VPS restart.

## Melindungi web dan login

Proxy web mati secara bawaan, karena port 80 dan 443 biasanya masih dipakai `.exe` GTPS. Cara memindahkan port, memasang sertifikat, dan membaca IP asli pemain ada di [docs/web.md](docs/web.md).

Setelah proxy menyala, `.exe` GTPS melihat semua permintaan web datang dari alamat lokal `127.x.x.x`. IP asli pemain ada di header `X-Forwarded-For`.

## Menyalakan perlindungan

Ketik `mode protect`, lalu minta beberapa pemain mencoba masuk dan bermain. Kalau lancar, ketik `confirm` dalam 5 menit.

Tanpa `confirm`, mode kembali ke `monitor`. `confirm` juga ditolak kalau filternya belum jalan. Kalau sebelumnya ada minimal 10 pemain dan jumlahnya turun lebih dari separuh dalam 5 menit itu, mode juga kembali sendiri. Setelah disetujui, `protect` dipakai lagi setiap kali GTPS-GUARD dijalankan.

Kalau ada masalah, ketik `panic`. Filter berhenti membuang paket, semua aturan firewall buatan GTPS-GUARD dihapus, dan mode tetap `monitor` sampai Anda mengetik `mode protect` lagi.

## Perintah

Ketik di jendela GTPS-GUARD, lalu tekan Enter.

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
| `help` | Daftar perintah |
| `exit` | Menghentikan GTPS-GUARD |

Hati-hati dengan `ban` untuk alamat yang muncul di daftar "paling sering dibuang". Pengirim UDP bisa memalsukan alamat, jadi alamat itu bisa saja milik pemain Anda.

Untuk memakai file pengaturan di lokasi lain, jalankan `GTPS-GUARD.exe --config D:\gtps\config.json`. Pilihan lain bisa dilihat dengan `GTPS-GUARD.exe --help`.

## Pengaturan

Semua pengaturan ada di `config.json`. Penjelasan dan batas nilainya ada di [docs/konfigurasi.md](docs/konfigurasi.md).

Setelah mengubah file itu, ketik `reload`. Kalau ada yang salah, pengaturan lama tetap dipakai dan letak kesalahannya ditampilkan. GTPS-GUARD juga menyimpan `config.lastgood.json`, salinan terakhir yang berhasil dipakai. Salinan itu menyelamatkan Anda kalau `config.json` rusak dan server terlanjur dinyalakan ulang.

## Windows Firewall dan Remote Desktop

GTPS-GUARD hanya membuat aturan yang namanya diawali `GTPSGuard_`, dan hanya untuk port game dan web. Aturan yang memblokir hanya ada selama mode `protect`. Satu aturan izin, `GTPSGuard_Allow_Web`, dipasang selama proxy web menyala, dan tidak ikut dihapus `panic` supaya pemain tetap bisa login. Port Remote Desktop ditolak sejak config dibaca, jadi Anda tidak bisa terkunci dari VPS oleh tool ini.

Aturan itu dihapus saat GTPS-GUARD berhenti. Kalau VPS mati mendadak, sisanya dihapus saat GTPS-GUARD dinyalakan lagi. Kalau GTPS-GUARD tidak akan dipakai lagi, tutup dulu programnya, lalu hapus sisanya dengan menjalankan perintah ini sebagai Administrator:

```powershell
C:\GTPS-GUARD\GTPS-GUARD.exe --cleanup
```

## Kalau filternya bermasalah

Trafik game harus tetap jalan walau GTPS-GUARD bermasalah:

- Paket yang tidak bisa dipahami diloloskan.
- Kalau driver gagal dibuka, trafik lewat tanpa disaring dan dicoba lagi berkala. `status` menampilkan alasannya.
- Kalau filter macet lebih dari 1 detik, drivernya dilepas paksa supaya pemain bisa lanjut.

## Log

Log ada di folder `logs`, satu file per hari, misalnya `gtps-guard-2026-12-26.log`. File lama dihapus otomatis menurut umur dan ukuran total yang Anda atur.

Di jendela console bawaan Windows Server, teks tidak bisa disorot dengan mouse. Fitur QuickEdit milik Windows sengaja dimatikan, karena satu klik saja bisa menahan semua tulisan ke layar. Untuk menyalin teks, buka file lognya, atau klik kanan judul jendela lalu pilih Edit > Mark.

## Batasan

- Tool di dalam VPS tidak bisa menahan serangan yang sudah memenuhi jaringan VPS. Kalau jaringan Anda 1 Gbps dan serangannya 5 Gbps, paketnya sudah macet sebelum sampai ke Windows. Serangan sebesar itu harus ditahan penyedia VPS.
- Proxy web membatasi per IP. Serangan dari ribuan IP yang masing-masing pelan masih bisa memenuhi antrean ke `.exe` GTPS. Alamat yang pernah main punya jalur sendiri, tetapi pemain baru bisa gagal login selama itu.
- Under Attack Mode menahan robot sederhana. Penyerang yang menjalankan browser sungguhan atau menulis pemecah soalnya sendiri tetap bisa lewat, dan setelah itu hanya batas per IP yang menahannya. Banjir ke alamat login juga tidak bisa diberi puzzle, karena client Growtopia tidak bisa mengerjakannya.
- Kalau proxy web dan GTPS-GUARD mati, web dan login ikut mati sampai dinyalakan lagi. Menyala otomatis baru ada di tahap 6.
- Penyerang bisa memakai alamat palsu yang mengulang permintaan masuk persis seperti game. Kalau jumlahnya lebih banyak dari slot yang kosong, sebagian besar pemain dari alamat baru gagal masuk selama serangan itu, dengan atau tanpa GTPS-GUARD. Pemain yang sedang main dan alamat yang sudah pernah main tetap aman. Dalam simulasi 11 pola serangan pada server 128 slot, minimal 19 dari 20 pemain lama selalu berhasil masuk.
- Seperdelapan slot terakhir disimpan untuk pemain lama selama serangan. Jadi kalau server Anda hampir penuh, pemain baru bisa lebih sulit masuk daripada tanpa GTPS-GUARD.
- Tanpa Redis atau Memcached, alamat pemain lama hanya diingat selama GTPS-GUARD menyala. Alamat itu juga dilupakan setelah 7 hari tidak main.
- Driver WinDivert mungkin ditolak di VPS yang mengaktifkan Secure Boot. `selftest` akan memberi tahu. Dalam keadaan itu, isi `udpFilter.enabled` dengan `false`; yang tersisa hanya `ban` dan `blacklist`.
- Filter, aturan firewall, dan `.exe`-nya diuji otomatis di Windows Server 2022 milik GitHub, memakai server game tiruan. Belum pernah dicoba dengan server GTPS dan pemain sungguhan, dan belum pernah di Windows Server 2019.

## Menjalankan tes

```powershell
dotnet test
```

Tutup dulu GTPS-GUARD kalau sedang berjalan di komputer yang sama, karena sebagian tes menjalankan `.exe` yang sebenarnya. Tes yang memakai driver dan Windows Firewall sungguhan hanya jalan sebagai Administrator, dan dilewati kalau tidak.

## Lisensi komponen

Driver [WinDivert](https://reqrypt.org/windivert.html) buatan basil00 dipakai tanpa diubah, di bawah lisensi LGPLv3. Teks lisensinya ikut disalin sebagai `WinDivert-LICENSE.txt`.
