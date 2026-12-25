namespace GtpsGuard.Windows;

/// <summary>Mencegah dua GTPS-GUARD berjalan sekaligus dan berebut file log, port, atau aturan firewall.</summary>
internal static class SingleInstance
{
    /// <returns>Null bila sudah ada yang berjalan. Selain itu, tahan selama aplikasi hidup.</returns>
    public static IDisposable? TryAcquire(string name)
    {
        try
        {
            var mutex = new Mutex(initiallyOwned: false, name, out var isFirst);
            if (isFirst)
                return mutex;

            mutex.Dispose();
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // Sudah dibuat akun lain, misalnya oleh Windows Service.
            return null;
        }
    }
}
