using System.Collections.Concurrent;
using GtpsGuard.Logging;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Logging;

public class BackgroundLineWriterTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly FakeOutput _output = new();

    [Fact]
    public void Dispose_writes_everything_still_queued_in_order()
    {
        var writer = Create();
        for (var i = 0; i < 500; i++)
            writer.Post($"{i}");

        writer.Dispose();

        Assert.Equal(Enumerable.Range(0, 500).Select(i => $"{i}"), _output.Saved);
        Assert.Equal(1, _output.CloseCount);
    }

    [Fact]
    public void Lines_are_flushed_without_waiting_for_more_lines()
    {
        using var writer = Create();

        writer.Post("satu");

        WaitUntil(() => _output.Saved.SequenceEqual(["satu"]));
    }

    [Fact]
    public void Stuck_output_never_blocks_the_caller_and_lost_lines_are_counted()
    {
        _output.Block();
        var writer = Create(capacity: 8);
        writer.Post("macet", important: true);
        WaitUntil(() => _output.IsWriting);

        for (var i = 0; i < 100; i++)
            writer.Post($"{i}", important: true);
        _output.Unblock();
        writer.Dispose();

        Assert.Equal(["macet", "0", "1", "2", "3", "4", "5", "6", "7", "hilang 92"], _output.Saved);
    }

    [Fact]
    public void Ordinary_lines_leave_room_for_important_ones()
    {
        _output.Block();
        var writer = Create(capacity: 8);
        writer.Post("macet");
        WaitUntil(() => _output.IsWriting);

        for (var i = 0; i < 100; i++)
            writer.Post("biasa");
        writer.Post("penting", important: true);
        _output.Unblock();
        writer.Dispose();

        Assert.Contains("penting", _output.Saved);
    }

    [Fact]
    public void Failing_output_is_reported_once_and_tried_again_later()
    {
        var failures = new ConcurrentQueue<Exception>();
        var writer = Create();
        writer.OutputFailed += failures.Enqueue;

        _output.IsBroken = true;
        writer.Post("a");
        WaitUntil(() => failures.Count == 1);
        _time.Advance(TimeSpan.FromSeconds(30));
        writer.Post("b"); // dicoba lagi, masih rusak
        WaitUntil(() => _output.CloseCount == 2);
        _output.IsBroken = false;
        _time.Advance(TimeSpan.FromSeconds(30));
        writer.Post("c");
        writer.Dispose();

        Assert.Single(failures);
        Assert.Equal(["c", "hilang 2"], _output.Saved);
    }

    [Fact]
    public void Broken_output_is_left_alone_until_the_retry_delay_has_passed()
    {
        _output.IsBroken = true;
        var writer = Create();

        for (var i = 0; i < 50; i++)
            writer.Post($"{i}");
        writer.Dispose();

        Assert.Equal(1, _output.Attempts);
    }

    [Fact]
    public void Unexpected_error_in_the_output_does_not_end_the_application()
    {
        var failures = new ConcurrentQueue<Exception>();
        _output.UnexpectedError = new NotSupportedException("tidak terduga");
        var writer = Create();
        writer.OutputFailed += failures.Enqueue;

        writer.Post("a");
        writer.Dispose();

        Assert.IsType<NotSupportedException>(Assert.Single(failures));
    }

    [Fact]
    public void Lines_that_were_accepted_but_could_not_be_flushed_count_as_lost()
    {
        var writer = Create();
        _output.IsFlushBroken = true;
        writer.Post("a");
        WaitUntil(() => _output.CloseCount == 1);
        _output.IsFlushBroken = false;
        _time.Advance(TimeSpan.FromSeconds(30));
        writer.Post("b");
        writer.Dispose();

        Assert.Equal(["b", "hilang 1"], _output.Saved);
    }

    [Fact]
    public void Dispose_gives_up_when_the_output_is_stuck()
    {
        _output.Block();
        var writer = new BackgroundLineWriter(_output, _time, count => $"hilang {count}")
        {
            ShutdownTimeout = TimeSpan.FromMilliseconds(50)
        };
        writer.Post("macet");
        WaitUntil(() => _output.IsWriting);

        writer.Dispose();

        Assert.Equal(0, _output.CloseCount); // masih dipakai thread penulis, jadi tidak boleh ditutup dari luar
        _output.Unblock();
    }

    [Fact]
    public void Lines_posted_after_dispose_are_ignored()
    {
        var writer = Create();
        writer.Dispose();

        writer.Post("terlambat");

        Assert.Empty(_output.Saved);
    }

    private BackgroundLineWriter Create(int capacity = 1_000) => new(_output, _time, count => $"hilang {count}", capacity);

    private static void WaitUntil(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5)), "Kondisi tidak tercapai dalam 5 detik.");

    private sealed class FakeOutput : ILineOutput
    {
        private readonly ManualResetEventSlim _gate = new(initialState: true);
        private readonly List<string> _buffer = [];
        private int _attempts;
        private int _closeCount;

        public ConcurrentQueue<string> Saved { get; } = [];

        public volatile bool IsBroken;
        public volatile bool IsFlushBroken;
        public volatile bool IsWriting;
        public volatile Exception? UnexpectedError;

        public int Attempts => Volatile.Read(ref _attempts);

        public int CloseCount => Volatile.Read(ref _closeCount);

        public void Block() => _gate.Reset();

        public void Unblock() => _gate.Set();

        public void WriteLine(string line)
        {
            Interlocked.Increment(ref _attempts);
            IsWriting = true;
            _gate.Wait();
            if (UnexpectedError is { } error)
                throw error;
            if (IsBroken)
                throw new IOException("disk penuh");
            _buffer.Add(line);
        }

        public void Flush()
        {
            if (IsFlushBroken)
                throw new IOException("disk penuh");
            _buffer.ForEach(Saved.Enqueue);
            _buffer.Clear();
        }

        public void Close()
        {
            _buffer.Clear();
            Interlocked.Increment(ref _closeCount);
        }
    }
}
