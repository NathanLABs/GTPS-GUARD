# Memasang proxy web

Proxy web berdiri di depan web server GTPS. Pengunjung menyambung ke GTPS-GUARD di port 80 dan 443, lalu GTPS-GUARD meneruskan permintaannya ke `.exe` GTPS di port lain.

```
pemain -> GTPS-GUARD (80, 443) -> .exe GTPS (127.0.0.1:8444)
```

Isi permintaan dan jawaban login diteruskan apa adanya. Paket game (UDP 17091) tidak lewat sini.

Proxy ini mati sampai Anda menyalakannya. Kerjakan langkah di bawah saat server sepi, karena login akan terputus beberapa menit.

## 1. Pindahkan port web di .exe GTPS

Lihat dulu program mana yang memakai port 443:

```powershell
Get-NetTCPConnection -LocalPort 443 -State Listen | ForEach-Object { Get-Process -Id $_.OwningProcess }
```

Kalau port 80 juga dipakai, ulangi dengan `-LocalPort 80`.

### Kalau port-nya bisa diganti

Ganti port web di pengaturan atau kode server Anda:

- Web server HTTPS: dari 443 ke 8444.
- Web server HTTP: dari 80 ke 8080.

Kalau bisa, ganti juga alamat yang dibuka dari `0.0.0.0` ke `127.0.0.1`, supaya port itu tidak bisa dicapai dari internet. Selama mode `protect` menyala, GTPS-GUARD juga menutupnya lewat Windows Firewall.

Port UDP 17091 jangan diubah.

### Kalau port-nya dikunci di dalam .exe

GTPS-GUARD bisa memakai port yang sama, asalkan hanya di alamat IP publik server Anda. Lihat alamatnya dengan `ipconfig`, lalu tulis di `config.json`:

```json
"listenAddress": "203.0.113.10",
"upstream": "https://127.0.0.1:443"
```

Permintaan dari luar masuk ke GTPS-GUARD, dan GTPS-GUARD meneruskannya ke `.exe` lewat `127.0.0.1`.

Beberapa hal yang perlu diperhatikan:

- GTPS-GUARD harus jalan lebih dulu daripada `.exe` GTPS. Kalau dipasang sebagai layanan, itu terjadi sendiri setelah server restart. Setelah GTPS-GUARD dimatikan atau diperbarui, jalankan ulang juga `.exe` GTPS.
- Kalau IP server Anda berubah, `listenAddress` harus ikut diganti.
- Alamat lain di server itu, misalnya IPv6, tetap langsung masuk ke `.exe`. Matikan IPv6 atau tutup lewat firewall kalau servernya punya.
- Kalau `ipconfig` hanya menampilkan alamat seperti `10.x.x.x`, itu yang ditulis. Beberapa penyedia VPS menerjemahkan IP publik ke alamat dalam seperti itu.

## 2. Siapkan sertifikat

Bagian ini hanya untuk port HTTPS. GTPS-GUARD membaca sertifikat dari file `.pfx`.

### Punya file .crt dan .key (atau .pem)

Buka PowerShell sebagai Administrator di folder GTPS-GUARD, lalu jalankan:

```powershell
.\GTPS-GUARD.exe --pem server.crt server.key
```

Hasilnya `server.pfx` di folder yang sama, dan password-nya langsung disimpan. Kalau penyedia sertifikat memberi file `fullchain.pem`, pakai file itu sebagai sertifikatnya. HP Android menolak sertifikat yang perantaranya tidak ikut dikirim.

### Punya file .pfx

Salin ke folder GTPS-GUARD, lalu simpan password-nya:

```powershell
.\GTPS-GUARD.exe --secret cert-password
```

Password disimpan di `config.secrets.json` dengan enkripsi Windows (DPAPI) dan hanya bisa dibuka di komputer itu. Jangan pernah menulis password di `config.json`. Kalau lebih suka environment variable, isi `GTPSGUARD_CERT_PASSWORD`; nilainya dipakai lebih dulu.

### Sertifikat diganti

Timpa file `.pfx` yang lama. GTPS-GUARD memakainya dalam 30 detik tanpa restart. Peringatan muncul di log 14 hari sebelum sertifikat kedaluwarsa.

## 3. Isi config.json

```json
"web": {
  "enabled": true,
  "httpPorts": [80],
  "httpsPorts": [443],
  "upstream": "https://127.0.0.1:8444",
  "certificates": ["server.pfx"]
}
```

`upstream` harus sesuai dengan jenis web server Anda: `https://` kalau aslinya HTTPS, `http://` kalau HTTP. Sertifikat buatan sendiri di `.exe` diterima, tetapi hanya untuk alamat di komputer yang sama.

