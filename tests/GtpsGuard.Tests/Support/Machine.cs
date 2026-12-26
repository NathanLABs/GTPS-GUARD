namespace GtpsGuard.Tests.Support;

public static class Machine
{
    public const string NeedsAdministrator = "Perlu Administrator, dijalankan di GitHub Actions";
    public const string NeedsDriver = "Perlu Administrator dan driver WinDivert, dijalankan di GitHub Actions";

    public static bool IsAdministrator => Environment.IsPrivilegedProcess;

    public static bool HasDriver =>
        IsAdministrator && File.Exists(Path.Combine(AppContext.BaseDirectory, "WinDivert64.sys"));
}
