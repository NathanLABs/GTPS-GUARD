using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;

namespace GtpsGuard.Windows;

internal sealed record TcpListenerOwner(IPAddress Address, int Port, int ProcessId)
{
    private const int SystemProcess = 4;

    public string Describe()
    {
        // IIS dan sejenisnya lewat HTTP.sys, jadi yang kelihatan cuma "System"
        if (ProcessId == SystemProcess)
            return "Windows sendiri (biasanya IIS)";

        try
        {
            using var process = Process.GetProcessById(ProcessId);
            return $"{process.ProcessName}.exe (PID {ProcessId})";
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return $"program dengan PID {ProcessId}";
        }
    }
}

internal static partial class OpenTcpPorts
{
    private const int IPv4 = 2;
    private const int IPv6 = 23;
    private const int ListenersWithOwner = 3;
    private const uint BufferTooSmall = 122;

    public static IReadOnlyList<TcpListenerOwner> Read() =>
    [
        .. ReadTable(IPv4, rowSize: 24, row => new TcpListenerOwner(
            new IPAddress(row.Slice(4, 4)), ReadPort(row[8..]), BinaryPrimitives.ReadInt32LittleEndian(row[20..]))),
        .. ReadTable(IPv6, rowSize: 56, row => new TcpListenerOwner(
            new IPAddress(row[..16]), ReadPort(row[20..]), BinaryPrimitives.ReadInt32LittleEndian(row[52..])))
    ];

    private static int ReadPort(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);

    private static List<TcpListenerOwner> ReadTable(int family, int rowSize, Func<ReadOnlySpan<byte>, TcpListenerOwner> read)
    {
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var size = buffer.Length;
            var result = GetExtendedTcpTable(buffer, ref size, order: false, family, ListenersWithOwner, 0);
            if (result == BufferTooSmall)
            {
                // tabelnya bisa nambah di antara dua panggilan
                buffer = new byte[size + 4 * 1024];
                continue;
            }

            if (result != 0)
                throw new Win32Exception((int)result);

            var rows = new List<TcpListenerOwner>();
            var count = BinaryPrimitives.ReadInt32LittleEndian(buffer);
            for (var i = 0; i < count; i++)
                rows.Add(read(buffer.AsSpan(4 + i * rowSize, rowSize)));
            return rows;
        }
    }

    [LibraryImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetExtendedTcpTable(
        [Out] byte[] table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int kind, uint reserved);
}
