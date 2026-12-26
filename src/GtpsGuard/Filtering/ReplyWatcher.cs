namespace GtpsGuard.Filtering;

internal sealed class ReplyWatcher
{
    private readonly IPacketPort _port;
    private readonly FlowTable _flows;
    private readonly TimeProvider _time;
    private readonly KeepPacket _note;
    private readonly PacketSieve _sieve = new();
    private readonly byte[] _packets = GC.AllocateUninitializedArray<byte>(PacketPump.BufferSize, pinned: true);
    private readonly PacketAddress[] _addresses = GC.AllocateArray<PacketAddress>(PacketSieve.MostPackets, pinned: true);

    public ReplyWatcher(IPacketPort port, FlowTable flows, IReadOnlyList<int> gamePorts, TimeProvider time)
    {
        _port = port;
        _flows = flows;
        _time = time;
        _note = (bytes, index) =>
        {
            if (UdpPacket.TryRead(bytes, out var reply) && gamePorts.Contains(reply.SourcePort))
            {
                _flows.NoteReply(
                    new FlowKey(reply.Destination, reply.DestinationPort, reply.SourcePort), _addresses[index].Timestamp);
            }

            return true;
        };
    }

    public void Run()
    {
        _flows.StartWatching(_time.GetTimestamp());
        try
        {
            while (_port.Receive(_packets, _addresses, out var length) is var count and > 0)
            {
                _sieve.Sift(_packets.AsSpan(0, length), _addresses, count, _note, out _);
                _flows.NoteLag(_time.GetElapsedTime(_addresses[count - 1].Timestamp));
            }
        }
        catch (ObjectDisposedException)
        {
            // ditutup pas lagi nunggu paket
        }
        finally
        {
            _flows.StopWatching();
        }
    }
}
