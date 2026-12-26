using System.Collections.Concurrent;
using GtpsGuard.Filtering;

namespace GtpsGuard.Tests.App.Filtering;

internal sealed class FakeDriver : IPacketDriver
{
    private readonly ConcurrentQueue<Opened> _opened = [];

    public sealed record Opened(string Filter, PortFlags Flags, FakePort Port, int StillOpenThen);

    public DriverException? Error { get; set; }

    public Action? WhileOpening { get; set; }

    public Action<FakePort>? Prepare { get; set; }

    public int Attempts;

    public IReadOnlyList<Opened> History => [.. _opened];

    public FakePort Latest => _opened.Last().Port;

    public IPacketPort Open(string filter, PortFlags flags, short priority = 0)
    {
        Interlocked.Increment(ref Attempts);
        WhileOpening?.Invoke();
        if (Error is { } error)
            throw error;

        var port = new FakePort();
        Prepare?.Invoke(port);
        _opened.Enqueue(new Opened(filter, flags, port, _opened.Count(o => !o.Port.IsReleased)));
        return port;
    }
}
