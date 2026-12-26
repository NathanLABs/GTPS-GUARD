namespace GtpsGuard.Tests.Support;

public static class Machine
{
    public const string NeedsAdministrator = "Perlu Administrator, dijalankan di GitHub Actions";

    public static bool IsAdministrator => Environment.IsPrivilegedProcess;
}
