namespace GtpsGuard.Filtering;

internal enum FlowState
{
    HalfOpen,
    Live,
    Idle,
    Removed
}

public sealed class AddressUsage
{
    private int _connections;
    private int _halfOpen;
    private TokenBucket _reconnects;

    public int Connections => Volatile.Read(ref _connections);

    public int HalfOpen => Volatile.Read(ref _halfOpen);

    internal int Flows { get; set; }

    // enet ngasih slot baru tiap connect walau port-nya sama, jadi satu ip dijatah juga
    internal bool TryReconnect(int most, long now, double secondsPerTick) =>
        _reconnects.TryTake(perSecond: 1 / 60.0, most, now, secondsPerTick);

    internal void Change(int connections, int halfOpen)
    {
        Volatile.Write(ref _connections, _connections + connections);
        Volatile.Write(ref _halfOpen, _halfOpen + halfOpen);
    }
}

public sealed class Flow
{
    // jawaban ke alamat palsu paling banyak segini: 0; 0,5; 1,5; 3,5; 7,5; 15,5 detik
    private static readonly double[] ResendTimes = [0.45, 1.45, 3.45, 7.45, 15.45];

    private readonly double _secondsPerTick;

    private long _repliedAt;
    private long _heardAt;
    private int _replies = 1;
    private int _state = (int)FlowState.HalfOpen;
    private TokenBucket _packets;
    private TokenBucket _reconnects;

    internal Flow(AddressUsage usage, long firstReplyAt, double secondsPerTick)
    {
        Usage = usage;
        FirstReplyAt = firstReplyAt;
        _repliedAt = firstReplyAt;
        _secondsPerTick = secondsPerTick;
    }

    public bool IsProven => State != FlowState.HalfOpen;

    internal AddressUsage Usage { get; }

    internal long FirstReplyAt { get; }

    internal long ProvenAt { get; set; }

    internal long RepliedAt => Volatile.Read(ref _repliedAt);

    internal long HeardAt => Volatile.Read(ref _heardAt);

    internal FlowState State
    {
        get => (FlowState)Volatile.Read(ref _state);
        set => Volatile.Write(ref _state, (int)value);
    }

    public void NoteHeard(long now) => Volatile.Write(ref _heardAt, now);

    // jatah pribadi, biar pemain normal gak kena imbas orang lain yang satu ip
    public bool TryTakeOwnPacket(long now) => IsProven
        ? _packets.TryTake(perSecond: 100, most: 200, now, _secondsPerTick)
        : _packets.TryTake(perSecond: 20, most: 40, now, _secondsPerTick);

    // koneksi enet yang masih hidup disapa server tiap setengah detik
    internal bool IsAlive(long now) => (now - RepliedAt) * _secondsPerTick < 2;

    public bool TryReconnect(long now) => IsProven && _reconnects.TryTake(perSecond: 0.2, most: 3, now, _secondsPerTick);

    // true = server ngobrol lebih banyak dari sekadar ngulang jawaban
    internal bool NoteReply(long sentAt)
    {
        _replies++;
        Volatile.Write(ref _repliedAt, sentAt);

        var elapsed = (sentAt - FirstReplyAt) * _secondsPerTick;
        var expected = 1;
        foreach (var resend in ResendTimes)
        {
            if (elapsed >= resend)
                expected++;
        }

        return _replies > expected;
    }
}
