namespace GtpsGuard.Monitoring;

public sealed record AdapterInfo(string Id, string Name, bool IsUp, bool IsLoopback, bool HasAddress, bool HasGateway);

public static class AdapterSelection
{
    /// <summary>
    /// Memilih kartu jaringan yang dihitung. .NET 10 ikut mengembalikan salinan filter dari kartu yang sama
    /// dengan angka yang sama persis; salinan itu tidak punya alamat IP.
    /// </summary>
    public static IReadOnlyList<AdapterInfo> Choose(IEnumerable<AdapterInfo> adapters)
    {
        var real = adapters.Where(a => a is { IsUp: true, IsLoopback: false, HasAddress: true }).ToList();
        var withGateway = real.Where(a => a.HasGateway).ToList();

        return withGateway.Count > 0 ? withGateway : real;
    }
}
