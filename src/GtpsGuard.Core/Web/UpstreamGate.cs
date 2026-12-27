namespace GtpsGuard.Web;

// web server di .exe gtps biasanya cuma satu thread, jangan diseruduk ribuan request sekaligus
public sealed class UpstreamGate(TimeProvider time)
{
    private const int WaitingPerPlace = 4;
    private const int FewestPerVisitor = 4;

    private readonly Lock _lock = new();
    private readonly LinkedList<Waiter> _regulars = new();
    private readonly LinkedList<Waiter> _strangers = new();
    private int _active;

    public int Active => Volatile.Read(ref _active);

    // false = penuh, coba lagi nanti
    public async Task<bool> EnterAsync(
        Visitor visitor, bool isRegular, int places, TimeSpan patience, CancellationToken cancellation)
    {
        Waiter waiter;
        lock (_lock)
        {
            if (_active < PlacesFor(isRegular, places) && visitor.Running < MostPerVisitor(places))
            {
                _active++;
                visitor.Running++;
                return true;
            }

            var queue = isRegular ? _regulars : _strangers;
            if (queue.Count >= places * WaitingPerPlace || visitor.Waiting >= places)
                return false;

            waiter = new Waiter(this, visitor);
            queue.AddLast(waiter.Node);
            visitor.Waiting++;
        }

        using var timeout = new CancellationTokenSource(patience, time);
        using var onTimeout = timeout.Token.UnsafeRegister(static state => ((Waiter)state!).GiveUp(), waiter);
        using var onLeft = cancellation.UnsafeRegister(static state => ((Waiter)state!).GiveUp(), waiter);
        return await waiter.Task;
    }

    public void Leave(Visitor visitor, int places)
    {
        lock (_lock)
        {
            _active--;
            visitor.Running--;
            while (FindNext(places) is { } next)
            {
                _active++;
                next.Visitor.Running++;
                next.Leave(isAdmitted: true);
            }
        }
    }

    // seperempat disimpan buat alamat yang memang main di sini
    private static int PlacesFor(bool isRegular, int places) => isRegular ? places : places - places / 4;

    private static int MostPerVisitor(int places) => Math.Max(FewestPerVisitor, places / 4);

    private Waiter? FindNext(int places)
    {
        foreach (var isRegular in (ReadOnlySpan<bool>)[true, false])
        {
            if (_active >= PlacesFor(isRegular, places))
                continue;

            // yang jatahnya masih kepakai semua dilewati dulu, biar belakangnya gak ikut ketahan
            foreach (var waiter in isRegular ? _regulars : _strangers)
            {
                if (waiter.Visitor.Running < MostPerVisitor(places))
                    return waiter;
            }
        }

        return null;
    }

    private sealed class Waiter : TaskCompletionSource<bool>
    {
        private readonly UpstreamGate _gate;

        public Waiter(UpstreamGate gate, Visitor visitor) : base(TaskCreationOptions.RunContinuationsAsynchronously)
        {
            _gate = gate;
            Visitor = visitor;
            Node = new LinkedListNode<Waiter>(this);
        }

        public Visitor Visitor { get; }

        public LinkedListNode<Waiter> Node { get; }

        public void GiveUp()
        {
            lock (_gate._lock)
            {
                if (Node.List is not null)
                    Leave(isAdmitted: false);
            }
        }

        public void Leave(bool isAdmitted)
        {
            Node.List!.Remove(Node);
            Visitor.Waiting--;
            SetResult(isAdmitted);
        }
    }
}
