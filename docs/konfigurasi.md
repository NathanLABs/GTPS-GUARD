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
| `mode` | `"monitor"` | `"monitor"`, `"protect"` |

`monitor` hanya mencatat dan tidak memblokir siapa pun. `protect` membuang paket game yang mencurigakan dan memblokir alamat yang diban.

Mode juga bisa diganti lewat perintah `mode protect` dan `mode monitor`. Yang dipakai adalah keputusan terakhir. Kalau Anda mengetik `mode protect` padahal di file tertulis `monitor`, GTPS-GUARD tetap memakai `protect` setelah restart, sampai Anda mengganti salah satunya lagi.

Mode `protect` dengan batas yang belum pernah dicoba harus disetujui dengan perintah `confirm` dalam 5 menit. Kalau tidak, mode kembali ke `monitor`. Ini juga berlaku setelah Anda mengubah `game` atau `udpFilter`. `confirm` ditolak selama filternya belum jalan, karena berarti batasnya juga belum dicoba.

## game

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `udpPorts` | `[17091]` | 1 sampai 16 port, masing-masing 1 sampai 65535 |
| `slots` | `128` | 20 sampai 4095 |

`udpPorts` adalah port UDP server game Anda. Kalau servernya memakai beberapa port, tulis semuanya: `[17091, 17092]`. Port lain tidak disaring.

Port Remote Desktop (3389, atau port pengganti yang Anda atur di Windows) tidak boleh ditulis di sini.

`slots` adalah jumlah koneksi maksimum di server game, yaitu angka `peerCount` di `enet_host_create`. Angka ini **tidak** membatasi jumlah pemain. Gunanya untuk menghitung berapa koneksi setengah jadi yang masih aman. Koneksi setengah jadi adalah permintaan masuk yang sudah dijawab server tetapi tidak dilanjutkan pengirimnya, dan masing-masing menahan satu slot selama sekitar 30 detik.

Selama koneksi setengah jadi masih di bawah 10% dari `slots`, semua permintaan masuk diterima. Lewat dari itu:

- Alamat baru harus mengulang permintaannya sekali. Game melakukannya sendiri dalam setengah detik.
- Kalau slot kosong tinggal separuh, alamat baru diterima sedikit demi sedikit, sekitar 4 per detik untuk 128 slot.
- Kalau slot kosong tinggal seperdelapan, alamat baru ditolak dulu. Sisanya disimpan untuk pemain lama.

Pemain yang sedang main tidak terpengaruh. Pemain lama, yaitu alamat yang sudah pernah main minimal satu menit sejak GTPS-GUARD menyala, punya jalur sendiri dan tidak kena aturan di atas.

Kalau `slots` diisi terlalu kecil, GTPS-GUARD memakai jumlah pemain yang terlihat sebagai gantinya. Tetap isi dengan benar, supaya perlindungannya pas.

## web

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `ports` | `[80, 443]` | 1 sampai 16 port, masing-masing 1 sampai 65535 |

Port web dan login. Di versi ini daftar tersebut hanya dipakai untuk memblokir alamat yang diban. Port Remote Desktop tidak boleh ditulis di sini.

## udpFilter

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `enabled` | `true` | `true`, `false` |
| `packetsPerSecondPerIp` | `2000` | 100 sampai 1000000 |
| `kilobytesPerSecondPerIp` | `2000` | 50 sampai 1000000 |
| `connectionsPerIp` | `30` | 3 sampai 4095 |

Filter ini memakai driver WinDivert dan hanya melihat paket ke `game.udpPorts`. Isi `enabled` dengan `false` kalau drivernya tidak bisa dipakai di server Anda. Mode `protect` tetap bisa menyala, tetapi yang bekerja hanya `ban` dan `blacklist` lewat Windows Firewall.

Batas per IP sengaja longgar, karena banyak pemain seluler bisa memakai satu alamat yang sama. Selain jatah bersama itu, setiap pemain yang sedang main punya jatah sendiri 100 paket per detik. Jadi satu pengganggu di alamat yang sama tidak membuat pemain lain ikut terputus.

`connectionsPerIp` membatasi berapa koneksi game yang boleh dibuka satu alamat. Naikkan kalau pemain Anda banyak yang bermain dari warnet, sekolah, atau satu operator.

