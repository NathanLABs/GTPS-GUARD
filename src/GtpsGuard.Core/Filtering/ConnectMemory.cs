namespace GtpsGuard.Filtering;

public enum ConnectAttempt
{
    New,
    TooSoon,
    Repeated,

    // sudah pernah diterusin, tapi server game gak pernah jawab
    Unanswered
}

// klien enet asli ngirim ulang connect tiap 0,5 1 2 4 8 detik, alamat palsu acak nggak pernah
public sealed class ConnectMemory(TimeProvider time)
{
    private const int Size = 1 << 19;
    private const uint ShortestPause = 200;
    private const uint LongestPause = 10_000;
    private const uint Passed = 0x8000_0000;
    private const uint Clock = ~Passed;

    // atas: sidik pengirim, bawah: pernah diterusin (1 bit) dan jam terakhir kelihatan (ms)
    private readonly ulong[] _entries = new ulong[Size];
    private readonly long _startedAt = time.GetTimestamp();
    private readonly double _millisecondsPerTick = 1_000.0 / time.TimestampFrequency;

    public ConnectAttempt Note(in FlowKey key, long now)
    {
        ref var entry = ref Find(key, out var fingerprint);
        var milliseconds = unchecked((uint)(long)((now - _startedAt) * _millisecondsPerTick)) & Clock;
        var pause = unchecked(milliseconds - (uint)entry) & Clock;

        if ((uint)(entry >> 32) != fingerprint || pause > LongestPause)
        {
            entry = ((ulong)fingerprint << 32) | milliseconds;
            return ConnectAttempt.New;
        }

        var passed = (uint)entry & Passed;
        entry = ((ulong)fingerprint << 32) | passed | milliseconds;
        if (pause < ShortestPause)
            return ConnectAttempt.TooSoon;

        return passed == 0 ? ConnectAttempt.Repeated : ConnectAttempt.Unanswered;
    }

    public void NotePassed(in FlowKey key)
    {
        ref var entry = ref Find(key, out var fingerprint);
        if ((uint)(entry >> 32) == fingerprint)
            entry |= Passed;
    }

    private ref ulong Find(in FlowKey key, out uint fingerprint)
    {
        var ports = ((uint)key.PlayerPort << 16) | key.GamePort;
        fingerprint = (uint)HashCode.Combine(ports, key.Address);
        return ref _entries[HashCode.Combine(key.Address, ports) & (Size - 1)];
    }
}
