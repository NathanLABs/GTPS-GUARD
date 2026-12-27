# Changelog

Format file ini mengikuti [Keep a Changelog](https://keepachangelog.com/id-ID/1.1.0/).

## [1.0.0-beta.1] - belum dirilis

### Ditambahkan

- Layanan Windows yang menyala sendiri setelah restart dan dinyalakan lagi kalau mati mendadak.
- `install.ps1` untuk memasang dan memperbarui, lengkap dengan cadangan pengaturan, dan `uninstall.ps1` untuk mencopot.
- Jendela perintah yang tersambung ke layanan, dan `--command` untuk mengirim perintah dari skrip.
- Kabar ke Discord saat serangan mulai dan selesai.
- Perintah `report` yang membuat ZIP laporan dengan alamat IP disamarkan dan password dihapus.
- Daftar lisensi semua komponen dan hash SHA-256 untuk setiap file.
- Penyimpanan bersama lewat Redis atau Memcached untuk daftar ban dan alamat pemain lama, dengan memori sendiri sebagai cadangan.
- Enkripsi AES-256-GCM untuk data di penyimpanan itu, dan pilihan kompresi LZW, Brotli, Zstd, Zlib, GZip, atau Snappy.
- Under Attack Mode: halaman tunggu dengan puzzle proof-of-work, menyala sendiri saat web diserang atau lewat perintah `attack`.
- Log puzzle satu baris per kejadian yang bisa dibaca Fail2Ban.
- Whitelist dan blacklist User-Agent, dan aturan header `Range` per alamat.
- Halaman berpassword (`web.protectedAreas`) khusus HTTPS, dengan hash PBKDF2 dari `--password`.
- Deteksi serangan ke web.
- Proxy web di depan `.exe` GTPS untuk port 80 dan 443. Isi login tidak diubah, dan IP asli diteruskan lewat `X-Forwarded-For`.
- Batas request, koneksi baru, dan koneksi bersamaan per IP, dengan jatah terpisah untuk login, file game, dan halaman lain.
- Penahan slowloris: batas waktu header, koneksi diam, kecepatan minimum, dan ukuran request.
- Ban otomatis khusus web untuk alamat yang terus melanggar.
- Sertifikat `.pfx`, boleh lebih dari satu, yang dimuat ulang sendiri saat filenya diganti.
- Pilihan `--secret` untuk menyimpan password dengan enkripsi Windows, dan `--pem` untuk mengubah `.crt` dan `.key` menjadi `.pfx`.
- `selftest` memeriksa port, sertifikat, web server GTPS, dan jalur login.
- Mode `protect` yang harus disetujui dengan `confirm` dalam 5 menit. Mode kembali sendiri ke `monitor` kalau tidak disetujui, atau kalau jumlah pemain anjlok.
- Filter paket game (UDP) memakai WinDivert: batas paket dan data per IP, batas koneksi per IP, dan perlindungan slot server dari permintaan masuk palsu.
- Perintah `ban` dan `unban` dengan lama 10 menit, 1 jam, lalu 24 jam, yang berakhir sendiri.
- Whitelist dan blacklist untuk alamat dan jaringan CIDR, IPv4 dan IPv6.
- Aturan Windows Firewall berawalan `GTPSGuard_` untuk port game dan web, dihapus saat berhenti dan saat dinyalakan lagi setelah crash.
- Perintah `panic` untuk mematikan semua pemblokiran, dan `selftest` untuk memeriksa kesiapan server.
- Pilihan `--cleanup` untuk menghapus sisa aturan firewall.
- Mode monitor: paket UDP per detik, bandwidth masuk, dan koneksi TCP untuk seluruh server.
- Deteksi awal dan akhir lonjakan paket UDP, termasuk serangan yang hidup-mati.
- `config.json` dengan komentar, pemeriksaan semua nilai sekaligus, dan saran untuk nama yang salah ketik.
- Perintah `reload` yang mempertahankan pengaturan lama bila file baru salah.
- `config.lastgood.json` sebagai cadangan bila `config.json` rusak atau hilang.
- Log harian dengan rotasi, batas umur, dan batas ukuran total.
- Perintah `status`, `mode`, `reload`, `help`, dan `exit`.
- Tes otomatis di Windows Server 2022 lewat GitHub Actions, termasuk driver dan Windows Firewall yang asli.
- `tools/ambil-windivert.ps1` untuk mengunduh WinDivert dari rilis resminya dan mencocokkan hash-nya.
- Profil publish untuk membuat satu file `.exe` yang sudah membawa .NET.
