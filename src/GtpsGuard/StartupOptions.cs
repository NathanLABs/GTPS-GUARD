using GtpsGuard.Windows;

namespace GtpsGuard;

internal enum StartupAction
{
    Run,
    CleanUp,
    SetSecret,
    ImportPem,
    HashPassword,
    SendCommand,
    ShowHelp,
    ShowVersion,
    Reject
}

internal sealed record StartupOptions(StartupAction Action, string ConfigPath, string Message = "")
{
    public string SecretName { get; init; } = "";

    public string PemCertificate { get; init; } = "";

    public string PemKey { get; init; } = "";

    public string Command { get; init; } = "";

    public const string Usage = """
        Cara pakai: GTPS-GUARD.exe [pilihan]

          --config <file>   memakai file pengaturan lain (bawaan: config.json di folder .exe)
          --command <perintah>
                            mengirim satu perintah ke GTPS-GUARD yang sedang jalan, contoh: --command mode protect
          --secret <nama>   menyimpan password dengan enkripsi Windows, contoh: --secret cert-password
          --pem <sertifikat> <kunci>
                            mengubah sertifikat .crt/.pem dan kuncinya menjadi .pfx, lalu menyimpan password-nya
          --password        membuat hash password untuk web.protectedAreas
          --cleanup         menghapus semua aturan firewall buatan GTPS-GUARD, lalu keluar
          --version         menampilkan versi
          --help            menampilkan bantuan ini
        """;

    public static StartupOptions Parse(IReadOnlyList<string> args, string baseFolder) => args switch
    {
        [] => new(StartupAction.Run, Path.Combine(baseFolder, "config.json")),
        ["--help" or "-h" or "/?"] => new(StartupAction.ShowHelp, ""),
        ["--version"] => new(StartupAction.ShowVersion, ""),
        ["--cleanup"] => new(StartupAction.CleanUp, ""),
        ["--password"] => new(StartupAction.HashPassword, ""),
        ["--command", _, ..] => new(StartupAction.SendCommand, "") { Command = string.Join(' ', args.Skip(1)) },
        ["--secret", ..] => ReadSecret(args, Path.Combine(baseFolder, "config.json")),
        ["--pem", ..] => ReadPem(args, Path.Combine(baseFolder, "config.json")),
        ["--config", var path, "--secret", ..] when IsUsablePath(path) => ReadSecret([.. args.Skip(2)], Path.GetFullPath(path)),
        ["--config", var path, "--pem", ..] when IsUsablePath(path) => ReadPem([.. args.Skip(2)], Path.GetFullPath(path)),
        ["--config", var path] when Directory.Exists(path) =>
            new(StartupAction.Reject, "", @"--config harus menunjuk ke file, bukan folder. Contoh: --config D:\gtps\config.json"),
        ["--config", var path] when IsUsablePath(path) => new(StartupAction.Run, Path.GetFullPath(path)),
        ["--config", ..] => new(StartupAction.Reject, "", @"--config harus diikuti lokasi file, contoh: --config D:\gtps\config.json"),
        _ => new(StartupAction.Reject, "", $"Pilihan \"{args[0]}\" tidak dikenal.")
    };

    private static StartupOptions ReadSecret(IReadOnlyList<string> args, string configPath) =>
        args is [_, var name] && SecretStore.Known.ContainsKey(name)
            ? new(StartupAction.SetSecret, configPath) { SecretName = name }
            : new(StartupAction.Reject, "", $"--secret harus diikuti salah satu nama ini: {string.Join(", ", SecretStore.Known.Keys)}");

    private static StartupOptions ReadPem(IReadOnlyList<string> args, string configPath) =>
        args is [_, var certificate, var key] && IsUsablePath(certificate) && IsUsablePath(key)
            ? new(StartupAction.ImportPem, configPath) { PemCertificate = Path.GetFullPath(certificate), PemKey = Path.GetFullPath(key) }
            : new(StartupAction.Reject, "", "--pem harus diikuti file sertifikat dan file kuncinya, contoh: --pem server.crt server.key");

    private static bool IsUsablePath(string path) =>
        !string.IsNullOrWhiteSpace(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0;
}
