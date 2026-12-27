namespace GtpsGuard.Web;

// web server di .exe gtps biasanya cuma satu thread, jangan diseruduk ribuan request sekaligus
public sealed class UpstreamGate(TimeProvider time)
{
    private const int WaitingPerPlace = 4;

    private readonly Lock _lock = new();
    private readonly LinkedList<TaskCompletionSource<bool>> _regulars = new();
    private readonly LinkedList<TaskCompletionSource<bool>> _strangers = new();
    private int _active;

    public int Active => Volatile.Read(ref _active);

    // false = penuh, coba lagi nanti
    public async Task<bool> EnterAsync(bool isRegular, int places, TimeSpan patience, CancellationToken cancellation)
    {
        LinkedListNode<TaskCompletionSource<bool>> waiter;
        lock (_lock)
        {
            if (_active < (isRegular ? places : PlacesForStrangers(places)))
            {
                _active++;
                return true;
            }

            var queue = isRegular ? _regulars : _strangers;
            if (queue.Count >= places * WaitingPerPlace)
                return false;

            waiter = queue.AddLast(new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        }

        using var timeout = new CancellationTokenSource(patience, time);
        using var onTimeout = timeout.Token.UnsafeRegister(static (state, _) => ((GiveUp)state!).Run(), new GiveUp(this, waiter));
        using var onLeft = cancellation.UnsafeRegister(static (state, _) => ((GiveUp)state!).Run(), new GiveUp(this, waiter));
        return await waiter.Value.Task;
    }

    public void Leave(int places)
    {
        lock (_lock)
        {
            _active--;
            if (_active < places && _regulars.First is { } regular)
                Admit(regular);
            else if (_active < PlacesForStrangers(places) && _strangers.First is { } stranger)
                Admit(stranger);
        }
    }

    // seperempat disimpan buat alamat yang memang main di sini
    private static int PlacesForStrangers(int places) => places - places / 4;

    private void Admit(LinkedListNode<TaskCompletionSource<bool>> waiter)
    {
        waiter.List!.Remove(waiter);
        _active++;
        waiter.Value.SetResult(true);
    }

    private sealed class GiveUp(UpstreamGate gate, LinkedListNode<TaskCompletionSource<bool>> waiter)
    {
        public void Run()
        {
            lock (gate._lock)
            {
                if (waiter.List is not { } queue)
                    return;

                queue.Remove(waiter);
                waiter.Value.SetResult(false);
            }
        }
    }
}
