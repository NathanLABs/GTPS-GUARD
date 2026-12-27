using System.Runtime.InteropServices;
using System.Text;

namespace GtpsGuard.Terminal;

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

        // QuickEdit bikin app macet kalau jendelanya keklik
        var input = GetStdHandle(StandardInput);
        if (GetConsoleMode(input, out var mode) && SetConsoleMode(input, (mode & ~QuickEditMode) | ExtendedFlags))
            _originalInputMode = mode;
    }

    public void SetTitle(string title)
    {
        if (_hasWindow)
            Console.Title = title;
    }

    public string ReadHidden()
    {
        if (!_hasWindow)
            return Console.ReadLine() ?? "";

        var text = new StringBuilder();
        while (Console.ReadKey(intercept: true) is var key && key.Key != ConsoleKey.Enter)
        {
            if (key.Key == ConsoleKey.Backspace)
                text.Length = Math.Max(0, text.Length - 1);
            else if (!char.IsControl(key.KeyChar))
                text.Append(key.KeyChar);
        }

        return text.ToString();
    }

    public void WaitIfWindowWouldClose()
    {
        if (!_hasWindow || GetConsoleProcessList(new uint[1], 1) != 1)
            return;

        // jendela Windows Terminal baru muncul beberapa milidetik setelah app jalan
        if (!SpinWait.SpinUntil(() => IsWindowVisible(GetConsoleWindow()), TimeSpan.FromSeconds(1)))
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

        // jangan lewat Console.OutputEncoding, bisa nyangkut kalau outputnya gak dibaca
        SetConsoleOutputCP((uint)_originalEncoding.CodePage);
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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleOutputCP(uint codePage);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetConsoleWindow();

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetConsoleProcessList([Out] uint[] processIds, uint count);
}
