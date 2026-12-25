using System.Security;
using Microsoft.Win32;

namespace GtpsGuard.Windows;

internal static class RdpPorts
{
    private const int DefaultPort = 3389;
    private const string ListenersKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations";

    /// <summary>
    /// Port yang dipakai Remote Desktop. 3389 selalu ikut, karena port yang diganti di registry
    /// baru berlaku setelah Windows dinyalakan ulang.
    /// </summary>
    public static IReadOnlySet<int> Read()
    {
        var ports = new HashSet<int> { DefaultPort };
        try
        {
            using var listeners = Registry.LocalMachine.OpenSubKey(ListenersKey);
            foreach (var name in listeners?.GetSubKeyNames() ?? [])
            {
                using var listener = listeners!.OpenSubKey(name);
                if (listener?.GetValue("PortNumber") is int port)
                    ports.Add(port);
            }
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Registry tidak bisa dibaca. Port bawaan tetap dilindungi.
        }

        return ports;
    }
}
