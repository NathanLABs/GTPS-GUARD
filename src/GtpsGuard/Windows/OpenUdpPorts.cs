using System.Net.NetworkInformation;

namespace GtpsGuard.Windows;

internal static class OpenUdpPorts
{
    public static IReadOnlySet<int> Read() =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Select(endpoint => endpoint.Port).ToHashSet();
}
