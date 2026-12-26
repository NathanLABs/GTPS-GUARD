# Pengaturan config.json

`config.json` dibuat otomatis di folder `.exe` saat GTPS-GUARD pertama kali dijalankan. Contoh lengkapnya ada di [config.example.json](../config.example.json).

Setelah mengubah file ini, simpan lalu ketik `reload` di jendela GTPS-GUARD. Tidak ada pengaturan yang membutuhkan restart.

## Aturan penulisan

- Huruf besar dan kecil dibedakan. `summaryMinutes` benar, `SummaryMinutes` tidak.
- Teks memakai tanda kutip, angka tidak: `"level": "info"`, `"retentionDays": 14`.
- Angka ditulis tanpa titik pemisah: `30000`, bukan `30.000`.
- Baris yang diawali `//` adalah catatan dan tidak dibaca.
- Pengaturan yang tidak ditulis memakai nilai bawaan.
- Untuk lokasi folder, tulis `"C:/logs"` atau `"C:\\logs"`. Satu garis miring terbalik punya arti khusus di JSON.

## mode

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `mode` | `"monitor"` | `"monitor"` |

`monitor` hanya mencatat dan tidak memblokir siapa pun. Mode `protect` belum tersedia di versi ini.

## game

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `udpPorts` | `[17091]` | 1 sampai 16 port, masing-masing 1 sampai 65535 |

Port UDP server game Anda. Kalau servernya memakai beberapa port, tulis semuanya: `[17091, 17092]`. Di versi ini daftar tersebut dipakai perintah `status` untuk memeriksa apakah server game sedang menyala.

Port Remote Desktop (3389, atau port pengganti yang Anda atur di Windows) tidak boleh ditulis di sini.

## monitor

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `statusEverySeconds` | `10` | 0 sampai 3600 |
| `summaryMinutes` | `5` | 1 sampai 1440 |

`statusEverySeconds` mengatur jeda baris status di console. Isi `0` untuk mematikannya; angka di judul jendela tetap berjalan.

`summaryMinutes` mengatur jeda ringkasan trafik di log. Setiap ringkasan berisi rata-rata dan puncak selama jangka waktu itu.

## attackDetection.udp

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `packetsPerSecond` | `20000` | 100 sampai 10000000 |
| `startAfterSeconds` | `5` | 1 sampai 300 |
| `stopAfterSeconds` | `60` | 5 sampai 3600 |

Serangan dianggap mulai kalau paket UDP masuk melebihi `packetsPerSecond` selama `startAfterSeconds`. Serangan dianggap selesai kalau angkanya kembali di bawah batas selama `stopAfterSeconds` tanpa terputus.

Angka bawaan 20000 hanya titik awal. Biarkan GTPS-GUARD berjalan beberapa hari, cari nilai puncak tertinggi di ringkasan log saat server sedang ramai, lalu isi `packetsPerSecond` sekitar tiga kali lipatnya. Terlalu rendah membuat jam ramai terbaca sebagai serangan. Terlalu tinggi membuat serangan kecil tidak tercatat.

Yang dihitung adalah semua paket UDP yang masuk ke server, termasuk yang menuju port tertutup. Paket yang sudah dibuang Windows Firewall mungkin tidak ikut terhitung.

## logging

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `directory` | `"logs"` | nama folder |
| `level` | `"info"` | `"debug"`, `"info"`, `"warning"` |
| `maxFileSizeMb` | `20` | 1 sampai 500 |
| `maxTotalSizeMb` | `500` | 20 sampai 100000, minimal 2 kali `maxFileSizeMb` |
| `retentionDays` | `14` | 1 sampai 365 |

`directory` yang ditulis tanpa nama drive dihitung dari folder `config.json`. Kalau folder barunya tidak bisa ditulis, `reload` ditolak dan log tetap masuk ke folder lama. Kalau masalahnya sudah ada sejak GTPS-GUARD dinyalakan, tool tetap berjalan dan menampilkan peringatan, tetapi log tidak tersimpan sampai foldernya dibetulkan.

`level` menentukan catatan paling ringan yang ikut ditulis. Dengan `"warning"`, ringkasan trafik tidak lagi muncul, sedangkan awal dan akhir serangan tetap tercatat.

File log baru dibuat setiap hari, atau lebih cepat kalau ukurannya mencapai `maxFileSizeMb`. Yang disimpan adalah hari ini dan `retentionDays` hari sebelumnya yang punya catatan. Hari saat server mati tidak dihitung, jadi log lama tidak hilang gara-gara server lama tidak dinyalakan. File tertua juga dihapus kalau ukuran total hampir melewati `maxTotalSizeMb`. GTPS-GUARD hanya menghapus file log buatannya sendiri, jadi file lain di folder yang sama aman.

## Kalau config.json bermasalah

| Keadaan | Yang terjadi |
|---|---|
| Salah, lalu `reload` | Ditolak. Pengaturan lama tetap dipakai dan semua kesalahan ditampilkan. |
| Salah saat GTPS-GUARD dinyalakan | `config.lastgood.json` dipakai dan peringatan ditampilkan. `config.json` tidak diubah. |
| Hilang saat GTPS-GUARD dinyalakan | Dikembalikan dari `config.lastgood.json`. |
| Salah saat pertama kali dinyalakan, belum ada `config.lastgood.json` | GTPS-GUARD tidak berjalan dan semua kesalahan ditampilkan. |
| Ada nama pengaturan yang tidak dikenal saat dinyalakan | Pengaturan itu diabaikan dan peringatan ditampilkan. |

Untuk kembali ke pengaturan bawaan, hentikan GTPS-GUARD, hapus `config.json` dan `config.lastgood.json`, lalu jalankan lagi.
