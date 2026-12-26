namespace GtpsGuard.Tests.Support;

internal static class Allocation
{
    // putaran awal bisa kecampur urusan JIT, jadi yang dipakai putaran paling bersih
    public static long Of(Action work)
    {
        var least = long.MaxValue;
        for (var round = 0; round < 10 && least > 0; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            work();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }
}
