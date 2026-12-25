namespace GtpsGuard.Monitoring;

/// <summary>
/// Angka mentah yang terus bertambah sejak Windows menyala. Mencakup seluruh server, bukan hanya port game,
/// dan harus diambil sebelum paket disaring supaya serangan yang berhasil ditahan tetap terlihat.
/// </summary>
/// <param name="UdpDatagrams">Jumlah datagram UDP masuk. Kembali ke nol setelah 4.294.967.295.</param>
/// <param name="AdapterBytes">Byte masuk per kartu jaringan.</param>
/// <param name="TcpConnections">Koneksi TCP yang sedang terbuka.</param>
public sealed record TrafficReading(
    uint UdpDatagrams, IReadOnlyDictionary<string, long> AdapterBytes, long TcpConnections);

public interface ITrafficSource
{
    TrafficReading Read();
}
