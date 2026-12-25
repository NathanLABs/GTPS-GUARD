using System.Runtime.InteropServices;
using System.Text;

namespace GtpsGuard.Terminal;

/// <summary>Menyiapkan jendela console, lalu mengembalikannya seperti semula saat aplikasi selesai.</summary>
internal sealed partial class ConsoleSession : IDisposable
{
    private const int StandardInput = -10;
    private const uint QuickEditMode = 0x0040;
    private const uint ExtendedFlags = 0x0080;

    private readonly bool _hasWindow = !Console.IsOutputRedirected && !Console.IsInputRedirected;
    private readonly Encoding _originalEncoding = Console.OutputEncoding;
    private readonly string _originalTitle = "";
    private readonly uint? _originalInputMode;

    public ConsoleSession()
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (!_hasWindow)
            return;

        _originalTitle = Console.Title;

        // Dengan QuickEdit, satu klik di jendela menahan semua tulisan ke layar sampai Enter ditekan.
        var input = GetStdHandle(StandardInput);
        if (GetConsoleMode(input, out var mode) && SetConsoleMode(input, (mode & ~QuickEditMode) | ExtendedFlags))
            _originalInputMode = mode;
    }

    public void SetTitle(string title)
    {
        if (_hasWindow)
            Console.Title = title;
    }

    /// <summary>
    /// Bila .exe dibuka dengan klik dua kali, jendelanya langsung hilang saat aplikasi selesai.
    /// Tahan dulu supaya pesan kesalahannya sempat dibaca.
    /// </summary>
    public void WaitIfWindowWouldClose()
    {
        if (!_hasWindow || GetConsoleProcessList(new uint[1], 1) != 1)
            return;

        Console.WriteLine();
        Console.Write("Tekan Enter untuk menutup jendela ini.");
        Console.ReadLine();
    }

    public void Dispose()
    {
        if (_hasWindow)
            Console.Title = _originalTitle;

        if (_originalInputMode is { } mode)
            SetConsoleMode(GetStdHandle(StandardInput), mode | ExtendedFlags);

        Console.OutputEncoding = _originalEncoding;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetStdHandle(int handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint handle, uint mode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetConsoleProcessList([Out] uint[] processIds, uint count);
}
