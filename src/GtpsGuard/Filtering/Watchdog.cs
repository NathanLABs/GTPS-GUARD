using System.Runtime.InteropServices;

namespace GtpsGuard.Filtering;

// kalau loop paketnya macet, pintunya ditutup paksa biar game tetap jalan tanpa filter
internal sealed partial class Watchdog : IDisposable
{
    private const int TimeCritical = 15;

    private readonly IPacketPort _port;
    private readonly Func<TimeSpan> _readTimeAway;
    private readonly Action _onRescued;
    private readonly Action _kill;
    private readonly TimeSpan _patience;
    private readonly ManualResetEventSlim _isDone = new();

    public Watchdog(IPacketPort port, Func<TimeSpan> readTimeAway, Action onRescued, Action kill, TimeSpan patience)
    {
        _port = port;
        _readTimeAway = readTimeAway;
        _onRescued = onRescued;
        _kill = kill;
        _patience = patience;
        new Thread(Watch) { IsBackground = true, Name = "Penjaga filter" }.Start();
    }

    public void Dispose() => _isDone.Set();

    private void Watch()
    {
        // thread paket prioritasnya sudah tinggi, penjaganya harus lebih tinggi lagi
        SetThreadPriority(GetCurrentThread(), TimeCritical);

        while (!_isDone.Wait(_patience / 5))
        {
            if (_port.IsReleased)
                return;

            if (_readTimeAway() <= _patience)
                continue;

            Rescue();
            return;
        }
    }

    private void Rescue()
    {
        _port.StopReceiving();

        // nutup driver pernah dilaporkan ikut macet, jadi jangan dari thread ini
        new Thread(_port.Dispose) { IsBackground = true, Name = "Penutup filter" }.Start();
        if (SpinWait.SpinUntil(() => _port.IsReleased, _patience))
            _onRescued();
        else
            _kill();
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetCurrentThread();

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadPriority(nint thread, int priority);
}