Untuk IPv6, satu "alamat" berarti satu jaringan /64, karena satu rumah biasanya mendapat jaringan sebesar itu.

### Kenapa paket dibuang

Perintah `status` dan ringkasan di log menyebut alasannya:

| Tulisan | Artinya |
|---|---|
| diban | alamatnya ada di daftar ban atau `blacklist` |
| ukuran aneh | isinya kosong, 1 byte, atau lebih dari 4096 byte. Game tidak pernah mengirim seperti itu |
| bukan pemain | alamat ini belum pernah dibalas server game, dan paketnya bukan permintaan masuk |
| terlalu cepat | jatah alamat ini habis |
| koneksi dari satu IP kebanyakan | sudah mencapai `connectionsPerIp`, atau ada 10 koneksi setengah jadi (lebih banyak untuk pemain lama) |
| disuruh mengulang | permintaan masuk harus dikirim ulang karena sedang ramai |
| koneksi baru penuh | slot kosong tinggal sedikit karena koneksi setengah jadi |

Paket yang tidak bisa dipahami diloloskan dan dihitung sebagai "belum pasti".

Alasan "bukan pemain" baru dipakai setelah filter mengamati 10 detik dan melihat server game membalas seseorang. Kalau balasan server tidak terlihat selama 5 detik, misalnya karena server kosong, alasan itu dimatikan dulu. Filter lebih baik kelolosan daripada memutus pemain asli.

Di mode `monitor` keputusan yang sama tetap dihitung, tetapi paketnya tidak dibuang. Lihat angka itu dulu sebelum menyalakan `protect`.

## access

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `whitelist` | `[]` | paling banyak 5000 alamat atau jaringan |
| `blacklist` | `[]` | paling banyak 5000 alamat atau jaringan |

Tulis alamat tunggal seperti `"203.0.113.7"`, atau jaringan seperti `"203.0.113.0/24"` dan `"2001:db8::/32"`. Paling lebar /8 untuk IPv4 dan /16 untuk IPv6.

`blacklist` memblokir terus sampai dihapus dari file. Alamat komputer sendiri, seperti `127.0.0.1` dan `::1`, tidak bisa dimasukkan ke sini. `whitelist` menang atas `blacklist` dan ban, dan tidak kena batas paket maupun `connectionsPerIp`. Pemeriksaan ukuran dan "bukan pemain" tetap berlaku untuknya, karena pengirim UDP bisa memalsukan alamat.

Alamat juga bisa ditambahkan tanpa menyentuh file ini, dengan `whitelist add 203.0.113.7`.

## ban

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `minutes` | `[10, 60, 1440]` | 1 sampai 10 angka yang makin besar, paling lama 43200 |
| `forgetAfterHours` | `24` | 1 sampai 720 |

Lama ban untuk alamat yang sama: pertama 10 menit, kedua 1 jam, ketiga dan seterusnya 24 jam. Kalau alamat itu bersih selama `forgetAfterHours` setelah ban terakhirnya selesai, hitungannya mulai dari awal lagi.

Ban hilang kalau GTPS-GUARD dimatikan. Untuk blokir permanen, pakai `access.blacklist`.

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

Yang dihitung adalah semua paket UDP yang masuk ke server, termasuk yang menuju port tertutup dan yang dibuang filter GTPS-GUARD. Paket yang sudah dibuang Windows Firewall mungkin tidak ikut terhitung.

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

Kalau ada beberapa nilai yang salah, semuanya ditampilkan sekaligus. Salah tulis JSON, misalnya kurang koma, ditampilkan satu per satu.

Untuk kembali ke pengaturan bawaan, hentikan GTPS-GUARD, hapus `config.json`, `config.lastgood.json`, dan `config.state.json`, lalu jalankan lagi. Alamat dari perintah `whitelist add` ikut hilang.

## File config.state.json

File ini dibuat GTPS-GUARD sendiri di sebelah `config.json`. Isinya mode terakhir yang Anda pilih lewat perintah, batas yang sudah Anda setujui dengan `confirm`, dan alamat dari perintah `whitelist add`. Anda tidak perlu mengubahnya.

Kalau file ini rusak, GTPS-GUARD menyala di mode `monitor` dan memberi tahu Anda. Isi lamanya disalin ke `config.state.rusak.json`, jadi alamat whitelist Anda masih bisa dilihat di sana.