Kalau tidak memakai HTTPS, isi `httpsPorts` dengan `[]`. Arti pengaturan lainnya ada di [konfigurasi.md](konfigurasi.md#web).

Simpan, lalu ketik `reload` di jendela GTPS-GUARD.

## 4. Periksa

Ketik `selftest`. Empat baris ini harus LULUS:

| Baris | Artinya |
|---|---|
| Proxy web | GTPS-GUARD berhasil membuka port 80 dan 443 |
| Sertifikat | file `.pfx` terbaca dan belum kedaluwarsa |
| Web server GTPS | `.exe` GTPS menjawab di alamat `upstream` |
| Jalur login | `/growtopia/server_data.php` menjawab alamat server game |

Setelah itu coba login dari komputer lain atau HP, bukan dari server itu sendiri.

### Kalau dari luar tidak bisa dibuka

GTPS-GUARD menambahkan sendiri aturan `GTPSGuard_Allow_Web` di Windows Firewall selama proxy menyala. Aturan itu hanya mengizinkan `GTPS-GUARD.exe` di port web. Yang biasanya masih menghalangi:

- Firewall di panel penyedia VPS. Port TCP 80 dan 443 harus dibuka juga di sana.
- GTPS-GUARD tidak jalan sebagai Administrator, jadi aturannya gagal dibuat. `status` akan memberi tahu.

## IP asli pemain di .exe GTPS

**Setelah lewat proxy, `.exe` GTPS melihat semua permintaan web datang dari komputer itu sendiri**, dengan alamat `127.x.x.x`. Alamat asli pemain ada di header `X-Forwarded-For`.

Periksa kode web server Anda untuk tiga hal ini:

1. **Pembatas atau ban per IP.** Setiap pengunjung diberi alamat `127.x.x.x` yang berbeda, jadi pembatas biasa masih bekerja. Tetapi ban yang tersimpan akan menunjuk ke alamat lokal itu, dan alamatnya berubah setiap kali GTPS-GUARD dinyalakan.
2. **Halaman admin yang dibuka khusus untuk `127.0.0.1`.** GTPS-GUARD tidak pernah memakai `127.0.0.1` persis, tetapi kode yang mengizinkan semua `127.*` akan mengizinkan semua orang.
3. **Pencatatan IP saat login.** Ambil alamatnya dari `X-Forwarded-For`.

Contoh membacanya di C++:

```cpp
// request = teks permintaan yang diterima, dari_ip = alamat koneksinya
std::string ip_asli(const std::string& request, const std::string& dari_ip)
{
    // header ini cuma boleh dipercaya kalau koneksinya dari GTPS-GUARD
    if (dari_ip.compare(0, 4, "127.") != 0)
        return dari_ip;

    const std::string nama = "x-forwarded-for:";
    std::istringstream baris(request.substr(0, request.find("\r\n\r\n")));
    std::string isi;
    std::getline(baris, isi); // baris pertama dilewati, isinya bisa dikarang pengunjung
    while (std::getline(baris, isi))
    {
        if (isi.size() <= nama.size() || _strnicmp(isi.c_str(), nama.c_str(), nama.size()) != 0)
            continue;

        size_t awal = isi.find_first_not_of(' ', nama.size());
        size_t akhir = isi.find_last_not_of(" \r");
        if (awal != std::string::npos && akhir >= awal)
            return isi.substr(awal, akhir - awal + 1);
    }

    return dari_ip;
}
```

Isinya selalu tepat satu alamat. Header `X-Forwarded-For`, `X-Real-IP`, dan sejenisnya yang dikirim pengunjung dibuang, jadi tidak bisa dipakai untuk menyamar. `X-Forwarded-Proto` berisi `http` atau `https`, sesuai yang dipakai pengunjung.

Kalau log menampilkan "Web server GTPS menolak ... login", biasanya `.exe` Anda punya pembatas yang masih menghitung alamat lokal ini.

## Kalau memakai Cloudflare atau proxy lain di depan

Tanpa pengaturan tambahan, semua pengunjung terlihat datang dari alamat Cloudflare dan berbagi satu jatah. Isi `trustedProxies` dengan [daftar jaringan Cloudflare](https://www.cloudflare.com/ips/):

```json
"trustedProxies": ["173.245.48.0/20", "103.21.244.0/22"]
```

Hanya alamat di daftar ini yang header `X-Forwarded-For`-nya dipercaya. Jangan memasukkan alamat yang bukan proxy Anda, karena pemiliknya bisa menyamar sebagai siapa saja.

Cloudflare hanya meneruskan web. Paket game tetap langsung ke IP server Anda.

## Yang dilakukan proxy

| Keadaan | Mode `monitor` | Mode `protect` |
|---|---|---|
| Alamat diban atau di `blacklist` | dihitung | koneksinya langsung ditutup |
| Terlalu banyak request dari satu IP | dihitung | dijawab 429, minta coba lagi 5 detik kemudian |
| Terlalu banyak koneksi dari satu IP | dihitung | koneksinya ditutup |
| Web sedang diserang | dicatat | pengunjung browser mengerjakan puzzle dulu, login game tidak |
| Terus melanggar | dihitung | diban dari web, tetapi yang sedang main tidak terputus |
| `.exe` GTPS kewalahan | diteruskan semua | antre, dan pemain lama didahulukan |
| Header atau isi dikirim terlalu lambat, atau terlalu besar | ditolak | ditolak |

Baris terakhir berlaku di kedua mode, karena koneksi seperti itu tidak pernah menjadi permintaan yang utuh. Halaman berpassword (`protectedAreas`) juga tetap terkunci di kedua mode.

## Kembali ke semula

1. Isi `web.enabled` dengan `false`, lalu ketik `reload`. Port 80 dan 443 langsung dilepas.
2. Kembalikan port web di `.exe` GTPS seperti sebelumnya, lalu jalankan ulang.

Kalau keadaannya darurat, hentikan saja GTPS-GUARD dengan `Stop-Service GTPS-GUARD` dan jalankan `.exe` GTPS dengan port lamanya.
