namespace GtpsGuard.Filtering;

public enum ConnectAttempt
{
    New,
    TooSoon,
    Repeated
}

// klien enet asli ngirim ulang connect tiap 0,5 1 2 4 8 detik, alamat palsu acak nggak pernah
public sealed class ConnectMemory(TimeProvider time)
{
    private const int Size = 1 << 19;
    private const uint ShortestPause = 200;
    private const uint LongestPause = 10_000;

    // atas: sidik pengirim, bawah: jam terakhir kelihatan (ms)
    private readonly ulong[] _entries = new ulong[Size];
    private readonly long _startedAt = time.GetTimestamp();
    private readonly double _millisecondsPerTick = 1_000.0 / time.TimestampFrequency;

    public ConnectAttempt Note(in FlowKey key, long now)
    {
        var ports = ((uint)key.PlayerPort << 16) | key.GamePort;
        var fingerprint = (uint)HashCode.Combine(ports, key.Address);
        var milliseconds = unchecked((uint)(long)((now - _startedAt) * _millisecondsPerTick));

        ref var entry = ref _entries[HashCode.Combine(key.Address, ports) & (Size - 1)];
        var isKnown = (uint)(entry >> 32) == fingerprint;
        var pause = unchecked(milliseconds - (uint)entry);
        entry = ((ulong)fingerprint << 32) | milliseconds;

        if (!isKnown || pause > LongestPause)
            return ConnectAttempt.New;

        return pause < ShortestPause ? ConnectAttempt.TooSoon : ConnectAttempt.Repeated;
    }
}
