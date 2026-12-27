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

Mode `protect` dengan batas yang belum pernah dicoba harus disetujui dengan perintah `confirm` dalam 5 menit. Kalau tidak, mode kembali ke `monitor`. Ini juga berlaku setelah Anda mengubah `game`, `udpFilter`, alamat web, atau jatah per IP untuk web. `confirm` ditolak selama filternya belum jalan, karena berarti batasnya juga belum dicoba.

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

Proxy di depan web server GTPS. Bacalah [web.md](web.md) dulu sebelum menyalakannya, karena port web di `.exe` GTPS harus dipindah.

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `enabled` | `false` | `true`, `false` |
| `listenAddress` | `""` | alamat IP server ini, atau `""` untuk semua alamat |
| `httpPorts` | `[80]` | sampai 16 port, boleh kosong `[]` |
| `httpsPorts` | `[443]` | sampai 16 port, boleh kosong `[]` |
| `upstream` | `"https://127.0.0.1:8444"` | alamat web server GTPS, diawali `http://` atau `https://` |
| `certificates` | `[]` | paling banyak 20 file `.pfx` |
| `trustedProxies` | `[]` | paling banyak 5000 alamat atau jaringan |
| `loginPaths` | `["/growtopia/server_data.php", "/player/"]` | paling banyak 100 alamat |
| `assetPaths` | `["/cache/", "/growtopia/cache/"]` | paling banyak 100 alamat |

Walau `enabled` masih `false`, `httpPorts` dan `httpsPorts` tetap dipakai untuk memblokir alamat yang diban lewat Windows Firewall. Port Remote Desktop tidak boleh ditulis di sini.

Kalau ada beberapa file di `certificates`, yang dipakai adalah yang namanya cocok dengan alamat yang dibuka pengunjung. Kalau tidak ada yang cocok, yang pertama dipakai. Lokasi file dihitung dari folder `config.json`.

`loginPaths` adalah alamat yang dibuka game saat login, dan `assetPaths` alamat file yang diunduh game. Yang diakhiri garis miring berarti semua isi folder itu. Huruf besar dan kecil dianggap sama.

Kalau `listenAddress`, port, `upstream`, `certificates`, `timeouts`, `connections`, atau `bodyKilobytes` diubah, proxy dinyalakan ulang saat `reload` dan koneksi yang sedang terbuka terputus. Pengaturan lain langsung berlaku.

### web.limits

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `requestsPerSecondPerIp` | `30` | 1 sampai 100000 |
| `loginsPerSecondPerIp` | `30` | 1 sampai 100000 |
| `assetsPerSecondPerIp` | `300` | 1 sampai 100000 |
| `newConnectionsPerSecondPerIp` | `50` | 1 sampai 100000 |
| `connectionsPerIp` | `200` | 10 sampai 100000 |
| `connections` | `4000` | 100 sampai 60000 |
| `upstreamRequests` | `100` | 4 sampai 10000 |
| `bodyKilobytes` | `1024` | 16 sampai 102400 |
| `refusedPerMinuteToBan` | `600` | 0, atau 30 sampai 100000 |

Halaman biasa, login, dan file game punya jatah masing-masing. Jadi orang yang membanjiri halaman web tidak menghabiskan jatah login pemain lain di IP yang sama. Jatah yang tidak terpakai terkumpul sampai 10 detik: dengan nilai `30`, satu IP boleh mengirim 300 request sekaligus, lalu 30 per detik.

Batas ini sengaja longgar karena ratusan pemain HP bisa memakai satu IP. Untuk IPv6, satu jaringan /64 dihitung sebagai satu IP.

`connections` adalah jumlah koneksi web untuk semua pengunjung. Makin sedikit tempat yang kosong, makin kecil jatah tiap IP, dan seperenam belas tempat terakhir disimpan untuk alamat yang pernah main di server Anda. Tiap koneksi memakai memori, jadi jangan dinaikkan jauh-jauh di VPS dengan RAM kecil. Sebagai gambaran, 8.000 koneksi HTTPS yang sengaja dibuat lambat menaikkan pemakaian RAM ke sekitar 290 MB.

`upstreamRequests` membatasi berapa request yang dikerjakan `.exe` GTPS pada saat yang sama. Sisanya antre paling lama 10 detik. Seperempat tempatnya disimpan untuk alamat yang pernah main. Kecilkan kalau web server Anda hanya kuat menangani sedikit request.

