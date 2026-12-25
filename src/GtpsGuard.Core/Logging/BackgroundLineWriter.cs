using System.Collections.Concurrent;

namespace GtpsGuard.Logging;

/// <summary>
/// Menulis baris dari satu thread khusus. Pemanggil tidak pernah menunggu disk atau console:
/// kalau antrean penuh, barisnya dibuang dan jumlah yang hilang dilaporkan kemudian.
/// </summary>
public sealed class BackgroundLineWriter : IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    private readonly ILineOutput _output;
    private readonly TimeProvider _time;
    private readonly Func<long, string> _describeLoss;
    private readonly BlockingCollection<string> _queue;
    private readonly int _ordinaryCapacity;
    private readonly Thread _thread;

    private long _lost;

    // Dua nilai ini hanya disentuh thread penulis.
    private long _unflushed;
    private DateTimeOffset? _retryAt;

    public BackgroundLineWriter(
        ILineOutput output, TimeProvider time, Func<long, string> describeLoss, int capacity = 4_096)
    {
        _output = output;
        _time = time;
        _describeLoss = describeLoss;
        _queue = new BlockingCollection<string>(capacity);
        _ordinaryCapacity = capacity - capacity / 4;
        _thread = new Thread(Run) { IsBackground = true, Name = "Penulis baris log" };
        _thread.Start();
    }

    /// <summary>Dipanggil sekali setiap kali tujuan mulai gagal ditulis, dari thread penulis.</summary>
    public event Action<Exception>? OutputFailed;

    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <param name="line">Baris yang akan ditulis.</param>
    /// <param name="important">Boleh memakai seperempat antrean yang dicadangkan untuk peringatan.</param>
    public void Post(string line, bool important = false)
    {
        try
        {
            if (_queue.IsAddingCompleted)
                return;

            var hasRoom = important || _queue.Count < _ordinaryCapacity;
            if (!hasRoom || !_queue.TryAdd(line))
                Interlocked.Increment(ref _lost);
        }
        catch (InvalidOperationException)
        {
            // Aplikasi sedang berhenti dan antrean baru saja ditutup.
        }
    }

    /// <summary>Menulis sisa antrean lalu menutup tujuan. Menyerah bila tujuannya macet.</summary>
    public void Dispose()
    {
        _queue.CompleteAdding();
        _thread.Join(ShutdownTimeout);
    }

    private void Run()
    {
        foreach (var line in _queue.GetConsumingEnumerable())
        {
            if (!TryWrite(line))
                Interlocked.Increment(ref _lost);

            if (_queue.Count > 0)
                continue;

            ReportLoss();
            Flush();
        }

        _output.Close();
    }

    private bool TryWrite(string line)
    {
        if (_time.GetUtcNow() < _retryAt)
            return false;

        try
        {
            _output.WriteLine(line);
            _unflushed++;
            return true;
        }
        catch (Exception error)
        {
            HandleFailure(error);
            return false;
        }
    }

    private void Flush()
    {
        if (_unflushed == 0)
            return;

        try
        {
            _output.Flush();
            _unflushed = 0;
            _retryAt = null;
        }
        catch (Exception error)
        {
            HandleFailure(error);
        }
    }

    // Semua jenis error ditangkap: masalah log tidak boleh ikut mematikan perlindungan.
    private void HandleFailure(Exception error)
    {
        var isNewFailure = _retryAt is null;
        _retryAt = _time.GetUtcNow() + RetryDelay;

        Interlocked.Add(ref _lost, _unflushed);
        _unflushed = 0;
        _output.Close();

        if (isNewFailure)
            OutputFailed?.Invoke(error);
    }

    private void ReportLoss()
    {
        var lost = Interlocked.Exchange(ref _lost, 0);
        if (lost > 0 && !TryWrite(_describeLoss(lost)))
            Interlocked.Add(ref _lost, lost);
    }
}
