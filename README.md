# GTPS-GUARD

Tool untuk membantu melindungi Growtopia Private Server (GTPS) dari DDoS, dibuat untuk Windows Server 2019/2022.

> **Masih dalam pengembangan.** Versi ini baru bisa memantau dan mencatat. Belum ada trafik yang diblokir.

## Yang sudah bisa dilakukan

- Menampilkan jumlah paket UDP, bandwidth masuk, dan koneksi TCP secara langsung.
- Mencatat kapan lonjakan paket UDP dimulai, kapan selesai, dan setinggi apa puncaknya.
- Menulis ringkasan trafik ke log setiap beberapa menit, supaya Anda tahu angka normal server Anda.
- Mengganti pengaturan tanpa mematikan tool.

Angkanya diambil dari penghitung bawaan Windows dan mencakup seluruh server, jadi trafik di luar port game ikut terhitung.

## Rencana

| Tahap | Isi | Status |
|---|---|---|
| 1 | Config, log, mode monitor | selesai |
| 2 | Filter paket game (UDP), ban, aturan firewall | belum |
| 3 | Reverse proxy untuk web dan login, rate limit, anti-slowloris | belum |
| 4 | Under Attack Mode, filter User-Agent dan Range, halaman berpassword | belum |
| 5 | Redis, Memcached, enkripsi, kompresi | belum |
| 6 | Windows Service, notifikasi Discord, selftest, installer | belum |

## Membuat dan menjalankan

Untuk membuat file `.exe` Anda perlu [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0) versi 10.0.405 atau lebih baru. VPS yang menjalankannya tidak perlu memasang .NET.

```powershell
git clone https://github.com/NathanLABs/GTPS-GUARD.git
cd GTPS-GUARD
dotnet publish src/GtpsGuard -p:PublishProfile=win-x64
```

Hasilnya ada di `publish\GTPS-GUARD.exe`. Salin file itu ke folder tersendiri di VPS, misalnya `C:\GTPS-GUARD`, lalu jalankan. File `config.json` dibuat otomatis di folder yang sama saat pertama kali dijalankan.

Angka trafik terlihat di judul jendela dan diperbarui setiap detik.

## Perintah

Ketik di jendela GTPS-GUARD, lalu tekan Enter.

| Perintah | Kegunaan |
|---|---|
| `status` | Trafik saat ini, keadaan server game, lokasi config dan log |
| `mode` | Mode yang sedang dipakai |
| `reload` | Membaca ulang `config.json` |
| `help` | Daftar perintah |
| `exit` | Menghentikan GTPS-GUARD |

Untuk memakai file pengaturan di lokasi lain, jalankan `GTPS-GUARD.exe --config D:\gtps\config.json`.

## Pengaturan

Semua pengaturan ada di `config.json`. Penjelasan dan batas nilainya ada di [docs/konfigurasi.md](docs/konfigurasi.md).

Setelah mengubah file itu, ketik `reload`. Kalau ada yang salah, pengaturan lama tetap dipakai dan letak kesalahannya ditampilkan. GTPS-GUARD juga menyimpan `config.lastgood.json`, salinan terakhir yang berhasil dipakai. Salinan itu menyelamatkan Anda kalau `config.json` rusak dan server terlanjur dinyalakan ulang.

## Log

Log ada di folder `logs`, satu file per hari, misalnya `gtps-guard-2026-12-25.log`. File lama dihapus otomatis menurut umur dan ukuran total yang Anda atur.

Di jendela console bawaan Windows Server, teks tidak bisa disorot dengan mouse. Fitur QuickEdit milik Windows sengaja dimatikan, karena satu klik saja bisa menahan semua tulisan ke layar. Untuk menyalin teks, buka file lognya, atau klik kanan judul jendela lalu pilih Edit > Mark.

## Batasan

- Tool di dalam VPS tidak bisa menahan serangan yang sudah memenuhi jaringan VPS. Kalau jaringan Anda 1 Gbps dan serangannya 5 Gbps, paketnya sudah macet sebelum sampai ke Windows. Serangan sebesar itu harus ditahan penyedia VPS.
- Deteksi serangan baru melihat jumlah paket UDP. Serangan ke web atau login belum dikenali.
- Sejauh ini baru diuji di Windows 11, belum di Windows Server.

## Menjalankan tes

```powershell
dotnet test
```

Sebagian tes menjalankan `.exe` yang sebenarnya, jadi tutup dulu GTPS-GUARD kalau sedang berjalan di komputer yang sama.
