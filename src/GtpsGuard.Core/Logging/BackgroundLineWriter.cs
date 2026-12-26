using System.Collections.Concurrent;

namespace GtpsGuard.Logging;

public sealed class BackgroundLineWriter : IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReminderDelay = TimeSpan.FromMinutes(5);

    private readonly ILineOutput _output;
    private readonly TimeProvider _time;
    private readonly Func<long, string> _describeLoss;
    private readonly BlockingCollection<string> _queue;
    private readonly int _ordinaryCapacity;
    private readonly Thread _thread;

    private long _lost;

    private volatile bool _isFailing;

    // cuma dipakai thread penulis
    private long _unflushed;
    private long _announcedLoss;
    private long? _failedAt;
    private long _reportedAt;
    private string? _reportedError;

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

    public event Action<Exception>? OutputFailed;

    public bool IsFailing => _isFailing;

    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(3);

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
            // keburu ditutup
        }
    }

    public void Dispose()
    {
        if (_queue.IsAddingCompleted)
            return;

        _queue.CompleteAdding();
        _thread.Join(ShutdownTimeout);
    }

    private void Run()
    {
        foreach (var line in _queue.GetConsumingEnumerable())
        {
            if (TryWrite(line))
                _unflushed++;
            else
                Interlocked.Increment(ref _lost);

            if (_queue.Count > 0 || _unflushed == 0)
                continue;

            AnnounceLoss();
            Flush();
        }

        CloseOutput();
    }

    private bool TryWrite(string line)
    {
        if (_failedAt is { } failedAt && _time.GetElapsedTime(failedAt) < RetryDelay)
            return false;

        try
        {
            _output.WriteLine(line);
            return true;
        }
        catch (Exception error)
        {
            HandleFailure(error);
            return false;
        }
    }

    private void AnnounceLoss()
    {
        var lost = Interlocked.Read(ref _lost);
        if (lost > 0 && TryWrite(_describeLoss(lost)))
            _announcedLoss = lost;
    }

    private void Flush()
    {
        if (_unflushed == 0)
            return;

        try
        {
            _output.Flush();
        }
        catch (Exception error)
        {
            HandleFailure(error);
            return;
        }

        Interlocked.Add(ref _lost, -_announcedLoss);
        _unflushed = _announcedLoss = 0;
        _failedAt = null;
        _reportedError = null;
        _isFailing = false;
    }

    // log error jangan sampai matiin app
    private void HandleFailure(Exception error)
    {
        var now = _time.GetTimestamp();
        _failedAt = now;
        _isFailing = true;

        Interlocked.Add(ref _lost, _unflushed);
        _unflushed = _announcedLoss = 0;

        if (error.Message != _reportedError || _time.GetElapsedTime(_reportedAt, now) >= ReminderDelay)
        {
            _reportedError = error.Message;
            _reportedAt = now;
            Report(error);
        }

        CloseOutput();
    }

    private void Report(Exception error)
    {
        try
        {
            OutputFailed?.Invoke(error);
        }
        catch (Exception)
        {
        }
    }

    private void CloseOutput()
    {
        try
        {
            _output.Close();
        }
        catch (Exception)
        {
        }
    }
}
