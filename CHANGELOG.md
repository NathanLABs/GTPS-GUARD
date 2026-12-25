# Changelog

Format file ini mengikuti [Keep a Changelog](https://keepachangelog.com/id-ID/1.1.0/).

## [Belum dirilis]

### Ditambahkan

- Mode monitor: paket UDP per detik, bandwidth masuk, dan koneksi TCP untuk seluruh server.
- Deteksi awal dan akhir lonjakan paket UDP, termasuk serangan yang hidup-mati.
- `config.json` dengan komentar, pemeriksaan semua nilai sekaligus, dan saran untuk nama yang salah ketik.
- Perintah `reload` yang mempertahankan pengaturan lama bila file baru salah.
- `config.lastgood.json` sebagai cadangan bila `config.json` rusak atau hilang.
- Log harian dengan rotasi, batas umur, dan batas ukuran total.
- Perintah `status`, `mode`, `reload`, `help`, dan `exit`.
- Profil publish untuk membuat satu file `.exe` yang sudah membawa .NET.
