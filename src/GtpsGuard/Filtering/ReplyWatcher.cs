namespace GtpsGuard.Filtering;

internal sealed class ReplyWatcher
{
    private readonly FlowTable _flows;
    private readonly TimeProvider _time;
    private readonly PacketReader _reader;
    private readonly PacketSieve _sieve = new();
    private readonly KeepPacket _note;

    public ReplyWatcher(IPacketPort port, FlowTable flows, IReadOnlyList<int> gamePorts, TimeProvider time)
    {
        _flows = flows;
        _time = time;
        _reader = new PacketReader(port);
        _note = (bytes, index) =>
        {
            if (UdpPacket.TryRead(bytes, out var reply) && gamePorts.Contains(reply.SourcePort))
            {
                _flows.NoteReply(
                    new FlowKey(reply.Destination, reply.DestinationPort, reply.SourcePort),
                    _reader.Addresses[index].Timestamp);
            }

            return true;
        };
    }

    public void Run()
    {
        _flows.StartWatching(_time.GetTimestamp());
        try
        {
            while (_reader.Read(out var length) is var count and > 0)
            {
                _sieve.Sift(_reader.Packets.AsSpan(0, length), _reader.Addresses, count, _note, out _);
                _flows.NoteLag(_time.GetElapsedTime(_reader.Addresses[count - 1].Timestamp));
            }
        }
        finally
        {
            _flows.StopWatching();
        }
    }
}