`refusedPerMinuteToBan` mengatur ban otomatis: alamat yang ditolak sebanyak itu dalam semenit diban dari web, 10 menit untuk yang pertama. Alamat yang ada pemainnya selalu mendapat ban paling pendek. Isi `0` untuk mematikannya.

### web.timeouts

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `headersSeconds` | `10` | 2 sampai 60 |
| `idleSeconds` | `15` | 2 sampai 300 |
| `upstreamSeconds` | `30` | 5 sampai 600 |
| `slowestBytesPerSecond` | `240` | 1 sampai 100000 |

Ini penahan slowloris, yaitu serangan yang membuka banyak koneksi lalu mengirim data sepelan mungkin. Koneksi ditutup kalau header belum lengkap dalam `headersSeconds`, kalau diam selama `idleSeconds`, atau kalau datanya lebih lambat dari `slowestBytesPerSecond` selama lebih dari 5 detik.

`upstreamSeconds` adalah lamanya menunggu jawaban dari `.exe` GTPS.

### web.underAttack

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `mode` | `"auto"` | `"auto"`, `"on"`, `"off"` |
| `difficulty` | `18` | 10 sampai 24 |
| `passMinutes` | `60` | 5 sampai 1440 |
| `logSolved` | `true` | `true`, `false` |
| `logFailed` | `true` | `true`, `false` |

Selama Under Attack Mode menyala, orang yang membuka halaman web melihat halaman tunggu dulu. Browsernya mengerjakan soal hitungan, lalu halaman aslinya terbuka sendiri. Robot sederhana yang tidak bisa menjalankan JavaScript berhenti di situ.

Client Growtopia juga tidak bisa menjalankan JavaScript, jadi `loginPaths` dan `assetPaths` tidak pernah diberi soal. Batas per IP tetap berlaku di sana. Kalau server Anda memakai alamat login lain, tambahkan ke `loginPaths` sebelum menyalakan `protect`.

