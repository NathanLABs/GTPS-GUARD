using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GtpsGuard.Filtering;

internal sealed class WinDivertHandle() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
{
    private volatile bool _isReleased;

    // beda sama IsClosed: ini baru true kalau drivernya beneran sudah ditutup
    public bool IsReleased => _isReleased || IsInvalid;

    protected override bool ReleaseHandle()
    {
        var isClosed = WinDivert.Close(handle);
        _isReleased = true;
        return isClosed;
    }
}

internal static partial class WinDivert
{
    private const string Library = "WinDivert.dll";

    [LibraryImport(Library, EntryPoint = "WinDivertOpen", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static partial WinDivertHandle Open(string filter, int layer, short priority, PortFlags flags);

    [LibraryImport(Library, EntryPoint = "WinDivertRecvEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool Receive(
        WinDivertHandle handle, byte* packets, uint packetBytes, uint* received, ulong flags,
        PacketAddress* addresses, uint* addressBytes, nint overlapped);

    [LibraryImport(Library, EntryPoint = "WinDivertSendEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool Send(
        WinDivertHandle handle, byte* packets, uint packetBytes, uint* sent, ulong flags,
        PacketAddress* addresses, uint addressBytes, nint overlapped);

    [LibraryImport(Library, EntryPoint = "WinDivertShutdown", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool Shutdown(WinDivertHandle handle, int how);

    [LibraryImport(Library, EntryPoint = "WinDivertSetParam", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetParameter(WinDivertHandle handle, int parameter, ulong value);

    [LibraryImport(Library, EntryPoint = "WinDivertGetParam", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetParameter(WinDivertHandle handle, int parameter, out ulong value);

    [LibraryImport(Library, EntryPoint = "WinDivertClose", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool Close(nint handle);
}
