using System.Collections.Concurrent;
using GtpsGuard.Filtering;

namespace GtpsGuard.Tests.App.Filtering;

internal sealed class FakePort : IPacketPort
{
    private readonly BlockingCollection<Func<(byte[] Packets, PacketAddress[] Addresses)>> _incoming = [];

    public ConcurrentQueue<(byte[] Packets, uint[] Interfaces)> Sent { get; } = [];

    public Func<bool>? OnSend { get; set; }

    public bool RefusesToClose { get; set; }

    public Exception? StopError { get; set; }

    public bool IsReleased { get; private set; }

    public bool IsStopped => _incoming.IsAddingCompleted;

    public void Deliver(params byte[][] packets) => _incoming.Add(() =>
        ([.. packets.SelectMany(p => p)], [.. packets.Select((_, i) => new PacketAddress { InterfaceIndex = (uint)i })]));

    public void Deliver(long timestamp, params byte[][] packets) => _incoming.Add(() =>
        ([.. packets.SelectMany(p => p)], [.. packets.Select(_ => new PacketAddress { Timestamp = timestamp })]));

    public void Fail(Exception error) => _incoming.Add(() => throw error);

    public int Receive(Span<byte> packets, Span<PacketAddress> addresses, out int length)
    {
        ObjectDisposedException.ThrowIf(IsReleased, this);
        length = 0;
        if (!_incoming.TryTake(out var next, Timeout.Infinite))
            return 0;

        var batch = next();
        batch.Packets.CopyTo(packets);
        batch.Addresses.CopyTo(addresses);
        length = batch.Packets.Length;
        return batch.Addresses.Length;
    }

    public bool Send(ReadOnlySpan<byte> packets, ReadOnlySpan<PacketAddress> addresses)
    {
        Sent.Enqueue((packets.ToArray(), [.. addresses.ToArray().Select(a => a.InterfaceIndex)]));
        return OnSend?.Invoke() ?? true;
    }

    public void StopReceiving()
    {
        if (StopError is { } error)
            throw error;

        if (!IsStopped)
            _incoming.CompleteAdding();
    }

    public void Dispose()
    {
        // yang macet pas ditutup gak nolong siapa-siapa, harus StopReceiving duluan
        if (RefusesToClose)
            return;

        if (!IsStopped)
            _incoming.CompleteAdding();
        IsReleased = true;
    }
}
