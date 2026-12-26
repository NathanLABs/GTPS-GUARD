using System.ComponentModel;

namespace GtpsGuard.Filtering;

internal sealed class PacketPump
{
    public const int BufferSize = 512 * 1024;

    private const int MostFailuresInARow = 100;

    private readonly IPacketPort _port;
    private readonly UdpFilterHost _host;
    private readonly TimeProvider _time;
    private readonly bool _isEnforcing;
    private readonly KeepPacket _keep;
    private readonly PacketSieve _sieve = new();
    private readonly byte[] _packets = GC.AllocateUninitializedArray<byte>(BufferSize, pinned: true);
    private readonly PacketAddress[] _addresses = GC.AllocateArray<PacketAddress>(PacketSieve.MostPackets, pinned: true);

    private long _now;
    private long _awaySince;

    public PacketPump(IPacketPort port, UdpFilterHost host, bool isEnforcing, TimeProvider time)
    {
        var filter = host.Filter;
        _port = port;
        _host = host;
        _time = time;
        _isEnforcing = isEnforcing;
        _keep = (packet, _) => !filter.Decide(packet, _now, _isEnforcing).IsDropped() || !_isEnforcing;
        _awaySince = time.GetTimestamp();
    }

    // selama pintunya kebuka dan gak ada yang baca, semua paket game ketahan. ini yang dijaga watchdog
    public TimeSpan TimeAway =>
        Volatile.Read(ref _awaySince) is var since and not 0 ? _time.GetElapsedTime(since) : TimeSpan.Zero;

    public void Run()
    {
        var sendFailuresInARow = 0;
        while (Receive(out var length) is var count and > 0)
        {
            _now = _time.GetTimestamp();
            if (_addresses[0].Timestamp is var arrivedAt and not 0)
                _host.NoteDelay(_time.GetElapsedTime(arrivedAt, _now));

            var kept = _sieve.Sift(_packets.AsSpan(0, length), _addresses, count, _keep, out length);
            if (!_isEnforcing || kept == 0)
                continue;

            if (_port.Send(_packets.AsSpan(0, length), _addresses.AsSpan(0, kept)))
            {
                sendFailuresInARow = 0;
                continue;
            }

            // biasanya sebagian tetap terkirim, jadi jangan diulang
            _host.NoteSendFailure();
            if (++sendFailuresInARow > MostFailuresInARow)
                throw new IOException("paket yang lolos tidak bisa dikirim lagi ke server game");
        }
    }

    private int Receive(out int length)
    {
        for (var failures = 0; ; failures++)
        {
            try
            {
                Volatile.Write(ref _awaySince, 0);
                return _port.Receive(_packets, _addresses, out length);
            }
            catch (Win32Exception) when (failures < MostFailuresInARow)
            {
            }
            catch (ObjectDisposedException)
            {
                length = 0;
                return 0;
            }
            finally
            {
                Volatile.Write(ref _awaySince, _time.GetTimestamp());
            }
        }
    }
}
