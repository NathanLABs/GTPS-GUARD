using GtpsGuard.Windows;

namespace GtpsGuard.Tests.App;

public class SingleInstanceTests
{
    private readonly string _name = $@"Global\GTPS-GUARD-tes-{Guid.NewGuid():N}";

    [Fact]
    public void Second_instance_is_refused_until_the_first_one_ends()
    {
        var first = SingleInstance.TryAcquire(_name);
        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryAcquire(_name));

        first.Dispose();

        using var third = SingleInstance.TryAcquire(_name);
        Assert.NotNull(third);
    }
}
