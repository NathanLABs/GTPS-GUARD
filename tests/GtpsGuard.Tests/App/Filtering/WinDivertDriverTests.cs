using System.Runtime.CompilerServices;
using GtpsGuard.Filtering;

namespace GtpsGuard.Tests.App.Filtering;

public class WinDivertDriverTests
{
    [Fact]
    public void Address_has_the_size_the_driver_expects()
    {
        Assert.Equal(80, Unsafe.SizeOf<PacketAddress>());
    }

    [Theory]
    [InlineData(2, "tidak ada")]
    [InlineData(5, "Administrator")]
    [InlineData(577, "Secure Boot")]
    [InlineData(654, "program lain")]
    [InlineData(1275, "diblokir")]
    [InlineData(1753, "Base Filtering Engine")]
    [InlineData(31, "kode 31")]
    public void Every_known_failure_is_explained_with_a_way_out(int code, string reason)
    {
        var error = WinDivertDriver.Explain(code);

        Assert.Contains(reason, error.Message);
        Assert.NotEmpty(error.Solution);
    }

    [Fact]
    public void Suggested_command_works_in_powershell_too()
    {
        // di powershell "sc" itu Set-Content, bukan sc.exe
        Assert.Contains("sc.exe delete WinDivert", WinDivertDriver.Explain(1058).Solution);
    }
}