`"auto"` menyalakannya saat web diserang (lihat [attackDetection.web](#attackdetectionweb)) dan mematikannya setelah tenang. Perintah `attack on`, `attack off`, dan `attack auto` mengganti pilihan ini tanpa menyentuh file, dan berlaku sampai `mode` di file diubah. Mode ini hanya bekerja selama `protect`.

`difficulty` naik satu berarti soalnya dua kali lebih lama. Dengan `18`, PC biasa selesai dalam sekejap dan HP murah sekitar 1 sampai 2 detik.

Setelah berhasil, pengunjung bebas selama `passMinutes`. Tanda lulusnya berupa cookie yang terikat ke alamat IP dan browsernya, jadi tidak bisa dipakai orang lain.

Hasilnya ditulis ke file `puzzle-<tanggal>.log` di folder log, satu baris per kejadian:

```
2026-12-27 09:06:56 puzzle berhasil ip=203.0.113.7 path=/toko
2026-12-27 09:07:02 puzzle gagal ip=203.0.113.8 alasan=tidak-dijawab path=/
```

`alasan` berisi `salah`, `kedaluwarsa`, `bukan-miliknya` (jawaban milik alamat atau browser lain), `ngawur`, atau `tidak-dijawab` (minta soal lebih dari 10 kali semenit tanpa pernah menjawab). Untuk Fail2Ban atau alat sejenis, pakai pola ini:

```
^\S+ \S+ puzzle gagal ip=<HOST>\s
```

GTPS-GUARD sendiri sudah mem-ban alamat yang terus begitu, lewat `refusedPerMinuteToBan`. Saat dibanjiri, paling banyak 200 baris ditulis per detik.

### web.userAgents

| Pengaturan | Bawaan | Isi |
|---|---|---|
| `whitelist` | `[]` | program yang bebas dari puzzle dan dari `blacklist` |
| `blacklist` | `[]` | program yang selalu ditolak, termasuk di alamat login |

Isinya potongan nama, dan cocok kalau ada di bagian mana pun dari User-Agent. Huruf besar dan kecil dianggap sama. Tulis `"(kosong)"` untuk program yang tidak mengirim User-Agent.

User-Agent mudah dipalsukan. Karena itu `whitelist` tidak membebaskan siapa pun dari batas per IP, dan penyerang yang tahu isinya bisa melewati puzzle. Isi hanya kalau memang perlu, misalnya untuk alat pemantau milik Anda.

### web.range

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `default` | `"limit"` | `"allow"`, `"limit"`, `"block"` |
| `paths` | `{}` | aturan untuk alamat tertentu, contoh `{ "/cache/": "allow" }` |

Header `Range` dipakai untuk mengunduh sebagian file. Meminta puluhan potongan sekaligus adalah cara lama untuk membuat server kewalahan.

- `allow` meneruskan semuanya.
- `limit` meneruskan permintaan satu potongan dan menolak yang meminta beberapa sekaligus.
- `block` menolak semua permintaan yang memakai `Range`.

Kalau beberapa aturan di `paths` cocok, yang dipakai adalah alamat yang paling panjang.

### web.protectedAreas

Halaman yang hanya bisa dibuka dengan nama dan password, misalnya halaman admin:

```json
"protectedAreas": [
  { "path": "/admin/", "users": { "budi": "pbkdf2-sha256$600000$..." } }
]
```

Password tidak ditulis langsung. Jalankan perintah ini, ketik password-nya, lalu tempel hasilnya:

```powershell
.\GTPS-GUARD.exe --password
```

- Halamannya hanya bisa dibuka lewat HTTPS. Lewat HTTP permintaannya ditolak tanpa menanyakan password.
- Setelah lima kali salah, satu alamat hanya boleh mencoba sekali tiap 3 menit.
- Password ini tidak diteruskan ke `.exe` GTPS.
- Nama lain yang dibaca Windows sebagai folder yang sama, seperti `/admin./`, ikut terkunci. Alamat yang berisi `~` lalu angka, seperti `/ADMIN~1/`, juga selalu meminta password.
- Kuncinya tetap berlaku di mode `monitor` dan setelah `panic`.

Kunci ini hanya menjaga pintu lewat GTPS-GUARD. Pastikan port asli `.exe` GTPS tidak bisa dibuka dari internet, seperti dijelaskan di [web.md](web.md).

### Kenapa request web ditolak

| Tulisan | Artinya |
|---|---|
| diban | alamatnya diban atau ada di `blacklist` |
| request terlalu cepat | melewati salah satu dari tiga jatah request per IP |
| koneksi baru terlalu cepat | melewati `newConnectionsPerSecondPerIp` |
| koneksi dari satu IP kebanyakan | mencapai `connectionsPerIp`, atau jatahnya mengecil karena tempat hampir habis |
| koneksi web penuh | mencapai `connections` |
| User-Agent diblokir | ada di `web.userAgents.blacklist` |
| header Range ditolak | tidak sesuai aturan `web.range` |
| belum mengerjakan puzzle | Under Attack Mode menyala dan pengunjung ini belum lulus |
| web server game penuh | antrean ke `.exe` GTPS penuh atau terlalu lama |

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

Ban otomatis dari proxy web hanya menutup web. Orang yang sedang main dari alamat yang sama tidak terputus.

Ban hilang kalau GTPS-GUARD dimatikan, kecuali Anda memakai Redis atau Memcached (lihat [storage](#storage)). Untuk blokir permanen, pakai `access.blacklist`.

## storage

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `type` | `"memory"` | `"memory"`, `"redis"`, `"memcached"` |
| `server` | `"127.0.0.1:6379"` | nama atau IP server, titik dua, lalu port |
| `tls` | `false` | `true`, `false` |
| `user` | `""` | nama pengguna, kalau servernya memakai itu |
| `database` | `0` | 0 sampai 1000, hanya untuk Redis |
| `prefix` | `"gtpsguard"` | 1 sampai 40 huruf, angka, titik, garis, atau garis bawah |
| `compression` | `"none"` | `"none"`, `"lzw"`, `"brotli"`, `"zstd"`, `"zlib"`, `"gzip"`, `"snappy"` |
| `syncSeconds` | `15` | 5 sampai 3600 |

Yang disimpan adalah daftar ban dan alamat pemain lama. Dengan `memory`, keduanya hilang saat GTPS-GUARD dimatikan. Dengan `redis` atau `memcached`, keduanya bertahan, dan beberapa server GTPS bisa berbagi: alamat yang diban di satu server ikut diban di server lain dalam `syncSeconds`.

Semua keputusan tetap diambil dari memori. Penyimpanan hanya disamakan di latar belakang, jadi Redis yang lambat tidak memperlambat game. Kalau servernya mati, GTPS-GUARD memakai memorinya sendiri dan terus mencoba menyambung lagi.

Port bawaan Memcached adalah 11211, jadi tulis `"server": "127.0.0.1:11211"`.

### Password dan kunci

Password tidak ditulis di file ini:

```powershell
.\GTPS-GUARD.exe --secret storage-password
```

Isi data dienkripsi dengan AES-256-GCM sebelum dikirim, dan nama kuncinya disamarkan. Orang yang bisa membuka server Redis Anda tidak bisa membaca alamat IP di dalamnya. Kuncinya dibuat acak saat pertama kali dipakai.

Supaya beberapa server bisa berbagi, kuncinya harus sama. Jalankan ini di setiap server dan ketik kalimat yang sama, minimal 12 huruf:

```powershell
.\GTPS-GUARD.exe --secret storage-key
```

Kalau server Redis-nya di komputer lain, nyalakan `tls`. Tanpa TLS, password dikirim terbuka. Sertifikat buatan sendiri hanya diterima untuk server di komputer yang sama. Password Memcached memakai pilihan `-Y` di memcached 1.5.15 atau lebih baru.

### Kompresi

Datanya kecil, jadi `none` sudah cukup untuk kebanyakan server. Kalau ingin mengecilkannya, `zstd` atau `brotli` paling hemat, dan `snappy` paling ringan. Pilihan ini boleh diganti kapan saja; data lama tetap terbaca.

## discord

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `serverName` | `""` | nama server Anda, paling panjang 60 huruf |
| `pauseMinutes` | `5` | 1 sampai 1440 |

GTPS-GUARD mengirim pesan ke Discord saat serangan ke game atau web mulai dan selesai. Pesannya berisi besar serangan, lamanya, mode, dan jumlah pemain. Alamat IP tidak pernah dikirim.

Buat webhook di Discord (Server Settings > Integrations > Webhooks), salin alamatnya, lalu simpan:

```powershell
.\GTPS-GUARD.exe --secret discord-webhook
```

Siapa pun yang tahu alamat itu bisa mengirim pesan ke kanal Anda. Karena itu alamatnya disimpan terenkripsi dan tidak pernah ditulis ke log. Untuk berhenti mengirim pesan, jalankan perintah yang sama dan kosongkan isinya.

`pauseMinutes` adalah jeda antar pesan. Serangan yang hidup-mati berkali-kali dalam jeda itu hanya dikabarkan sekali.

## monitor

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `statusEverySeconds` | `10` | 0 sampai 3600 |
| `summaryMinutes` | `5` | 1 sampai 1440 |

`statusEverySeconds` mengatur jeda baris status di jendela GTPS-GUARD. Isi `0` untuk mematikannya; angka di judul jendela tetap berjalan. Pengaturan ini tidak dipakai kalau GTPS-GUARD jalan sebagai layanan.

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

## attackDetection.web

| Pengaturan | Bawaan | Nilai yang boleh |
|---|---|---|
| `requestsPerSecond` | `200` | 10 sampai 1000000 |
| `startAfterSeconds` | `5` | 1 sampai 300 |
| `stopAfterSeconds` | `120` | 5 sampai 3600 |

Cara kerjanya sama dengan yang di atas, tetapi untuk web. Yang dihitung adalah request halaman dan login serta koneksi yang ditolak, dari semua pengunjung. Unduhan file game tidak dihitung, karena jumlahnya wajar melonjak setelah ada pembaruan. Serangan UDP tidak menyalakan Under Attack Mode.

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

## File config.secrets.json

Berisi password yang disimpan lewat `--secret` atau `--pem`, dienkripsi dengan DPAPI milik Windows. File ini hanya bisa dibuka Administrator di komputer yang sama. Kalau server dipindah, jalankan `--secret` lagi di komputer barunya.

Setiap password juga bisa diberikan lewat environment variable, dan nilainya dipakai lebih dulu:

| Nama untuk `--secret` | Environment variable | Isinya |
|---|---|---|
| `cert-password` | `GTPSGUARD_CERT_PASSWORD` | password file `.pfx` di `web.certificates` |
| `storage-password` | `GTPSGUARD_STORAGE_PASSWORD` | password Redis atau Memcached |
| `discord-webhook` | `GTPSGUARD_DISCORD_WEBHOOK` | alamat webhook Discord |
| `storage-key` | `GTPSGUARD_STORAGE_KEY` | kalimat rahasia yang sama di semua server yang berbagi |
