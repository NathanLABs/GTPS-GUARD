using System.Net.NetworkInformation;

namespace GtpsGuard.Windows;

internal static class OpenUdpPorts
{
    /// <summary>Port UDP yang sedang dibuka program mana pun di komputer ini.</summary>
    public static IReadOnlySet<int> Read() =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Select(endpoint => endpoint.Port).ToHashSet();
}
