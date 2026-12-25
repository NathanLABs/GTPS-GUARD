using System.Security;
using Microsoft.Win32;

namespace GtpsGuard.Windows;

internal static class RdpPorts
{
    private const int DefaultPort = 3389;
    public const string ListenersKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations";

    public static IReadOnlySet<int> Read() => Read(Registry.LocalMachine, ListenersKey);

    public static IReadOnlySet<int> Read(RegistryKey root, string path)
    {
        var ports = new HashSet<int> { DefaultPort };
        try
        {
            using var listeners = root.OpenSubKey(path);
            foreach (var name in listeners?.GetSubKeyNames() ?? [])
            {
                using var listener = listeners!.OpenSubKey(name);
                if (listener?.GetValue("PortNumber") is int port)
                    ports.Add(port);
            }
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
        {
            // minimal 3389 tetap aman
        }

        return ports;
    }
}
