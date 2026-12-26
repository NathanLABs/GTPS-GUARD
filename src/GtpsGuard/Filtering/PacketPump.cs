namespace GtpsGuard.Filtering;

internal sealed class PacketPump
{
    private const int MostFailuresInARow = 100;

    private readonly IPacketPort _port;
    private readonly UdpFilterHost _host;
    private readonly TimeProvider _time;
    private readonly bool _isEnforcing;
    private readonly PacketReader _reader;
    private readonly PacketSieve _sieve = new();
    private readonly KeepPacket _keep;

    private long _now;
    private long _awaySince;

    public PacketPump(IPacketPort port, UdpFilterHost host, bool isEnforcing, TimeProvider time)
    {
        var filter = host.Filter;
        _port = port;
        _host = host;
        _time = time;
        _isEnforcing = isEnforcing;
        _reader = new PacketReader(port);
        _keep = (packet, _) => !filter.Decide(packet, _now, _isEnforcing).IsDropped() || !_isEnforcing;
        _awaySince = time.GetTimestamp();
    }

    // selama pintunya kebuka dan gak ada yang baca, semua paket game ketahan. ini yang dijaga watchdog
    public TimeSpan TimeAway =>
        Volatile.Read(ref _awaySince) is var since and not 0 ? _time.GetElapsedTime(since) : TimeSpan.Zero;

    public void Run()
    {
        var sendFailuresInARow = 0;
        while (Read(out var length) is var count and > 0)
        {
            _now = _time.GetTimestamp();
            if (_reader.Addresses[0].Timestamp is var arrivedAt and not 0)
                _host.NoteDelay(_time.GetElapsedTime(arrivedAt, _now));

            var kept = _sieve.Sift(_reader.Packets.AsSpan(0, length), _reader.Addresses, count, _keep, out length);
            if (!_isEnforcing || kept == 0)
                continue;

            if (_port.Send(_reader.Packets.AsSpan(0, length), _reader.Addresses.AsSpan(0, kept)))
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

    private int Read(out int length)
    {
        Volatile.Write(ref _awaySince, 0);
        try
        {
            return _reader.Read(out length);
        }
        finally
        {
            Volatile.Write(ref _awaySince, _time.GetTimestamp());
        }
    }
}
