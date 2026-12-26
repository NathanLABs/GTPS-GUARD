using System.Collections.Concurrent;
using GtpsGuard.Firewall;

namespace GtpsGuard.Tests.Support;

internal sealed class FakeFirewall : IFirewall
{
    public ConcurrentDictionary<string, FirewallRule> Rules { get; } = [];

    public ConcurrentQueue<string> Calls { get; } = [];

    public string? Refuse { get; set; }

    public Exception? Error { get; set; }

    public Action? WhileWriting { get; set; }

    public Action? AfterWriting { get; set; }

    public FirewallState State { get; set; } =
        new(500, new Dictionary<string, bool> { ["Public"] = true }, IsManagedByPolicy: false);

    public IReadOnlyList<string> ListNames() => Error is null ? [.. Rules.Keys] : throw Error;

    public FirewallState ReadState() => Error is null ? State : throw Error;

    public void Write(FirewallRule rule)
    {
        Calls.Enqueue($"tulis {rule.Name}");
        WhileWriting?.Invoke();
        Check(rule.Name);
        Rules[rule.Name] = rule;
        AfterWriting?.Invoke();
    }

    public void Delete(string name)
    {
        Calls.Enqueue($"hapus {name}");
        Check(name);
        Rules.TryRemove(name, out _);
    }

    private void Check(string name)
    {
        if (name == Refuse || Refuse == "*")
            throw new UnauthorizedAccessException("ditolak");
    }
}
