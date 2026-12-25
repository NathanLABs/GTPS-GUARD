namespace GtpsGuard;

internal enum StartupAction
{
    Run,
    ShowHelp,
    ShowVersion,
    Reject
}

/// <param name="Action">Yang harus dilakukan aplikasi.</param>
/// <param name="ConfigPath">Lokasi lengkap config.json, hanya terisi untuk <see cref="StartupAction.Run"/>.</param>
/// <param name="Message">Alasan penolakan, hanya terisi untuk <see cref="StartupAction.Reject"/>.</param>
internal sealed record StartupOptions(StartupAction Action, string ConfigPath, string Message = "")
{
    public const string Usage = """
        Cara pakai: GTPS-GUARD.exe [pilihan]

          --config <file>   memakai file pengaturan lain (bawaan: config.json di folder .exe)
          --version         menampilkan versi
          --help            menampilkan bantuan ini
        """;

    public static StartupOptions Parse(IReadOnlyList<string> args, string baseFolder) => args switch
    {
        [] => new(StartupAction.Run, Path.Combine(baseFolder, "config.json")),
        ["--help" or "-h" or "/?"] => new(StartupAction.ShowHelp, ""),
        ["--version"] => new(StartupAction.ShowVersion, ""),
        ["--config", var path] when IsUsablePath(path) => new(StartupAction.Run, Path.GetFullPath(path)),
        ["--config", ..] => new(StartupAction.Reject, "", @"--config harus diikuti lokasi file, contoh: --config D:\gtps\config.json"),
        _ => new(StartupAction.Reject, "", $"Pilihan \"{args[0]}\" tidak dikenal.")
    };

    private static bool IsUsablePath(string path) =>
        !string.IsNullOrWhiteSpace(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0;
}
