namespace GtpsGuard.Windows;

internal static class SingleInstance
{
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
            // punya akun lain, berarti sudah jalan
            return null;
        }
    }
}
