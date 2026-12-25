namespace GtpsGuard.Tests.App;

public class StartupOptionsTests
{
    private const string Folder = @"C:\guard";

    [Fact]
    public void Without_arguments_the_config_next_to_the_exe_is_used()
    {
        Assert.Equal(new StartupOptions(StartupAction.Run, @"C:\guard\config.json"), StartupOptions.Parse([], Folder));
    }

    [Fact]
    public void Another_config_file_can_be_chosen()
    {
        Assert.Equal(
            new StartupOptions(StartupAction.Run, @"D:\lain\server2.json"),
            StartupOptions.Parse(["--config", "D:/lain/server2.json"], Folder));
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("/?")]
    public void Help_is_recognised(string argument)
    {
        Assert.Equal(StartupAction.ShowHelp, StartupOptions.Parse([argument], Folder).Action);
    }

    [Fact]
    public void Version_is_recognised()
    {
        Assert.Equal(StartupAction.ShowVersion, StartupOptions.Parse(["--version"], Folder).Action);
    }

    [Theory]
    [InlineData("--konfig")]
    [InlineData("status")]
    [InlineData("--config")]
    [InlineData("--config", "")]
    [InlineData("--config", "a\0b")]
    public void Unusable_arguments_are_rejected_with_an_explanation(params string[] arguments)
    {
        var options = StartupOptions.Parse(arguments, Folder);

        Assert.Equal(StartupAction.Reject, options.Action);
        Assert.NotEmpty(options.Message);
    }
}
